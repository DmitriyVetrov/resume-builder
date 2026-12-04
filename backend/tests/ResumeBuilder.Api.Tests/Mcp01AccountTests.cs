using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using ResumeBuilder.Application.Accounts;
using ResumeBuilder.Infrastructure.OAuth;
using Xunit;
using static ResumeBuilder.Api.Tests.Mcp01;

namespace ResumeBuilder.Api.Tests;

/// <summary>AA-01…AA-07 (MCP-01 test-plan.md): connected apps and the account events that revoke them (DD-MCP-18, DD-MCP-23).</summary>
[Collection("P07")]
public sealed class Mcp01AccountTests(P07Containers containers)
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;
  private const string NewPassword = "another-valid-password-456";

  private static async Task<bool> Works(P07Host host, string access) => (await Rpc(host, access, "tools/list")).Status == HttpStatusCode.OK;

  [Fact]
  public async Task AA01ConnectedAppsListsOnlyTheUsersGrants()
  {
    using var host = Host(containers);
    var (alice, bob) = (await SignIn(host), await SignIn(host));
    await Connect(host, alice);
    await Connect(host, bob);
    var listed = await alice.Api.Get("/api/v1/account/connected-apps");
    Assert.Equal(200, listed.Code);
    listed.AssertValid("ConnectedAppList");
    var app = Assert.Single(listed.Json["items"]!.AsArray())!;
    Assert.Equal(("Test Client", "client.example"), (app["clientName"]!.ToString(), app["redirectHost"]!.ToString()));
    Assert.Equal(["resumes:read", "resumes:write"], app["scopes"]!.AsArray().Select(s => s!.ToString()));
    Assert.Equal("no-store", listed.CacheControl);
  }

  [Fact]
  public async Task AA02RevokeStopsTheTokensAndAnotherUsersGrantIsNotFound()
  {
    using var host = Host(containers);
    var (alice, bob) = (await SignIn(host), await SignIn(host));
    var tokens = await Connect(host, alice);
    var id = (await alice.Api.Get("/api/v1/account/connected-apps")).Json["items"]![0]!["id"]!.ToString();
    (await bob.Api.Send(HttpMethod.Delete, $"/api/v1/account/connected-apps/{id}")).AssertProblem(404, "not_found");
    Assert.True(await Works(host, tokens.Access));
    Assert.Equal(204, (await alice.Api.Send(HttpMethod.Delete, $"/api/v1/account/connected-apps/{id}")).Code);
    Assert.False(await Works(host, tokens.Access));
    await TokenRequest(host, new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = tokens.Refresh, ["client_id"] = tokens.ClientId, ["resource"] = Resource }, HttpStatusCode.BadRequest);
    Assert.Empty((await alice.Api.Get("/api/v1/account/connected-apps")).Json["items"]!.AsArray());
  }

  [Fact]
  public async Task AA03APasswordChangeRevokesEveryGrant()
  {
    using var host = Host(containers);
    var user = await SignIn(host);
    var (one, two) = (await Connect(host, user), await Connect(host, user));
    await user.Api.Reauthenticate();
    Assert.Equal(204, (await user.Api.Send(HttpMethod.Put, "/api/v1/account/password", P07User.Json(new JsonObject { ["newPassword"] = NewPassword }))).Code);
    Assert.False(await Works(host, one.Access));
    Assert.False(await Works(host, two.Access));
  }

  [Fact]
  public async Task AA04APasswordResetRevokesEveryGrant()
  {
    using var host = Host(containers);
    var user = await SignIn(host);
    var tokens = await Connect(host, user);
    const string raw = "mcp01-reset-token";
    await host.Services.GetRequiredService<IAccountTokenStore>().ReplaceActiveAsync(new AccountTokenRecord(Guid.NewGuid(), user.Id, AccountTokenPurpose.PasswordReset,
      SHA256.HashData(Encoding.UTF8.GetBytes(raw)), host.Time.UtcNow.AddHours(1), null), Ct);
    Assert.True(await host.Services.GetRequiredService<IAccountUseCases>().ConfirmPasswordResetAsync(raw, NewPassword, Ct));
    Assert.False(await Works(host, tokens.Access));
  }

  private static async Task<long> Count(P07Containers containers, string collection, FilterDefinition<BsonDocument> filter) =>
    await containers.Database.GetCollection<BsonDocument>(collection).CountDocumentsAsync(filter, cancellationToken: Ct);

  [Fact]
  public async Task AA05AccountDeletionRevokesAtOnceAndThePurgeRemovesTheRecords()
  {
    using var host = Host(containers);
    var user = await SignIn(host);
    var tokens = await Connect(host, user);
    var (id, _) = await CreateResume(host, tokens.Access);
    await Outline(host, tokens.Access, id);
    var subject = Builders<BsonDocument>.Filter.Eq("subject", user.Id.ToString());
    Assert.True(await Count(containers, "openiddict.authorizations", subject) > 0);
    Assert.True(await Count(containers, "mcp_fingerprints", Builders<BsonDocument>.Filter.Eq("ownerId", user.Id.ToString())) > 0);
    await user.Api.Reauthenticate();
    Assert.Equal(202, (await user.Api.Send(HttpMethod.Delete, "/api/v1/account")).Code);
    Assert.False(await Works(host, tokens.Access));
    host.Time.Advance(TimeSpan.FromHours(25));
    await host.Services.GetRequiredService<IAccountDeletionProcessor>().ProcessDueAsync(Ct);
    Assert.Equal(0, await Count(containers, "openiddict.authorizations", subject));
    Assert.Equal(0, await Count(containers, "openiddict.tokens", subject));
    Assert.Equal(0, await Count(containers, "mcp_fingerprints", Builders<BsonDocument>.Filter.Eq("ownerId", user.Id.ToString())));
  }

  [Fact]
  public async Task AA06TheDataExportListsConnectedAppsAndNoToken()
  {
    using var host = Host(containers);
    var user = await SignIn(host);
    var tokens = await Connect(host, user);
    await user.Api.Reauthenticate();
    var export = await user.Api.Get("/api/v1/account/data-export");
    Assert.Equal(200, export.Code);
    export.AssertValid("AccountDataExport");
    Assert.Equal("Test Client", Assert.Single(export.Json["connectedApps"]!.AsArray())!["clientName"]!.ToString());
    Assert.DoesNotContain(tokens.Access, export.Body, StringComparison.Ordinal);
    Assert.DoesNotContain(tokens.Refresh, export.Body, StringComparison.Ordinal);
  }

  [Fact]
  public async Task AA07UnusedRegistrationsAreDeletedAfter24Hours()
  {
    using var host = Host(containers);
    var user = await SignIn(host);
    var unused = await RegisterClient(host, name: "Unused");
    var used = (await Connect(host, user)).ClientId;
    host.Time.Advance(TimeSpan.FromHours(23));
    var recent = await RegisterClient(host, name: "Recent");
    host.Time.Advance(TimeSpan.FromHours(2));
    await host.Services.GetRequiredService<OAuthClientCleanupJob>().RunAsync(Ct);
    var applications = containers.Database.GetCollection<BsonDocument>("openiddict.applications");
    async Task<bool> Exists(string clientId) => await applications.CountDocumentsAsync(Builders<BsonDocument>.Filter.Eq("client_id", clientId), cancellationToken: Ct) > 0;
    Assert.False(await Exists(unused));
    Assert.True(await Exists(used));
    Assert.True(await Exists(recent));
  }
}
