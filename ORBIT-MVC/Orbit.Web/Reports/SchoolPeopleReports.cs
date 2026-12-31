using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Reports;

/// <summary>The student list of one academic year.</summary>
public sealed class StudentsReport(OrbitIdentityContext db) : SchoolReport(db, "students", ("الطلبة", "Students"),
    ("قائمة طلبة السنة الدراسية مع الصف والشعبة وحالة التسجيل.", "The students of the academic year with their class and registration status."),
    ReportFilterType.Search, ReportFilterType.Year, ReportFilterType.DateRange, ReportFilterType.Grade, ReportFilterType.Section, ReportFilterType.Student, ReportFilterType.Status)
{
    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        var all = c.Year is { } year ? await EnrollmentsAsync(c, year.Id, ct) : [];
        var students = all.Where(s => s.Matches(c.Query) && (c.Query.Student is null || s.StudentId == c.Query.Student) && (c.Query.Status is null || s.Status == c.Query.Status) && c.InRange(ReportContext.LocalDate(s.EnrolledAt)))
            .OrderBy(s => s.Level ?? int.MaxValue).ThenBy(s => s.Grade).ThenBy(s => s.Section).ThenBy(s => s.Name).ToList();
        var byGrade = students.Where(s => s.Counts && s.Grade is not null).GroupBy(s => (s.GradeId, s.Grade, s.Level)).OrderBy(g => g.Key.Level ?? int.MaxValue).ThenBy(g => g.Key.Grade).ToList();
        string[] statuses = ["Enrolled", "Completed", "Withdrawn", "TransferredOut"];
        return new ReportData
        {
            Recorded = all.Count > 0,
            Statuses = Options(c, statuses),
            Columns =
            [
                new("name", c.T("الطالب", "Student"), ReportValueKind.Person), new("code", c.T("رقم الطالب", "Student code")),
                new("grade", c.T("الصف", "Grade"), SortBy: "level"), new("section", c.T("الشعبة", "Section")),
                new("status", c.T("الحالة", "Status"), ReportValueKind.Status), new("enrolled", c.T("تاريخ التسجيل", "Enrolled on"), ReportValueKind.Date),
                new("ended", c.T("تاريخ الانتهاء", "Ended on"), ReportValueKind.Date)
            ],
            Rows = students.Select(s => Row($"/schools/{c.SchoolId}/academic-years/{c.Year!.Id}/roster/{s.Id}",
                ("name", s.Name), ("code", s.Code), ("grade", s.Grade), ("level", s.Level), ("section", s.Section), ("status", Label(c, s.Status)), ("statusCode", s.Status),
                ("enrolled", ReportContext.LocalDate(s.EnrolledAt)), ("ended", s.EndedAt is { } end ? ReportContext.LocalDate(end) : null))).ToList(),
            Facts =
            [
                new("total", c.T("كل السجلات", "All records"), students.Count),
                new("enrolled", c.T("ملتحقون", "Enrolled"), students.Count(s => s.Status == "Enrolled")),
                new("completed", c.T("أكملوا السنة", "Completed the year"), students.Count(s => s.Status == "Completed")),
                new("withdrawn", c.T("منسحبون", "Withdrawn"), students.Count(s => s.Status == "Withdrawn")),
                new("transferred", c.T("منقولون", "Transferred out"), students.Count(s => s.Status == "TransferredOut")),
                new("unplaced", c.T("ملتحقون بلا شعبة", "Enrolled without a class"), students.Count(s => s.Status == "Enrolled" && s.SectionId is null))
            ],
            Charts = [.. Chart("by-grade", "bar", c.T("الطلبة حسب الصف", "Students by grade"), c.T("الصف", "Grade"), c.T("الطلبة", "Students"), c.T("طالب", "students"),
                byGrade.Select(g => g.Key.Grade!).ToList(), new ReportSeries(c.T("الطلبة", "Students"), byGrade.Select(g => (decimal?)g.Count()).ToList())),
                .. students.Count == 0 ? [] : Chart("statuses", "donut", c.T("الطلبة حسب حالة التسجيل", "Students by registration status"), c.T("الحالة", "Status"), c.T("الطلبة", "Students"), c.T("طالب", "students"),
                    statuses.Select(s => Label(c, s)).ToList(), new ReportSeries(c.T("الطلبة", "Students"), statuses.Select(s => (decimal?)students.Count(x => x.Status == s)).ToList()))],
            Notes = [c.T("الفترة تعتمد على تاريخ التسجيل. أعداد الصفوف في الرسم لا تشمل المنسحبين والمنقولين.",
                "The period uses the enrollment date. The chart leaves out withdrawn and transferred students.")]
        };
    }
}

