using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static ResumeBuilder.Api.Tests.Mcp01;

namespace ResumeBuilder.Api.Tests;

/// <summary>EP-01…EP-06 (MCP-01 test-plan.md): the `/mcp` endpoint and the surface outside `/api/v1`.</summary>
[Collection("P07")]
public sealed class Mcp01EndpointTests(P07Containers containers)
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;
  private static readonly JsonObject Catalogue = JsonNode.Parse(File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../..", "contracts/mcp/tools.json"))))!.AsObject();
  private static readonly JsonObject OAuthSurface = JsonNode.Parse(File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../..", "contracts/mcp/oauth.json"))))!.AsObject();

  /// <summary>Key order does not matter in JSON; everything else does.</summary>
  private static string Canonical(JsonNode? node) => node switch
  {
    JsonObject o => "{" + string.Join(",", o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => JsonValue.Create(p.Key).ToJsonString() + ":" + Canonical(p.Value))) + "}",
    JsonArray a => "[" + string.Join(",", a.Select(Canonical)) + "]",
    null => "null",
    _ => node.ToJsonString(),
  };

  [Fact]
  public async Task EP01ToolsListEqualsTheContract()
  {
    using var host = Host(containers);
    var tokens = await Connect(host, await SignIn(host));
    var served = (await Rpc(host, tokens.Access, "tools/list")).Result["tools"]!.AsArray();
    Assert.Equal(Catalogue["tools"]!.AsArray().Count, served.Count);
    for (var i = 0; i < served.Count; i++) Assert.Equal(Canonical(Catalogue["tools"]![i]), Canonical(served[i]));
  }

  [Fact]
  public async Task EP02InitializeInstructionsAndThePrompt()
  {
    using var host = Host(containers);
    var tokens = await Connect(host, await SignIn(host));
    var init = (await Rpc(host, tokens.Access, "initialize", new JsonObject { ["protocolVersion"] = "2025-11-25", ["capabilities"] = new JsonObject(), ["clientInfo"] = new JsonObject { ["name"] = "test", ["version"] = "1" } })).Result;
    Assert.Equal(Catalogue["instructions"]!.ToString(), init["instructions"]!.ToString());
    Assert.Equal("resumiser", init["serverInfo"]!["name"]!.ToString());
    var prompts = (await Rpc(host, tokens.Access, "prompts/list")).Result["prompts"]!.AsArray();
    Assert.Equal("import_resume", Assert.Single(prompts)!["name"]!.ToString());
    var prompt = (await Rpc(host, tokens.Access, "prompts/get", new JsonObject { ["name"] = "import_resume", ["arguments"] = new JsonObject { ["template"] = "T4" } })).Result;
    var text = prompt["messages"]![0]!["content"]!["text"]!.ToString();
    Assert.Contains("Use the template T4", text, StringComparison.Ordinal);
    Assert.DoesNotContain("{template}", text, StringComparison.Ordinal);
  }

  [Fact]
  public async Task EP03AReadOnlyTokenCannotWrite()
  {
    using var host = Host(containers);
    var user = await SignIn(host);
    var writer = await Connect(host, user);
    var (id, version) = await CreateResume(host, writer.Access);
    var reader = await Connect(host, user, "resumes:read");
    var denied = await Tool(host, reader.Access, "update_header", new JsonObject { ["resumeId"] = id.ToString(), ["expectedVersion"] = version, ["headline"] = "x" });
    Assert.Equal("forbidden", denied.ErrorCode);
    Assert.Equal(version, (await Outline(host, reader.Access, id))["version"]!.GetValue<long>());
    Assert.Equal("forbidden", (await Tool(host, reader.Access, "create_resume", Args("""{ "title": "x", "templateId": "T1", "language": "en", "header": { "fullName": "x" }, "sections": [] }"""))).ErrorCode);
  }

  private static IEnumerable<(string Method, string Path)> ContractOperations()
  {
    foreach (var (path, item) in P07Contract.Root["paths"]!.AsObject())
      foreach (var (method, _) in item!.AsObject())
        if (method is "get" or "post" or "put" or "delete" or "patch")
          yield return (method.ToUpperInvariant(), "/api/v1" + path.Replace("{resumeId}", Guid.NewGuid().ToString(), StringComparison.Ordinal)
            .Replace("{snapshotId}", Guid.NewGuid().ToString(), StringComparison.Ordinal).Replace("{connectedAppId}", "abc", StringComparison.Ordinal));
  }

  [Fact]
  public async Task EP04ABearerTokenIsWorthNothingOnTheBrowserApi()
  {
    using var host = Host(containers);
    var tokens = await Connect(host, await SignIn(host));
    var operations = ContractOperations().ToArray();
    Assert.True(operations.Length >= 34, $"{operations.Length} operations");
    foreach (var (method, path) in operations)
    {
      async Task<(HttpStatusCode, string?)> Send(string? bearer)
      {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method is not ("GET" or "DELETE")) request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        if (bearer is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        using var response = await Anonymous(host).SendAsync(request, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        return (response.StatusCode, response.Content.Headers.ContentType?.MediaType == "application/problem+json" ? JsonNode.Parse(body)!["code"]?.ToString() : null);
      }
      var withoutCredentials = await Send(null);
      Assert.True(withoutCredentials == await Send(tokens.Access), $"{method} {path} answers differently with a bearer token");
    }
  }

  [Fact]
  public async Task EP05TheSurfaceOutsideApiV1IsTheContractsOAuthJson()
  {
    using var host = Host(containers);
    var declared = OAuthSurface["endpoints"]!.AsArray().Select(e => (e!["method"]!.ToString(), e["path"]!.ToString())).ToHashSet();
    var routed = host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
      .Select(e => "/" + e.RoutePattern.RawText?.Trim('/'))
      .Where(p => !p.StartsWith("/api/v1/", StringComparison.Ordinal)).Distinct().ToArray();
    Assert.NotEmpty(routed);
    Assert.All(routed, path => Assert.Contains(declared, d => d.Item2 == path));
    foreach (var (method, path) in declared)
    {
      using var request = new HttpRequestMessage(new HttpMethod(method), path);
      if (method == "POST") request.Content = new StringContent(path == "/mcp" || path == "/oauth/register" ? "{}" : "", Encoding.UTF8, path == "/mcp" || path == "/oauth/register" ? "application/json" : "application/x-www-form-urlencoded");
      using var response = await Anonymous(host).SendAsync(request, Ct);
      Assert.True(response.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed), $"{method} {path}: {(int)response.StatusCode}");
    }
  }

  [Fact]
  public async Task EP06StatelessTransportAndMalformedRequests()
  {
    using var host = Host(containers);
    var tokens = await Connect(host, await SignIn(host));
    using var get = new HttpRequestMessage(HttpMethod.Get, "/mcp");
    get.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.Access);
    get.Headers.Accept.ParseAdd("text/event-stream");
    using (var response = await Anonymous(host).SendAsync(get, Ct)) Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    using var malformed = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent("{not json", Encoding.UTF8, "application/json") };
    malformed.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.Access);
    malformed.Headers.Accept.ParseAdd("application/json");
    malformed.Headers.Accept.ParseAdd("text/event-stream");
    using (var response = await Anonymous(host).SendAsync(malformed, Ct)) Assert.True((int)response.StatusCode is >= 400 and < 500, ((int)response.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture));
    var unknown = await Rpc(host, tokens.Access, "tools/call", new JsonObject { ["name"] = "no_such_tool", ["arguments"] = new JsonObject() });
    Assert.True(unknown.Json!["error"] is not null || unknown.Json["result"]?["isError"]?.GetValue<bool>() == true);
  }
}
