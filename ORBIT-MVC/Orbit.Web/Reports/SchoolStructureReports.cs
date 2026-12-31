using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Reports;

/// <summary>How teaching is distributed. Periods come only from published timetables.</summary>
public sealed class WorkloadReport(OrbitIdentityContext db) : SchoolReport(db, "workload", ("أعباء المعلمين", "Teacher workload"),
    ("الحصص الأسبوعية والشعب والمواد والطلبة لكل معلم.", "Weekly periods, classes, subjects and students of each teacher."),
    ReportFilterType.Search, ReportFilterType.Year, ReportFilterType.Subject, ReportFilterType.Teacher)
{
    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        List<Teaching> teaching = [];
        List<Period> periods = [];
        List<Enrollment> students = [];
        if (c.Year is { } year)
        {
            teaching = (await TeachingAsync(c, year.Id, ct)).Where(a => a.Status == "Active").ToList();
            periods = await PeriodsAsync(c, year.Id, ct);
            students = (await EnrollmentsAsync(c, year.Id, ct)).Where(s => s.Counts && s.SectionId is not null).ToList();
        }
        var published = periods.Select(p => p.SectionId).ToHashSet();
        var perSection = students.GroupBy(s => s.SectionId!.Value).ToDictionary(g => g.Key, g => g.Count());
        var rows = teaching.Where(a => a.Matches(c.Query)).GroupBy(a => (a.TeacherId, a.Teacher)).Select(g =>
        {
            var sections = g.Select(a => a.SectionId).Distinct().ToList();
            var timetabled = sections.Count(published.Contains);
            var mine = periods.Where(p => p.TeacherId == g.Key.TeacherId && (c.Query.Subject is null || p.SubjectId == c.Query.Subject)).ToList();
            return (g.Key.TeacherId, g.Key.Teacher, Subjects: g.Select(a => a.SubjectId).Distinct().Count(), Sections: sections.Count, Timetabled: timetabled,
                Students: sections.Sum(id => perSection.GetValueOrDefault(id)),
                // Without any published timetable the number of periods is unknown, which is not the same as zero.
                Periods: timetabled == 0 ? (int?)null : mine.Count, Days: timetabled == 0 ? (int?)null : mine.Select(p => p.Day).Distinct().Count());
        }).OrderByDescending(r => r.Periods ?? -1).ThenByDescending(r => r.Sections).ThenBy(r => r.Teacher).ToList();
        var known = rows.Where(r => r.Periods is not null).Select(r => r.Periods!.Value).ToList();
        return new ReportData
        {
            Recorded = teaching.Count > 0,
            Measure = known.Count > 0 ? "periods" : "classes",
            Columns =
            [
                new("teacher", c.T("المعلم", "Teacher"), ReportValueKind.Person), new("periods", c.T("الحصص الأسبوعية", "Weekly periods"), ReportValueKind.Number),
                new("days", c.T("أيام التدريس", "Teaching days"), ReportValueKind.Number), new("classes", c.T("الشعب", "Classes"), ReportValueKind.Number),
                new("timetabled", c.T("شعب لها جدول منشور", "Classes with a published timetable"), ReportValueKind.Number),
                new("subjects", c.T("المواد", "Subjects"), ReportValueKind.Number), new("students", c.T("الطلبة", "Students"), ReportValueKind.Number)
            ],
            Rows = rows.Select(r => Row($"/schools/{c.SchoolId}/academic-years/{c.Year!.Id}/teachers/{r.TeacherId}", ("teacher", r.Teacher), ("periods", r.Periods), ("days", r.Days),
                ("classes", r.Sections), ("timetabled", r.Timetabled), ("subjects", r.Subjects), ("students", r.Students))).ToList(),
            Facts =
            [
                new("teachers", c.T("معلمون لهم إسناد", "Teachers with assignments"), rows.Count),
                new("average", c.T("متوسط الحصص الأسبوعية", "Average weekly periods"), Average(known.Sum(), known.Count)),
                new("highest", c.T("أعلى عدد حصص", "Highest number of periods"), known.Count == 0 ? null : known.Max()),
                new("lowest", c.T("أقل عدد حصص", "Lowest number of periods"), known.Count == 0 ? null : known.Min()),
                new("unknown", c.T("معلمون بلا جدول منشور", "Teachers without a published timetable"), rows.Count(r => r.Periods is null))
            ],
            Charts = [.. Chart("periods", "bar", c.T("الحصص الأسبوعية لكل معلم", "Weekly periods per teacher"), c.T("المعلم", "Teacher"), c.T("الحصص", "Periods"), c.T("حصة", "periods"),
                rows.Select(r => r.Teacher).ToList(), new ReportSeries(c.T("الحصص", "Periods"), rows.Select(r => (decimal?)r.Periods).ToList()))],
            Notes =
            [
                c.T("الحصص محسوبة من الجداول المنشورة فقط. الخانة الفارغة تعني أن شعب المعلم بلا جدول منشور، وليس أن نصابه صفر.",
                    "Periods come only from published timetables. An empty value means the teacher's classes have no published timetable, not that the workload is zero."),
                c.T("طالب يدرّسه المعلم في الشعبة نفسها لأكثر من مادة يُحسب مرة واحدة.", "A student taught by the same teacher in several subjects of one class is counted once.")
            ]
        };
    }
}

