namespace Orbit.Web.Data;

/// <summary>
/// The only numeric plan limits that still exist. By the owner's rules (COMMERCIAL-BUSINESS-RULES, 2026-12-18 update)
/// there is deliberately NO commercial limit on teachers, students, school classes, students per channel, or
/// lessons (manual or published) - those fields were removed on purpose so nothing can enforce them by accident.
/// <para>Classes = how many PRIVATE educational channels a teacher may own (Free 1, Pro 10).
/// Labs, Assignments and Jobs are monthly allowances; StorageBytes is the storage quota.</para>
/// </summary>
public sealed record SubscriptionLimits(int Classes, int Labs, int Assignments, int? Jobs, long StorageBytes);

public sealed record SubscriptionFeatures(bool Publishing, bool Planning, bool BasicReports,
    bool AdvancedReports, bool Productivity, bool Recruitment, bool SchoolStats);

public sealed record SubscriptionPlan(string Id, string Name, string OwnerKind,
    SubscriptionLimits Limits, SubscriptionFeatures Features);

public enum SubscriptionFeature
{
    Publishing, Assignments, LessonPublishing, Planning, Labs, Classes,
    BasicReports, AdvancedReports, Productivity, Recruitment, SchoolStats
}

public enum SubscriptionResourceKind { Lesson, Assignment, Job, Lab }

public enum ProDuration { ThirtyDays, NinetyDays, OneYear, Custom, Unlimited }

public static class SubscriptionCatalog
{
    public const string TeacherFreeId = "teacher-free";
    public const string TeacherProId = "teacher-pro";
    public const string SchoolFreeId = "school-starter";
    public const string SchoolProId = "school-pro";

    private const long Mb = 1024L * 1024;
    private const long Gb = 1024L * Mb;

    /// <summary>Students have no plan/tier concept (COMMERCIAL-BUSINESS-RULES-2026-12-14 §8), so - exactly like
    /// their flat 50 monthly AI credits in AiCreditLedgerService - their 500 MB storage allowance is a flat
    /// constant here rather than a SubscriptionPlan entry.</summary>
    public const long StudentStorageBytes = 500 * Mb;

    private static readonly IReadOnlyDictionary<string, SubscriptionPlan> Plans =
        new Dictionary<string, SubscriptionPlan>(StringComparer.Ordinal)
        {
            [TeacherFreeId] = new(TeacherFreeId, "Teacher Free", "Teacher",
                new(1, 10, 5, null, 1 * Gb),
                new(true, true, true, false, false, false, false)),
            [TeacherProId] = new(TeacherProId, "Teacher Pro", "Teacher",
                new(10, 100, 50, null, 20 * Gb),
                new(true, true, true, true, true, false, false)),
            [SchoolFreeId] = new(SchoolFreeId, "Free School", "School",
                new(10, 200, 100, 3, 5 * Gb),
                new(true, true, true, false, true, true, false)),
            [SchoolProId] = new(SchoolProId, "School Pro", "School",
                new(100, 2000, 1000, 100, 250 * Gb),
                new(true, true, true, true, true, true, true))
        };

    public static IReadOnlyCollection<SubscriptionPlan> All => Plans.Values.ToArray();
    public static SubscriptionPlan Get(string id) => Plans.TryGetValue(id, out var plan)
        ? plan : throw new ArgumentOutOfRangeException(nameof(id), "Unknown subscription plan.");
    public static string FreeId(string ownerKind) => ownerKind switch
    {
        "Teacher" => TeacherFreeId,
        "School" => SchoolFreeId,
        _ => throw new ArgumentOutOfRangeException(nameof(ownerKind))
    };

    public static SubscriptionPlan Effective(OrbitSubscription? subscription, string ownerKind, DateTimeOffset utcNow)
    {
        if (subscription is null) return Get(FreeId(ownerKind));
        var plan = Get(subscription.PlanId);
        if (subscription.OwnerKind != ownerKind || plan.OwnerKind != ownerKind)
            throw new InvalidOperationException("Subscription owner and plan do not match.");
        var pro = subscription.PlanId is TeacherProId or SchoolProId;
        return pro && (subscription.ProActivatedAt is null || subscription.ProActivatedAt > utcNow ||
            subscription.ProExpiresAt <= utcNow) ? Get(FreeId(ownerKind)) : plan;
    }

    public static DateOnly UtcMonth(DateTimeOffset at)
    {
        var utc = at.ToUniversalTime();
        return new DateOnly(utc.Year, utc.Month, 1);
    }

    public static (DateTimeOffset Start, DateTimeOffset End) UtcMonthBounds(DateTimeOffset at)
    {
        var first = UtcMonth(at);
        return (new DateTimeOffset(first.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            new DateTimeOffset(first.AddMonths(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero));
    }

    public static DateTimeOffset? ProExpiration(DateTimeOffset activatedAt, ProDuration duration,
        DateTimeOffset? customExpiration = null)
    {
        var start = activatedAt.ToUniversalTime();
        var expiration = duration switch
        {
            ProDuration.ThirtyDays => start.AddDays(30),
            ProDuration.NinetyDays => start.AddDays(90),
            ProDuration.OneYear => start.AddYears(1),
            ProDuration.Custom => customExpiration?.ToUniversalTime() ??
                throw new ArgumentException("Custom expiration is required.", nameof(customExpiration)),
            ProDuration.Unlimited => (DateTimeOffset?)null,
            _ => throw new ArgumentOutOfRangeException(nameof(duration))
        };
        if (expiration <= start) throw new ArgumentOutOfRangeException(nameof(customExpiration));
        return expiration;
    }
}