/// <summary>Registration movement by month: who joined and who left.</summary>
public sealed class RegistrationsReport(OrbitIdentityContext db) : SchoolReport(db, "registrations", ("إحصاءات التسجيل", "Registration statistics"),
    ("عدد الطلبة المسجلين والمغادرين في كل شهر.", "How many students joined and left in each month."),
    ReportFilterType.Year, ReportFilterType.DateRange, ReportFilterType.Grade, ReportFilterType.Section)
{
    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        var all = c.Year is { } year ? await EnrollmentsAsync(c, year.Id, ct) : [];
        var students = all.Where(s => s.Matches(c.Query)).ToList();
        var joined = students.Select(s => ReportContext.LocalDate(s.EnrolledAt)).Where(c.InRange).ToList();
        var left = students.Where(s => s.EndedAt is not null).Select(s => (Date: ReportContext.LocalDate(s.EndedAt!.Value), s.Status)).Where(s => c.InRange(s.Date)).ToList();
        var months = Months(joined.Concat(left.Select(l => l.Date)));
        var rows = months.Select(m => (Month: m, Joined: joined.Count(d => Same(d, m)), Withdrawn: left.Count(l => l.Status == "Withdrawn" && Same(l.Date, m)),
            Transferred: left.Count(l => l.Status == "TransferredOut" && Same(l.Date, m)), Completed: left.Count(l => l.Status == "Completed" && Same(l.Date, m)))).ToList();
        return new ReportData
        {
            Recorded = all.Count > 0,
            Columns =
            [
                new("month", c.T("الشهر", "Month")), new("joined", c.T("تسجيلات جديدة", "New registrations"), ReportValueKind.Number),
                new("withdrawn", c.T("منسحبون", "Withdrawn"), ReportValueKind.Number), new("transferred", c.T("منقولون", "Transferred out"), ReportValueKind.Number),
                new("completed", c.T("أكملوا السنة", "Completed the year"), ReportValueKind.Number)
            ],
            Rows = rows.Select(r => Row(null, ("month", $"{r.Month:yyyy-MM}"), ("joined", r.Joined), ("withdrawn", r.Withdrawn), ("transferred", r.Transferred), ("completed", r.Completed))).ToList(),
            Facts =
            [
                new("joined", c.T("تسجيلات جديدة", "New registrations"), joined.Count),
                new("left", c.T("منسحبون ومنقولون", "Withdrawn or transferred"), left.Count(l => l.Status is "Withdrawn" or "TransferredOut"))
            ],
            Charts = [.. Chart("by-month", "line", c.T("حركة التسجيل", "Registration movement"), c.T("الشهر", "Month"), c.T("الطلبة", "Students"), c.T("طالب", "students"),
                rows.Select(r => $"{r.Month:yyyy-MM}").ToList(), new ReportSeries(c.T("تسجيلات جديدة", "New registrations"), rows.Select(r => (decimal?)r.Joined).ToList()),
                new ReportSeries(c.T("مغادرون", "Left"), rows.Select(r => (decimal?)(r.Withdrawn + r.Transferred)).ToList()))],
            Notes = [c.T("الشهر هو شهر حفظ التسجيل في أوربت، وقد يختلف عن يوم التسجيل الفعلي إذا أُدخلت البيانات لاحقًا.",
                "The month is when the registration was saved in ORBIT. It can differ from the real day if the data was entered later.")]
        };
    }

    /// <summary>Every month from the first to the last one, so a month without movement appears as zero and not as a gap.</summary>
    private static List<DateOnly> Months(IEnumerable<DateOnly> dates)
    {
        var list = dates.ToList();
        var months = new List<DateOnly>();
        if (list.Count == 0) return months;
        var last = list.Max();
        for (var month = new DateOnly(list.Min().Year, list.Min().Month, 1); month <= last; month = month.AddMonths(1)) months.Add(month);
        return months;
    }

    private static bool Same(DateOnly date, DateOnly month) => date.Year == month.Year && date.Month == month.Month;
}