/// <summary>Classes and sections of one academic year.</summary>
public sealed class ClassesReport(OrbitIdentityContext db) : SchoolReport(db, "classes", ("الصفوف والشعب", "Classes and sections"),
    ("الشعب مع عدد الطلبة والمواد والمعلمين والحصص المنشورة.", "Sections with their students, subjects, teachers and published periods."),
    ReportFilterType.Search, ReportFilterType.Year, ReportFilterType.Grade, ReportFilterType.Status)
{
    private sealed record SectionRow(Guid Id, string Name, string Status, Guid GradeId, string Grade, int? Level);

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        List<SectionRow> all = [];
        List<Enrollment> students = [];
        List<Teaching> teaching = [];
        List<Period> periods = [];
        if (c.Year is { } year)
        {
            all = await Db.Database.SqlQuery<SectionRow>($"""
                SELECT s.Id, s.Name, s.Status, g.Id AS GradeId, g.Name AS Grade, CAST(g.NumericLevel AS int) AS [Level]
                FROM dbo.Sections s JOIN dbo.Grades g ON g.Id = s.GradeId AND g.SchoolId = s.SchoolId
                WHERE s.SchoolId = {c.SchoolId} AND s.AcademicYearId = {year.Id}
                """).ToListAsync(ct);
            students = await EnrollmentsAsync(c, year.Id, ct);
            teaching = await TeachingAsync(c, year.Id, ct);
            periods = await PeriodsAsync(c, year.Id, ct);
        }
        var rows = all.Where(s => (c.Query.Grade is null || s.GradeId == c.Query.Grade) && (c.Query.Status is null || s.Status == c.Query.Status))
            .OrderBy(s => s.Level ?? int.MaxValue).ThenBy(s => s.Grade).ThenBy(s => s.Name).Select(s =>
            {
                var mine = teaching.Where(a => a.SectionId == s.Id && a.Status == "Active").ToList();
                return (Section: s, Students: students.Count(e => e.SectionId == s.Id && e.Counts), Subjects: mine.Select(a => a.SubjectId).Distinct().Count(),
                    Teachers: mine.Select(a => a.TeacherId).Distinct().Count(), Periods: periods.Count(p => p.SectionId == s.Id));
            }).ToList();
        return new ReportData
        {
            Recorded = all.Count > 0,
            Statuses = Options(c, "Active", "Archived"),
            Measure = "students",
            Columns =
            [
                new("grade", c.T("الصف", "Grade"), SortBy: "level"), new("section", c.T("الشعبة", "Section")), new("students", c.T("الطلبة", "Students"), ReportValueKind.Number),
                new("subjects", c.T("المواد", "Subjects"), ReportValueKind.Number), new("teachers", c.T("المعلمون", "Teachers"), ReportValueKind.Number),
                new("periods", c.T("الحصص المنشورة", "Published periods"), ReportValueKind.Number), new("status", c.T("الحالة", "Status"), ReportValueKind.Status)
            ],
            Rows = rows.Select(r => Row($"/schools/{c.SchoolId}/academic-years/{c.Year!.Id}/sections", ("grade", r.Section.Grade), ("level", r.Section.Level), ("section", r.Section.Name),
                ("students", r.Students), ("subjects", r.Subjects), ("teachers", r.Teachers), ("periods", r.Periods == 0 ? null : r.Periods),
                ("status", Label(c, r.Section.Status)), ("statusCode", r.Section.Status))).ToList(),
            Facts =
            [
                new("grades", c.T("الصفوف", "Grades"), rows.Select(r => r.Section.GradeId).Distinct().Count()), new("sections", c.T("الشعب", "Sections"), rows.Count),
                new("students", c.T("الطلبة", "Students"), rows.Sum(r => r.Students)),
                new("average", c.T("متوسط الطلبة في الشعبة", "Average students per section"), Average(rows.Sum(r => r.Students), rows.Count)),
                new("untimetabled", c.T("شعب بلا جدول منشور", "Sections without a published timetable"), rows.Count(r => r.Periods == 0))
            ],
            Charts = [.. Chart("students", "bar", c.T("الطلبة حسب الشعبة", "Students per section"), c.T("الشعبة", "Section"), c.T("الطلبة", "Students"), c.T("طالب", "students"),
                rows.Select(r => $"{r.Section.Grade} {r.Section.Name}").ToList(), new ReportSeries(c.T("الطلبة", "Students"), rows.Select(r => (decimal?)r.Students).ToList()))],
            Notes = [c.T("الطلبة: الملتحقون حاليًا أو الذين أكملوا السنة. المنسحبون والمنقولون غير محسوبين.", "Students: enrolled now, or completed the year. Withdrawn and transferred students are not counted.")]
        };
    }
}

