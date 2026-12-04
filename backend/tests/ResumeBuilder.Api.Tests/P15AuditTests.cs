using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ResumeBuilder.Application.Accounts;
using Xunit;

namespace ResumeBuilder.Api.Tests;

/// <summary>
/// T-RE-01 security audit events (AC-P15-02, DD-P15-05): one `security_audit` line per security-relevant action that
/// happened, with action, outcome, account ID, trace ID, client address and time, under the production log filters,
/// and never the e-mail, a password or a token.
/// </summary>
[Collection("P13")]
public sealed partial class P15AuditTests(P07Containers containers)
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;
  private const string Password = "audit-password-123";

  internal sealed class CapturingEmail : IEmailSink
  {
    public List<AccountEmail> Sent { get; } = [];
    public Task SendAsync(AccountEmail message, CancellationToken cancellationToken) { lock (Sent) Sent.Add(message); return Task.CompletedTask; }
  }

  /// <summary>TestServer has no client address; this sets it from a test header before the application's pipeline, as a socket would.</summary>
  internal sealed class PeerAddressFilter : IStartupFilter
  {
    public const string Header = "X-Test-Peer";
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
      app.Use(async (context, inner) =>
      {
        if (context.Request.Headers[Header] is { Count: 1 } peer) { context.Connection.RemoteIpAddress = IPAddress.Parse(peer.ToString()); context.Request.Headers.Remove(Header); }
        await inner();
      });
      next(app);
    };
  }

  [GeneratedRegex("#t=([^\\s&]+)")]
  private static partial Regex TokenPattern();

  internal sealed record Audit(string Action, string Outcome, string AccountId, string TraceId, string ClientIp, string At);

  private sealed class Rig : IDisposable
  {
    public P13Host Host { get; }
    public CapturingEmail Mail { get; } = new();
    public Rig(P07Containers containers, IReadOnlyDictionary<string, string?>? settings = null) =>
      Host = new P13Host(containers, productionLogging: true, settings: settings, services: services =>
      {
        services.RemoveAll<IEmailSink>(); services.AddSingleton<IEmailSink>(Mail);
        services.AddSingleton<IStartupFilter, PeerAddressFilter>();
      });
    public void Dispose() => Host.Dispose();

    public IReadOnlyList<Audit> Audits() => [.. Host.Logs.Entries
      .Where(entry => entry.Message.StartsWith("security_audit ", StringComparison.Ordinal))
      .Select(entry =>
      {
        string Field(string name) => entry.Fields.SingleOrDefault(field => field.Key == name).Value ?? "";
        return new Audit(Field("Action"), Field("Outcome"), Field("AccountId"), Field("TraceId"), Field("ClientIp"), Field("At"));
      })];

    public async Task<(string Email, Guid Id)> Account(bool verified = false)
    {
      var email = $"audit-{Guid.NewGuid():N}@example.invalid";
      var useCases = Host.Services.GetRequiredService<IAccountUseCases>();
      await useCases.SignUpAsync(email, Password, Ct);
      var account = await Host.Services.GetRequiredService<IAccountStore>().FindByNormalizedEmailAsync(email.ToUpperInvariant(), Ct);
      Assert.NotNull(account);
      if (verified) Assert.True(await Host.Services.GetRequiredService<IAccountStore>().TryVerifyEmailAsync(account.Id, Host.Time.UtcNow, Ct));
      return (email, account.Id);
    }

    public async Task<string> MailedToken(string email, string path)
    {
      await Host.Services.GetRequiredService<IAccountEmailDispatcher>().DispatchAvailableAsync(Ct);
      lock (Mail.Sent)
      {
        var message = Mail.Sent.Last(sent => sent.RecipientAddress == email && sent.Body.Contains(path, StringComparison.Ordinal));
        return Uri.UnescapeDataString(TokenPattern().Match(message.Body).Groups[1].Value);
      }
    }
  }

  /// <summary>A cookie jar with its CSRF token, sending from one client address.</summary>
  private sealed class Browser
  {
    private readonly HttpClient client;
    private readonly string peer;
    private readonly string? forwardedFor;
    private string csrf = "";
    private Browser(HttpClient client, string peer, string? forwardedFor) { this.client = client; this.peer = peer; this.forwardedFor = forwardedFor; }

    public static async Task<Browser> Open(P13Host host, string peer = "198.51.100.7", string? forwardedFor = null)
    {
      var browser = new Browser(host.CreateClient(), peer, forwardedFor);
      using var session = await browser.Send(HttpMethod.Get, "/api/v1/session");
      Assert.Equal(HttpStatusCode.OK, session.StatusCode);
      return browser;
    }

    public async Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body = null)
    {
      using var request = new HttpRequestMessage(method, path);
      if (body is not null) request.Content = JsonContent.Create(body);
      request.Headers.Add(PeerAddressFilter.Header, peer);
      if (forwardedFor is not null) request.Headers.Add("X-Forwarded-For", forwardedFor);
      if (csrf.Length > 0) request.Headers.Add("X-XSRF-TOKEN", csrf);
      var response = await client.SendAsync(request, Ct);
      if (response.Headers.TryGetValues("Set-Cookie", out var cookies) &&
          cookies.FirstOrDefault(value => value.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal)) is { } token)
        csrf = token.Split(';')[0].Split('=')[1];
      return response;
    }

    public async Task<HttpStatusCode> Status(HttpMethod method, string path, object? body = null)
    {
      using var response = await Send(method, path, body);
      return response.StatusCode;
    }

    public Task<HttpStatusCode> Login(string email, string password) => Status(HttpMethod.Post, "/api/v1/auth/login", new { email, password });
    public Task<HttpStatusCode> Reauthenticate(string password) => Status(HttpMethod.Post, "/api/v1/auth/reauthenticate", new { password });
  }

  private static void AssertTimestamp(Rig rig, Audit audit)
  {
    Assert.True(DateTimeOffset.TryParse(audit.At, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var at), $"At is not a timestamp: '{audit.At}'");
    Assert.Equal(rig.Host.Time.UtcNow, at);
    Assert.False(string.IsNullOrWhiteSpace(audit.TraceId), "No trace ID");
  }

  [Fact]
  public async Task AU01ASuccessfulLoginWritesOneEventWithTheAccountTraceAddressAndTime()
  {
    using var rig = new Rig(containers);
    var (email, id) = await rig.Account();
    var browser = await Browser.Open(rig.Host, peer: "198.51.100.21");
    Assert.Equal(HttpStatusCode.OK, await browser.Login(email, Password));

    var audit = Assert.Single(rig.Audits());
    Assert.Equal(("login", "success", id.ToString(), "198.51.100.21"), (audit.Action, audit.Outcome, audit.AccountId, audit.ClientIp));
    AssertTimestamp(rig, audit);
  }

  [Fact]
  public async Task AU02AWrongPasswordWritesAFailureWithoutAnAccountAndARefusedLoginWritesNothing()
  {
    using var rig = new Rig(containers);
    var (email, _) = await rig.Account();
    var browser = await Browser.Open(rig.Host, peer: "198.51.100.22");
    Assert.Equal(HttpStatusCode.Unauthorized, await browser.Login(email, Password + "-wrong"));
    var audit = Assert.Single(rig.Audits());
    Assert.Equal(("login", "failure", "-", "198.51.100.22"), (audit.Action, audit.Outcome, audit.AccountId, audit.ClientIp));
    AssertTimestamp(rig, audit);

    // Refused before the credentials are checked: validation, then the per-account back-off.
    Assert.Equal(HttpStatusCode.BadRequest, await browser.Login("not-an-address", Password));
    for (var attempt = 0; attempt < 4; attempt++) Assert.Equal(HttpStatusCode.Unauthorized, await browser.Login(email, Password + "-wrong"));
    Assert.Equal((HttpStatusCode)429, await browser.Login(email, Password));
    Assert.Equal(5, rig.Audits().Count);
    Assert.All(rig.Audits(), entry => Assert.Equal(("login", "failure"), (entry.Action, entry.Outcome)));
  }

  [Fact]
  public async Task AU03ReauthenticationWritesSuccessAndFailureWithTheAccount()
  {
    using var rig = new Rig(containers);
    var (email, id) = await rig.Account();
    var browser = await Browser.Open(rig.Host);
    Assert.Equal(HttpStatusCode.OK, await browser.Login(email, Password));
    Assert.Equal(HttpStatusCode.NoContent, await browser.Reauthenticate(Password));
    Assert.Equal(HttpStatusCode.Forbidden, await browser.Reauthenticate(Password + "-wrong"));

    var reauth = rig.Audits().Where(audit => audit.Action == "reauthenticate").ToArray();
    Assert.Equal(2, reauth.Length);
    Assert.Equal(("success", id.ToString()), (reauth[0].Outcome, reauth[0].AccountId));
    Assert.Equal(("failure", id.ToString()), (reauth[1].Outcome, reauth[1].AccountId));
  }

  [Fact]
  public async Task AU04PasswordChangeAndResetWriteEventsAndAnInvalidResetTokenWritesNone()
  {
    using var rig = new Rig(containers);
    var (email, id) = await rig.Account();
    var browser = await Browser.Open(rig.Host);
    Assert.Equal(HttpStatusCode.OK, await browser.Login(email, Password));
    Assert.Equal(HttpStatusCode.NoContent, await browser.Reauthenticate(Password));
    Assert.Equal(HttpStatusCode.NoContent, await browser.Status(HttpMethod.Put, "/api/v1/account/password", new { newPassword = Password + "-changed" }));
    var change = Assert.Single(rig.Audits(), audit => audit.Action == "password_change");
    Assert.Equal(("success", id.ToString()), (change.Outcome, change.AccountId));

    var visitor = await Browser.Open(rig.Host);
    Assert.Equal(HttpStatusCode.BadRequest, await visitor.Status(HttpMethod.Post, "/api/v1/auth/password-reset/confirm", new { token = "not-a-token", newPassword = Password + "-reset" }));
    Assert.DoesNotContain(rig.Audits(), audit => audit.Action == "password_reset");

    Assert.Equal(HttpStatusCode.Accepted, await visitor.Status(HttpMethod.Post, "/api/v1/auth/password-reset/request", new { email }));
    var token = await rig.MailedToken(email, "/reset-password/confirm");
    Assert.Equal(HttpStatusCode.NoContent, await visitor.Status(HttpMethod.Post, "/api/v1/auth/password-reset/confirm", new { token, newPassword = Password + "-reset" }));
    var reset = Assert.Single(rig.Audits(), audit => audit.Action == "password_reset");
    Assert.Equal(("success", id.ToString()), (reset.Outcome, reset.AccountId));
    AssertTimestamp(rig, reset);
  }

  [Fact]
  public async Task AU05DeletionRequestAndDataExportWriteEventsAndARefusedExportWritesNone()
  {
    using var rig = new Rig(containers);
    var (email, id) = await rig.Account(verified: true);
    var browser = await Browser.Open(rig.Host);
    Assert.Equal(HttpStatusCode.OK, await browser.Login(email, Password));

    Assert.Equal(HttpStatusCode.Unauthorized, await browser.Status(HttpMethod.Get, "/api/v1/account/data-export"));
    Assert.DoesNotContain(rig.Audits(), audit => audit.Action == "data_export");
    Assert.Equal(HttpStatusCode.NoContent, await browser.Reauthenticate(Password));
    Assert.Equal(HttpStatusCode.OK, await browser.Status(HttpMethod.Get, "/api/v1/account/data-export"));
    var export = Assert.Single(rig.Audits(), audit => audit.Action == "data_export");
    Assert.Equal(("success", id.ToString()), (export.Outcome, export.AccountId));

    Assert.Equal(HttpStatusCode.Accepted, await browser.Status(HttpMethod.Delete, "/api/v1/account"));
    var deletion = Assert.Single(rig.Audits(), audit => audit.Action == "account_deletion_request");
    Assert.Equal(("success", id.ToString()), (deletion.Outcome, deletion.AccountId));
    AssertTimestamp(rig, deletion);
  }

  [Fact]
  public async Task AU06TheClientAddressIsTheForwardedOneOnlyBehindATrustedProxy()
  {
    using var rig = new Rig(containers, new Dictionary<string, string?> { ["ReverseProxy:TrustedNetworks:0"] = "10.0.0.0/8" });
    var (email, _) = await rig.Account();
    var trusted = await Browser.Open(rig.Host, peer: "10.1.2.3", forwardedFor: "203.0.113.9");
    Assert.Equal(HttpStatusCode.OK, await trusted.Login(email, Password));
    var untrusted = await Browser.Open(rig.Host, peer: "192.0.2.1", forwardedFor: "203.0.113.9");
    Assert.Equal(HttpStatusCode.OK, await untrusted.Login(email, Password));

    Assert.Equal(["203.0.113.9", "192.0.2.1"], rig.Audits().Select(audit => audit.ClientIp));
  }

  [Fact]
  public async Task AU07UnderProductionFiltersEveryEventArrivesAndNoLogCarriesTheAddressAPasswordOrAToken()
  {
    using var rig = new Rig(containers);
    var (email, _) = await rig.Account(verified: true);
    var changed = Password + "-canary-changed";
    var reset = Password + "-canary-reset";
    var browser = await Browser.Open(rig.Host);
    Assert.Equal(HttpStatusCode.Unauthorized, await browser.Login(email, Password + "-canary-wrong"));
    Assert.Equal(HttpStatusCode.OK, await browser.Login(email, Password));
    Assert.Equal(HttpStatusCode.NoContent, await browser.Reauthenticate(Password));
    Assert.Equal(HttpStatusCode.NoContent, await browser.Status(HttpMethod.Put, "/api/v1/account/password", new { newPassword = changed }));
    var visitor = await Browser.Open(rig.Host);
    Assert.Equal(HttpStatusCode.Accepted, await visitor.Status(HttpMethod.Post, "/api/v1/auth/password-reset/request", new { email }));
    var token = await rig.MailedToken(email, "/reset-password/confirm");
    Assert.Equal(HttpStatusCode.NoContent, await visitor.Status(HttpMethod.Post, "/api/v1/auth/password-reset/confirm", new { token, newPassword = reset }));
    var again = await Browser.Open(rig.Host);
    Assert.Equal(HttpStatusCode.OK, await again.Login(email, reset));
    Assert.Equal(HttpStatusCode.NoContent, await again.Reauthenticate(reset));
    Assert.Equal(HttpStatusCode.OK, await again.Status(HttpMethod.Get, "/api/v1/account/data-export"));
    Assert.Equal(HttpStatusCode.Accepted, await again.Status(HttpMethod.Delete, "/api/v1/account"));

    Assert.Equal(
      ["login", "login", "reauthenticate", "password_change", "password_reset", "login", "reauthenticate", "data_export", "account_deletion_request"],
      rig.Audits().Select(audit => audit.Action));
    var canaries = new[] { email, email.Split('@')[0], Password, changed, reset, token };
    foreach (var entry in rig.Host.Logs.Entries)
      foreach (var canary in canaries)
      {
        var where = $"{entry.Category}: {entry.Message}";
        Assert.False(entry.Message.Contains(canary, StringComparison.OrdinalIgnoreCase), $"A message carries a canary: {where}");
        Assert.False(entry.Exception.Contains(canary, StringComparison.OrdinalIgnoreCase), $"An exception carries a canary: {where}");
        Assert.All(entry.Fields, field => Assert.False(field.Value.Contains(canary, StringComparison.OrdinalIgnoreCase), $"A field carries a canary: {where}"));
      }
  }
}
