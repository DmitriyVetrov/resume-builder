using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenIddict.Abstractions;
using ResumeBuilder.Application.Accounts;

namespace ResumeBuilder.Infrastructure.OAuth;

/// <summary>DD-MCP-18: deletes registrations older than 24 hours that never got an authorization, and prunes ended tokens and authorizations.</summary>
public sealed partial class OAuthClientCleanupJob(IServiceProvider services, IClock clock, ILogger<OAuthClientCleanupJob> logger) : IScheduledJob
{
  public const string JobName = "oauth-client-cleanup";
  public static readonly TimeSpan JobPeriod = TimeSpan.FromHours(1);
  public string Name => JobName;
  public TimeSpan Period => JobPeriod;

  [LoggerMessage(EventId = 61, Level = LogLevel.Information, Message = "{EventName} {Count}")]
  private static partial void Removed(ILogger logger, string eventName, int count);

  public async Task RunAsync(CancellationToken cancellationToken)
  {
    using var scope = services.CreateScope();
    var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
    var authorizations = scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>();
    var tokens = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
    var cutoff = clock.UtcNow.AddHours(-24).ToUnixTimeSeconds();
    var stale = new List<object>();
    await foreach (var application in applications.ListAsync(count: null, offset: null, cancellationToken))
    {
      var properties = await applications.GetPropertiesAsync(application, cancellationToken);
      if (!properties.TryGetValue(OAuthClientRegistry.RegisteredAt, out var at) || at.ValueKind != JsonValueKind.Number || at.GetInt64() > cutoff) continue;
      var id = await applications.GetIdAsync(application, cancellationToken);
      if (id is not null && !await authorizations.FindByApplicationIdAsync(id, cancellationToken).AnyAsync(cancellationToken)) stale.Add(application);
    }
    foreach (var application in stale) await applications.DeleteAsync(application, cancellationToken);
    var threshold = clock.UtcNow.AddDays(-1);
    await tokens.PruneAsync(threshold, cancellationToken);
    await authorizations.PruneAsync(threshold, cancellationToken);
    Removed(logger, "oauth_client_cleanup", stale.Count);
  }
}
