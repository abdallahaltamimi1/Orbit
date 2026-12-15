using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Orbit.Web.Data;

public sealed record SubscriptionEntitlement(Guid OwnerId, string OwnerKind, Guid? SubscriptionId,
    SubscriptionPlan Plan, DateTimeOffset? ProExpiresAt, SchoolTeacherSubscriptionPermission? SchoolPermission)
{
    public bool Allows(SubscriptionFeature feature) => feature switch
    {
        SubscriptionFeature.Publishing => Plan.Features.Publishing && (SchoolPermission?.Publishing ?? true),
        SubscriptionFeature.Assignments => Plan.Features.Publishing && (SchoolPermission?.Publishing ?? true) && (SchoolPermission?.Assignments ?? true),
        SubscriptionFeature.LessonPublishing => Plan.Features.Publishing && (SchoolPermission?.Publishing ?? true) && (SchoolPermission?.LessonPublishing ?? true),
        SubscriptionFeature.Planning => Plan.Features.Planning && (SchoolPermission?.Planning ?? true),
        SubscriptionFeature.Labs => SchoolPermission?.Labs ?? true,
        SubscriptionFeature.Classes => SchoolPermission?.Classes ?? true,
        SubscriptionFeature.BasicReports => Plan.Features.BasicReports && (SchoolPermission?.BasicReports ?? true),
        SubscriptionFeature.AdvancedReports => Plan.Features.AdvancedReports && (SchoolPermission?.AdvancedReports ?? true),
        SubscriptionFeature.Productivity => Plan.Features.Productivity && (SchoolPermission?.Productivity ?? true),
        SubscriptionFeature.Recruitment => Plan.Features.Recruitment,
        SubscriptionFeature.SchoolStats => Plan.Features.SchoolStats,
        _ => false
    };
}

