using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Records;

/// <summary>
/// The person's own attendance, counted per subject. A teacher sees the classes and subjects they teach now; a student only their own totals.
/// Notes of a record are never read here.
/// </summary>
public sealed class StudentAttendanceTool(RecordScopes scopes, IOptions<RecordOptions> options) : RecordTool("student.attendance", AiRole.Student,
    "The student's own attendance: how many times present, absent and late, per subject, and the attendance rate.", RecordPeriod.Parameter)
{
    public override IReadOnlyList<string> Columns => ["subject", "present", "absent", "late", "rate"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (await scopes.StudentAsync(c, ct) is not { } me) return NotPlaced(c);
        var (period, ask) = RecordPeriod.Read(c, a);
        if (ask is not null) return ask;
        var (from, to) = AttendanceTable.Range(c, period);
        var records = (await RecordQueries.AttendanceAsync(scopes.Db, me.SchoolId, me.YearId, from, to, ct)).Where(r => r.EnrollmentId == me.EnrollmentId).ToList();
        var names = await scopes.Db.Set<SchoolSubject>().AsNoTracking().Where(s => s.SchoolId == me.SchoolId).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var rows = records.GroupBy(r => r.SubjectId).Select(g => AttendanceTable.Count(g.Key is { } id && names.TryGetValue(id, out var name) ? name : c.T("اليوم الدراسي", "The school day"), "", g)).OrderBy(r => r.First).ToList();
        return RecordTable.Of(this, c, a, options.Value.PageSize, ("حضوري وغيابي", "My attendance"),
            [new("subject", "المادة", "Subject"), .. AttendanceTable.Columns], rows, r => [r.First, .. AttendanceTable.Cells(r)], AttendanceTable.Facts(records, from, to), [], AttendanceTable.Scope(period, from, to));
    }
}

public sealed class TeacherAttendanceTool(RecordScopes scopes, IOptions<RecordOptions> options) : RecordTool("teacher.attendance", AiRole.Teacher,
    "Attendance of the students in the teacher's own classes and subjects: present, absent, late and attendance rate of each student.",
    new RecordParameter("section", "a class of the teacher, as the user wrote it (optional)"), new RecordParameter("student", "a student's name as the user wrote it (optional)"), RecordPeriod.Parameter)
{
    public override IReadOnlyList<string> Columns => ["name", "class", "present", "absent", "late", "rate"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        var mine = await scopes.TeacherAsync(c, ct);
        if (mine.Count == 0 || c.SchoolId is not { } school) return NothingTaught(c);
        var (picked, askClass) = TeacherChoices.Classes(c, a["section"], mine);
        if (askClass is not null) return askClass;
        var students = await scopes.PlacedStudentsAsync(school, picked.Select(p => p.SectionId).Distinct().ToList(), c.UtcNow, ct);
        var (student, askStudent) = SchoolChoices.Student(c, a["student"], students, required: false);
        if (askStudent is not null) return askStudent;
        var (period, ask) = RecordPeriod.Read(c, a);
        if (ask is not null) return ask;
        var (from, to) = AttendanceTable.Range(c, period);
        var records = (await RecordQueries.AttendanceAsync(scopes.Db, school, mine[0].AcademicYearId, from, to, ct))
            // A record without a subject is about the whole day of the class. A record of a colleague's subject is not this teacher's.
            .Where(r => picked.Any(p => p.SectionId == r.SectionId && (r.SubjectId is null || r.SubjectId == p.SubjectId))).ToList();
        var shown = student is null ? students : [student];
        records = records.Where(r => shown.Any(s => s.EnrollmentId == r.EnrollmentId)).ToList();
        var rows = shown.Select(s => AttendanceTable.Count(s.Name, s.Class, records.Where(r => r.EnrollmentId == s.EnrollmentId))).Where(r => student is not null || r.All > 0)
            .OrderByDescending(r => r.Absent).ThenBy(r => r.First).ToList();
        return RecordTable.Of(this, c, a, options.Value.PageSize, ("حضور طلابي وغيابهم", "Attendance of my students"),
            [new("name", "الطالب", "Student", RecordValueKind.Person), new("class", "الشعبة", "Class"), .. AttendanceTable.Columns], rows, r => [r.First, r.Second, .. AttendanceTable.Cells(r)],
            [.. AttendanceTable.Facts(records, from, to), new("unrecorded", "طلبة بلا سجل حضور في الفترة", "Students without a record in the period", RecordArgs.Number(shown.Count(s => records.All(r => r.EnrollmentId != s.EnrollmentId))))],
            [new(c.T("المتابعة الأكاديمية", "Academic monitoring"), $"/schools/{school}/academic-monitoring?Kind=Attendance")], AttendanceTable.Scope(period, from, to));
    }
}

