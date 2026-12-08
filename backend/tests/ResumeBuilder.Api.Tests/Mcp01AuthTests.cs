using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ResumeBuilder.Application.Accounts;
using ResumeBuilder.Infrastructure.OAuth;
using Xunit;
using static ResumeBuilder.Api.Tests.Mcp01;

namespace ResumeBuilder.Api.Tests;

/// <summary>AU-01…AU-22 (MCP-01 test-plan.md): the authorization server of ADR-056 §3.</summary>
[Collection("P07")]
public sealed class Mcp01AuthTests(P07Containers containers)
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static async Task<JsonNode> GetJson(HttpClient client, string path)
  {
    using var response = await client.GetAsync(path, Ct);
    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
  }

  [Fact]
  public async Task AU01AnUnauthenticatedCallPointsToTheResourceMetadata()
  {
    using var host = Host(containers);
    var response = await Rpc(host, null, "tools/list");
    Assert.Equal(HttpStatusCode.Unauthorized, response.Status);
    var challenge = Assert.Single(response.Headers.WwwAuthenticate);
    Assert.Equal("Bearer", challenge.Scheme);
    Assert.Contains($"resource_metadata=\"{Base}/.well-known/oauth-protected-resource/mcp\"", challenge.Parameter, StringComparison.Ordinal);
  }

  [Fact]
  public async Task AU02ProtectedResourceMetadata()
  {
    using var host = Host(containers);
    var json = await GetJson(Anonymous(host), "/.well-known/oauth-protected-resource/mcp");
    Assert.Equal(Resource, json["resource"]!.ToString());
    Assert.Equal([Base], json["authorization_servers"]!.AsArray().Select(a => a!.ToString()));
    Assert.Equal(["resumes:read", "resumes:write"], json["scopes_supported"]!.AsArray().Select(a => a!.ToString()).Order(StringComparer.Ordinal));
  }

  [Fact]
  public async Task AU03AuthorizationServerMetadata()
  {
    using var host = Host(containers);
    var json = await GetJson(Anonymous(host), "/.well-known/oauth-authorization-server");
    Assert.Equal(Base, json["issuer"]!.ToString().TrimEnd('/'));
    Assert.Equal($"{Base}/oauth/authorize", json["authorization_endpoint"]!.ToString());
    Assert.Equal($"{Base}/oauth/token", json["token_endpoint"]!.ToString());
    Assert.Equal($"{Base}/oauth/register", json["registration_endpoint"]!.ToString());
    Assert.Equal($"{Base}/oauth/revoke", json["revocation_endpoint"]!.ToString());
    Assert.Equal(["S256"], json["code_challenge_methods_supported"]!.AsArray().Select(a => a!.ToString()));
    Assert.Equal(["none"], json["token_endpoint_auth_methods_supported"]!.AsArray().Select(a => a!.ToString()));
    Assert.Equal(["code"], json["response_types_supported"]!.AsArray().Select(a => a!.ToString()));
    Assert.Equal(["authorization_code", "refresh_token"], json["grant_types_supported"]!.AsArray().Select(a => a!.ToString()).Order(StringComparer.Ordinal));
    Assert.True(json["authorization_response_iss_parameter_supported"]!.GetValue<bool>());
    Assert.Null(json["client_id_metadata_document_supported"]);
  }

  [Theory]
  [InlineData("https://claude.ai/api/mcp/auth_callback", null)]
  [InlineData("http://127.0.0.1:53682/callback", "native")]
  [InlineData("http://localhost:8765/cb", "web")]
  public async Task AU04RegistrationAcceptsHttpsAndLoopbackRedirects(string redirect, string? applicationType)
  {
    using var host = Host(containers);
    var metadata = new JsonObject { ["client_name"] = "Claude", ["redirect_uris"] = new JsonArray(redirect), ["token_endpoint_auth_method"] = "none", ["grant_types"] = new JsonArray("authorization_code", "refresh_token"), ["response_types"] = new JsonArray("code") };
    if (applicationType is not null) metadata["application_type"] = applicationType;
    var (status, json) = await Register(host, metadata);
    Assert.Equal(HttpStatusCode.Created, status);
    Assert.False(string.IsNullOrEmpty(json!["client_id"]?.ToString()));
    Assert.Null(json["client_secret"]);
    Assert.Equal([redirect], json["redirect_uris"]!.AsArray().Select(r => r!.ToString()));
  }

  public static TheoryData<string> BadRegistrations() =>
  [
    """{ "client_name": "x", "redirect_uris": ["http://evil.example/cb"], "token_endpoint_auth_method": "none" }""",
    """{ "client_name": "x", "redirect_uris": ["https://client.example/cb#frag"], "token_endpoint_auth_method": "none" }""",
    """{ "client_name": "x", "redirect_uris": ["https://a.example/1", "https://a.example/2", "https://a.example/3", "https://a.example/4", "https://a.example/5", "https://a.example/6"], "token_endpoint_auth_method": "none" }""",
    """{ "client_name": "x", "redirect_uris": ["https://client.example/cb"], "token_endpoint_auth_method": "client_secret_basic" }""",
    """{ "client_name": "x", "redirect_uris": ["https://client.example/cb"], "grant_types": ["implicit"], "token_endpoint_auth_method": "none" }""",
    """{ "client_name": "x", "token_endpoint_auth_method": "none" }""",
    """{ "client_name": "x", "redirect_uris": ["javascript:alert(1)"], "token_endpoint_auth_method": "none" }""",
  ];

  [Theory]
  [MemberData(nameof(BadRegistrations))]
  public async Task AU05RegistrationRejects(string metadata)
  {
    using var host = Host(containers);
    var (status, json) = await Register(host, JsonNode.Parse(metadata)!);
    Assert.Equal(HttpStatusCode.BadRequest, status);
    Assert.StartsWith("invalid_", json!["error"]!.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public async Task AU06FirstPassRedirectsToTheConsentPageWithTheSameParameters()
  {
    using var host = Host(containers);
    var parameters = AuthorizeParameters(await RegisterClient(host), Pkce().Challenge);
    using var response = await Authorize(Anonymous(host), parameters);
    Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    var location = response.Headers.Location!.ToString();
    Assert.StartsWith("/oauth/consent?", location, StringComparison.Ordinal);
    Assert.Equal(parameters.OrderBy(p => p.Key, StringComparer.Ordinal), RedirectQuery(response).OrderBy(p => p.Key, StringComparer.Ordinal));
  }

  [Fact]
  public async Task AU07AnInvalidRequestIsNeverRedirectedToTheGivenRedirectUri()
  {
    using var host = Host(containers);
    var (_, challenge) = Pkce();
    using var unknown = await Authorize(Anonymous(host), AuthorizeParameters("no-such-client", challenge, redirect: "https://evil.example/cb"));
    Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
    Assert.Null(unknown.Headers.Location);
    using var unregistered = await Authorize(Anonymous(host), AuthorizeParameters(await RegisterClient(host), challenge, redirect: "https://evil.example/cb"));
    Assert.Equal(HttpStatusCode.BadRequest, unregistered.StatusCode);
    Assert.Null(unregistered.Headers.Location);
  }

  /// <summary>DD-MCP-36: OpenIddict answers these with a 400 naming the error rather than an error redirect; either way no code is issued.</summary>
  private static async Task Rejected(HttpResponseMessage response, string error)
  {
    if (response.StatusCode == HttpStatusCode.Redirect) { Assert.Equal(error, RedirectQuery(response)["error"]); return; }
    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    Assert.Null(response.Headers.Location);
    Assert.Contains(error, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
  }

  [Fact]
  public async Task AU08PkceIsRequiredAndOnlyS256()
  {
    using var host = Host(containers);
    var clientId = await RegisterClient(host);
    var withoutPkce = AuthorizeParameters(clientId, "unused");
    withoutPkce.Remove("code_challenge");
    withoutPkce.Remove("code_challenge_method");
    using var missing = await Authorize(Anonymous(host), withoutPkce);
    await Rejected(missing, "invalid_request");
    using var plain = await Authorize(Anonymous(host), AuthorizeParameters(clientId, Pkce().Verifier, method: "plain"));
    await Rejected(plain, "invalid_request");
  }

  [Fact]
  public async Task AU09AnotherResourceIsAnInvalidTarget()
  {
    using var host = Host(containers);
    using var response = await Authorize(Anonymous(host), AuthorizeParameters(await RegisterClient(host), Pkce().Challenge, resource: "https://other.example/mcp"));
    await Rejected(response, "invalid_target");
  }

  [Fact]
  public async Task AU10TheConsentPageDescribesTheRequest()
  {
    using var host = Host(containers);
    var user = await SignIn(host);
    var parameters = AuthorizeParameters(await RegisterClient(host, name: "Claude"), Pkce().Challenge);
    var described = await user.Api.Get("/api/v1/oauth/consent?" + Query(parameters.Where(p => p.Key is not ("response_type" or "state")).ToDictionary()));
    Assert.Equal(200, described.Code);
    described.AssertValid("OAuthConsentRequest");
    Assert.Equal(("Claude", "client.example", Resource), (described.Json["clientName"]!.ToString(), described.Json["redirectHost"]!.ToString(), described.Json["resource"]!.ToString()));
    Assert.Equal(["resumes:read", "resumes:write"], described.Json["scopes"]!.AsArray().Select(s => s!.ToString()));
    parameters["redirect_uri"] = "https://evil.example/cb";
    (await user.Api.Get("/api/v1/oauth/consent?" + Query(parameters.Where(p => p.Key is not ("response_type" or "state")).ToDictionary()))).AssertProblem(400, "oauth_request_invalid");
  }

  [Fact]
  public async Task AU11TheWholeFlowIssuesTokensThatCallTheServer()
  {
    using var host = Host(containers);
    var user = await SignIn(host);
    var clientId = await RegisterClient(host);
    var (verifier, challenge) = Pkce();
    var parameters = AuthorizeParameters(clientId, challenge);
    using (var first = await Authorize(Anonymous(host), parameters)) Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
    Assert.Equal(204, (await Decide(user, parameters, "approve")).Code);
    using var second = await SecondPass(user, parameters);
    Assert.StartsWith(Redirect + "?", second.Headers.Location!.ToString(), StringComparison.Ordinal);
    var query = RedirectQuery(second);
    Assert.Equal("state-1", query["state"]);
    Assert.Equal(Base, query["iss"].TrimEnd('/'));
    var json = await TokenRequest(host, new Dictionary<string, string> { ["grant_type"] = "authorization_code", ["code"] = query["code"], ["redirect_uri"] = Redirect, ["client_id"] = clientId, ["code_verifier"] = verifier, ["resource"] = Resource });
    Assert.Equal("Bearer", json["token_type"]!.ToString());
    Assert.InRange(json["expires_in"]!.GetValue<int>(), 3590, 3600);
    Assert.False(string.IsNullOrEmpty(json["refresh_token"]?.ToString()));
    Assert.DoesNotContain('.', json["access_token"]!.ToString());
    var list = await Rpc(host, json["access_token"]!.ToString(), "tools/list");
    Assert.Equal(HttpStatusCode.OK, list.Status);
    Assert.NotEmpty(list.Result["tools"]!.AsArray());
  }

  [Fact]
  public async Task AU12DenyReturnsAccessDenied()
  {
    using var host = Host(containers);
    var user = await SignIn(host);
    var parameters = AuthorizeParameters(await RegisterClient(host), Pkce().Challenge);
    Assert.Equal(204, (await Decide(user, parameters, "deny")).Code);
    using var second = await SecondPass(user, parameters);
    var query = RedirectQuery(second);
    Assert.Equal(("access_denied", "state-1"), (query["error"], query["state"]));
    Assert.False(query.ContainsKey("code"));
  }

  [Fact]
  public async Task AU13ADecisionOfAnotherUserDoesNotAuthorize()
  {
    using var host = Host(containers);
    var (alice, bob) = (await SignIn(host), await SignIn(host));
    var parameters = AuthorizeParameters(await RegisterClient(host), Pkce().Challenge);
    Assert.Equal(204, (await Decide(alice, parameters, "approve")).Code);
    using var second = await SecondPass(bob, parameters);
    Assert.StartsWith("/oauth/consent?", second.Headers.Location!.ToString(), StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("code_challenge")]
  [InlineData("scope")]
  [InlineData("redirect_uri")]
  public async Task AU14ADecisionIsBoundToTheRequest(string changed)
  {
    using var host = Host(containers);
    var user = await SignIn(host);
    var clientId = await RegisterClient(host);
    var parameters = AuthorizeParameters(clientId, Pkce().Challenge);
    Assert.Equal(204, (await Decide(user, parameters, "approve")).Code);
    var other = new Dictionary<string, string>(parameters)
    {
      [changed] = changed switch { "code_challenge" => Pkce().Challenge, "scope" => "resumes:read", _ => Redirect + "2" },
    };
    using var second = await SecondPass(user, other);
    Assert.False(second.Headers.Location?.ToString().Contains("code=", StringComparison.Ordinal) ?? false);
  }

  [Fact]
  public async Task AU15ADecisionIsUsedOnceAndExpiresAfterFiveMinutes()
  {
    using var host = Host(containers);
    var user = await SignIn(host);
    var parameters = AuthorizeParameters(await RegisterClient(host), Pkce().Challenge);
    Assert.Equal(204, (await Decide(user, parameters, "approve")).Code);
    using (var used = await SecondPass(user, parameters)) Assert.Contains("code", RedirectQuery(used).Keys);
    using (var again = await SecondPass(user, parameters)) Assert.StartsWith("/oauth/consent?", again.Headers.Location!.ToString(), StringComparison.Ordinal);

    var late = AuthorizeParameters(parameters["client_id"], Pkce().Challenge, state: "late");
    Assert.Equal(204, (await Decide(user, late, "approve")).Code);
    host.Time.Advance(TimeSpan.FromMinutes(6));
    using var expired = await SecondPass(user, late);
    Assert.StartsWith("/oauth/consent?", expired.Headers.Location!.ToString(), StringComparison.Ordinal);
  }

  private static async Task<(string ClientId, string Code, string Verifier)> Code(P07Host host, McpUser user)
  {
    var clientId = await RegisterClient(host);
    var (verifier, challenge) = Pkce();
    var parameters = AuthorizeParameters(clientId, challenge);
    Assert.Equal(204, (await Decide(user, parameters, "approve")).Code);
    using var second = await SecondPass(user, parameters);
    return (clientId, RedirectQuery(second)["code"], verifier);
  }

  private static Dictionary<string, string> Exchange(string clientId, string code, string verifier) => new()
  {
    ["grant_type"] = "authorization_code",
    ["code"] = code,
    ["redirect_uri"] = Redirect,
    ["client_id"] = clientId,
    ["code_verifier"] = verifier,
    ["resource"] = Resource,
  };

  [Fact]
  public async Task AU16AWrongVerifierOrAReusedCodeIsInvalidGrant()
  {
    using var host = Host(containers);
    var user = await SignIn(host);
    var (clientId, code, verifier) = await Code(host, user);
    Assert.Equal("invalid_grant", (await TokenRequest(host, Exchange(clientId, code, Pkce().Verifier), HttpStatusCode.BadRequest))["error"]!.ToString());

    (clientId, code, verifier) = await Code(host, user);
    var first = await TokenRequest(host, Exchange(clientId, code, verifier));
    Assert.Equal("invalid_grant", (await TokenRequest(host, Exchange(clientId, code, verifier), HttpStatusCode.BadRequest))["error"]!.ToString());
    Assert.Equal(HttpStatusCode.Unauthorized, (await Rpc(host, first["access_token"]!.ToString(), "tools/list")).Status);
  }

  [Fact]
  public async Task AU17RefreshRotatesAndReuseRevokesTheGrant()
  {
    using var host = Host(containers);
    var user = await SignIn(host);
    var tokens = await Connect(host, user);
    var refresh = new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = tokens.Refresh, ["client_id"] = tokens.ClientId, ["resource"] = Resource };
    var rotated = await TokenRequest(host, refresh);
    Assert.NotEqual(tokens.Refresh, rotated["refresh_token"]!.ToString());
    Assert.Equal(HttpStatusCode.OK, (await Rpc(host, rotated["access_token"]!.ToString(), "tools/list")).Status);
    Assert.Equal("invalid_grant", (await TokenRequest(host, refresh, HttpStatusCode.BadRequest))["error"]!.ToString());
    Assert.Equal(HttpStatusCode.Unauthorized, (await Rpc(host, rotated["access_token"]!.ToString(), "tools/list")).Status);
  }

  [Fact]
  public async Task AU18RegistrationAndTokenEndpointsAreRateLimited()
  {
    using var host = Host(containers, services => { services.RemoveAll<OAuthLimits>(); services.AddSingleton(new OAuthLimits(RegisterPerHour: 2, TokenPerHour: 2)); });
    await RegisterClient(host);
    await RegisterClient(host);
    var (status, _) = await Register(host, new JsonObject { ["client_name"] = "x", ["redirect_uris"] = new JsonArray(Redirect), ["token_endpoint_auth_method"] = "none" });
    Assert.Equal(HttpStatusCode.TooManyRequests, status);
    var bogus = new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = "nope", ["client_id"] = "c" };
    using (await Form(Anonymous(host), "/oauth/token", bogus)) { }
    using (await Form(Anonymous(host), "/oauth/token", bogus)) { }
    using var limited = await Form(Anonymous(host), "/oauth/token", bogus);
    Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    Assert.NotNull(limited.Headers.RetryAfter);
  }

  [Fact]
  public async Task AU19AccessTokensExpireAfterAnHourAndRevocationIsImmediate()
  {
    using var host = Host(containers);
    var user = await SignIn(host);
    var tokens = await Connect(host, user);
    Assert.InRange(tokens.ExpiresIn, 3590, 3600);
    host.Time.Advance(TimeSpan.FromMinutes(61));
    Assert.Equal(HttpStatusCode.Unauthorized, (await Rpc(host, tokens.Access, "tools/list")).Status);

    var fresh = await Connect(host, user);
    using var revoked = await Form(Anonymous(host), "/oauth/revoke", new Dictionary<string, string> { ["token"] = fresh.Access, ["client_id"] = fresh.ClientId });
    Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
    Assert.Equal(HttpStatusCode.Unauthorized, (await Rpc(host, fresh.Access, "tools/list")).Status);
  }

  [Fact]
  public async Task AU20ARefreshForAnotherResourceIsAnInvalidTarget()
  {
    using var host = Host(containers);
    var user = await SignIn(host);
    var tokens = await Connect(host, user);
    var other = await TokenRequest(host, new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = tokens.Refresh, ["client_id"] = tokens.ClientId, ["resource"] = "https://other.example/mcp" }, HttpStatusCode.BadRequest);
    Assert.Equal("invalid_target", other["error"]!.ToString());
  }

  [Fact]
  public async Task AU21TheDecisionNeedsCsrfAVerifiedAddressAndASmallBody()
  {
    using var host = Host(containers);
    var parameters = AuthorizeParameters(await RegisterClient(host), Pkce().Challenge);
    var user = await SignIn(host);
    var body = P07User.Json(new JsonObject { ["clientId"] = parameters["client_id"], ["redirectUri"] = Redirect, ["scope"] = Scopes, ["resource"] = Resource, ["codeChallenge"] = parameters["code_challenge"], ["decision"] = "approve" });
    (await user.Api.Send(HttpMethod.Post, "/api/v1/oauth/consent", body, withCsrf: false)).AssertProblem(403, "csrf_token_invalid");
    var unverified = await SignIn(host, verified: false);
    (await Decide(unverified, parameters, "approve")).AssertProblem(403, "email_not_verified");
    var large = new StringContent(new JsonObject { ["clientId"] = new string('x', 17_000) }.ToJsonString(), Encoding.UTF8, "application/json");
    (await user.Api.Send(HttpMethod.Post, "/api/v1/oauth/consent", large)).AssertProblem(413, "payload_too_large");
  }

  /// <summary>AU-23 (review R1): a client that did not register `refresh_token` gets no refresh token and cannot use the grant.</summary>
  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public async Task AU23RefreshTokensOnlyForClientsThatRegisteredTheGrant(bool omitGrantTypes)
  {
    using var host = Host(containers);
    var user = await SignIn(host);
    var metadata = new JsonObject { ["client_name"] = "Code only", ["redirect_uris"] = new JsonArray(Redirect), ["token_endpoint_auth_method"] = "none" };
    if (!omitGrantTypes) metadata["grant_types"] = new JsonArray("authorization_code");
    var (status, registered) = await Register(host, metadata);
    Assert.Equal(HttpStatusCode.Created, status);
    Assert.Equal(["authorization_code"], registered!["grant_types"]!.AsArray().Select(g => g!.ToString()));
    var clientId = registered["client_id"]!.ToString();
    var (verifier, challenge) = Pkce();
    var parameters = AuthorizeParameters(clientId, challenge);
    Assert.Equal(204, (await Decide(user, parameters, "approve")).Code);
    using var second = await SecondPass(user, parameters);
    var json = await TokenRequest(host, Exchange(clientId, RedirectQuery(second)["code"], verifier));
    Assert.Null(json["refresh_token"]);
    Assert.Equal(HttpStatusCode.OK, (await Rpc(host, json["access_token"]!.ToString(), "tools/list")).Status);
  }

  /// <summary>
  /// AU-24 (DD-MCP-39): a real Claude client asks for `offline_access` beside the resource scopes, as the server
  /// metadata advertises it. The consent page must describe the request, and the approved flow must end in tokens
  /// with a refresh token; `offline_access` is not a resource scope and is not shown.
  /// </summary>
  [Fact]
  public async Task AU24OfflineAccessInTheRequestIsAccepted()
  {
    using var host = Host(containers);
    var user = await SignIn(host);
    var clientId = await RegisterClient(host);
    var (verifier, challenge) = Pkce();
    var parameters = AuthorizeParameters(clientId, challenge, scope: "resumes:read resumes:write offline_access");
    using (var first = await Authorize(Anonymous(host), parameters)) Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
    var described = await user.Api.Get("/api/v1/oauth/consent?" + Query(parameters.Where(p => p.Key is not ("response_type" or "state")).ToDictionary()));
    Assert.Equal(200, described.Code);
    described.AssertValid("OAuthConsentRequest");
    Assert.Equal(["resumes:read", "resumes:write"], described.Json["scopes"]!.AsArray().Select(s => s!.ToString()));
    Assert.Equal(204, (await Decide(user, parameters, "approve")).Code);
    using var second = await SecondPass(user, parameters);
    var json = await TokenRequest(host, Exchange(clientId, RedirectQuery(second)["code"], verifier));
    Assert.False(string.IsNullOrEmpty(json["refresh_token"]?.ToString()));
    Assert.Equal(HttpStatusCode.OK, (await Rpc(host, json["access_token"]!.ToString(), "tools/list")).Status);
  }

  [Fact]
  public async Task AU22ATokenOfAnAccountPendingDeletionIsRejected()
  {
    using var host = Host(containers);
    var user = await SignIn(host);
    var tokens = await Connect(host, user);
    Assert.True(await host.Services.GetRequiredService<IAccountStore>().TryMarkDeletionRequestedAsync(user.Id, host.Time.UtcNow, Ct));
    Assert.Equal(HttpStatusCode.Unauthorized, (await Rpc(host, tokens.Access, "tools/list")).Status);
  }
}