public sealed class SubscriptionEntitlements(OrbitIdentityContext db, PublicationClock publicationClock,
    Orbit.Web.Commercial.CommercialExtensionService extensions)
{
    public async Task<SubscriptionEntitlement?> PersonalTeacher(Guid userId, DateTimeOffset utcNow, CancellationToken ct)
    {
        var eligible = await (from user in db.Users.AsNoTracking()
            join link in db.UserRoles.AsNoTracking() on user.Id equals link.UserId
            join role in db.Roles.AsNoTracking() on link.RoleId equals role.Id
            where user.Id == userId && user.AccountStatus == "Active" && !user.MustChangePassword &&
                  role.NormalizedName == "TEACHER"
            select user.Id).AnyAsync(ct);
        return eligible ? await Resolve("Teacher", userId, utcNow, null, ct) : null;
    }

    public async Task<SubscriptionEntitlement?> SchoolTeacher(Guid userId, Guid schoolId,
        DateTimeOffset utcNow, CancellationToken ct)
    {
        var roster = await (from user in db.Users.AsNoTracking()
            join link in db.UserRoles.AsNoTracking() on user.Id equals link.UserId
            join role in db.Roles.AsNoTracking() on link.RoleId equals role.Id
            join teacher in db.Set<TeacherRecord>().AsNoTracking() on user.Id equals teacher.UserId
            join member in db.Set<SchoolTeacher>().AsNoTracking() on teacher.Id equals member.TeacherId
            join school in db.Set<School>().AsNoTracking() on member.SchoolId equals school.Id
            where user.Id == userId && user.AccountStatus == "Active" && !user.MustChangePassword &&
                  role.NormalizedName == "TEACHER" && member.SchoolId == schoolId &&
                  member.Status == "Active" && school.Status == "Approved"
            select member.Id).SingleOrDefaultAsync(ct);
        if (roster == Guid.Empty) return null;
        var permission = await db.Set<SchoolTeacherSubscriptionPermission>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.SchoolTeacherId == roster, ct);
        return await Resolve("School", schoolId, utcNow, permission, ct);
    }

    public async Task<SubscriptionEntitlement?> School(Guid schoolId, DateTimeOffset utcNow, CancellationToken ct)
    {
        if (!await db.Set<School>().AsNoTracking().AnyAsync(x => x.Id == schoolId && x.Status == "Approved", ct))
            return null;
        return await Resolve("School", schoolId, utcNow, null, ct);
    }

    private async Task<SubscriptionEntitlement> Resolve(string kind, Guid ownerId, DateTimeOffset utcNow,
        SchoolTeacherSubscriptionPermission? permission, CancellationToken ct)
    {
        var row = await db.Set<OrbitSubscription>().AsNoTracking().SingleOrDefaultAsync(x =>
            kind == "Teacher" ? x.TeacherUserId == ownerId : x.SchoolId == ownerId, ct);
        var plan = SubscriptionCatalog.Effective(row, kind, utcNow);
        return new(ownerId, kind, row?.Id, plan, row?.ProExpiresAt, permission);
    }

    public async Task<int> MonthlyUsage(string ownerKind, Guid ownerId, SubscriptionResourceKind resourceKind,
        DateTimeOffset utcNow, CancellationToken ct)
    {
        if (ownerKind is not ("Teacher" or "School") || !Enum.IsDefined(resourceKind))
            throw new ArgumentOutOfRangeException(nameof(ownerKind));
        var resource = resourceKind.ToString();
        var period = SubscriptionCatalog.UtcMonth(utcNow);
        var events = from usage in db.Set<SubscriptionUsageEvent>().AsNoTracking()
            join subscription in db.Set<OrbitSubscription>().AsNoTracking() on usage.SubscriptionId equals subscription.Id
            where subscription.OwnerKind == ownerKind &&
                  (ownerKind == "Teacher" ? subscription.TeacherUserId == ownerId : subscription.SchoolId == ownerId) &&
                  usage.ResourceKind == resource && usage.PeriodStart == period
            select usage;
        // This reports known server usage events only. Existing publication history needs
        // a separately approved, durable initialization before it can enforce quotas.
        return await events.CountAsync(ct);
    }

    // Call under the existing school transaction and lock, immediately before publication.
    // Count published resources themselves so records created before usage tracking still count.
    public async Task<bool> CanPublishAssignment(Guid teacherUserId, Guid schoolId,
        DateTimeOffset now, CancellationToken ct)
    {
        var entitlement = await SchoolTeacher(teacherUserId, schoolId, now, ct);
        if (entitlement is null || !entitlement.Allows(SubscriptionFeature.Assignments)) return false;
        var (start, end) = SubscriptionCatalog.UtcMonthBounds(now);
        var legacy = await db.Set<EducationalAssignment>().AsNoTracking().CountAsync(row =>
            row.SchoolId == schoolId && row.PublishedAt >= start && row.PublishedAt < end &&
            !db.Set<SubscriptionUsageEvent>().Any(usage => usage.ResourceKind == "Assignment" &&
                usage.ResourceId == row.Id), ct);
        var recorded = await MonthlyUsage("School", schoolId, SubscriptionResourceKind.Assignment, now, ct);
        return legacy + recorded < entitlement.Plan.Limits.Assignments;
    }

    public async Task<DateTimeOffset?> CanPublishLesson(Guid teacherUserId, EducationalChannel channel,
        DateTimeOffset now, CancellationToken ct)
    {
        var schoolId = channel.Kind == "School" ? channel.SchoolId : null;
        var ownerKind = schoolId.HasValue ? "School" : "Teacher";
        var ownerId = schoolId ?? teacherUserId;
        // Serialize across channels before reading the current plan. This also
        // orders publication against an administrator's downgrade transaction.
        await GetOrCreateForUpdate(ownerKind, ownerId, ct);
        now = publicationClock.UtcNow;
        var entitlement = schoolId.HasValue
            ? await SchoolTeacher(teacherUserId, schoolId.Value, now, ct)
            : await PersonalTeacher(teacherUserId, now, ct);
        if (entitlement is null || !entitlement.Allows(SubscriptionFeature.LessonPublishing)) return null;
        var (start, end) = SubscriptionCatalog.UtcMonthBounds(now);
        var legacy = schoolId.HasValue
            ? await (from post in db.Set<ChannelPost>().AsNoTracking()
                     join owner in db.Set<EducationalChannel>().AsNoTracking() on post.ChannelId equals owner.Id
                     where owner.Kind == "School" && owner.SchoolId == schoolId && post.Kind == "Lesson" &&
                           post.CreatedAt >= start && post.CreatedAt < end &&
                           !db.Set<SubscriptionUsageEvent>().Any(usage => usage.ResourceKind == "Lesson" &&
                               usage.ResourceId == post.Id)
                     select post.Id).CountAsync(ct)
            : await (from post in db.Set<ChannelPost>().AsNoTracking()
                     join owner in db.Set<EducationalChannel>().AsNoTracking() on post.ChannelId equals owner.Id
                     where owner.Kind == "Independent" && owner.OwnerUserId == teacherUserId &&
                           post.Kind == "Lesson" && post.CreatedAt >= start && post.CreatedAt < end &&
                           !db.Set<SubscriptionUsageEvent>().Any(usage => usage.ResourceKind == "Lesson" &&
                               usage.ResourceId == post.Id)
                     select post.Id).CountAsync(ct);
        var recorded = await MonthlyUsage(entitlement.OwnerKind, entitlement.OwnerId,
            SubscriptionResourceKind.Lesson, now, ct);
        return legacy + recorded < entitlement.Plan.Limits.Lessons ? now : null;
    }

    public async Task<bool> CanPublishJob(Guid schoolId, DateTimeOffset now, CancellationToken ct)
    {
        var entitlement = await School(schoolId, now, ct);
        if (entitlement is null || !entitlement.Allows(SubscriptionFeature.Recruitment)) return false;
        var (start, end) = SubscriptionCatalog.UtcMonthBounds(now);
        // RecruitmentAudits records the actual publication time even though the
        // opportunity row does not. Count distinct older publications not yet in usage.
        var legacy = await db.Set<RecruitmentAudit>().AsNoTracking()
            .Where(row => row.SchoolId == schoolId && row.Action == "JobPublished" &&
                row.OccurredAt >= start && row.OccurredAt < end &&
                !db.Set<SubscriptionUsageEvent>().Any(usage => usage.ResourceKind == "Job" &&
                    usage.ResourceId == row.OpportunityId))
            .Select(row => row.OpportunityId).Distinct().CountAsync(ct);
        var recorded = await MonthlyUsage("School", schoolId, SubscriptionResourceKind.Job, now, ct);
        return legacy + recorded < entitlement.Plan.Limits.Jobs.GetValueOrDefault();
    }

    public async Task<bool> CanAddTeacher(Guid schoolId, CancellationToken ct)
    {
        var plan = await School(schoolId, DateTimeOffset.UtcNow, ct);
        if (plan is null) return false;
        var count = await db.Set<SchoolTeacher>().AsNoTracking()
            .CountAsync(row => row.SchoolId == schoolId && row.Status == "Active", ct);
        // Extension packages add capacity on top of the base plan - purchased, server-read, never a UI-only bump.
        var extra = await extensions.ExtraCapacityAsync("School", schoolId, "Teachers", ct);
        return count < plan.Plan.Limits.Teachers.GetValueOrDefault() + extra;
    }

    public async Task<bool> CanAddStudent(Guid schoolId, Guid yearId, Guid sectionId, CancellationToken ct)
    {
        var plan = await School(schoolId, DateTimeOffset.UtcNow, ct);
        if (plan is null) return false;
        var students = await db.Set<SchoolStudent>().AsNoTracking()
            .CountAsync(row => row.SchoolId == schoolId && row.Status == "Enrolled", ct);
        var extraStudents = await extensions.ExtraCapacityAsync("School", schoolId, "Students", ct);
        if (students >= plan.Plan.Limits.Students.GetValueOrDefault() + extraStudents) return false;
        var inSection = await db.Set<EnrollmentPlacement>().AsNoTracking()
            .CountAsync(row => row.SchoolId == schoolId && row.AcademicYearId == yearId &&
                row.SectionId == sectionId && row.EffectiveTo == null, ct);
        return inSection < plan.Plan.Limits.StudentsPerClass;
    }

    public sealed record StorageStatus(bool Allowed, long UsedBytes, long LimitBytes)
    {
        public double UsedFraction => LimitBytes <= 0 ? 1.0 : Math.Min(1.0, (double)UsedBytes / LimitBytes);
        public bool AtWarningThreshold => UsedFraction >= 0.8;
        public bool Exhausted => UsedBytes >= LimitBytes;
    }

    /// <summary>Real bytes used vs. the owner's real limit (base plan allowance, or the flat Student constant,
    /// plus any purchased Storage extension packages) - the one place "how much storage does this owner have"
    /// is computed, so every page and every upload check reads the same number.</summary>
    public async Task<StorageStatus> StorageStatusAsync(string ownerKind, Guid ownerId, DateTimeOffset now, CancellationToken ct)
    {
        long baseLimit;
        if (ownerKind == "Student")
        {
            baseLimit = SubscriptionCatalog.StudentStorageBytes;
        }
        else
        {
            var entitlement = ownerKind == "Teacher" ? await PersonalTeacher(ownerId, now, ct) : await School(ownerId, now, ct);
            if (entitlement is null) return new StorageStatus(false, 0, 0);
            baseLimit = entitlement.Plan.Limits.StorageBytes;
        }
        var extraGb = await extensions.ExtraCapacityAsync(ownerKind, ownerId, "Storage", ct);
        var used = await extensions.UsedStorageBytesAsync(ownerKind, ownerId, ct);
        return new StorageStatus(true, used, baseLimit + extraGb * 1024L * 1024 * 1024);
    }

    /// <summary>Server-side enforcement for a new upload of <paramref name="additionalBytes"/> net new bytes -
    /// never the UI alone. A caller replacing an existing file with a smaller or equal one must pass a
    /// non-positive delta (or 0), which this always allows: shrinking or deleting content can never be blocked
    /// by a quota.</summary>
    public async Task<bool> CanUploadFile(string ownerKind, Guid ownerId, long additionalBytes, DateTimeOffset now, CancellationToken ct)
    {
        if (additionalBytes <= 0) return true;
        var status = await StorageStatusAsync(ownerKind, ownerId, now, ct);
        return status.Allowed && status.UsedBytes + additionalBytes <= status.LimitBytes;
    }

    public async Task<bool> CanAddSections(Guid schoolId, Guid yearId, int requested, CancellationToken ct)
    {
        var plan = await School(schoolId, DateTimeOffset.UtcNow, ct);
        if (plan is null) return false;
        var count = await db.Set<Section>().AsNoTracking()
            .CountAsync(row => row.SchoolId == schoolId && row.AcademicYearId == yearId && row.Status == "Active", ct);
        return count + requested <= plan.Plan.Limits.Classes;
    }

    public async Task<bool> CanCreatePrivateChannel(Guid teacherUserId, CancellationToken ct)
    {
        var plan = await PersonalTeacher(teacherUserId, DateTimeOffset.UtcNow, ct);
        if (plan is null || !plan.Allows(SubscriptionFeature.Classes)) return false;
        var count = await db.Set<EducationalChannel>().AsNoTracking().CountAsync(row =>
            row.Kind == "Independent" && row.OwnerUserId == teacherUserId && row.IsPrivate &&
            row.Status == "Active", ct);
        return count < plan.Plan.Limits.Classes;
    }

    public async Task<bool> CanJoinPrivateChannel(Guid teacherUserId, Guid channelId, CancellationToken ct)
    {
        var plan = await PersonalTeacher(teacherUserId, DateTimeOffset.UtcNow, ct);
        if (plan is null || !plan.Allows(SubscriptionFeature.Classes)) return false;
        var count = await db.Set<ChannelMembership>().AsNoTracking().CountAsync(row =>
            row.ChannelId == channelId && row.Status == "Active" && row.LeftAt == null, ct);
        return count < plan.Plan.Limits.StudentsPerClass;
    }

    public async Task RecordPublication(string ownerKind, Guid ownerId, Guid actorId,
        SubscriptionResourceKind kind, Guid resourceId, DateTimeOffset now, CancellationToken ct)
    {
        var subscription = await GetOrCreateForUpdate(ownerKind, ownerId, ct);
        db.Add(new SubscriptionUsageEvent
        {
            Id = Guid.NewGuid(), SubscriptionId = subscription.Id, ActorUserId = actorId,
            ResourceKind = kind.ToString(), ResourceId = resourceId,
            PeriodStart = SubscriptionCatalog.UtcMonth(now), CountedAt = now
        });
    }

    // Future quota writes must call this inside their existing serializable business transaction.
    // Locking the owner first makes the first subscription row safe under concurrent requests.
    public async Task<OrbitSubscription> GetOrCreateForUpdate(string ownerKind, Guid ownerId, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
            throw new InvalidOperationException("A serializable transaction is required.");
        if (ownerKind is not ("Teacher" or "School")) throw new ArgumentOutOfRangeException(nameof(ownerKind));
        var locked = ownerKind == "Teacher"
            ? await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] FROM dbo.AspNetUsers WITH (UPDLOCK,HOLDLOCK) WHERE Id={ownerId}").AnyAsync(ct)
            : await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK,HOLDLOCK) WHERE Id={ownerId}").AnyAsync(ct);
        if (!locked) throw new InvalidOperationException("Subscription owner is unavailable.");
        var row = await db.Set<OrbitSubscription>().SingleOrDefaultAsync(x =>
            ownerKind == "Teacher" ? x.TeacherUserId == ownerId : x.SchoolId == ownerId, ct);
        if (row is not null) return row;
        var now = DateTimeOffset.UtcNow;
        row = new OrbitSubscription
        {
            Id = Guid.NewGuid(), OwnerKind = ownerKind,
            TeacherUserId = ownerKind == "Teacher" ? ownerId : null,
            SchoolId = ownerKind == "School" ? ownerId : null,
            PlanId = SubscriptionCatalog.FreeId(ownerKind), CreatedAt = now, UpdatedAt = now
        };
        db.Add(row);
        await db.SaveChangesAsync(ct);
        return row;
    }
}
