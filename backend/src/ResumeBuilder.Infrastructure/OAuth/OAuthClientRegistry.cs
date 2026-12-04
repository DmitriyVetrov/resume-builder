using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using OpenIddict.Abstractions;
using ResumeBuilder.Application.Accounts;
using ResumeBuilder.Application.OAuth;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace ResumeBuilder.Infrastructure.OAuth;

/// <summary>
/// DD-MCP-17: Dynamic Client Registration (RFC 7591) for public clients only: `none` authentication, the code and
/// refresh grants, the `code` response type, and at most five exact redirect URIs that are `https` or loopback `http`
/// (RFC 8252). Every registered client must use PKCE and may ask only for this server's resource and scopes.
/// </summary>
public sealed class OAuthClientRegistry(IOpenIddictApplicationManager applications, OAuthSettings settings, IClock clock)
{
  public const string RegisteredAt = "registered_at";
  private const int MaxRedirects = 5;
  private const int MaxName = 200;
  private static readonly string[] Grants = [GrantTypes.AuthorizationCode, GrantTypes.RefreshToken];

  public sealed record Outcome(int Status, JsonObject Body);

  private static Outcome Error(string error, string description) => new(400, new JsonObject { ["error"] = error, ["error_description"] = description });

  public async Task<Outcome> RegisterAsync(JsonElement metadata, CancellationToken cancellationToken)
  {
    if (metadata.ValueKind != JsonValueKind.Object) return Error("invalid_client_metadata", "The body must be a JSON object.");
    var redirects = Strings(metadata, "redirect_uris");
    if (redirects is null || redirects.Length is 0 or > MaxRedirects) return Error("invalid_redirect_uri", $"Between 1 and {MaxRedirects} redirect URIs are required.");
    if (redirects.Any(r => !AllowedRedirect(r))) return Error("invalid_redirect_uri", "Redirect URIs must be https, or http on a loopback address, without a fragment.");
    var method = metadata.TryGetProperty("token_endpoint_auth_method", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : ClientAuthenticationMethods.None;
    if (method != ClientAuthenticationMethods.None) return Error("invalid_client_metadata", "Only public clients (token_endpoint_auth_method \"none\") can register.");
    var grants = Strings(metadata, "grant_types") ?? [GrantTypes.AuthorizationCode];
    if (grants.Length == 0 || grants.Any(g => !Grants.Contains(g))) return Error("invalid_client_metadata", "Only the authorization_code and refresh_token grants are supported.");
    var responses = Strings(metadata, "response_types") ?? [ResponseTypes.Code];
    if (responses is not [ResponseTypes.Code]) return Error("invalid_client_metadata", "Only the code response type is supported.");
    string? applicationType = null;
    if (metadata.TryGetProperty("application_type", out var type))
    {
      applicationType = type.ValueKind == JsonValueKind.String ? type.GetString() : null;
      if (applicationType is not (ApplicationTypes.Web or ApplicationTypes.Native)) return Error("invalid_client_metadata", "application_type must be web or native.");
    }
    var name = metadata.TryGetProperty("client_name", out var n) && n.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(n.GetString()) ? n.GetString()!.Trim() : "Unnamed client";
    if (name.Length > MaxName) name = name[..MaxName];

    var now = clock.UtcNow;
    var clientId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
    var descriptor = new OpenIddictApplicationDescriptor
    {
      ClientId = clientId,
      ClientType = ClientTypes.Public,
      ApplicationType = applicationType,
      DisplayName = name,
      Permissions =
      {
        Permissions.Endpoints.Authorization, Permissions.Endpoints.Token, Permissions.Endpoints.Revocation,
        Permissions.GrantTypes.AuthorizationCode, Permissions.ResponseTypes.Code,
        Permissions.Prefixes.Scope + OAuthScopes.Read, Permissions.Prefixes.Scope + OAuthScopes.Write,
      },
      Requirements = { Requirements.Features.ProofKeyForCodeExchange },
    };
    // Review R1: the stored permissions are exactly the registered grants; only a refresh-token client may get one.
    if (grants.Contains(GrantTypes.RefreshToken))
    {
      descriptor.Permissions.Add(Permissions.GrantTypes.RefreshToken);
      descriptor.Permissions.Add(Permissions.Prefixes.Scope + Scopes.OfflineAccess);
    }
    descriptor.AddResourcePermissions(settings.Resource);
    foreach (var redirect in redirects) descriptor.RedirectUris.Add(new Uri(redirect));
    descriptor.Properties[RegisteredAt] = JsonSerializer.SerializeToElement(now.ToUnixTimeSeconds());
    await applications.CreateAsync(descriptor, cancellationToken);

    var body = new JsonObject
    {
      ["client_id"] = clientId,
      ["client_id_issued_at"] = now.ToUnixTimeSeconds(),
      ["client_name"] = name,
      ["redirect_uris"] = new JsonArray([.. redirects.Select(r => (JsonNode)r)]),
      ["grant_types"] = new JsonArray([.. grants.Select(g => (JsonNode)g)]),
      ["response_types"] = new JsonArray((JsonNode)ResponseTypes.Code),
      ["token_endpoint_auth_method"] = ClientAuthenticationMethods.None,
    };
    if (applicationType is not null) body["application_type"] = applicationType;
    return new Outcome(201, body);
  }

  private static string[]? Strings(JsonElement metadata, string name) =>
    metadata.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array && value.EnumerateArray().All(v => v.ValueKind == JsonValueKind.String)
      ? [.. value.EnumerateArray().Select(v => v.GetString()!)]
      : null;

  private static bool AllowedRedirect(string value)
  {
    if (value.Length > 2048 || !Uri.TryCreate(value, UriKind.Absolute, out var uri) || value.Contains('#', StringComparison.Ordinal)) return false;
    if (uri.Scheme == Uri.UriSchemeHttps) return !string.IsNullOrEmpty(uri.Host);
    return uri.Scheme == Uri.UriSchemeHttp && (uri.IsLoopback || uri.Host is "localhost" or "127.0.0.1" or "[::1]");
  }
}