/// <summary>What the attendance tables have in common.</summary>
internal static class AttendanceTable
{
    public sealed record Row(string First, string Second, int Present, int Absent, int Late) { public int All => Present + Absent + Late; }

    public static readonly RecordColumn[] Columns =
    [
        new("present", "حاضر", "Present", RecordValueKind.Number), new("absent", "غائب", "Absent", RecordValueKind.Number), new("late", "متأخر", "Late", RecordValueKind.Number),
        new("rate", "نسبة الحضور", "Attendance rate", RecordValueKind.Number)
    ];

    /// <summary>Without a period: the last year of days, and the answer says so.</summary>
    public static (DateOnly From, DateOnly To) Range(RecordContext c, RecordPeriod? period) =>
        period is null ? (RecordPeriod.LocalDay(c.UtcNow).AddDays(-365), RecordPeriod.LocalDay(c.UtcNow)) : (period.From, period.To);

    public static Row Count(string first, string second, IEnumerable<RecordQueries.AttendanceRow> records)
    {
        var list = records.ToList();
        return new(first, second, Of(list, "Present"), Of(list, "Absent"), Of(list, "Late"));
    }

    public static string[] Cells(Row r) => [RecordArgs.Number(r.Present), RecordArgs.Number(r.Absent), RecordArgs.Number(r.Late), RecordQueries.AttendanceRate(r.Present, r.Absent, r.Late)];

    public static IReadOnlyList<RecordFact> Facts(IReadOnlyList<RecordQueries.AttendanceRow> records, DateOnly from, DateOnly to)
    {
        var all = Count("", "", records);
        return
        [
            new("absent", "الغياب", "Absent", RecordArgs.Number(all.Absent)), new("present", "الحضور", "Present", RecordArgs.Number(all.Present)), new("late", "التأخر", "Late", RecordArgs.Number(all.Late)),
            new("rate", "نسبة الحضور", "Attendance rate", RecordQueries.AttendanceRate(all.Present, all.Absent, all.Late)),
            new("period", "الفترة", "Period", $"{RecordArgs.Date(from)} – {RecordArgs.Date(to)}", RecordValueKind.Date)
        ];
    }

    public static (string?, string?) Scope(RecordPeriod? period, DateOnly from, DateOnly to) =>
        period is null ? ($"كل السجلات منذ {RecordArgs.Date(from)}", $"All records since {RecordArgs.Date(from)}") : RecordTable.Scope(period);

    private static int Of(List<RecordQueries.AttendanceRow> records, string classification) => records.Count(r => r.Classification == classification);
}

