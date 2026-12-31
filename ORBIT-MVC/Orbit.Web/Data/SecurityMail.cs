using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace Orbit.Web.Data;

public interface ISecurityMail
{
    bool Available { get; }
    /// <summary>The full address of an ORBIT page, for use inside a message.</summary>
    string Page(string path);
    string Link(string path, Guid id, string token);
    Task SendAsync(string recipient, string subject, string body, CancellationToken ct);
}

/// <summary>
/// Sends mail over SMTP (Gmail or another server) from a background queue. A page never waits for the mail server and never fails
/// because of it: the caller has already saved its data. Settings are read from "Orbit:SecurityMail"; the password must come from an
/// environment variable or another secret store, never from a file in Git. See docs/EMAIL-SETUP.md.
/// </summary>
internal sealed class SecurityMail(IConfiguration config, IWebHostEnvironment environment, ILogger<SecurityMail> logger)
    : BackgroundService, ISecurityMail
{
    // Waits before the second, third and fourth attempt. All of them fit inside the 30 minutes a password link is valid.
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15)];
    // Reserved names that can never receive mail. Demo accounts use them, and bounces would harm the sending account.
    private static readonly string[] ReservedDomains = [".test", ".example", ".invalid", ".localhost", "example.com", "example.org", "example.net"];

    private readonly Channel<Message> queue = Channel.CreateBounded<Message>(new BoundedChannelOptions(1000) { SingleReader = true });
    private string? Pickup => environment.IsDevelopment() || environment.IsEnvironment("AreaMigrationTest")
        ? config["Orbit:SecurityMail:PickupDirectory"] : null;
    private string? Host => config["Orbit:SecurityMail:SmtpHost"];
    private string? From => config["Orbit:SecurityMail:From"];
    private Uri? Origin => Uri.TryCreate(config["Orbit:SecurityMail:Origin"], UriKind.Absolute, out var uri) &&
        uri.Scheme == "https" && uri.Host.Length > 0 && uri.UserInfo.Length == 0 &&
        uri.PathAndQuery == "/" && uri.Fragment.Length == 0 ? uri : null;
    private int Port => int.TryParse(config["Orbit:SecurityMail:SmtpPort"] ?? "587", out var port) ? port : 0;
    private bool SmtpEnabled => bool.TryParse(config["Orbit:SecurityMail:EnableSmtp"], out var enabled) &&
        enabled && Port is >= 1 and <= 65535 && !string.IsNullOrWhiteSpace(Host) &&
        MailAddress.TryCreate(From, out _);
    /// <summary>The result of the last message given to the mail server since the app started. Only the time and the outcome, never the message.</summary>
    internal sealed record Delivery(bool Accepted, DateTimeOffset At);
    private volatile Delivery? lastDelivery;
    internal Delivery? LastDelivery => lastDelivery;
    /// <summary>True when messages go to a mail server, false when they are only saved to a test folder.</summary>
    internal bool UsesServer => SmtpEnabled && string.IsNullOrWhiteSpace(Pickup);
    public bool Available => Origin is not null && (!string.IsNullOrWhiteSpace(Pickup) || SmtpEnabled);

    public string Page(string path) => new Uri(Origin!, path).AbsoluteUri;

    public string Link(string path, Guid id, string token) =>
        Page(path) + $"#id={id:D}&token={Uri.EscapeDataString(token)}";

    public async Task SendAsync(string recipient, string subject, string body, CancellationToken ct)
    {
        if (!Available)
        {
            logger.LogWarning("Mail delivery is not configured. The message was not sent.");
            return;
        }
        if (string.IsNullOrWhiteSpace(Pickup))
        {
            if (ReservedDomains.Any(domain => recipient.EndsWith(domain, StringComparison.OrdinalIgnoreCase)))
            {
                logger.LogInformation("Mail to a reserved test address was skipped.");
                return;
            }
            // Keeping SMTP off the request path avoids exposing account existence through delivery latency.
            if (!queue.Writer.TryWrite(new Message(recipient, subject, body)))
                logger.LogWarning("The mail queue is full. The message was not sent.");
            return;
        }

        try
        {
            var directory = Path.GetFullPath(Pickup);
            var relative = Path.GetRelativePath(environment.ContentRootPath, directory);
            if (!recipient.EndsWith(".test", StringComparison.OrdinalIgnoreCase) ||
                !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                logger.LogWarning("Security mail pickup rejected an unsafe delivery.");
                return;
            }
            var path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".json");
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { recipient, subject, body }), ct);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or OperationCanceledException)
        {
            logger.LogWarning("Security mail pickup failed.");
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var item in queue.Reader.ReadAllAsync(stoppingToken))
        {
            if (!SmtpEnabled) continue;
            try
            {
                await DeliverAsync(item, stoppingToken);
                lastDelivery = new(true, DateTimeOffset.UtcNow);
                logger.LogInformation("Mail accepted by the mail server on attempt {Attempt}.", item.Attempt);
            }
            catch (Exception) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            // Whatever goes wrong with one message, the queue keeps running. No address, content or password is logged.
            catch (Exception error)
            {
                lastDelivery = new(false, DateTimeOffset.UtcNow);
                var status = (error as SmtpException)?.StatusCode;
                // The server's own 5xx answer is final: a wrong password, an unknown address or the daily limit. Trying again would not help.
                var final = status is not null && (int)status >= 500;
                if (final || item.Attempt > RetryDelays.Length)
                {
                    logger.LogError("Mail delivery failed for good after {Attempt} attempt(s): {Error}, SMTP status {Status}.", item.Attempt, error.GetType().Name, status);
                    continue;
                }
                logger.LogWarning("Mail delivery attempt {Attempt} failed: {Error}, SMTP status {Status}. It will be tried again.", item.Attempt, error.GetType().Name, status);
                _ = QueueAgainAsync(item with { Attempt = item.Attempt + 1 }, RetryDelays[item.Attempt - 1], stoppingToken);
            }
        }
    }

    private async Task DeliverAsync(Message item, CancellationToken stoppingToken)
    {
        using var message = new MailMessage(new MailAddress(From!, "ORBIT", Encoding.UTF8), new MailAddress(item.Recipient))
        {
            Subject = item.Subject, SubjectEncoding = Encoding.UTF8, Body = item.Body, BodyEncoding = Encoding.UTF8
        };
        // EnableSsl means STARTTLS here: the connection is encrypted before the password is sent, or it fails.
        using var smtp = new SmtpClient(Host!, Port) { EnableSsl = true };
        var login = config["Orbit:SecurityMail:SmtpUser"];
        if (!string.IsNullOrEmpty(login)) smtp.Credentials = new NetworkCredential(login, config["Orbit:SecurityMail:SmtpPassword"]);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await smtp.SendMailAsync(message, timeout.Token);
    }

    /// <summary>Waits outside the queue, so one failing message does not hold back the others.</summary>
    private async Task QueueAgainAsync(Message item, TimeSpan delay, CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(delay, stoppingToken);
            if (!queue.Writer.TryWrite(item)) logger.LogWarning("The mail queue is full. A retry was dropped.");
        }
        catch (OperationCanceledException) { /* ORBIT is stopping. */ }
    }

    private sealed record Message(string Recipient, string Subject, string Body, int Attempt = 1);
}