/// <summary>Academic years side by side.</summary>
public sealed class YearsReport(OrbitIdentityContext db) : SchoolReport(db, "years", ("مقارنة السنوات الدراسية", "Academic year comparison"),
    ("كل سنة دراسية مع الطلبة والشعب والمعلمين ونتائج الترفيع.", "Each academic year with its students, sections, teachers and promotion results."), ReportFilterType.Status)
{
    private sealed record Counts(Guid Id, int Students, int Withdrawn, int Transferred, int Sections, int Teachers, int Assignments, int Promoted, int Repeated, int Graduated);

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        var counts = (await Db.Database.SqlQuery<Counts>($"""
            SELECT y.Id,
                (SELECT COUNT(*) FROM dbo.StudentEnrollments e WHERE e.SchoolId = y.SchoolId AND e.AcademicYearId = y.Id AND e.Status IN ('Enrolled','Completed')) AS Students,
                (SELECT COUNT(*) FROM dbo.StudentEnrollments e WHERE e.SchoolId = y.SchoolId AND e.AcademicYearId = y.Id AND e.Status = 'Withdrawn') AS Withdrawn,
                (SELECT COUNT(*) FROM dbo.StudentEnrollments e WHERE e.SchoolId = y.SchoolId AND e.AcademicYearId = y.Id AND e.Status = 'TransferredOut') AS Transferred,
                (SELECT COUNT(*) FROM dbo.Sections s WHERE s.SchoolId = y.SchoolId AND s.AcademicYearId = y.Id) AS Sections,
                (SELECT COUNT(DISTINCT a.SchoolTeacherId) FROM dbo.TeachingAssignments a WHERE a.SchoolId = y.SchoolId AND a.AcademicYearId = y.Id) AS Teachers,
                (SELECT COUNT(*) FROM dbo.EducationalAssignments a WHERE a.SchoolId = y.SchoolId AND a.AcademicYearId = y.Id AND a.Status IN ('Published','Closed')) AS Assignments,
                (SELECT COUNT(*) FROM dbo.PromotionDecisions d WHERE d.SchoolId = y.SchoolId AND d.SourceYearId = y.Id AND d.Outcome = 'Promote'
                    AND NOT EXISTS (SELECT 1 FROM dbo.PromotionCorrections x WHERE x.DecisionId = d.Id)) AS Promoted,
                (SELECT COUNT(*) FROM dbo.PromotionDecisions d WHERE d.SchoolId = y.SchoolId AND d.SourceYearId = y.Id AND d.Outcome = 'Repeat'
                    AND NOT EXISTS (SELECT 1 FROM dbo.PromotionCorrections x WHERE x.DecisionId = d.Id)) AS Repeated,
                (SELECT COUNT(*) FROM dbo.PromotionDecisions d WHERE d.SchoolId = y.SchoolId AND d.SourceYearId = y.Id AND d.Outcome = 'Graduate'
                    AND NOT EXISTS (SELECT 1 FROM dbo.PromotionCorrections x WHERE x.DecisionId = d.Id)) AS Graduated
            FROM dbo.AcademicYears y WHERE y.SchoolId = {c.SchoolId}
            """).ToListAsync(ct)).ToDictionary(x => x.Id);
        var years = c.Years.Where(y => c.Query.Status is null || y.Status == c.Query.Status).OrderBy(y => y.StartDate).ToList();
        // The change against the year before, over all years, so filtering never changes what "before" means.
        var ordered = c.Years.OrderBy(y => y.StartDate).ToList();
        int? Change(ReportYear year)
        {
            var index = ordered.IndexOf(year);
            return index > 0 && year.Status != "Upcoming" ? counts[year.Id].Students - counts[ordered[index - 1].Id].Students : null;
        }
        ReportSeries Series(string name, Func<Counts, int> pick) => new(name, years.Select(y => (decimal?)pick(counts[y.Id])).ToList());
        return new ReportData
        {
            Recorded = c.Years.Count > 0,
            Statuses = Options(c, "Upcoming", "Active", "Archived"),
            Columns =
            [
                new("year", c.T("السنة الدراسية", "Academic year")), new("status", c.T("الحالة", "Status"), ReportValueKind.Status),
                new("start", c.T("البداية", "Start"), ReportValueKind.Date), new("end", c.T("النهاية", "End"), ReportValueKind.Date),
                new("students", c.T("الطلبة", "Students"), ReportValueKind.Number), new("change", c.T("التغير عن السنة السابقة", "Change from the year before"), ReportValueKind.Number),
                new("withdrawn", c.T("منسحبون", "Withdrawn"), ReportValueKind.Number), new("transferred", c.T("منقولون", "Transferred out"), ReportValueKind.Number),
                new("sections", c.T("الشعب", "Sections"), ReportValueKind.Number), new("teachers", c.T("المعلمون", "Teachers"), ReportValueKind.Number),
                new("assignments", c.T("الواجبات المنشورة", "Published assignments"), ReportValueKind.Number), new("promoted", c.T("مرفّعون", "Promoted"), ReportValueKind.Number),
                new("repeated", c.T("معيدون", "Repeating"), ReportValueKind.Number), new("graduated", c.T("متخرجون", "Graduated"), ReportValueKind.Number)
            ],
            Rows = years.Select(y =>
            {
                var n = counts[y.Id];
                return Row($"/schools/{c.SchoolId}/academic-years/{y.Id}/roster", ("year", y.Name), ("status", Label(c, y.Status)), ("statusCode", y.Status),
                    ("start", y.StartDate), ("end", y.EndDate), ("students", n.Students), ("change", Change(y)), ("withdrawn", n.Withdrawn), ("transferred", n.Transferred),
                    ("sections", n.Sections), ("teachers", n.Teachers), ("assignments", n.Assignments), ("promoted", n.Promoted), ("repeated", n.Repeated), ("graduated", n.Graduated));
            }).ToList(),
            Facts = [new("years", c.T("السنوات", "Years"), years.Count)],
            Charts =
            [
                .. Chart("students", "line", c.T("الطلبة عبر السنوات", "Students over the years"), c.T("السنة", "Year"), c.T("الطلبة", "Students"), c.T("طالب", "students"),
                    years.Select(y => y.Name).ToList(), Series(c.T("الطلبة", "Students"), n => n.Students)),
                .. Chart("resources", "bar", c.T("الشعب والمعلمون", "Sections and teachers"), c.T("السنة", "Year"), c.T("العدد", "Count"), "",
                    years.Select(y => y.Name).ToList(), Series(c.T("الشعب", "Sections"), n => n.Sections), Series(c.T("المعلمون", "Teachers"), n => n.Teachers))
            ],
            Notes = [c.T("المعلمون: كل من أُسند إليه تدريس في السنة، حتى لو انتهى الإسناد. قرارات الترفيع المصححة غير محسوبة. لا يُحسب التغير لسنة قادمة لأن تسجيلها لم يكتمل.",
                "Teachers: everyone assigned during the year, even if the assignment ended. Corrected promotion decisions are not counted. No change is shown for an upcoming year because its registration is not complete.")]
        };
    }
}

