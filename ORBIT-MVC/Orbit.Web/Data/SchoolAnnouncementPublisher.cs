using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class SchoolAnnouncementPublisher(IServiceScopeFactory scopes, ILogger<SchoolAnnouncementPublisher> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PublishDue(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error)
            {
                logger.LogError(error, "Unable to publish scheduled school announcements");
            }
            if (!await timer.WaitForNextTickAsync(stoppingToken)) break;
        }
    }

    private async Task PublishDue(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        if (!await db.Database.SqlQuery<int>($"""SELECT 1 AS [Value] WHERE OBJECT_ID('dbo.SchoolAnnouncements','U') IS NOT NULL""")
                .AnyAsync(ct)) return;
        var ids = await db.Set<SchoolAnnouncement>().Where(row => row.Status == "Scheduled" &&
            row.ScheduledAt <= DateTimeOffset.UtcNow).OrderBy(row => row.ScheduledAt).Select(row => row.Id)
            .Take(100).ToListAsync(ct);
        var publisher = scope.ServiceProvider.GetRequiredService<SchoolAnnouncementService>();
        foreach (var id in ids) await publisher.Publish(id, true, null, ct);
    }
}
