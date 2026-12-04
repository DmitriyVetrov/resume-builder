using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using ResumeBuilder.Application.Accounts;
using Xunit;

namespace ResumeBuilder.Api.Tests;

/// <summary>MCP-01 test host: P07's containers and host, the public base the OAuth issuer and resource derive from (DD-MCP-25), and low rate limits on demand.</summary>
public static class Mcp01
{
  public const string Base = "http://localhost";
  public const string Resource = Base + "/mcp";
  public const string Redirect = "https://client.example/callback";
  public const string Scopes = "resumes:read resumes:write";

  /// <summary>Outside Production the issuer and resource derive from the request base (DD-MCP-25), which is <see cref="Base"/> under TestServer.</summary>
  public static P07Host Host(P07Containers containers, Action<IServiceCollection>? services = null) => new(containers, services);

  /// <summary>A signed-in user: the API helper and the cookie-keeping browser client that does not follow redirects.</summary>
  public sealed record McpUser(P07User Api, HttpClient Browser)
  {
    public Guid Id => Api.Id;
  }

  /// <summary>A signed-in user whose client keeps cookies and does not follow redirects, so both authorization passes are visible.</summary>
  public static async Task<McpUser> SignIn(P07Host host, bool verified = true)
  {
    var ct = TestContext.Current.CancellationToken;
    var email = $"mcp01-{Guid.NewGuid():N}@example.invalid";
    await host.Services.GetRequiredService<IAccountUseCases>().SignUpAsync(email, P07Host.Password, ct);
    var client = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
    using var session = await client.GetAsync("/api/v1/session", ct);
    using var login = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login") { Content = JsonContent.Create(new { email, password = P07Host.Password }) };
    login.Headers.Add("X-XSRF-TOKEN", P07User.CsrfOf(session));
    using var loggedIn = await client.SendAsync(login, ct);
    Assert.Equal(HttpStatusCode.OK, loggedIn.StatusCode);
    var id = Guid.Parse(JsonNode.Parse(await loggedIn.Content.ReadAsStringAsync(ct))!["user"]!["id"]!.ToString());
    if (verified) Assert.True(await host.Services.GetRequiredService<IAccountStore>().TryVerifyEmailAsync(id, host.Time.UtcNow, ct));
    return new McpUser(new P07User(host, client, P07User.CsrfOf(loggedIn), id, email), client);
  }

