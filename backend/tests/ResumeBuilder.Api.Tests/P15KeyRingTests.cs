using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Mvc.Testing;
using Azure.Storage.Blobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using ResumeBuilder.Application.Accounts;
using Xunit;

namespace ResumeBuilder.Api.Tests;

/// <summary>
/// The data-protection ring in production (AC-P15-03, DD-P15-06, runbook §5): in Blob Storage and shared by every
/// replica, wrapped by Key Vault when configured, and never left in a container's file system. On containers of their
/// own: a host on a foreign ring must not leave mail in the outbox the other suites dispatch.
/// </summary>
[Collection("P13Faults")]
public sealed class P15KeyRingTests(P13FaultContainers containers)
{
  private static CancellationToken Ct => TestContext.Current.CancellationToken;
  private const string Password = "ring-password-123";

  private static Dictionary<string, string?> Ring(string container) => new() { ["Accounts:DataProtection:BlobContainer"] = container };
  private P13Host Host(IReadOnlyDictionary<string, string?>? settings = null, string environment = "Testing", bool persistedRing = true, Action<IServiceCollection>? services = null) =>
    new(containers.MongoConnection, containers.BlobConnection, environment, settings: settings, services: services, persistedRing: persistedRing);

  /// <summary>Cookies by hand, so the same jar can be presented to another host.</summary>
  private sealed class Jar
  {
    public Dictionary<string, string> Cookies { get; } = [];
    public string Csrf => Cookies.TryGetValue("XSRF-TOKEN", out var value) ? value : "";

    public async Task<HttpResponseMessage> Send(WebApplicationFactory<Program> host, HttpMethod method, string path, object? body = null, bool csrf = true)
    {
      using var client = host.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
      using var request = new HttpRequestMessage(method, path);
      if (body is not null) request.Content = JsonContent.Create(body);
      if (Cookies.Count > 0) request.Headers.Add("Cookie", string.Join("; ", Cookies.Select(pair => $"{pair.Key}={pair.Value}")));
      if (csrf && Csrf.Length > 0) request.Headers.Add("X-XSRF-TOKEN", Csrf);
      var response = await client.SendAsync(request, Ct);
      if (response.Headers.TryGetValues("Set-Cookie", out var values))
        foreach (var value in values)
        {
          var pair = value.Split(';')[0];
          var index = pair.IndexOf('=', StringComparison.Ordinal);
          var (name, content) = (pair[..index], pair[(index + 1)..]);
          if (content.Length == 0) Cookies.Remove(name); else Cookies[name] = content;
        }
      return response;
    }
  }

  private static async Task<bool> Authenticated(WebApplicationFactory<Program> host, Jar jar)
  {
    using var response = await jar.Send(host, HttpMethod.Get, "/api/v1/session");
    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    return body["authenticated"]!.GetValue<bool>();
  }

  [Fact]
  public async Task KR01TwoHostsOnOneBlobRingShareSessionsAndCsrfAndAnotherRingDoesNot()
  {
    var container = $"dp-kr01-{Guid.NewGuid():N}";
    using var first = Host(Ring(container));
    using var second = Host(Ring(container));
    using var stranger = Host(Ring($"dp-kr01-other-{Guid.NewGuid():N}"));

    var email = $"ring-{Guid.NewGuid():N}@example.invalid";
    await first.Services.GetRequiredService<IAccountUseCases>().SignUpAsync(email, Password, Ct);
    var jar = new Jar();
    (await jar.Send(first, HttpMethod.Get, "/api/v1/session")).Dispose();
    using (var login = await jar.Send(first, HttpMethod.Post, "/api/v1/auth/login", new { email, password = Password }))
      Assert.Equal(HttpStatusCode.OK, login.StatusCode);

    var blobs = new BlobServiceClient(containers.BlobConnection, new BlobClientOptions(BlobClientOptions.ServiceVersion.V2024_11_04)).GetBlobContainerClient(container);
    Assert.True((await blobs.ExistsAsync(Ct)).Value, $"The ring container {container} was not created");
    Assert.True((await blobs.GetBlobClient("keys.xml").ExistsAsync(Ct)).Value, "keys.xml is not in the ring container");

    Assert.False(await Authenticated(stranger, Clone(jar)), "A host on another ring accepted the session cookie");
    Assert.True(await Authenticated(second, jar), "The second replica did not accept the first replica's session cookie");
    using var logout = await jar.Send(second, HttpMethod.Post, "/api/v1/auth/logout");
    Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
  }

