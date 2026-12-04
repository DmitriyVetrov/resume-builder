using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using OpenIddict.Abstractions;
using ResumeBuilder.Application.Accounts;
using ResumeBuilder.Application.Mcp;
using ResumeBuilder.Application.OAuth;

namespace ResumeBuilder.Infrastructure.OAuth;

/// <summary>DD-MCP-19: one-time consent decisions, 5 minutes, owner-scoped.</summary>
public sealed class MongoConsentDecisionStore(string connection) : IConsentDecisionStore
{
  private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;
  private readonly IMongoCollection<BsonDocument> rows = new MongoClient(connection).GetDatabase(OAuthSetup.Database).WithWriteConcern(WriteConcern.WMajority).GetCollection<BsonDocument>("oauth_consent_decisions");

  public Task SaveAsync(ConsentDecision decision, CancellationToken cancellationToken)
  {
    ArgumentNullException.ThrowIfNull(decision);
    return rows.InsertOneAsync(new BsonDocument
    {
      ["_id"] = Guid.NewGuid().ToString(),
      ["accountId"] = decision.AccountId.ToString(),
      ["clientId"] = decision.ClientId,
      ["redirectUri"] = decision.RedirectUri,
      ["scope"] = OAuthScopes.Normalize(decision.Scope),
      ["resource"] = decision.Resource,
      ["codeChallenge"] = decision.CodeChallenge,
      ["approved"] = decision.Approved,
      ["expiresAt"] = decision.ExpiresAt.UtcDateTime,
    }, cancellationToken: cancellationToken);
  }

  public async Task<bool?> ConsumeAsync(Guid accountId, string clientId, string redirectUri, string scope, string resource, string codeChallenge, DateTimeOffset now, CancellationToken cancellationToken)
  {
    var filter = F.Eq("accountId", accountId.ToString()) & F.Eq("clientId", clientId) & F.Eq("redirectUri", redirectUri) & F.Eq("scope", OAuthScopes.Normalize(scope))
      & F.Eq("resource", resource) & F.Eq("codeChallenge", codeChallenge) & F.Gt("expiresAt", now.UtcDateTime);
    var row = await rows.FindOneAndDeleteAsync(filter, cancellationToken: cancellationToken);
    return row is null ? null : row["approved"].AsBoolean;
  }

  public Task DeleteForAccountAsync(Guid accountId, CancellationToken cancellationToken) => rows.DeleteManyAsync(F.Eq("accountId", accountId.ToString()), cancellationToken);
}

/// <summary>Indexes of MCP-01's own collections and OpenIddict's, created once per process.</summary>
public sealed class OAuthIndexes(IMongoDatabase database)
{
  private int created;

  public async Task EnsureAsync(CancellationToken cancellationToken)
  {
    if (Interlocked.Exchange(ref created, 1) == 1) return;
    var keys = Builders<BsonDocument>.IndexKeys;
    var ttl = new CreateIndexOptions { ExpireAfter = TimeSpan.Zero };
    await database.GetCollection<BsonDocument>("oauth_consent_decisions").Indexes.CreateManyAsync(
      [new CreateIndexModel<BsonDocument>(keys.Ascending("expiresAt"), ttl), new CreateIndexModel<BsonDocument>(keys.Ascending("accountId").Ascending("clientId"))], cancellationToken);
    await database.GetCollection<BsonDocument>("mcp_fingerprints").Indexes.CreateManyAsync(
      [new CreateIndexModel<BsonDocument>(keys.Ascending("expiresAt"), ttl), new CreateIndexModel<BsonDocument>(keys.Ascending("ownerId"))], cancellationToken);
    await database.GetCollection<BsonDocument>("openiddict.applications").Indexes.CreateOneAsync(
      new CreateIndexModel<BsonDocument>(keys.Ascending("client_id"), new CreateIndexOptions { Unique = true }), cancellationToken: cancellationToken);
    await database.GetCollection<BsonDocument>("openiddict.authorizations").Indexes.CreateManyAsync(
      [new CreateIndexModel<BsonDocument>(keys.Ascending("application_id").Ascending("status").Ascending("subject").Ascending("type")), new CreateIndexModel<BsonDocument>(keys.Ascending("subject"))], cancellationToken);
    await database.GetCollection<BsonDocument>("openiddict.tokens").Indexes.CreateManyAsync(
      [new CreateIndexModel<BsonDocument>(keys.Ascending("reference_id"), new CreateIndexOptions<BsonDocument> { Unique = true, PartialFilterExpression = Builders<BsonDocument>.Filter.Type("reference_id", BsonType.String) }),
       new CreateIndexModel<BsonDocument>(keys.Ascending("authorization_id")), new CreateIndexModel<BsonDocument>(keys.Ascending("subject"))], cancellationToken);
  }
}

