namespace ResumeBuilder.Application.OAuth;

/// <summary>A grant the user gave an AI client (ADR-056 §3): one OAuth authorization. No token is ever part of it.</summary>
public sealed record ConnectedApp(string Id, string ClientName, string RedirectHost, IReadOnlyList<string> Scopes, DateTimeOffset ConnectedAt);

/// <summary>The user's grants: list and revoke (connected apps), revoke all (password change or reset, deletion), purge (DD-MCP-23).</summary>
public interface IOAuthGrants
{
  Task<IReadOnlyList<ConnectedApp>> ListAsync(Guid accountId, CancellationToken cancellationToken);
  /// <summary>False when the grant does not exist or belongs to someone else.</summary>
  Task<bool> RevokeAsync(Guid accountId, string grantId, CancellationToken cancellationToken);
  Task RevokeAllAsync(Guid accountId, CancellationToken cancellationToken);
}

/// <summary>DD-MCP-19: the consent page's decision, bound to the exact authorization request, for one use within 5 minutes.</summary>
public sealed record ConsentDecision(Guid AccountId, string ClientId, string RedirectUri, string Scope, string Resource, string CodeChallenge, bool Approved, DateTimeOffset ExpiresAt);

public interface IConsentDecisionStore
{
  Task SaveAsync(ConsentDecision decision, CancellationToken cancellationToken);
  /// <summary>Takes the matching unexpired decision and deletes it; null when there is none.</summary>
  Task<bool?> ConsumeAsync(Guid accountId, string clientId, string redirectUri, string scope, string resource, string codeChallenge, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>Normalised scope strings, so a decision and its request compare equal whatever the order.</summary>
public static class OAuthScopes
{
  public const string Read = "resumes:read";
  public const string Write = "resumes:write";
  public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal) { Read, Write };

  /// <summary>`offline_access` is not a resource scope: whether a refresh token is issued depends on the client's registered grant (DD-MCP-39).</summary>
  public const string OfflineAccess = "offline_access";

  public static string[] Parse(string? scope) => [.. (scope ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(s => s != OfflineAccess).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
  public static string Normalize(string? scope) => string.Join(' ', Parse(scope));
}