  private static Jar Clone(Jar jar)
  {
    var copy = new Jar();
    foreach (var (name, value) in jar.Cookies) copy.Cookies[name] = value;
    return copy;
  }

  [Fact]
  public void KR02AKeyVaultKeyWrapsTheRingAndWithoutOneNothingDoes()
  {
    var container = $"dp-kr02-{Guid.NewGuid():N}";
    var wrapped = new Dictionary<string, string?>(Ring(container))
    {
      ["Accounts:DataProtection:KeyVaultKeyId"] = "https://kr02-vault.vault.azure.net/keys/data-protection/0123456789abcdef0123456789abcdef",
      ["Accounts:DataProtection:ManagedIdentityClientId"] = "00000000-0000-0000-0000-000000000015",
    };
    using var vault = Host(wrapped);
    var encryptor = vault.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlEncryptor;
    Assert.NotNull(encryptor);
    Assert.Contains("KeyVault", encryptor.GetType().Name, StringComparison.Ordinal);

    using var plain = Host(Ring(container));
    Assert.Null(plain.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlEncryptor);
  }

  [Fact]
  public void KR03ProductionWithoutAPersistedRingRefusesToStartAndTestingStarts()
  {
    using var production = Host(environment: "Production", persistedRing: false);
    var error = Assert.ThrowsAny<Exception>(() => production.Services);
    var message = error.ToString();
    Assert.Contains("Accounts:DataProtection:KeyDirectory", message, StringComparison.Ordinal);
    Assert.Contains("Accounts:DataProtection:BlobContainer", message, StringComparison.Ordinal);

    using var testing = Host(persistedRing: false);
    Assert.NotNull(testing.Services.GetRequiredService<IAccountUseCases>());
  }

  /// <summary>
  /// Runbook §5's emergency rotation revokes every key, so mail queued before it can never be read. Such a message is
  /// deferred like a failed send, never deleted, and the mail behind it still goes out (found in P15, DD-P15-27).
  /// </summary>
  [Fact]
  public async Task OB01AMessageThisReplicaCannotReadIsDeferredAndTheMailBehindItIsSent()
  {
    var oldMail = new P15AuditTests.CapturingEmail();
    var newMail = new P15AuditTests.CapturingEmail();
    void Sink(IServiceCollection services, IEmailSink sink) { services.RemoveAll<IEmailSink>(); services.AddSingleton(sink); }
    using var old = Host(Ring($"dp-ob01-old-{Guid.NewGuid():N}"), services: services => Sink(services, oldMail));
    using var current = Host(Ring($"dp-ob01-new-{Guid.NewGuid():N}"), services: services => Sink(services, newMail));
    var unreadable = $"ob01-unreadable-{Guid.NewGuid():N}@example.invalid";
    var behind = $"ob01-behind-{Guid.NewGuid():N}@example.invalid";
    await old.Services.GetRequiredService<IAccountUseCases>().SignUpAsync(unreadable, Password, Ct);
    current.Time.UtcNow = old.Time.UtcNow.AddSeconds(1);
    await current.Services.GetRequiredService<IAccountUseCases>().SignUpAsync(behind, Password, Ct);

    await current.Services.GetRequiredService<IAccountEmailDispatcher>().DispatchAvailableAsync(Ct);
    Assert.Contains(newMail.Sent, message => message.RecipientAddress == behind);
    Assert.DoesNotContain(newMail.Sent, message => message.RecipientAddress == unreadable);

    // Not deleted: a replica that holds the key sends it once the backoff has passed.
    old.Time.Advance(TimeSpan.FromHours(1));
    await old.Services.GetRequiredService<IAccountEmailDispatcher>().DispatchAvailableAsync(Ct);
    Assert.Contains(oldMail.Sent, message => message.RecipientAddress == unreadable && message.Body.Contains("/verify-email#t=", StringComparison.Ordinal));
  }
}