/// <summary>The student's own semester and annual report cards: the newest version of each, as on the page of the exam results.</summary>
public sealed class StudentReportCardsTool(RecordScopes scopes, ExamGradeQueries grades, IOptions<RecordOptions> options) : RecordTool("student.report_cards", AiRole.Student,
    "The student's own published semester and annual report cards: the percentage in each subject, and the average.",
    new RecordParameter("term", "first semester, second semester or annual (optional)"), new RecordParameter("subject", "a subject (optional)"))
{
    public override IReadOnlyList<string> Columns => ["subject", "result", "term", "year"];

    private sealed record Line(DateOnly YearStart, string Year, int Term, string Subject, decimal Percentage);

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (await scopes.StudentAsync(c, ct) is not { } me) return NotPlaced(c);
        if (!await grades.Ready(ct)) return RecordOutcome.Ask("كشوف العلامات غير مفعّلة في هذه النسخة من أوربت.", "Report cards are not set up in this ORBIT yet.");
        var db = scopes.Db;
        var mine = from enrollment in db.Set<StudentEnrollment>().AsNoTracking() join student in db.Set<StudentRecord>().AsNoTracking() on enrollment.StudentId equals student.Id
                   where student.UserId == c.UserId select enrollment;
        var lines = await (from card in db.Set<SemesterReportCard>().AsNoTracking()
                           join enrollment in mine on card.EnrollmentId equals enrollment.Id
                           join year in db.Set<AcademicYear>().AsNoTracking() on card.AcademicYearId equals year.Id
                           join subject in db.Set<SemesterReportSubject>().AsNoTracking() on card.Id equals subject.ReportCardId
                           where card.SchoolId == me.SchoolId && enrollment.SchoolId == me.SchoolId && !db.Set<SemesterReportCard>().Any(later => later.EnrollmentId == card.EnrollmentId && later.AcademicYearId == card.AcademicYearId &&
                               later.SemesterNumber == card.SemesterNumber && later.VersionNumber > card.VersionNumber)
                           select new { year.StartDate, year.Name, Term = (int)card.SemesterNumber, subject.SubjectName, subject.Percentage }).ToListAsync(ct);
        if (await grades.AnnualReady(ct))
            lines.AddRange(await (from card in db.Set<AnnualReportCard>().AsNoTracking()
                                  join enrollment in mine on card.EnrollmentId equals enrollment.Id
                                  join year in db.Set<AcademicYear>().AsNoTracking() on card.AcademicYearId equals year.Id
                                  join subject in db.Set<AnnualReportSubject>().AsNoTracking() on card.Id equals subject.ReportCardId
                                  where card.SchoolId == me.SchoolId && enrollment.SchoolId == me.SchoolId && !db.Set<AnnualReportCard>().Any(later => later.EnrollmentId == card.EnrollmentId && later.AcademicYearId == card.AcademicYearId && later.VersionNumber > card.VersionNumber)
                                  select new { year.StartDate, year.Name, Term = 3, subject.SubjectName, Percentage = subject.AnnualPercentage }).ToListAsync(ct));
        string Term(int term) => term switch { 1 => c.T("الفصل الأول", "First semester"), 2 => c.T("الفصل الثاني", "Second semester"), _ => c.T("السنوي", "Annual") };
        var (wanted, ask) = SharedTools.State(c, a["term"], ("3", "السنوي", "Annual", ["سنو", "نهائي", "year", "final"]), ("2", "الفصل الثاني", "Second semester", ["ثاني", "second"]), ("1", "الفصل الأول", "First semester", ["اول", "first"]));
        if (ask is not null) return ask;
        if (wanted is not null) lines = lines.Where(x => RecordArgs.Number(x.Term) == wanted).ToList();
        if (a["subject"] is { } words)
        {
            var known = lines.Select(x => x.SubjectName).Distinct().ToList();
            if (known.Count > 0 && !known.Any(x => RecordTable.Contains(x, words))) return RecordArgs.AskChoice(c, "المادة", "subject", known, words);
            lines = lines.Where(x => RecordTable.Contains(x.SubjectName, words)).ToList();
        }
        lines = lines.OrderByDescending(x => x.StartDate).ThenByDescending(x => x.Term).ThenBy(x => x.SubjectName).ToList();
        // One average per card: averaging the terms together would give a figure that no report card shows.
        var facts = lines.GroupBy(x => (x.Name, x.Term)).Take(4).Select(g => new RecordFact($"average{g.Key.Term}", $"متوسط {Term(g.Key.Term)}، {g.Key.Name}", $"Average, {Term(g.Key.Term).ToLowerInvariant()}, {g.Key.Name}",
            RecordArgs.Number(Math.Round(g.Average(x => x.Percentage), 1)) + "%")).ToList();
        return RecordTable.Of(this, c, a, options.Value.PageSize, ("كشوف علاماتي", "My report cards"),
            [new("subject", "المادة", "Subject"), new("result", "النتيجة", "Result", RecordValueKind.Number), new("term", "الفصل", "Term", RecordValueKind.Status), new("year", "السنة", "Year")],
            lines, x => [x.SubjectName, RecordArgs.Number(Math.Round(x.Percentage, 1)) + "%", Term(x.Term), x.Name], facts, [new(c.T("نتائج الاختبارات", "Exam results"), "/student/exam-results")]);
    }
}