  public static HttpClient Anonymous(P07Host host) => host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });

  public static (string Verifier, string Challenge) Pkce()
  {
    var verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    return (verifier, WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
  }

  public static async Task<HttpResponseMessage> Form(HttpClient client, string path, IDictionary<string, string> fields) =>
    await client.PostAsync(path, new FormUrlEncodedContent(fields), TestContext.Current.CancellationToken);

  public static async Task<(HttpStatusCode Status, JsonNode? Json)> Register(P07Host host, JsonNode metadata)
  {
    using var response = await Anonymous(host).PostAsync("/oauth/register", new StringContent(metadata.ToJsonString(), Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);
    var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    return (response.StatusCode, body.Length > 0 && body.TrimStart().StartsWith('{') ? JsonNode.Parse(body) : null);
  }

  public static async Task<string> RegisterClient(P07Host host, string redirect = Redirect, string name = "Test Client")
  {
    var (status, json) = await Register(host, new JsonObject
    {
      ["client_name"] = name,
      ["redirect_uris"] = new JsonArray(redirect),
      ["grant_types"] = new JsonArray("authorization_code", "refresh_token"),
      ["response_types"] = new JsonArray("code"),
      ["token_endpoint_auth_method"] = "none",
    });
    Assert.Equal(HttpStatusCode.Created, status);
    return json!["client_id"]!.ToString();
  }

  public static Dictionary<string, string> AuthorizeParameters(string clientId, string challenge, string scope = Scopes, string redirect = Redirect, string resource = Resource, string state = "state-1", string method = "S256") => new()
  {
    ["response_type"] = "code",
    ["client_id"] = clientId,
    ["redirect_uri"] = redirect,
    ["scope"] = scope,
    ["resource"] = resource,
    ["code_challenge"] = challenge,
    ["code_challenge_method"] = method,
    ["state"] = state,
  };

  public static string Query(IDictionary<string, string> parameters) => QueryHelpers.AddQueryString("", parameters!).TrimStart('?');

  public static async Task<HttpResponseMessage> Authorize(HttpClient client, IDictionary<string, string> parameters) =>
    await client.GetAsync("/oauth/authorize?" + Query(parameters), TestContext.Current.CancellationToken);

  public static async Task<P07Response> Decide(McpUser user, IDictionary<string, string> parameters, string decision) =>
    await user.Api.Send(HttpMethod.Post, "/api/v1/oauth/consent", P07User.Json(new JsonObject
    {
      ["clientId"] = parameters["client_id"],
      ["redirectUri"] = parameters["redirect_uri"],
      ["scope"] = parameters["scope"],
      ["resource"] = parameters["resource"],
      ["codeChallenge"] = parameters["code_challenge"],
      ["decision"] = decision,
    }));

  public static async Task<HttpResponseMessage> SecondPass(McpUser user, IDictionary<string, string> parameters) =>
    await user.Browser.GetAsync("/oauth/authorize?" + Query(parameters), TestContext.Current.CancellationToken);

  public static Dictionary<string, string> RedirectQuery(HttpResponseMessage response)
  {
    Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    var location = response.Headers.Location!;
    var absolute = location.IsAbsoluteUri ? location : new Uri(new Uri(Base), location);
    return QueryHelpers.ParseQuery(absolute.Query).ToDictionary(p => p.Key, p => p.Value.ToString());
  }

  public sealed record Tokens(string Access, string Refresh, int ExpiresIn, string ClientId);

  public static async Task<JsonNode> TokenRequest(P07Host host, IDictionary<string, string> fields, HttpStatusCode expected = HttpStatusCode.OK)
  {
    using var response = await Form(Anonymous(host), "/oauth/token", fields);
    var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    Assert.True(response.StatusCode == expected, $"token endpoint {(int)response.StatusCode}: {body}");
    return JsonNode.Parse(body)!;
  }

  /// <summary>The whole flow of AU-11: register, pass 1, approve, pass 2, code exchange.</summary>
  public static async Task<Tokens> Connect(P07Host host, McpUser user, string scope = Scopes)
  {
    var clientId = await RegisterClient(host);
    var (verifier, challenge) = Pkce();
    var parameters = AuthorizeParameters(clientId, challenge, scope);
    using (var first = await Authorize(Anonymous(host), parameters)) Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
    var decided = await Decide(user, parameters, "approve");
    Assert.Equal(204, decided.Code);
    using var second = await SecondPass(user, parameters);
    var code = RedirectQuery(second)["code"];
    var json = await TokenRequest(host, new Dictionary<string, string>
    {
      ["grant_type"] = "authorization_code",
      ["code"] = code,
      ["redirect_uri"] = Redirect,
      ["client_id"] = clientId,
      ["code_verifier"] = verifier,
      ["resource"] = Resource,
    });
    return new Tokens(json["access_token"]!.ToString(), json["refresh_token"]!.ToString(), json["expires_in"]!.GetValue<int>(), clientId);
  }

  public sealed record RpcResponse(HttpStatusCode Status, JsonNode? Json, HttpResponseHeaders Headers)
  {
    public JsonNode Result => Json!["result"] ?? throw new Xunit.Sdk.XunitException("JSON-RPC error: " + Json!["error"]?.ToJsonString());
  }

  private static int rpcId;

  public static async Task<RpcResponse> Rpc(P07Host host, string? token, string method, JsonNode? parameters = null)
  {
    var ct = TestContext.Current.CancellationToken;
    using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
    {
      Content = new StringContent(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = Interlocked.Increment(ref rpcId), ["method"] = method, ["params"] = parameters ?? new JsonObject() }.ToJsonString(), Encoding.UTF8, "application/json"),
    };
    request.Headers.Accept.ParseAdd("application/json");
    request.Headers.Accept.ParseAdd("text/event-stream");
    request.Headers.Add("MCP-Protocol-Version", "2025-11-25");
    if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    using var response = await Anonymous(host).SendAsync(request, ct);
    var body = await response.Content.ReadAsStringAsync(ct);
    return new RpcResponse(response.StatusCode, Parse(body), response.Headers);
  }

  /// <summary>A plain JSON body, or the first `data:` line of an event stream.</summary>
  private static JsonNode? Parse(string body)
  {
    if (body.TrimStart().StartsWith('{')) return JsonNode.Parse(body);
    var data = body.Split('\n').FirstOrDefault(line => line.StartsWith("data:", StringComparison.Ordinal));
    return data is null ? null : JsonNode.Parse(data["data:".Length..]);
  }

  public sealed record ToolResult(bool IsError, JsonNode Body)
  {
    public string ErrorCode => IsError ? Body["error"]!["code"]!.ToString() : throw new Xunit.Sdk.XunitException("Not an error: " + Body.ToJsonString());
    public long Version => Body["version"]!.GetValue<long>();
  }

  /// <summary>`tools/call`: the structured result when present, otherwise the JSON in the first text content.</summary>
  public static async Task<ToolResult> Tool(P07Host host, string token, string name, JsonNode arguments)
  {
    var response = await Rpc(host, token, "tools/call", new JsonObject { ["name"] = name, ["arguments"] = arguments });
    Assert.Equal(HttpStatusCode.OK, response.Status);
    var result = response.Result;
    var isError = result["isError"]?.GetValue<bool>() ?? false;
    var body = result["structuredContent"] ?? JsonNode.Parse(result["content"]![0]!["text"]!.ToString())!;
    return new ToolResult(isError, body);
  }

  public static JsonObject Args(string json) => JsonNode.Parse(json)!.AsObject();

  /// <summary>A small resume made through `create_resume`; returns its id and version.</summary>
  public static async Task<(Guid Id, long Version)> CreateResume(P07Host host, string token, string title = "Agent resume")
  {
    var result = await Tool(host, token, "create_resume", Args($$"""
      { "title": "{{title}}", "templateId": "T1", "language": "en",
        "header": { "fullName": "Alex Sample", "headline": "Engineer", "contacts": [{ "kind": "email", "text": "alex@example.com" }] },
        "sections": [
          { "type": "text", "title": "Summary", "text": "Builds things." },
          { "type": "entries", "title": "Experience", "entries": [{ "title": "Engineer", "organization": "Acme", "start": { "year": 2020, "month": 1 }, "end": "present" }] },
          { "type": "list", "title": "Skills", "items": ["C#", "Go"] } ] }
      """));
    Assert.False(result.IsError, result.Body.ToJsonString());
    return (Guid.Parse(result.Body["resumeId"]!.ToString()), result.Version);
  }

  public static async Task<JsonNode> Outline(P07Host host, string token, Guid resumeId)
  {
    var result = await Tool(host, token, "get_resume_outline", new JsonObject { ["resumeId"] = resumeId.ToString() });
    Assert.False(result.IsError, result.Body.ToJsonString());
    return result.Body;
  }
}
