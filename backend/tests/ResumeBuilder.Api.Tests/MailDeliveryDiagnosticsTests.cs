using System.Net.Mail;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using ResumeBuilder.Application.Accounts;
using ResumeBuilder.Infrastructure;
using Xunit;

namespace ResumeBuilder.Api.Tests;

/// <summary>
/// DD-INF4-20: a failed send names the kind of failure (exception types, SMTP status, socket error) so an operator
/// can tell a rejected sign-in from an unreachable server, and still carries no address, subject, body or server text.
/// </summary>
public sealed class MailDeliveryDiagnosticsTests
{
  private const string Address = "md-recipient@example.invalid";
  private const string Token = "md-secret-token";
  private const string ServerText = "md-server-text";
  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public static TheoryData<string, string[]> Failures => new()
  {
    { "auth", ["SmtpException", "MustIssueStartTlsFirst", "AuthenticationException"] },
    { "rejected", ["SmtpException", "MailboxUnavailable"] },
    { "socket", ["SmtpException", "GeneralFailure", "SocketException", "ConnectionRefused"] },
    { "unreadable", ["InvalidOperationException"] },
  };

  [Theory]
  [MemberData(nameof(Failures))]
  public async Task MD01AFailedSendLogsTheKindOfFailureAndNoContent(string failure, string[] expected)
  {
    var outbox = new OneMessageOutbox(new AccountOutboxRecord(Guid.NewGuid(), Guid.NewGuid(), Address, "Verify email",
      failure == "unreadable" ? null : Token, DateTimeOffset.UnixEpoch, null, null));
    var logger = new CapturingLogger();
    var dispatcher = new AccountEmailDispatcher(outbox, new ThrowingSink(failure), new FixedClock(), logger);

    await dispatcher.DispatchAvailableAsync(Ct);

    var entry = Assert.Single(logger.Entries);
    Assert.Equal(LogLevel.Warning, entry.Level);
    Assert.StartsWith("account_mail_delivery_failed 1 messages deferred, 0 left the fast-retry window", entry.Message, StringComparison.Ordinal);
    foreach (var part in expected) Assert.Contains(part, entry.Message, StringComparison.Ordinal);
    foreach (var secret in new[] { Address, Token, ServerText, "Verify email" }) Assert.DoesNotContain(secret, entry.Message, StringComparison.OrdinalIgnoreCase);
    Assert.Null(entry.Exception);
    Assert.Equal(1, outbox.Released);
  }

  private sealed class ThrowingSink(string failure) : IEmailSink
  {
    public Task SendAsync(AccountEmail message, CancellationToken cancellationToken) => failure switch
    {
      "auth" => throw new SmtpException($"{ServerText} {message.RecipientAddress}",
        new System.Security.Authentication.AuthenticationException(ServerText))
      { StatusCode = SmtpStatusCode.MustIssueStartTlsFirst },
      "rejected" => throw new SmtpException(SmtpStatusCode.MailboxUnavailable, $"550 {ServerText} {message.RecipientAddress}"),
      "socket" => throw new SmtpException($"{ServerText}", new SocketException((int)SocketError.ConnectionRefused)),
      _ => throw new InvalidOperationException("unexpected"),
    };
  }

  private sealed class OneMessageOutbox(AccountOutboxRecord message) : IEmailOutboxStore
  {
    private bool claimed;
    public int Released { get; private set; }
    public Task<AccountOutboxRecord?> TryClaimNextAsync(DateTimeOffset now, TimeSpan lease, CancellationToken cancellationToken)
    {
      if (claimed) return Task.FromResult<AccountOutboxRecord?>(null);
      claimed = true;
      return Task.FromResult<AccountOutboxRecord?>(message);
    }
    public Task ReleaseClaimAsync(Guid messageId, int attempts, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken) { Released++; return Task.CompletedTask; }
    public Task EnqueueAsync(AccountOutboxRecord message, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task MarkSentAndClearBodyAsync(Guid messageId, DateTimeOffset sentAt, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task DeleteForAccountAsync(Guid accountId, CancellationToken cancellationToken) => throw new NotSupportedException();
  }

  private sealed class FixedClock : IClock { public DateTimeOffset UtcNow => DateTimeOffset.UnixEpoch.AddYears(56); }

  private sealed record Entry(LogLevel Level, string Message, Exception? Exception);

  private sealed class CapturingLogger : ILogger<AccountEmailDispatcher>
  {
    public List<Entry> Entries { get; } = [];
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
      Entries.Add(new Entry(logLevel, formatter(state, exception), exception));
  }
}
