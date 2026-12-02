using System.Net;
using System.Net.Mail;
using System.Text.Json;
using System.Threading.Channels;

namespace Orbit.Web.Data;

public interface ISecurityMail
{
    bool Available { get; }
    string Link(string path, Guid id, string token);
    Task SendAsync(string recipient, string subject, string body, CancellationToken ct);
}

internal sealed class SecurityMail(IConfiguration config, IWebHostEnvironment environment, ILogger<SecurityMail> logger)
    : BackgroundService, ISecurityMail
{
    private readonly Channel<Message> queue = Channel.CreateBounded<Message>(new BoundedChannelOptions(64) { SingleReader = true });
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
    public bool Available => Origin is not null && (!string.IsNullOrWhiteSpace(Pickup) || SmtpEnabled);

    public string Link(string path, Guid id, string token) =>
        new Uri(Origin!, path).AbsoluteUri + $"#id={id:D}&token={Uri.EscapeDataString(token)}";

    public async Task SendAsync(string recipient, string subject, string body, CancellationToken ct)
    {
        if (!Available)
        {
            logger.LogWarning("Security mail delivery is unavailable.");
            return;
        }
        if (string.IsNullOrWhiteSpace(Pickup))
        {
            // Keeping SMTP off the request path avoids exposing account existence through delivery latency.
            if (!queue.Writer.TryWrite(new Message(recipient, subject, body)))
                logger.LogWarning("Security mail queue is full.");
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
                using var message = new MailMessage(From!, item.Recipient, item.Subject, item.Body);
                using var smtp = new SmtpClient(Host!, Port) { EnableSsl = true };
                var login = config["Orbit:SecurityMail:SmtpUser"];
                if (!string.IsNullOrEmpty(login)) smtp.Credentials = new NetworkCredential(login, config["Orbit:SecurityMail:SmtpPassword"]);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                await smtp.SendMailAsync(message, timeout.Token);
            }
            catch (Exception error) when (error is SmtpException or IOException or UnauthorizedAccessException or FormatException or ArgumentException or OperationCanceledException)
            {
                logger.LogWarning("Security mail delivery failed. No automatic retry was attempted.");
            }
        }
    }

    private sealed record Message(string Recipient, string Subject, string Body);
}

