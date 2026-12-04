using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Admin;

/// <summary>One line of the "feature switches" table.</summary>
public sealed record FeatureSwitchRow(AiFeature Feature, bool IsEnabled, bool IsEffectivelyOn, DateTimeOffset UpdatedAt);

/// <summary>
/// The per-feature switches an admin controls. A feature is really ON only when BOTH are true:
///  1. the deployment's master switch "Orbit:Ai:Enabled" (set in configuration, not in the browser), and
///  2. the feature's own switch stored here.
/// So an admin can narrow what is available but can never turn AI on for a deployment that has it off.
/// Every future AI page must ask <see cref="IsEnabledAsync"/> before it shows anything.
/// </summary>
public sealed class AiFeatureService(OrbitIdentityContext db, IOptions<AiFeatureOptions> master)
{
    public async Task<IReadOnlyList<FeatureSwitchRow>> ListAsync(CancellationToken ct)
    {
        var stored = await db.Set<AiFeatureSwitch>().AsNoTracking().ToListAsync(ct);
        // Walk the enum (not the table) so a feature always appears, and a missing row means OFF.
        return Enum.GetValues<AiFeature>().Select(feature =>
        {
            var row = stored.FirstOrDefault(x => x.Feature == feature.ToString());
            var enabled = row?.IsEnabled ?? false;
            return new FeatureSwitchRow(feature, enabled, master.Value.Enabled && enabled, row?.UpdatedAt ?? default);
        }).ToList();
    }

    public async Task<bool> IsEnabledAsync(AiFeature feature, CancellationToken ct)
    {
        if (!master.Value.Enabled) return false;
        return await db.Set<AiFeatureSwitch>().AsNoTracking()
            .AnyAsync(x => x.Feature == feature.ToString() && x.IsEnabled, ct);
    }

    public async Task<AiAdminResult> SetAsync(Guid adminId, AiFeature feature, bool enabled, CancellationToken ct)
    {
        if (!Enum.IsDefined(feature)) return AiAdminResult.Fail("Error.Feature");
        var row = await db.Set<AiFeatureSwitch>().SingleOrDefaultAsync(x => x.Feature == feature.ToString(), ct);
        if (row is null)
        {
            row = new AiFeatureSwitch { Feature = feature.ToString() };
            db.Add(row);
        }
        row.IsEnabled = enabled;
        row.UpdatedByUserId = adminId;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        AiAdminAudit.Record(db, adminId, enabled ? "FeatureEnabled" : "FeatureDisabled", "Feature", feature.ToString());
        await db.SaveChangesAsync(ct);
        return AiAdminResult.Success();
    }
}
