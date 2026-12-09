using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ResumeBuilder.Application.Accounts;

namespace ResumeBuilder.Infrastructure;

public sealed class AccountEmailDispatcher : IAccountEmailDispatcher
{
  private readonly IEmailOutboxStore outbox;
  private readonly IEmailSink email;
  private readonly IClock clock;
  private readonly ILogger logger;

  // The logger is last and optional so that direct construction in tests keeps working.
  public AccountEmailDispatcher(IEmailOutboxStore outbox, IEmailSink email, IClock clock,
      ILogger<AccountEmailDispatcher>? logger = null)
  {
    this.outbox = outbox; this.email = email; this.clock = clock;
    this.logger = logger ?? NullLogger<AccountEmailDispatcher>.Instance;
  }

  public async Task DispatchAvailableAsync(CancellationToken cancellationToken)
  {
    var failed = 0;
    var deferredLong = 0;
    var lastError = "";
    // A message the sink rejects is pushed out by its own backoff and the loop moves on, so one bad
    // recipient cannot stop verification or reset mail behind it (external review, major).
    while (await outbox.TryClaimNextAsync(clock.UtcNow, TimeSpan.FromMinutes(2), cancellationToken) is { } message)
    {
      try
      {
        // Every queued message has a body until it is sent; none here means this replica cannot read it (DD-P15-27).
        // It is deferred like a failed send, never dropped: a replica that holds the key can still send it.
        if (message.Body is null) throw new InvalidOperationException("The outbox body cannot be read with this key ring.");
        var body = message.Subject switch
        {
          "Verify email" => "/verify-email#t=" + message.Body,
          "Reset password" => "/reset-password/confirm#t=" + message.Body,
          _ => message.Body ?? ""
        };
        await email.SendAsync(new AccountEmail(message.RecipientAddress, message.Subject, body), cancellationToken);
        await outbox.MarkSentAndClearBodyAsync(message.Id, clock.UtcNow, cancellationToken);
      }
      catch (Exception error) when (error is not OperationCanceledException)
      {
        var attempts = message.Attempts + 1;
        failed++;
        lastError = OutboxLogs.ErrorKind(error);
        if (AccountOutboxPolicy.IsDeferredLong(attempts)) deferredLong++;
        await outbox.ReleaseClaimAsync(message.Id, attempts,
          AccountOutboxPolicy.NextAttemptAt(clock.UtcNow, attempts), CancellationToken.None);
      }
    }
    // Counts only: no address, subject or body may reach a log.
    if (failed > 0) OutboxLogs.DeliveryFailed(logger, failed, deferredLong, lastError);
  }
}

/// <summary>Content-free outbox telemetry (`.claude/rules/03-security-privacy.md`), CA1848-compliant.</summary>
internal static class OutboxLogs
{
  // The error kind is appended last, so the alert's parse of "deferred, N left" is unchanged (main.bicep).
  private static readonly Action<ILogger, int, int, string, Exception?> DeliveryFailedMessage =
      LoggerMessage.Define<int, int, string>(LogLevel.Warning, new EventId(20),
        "account_mail_delivery_failed {FailedCount} messages deferred, {LongDeferralCount} left the fast-retry window, last error {ErrorKind}");
  public static void DeliveryFailed(ILogger logger, int failed, int deferredLong, string errorKind) =>
      DeliveryFailedMessage(logger, failed, deferredLong, errorKind, null);

  /// <summary>
  /// The failure's kind only (DD-INF4-20): exception type names down the inner chain, the SMTP status and the socket
  /// error. Never an exception message: SMTP replies can echo the recipient address.
  /// </summary>
  public static string ErrorKind(Exception error)
  {
    var parts = new List<string>();
    for (var current = error; current is not null && parts.Count < 4; current = current.InnerException)
      parts.Add(current switch
      {
        System.Net.Mail.SmtpException smtp => $"{smtp.GetType().Name}({smtp.StatusCode})",
        System.Net.Sockets.SocketException socket => $"{socket.GetType().Name}({socket.SocketErrorCode})",
        _ => current.GetType().Name,
      });
    return string.Join(" <- ", parts);
  }
}
