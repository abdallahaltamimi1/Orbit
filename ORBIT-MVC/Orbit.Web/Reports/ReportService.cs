using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orbit.Ai.Text;
using Orbit.Web.Data;

namespace Orbit.Web.Reports;

/// <summary>InvalidFilter: a chosen value does not exist here or does not fit the others, for example a class of another year.</summary>
public enum ReportFailure { None, NoAccess, NotFound, InvalidFilter }

/// <summary>A finished report: the page to show and every matching row (for the exports and the analysis).</summary>
public sealed record ReportResult(ReportView View, IReadOnlyList<ReportRow> AllRows, ReportData Data, ReportContext Context);

/// <summary>
/// Runs a report for the signed-in school manager, teacher or platform admin. The order never changes: access first, then the report's own calculation, then search,
/// sorting and paging. The page data, the exports and the analysis all come through here, so they cannot apply different permissions.
/// </summary>
public sealed class ReportService(OrbitIdentityContext db, SchoolAccess access, SubscriptionEntitlements entitlements, IEnumerable<IReport> reports, TimeProvider clock,
    AcademicMonitoringQueries monitoring, ParticipationMetrics metrics)
{
    private const int MaxPageSize = 100;
    private static bool Arabic => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

    /// <summary>
    /// True when this teacher has at least one school whose plan includes reports. The sidebar asks the same question
    /// that the report addresses ask, so a teacher never sees a link that answers "access denied".
    /// </summary>
    public async Task<bool> TeacherCanOpenReportsAsync(Guid userId, CancellationToken ct) =>
        (await TeacherSchoolsAsync(userId, ct)).Count > 0;

    public async Task<IReadOnlyList<ReportListItem>?> ListAsync(Guid userId, Guid? school, CancellationToken ct, ReportAudience audience = ReportAudience.School)
    {
        var context = await ContextAsync(userId, new ReportQuery { School = school }, audience, ct);
        return context is null ? null : reports.Where(r => r.Audience.HasFlag(audience)).Select(r => new ReportListItem(r.Key, r.Title(context), r.Description(context), $"{Folder(audience)}/reports/{r.Key}{(school is null ? "" : $"?school={school}")}")).ToList();
    }

    private static string Folder(ReportAudience audience) => audience switch { ReportAudience.Teacher => "/teacher", ReportAudience.Admin => "/admin", ReportAudience.Student => "/student", _ => "" };

    /// <param name="audience">Without it the strict check for school managers runs, so a forgotten argument refuses a teacher instead of showing the whole school.</param>
    /// <param name="own">A report that is not in the list of the reports page, such as the AI usage of an AI report. It passes the same checks.</param>
    public async Task<(ReportResult? Result, ReportFailure Failure)> RunAsync(Guid userId, string key, ReportQuery query, CancellationToken ct, ReportAudience audience = ReportAudience.School, IReport? own = null)
    {
        if (await ContextAsync(userId, query, audience, ct) is not { } c) return (null, ReportFailure.NoAccess);
        // An academic year of another school is treated as if it does not exist.
        if (query.Year is not null && c.Year is null) return (null, ReportFailure.NotFound);
        if (reports.Append(own).FirstOrDefault(r => r?.Key == key && r.Audience.HasFlag(audience)) is not { } report) return (null, ReportFailure.NotFound);
        IgnoreOtherFilters(report.Filters(c), query, c.Platform);
        // The offered options are the rule: a value that is not among them is refused, wherever the request came from.
        var filters = await FiltersAsync(report, c, userId, ct);
        if (filters.Any(f => (ChosenFromList(f.Type) || c.Platform && f.Type == ReportFilterType.School) && f.Value is { } value && f.Options.All(o => o.Value != value))) return (null, ReportFailure.InvalidFilter);
        var data = await report.RunAsync(c, ct);
        if (query.Status is { } status && data.Statuses.Count > 0 && data.Statuses.All(s => s.Value != status)) return (null, ReportFailure.InvalidFilter);
        filters = filters.Select(f => f.Type == ReportFilterType.Status ? f with { Options = data.Statuses } : data.Choices.TryGetValue(f.Type, out var choices) ? f with { Options = choices } : f).ToList();
        if (filters.Any(f => IsCode(f.Type) && f.Value is { } value && f.Options.All(o => o.Value != value))) return (null, ReportFailure.InvalidFilter);
        var notes = data.Notes;
        if (!string.IsNullOrWhiteSpace(query.Search)) notes = [.. notes, c.T("البحث يضيّق الجدول فقط. الملخص والرسوم لكل السجلات ضمن الخيارات.", "The search narrows the table only. The summary and the charts cover all records of the filters.")];
        if (c.Teacher is not null) notes = [.. notes, c.T("يشمل التقرير الشعب والمواد المسندة إليك فقط.", "The report covers only the classes and subjects assigned to you.")];
        var rows = Sort(Search(data, query.Search), data.Columns, query).ToList();
        var size = Math.Clamp(query.PageSize, 1, MaxPageSize);
        var page = Math.Clamp(query.Page, 1, Math.Max(1, (rows.Count + size - 1) / size));
        var sorted = data.Columns.Any(column => column.Sortable && column.Key == query.Sort);
        // Years and recruitment do not belong to one academic year, so the scope line does not claim one.
        var chosenSchool = c.Platform ? filters.FirstOrDefault(f => f.Type == ReportFilterType.School) : null;
        var scope = chosenSchool?.Value is not null ? chosenSchool.Options.First(o => o.Value == chosenSchool.Value).Label : report.Filters(c).Contains(ReportFilterType.Year) && c.Year is not null ? $"{c.SchoolName} · {c.Year.Name}" : c.SchoolName;
        var view = new ReportView(report.Key, report.Title(c), report.Description(c), clock.GetUtcNow(), scope, filters, data.Facts, data.Columns,
            rows.Skip((page - 1) * size).Take(size).Select(row => Visible(row, data.Columns)).ToList(), page, size, rows.Count, sorted ? query.Sort : null, sorted ? query.Direction ?? "asc" : null,
            data.Charts, notes, rows.Count > 0 ? ReportAvailability.Available : data.Recorded ? ReportAvailability.Empty : ReportAvailability.NotRecorded);
        return (new ReportResult(view, rows, data, c), ReportFailure.None);
    }

    /// <summary>
    /// The checked school and year of a manager or teacher, or the whole platform for an admin, with everything that may be chosen there, without running a report. The AI reports start here, so they pass the
    /// same access and subscription check as every other report. Null when this person may not open these reports.
    /// </summary>
    /// <param name="audience">The role the reports are for. For a teacher the choices are only the own classes and subjects.</param>
    /// <param name="chosen">What is chosen already, so that the lists below it offer only what fits. Nothing else is taken from it.</param>
    public async Task<(ReportContext Context, IReadOnlyList<ReportFilter> Filters)?> OpenAsync(Guid userId, Guid? school, Guid? year, CancellationToken ct, ReportQuery? chosen = null, ReportAudience audience = ReportAudience.School)
    {
        if (await ContextAsync(userId, new ReportQuery { School = school, Year = year, From = chosen?.From, To = chosen?.To, Grade = chosen?.Grade, Section = chosen?.Section, Subject = chosen?.Subject, Teacher = chosen?.Teacher }, audience, ct) is not { } c || !c.Platform && year is not null && c.Year is null) return null;
        // These reports have every filter the AI reports offer: year, dates, grade, section, subject and teacher; for an admin the school and dates.
        return (c, await FiltersAsync(reports.First(r => r.Key == (c.Platform ? "academic-activity" : "assignments")), c, userId, ct));
    }

    private static bool ChosenFromList(ReportFilterType type) => type is ReportFilterType.Grade or ReportFilterType.Section or ReportFilterType.Subject or ReportFilterType.Teacher or ReportFilterType.Student;

    /// <summary>Filters whose value is a word of ORBIT, such as a role or a plan. The report itself supplies the choices.</summary>
    private static bool IsCode(ReportFilterType type) => type is ReportFilterType.Role or ReportFilterType.Plan or ReportFilterType.Provider or ReportFilterType.Category;

    /// <summary>A filter the report does not offer changes nothing. Otherwise the figures would be narrowed without the page saying so.</summary>
    private static void IgnoreOtherFilters(IReadOnlyList<ReportFilterType> offered, ReportQuery query, bool platform)
    {
        bool Has(ReportFilterType type) => offered.Contains(type);
        // For a manager or teacher the school was already checked and is part of the context. For the admin it is an ordinary filter.
        if (platform && !Has(ReportFilterType.School)) query.School = null;
        if (!Has(ReportFilterType.DateRange)) (query.From, query.To) = (null, null);
        if (!Has(ReportFilterType.Grade)) query.Grade = null;
        if (!Has(ReportFilterType.Section)) query.Section = null;
        if (!Has(ReportFilterType.Subject)) query.Subject = null;
        if (!Has(ReportFilterType.Teacher)) query.Teacher = null;
        if (!Has(ReportFilterType.Student)) query.Student = null;
        if (!Has(ReportFilterType.Search)) query.Search = null;
        if (!Has(ReportFilterType.Status) || query.Status is "") query.Status = null;
        if (!Has(ReportFilterType.Role) || query.Role is "") query.Role = null;
        if (!Has(ReportFilterType.Plan) || query.Plan is "") query.Plan = null;
        if (!Has(ReportFilterType.Provider) || query.Provider is "") query.Provider = null;
        if (!Has(ReportFilterType.Category) || query.Category is "") query.Category = null;
    }

    /// <summary>The school and year this person may report on, or null. A school id in the request only chooses among the person's own schools.</summary>
    private async Task<ReportContext?> ContextAsync(Guid userId, ReportQuery query, ReportAudience audience, CancellationToken ct)
    {
        if (audience == ReportAudience.Teacher) return await TeacherContextAsync(userId, query, ct);
        if (audience == ReportAudience.Admin) return await AdminContextAsync(userId, query, ct);
        if (audience == ReportAudience.Student) return await StudentContextAsync(userId, query, ct);
        if (audience != ReportAudience.School) return null;
        var managed = await access.ManagedSchools(userId).ToListAsync(ct);
        if (query.School is { } wanted) managed = managed.Where(id => id == wanted).ToList();
        if (managed.Count == 0) return null;
        var school = await db.Set<Data.School>().AsNoTracking().Where(s => managed.Contains(s.Id)).OrderBy(s => s.Name).ThenBy(s => s.Id).Select(s => new { s.Id, s.Name }).FirstAsync(ct);
        var plan = await entitlements.School(school.Id, clock.GetUtcNow(), ct);
        if (plan is null || !plan.Allows(SubscriptionFeature.BasicReports)) return null;
        var years = await YearsAsync(school.Id, ct);
        return new ReportContext(school.Id, school.Name, years, YearOf(years, query), query, clock.GetUtcNow().UtcDateTime, Arabic);
    }

    /// <summary>
    /// The whole platform, for an active platform admin only: the same rule as on every other admin page. The context has no school of its own, so
    /// a query that asks for <see cref="ReportContext.SchoolId"/> finds nothing. Admin reports belong to no academic year.
    /// </summary>
    private async Task<ReportContext?> AdminContextAsync(Guid userId, ReportQuery query, CancellationToken ct)
    {
        var active = await (from user in db.Users.AsNoTracking()
                            join grant in db.UserRoles.AsNoTracking() on user.Id equals grant.UserId
                            join role in db.Roles.AsNoTracking() on grant.RoleId equals role.Id
                            where user.Id == userId && user.AccountStatus == "Active" && !user.MustChangePassword && role.NormalizedName == "ADMIN"
                            select user.Id).AnyAsync(ct);
        if (!active) return null;
        query.Year = null;
        return new ReportContext(Guid.Empty, Arabic ? "المنصة كلها" : "Whole platform", [], null, query, clock.GetUtcNow().UtcDateTime, Arabic, Platform: true);
    }

    private sealed record OwnEnrollment(Guid StudentId, Guid SchoolId, string School, Guid YearId);

    /// <summary>
    /// The signed-in student, by the same rule as the student dashboard: an active account that is enrolled now in an approved school. Nothing in the
    /// request can name another student. Two schools without a choice give no access, as on the student's other pages.
    /// </summary>
    private async Task<ReportContext?> StudentContextAsync(Guid userId, ReportQuery query, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var own = await db.Database.SqlQuery<OwnEnrollment>($"""
            SELECT student.Id AS StudentId, school.Id AS SchoolId, school.Name AS School, year.Id AS YearId
            FROM dbo.Students student
            JOIN dbo.AspNetUsers account ON account.Id = student.UserId AND account.AccountStatus = 'Active'
            JOIN dbo.StudentEnrollments e ON e.StudentId = student.Id AND e.Status = 'Enrolled' AND e.EndedAt IS NULL AND e.EnrolledAt <= {now}
            JOIN dbo.SchoolStudents member ON member.Id = e.SchoolStudentId AND member.SchoolId = e.SchoolId AND member.StudentId = student.Id AND member.Status = 'Enrolled'
            JOIN dbo.Schools school ON school.Id = e.SchoolId AND school.Status = 'Approved'
            JOIN dbo.AcademicYears year ON year.Id = e.AcademicYearId AND year.SchoolId = e.SchoolId AND year.Status = 'Active'
            WHERE student.UserId = {userId}
            """).ToListAsync(ct);
        if (query.School is { } school) own = own.Where(x => x.SchoolId == school).ToList();
        if (own.Count != 1) return null;
        var years = (await YearsAsync(own[0].SchoolId, ct)).Where(y => y.Id == own[0].YearId).ToList();
        return new ReportContext(own[0].SchoolId, own[0].School, years, YearOf(years, query), query, now, Arabic, Student: own[0].StudentId);
    }

    /// <summary>The subjects of the student's own assignments. There is no other choice: not a class, not a student.</summary>
    private async Task<IReadOnlyList<ReportFilter>> StudentFiltersAsync(IReport report, ReportContext c, CancellationToken ct)
    {
        var filters = new List<ReportFilter>();
        foreach (var type in report.Filters(c))
            filters.AddRange(type != ReportFilterType.Subject ? PlainFilter(type, c) : [new("subject", type, c.Query.Subject?.ToString(), await OwnSubjectsAsync(c, ct))]);
        return filters;
    }

    private async Task<IReadOnlyList<ReportOption>> OwnSubjectsAsync(ReportContext c, CancellationToken ct)
    {
        var own = metrics.Opportunities(c.SchoolId, c.Now).Where(o => o.StudentId == c.Student && o.AcademicYearId == c.Year!.Id).Select(o => o.SubjectId);
        var subjects = await db.Set<SchoolSubject>().AsNoTracking().Where(s => s.SchoolId == c.SchoolId && own.Contains(s.Id)).OrderBy(s => s.Name).ToListAsync(ct);
        return subjects.Select(s => new ReportOption(s.Id.ToString(), (c.Arabic ? s.NameAr : s.NameEn) is { Length: > 0 } name ? name : s.Name)).ToList();
    }

    private Task<List<ReportYear>> YearsAsync(Guid school, CancellationToken ct) => db.Set<AcademicYear>().AsNoTracking().Where(y => y.SchoolId == school).OrderByDescending(y => y.StartDate)
        .Select(y => new ReportYear(y.Id, y.Name, y.StartDate, y.EndDate, y.Status)).ToListAsync(ct);

    /// <summary>Without a choice: the active year, else the newest one.</summary>
    private static ReportYear? YearOf(List<ReportYear> years, ReportQuery query) =>
        query.Year is { } id ? years.FirstOrDefault(y => y.Id == id) : years.FirstOrDefault(y => y.Status == "Active") ?? years.FirstOrDefault();

    /// <summary>The schools where this person is an active teacher whose plan and school permission include reports.</summary>
    private async Task<List<(Guid Id, string Name)>> TeacherSchoolsAsync(Guid userId, CancellationToken ct)
    {
        var schools = await (from teacher in db.Set<TeacherRecord>().AsNoTracking()
                             join member in db.Set<SchoolTeacher>().AsNoTracking() on teacher.Id equals member.TeacherId
                             join school in db.Set<Data.School>().AsNoTracking() on member.SchoolId equals school.Id
                             where teacher.UserId == userId && member.Status == "Active" && school.Status == "Approved"
                             orderby school.Name, school.Id
                             select new { school.Id, school.Name }).ToListAsync(ct);
        var allowed = new List<(Guid Id, string Name)>();
        foreach (var school in schools)
            if (await entitlements.SchoolTeacher(userId, school.Id, clock.GetUtcNow(), ct) is { } plan && plan.Allows(SubscriptionFeature.BasicReports)) allowed.Add((school.Id, school.Name));
        return allowed;
    }

    /// <summary>
    /// The same for a teacher, with the classes and subjects of the teacher's active assignments. They come from the query that Academic
    /// Monitoring uses. Only years with such an assignment exist here.
    /// </summary>
    private async Task<ReportContext?> TeacherContextAsync(Guid userId, ReportQuery query, CancellationToken ct)
    {
        var schools = (await TeacherSchoolsAsync(userId, ct)).Where(s => query.School is null || s.Id == query.School).ToList();
        if (schools.Count == 0) return null;
        var school = schools[0];
        var arabic = Arabic;
        var taught = await (from teaching in monitoring.Teaching(school.Id, userId, false)
                            join section in db.Set<Section>() on teaching.SectionId equals section.Id
                            join grade in db.Set<Grade>() on section.GradeId equals grade.Id
                            join subject in db.Set<SchoolSubject>() on teaching.SubjectId equals subject.Id
                            select new { teaching.AcademicYearId, SectionId = section.Id, Section = section.Name, GradeId = grade.Id, Grade = grade.Name, grade.NumericLevel, SubjectId = subject.Id, subject.Name, subject.NameAr, subject.NameEn })
            .Distinct().ToListAsync(ct);
        var classes = taught.Select(t => new ParticipationMetrics.TaughtClass(t.AcademicYearId, t.SectionId, t.Section, t.GradeId, t.Grade, t.NumericLevel, t.SubjectId,
            (arabic ? t.NameAr : t.NameEn) is { Length: > 0 } name ? name : t.Name)).ToList();
        var years = (await YearsAsync(school.Id, ct)).Where(y => classes.Any(t => t.YearId == y.Id)).ToList();
        return new ReportContext(school.Id, school.Name, years, YearOf(years, query), query, clock.GetUtcNow().UtcDateTime, arabic, new(userId, classes));
    }

    /// <summary>Search looks in the text columns. Arabic letters are compared in one normal form, so "احمد" finds "أحمد".</summary>
    private static IEnumerable<ReportRow> Search(ReportData data, string? search)
    {
        if (string.IsNullOrWhiteSpace(search)) return data.Rows;
        var wanted = Normal(search);
        var keys = data.Columns.Where(c => c.Kind is ReportValueKind.Text or ReportValueKind.Person or ReportValueKind.Status).Select(c => c.Key).ToList();
        return data.Rows.Where(row => keys.Any(key => row.Values.GetValueOrDefault(key) is string text && Normal(text).Contains(wanted, StringComparison.Ordinal)));
    }

    private static string Normal(string text) => ArabicText.Normalize(text).Trim().ToLowerInvariant();

    private static IEnumerable<ReportRow> Sort(IEnumerable<ReportRow> rows, IReadOnlyList<ReportColumn> columns, ReportQuery query)
    {
        if (columns.FirstOrDefault(c => c.Sortable && c.Key == query.Sort) is not { } column) return rows;
        object? Value(ReportRow row) => row.Values.GetValueOrDefault(column.SortBy ?? column.Key);
        // Missing values stay at the end in both directions. OrderBy keeps the report's own order among equal values.
        var first = rows.OrderBy(row => Value(row) is null);
        return query.Direction == "desc" ? first.ThenByDescending(Value, ByValue.Instance) : first.ThenBy(Value, ByValue.Instance);
    }

    private sealed class ByValue : IComparer<object?>
    {
        public static readonly ByValue Instance = new();
        public int Compare(object? a, object? b) => (a, b) switch
        {
            (null, null) => 0,
            (null, _) => -1,
            (_, null) => 1,
            (string x, string y) => string.Compare(x, y, CultureInfo.CurrentUICulture, CompareOptions.IgnoreCase),
            (DateOnly x, DateOnly y) => x.CompareTo(y),
            _ => Convert.ToDecimal(a, CultureInfo.InvariantCulture).CompareTo(Convert.ToDecimal(b, CultureInfo.InvariantCulture))
        };
    }

    /// <summary>Sends the columns and their status codes only. Hidden sorting values stay on the server.</summary>
    private static ReportRow Visible(ReportRow row, IReadOnlyList<ReportColumn> columns)
    {
        var values = new Dictionary<string, object?>();
        foreach (var column in columns)
        {
            values[column.Key] = row.Values.GetValueOrDefault(column.Key);
            if (column.Kind == ReportValueKind.Status) values[column.Key + "Code"] = row.Values.GetValueOrDefault(column.Key + "Code");
        }
        return row with { Values = values };
    }

    private sealed record Choice(Guid Id, string Name, Guid? ParentId);

    private async Task<IReadOnlyList<ReportFilter>> FiltersAsync(IReport report, ReportContext c, Guid userId, CancellationToken ct)
    {
        if (c.Teacher is not null) return await TeacherFiltersAsync(report, c, userId, ct);
        if (c.Student is not null) return await StudentFiltersAsync(report, c, ct);
        var filters = new List<ReportFilter>();
        var (q, year) = (c.Query, c.Year?.Id ?? Guid.Empty);
        var managed = c.Platform ? [] : await access.ManagedSchools(userId).ToListAsync(ct);
        if (managed.Count > 1)
        {
            var schools = await db.Set<Data.School>().AsNoTracking().Where(s => managed.Contains(s.Id)).OrderBy(s => s.Name).Select(s => new { s.Id, s.Name }).ToListAsync(ct);
            filters.Add(new("school", ReportFilterType.School, c.SchoolId.ToString(), schools.Select(s => new ReportOption(s.Id.ToString(), s.Name)).ToList()));
        }
        foreach (var type in report.Filters(c))
            filters.AddRange(type switch
            {
                // Declared by platform admin reports only. A manager of several schools gets the choice above, limited to the own schools.
                ReportFilterType.School => c.Platform ? [new ReportFilter("school", type, q.School?.ToString(), await ChoicesAsync($"SELECT s.Id, s.Name, CAST(NULL AS uniqueidentifier) AS ParentId FROM dbo.Schools s ORDER BY s.Name, s.Id", ct))] : [],
                ReportFilterType.Grade => [new ReportFilter("grade", type, q.Grade?.ToString(), await ChoicesAsync($"""
                    SELECT g.Id, g.Name, CAST(NULL AS uniqueidentifier) AS ParentId FROM dbo.Grades g
                    WHERE g.SchoolId = {c.SchoolId} AND EXISTS (SELECT 1 FROM dbo.Sections s WHERE s.GradeId = g.Id AND s.SchoolId = g.SchoolId AND s.AcademicYearId = {year})
                    ORDER BY g.NumericLevel, g.Name
                    """, ct))],
                ReportFilterType.Section => [new ReportFilter("section", type, q.Section?.ToString(), await ChoicesAsync($"""
                    SELECT s.Id, CONCAT(g.Name, N' ', s.Name) AS Name, s.GradeId AS ParentId FROM dbo.Sections s JOIN dbo.Grades g ON g.Id = s.GradeId AND g.SchoolId = s.SchoolId
                    WHERE s.SchoolId = {c.SchoolId} AND s.AcademicYearId = {year} AND ({q.Grade} IS NULL OR s.GradeId = {q.Grade}) ORDER BY g.NumericLevel, g.Name, s.Name
                    """, ct), "grade")],
                // Vacancies belong to no academic year and name a subject of ORBIT's common list.
                ReportFilterType.Subject when !report.Filters(c).Contains(ReportFilterType.Year) => [new ReportFilter("subject", type, q.Subject?.ToString(), await ChoicesAsync($"""
                    SELECT s.Id, CASE WHEN {c.Arabic} = 1 THEN COALESCE(NULLIF(s.NameAr, N''), s.NameEn) ELSE s.NameEn END AS Name, CAST(NULL AS uniqueidentifier) AS ParentId
                    FROM dbo.SubjectCatalog s WHERE EXISTS (SELECT 1 FROM dbo.Opportunities o WHERE o.SubjectId = s.Id AND ({c.OnlySchool} IS NULL OR o.SchoolId = {c.OnlySchool})) ORDER BY s.NameEn
                    """, ct))],
                // Subjects and teachers come from the teaching assignments of the year, also ended ones, and fit the choices before them.
                ReportFilterType.Subject => [new ReportFilter("subject", type, q.Subject?.ToString(), await ChoicesAsync($"""
                    SELECT s.Id, COALESCE(CASE WHEN {c.Arabic} = 1 THEN NULLIF(s.NameAr, N'') ELSE NULLIF(s.NameEn, N'') END, s.Name) AS Name, CAST(NULL AS uniqueidentifier) AS ParentId
                    FROM dbo.SchoolSubjects s WHERE s.SchoolId = {c.SchoolId} AND EXISTS (
                        SELECT 1 FROM dbo.TeachingAssignments a JOIN dbo.Sections x ON x.Id = a.SectionId AND x.SchoolId = a.SchoolId
                        WHERE a.SchoolId = s.SchoolId AND a.SubjectId = s.Id AND a.AcademicYearId = {year} AND ({q.Grade} IS NULL OR x.GradeId = {q.Grade}) AND ({q.Section} IS NULL OR x.Id = {q.Section}))
                    ORDER BY s.Name
                    """, ct))],
                ReportFilterType.Teacher => [new ReportFilter("teacher", type, q.Teacher?.ToString(), await ChoicesAsync($"""
                    SELECT r.Id, t.FullName AS Name, CAST(NULL AS uniqueidentifier) AS ParentId FROM dbo.SchoolTeachers r JOIN dbo.Teachers t ON t.Id = r.TeacherId
                    WHERE r.SchoolId = {c.SchoolId} AND EXISTS (
                        SELECT 1 FROM dbo.TeachingAssignments a JOIN dbo.Sections x ON x.Id = a.SectionId AND x.SchoolId = a.SchoolId
                        WHERE a.SchoolId = r.SchoolId AND a.SchoolTeacherId = r.Id AND a.AcademicYearId = {year} AND ({q.Grade} IS NULL OR x.GradeId = {q.Grade}) AND ({q.Section} IS NULL OR x.Id = {q.Section})
                          AND ({q.Subject} IS NULL OR a.SubjectId = {q.Subject}))
                    ORDER BY t.FullName
                    """, ct))],
                // The list of one class. Before a class is chosen there is nothing to choose from: a list of the whole school helps nobody.
                ReportFilterType.Student => [new ReportFilter("student", type, q.Student?.ToString(), q.Section is null ? [] : await ChoicesAsync($"""
                    SELECT DISTINCT student.Id, CONCAT(student.FullName, N' · ', member.StudentCode) AS Name, p.SectionId AS ParentId
                    FROM dbo.EnrollmentPlacements p
                    JOIN dbo.StudentEnrollments e ON e.Id = p.EnrollmentId AND e.SchoolId = p.SchoolId
                    JOIN dbo.SchoolStudents member ON member.Id = e.SchoolStudentId AND member.SchoolId = e.SchoolId
                    JOIN dbo.Students student ON student.Id = e.StudentId
                    WHERE p.SchoolId = {c.SchoolId} AND p.AcademicYearId = {year} AND p.SectionId = {q.Section}
                    ORDER BY Name
                    """, ct), "section")],
                _ => PlainFilter(type, c)
            });
        return filters;
    }

    /// <summary>The filters that do not depend on the role.</summary>
    private static ReportFilter[] PlainFilter(ReportFilterType type, ReportContext c)
    {
        static string? Day(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return type switch
        {
            ReportFilterType.Search => [new("search", type, c.Query.Search, [])],
            ReportFilterType.Year => [new("year", type, c.Year?.Id.ToString(), c.Years.Select(y => new ReportOption(y.Id.ToString(), y.Name)).ToList())],
            ReportFilterType.DateRange => [new("from", type, Day(c.Query.From), []), new("to", type, Day(c.Query.To), [])],
            ReportFilterType.Status => [new("status", type, c.Query.Status, [])],
            ReportFilterType.Role => [new("role", type, c.Query.Role, [])],
            ReportFilterType.Plan => [new("plan", type, c.Query.Plan, [])],
            ReportFilterType.Provider => [new("provider", type, c.Query.Provider, [])],
            ReportFilterType.Category => [new("category", type, c.Query.Category, [])],
            _ => []
        };
    }

    /// <summary>
    /// The choices of a teacher come from the teacher's own assignments, each limited by the choices before it. RunAsync refuses every
    /// other value, so another teacher's class or student cannot be asked for by changing the address.
    /// </summary>
    private async Task<IReadOnlyList<ReportFilter>> TeacherFiltersAsync(IReport report, ReportContext c, Guid userId, CancellationToken ct)
    {
        var (q, filters) = (c.Query, new List<ReportFilter>());
        if (await TeacherSchoolsAsync(userId, ct) is { Count: > 1 } schools)
            filters.Add(new("school", ReportFilterType.School, c.SchoolId.ToString(), schools.Select(s => new ReportOption(s.Id.ToString(), s.Name)).ToList()));
        var year = c.Teacher!.Classes.Where(t => t.YearId == c.Year?.Id).OrderBy(t => t.Level ?? int.MaxValue).ThenBy(t => t.Grade).ThenBy(t => t.Section).ToList();
        var inGrade = year.Where(t => q.Grade is null || t.GradeId == q.Grade).ToList();
        var inSection = inGrade.Where(t => q.Section is null || t.SectionId == q.Section).ToList();
        foreach (var type in report.Filters(c))
            filters.AddRange(type switch
            {
                ReportFilterType.Grade => [new("grade", type, q.Grade?.ToString(), year.DistinctBy(t => t.GradeId).Select(t => new ReportOption(t.GradeId.ToString(), t.Grade)).ToList())],
                ReportFilterType.Section => [new("section", type, q.Section?.ToString(), inGrade.DistinctBy(t => t.SectionId).Select(t => new ReportOption(t.SectionId.ToString(), $"{t.Grade} {t.Section}", t.GradeId.ToString())).ToList(), "grade")],
                ReportFilterType.Subject => [new("subject", type, q.Subject?.ToString(), inSection.DistinctBy(t => t.SubjectId).OrderBy(t => t.Subject).Select(t => new ReportOption(t.SubjectId.ToString(), t.Subject)).ToList())],
                ReportFilterType.Student => [new("student", type, q.Student?.ToString(), await StudentsAsync(c, ct), "section", Required: true)],
                _ => PlainFilter(type, c)
            });
        return filters;
    }

    /// <summary>The students the teacher taught in the year, by the same rule as the reports. The code tells two students with the same name apart.</summary>
    private async Task<IReadOnlyList<ReportOption>> StudentsAsync(ReportContext c, CancellationToken ct)
    {
        if (c.Year is not { } year) return [];
        // Without the chosen period: a student must not disappear from the list because of a short one.
        var taught = await metrics.EngagementAsync(new(c.SchoolId, year.Id, c.Now, DateTimeOffset.MinValue, DateTimeOffset.MaxValue, c.Query.Grade, c.Query.Section, c.Query.Subject, c.Teacher), ct);
        return taught.Rows.GroupBy(r => r.Class.StudentId).Select(g => g.OrderBy(r => r.Class.Start).Last().Class).OrderBy(m => m.Name, StringComparer.CurrentCulture).ThenBy(m => m.Code)
            .Select(m => new ReportOption(m.StudentId.ToString(), $"{m.Name} · {m.Grade} {m.Section} · {m.Code}", m.SectionId?.ToString())).ToList();
    }

    private async Task<IReadOnlyList<ReportOption>> ChoicesAsync(FormattableString sql, CancellationToken ct) =>
        (await db.Database.SqlQuery<Choice>(sql).ToListAsync(ct)).Select(x => new ReportOption(x.Id.ToString(), x.Name, x.ParentId?.ToString())).ToList();
}

public static class ReportRegistration
{
    public static IServiceCollection AddOrbitReports(this IServiceCollection services)
    {
        // The order here is the order of the list on each reports page.
        foreach (var report in new[]
                 {
                     typeof(StudentsReport), typeof(RegistrationsReport), typeof(TeachersReport), typeof(TeachingReport), typeof(WorkloadReport), typeof(ClassesReport), typeof(YearsReport),
                     typeof(TimetablesReport), typeof(AssignmentsReport), typeof(SharedLessonsReport), typeof(ChannelActivityReport),
                     typeof(ParticipationReport), typeof(ClassEngagementReport), typeof(ParticipationTrendReport),
                     typeof(LearningTopicsReport), typeof(RecruitmentReport), typeof(ApplicationsReport),
                     typeof(MyClassesReport), typeof(StudentReport),   // teachers only
                     // Platform admin only. The two recruitment reports above serve the admin too.
                     typeof(AccountsReport), typeof(PlatformGrowthReport), typeof(SchoolsReport), typeof(SchoolRequestsReport), typeof(PlatformActivityReport),
                     typeof(SubscriptionsReport), typeof(PaymentsReport), typeof(AuditLogReport),
                     typeof(MyProgressReport)   // the signed-in student only
                 })
            services.AddScoped(typeof(IReport), report);
        services.TryAddScoped<AcademicMonitoringQueries>();
        services.AddScoped<ParticipationMetrics>();   // also used by Academic Monitoring
        services.AddScoped<ReportService>();
        services.AddOptions<Analysis.ReportAnalysisOptions>().BindConfiguration(Analysis.ReportAnalysisOptions.SectionName)
            .Validate(o => o.FollowUp is { MinimumAssignments: >= 1 and <= 50, SubmissionRateBelow: >= 1 and <= 100, LateRateFrom: >= 1 and <= 100 }, "Orbit:Reports:Analysis:FollowUp is out of range (1-50 assignments, 1-100 percent).").ValidateOnStart();
        services.AddScoped<Analysis.ReportAnalysisService>();
        services.AddSingleton<Analysis.IReportExplainer, Analysis.InactiveReportExplainer>();
        services.AddScoped<Analysis.ReportTools>();
        services.AddScoped<Analysis.QuestionPrivacy>();
        services.AddScoped<Analysis.ReportAssistant>();
        // AI Reports: a request in plain words becomes a checked specification, then calculated tables, then a checked text.
        services.TryAddScoped<ExamGradeQueries>();
        services.AddScoped<Analysis.Smart.SmartReportData>();
        services.AddScoped<AiUsageReport>();   // a part of the AI reports of the platform admin, not a page of its own
        services.AddMemoryCache();
        services.AddScoped<Analysis.Smart.SmartUnderstanding>();
        services.AddScoped<Analysis.Smart.SmartReportWriter>();
        services.AddScoped<Analysis.Smart.SmartReports>();
        services.AddSingleton<Analysis.Smart.SmartReportStore>();
        services.AddScoped<Analysis.Smart.SmartReportHistory>();
        services.AddOptions<Analysis.Smart.SmartHistoryOptions>().BindConfiguration(Analysis.Smart.SmartHistoryOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddHostedService<Analysis.Smart.SmartReportCleaner>();
        return services;
    }
}
