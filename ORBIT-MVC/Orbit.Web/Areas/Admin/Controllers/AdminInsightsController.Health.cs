using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Infrastructure;

namespace Orbit.Web.Areas.Admin.Controllers;

public sealed partial class AdminInsightsController
{
    [HttpGet("health")]
    public async Task<IActionResult> Health([FromServices] SystemHealth services, string? lang, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        db.Database.SetCommandTimeout(3);
        try { if (!await ActiveAdmin(timeout.Token)) return Forbid(); }
        catch (Exception) when (!ct.IsCancellationRequested) { return StatusCode(503, Orbit.Web.ServerText.Say("فحص الحالة غير متاح.", "Health check unavailable.")); }
        if (!UseLanguage(lang)) return BadRequest();
        var core = await Probe(db, timeout.Token, ct);
        return View(new HealthDetails(core, await services.ReadAsync(ct)));
    }

    /// <summary>The live health checks shared by the health page and the dashboard. Read-only: one ping and one schema check.</summary>
    internal static async Task<HealthPage> Probe(OrbitIdentityContext db, CancellationToken token, CancellationToken requestAborted)
    {
        var checkedAt = DateTimeOffset.UtcNow;
        var connection = db.Database.GetDbConnection();
        if (!string.Equals(connection.DataSource, "localhost", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(connection.Database, "ORBIT_Development", StringComparison.Ordinal))
            return new HealthPage("Healthy", "Unhealthy", "Unknown", null, checkedAt);
        var watch = Stopwatch.StartNew();
        try
        {
            var ping = await db.Database.SqlQueryRaw<int>("SELECT 1 AS [Value]").SingleAsync(token);
            watch.Stop();
            if (ping != 1) return new HealthPage("Healthy", "Unhealthy", "Unknown", null, checkedAt);
            var ready = await db.Database.SqlQueryRaw<int>("""
                SELECT CASE WHEN OBJECT_ID(N'dbo.AspNetUsers', N'U') IS NOT NULL
                    AND OBJECT_ID(N'dbo.Schools', N'U') IS NOT NULL
                    AND OBJECT_ID(N'dbo.ChannelPostReports', N'U') IS NOT NULL
                    AND OBJECT_ID(N'dbo.AdminModerationAudits', N'U') IS NOT NULL
                    AND OBJECT_ID(N'dbo.Opportunities', N'U') IS NOT NULL
                    AND COL_LENGTH(N'dbo.ChannelPosts', N'IsHidden') IS NOT NULL
                    THEN 1 ELSE 0 END AS [Value]
                """).SingleAsync(token);
            return new HealthPage("Healthy", "Healthy", ready == 1 ? "Healthy" : "Unhealthy",
                watch.ElapsedMilliseconds, checkedAt);
        }
        catch (Exception) when (!requestAborted.IsCancellationRequested)
        {
            return new HealthPage("Healthy", "Unhealthy", "Unknown", null, checkedAt);
        }
    }

    public sealed record HealthDetails(HealthPage Core, SystemHealthView Services);
    public sealed record HealthPage(string Application, string Database, string Schema, long? QueryMilliseconds,
        DateTimeOffset CheckedAt);
}