/// <summary>ADR-056 §3: a connected app is one OpenIddict authorization of the user; revoking it revokes its tokens.</summary>
public sealed class OpenIddictGrants(IOpenIddictAuthorizationManager authorizations, IOpenIddictApplicationManager applications, IOpenIddictTokenManager tokens) : IOAuthGrants
{
  private const int MaxListed = 100;

  public async Task<IReadOnlyList<ConnectedApp>> ListAsync(Guid accountId, CancellationToken cancellationToken)
  {
    var result = new List<ConnectedApp>();
    await foreach (var authorization in authorizations.FindBySubjectAsync(accountId.ToString(), cancellationToken))
    {
      if (await authorizations.GetStatusAsync(authorization, cancellationToken) != OpenIddictConstants.Statuses.Valid) continue;
      var applicationId = await authorizations.GetApplicationIdAsync(authorization, cancellationToken);
      var application = applicationId is null ? null : await applications.FindByIdAsync(applicationId, cancellationToken);
      if (application is null) continue;
      var redirect = (await applications.GetRedirectUrisAsync(application, cancellationToken)).FirstOrDefault();
      result.Add(new ConnectedApp(
        (await authorizations.GetIdAsync(authorization, cancellationToken))!,
        await applications.GetDisplayNameAsync(application, cancellationToken) ?? "Unnamed client",
        redirect is not null && Uri.TryCreate(redirect, UriKind.Absolute, out var uri) ? uri.Host : "",
        [.. (await authorizations.GetScopesAsync(authorization, cancellationToken)).Where(OAuthScopes.All.Contains).Order(StringComparer.Ordinal)],
        await authorizations.GetCreationDateAsync(authorization, cancellationToken) ?? DateTimeOffset.UnixEpoch));
    }
    return [.. result.OrderByDescending(app => app.ConnectedAt).ThenBy(app => app.Id, StringComparer.Ordinal).Take(MaxListed)];
  }

  public async Task<bool> RevokeAsync(Guid accountId, string grantId, CancellationToken cancellationToken)
  {
    if (string.IsNullOrEmpty(grantId) || grantId.Length > 64) return false;
    object? authorization;
    try { authorization = await authorizations.FindByIdAsync(grantId, cancellationToken); }
    catch (FormatException) { return false; }
    if (authorization is null || await authorizations.GetSubjectAsync(authorization, cancellationToken) != accountId.ToString()) return false;
    if (await authorizations.GetStatusAsync(authorization, cancellationToken) != OpenIddictConstants.Statuses.Valid) return false;
    await Revoke(authorization, cancellationToken);
    return true;
  }

  public async Task RevokeAllAsync(Guid accountId, CancellationToken cancellationToken)
  {
    var all = new List<object>();
    await foreach (var authorization in authorizations.FindBySubjectAsync(accountId.ToString(), cancellationToken)) all.Add(authorization);
    foreach (var authorization in all) await Revoke(authorization, cancellationToken);
  }

