using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Validation;
using ResumeBuilder.Application.Accounts;
using ResumeBuilder.Application.Mcp;
using ResumeBuilder.Application.OAuth;
using ResumeBuilder.Infrastructure.Mcp;

namespace ResumeBuilder.Infrastructure.OAuth;

/// <summary>DD-MCP-25: the public base of the application; the issuer is this base and the protected resource is `{base}/mcp`.</summary>
public sealed record OAuthSettings(Uri PublicBase)
{
  public string Issuer => PublicBase.AbsoluteUri.TrimEnd('/');
  public string Resource => Issuer + "/mcp";
  public string ResourceMetadata => Issuer + "/.well-known/oauth-protected-resource/mcp";
}

/// <summary>
/// ADR-056 §3: OpenIddict as the authorization server, with its MongoDB stores, PKCE `S256` only, resource indicators,
/// opaque reference tokens in the Data Protection format over the API's key ring (DD-MCP-20), and local validation with
/// authorization entry checks, so a revoked grant stops its tokens at once.
/// </summary>
public static class OAuthSetup
{
  private static OpenIddictParameter List(params string[] values) => new(System.Text.Json.JsonSerializer.SerializeToElement(values));

  public const string Database = "resumebuilder";

  public static void AddResumiserOAuth(this IServiceCollection services, string connection, OAuthSettings settings, bool production)
  {
    ArgumentNullException.ThrowIfNull(settings);
    var database = new MongoClient(connection).GetDatabase(Database).WithWriteConcern(WriteConcern.WMajority);
    services.AddSingleton(settings);
    services.AddSingleton<OAuthRateCounter>();
    services.AddSingleton<IConsentDecisionStore>(_ => new MongoConsentDecisionStore(connection));
    services.AddSingleton<IFingerprintStore>(_ => new MongoFingerprintStore(connection));
    services.AddSingleton<OAuthIndexes>(_ => new OAuthIndexes(database));
    services.AddScoped<OpenIddictGrants>();
    services.AddSingleton<IOAuthGrants, ScopedOAuthGrants>();
    services.AddSingleton<IAccountOwnedDataPurger, OAuthAccountPurger>();
    services.AddSingleton<OAuthClientCleanupJob>();
    services.AddScoped<OAuthClientRegistry>();

    services.AddOpenIddict()
      .AddCore(core => core.UseMongoDb().UseDatabase(database))
      .AddServer(server =>
      {
        server.SetIssuer(new Uri(settings.Issuer + "/"));
        server.SetAuthorizationEndpointUris("oauth/authorize")
          .SetTokenEndpointUris("oauth/token")
          .SetRevocationEndpointUris("oauth/revoke")
          .SetConfigurationEndpointUris(".well-known/oauth-authorization-server");
        server.AllowAuthorizationCodeFlow().AllowRefreshTokenFlow();
        // PKCE is required globally and per client (OAuthClientRegistry). OpenIddict answers a missing or `plain` challenge,
        // and a foreign resource, with a 400 naming the error rather than an error redirect (DD-MCP-36).
        server.RequireProofKeyForCodeExchange();
        server.RegisterScopes(OAuthScopes.Read, OAuthScopes.Write, OpenIddictConstants.Scopes.OfflineAccess);
        server.RegisterResources(settings.Resource);
        server.SetAuthorizationCodeLifetime(TimeSpan.FromMinutes(5))
          .SetAccessTokenLifetime(TimeSpan.FromHours(1))
          .SetRefreshTokenLifetime(TimeSpan.FromDays(30))
          // DD-MCP-12: a redeemed refresh token is never accepted again; reuse revokes the grant's tokens.
          .SetRefreshTokenReuseLeeway(TimeSpan.Zero);
        server.UseReferenceAccessTokens().UseReferenceRefreshTokens();
        server.UseDataProtection();
        // Required by OpenIddict for JWTs this server never issues (no identity tokens: there is no `openid` scope).
        server.AddEphemeralSigningKey().AddEphemeralEncryptionKey();
        var aspnet = server.UseAspNetCore().EnableAuthorizationEndpointPassthrough();
        if (!production) aspnet.DisableTransportSecurityRequirement();
        // The discovery document describes this server only: public clients, the code flow, S256, DCR (DD-MCP-17, DD-MCP-31).
        server.AddEventHandler<OpenIddictServerEvents.ApplyConfigurationResponseContext>(handler => handler
          .UseInlineHandler(context =>
          {
            var response = context.Response;
            response["registration_endpoint"] = settings.Issuer + "/oauth/register";
            response[OpenIddictConstants.Metadata.AuthorizationResponseIssParameterSupported] = true;
            response[OpenIddictConstants.Metadata.TokenEndpointAuthMethodsSupported] = List(OpenIddictConstants.ClientAuthenticationMethods.None);
            response[OpenIddictConstants.Metadata.RevocationEndpointAuthMethodsSupported] = List(OpenIddictConstants.ClientAuthenticationMethods.None);
            response[OpenIddictConstants.Metadata.ResponseTypesSupported] = List(OpenIddictConstants.ResponseTypes.Code);
            response[OpenIddictConstants.Metadata.CodeChallengeMethodsSupported] = List(OpenIddictConstants.CodeChallengeMethods.Sha256);
            response[OpenIddictConstants.Metadata.GrantTypesSupported] = List(OpenIddictConstants.GrantTypes.AuthorizationCode, OpenIddictConstants.GrantTypes.RefreshToken);
            return default;
          })
          .SetOrder(int.MinValue + 100_000)
          .SetType(OpenIddictServerHandlerType.Custom));
      })
      .AddValidation(validation =>
      {
        validation.UseLocalServer();
        validation.UseAspNetCore();
        validation.UseDataProtection();
        validation.EnableAuthorizationEntryValidation();
        validation.AddAudiences(settings.Resource);
      });

    services.AddOptions<OpenIddictServerOptions>().Configure<IClock>((options, clock) =>
    {
      options.TimeProvider = new AccountTimeProvider(clock);
      options.CodeChallengeMethods.Remove(OpenIddictConstants.CodeChallengeMethods.Plain);
    });
    services.AddOptions<OpenIddictValidationOptions>().Configure<IClock>((options, clock) => options.TimeProvider = new AccountTimeProvider(clock));
    services.AddOptions<OpenIddict.Core.OpenIddictCoreOptions>().Configure<IClock>((options, clock) => options.TimeProvider = new AccountTimeProvider(clock));
  }
}
