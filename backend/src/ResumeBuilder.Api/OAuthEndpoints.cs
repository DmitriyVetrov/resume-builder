using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using OpenIddict.Validation.AspNetCore;
using ResumeBuilder.Application.Accounts;
using ResumeBuilder.Application.OAuth;
using ResumeBuilder.Infrastructure.OAuth;
using ResumeBuilder.Mcp;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace ResumeBuilder.Api;

/// <summary>
/// ADR-056 §3 and DD-MCP-19: the authorization server's own routes (registration, the two-pass authorize endpoint,
/// resource metadata), the consent and connected-apps operations of contract 1.3.0, and the bearer gate on `/mcp`.
/// Bearer tokens count only on `/mcp`; every `/api/v1` operation keeps the session cookie and CSRF (AC-MCP-02).
/// </summary>
internal static partial class OAuthEndpoints
{
  private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
  private static readonly TimeSpan DecisionLifetime = TimeSpan.FromMinutes(5);
  private const int MaxDecisionBody = 16 * 1024;
  private const int MaxMcpBody = 1_048_576;

  [GeneratedRegex("^[A-Za-z0-9_-]{43,128}$")]
  private static partial Regex Challenge();

  public static void MapOAuthEndpoints(this WebApplication app)
  {
    app.MapPost("/oauth/register", Register).ExcludeFromDescription();
    app.MapGet("/oauth/authorize", Authorize).ExcludeFromDescription();
    app.MapGet("/.well-known/oauth-protected-resource/mcp", ResourceMetadata).ExcludeFromDescription();
    app.MapMcp("/mcp").ExcludeFromDescription();
    Describe(app.MapGet("/api/v1/oauth/consent", DescribeConsent), "getOAuthConsent", 200, 400, 401, 429);
    Describe(app.MapPost("/api/v1/oauth/consent", DecideConsent), "decideOAuthConsent", 204, 400, 401, 403, 413, 415, 429);
    Describe(app.MapGet("/api/v1/account/connected-apps", ListApps), "listConnectedApps", 200, 401, 429);
    Describe(app.MapDelete("/api/v1/account/connected-apps/{connectedAppId}", RevokeApp), "revokeConnectedApp", 204, 401, 403, 404, 429);
  }

  private static void Describe(RouteHandlerBuilder route, string name, int success, params int[] errors)
  {
    route.WithName(name).WithTags("Connections");
    if (success == 200) route.Produces(success, contentType: "application/json");
    else route.Produces(success);
    foreach (var status in errors) route.Produces(status, contentType: "application/problem+json");
    route.Produces(500, contentType: "application/problem+json");
  }

  // ---------------------------------------------------------------- pipeline pieces

  /// <summary>DD-MCP-24: `oauth-register` per client address and `oauth-token` per client, before OpenIddict sees the request.</summary>
  public static void UseOAuthRateLimits(this WebApplication app) => app.Use(async (ctx, next) =>
  {
    var path = ctx.Request.Path.Value ?? "";
    if (HttpMethods.IsPost(ctx.Request.Method) && path is "/oauth/register" or "/oauth/token" or "/oauth/revoke")
    {
      var limits = ctx.RequestServices.GetRequiredService<OAuthLimits>();
      var clock = ctx.RequestServices.GetRequiredService<IClock>();
      string key;
      int limit;
      if (path == "/oauth/register") { key = "register:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown"); limit = limits.RegisterPerHour; }
      else
      {
        var client = ctx.Request.HasFormContentType ? (await ctx.Request.ReadFormAsync(ctx.RequestAborted))["client_id"].ToString() : "";
        key = "token:" + (client.Length is > 0 and <= 64 ? client : ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        limit = limits.TokenPerHour;
      }
      if (ctx.RequestServices.GetRequiredService<OAuthRateCounter>().Hit(key, clock.UtcNow, limit) is { } wait)
      {
        ctx.Response.Headers.RetryAfter = wait.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await ProblemWriter.Write(ctx, 429, "Too many requests", "rate_limited", ctx.RequestAborted);
        return;
      }
    }
    await next(ctx);
  });