/// <summary>Published timetables, one row per period.</summary>
public sealed class TimetablesReport(OrbitIdentityContext db) : SchoolReport(db, "timetables", ("الجداول الدراسية", "Timetables"),
    ("حصص الجداول المنشورة حسب الشعبة واليوم.", "The periods of published timetables by class and day."),
    ReportFilterType.Search, ReportFilterType.Year, ReportFilterType.Grade, ReportFilterType.Section, ReportFilterType.Subject, ReportFilterType.Teacher)
{
    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        var all = c.Year is { } year ? await PeriodsAsync(c, year.Id, ct) : [];
        var q = c.Query;
        var rows = all.Where(p => (q.Grade is null || p.GradeId == q.Grade) && (q.Section is null || p.SectionId == q.Section) && (q.Subject is null || p.SubjectId == q.Subject) &&
                (q.Teacher is null || p.TeacherId == q.Teacher))
            .OrderBy(p => p.Level ?? int.MaxValue).ThenBy(p => p.Grade).ThenBy(p => p.Section).ThenBy(p => p.Day).ThenBy(p => p.Number).ToList();
        string[] days = c.Arabic ? ["الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس"] : ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday"];
        return new ReportData
        {
            Recorded = all.Count > 0,
            Columns =
            [
                new("grade", c.T("الصف", "Grade"), SortBy: "level"), new("section", c.T("الشعبة", "Section")), new("day", c.T("اليوم", "Day"), SortBy: "dayNumber"),
                new("period", c.T("الحصة", "Period"), ReportValueKind.Number), new("subject", c.T("المادة", "Subject")), new("teacher", c.T("المعلم", "Teacher"), ReportValueKind.Person)
            ],
            Rows = rows.Select(p => Row($"/schools/{c.SchoolId}/academic-years/{c.Year!.Id}/timetables", ("grade", p.Grade), ("level", p.Level), ("section", p.Section),
                ("day", days[p.Day]), ("dayNumber", p.Day), ("period", p.Number), ("subject", p.Subject), ("teacher", p.Teacher))).ToList(),
            Facts =
            [
                new("sections", c.T("شعب لها جدول منشور", "Classes with a published timetable"), rows.Select(p => p.SectionId).Distinct().Count()),
                new("periods", c.T("الحصص الأسبوعية", "Weekly periods"), rows.Count), new("teachers", c.T("المعلمون", "Teachers"), rows.Select(p => p.TeacherId).Distinct().Count())
            ],
            Charts = rows.Count == 0 ? [] : [.. Chart("by-day", "bar", c.T("الحصص حسب اليوم", "Periods by day"), c.T("اليوم", "Day"), c.T("الحصص", "Periods"), c.T("حصة", "periods"),
                days, new ReportSeries(c.T("الحصص", "Periods"), days.Select((_, i) => (decimal?)rows.Count(p => p.Day == i)).ToList()))],
            Notes = [c.T("الجداول غير المنشورة لا تظهر هنا.", "Timetables that are not published do not appear here.")]
        };
    }
}
