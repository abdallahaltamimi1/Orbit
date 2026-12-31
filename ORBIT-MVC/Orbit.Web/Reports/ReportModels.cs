using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Orbit.Web.Data;

namespace Orbit.Web.Reports;

// The contract between the reports backend and the pages (docs/CODEX-AI-REPORTING-FRONTEND-REQUIREMENTS-2026-12-22.md, section 4).
// Nothing here depends on AI: a report is a database query, plain calculations and this shape.

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReportValueKind { Text, Person, Number, Percent, Date, Status }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReportFilterType { Search, School, Year, DateRange, Grade, Section, Subject, Teacher, Student, Status, Role, Plan, Provider, Category }

/// <summary>
/// For whom a report runs. The address decides it (/reports, /teacher/reports or /admin/reports), and the database check decides whether the person may.
/// Student has no report pages: a student reads the own figures through the assistant only.
/// </summary>
[Flags]
public enum ReportAudience { School = 1, Teacher = 2, Admin = 4, Student = 8 }

/// <summary>Empty: no rows for these filters. NotRecorded: ORBIT holds no data of this kind for the chosen school and period.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReportAvailability { Available, Empty, NotRecorded }

/// <summary>The query string shared by the page data, the exports and the analysis. The role and the allowed schools never come from here.</summary>
public sealed class ReportQuery
{
    public Guid? School { get; set; }
    public Guid? Year { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public Guid? Grade { get; set; }
    public Guid? Section { get; set; }
    public Guid? Subject { get; set; }
    public Guid? Teacher { get; set; }
    public Guid? Student { get; set; }
    [StringLength(40)] public string? Status { get; set; }
    // Platform admin reports only.
    [StringLength(40)] public string? Role { get; set; }
    [StringLength(40)] public string? Plan { get; set; }
    [StringLength(40)] public string? Provider { get; set; }
    [StringLength(40)] public string? Category { get; set; }
    [StringLength(100)] public string? Search { get; set; }
    [StringLength(40)] public string? Sort { get; set; }
    [RegularExpression("asc|desc")] public string? Direction { get; set; }
    /// <summary>The days a platform report is compared with, when the caller chose them. Not public, so an address can never set it.</summary>
    internal (DateOnly From, DateOnly To)? ComparedWith { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

/// <param name="CountColumn">For a Percent column: the columns that hold the numbers behind it, for example 5 of 7.</param>
/// <param name="SortBy">A hidden row value to sort by, for example the grade's level instead of its name.</param>
public sealed record ReportColumn(string Key, string Label, ReportValueKind Kind = ReportValueKind.Text, bool Sortable = true,
    string? CountColumn = null, string? TotalColumn = null, [property: JsonIgnore] string? SortBy = null);

/// <summary>Values by column key: text, number, date (yyyy-MM-dd) or null when there is nothing to calculate. A Status column adds "{key}Code".</summary>
public sealed record ReportRow(IReadOnlyDictionary<string, object?> Values, string? Url = null);

/// <param name="Previous">The same figure for the period of equal length just before the chosen one. Null when no period was chosen. The notes of the report name its days.</param>
public sealed record ReportFact(string Key, string Label, object? Value, ReportValueKind Kind = ReportValueKind.Number, string? Note = null, object? Previous = null);
public sealed record ReportSeries(string Name, IReadOnlyList<decimal?> Values);
public sealed record ReportChart(string Id, string Title, string Type, string XLabel, string YLabel, string Unit,
    IReadOnlyList<string> Categories, IReadOnlyList<ReportSeries> Series);
public sealed record ReportOption(string Value, string Label, string? Parent = null);
/// <param name="Required">The report has nothing to show before this is chosen, for example the student of a student report.</param>
public sealed record ReportFilter(string Name, ReportFilterType Type, string? Value, IReadOnlyList<ReportOption> Options, string? DependsOn = null, bool Required = false);
public sealed record ReportListItem(string Key, string Title, string Description, string Url);

public sealed record ReportView(string Key, string Title, string Description, DateTimeOffset GeneratedAt, string Scope,
    IReadOnlyList<ReportFilter> Filters, IReadOnlyList<ReportFact> Facts, IReadOnlyList<ReportColumn> Columns, IReadOnlyList<ReportRow> Rows,
    int Page, int PageSize, int TotalRows, string? Sort, string? Direction, IReadOnlyList<ReportChart> Charts, IReadOnlyList<string> Notes,
    ReportAvailability Availability);

/// <summary>What one report calculated for the chosen filters, before search, sorting and paging.</summary>
public sealed class ReportData
{
    public required IReadOnlyList<ReportColumn> Columns { get; init; }
    public required IReadOnlyList<ReportRow> Rows { get; init; }
    public IReadOnlyList<ReportFact> Facts { get; init; } = [];
    public IReadOnlyList<ReportChart> Charts { get; init; } = [];
    public IReadOnlyList<string> Notes { get; init; } = [];
    /// <summary>False when the school has nothing of this kind at all, so the page does not show zeros as if they were measured.</summary>
    public bool Recorded { get; init; } = true;
    /// <summary>The choices of the Status filter, when the report has one.</summary>
    public IReadOnlyList<ReportOption> Statuses { get; init; } = [];
    /// <summary>The choices of the Role, Plan, Provider and Category filters, when the report has them.</summary>
    public IReadOnlyDictionary<ReportFilterType, IReadOnlyList<ReportOption>> Choices { get; init; } = new Dictionary<ReportFilterType, IReadOnlyList<ReportOption>>();
    /// <summary>The column that ranks the rows for report analysis; null when ranking them would mean nothing.</summary>
    public string? Measure { get; init; }
}

/// <param name="Teacher">The classes and subjects of the teacher who asks; null for a school manager, who sees the whole school.</param>
/// <param name="Student">The student who asks, found from the signed-in account. Only a report for students runs then, and it reads only this student.</param>
/// <summary>Where and for whom a report runs. Built by <see cref="ReportService"/> after the access check, never from the request alone.</summary>
public sealed record ReportContext(Guid SchoolId, string SchoolName, IReadOnlyList<ReportYear> Years, ReportYear? Year, ReportQuery Query, DateTime UtcNow, bool Arabic,
    ParticipationMetrics.TeacherScope? Teacher = null, bool Platform = false, Guid? Student = null)
{
    /// <summary>The one school a query may read, or null for every school. Only the platform admin check sets Platform, so for everybody else this is always the own school.</summary>
    public Guid? OnlySchool => Platform ? Query.School : SchoolId;

    private static readonly TimeZoneInfo Amman = TimeZoneInfo.FindSystemTimeZoneById("Asia/Amman");

    /// <summary>The moment the report runs. One value for the whole report, so a deadline cannot pass between two of its figures.</summary>
    public DateTimeOffset Now => new(DateTime.SpecifyKind(UtcNow, DateTimeKind.Utc));

    /// <summary>The classes and subjects of this teacher in the chosen year that fit the chosen grade, class and subject.</summary>
    public IReadOnlyList<ParticipationMetrics.TaughtClass> Taught => Teacher is null ? [] : Teacher.Classes.Where(t => t.YearId == Year?.Id &&
        (Query.Grade is null || t.GradeId == Query.Grade) && (Query.Section is null || t.SectionId == Query.Section) && (Query.Subject is null || t.SubjectId == Query.Subject)).ToList();

    public string T(string arabic, string english) => Arabic ? arabic : english;

    /// <summary>ORBIT stores UTC; people choose and read dates in the school's time zone.</summary>
    public static DateOnly LocalDate(DateTime utc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Amman));
    public static DateOnly LocalDate(DateTimeOffset value) => LocalDate(value.UtcDateTime);
    public static DateTimeOffset Local(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, Amman);

    public bool InRange(DateOnly date) => (Query.From is not { } from || date >= from) && (Query.To is not { } to || date <= to);

    /// <summary>The start of the first chosen day and the end of the last one, for filtering inside a query.</summary>
    public DateTimeOffset FromUtc => Query.From is { } day ? StartOf(day) : DateTimeOffset.MinValue;
    public DateTimeOffset BeforeUtc => Query.To is { } day && day < DateOnly.MaxValue ? StartOf(day.AddDays(1)) : DateTimeOffset.MaxValue;
    internal static DateTimeOffset StartOf(DateOnly day)
    {
        if (day.Year is < 1900 or > 9000) day = new DateOnly(Math.Clamp(day.Year, 1900, 9000), 1, 1);
        var local = day.ToDateTime(TimeOnly.MinValue);
        // Midnight does not exist on some clock-change days; the next hour is then the start of the day.
        if (Amman.IsInvalidTime(local)) local = local.AddHours(1);
        return new DateTimeOffset(local, Amman.GetUtcOffset(local)).ToUniversalTime();
    }
}

public sealed record ReportYear(Guid Id, string Name, DateOnly StartDate, DateOnly EndDate, string Status)
{
    /// <summary>The first moment of the year and the first moment after it, in the school's time zone.</summary>
    public DateTimeOffset FromUtc => ReportContext.StartOf(StartDate);
    public DateTimeOffset BeforeUtc => ReportContext.StartOf(EndDate.AddDays(1));
}

public interface IReport
{
    string Key { get; }
    string Title(ReportContext c);
    string Description(ReportContext c);
    ReportAudience Audience { get; }
    IReadOnlyList<ReportFilterType> Filters(ReportContext c);
    Task<ReportData> RunAsync(ReportContext c, CancellationToken ct);
}