  /// <summary>The bearer gate of `/mcp`: an OpenIddict-validated token for this resource, of a live account, else 401 pointing to the resource metadata.</summary>
  public static void UseMcpBearer(this WebApplication app) => app.UseWhen(ctx => ctx.Request.Path.StartsWithSegments("/mcp", StringComparison.Ordinal), branch => branch.Use(async (ctx, next) =>
  {
    var settings = ctx.RequestServices.GetRequiredService<OAuthSettings>();
    var presented = ctx.Request.Headers.Authorization.Count > 0;
    var result = await ctx.AuthenticateAsync(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
    Guid account = Guid.Empty;
    var valid = result.Succeeded && result.Principal is { } principal && Guid.TryParse(principal.GetClaim(Claims.Subject), out account)
      && principal.GetAudiences().Contains(settings.Resource, StringComparer.Ordinal);
    if (valid && await ctx.RequestServices.GetRequiredService<IAccountStore>().FindByIdAsync(account, ctx.RequestAborted) is not { DeletionRequestedAt: null }) valid = false;
    if (!valid)
    {
      ctx.Response.StatusCode = 401;
      ctx.Response.Headers.WWWAuthenticate = $"Bearer resource_metadata=\"{settings.ResourceMetadata}\"" + (presented ? ", error=\"invalid_token\"" : "");
      return;
    }
    if (ctx.Request.ContentLength > MaxMcpBody) { await ProblemWriter.Write(ctx, 413, "Payload too large", "payload_too_large", ctx.RequestAborted); return; }
    var claims = new List<Claim> { new(McpClaims.Subject, account.ToString()) };
    claims.AddRange(result.Principal!.GetScopes().Where(OAuthScopes.All.Contains).Select(scope => new Claim(McpClaims.Scope, scope)));
    ctx.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "mcp-bearer"));
    await next(ctx);
  }));

  // ---------------------------------------------------------------- protocol routes

  private static readonly string[] Scopes = [OAuthScopes.Read, OAuthScopes.Write];
  private static readonly string[] BearerMethods = ["header"];

  private static IResult ResourceMetadata(OAuthSettings settings) => Results.Json(new Dictionary<string, object>
  {
    ["resource"] = settings.Resource,
    ["authorization_servers"] = new[] { settings.Issuer },
    ["scopes_supported"] = Scopes,
    ["bearer_methods_supported"] = BearerMethods,
    ["resource_name"] = "Resumiser",
  });

  private static async Task Register(HttpContext ctx, OAuthClientRegistry registry, OAuthIndexes indexes)
  {
    await indexes.EnsureAsync(ctx.RequestAborted);
    JsonElement metadata;
    try
    {
      using var document = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
      metadata = document.RootElement.Clone();
    }
    catch (JsonException)
    {
      ctx.Response.StatusCode = 400;
      await ctx.Response.WriteAsJsonAsync(new { error = "invalid_client_metadata", error_description = "The body must be JSON." }, ctx.RequestAborted);
      return;
    }
    var outcome = await registry.RegisterAsync(metadata, ctx.RequestAborted);
    ctx.Response.StatusCode = outcome.Status;
    ctx.Response.Headers.CacheControl = "no-store";
    await ctx.Response.WriteAsync(outcome.Body.ToJsonString(), ctx.RequestAborted);
  }

  /// <summary>
  /// DD-MCP-19. OpenIddict has already checked the client, the exact redirect URI and PKCE. Pass 1 (no session: the
  /// client's redirect is cross-site and the cookie is `SameSite=Strict`) goes to the consent page; pass 2 consumes the
  /// matching decision: approve signs in and OpenIddict issues the code, deny returns `access_denied`.
  /// </summary>
  private static async Task<IResult> Authorize(HttpContext ctx, IAccountUseCases useCases, IAccountStore accounts, IConsentDecisionStore decisions, IClock clock,
    OAuthSettings settings, IOpenIddictApplicationManager applications, IOpenIddictAuthorizationManager authorizations)
  {
    var request = ctx.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("Not an OpenIddict request.");
    var resources = request.GetResources();
    if (resources is not [var resource] || resource != settings.Resource)
      return Forbid(Errors.InvalidTarget, "The resource must be this server's MCP endpoint.");
    var consent = Results.Redirect("/oauth/consent" + ctx.Request.QueryString);
    if (await AccountEndpoints.Current(ctx, useCases, accounts) is not { } current || current.Account.EmailVerifiedAt is null) return consent;
    var decision = await decisions.ConsumeAsync(current.Account.Id, request.ClientId!, request.RedirectUri!, OAuthScopes.Normalize(request.Scope), resource, request.CodeChallenge ?? "", clock.UtcNow, ctx.RequestAborted);
    if (decision is null) return consent;
    if (decision == false) return Forbid(Errors.AccessDenied, "The user denied the request.");

    var application = await applications.FindByClientIdAsync(request.ClientId!, ctx.RequestAborted) ?? throw new InvalidOperationException("The client disappeared.");
    var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme, Claims.Name, Claims.Role);
    identity.SetClaim(Claims.Subject, current.Account.Id.ToString());
    // DD-MCP-12: the grant includes a rotating refresh token, which OpenIddict issues for `offline_access` only.
    // Review R1: only for a client that registered the refresh grant.
    var refresh = await applications.HasPermissionAsync(application, Permissions.GrantTypes.RefreshToken, ctx.RequestAborted);
    identity.SetScopes(refresh ? [.. OAuthScopes.Parse(request.Scope), OpenIddictConstants.Scopes.OfflineAccess] : OAuthScopes.Parse(request.Scope));
    identity.SetResources(resource);
    var authorization = await authorizations.CreateAsync(new ClaimsPrincipal(identity), current.Account.Id.ToString(),
      (await applications.GetIdAsync(application, ctx.RequestAborted))!, AuthorizationTypes.Permanent, identity.GetScopes(), ctx.RequestAborted);
    identity.SetAuthorizationId(await authorizations.GetIdAsync(authorization, ctx.RequestAborted));
    identity.SetDestinations(_ => [Destinations.AccessToken]);
    return Results.SignIn(new ClaimsPrincipal(identity), properties: null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
  }

  private static IResult Forbid(string error, string description) => Results.Forbid(new AuthenticationProperties(new Dictionary<string, string?>
  {
    [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
    [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
  }), [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);

  // ---------------------------------------------------------------- consent (session)

  private sealed record Checked(string ClientId, string ClientName, string RedirectHost, string[] Scopes, string Resource);

  /// <summary>What the authorize endpoint would accept: a registered client, its exact redirect URI, PKCE `S256`, known scopes, this resource.</summary>
  private static async Task<Checked?> Check(IOpenIddictApplicationManager applications, OAuthSettings settings, string? clientId, string? redirectUri, string? scope, string? resource,
    string? challenge, string? method, CancellationToken cancellationToken)
  {
    if (string.IsNullOrEmpty(clientId) || clientId.Length > 200 || string.IsNullOrEmpty(redirectUri) || method != CodeChallengeMethods.Sha256 || challenge is null || !Challenge().IsMatch(challenge)) return null;
    if (resource != settings.Resource) return null;
    var scopes = OAuthScopes.Parse(scope);
    if (scopes.Length == 0 || scopes.Any(s => !OAuthScopes.All.Contains(s))) return null;
    var application = await applications.FindByClientIdAsync(clientId, cancellationToken);
    if (application is null) return null;
    var redirects = await applications.GetRedirectUrisAsync(application, cancellationToken);
    if (!redirects.Contains(redirectUri, StringComparer.Ordinal)) return null;
    return new Checked(clientId, await applications.GetDisplayNameAsync(application, cancellationToken) ?? "Unnamed client", new Uri(redirectUri).Host, scopes, resource);
  }

  private static Task Invalid(HttpContext ctx) => ProblemWriter.Write(ctx, 400, "Invalid authorization request", "oauth_request_invalid", ctx.RequestAborted);

  private static async Task DescribeConsent(HttpContext ctx, IAccountUseCases useCases, IAccountStore accounts, IOpenIddictApplicationManager applications, OAuthSettings settings)
  {
    if (await AccountEndpoints.Current(ctx, useCases, accounts) is null) { await ProblemWriter.Write(ctx, 401, "Authentication required", "unauthenticated", ctx.RequestAborted); return; }
    var q = ctx.Request.Query;
    var request = await Check(applications, settings, q["client_id"], q["redirect_uri"], q["scope"], q["resource"], q["code_challenge"], q["code_challenge_method"], ctx.RequestAborted);
    if (request is null) { await Invalid(ctx); return; }
    AccountEndpoints.NoStore(ctx);
    await ctx.Response.WriteAsJsonAsync(new { clientId = request.ClientId, clientName = request.ClientName, redirectHost = request.RedirectHost, scopes = request.Scopes, resource = request.Resource }, JsonOptions, ctx.RequestAborted);
  }

  private static readonly string[] DecisionFields = ["clientId", "redirectUri", "scope", "resource", "codeChallenge", "decision"];

  private static async Task DecideConsent(HttpContext ctx, IAccountUseCases useCases, IAccountStore accounts, IOpenIddictApplicationManager applications, OAuthSettings settings,
    IConsentDecisionStore decisions, IClock clock, OAuthIndexes indexes)
  {
    if (await AccountEndpoints.Current(ctx, useCases, accounts) is not { } current) { await ProblemWriter.Write(ctx, 401, "Authentication required", "unauthenticated", ctx.RequestAborted); return; }
    if (!await AccountEndpoints.CheckCsrf(ctx)) return;
    if (current.Account.EmailVerifiedAt is null) { await ProblemWriter.Write(ctx, 403, "Email not verified", "email_not_verified", ctx.RequestAborted); return; }
    if (!ctx.Request.HasJsonContentType()) { await ProblemWriter.Write(ctx, 415, "Unsupported media type", "unsupported_media_type", ctx.RequestAborted); return; }
    var body = await ReadBody(ctx);
    if (body is null) return;
    var value = body.Value;
    string? Field(string name) => value.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;
    var decision = Field("decision");
    if (value.EnumerateObject().Any(p => !DecisionFields.Contains(p.Name, StringComparer.Ordinal)) || DecisionFields.Any(f => Field(f) is null) || decision is not ("approve" or "deny"))
    {
      await ProblemWriter.Write(ctx, 400, "Validation failed", "validation_failed", ctx.RequestAborted);
      return;
    }
    var request = await Check(applications, settings, Field("clientId"), Field("redirectUri"), Field("scope"), Field("resource"), Field("codeChallenge"), CodeChallengeMethods.Sha256, ctx.RequestAborted);
    if (request is null) { await Invalid(ctx); return; }
    await indexes.EnsureAsync(ctx.RequestAborted);
    await decisions.SaveAsync(new ConsentDecision(current.Account.Id, request.ClientId, Field("redirectUri")!, string.Join(' ', request.Scopes), request.Resource, Field("codeChallenge")!,
      decision == "approve", clock.UtcNow + DecisionLifetime), ctx.RequestAborted);
    ctx.Response.StatusCode = 204;
  }

  private static async Task<JsonElement?> ReadBody(HttpContext ctx)
  {
    using var stream = new MemoryStream();
    var buffer = new byte[4096];
    int count;
    while ((count = await ctx.Request.Body.ReadAsync(buffer, ctx.RequestAborted)) > 0)
    {
      if (stream.Length + count > MaxDecisionBody) { await ProblemWriter.Write(ctx, 413, "Payload too large", "payload_too_large", ctx.RequestAborted); return null; }
      stream.Write(buffer, 0, count);
    }
    try
    {
      using var document = JsonDocument.Parse(stream.ToArray());
      if (document.RootElement.ValueKind == JsonValueKind.Object) return document.RootElement.Clone();
    }
    catch (JsonException) { }
    await ProblemWriter.Write(ctx, 400, "Malformed request", "malformed_request", ctx.RequestAborted);
    return null;
  }

  // ---------------------------------------------------------------- connected apps (session)

  private static async Task ListApps(HttpContext ctx, IAccountUseCases useCases, IAccountStore accounts, IOAuthGrants grants)
  {
    if (await AccountEndpoints.Current(ctx, useCases, accounts) is not { } current) { await ProblemWriter.Write(ctx, 401, "Authentication required", "unauthenticated", ctx.RequestAborted); return; }
    AccountEndpoints.NoStore(ctx);
    var items = await grants.ListAsync(current.Account.Id, ctx.RequestAborted);
    await ctx.Response.WriteAsJsonAsync(new { items = items.Select(App) }, JsonOptions, ctx.RequestAborted);
  }

  internal static object App(ConnectedApp app) => new { id = app.Id, clientName = app.ClientName, redirectHost = app.RedirectHost, scopes = app.Scopes, connectedAt = app.ConnectedAt };

  private static async Task RevokeApp(HttpContext ctx, string connectedAppId, IAccountUseCases useCases, IAccountStore accounts, IOAuthGrants grants)
  {
    if (await AccountEndpoints.Current(ctx, useCases, accounts) is not { } current) { await ProblemWriter.Write(ctx, 401, "Authentication required", "unauthenticated", ctx.RequestAborted); return; }
    if (!await AccountEndpoints.CheckCsrf(ctx)) return;
    if (!await grants.RevokeAsync(current.Account.Id, connectedAppId, ctx.RequestAborted)) { await ProblemWriter.Write(ctx, 404, "Not found", "not_found", ctx.RequestAborted); return; }
    ctx.Response.StatusCode = 204;
  }
}