/// <summary>The school's teachers with what each one teaches in the chosen year.</summary>
public sealed class TeachersReport(OrbitIdentityContext db) : SchoolReport(db, "teachers", ("المعلمون", "Teachers"),
    ("معلمو المدرسة وموادهم وعدد شعبهم في السنة المختارة.", "The school's teachers with their subjects and classes in the chosen year."),
    ReportFilterType.Search, ReportFilterType.Year, ReportFilterType.Subject, ReportFilterType.Teacher, ReportFilterType.Status)
{
    private sealed record Member(Guid Id, string Name, string Status, DateTime CreatedAt);

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        var all = await Db.Database.SqlQuery<Member>($"""
            SELECT r.Id, t.FullName AS Name, r.Status, r.CreatedAt
            FROM dbo.SchoolTeachers r JOIN dbo.Teachers t ON t.Id = r.TeacherId WHERE r.SchoolId = {c.SchoolId}
            """).ToListAsync(ct);
        var teaching = (c.Year is { } year ? await TeachingAsync(c, year.Id, ct) : []).Where(t => t.Status == "Active").ToLookup(t => t.TeacherId);
        var teachers = all.Where(t => (c.Query.Teacher is null || t.Id == c.Query.Teacher) && (c.Query.Status is null || t.Status == c.Query.Status) && (c.Query.Subject is not { } subject || teaching[t.Id].Any(a => a.SubjectId == subject)))
            .OrderBy(t => t.Name).ToList();
        var bySubject = teachers.SelectMany(t => teaching[t.Id].Select(a => (a.Subject, t.Id))).Distinct().GroupBy(x => x.Subject).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).ToList();
        return new ReportData
        {
            Recorded = all.Count > 0,
            Statuses = Options(c, "Active", "Inactive"),
            Columns =
            [
                new("name", c.T("المعلم", "Teacher"), ReportValueKind.Person), new("subjects", c.T("المواد", "Subjects")),
                new("classes", c.T("الشعب", "Classes"), ReportValueKind.Number), new("assignments", c.T("إسنادات التدريس", "Teaching assignments"), ReportValueKind.Number),
                new("status", c.T("الحالة", "Status"), ReportValueKind.Status), new("joined", c.T("أضيف إلى المدرسة", "Added to the school"), ReportValueKind.Date)
            ],
            Rows = teachers.Select(t => Row(c.Year is { } y ? $"/schools/{c.SchoolId}/academic-years/{y.Id}/teachers/{t.Id}" : null,
                ("name", t.Name), ("subjects", string.Join(c.T("، ", ", "), teaching[t.Id].Select(a => a.Subject).Distinct().Order())),
                ("classes", teaching[t.Id].Select(a => a.SectionId).Distinct().Count()), ("assignments", teaching[t.Id].Count()),
                ("status", Label(c, t.Status)), ("statusCode", t.Status), ("joined", ReportContext.LocalDate(t.CreatedAt)))).ToList(),
            Facts =
            [
                new("teachers", c.T("المعلمون", "Teachers"), teachers.Count), new("active", c.T("النشطون", "Active"), teachers.Count(t => t.Status == "Active")),
                new("without", c.T("نشطون بلا إسناد هذه السنة", "Active without an assignment this year"), teachers.Count(t => t.Status == "Active" && !teaching[t.Id].Any()))
            ],
            Charts = [.. Chart("by-subject", "bar", c.T("المعلمون حسب المادة", "Teachers by subject"), c.T("المادة", "Subject"), c.T("المعلمون", "Teachers"), c.T("معلم", "teachers"),
                bySubject.Select(g => g.Key).ToList(), new ReportSeries(c.T("المعلمون", "Teachers"), bySubject.Select(g => (decimal?)g.Count()).ToList()))],
            Notes = [c.T("معلم يدرّس أكثر من مادة يُحسب مرة في كل مادة ضمن الرسم.", "A teacher of several subjects is counted once in each subject of the chart.")]
        };
    }
}

/// <summary>Teaching assignments: one row per teacher, subject and class.</summary>
public sealed class TeachingReport(OrbitIdentityContext db) : SchoolReport(db, "teaching", ("إسنادات التدريس", "Teaching assignments"),
    ("من يدرّس ماذا ولأي شعبة.", "Who teaches which subject to which class."),
    ReportFilterType.Search, ReportFilterType.Year, ReportFilterType.Grade, ReportFilterType.Section, ReportFilterType.Subject, ReportFilterType.Teacher, ReportFilterType.Status)
{
    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        var all = c.Year is { } year ? await TeachingAsync(c, year.Id, ct) : [];
        var rows = all.Where(a => a.Matches(c.Query) && (c.Query.Status is null || a.Status == c.Query.Status))
            .OrderBy(a => a.Level ?? int.MaxValue).ThenBy(a => a.Grade).ThenBy(a => a.Section).ThenBy(a => a.Subject).ToList();
        return new ReportData
        {
            Recorded = all.Count > 0,
            Statuses = Options(c, "Active", "Retired"),
            Columns =
            [
                new("teacher", c.T("المعلم", "Teacher"), ReportValueKind.Person), new("subject", c.T("المادة", "Subject")),
                new("grade", c.T("الصف", "Grade"), SortBy: "level"), new("section", c.T("الشعبة", "Section")),
                new("status", c.T("الحالة", "Status"), ReportValueKind.Status), new("since", c.T("منذ", "Since"), ReportValueKind.Date)
            ],
            Rows = rows.Select(a => Row($"/schools/{c.SchoolId}/academic-years/{c.Year!.Id}/teachers/{a.TeacherId}", ("teacher", a.Teacher), ("subject", a.Subject),
                ("grade", a.Grade), ("level", a.Level), ("section", a.Section), ("status", Label(c, a.Status)), ("statusCode", a.Status), ("since", ReportContext.LocalDate(a.CreatedAt)))).ToList(),
            Facts =
            [
                new("active", c.T("إسنادات نشطة", "Active assignments"), rows.Count(a => a.Status == "Active")),
                new("teachers", c.T("معلمون", "Teachers"), rows.Where(a => a.Status == "Active").Select(a => a.TeacherId).Distinct().Count()),
                new("classes", c.T("شعب", "Classes"), rows.Where(a => a.Status == "Active").Select(a => a.SectionId).Distinct().Count())
            ]
        };
    }
}
