using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

// The tables of Smart Academic Scheduling. All of them are new: the existing assignment and timetable tables keep their columns.
// A set of periods is stored as one number with a bit for each period of the week (see Orbit.Web.Scheduling.WeekGrid).

/// <summary>The school week of one academic year: how many periods each day has, and when no lesson may be held.</summary>
public sealed class SchedulingWeek
{
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    /// <summary>Five digits, Sunday to Thursday, each 0 to 7. "77776" is a shorter Thursday, "0" a day without school.</summary>
    public string PeriodsPerDay { get; set; } = "77777";
    public long BlockedPeriods { get; set; }
    /// <summary>The break is after this period. Lessons before and after it are not counted as consecutive.</summary>
    public byte? BreakAfter { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>How many periods a week a subject needs in a grade. A row with a section is an exception for that section alone.</summary>
public sealed class SchedulingRequirement
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid GradeId { get; set; }
    public Guid? SectionId { get; set; }
    public Guid SubjectId { get; set; }
    public byte Periods { get; set; }
    public byte? MaxPerDay { get; set; }
    public Guid? ResourceId { get; set; }
    /// <summary>How many of the periods are held in the shared room or laboratory.</summary>
    public byte ResourcePeriods { get; set; }
}

/// <summary>What the school decided about one teacher: the weekly workload (نصاب) and when the teacher cannot teach.</summary>
public sealed class SchedulingTeacher
{
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid SchoolTeacherId { get; set; }
    public byte? MaxPerWeek { get; set; }
    public byte? MaxPerDay { get; set; }
    public long UnavailablePeriods { get; set; }
}

/// <summary>A subject that the school allows a teacher to teach, besides the primary subject in the teacher's profile.</summary>
public sealed class SchedulingTeacherSubject
{
    public Guid SchoolId { get; set; }
    public Guid SchoolTeacherId { get; set; }
    public Guid SubjectId { get; set; }
}

/// <summary>A room that classes share, such as a laboratory. Capacity is the number of classes that fit at the same time.</summary>
public sealed class SchedulingResource
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public string Name { get; set; } = "";
    public byte Capacity { get; set; } = 1;
}

/// <summary>One rule or wish of the school. The columns are the fields of Orbit.Web.Scheduling.PlanRule.</summary>
public sealed class SchedulingRule
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public string Kind { get; set; } = "";
    /// <summary>True: must be kept. False: kept as well as possible.</summary>
    public bool Required { get; set; }
    public string Target { get; set; } = "";
    public Guid? TargetId { get; set; }
    public string? Second { get; set; }
    public Guid? SecondId { get; set; }
    public byte Days { get; set; }
    public byte Periods { get; set; }
    public byte? Count { get; set; }
    /// <summary>The sentence that the manager wrote, when the rule comes from one.</summary>
    public string? Note { get; set; }
    public Guid CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// A proposal: a distribution of classes or a timetable. It changes nothing in the school until a manager approves it. The content is kept as