/// <summary>The exams of a teacher (as on the teacher's exam page: opened ones of the active assignments) or of a school, with figures of the marks and no student's name.</summary>
public sealed class ExamsTool(AiRole role, RecordScopes scopes, ExamGradeQueries grades, IOptions<RecordOptions> options) : RecordTool(role == AiRole.Teacher ? "teacher.exams" : "school.exams", role,
    role == AiRole.Teacher ? "The teacher's own exams: date, class, state, marks entered, average, highest and lowest mark." : "Exams of the school: teacher, class, subject, date, state, marks entered, average, highest and lowest mark.",
    new RecordParameter("section", "a class (optional)"), new RecordParameter("subject", "a subject (optional)"), RecordPeriod.Parameter)
{
    public override IReadOnlyList<string> Columns => ["title", "subject", "class", .. Role == AiRole.Teacher ? Array.Empty<string>() : ["teacher"], "date", "state", "marks", "average", "highest", "lowest"];

    private static readonly Dictionary<string, (string Ar, string En)> States = new() { ["Draft"] = ("مسودة", "Draft"), ["Open"] = ("مفتوح لإدخال العلامات", "Open for marks"), ["Submitted"] = ("بانتظار الاعتماد", "Waiting for approval"), ["Published"] = ("منشور", "Published") };

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (c.Who.Role != Role) return NoAccess(c);
        IReadOnlyList<SchoolChannelAccess.ChannelAssignment> mine = [];
        Guid school, year;
        if (Role == AiRole.Teacher)
        {
            mine = await scopes.TeacherAsync(c, ct);
            if (mine.Count == 0 || c.SchoolId is not { } own) return NothingTaught(c);
            (school, year) = (own, mine[0].AcademicYearId);
        }
        else
        {
            if (await scopes.ManagerAsync(c, ct) is not { } manager) return NoAccess(c);
            if (manager.YearId is not { } active) return NoYear(c);
            (school, year) = (manager.SchoolId, active);
        }
        if (!await grades.Ready(ct)) return RecordOutcome.Ask("الاختبارات غير مفعّلة في هذه النسخة من أوربت.", "Exams are not set up in this ORBIT yet.");
        var db = scopes.Db;
        var taught = mine.Select(m => m.Id).ToList();
        var teacher = Role == AiRole.Teacher;
        var rows = await (from exam in db.Set<ExamAssessment>().AsNoTracking()
                          join subject in db.Set<SchoolSubject>().AsNoTracking() on exam.SubjectId equals subject.Id
                          join section in db.Set<Section>().AsNoTracking() on exam.SectionId equals section.Id
                          join grade in db.Set<Grade>().AsNoTracking() on section.GradeId equals grade.Id
                          join link in db.Set<SchoolTeacher>().AsNoTracking() on exam.SchoolTeacherId equals link.Id
                          join person in db.Set<TeacherRecord>().AsNoTracking() on link.TeacherId equals person.Id
                          where exam.SchoolId == school && exam.AcademicYearId == year && (!teacher || taught.Contains(exam.AssignmentId) && exam.State != "Draft" && person.UserId == c.UserId)
                          orderby exam.ScheduledAt descending
                          select new { exam.Id, exam.Title, Subject = subject.Name, Class = grade.Name + " " + section.Name, Teacher = person.FullName, exam.ScheduledAt, exam.State, exam.MaximumScore }).ToListAsync(ct);
        if (a["section"] is { } words)
        {
            var known = rows.Select(r => r.Class).Distinct().ToList();
            var (match, close) = RecordArgs.Resolve(words, known, x => x);
            if (match is null && known.Count > 0) return RecordArgs.AskChoice(c, "الشعبة", "class", close.Count > 0 ? close : known, close.Count > 0 ? null : words);
            rows = rows.Where(r => r.Class == match).ToList();
        }
        if (a["subject"] is { } named)
        {
            var known = rows.Select(r => r.Subject).Distinct().ToList();
            if (known.Count > 0 && !known.Any(x => RecordTable.Contains(x, named))) return RecordArgs.AskChoice(c, "المادة", "subject", known, named);
            rows = rows.Where(r => RecordTable.Contains(r.Subject, named)).ToList();
        }
        var (period, ask) = RecordPeriod.Read(c, a);
        if (ask is not null) return ask;
        if (period is not null) rows = rows.Where(r => period.Holds(RecordPeriod.LocalDay(r.ScheduledAt))).ToList();
        var ids = rows.Select(r => r.Id).ToList();
        var marks = (await db.Set<ExamMark>().AsNoTracking().Where(m => ids.Contains(m.AssessmentId) && m.State == "Recorded" && m.Score != null).Select(m => new { m.AssessmentId, Score = m.Score!.Value }).ToListAsync(ct)).ToLookup(m => m.AssessmentId, m => m.Score);
        string Percent(Guid id, decimal maximum, Func<IEnumerable<decimal>, decimal> of) => marks[id].Any() && maximum > 0 ? RecordArgs.Number(Math.Round(of(marks[id]) * 100 / maximum, 1)) + "%" : "-";
        var scored = rows.Where(r => marks[r.Id].Any() && r.MaximumScore > 0).ToList();
        var columns = new List<RecordColumn> { new("title", "الاختبار", "Exam"), new("subject", "المادة", "Subject"), new("class", "الشعبة", "Class") };
        if (!teacher) columns.Add(new("teacher", "المعلم", "Teacher", RecordValueKind.Person));
        columns.AddRange([new("date", "الموعد", "Date", RecordValueKind.Date), new("state", "الحالة", "State", RecordValueKind.Status), new("marks", "علامات مدخلة", "Marks entered", RecordValueKind.Number),
            new("average", "المتوسط", "Average", RecordValueKind.Number), new("highest", "الأعلى", "Highest", RecordValueKind.Number), new("lowest", "الأدنى", "Lowest", RecordValueKind.Number)]);
        var facts = new List<RecordFact> { new("exams", "عدد الاختبارات", "Exams", RecordArgs.Number(rows.Count)), new("published", "المنشورة", "Published", RecordArgs.Number(rows.Count(r => r.State == "Published"))) };
        if (scored.Count > 0)
            facts.Add(new("average", "متوسط كل العلامات", "Average of all marks", RecordArgs.Number(Math.Round(scored.SelectMany(r => marks[r.Id].Select(m => m * 100 / r.MaximumScore)).Average(), 1)) + "%"));
        return RecordTable.Of(this, c, a, options.Value.PageSize, teacher ? ("اختباراتي", "My exams") : ("اختبارات المدرسة", "School exams"), columns, rows, r =>
        {
            var cells = new List<string> { r.Title, r.Subject, r.Class };
            if (!teacher) cells.Add(r.Teacher);
            cells.AddRange([SharedTools.When(r.ScheduledAt), States.TryGetValue(r.State, out var state) ? c.T(state.Ar, state.En) : r.State, RecordArgs.Number(marks[r.Id].Count()),
                Percent(r.Id, r.MaximumScore, x => x.Average()), Percent(r.Id, r.MaximumScore, x => x.Max()), Percent(r.Id, r.MaximumScore, x => x.Min())]);
            return [.. cells];
        }, facts, [], RecordTable.Scope(period));
    }
}