  private async Task Revoke(object authorization, CancellationToken cancellationToken)
  {
    await authorizations.TryRevokeAsync(authorization, cancellationToken);
    var id = await authorizations.GetIdAsync(authorization, cancellationToken);
    if (id is not null) await tokens.RevokeByAuthorizationIdAsync(id, cancellationToken);
  }
}

/// <summary>The singleton face of <see cref="OpenIddictGrants"/>, whose OpenIddict managers are scoped.</summary>
public sealed class ScopedOAuthGrants(IServiceProvider services) : IOAuthGrants
{
  private async Task<T> With<T>(Func<IOAuthGrants, Task<T>> work)
  {
    using var scope = services.CreateScope();
    return await work(scope.ServiceProvider.GetRequiredService<OpenIddictGrants>());
  }

  public Task<IReadOnlyList<ConnectedApp>> ListAsync(Guid accountId, CancellationToken cancellationToken) => With(g => g.ListAsync(accountId, cancellationToken));
  public Task<bool> RevokeAsync(Guid accountId, string grantId, CancellationToken cancellationToken) => With(g => g.RevokeAsync(accountId, grantId, cancellationToken));
  public Task RevokeAllAsync(Guid accountId, CancellationToken cancellationToken) => With(async g => { await g.RevokeAllAsync(accountId, cancellationToken); return true; });
}

/// <summary>ADR-039 §2 via IAccountOwnedDataPurger: the account's authorizations, tokens, consent decisions and fingerprints.</summary>
public sealed class OAuthAccountPurger(IServiceProvider services, IConsentDecisionStore decisions, IFingerprintStore fingerprints) : IAccountOwnedDataPurger
{
  public async Task PurgeAsync(Guid accountId, CancellationToken cancellationToken)
  {
    using var scope = services.CreateScope();
    var authorizations = scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>();
    var tokens = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
    var subject = accountId.ToString();
    var ownTokens = new List<object>();
    await foreach (var token in tokens.FindBySubjectAsync(subject, cancellationToken)) ownTokens.Add(token);
    foreach (var token in ownTokens) await tokens.DeleteAsync(token, cancellationToken);
    var ownAuthorizations = new List<object>();
    await foreach (var authorization in authorizations.FindBySubjectAsync(subject, cancellationToken)) ownAuthorizations.Add(authorization);
    foreach (var authorization in ownAuthorizations) await authorizations.DeleteAsync(authorization, cancellationToken);
    if (decisions is MongoConsentDecisionStore store) await store.DeleteForAccountAsync(accountId, cancellationToken);
    await fingerprints.DeleteForOwnerAsync(accountId, cancellationToken);
  }
}

/// <summary>DD-MCP-24: fixed-hour counters per key (`oauth-register` per IP, `oauth-token` per client). One instance today, as IMP-01's.</summary>
public sealed class OAuthRateCounter
{
  private readonly ConcurrentDictionary<string, (DateTimeOffset Start, int Count)> counts = new(StringComparer.Ordinal);

  /// <summary>Null when allowed; otherwise the seconds until the window ends.</summary>
  public int? Hit(string key, DateTimeOffset now, int limit)
  {
    var window = TimeSpan.FromHours(1);
    foreach (var pair in counts) if (now - pair.Value.Start >= window) counts.TryRemove(pair.Key, out _);
    var current = counts.AddOrUpdate(key, (now, 1), (_, old) => now - old.Start >= window ? (now, 1) : (old.Start, old.Count + 1));
    return current.Count <= limit ? null : Math.Max(1, (int)Math.Ceiling((current.Start + window - now).TotalSeconds));
  }
}

internal static class AsyncEnumerableExtensions
{
  public static async Task<bool> AnyAsync<T>(this IAsyncEnumerable<T> source, CancellationToken cancellationToken)
  {
    await foreach (var _ in source.WithCancellation(cancellationToken)) return true;
    return false;
  }
}