/// JSON because it is only a proposal; the approved result is written into the ordinary assignment and timetable tables.
/// </summary>
public sealed class SchedulingPlan
{
    public const string Assignments = "Assignments", Timetable = "Timetable";
    public const string Draft = "Draft", Applied = "Applied", Published = "Published", Discarded = "Discarded";

    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public string Kind { get; set; } = "";
    public string Status { get; set; } = Draft;
    public string ContentJson { get; set; } = "{}";
    public Guid CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid? DecidedById { get; set; }
    public DateTime? DecidedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

/// <summary>Which shared room a lesson of a saved timetable uses. Without a row, the use of a room is not recorded for that lesson.</summary>
public sealed class TimetableCellResource
{
    public Guid CellId { get; set; }
    public Guid SchoolId { get; set; }
    public Guid ResourceId { get; set; }
}

internal static class SchedulingConfiguration
{
    // One bit for each of the 35 periods.
    private const string WholeWeek = "34359738367";

    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<SchedulingWeek>(row =>
        {
            row.ToTable("SchedulingWeeks", table =>
            {
                table.HasCheckConstraint("CK_SchedulingWeeks_Days", "[PeriodsPerDay] LIKE '[0-7][0-7][0-7][0-7][0-7]'");
                table.HasCheckConstraint("CK_SchedulingWeeks_Blocked", $"[BlockedPeriods] BETWEEN 0 AND {WholeWeek}");
                table.HasCheckConstraint("CK_SchedulingWeeks_Break", "[BreakAfter] IS NULL OR [BreakAfter] BETWEEN 1 AND 6");
            });
            row.HasKey(x => new { x.SchoolId, x.AcademicYearId });
            row.Property(x => x.PeriodsPerDay).HasMaxLength(5).IsUnicode(false).IsFixedLength();
            row.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)");
            Year(row.HasOne<AcademicYear>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId }));
        });

        builder.Entity<SchedulingResource>(row =>
        {
            row.ToTable("SchedulingResources", table => table.HasCheckConstraint("CK_SchedulingResources_Capacity", "[Capacity] BETWEEN 1 AND 20"));
            row.HasAlternateKey(x => new { x.SchoolId, x.Id });
            row.Property(x => x.Id).ValueGeneratedNever();
            row.Property(x => x.Name).HasMaxLength(80);
            row.HasIndex(x => new { x.SchoolId, x.Name }).IsUnique();
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<SchedulingRequirement>(row =>
        {
            row.ToTable("SchedulingRequirements", table =>
            {
                table.HasCheckConstraint("CK_SchedulingRequirements_Periods", "[Periods] BETWEEN 0 AND 35");
                table.HasCheckConstraint("CK_SchedulingRequirements_MaxPerDay", "[MaxPerDay] IS NULL OR [MaxPerDay] BETWEEN 1 AND 7");
                table.HasCheckConstraint("CK_SchedulingRequirements_Resource",
                    "([ResourceId] IS NULL AND [ResourcePeriods] = 0) OR ([ResourceId] IS NOT NULL AND [ResourcePeriods] BETWEEN 1 AND [Periods])");
            });
            row.Property(x => x.Id).ValueGeneratedNever();
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.GradeId, x.SubjectId }).IsUnique().HasFilter("[SectionId] IS NULL")
                .HasDatabaseName("UX_SchedulingRequirements_Grade");
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.SectionId, x.SubjectId }).IsUnique().HasFilter("[SectionId] IS NOT NULL")
                .HasDatabaseName("UX_SchedulingRequirements_Section");
            Year(row.HasOne<AcademicYear>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId }));
            row.HasOne<Grade>().WithMany().HasForeignKey(x => new { x.SchoolId, x.GradeId }).HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<Section>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId, x.SectionId })
                .HasPrincipalKey(x => new { x.SchoolId, x.AcademicYearId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SchoolSubject>().WithMany().HasForeignKey(x => new { x.SchoolId, x.SubjectId }).HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SchedulingResource>().WithMany().HasForeignKey(x => new { x.SchoolId, x.ResourceId }).HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<SchedulingTeacher>(row =>
        {
            row.ToTable("SchedulingTeachers", table =>
            {
                table.HasCheckConstraint("CK_SchedulingTeachers_Week", "[MaxPerWeek] IS NULL OR [MaxPerWeek] BETWEEN 1 AND 35");
                table.HasCheckConstraint("CK_SchedulingTeachers_Day", "[MaxPerDay] IS NULL OR [MaxPerDay] BETWEEN 1 AND 7");
                table.HasCheckConstraint("CK_SchedulingTeachers_Unavailable", $"[UnavailablePeriods] BETWEEN 0 AND {WholeWeek}");
            });
            row.HasKey(x => new { x.SchoolId, x.AcademicYearId, x.SchoolTeacherId });
            Year(row.HasOne<AcademicYear>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId }));
            row.HasOne<SchoolTeacher>().WithMany().HasForeignKey(x => new { x.SchoolId, x.SchoolTeacherId }).HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<SchedulingTeacherSubject>(row =>
        {
            row.ToTable("SchedulingTeacherSubjects");
            row.HasKey(x => new { x.SchoolId, x.SchoolTeacherId, x.SubjectId });
            row.HasOne<SchoolTeacher>().WithMany().HasForeignKey(x => new { x.SchoolId, x.SchoolTeacherId }).HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SchoolSubject>().WithMany().HasForeignKey(x => new { x.SchoolId, x.SubjectId }).HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<SchedulingRule>(row =>
        {
            // TargetId has no foreign key because it may name a teacher, a subject, a class or a room. A rule about something that no
            // longer exists is reported on the page and never used.
            row.ToTable("SchedulingRules", table => table.HasCheckConstraint("CK_SchedulingRules_Bits", "[Days] <= 31 AND [Periods] <= 127"));
            row.Property(x => x.Id).ValueGeneratedNever();
            row.Property(x => x.Kind).HasMaxLength(24).IsUnicode(false);
            row.Property(x => x.Target).HasMaxLength(24).IsUnicode(false);
            row.Property(x => x.Second).HasMaxLength(24).IsUnicode(false);
            row.Property(x => x.Note).HasMaxLength(500);
            row.Property(x => x.CreatedAt).HasColumnType("datetime2(3)");
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId });
            Year(row.HasOne<AcademicYear>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId }));
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<SchedulingPlan>(row =>
        {
            row.ToTable("SchedulingPlans", table =>
            {
                table.HasCheckConstraint("CK_SchedulingPlans_Kind", "[Kind] IN ('Assignments', 'Timetable')");
                table.HasCheckConstraint("CK_SchedulingPlans_Status", "[Status] IN ('Draft', 'Applied', 'Published', 'Discarded')");
                table.HasCheckConstraint("CK_SchedulingPlans_Json", "ISJSON([ContentJson]) = 1");
            });
            row.Property(x => x.Id).ValueGeneratedNever();
            row.Property(x => x.Kind).HasMaxLength(16).IsUnicode(false);
            row.Property(x => x.Status).HasMaxLength(16).IsUnicode(false);
            row.Property(x => x.CreatedAt).HasColumnType("datetime2(3)");
            row.Property(x => x.DecidedAt).HasColumnType("datetime2(3)");
            row.Property(x => x.Version).IsRowVersion();
            row.HasIndex(x => new { x.SchoolId, x.AcademicYearId, x.Kind, x.CreatedAt });
            Year(row.HasOne<AcademicYear>().WithMany().HasForeignKey(x => new { x.SchoolId, x.AcademicYearId }));
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.DecidedById).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<TimetableCellResource>(row =>
        {
            row.ToTable("TimetableCellResources");
            row.HasKey(x => x.CellId);
            row.Property(x => x.CellId).ValueGeneratedNever();
            row.HasOne<TimetableCell>().WithOne().HasForeignKey<TimetableCellResource>(x => x.CellId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<SchedulingResource>().WithMany().HasForeignKey(x => new { x.SchoolId, x.ResourceId }).HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        });
    }

    private static void Year<T>(Microsoft.EntityFrameworkCore.Metadata.Builders.ReferenceCollectionBuilder<AcademicYear, T> link) where T : class =>
        link.HasPrincipalKey(x => new { x.SchoolId, x.Id }).OnDelete(DeleteBehavior.NoAction);
}

/// <summary>Whether the tables exist in this database. Until the migration is approved and applied, the page says so and the rest of ORBIT is unchanged.</summary>
public static class SchedulingAvailability
{
    private static readonly ConcurrentDictionary<string, bool> Ready = new();

    public static async Task<bool> IsReadyAsync(OrbitIdentityContext db, CancellationToken ct)
    {
        var database = db.Database.GetConnectionString() ?? "";
        if (Ready.ContainsKey(database)) return true;
        // The migration runs in one transaction, so these two tables stand for all of them.
        var found = await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] WHERE OBJECT_ID(N'dbo.SchedulingPlans', N'U') IS NOT NULL
                AND OBJECT_ID(N'dbo.TimetableCellResources', N'U') IS NOT NULL
            """).AnyAsync(ct);
        if (found) Ready[database] = true;
        return found;
    }
}
