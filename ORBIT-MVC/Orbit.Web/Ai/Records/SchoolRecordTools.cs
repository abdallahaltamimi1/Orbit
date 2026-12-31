using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Areas.School.Models.AcademicYears;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Records;

/// <summary>
/// School Admin tools. Every call re-checks that the caller is an active manager of their ONE approved school (the server-resolved school,
/// never a school named in the question) and works in that school's active academic year. Per the owner's decision, managers may see
/// individual students' attendance and RELEASED results of their own school; no contact data, notes or submission text.
/// </summary>
internal static class SchoolChoices
{
    public sealed record SectionOption(Guid Id, string Label);

    public static Task<List<SectionOption>> SectionsAsync(RecordScopes scopes, Guid schoolId, Guid yearId, CancellationToken ct) =>
        scopes.Db.Database.SqlQuery<SectionOption>($"""
            SELECT s.Id, CONCAT(g.Name, N' ', s.Name) AS Label
            FROM dbo.Sections s JOIN dbo.Grades g ON g.Id = s.GradeId AND g.SchoolId = s.SchoolId AND g.Status = 'Active'
            WHERE s.SchoolId = {schoolId} AND s.AcademicYearId = {yearId} AND s.Status = 'Active'
            ORDER BY g.NumericLevel, g.Name, s.Name
            """).ToListAsync(ct);

    /// <summary>One section from the person's words, or null (with the question to ask) when ambiguous or unknown. Null words mean "all".</summary>
    public static (SectionOption? Section, RecordOutcome? Ask) Section(RecordContext c, string? words, IReadOnlyList<SectionOption> options)
    {
        if (words is null) return (null, null);
        var (match, candidates) = RecordArgs.Resolve(words, options, o => o.Label);
        return match is not null ? (match, null) : (null, RecordArgs.AskChoice(c, "الشعبة", "class", (candidates.Count > 0 ? candidates : options).Select(o => o.Label), candidates.Count > 0 ? null : words));
    }

    /// <summary>One student from the person's words among <paramref name="students"/> (already the caller's scope).</summary>
    public static (RecordScopes.PlacedStudent? Student, RecordOutcome? Ask) Student(RecordContext c, string? words, IReadOnlyList<RecordScopes.PlacedStudent> students, bool required)
    {
        if (words is null)
            return required ? (null, RecordArgs.AskChoice(c, "الطالب", "student", students.Select(s => $"{s.Name} ({s.Class})"))) : (null, null);
        var (match, candidates) = RecordArgs.Resolve(words, students, s => s.Name);
        return match is not null ? (match, null) : (null, RecordArgs.AskChoice(c, "الطالب", "student", candidates.Select(s => $"{s.Name} ({s.Class})")));
    }
}

public sealed class SchoolOverviewTool(RecordScopes scopes) : RecordTool("school.overview", AiRole.SchoolAdmin,
    "Overview of the user's school this academic year: grades, classes, enrolled students, active teachers and subjects.")
{
    private sealed record Counts(int Grades, int Sections, int Teachers, int Subjects);

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (await scopes.ManagerAsync(c, ct) is not { } m) return NoAccess(c);
        if (m.YearId is not { } year) return NoYear(c);
        var counts = (await scopes.Db.Database.SqlQuery<Counts>($"""
            SELECT (SELECT COUNT(*) FROM dbo.Grades g WHERE g.SchoolId = {m.SchoolId} AND g.Status = 'Active') AS Grades,
                   (SELECT COUNT(*) FROM dbo.Sections s WHERE s.SchoolId = {m.SchoolId} AND s.AcademicYearId = {year} AND s.Status = 'Active') AS Sections,
                   (SELECT COUNT(*) FROM dbo.SchoolTeachers t WHERE t.SchoolId = {m.SchoolId} AND t.Status = 'Active') AS Teachers,
                   (SELECT COUNT(*) FROM dbo.SchoolSubjects x WHERE x.SchoolId = {m.SchoolId} AND x.Status = 'Active') AS Subjects
            """).ToListAsync(ct)).Single();
        var sections = await SchoolChoices.SectionsAsync(scopes, m.SchoolId, year, ct);
        var students = await scopes.PlacedStudentsAsync(m.SchoolId, sections.Select(s => s.Id).ToList(), c.UtcNow, ct);
        var enrolled = await scopes.Db.Set<StudentEnrollment>().AsNoTracking().CountAsync(e => e.SchoolId == m.SchoolId && e.AcademicYearId == year && e.Status == "Enrolled" && e.EndedAt == null, ct);
        return RecordOutcome.Ok(new RecordResult(Name, "نظرة عامة على المدرسة", "School overview", [], [],
        [
            new("year", "السنة الدراسية", "Academic year", m.YearName ?? "-", RecordValueKind.Text),
            new("grades", "الصفوف", "Grades", RecordArgs.Number(counts.Grades)), new("sections", "الشعب", "Classes", RecordArgs.Number(counts.Sections)),
            new("enrolled", "الطلبة المسجلون", "Enrolled students", RecordArgs.Number(enrolled)),
            new("students", "منهم ملتحقون بشعب", "Of them placed in classes", RecordArgs.Number(students.Count)),
            new("teachers", "المعلمون النشطون", "Active teachers", RecordArgs.Number(counts.Teachers)), new("subjects", "المواد", "Subjects", RecordArgs.Number(counts.Subjects))
        ], 0, 1, 1, [new ChatLink(c.T("الشعب", "Classes"), $"/schools/{m.SchoolId}/academic-years/{year}/sections")]));
    }
}

public sealed class SchoolTeachersTool(RecordScopes scopes, IOptions<RecordOptions> options) : RecordTool("school.teachers", AiRole.SchoolAdmin,
    "Teachers of the user's school with the subjects and classes each one teaches this year.",
    new RecordParameter("search", "part of a teacher's name, or a subject or class they teach (optional)"))
{
    public override IReadOnlyList<string> Columns => ["name", "teaching", "assigned"];

    private sealed record Row(Guid Id, string Name, string Status, string? Teaching, int Assigned);

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (await scopes.ManagerAsync(c, ct) is not { } m) return NoAccess(c);
        if (m.YearId is not { } year) return NoYear(c);
        var rows = await scopes.Db.Database.SqlQuery<Row>($"""
            SELECT r.Id, t.FullName AS Name, r.Status,
                   (SELECT STRING_AGG(CONCAT(subject.Name, N' – ', g.Name, N' ', s.Name), N'; ')
                    FROM dbo.TeachingAssignments x
                    JOIN dbo.Sections s ON s.Id = x.SectionId AND s.SchoolId = x.SchoolId AND s.Status = 'Active'
                    JOIN dbo.Grades g ON g.Id = s.GradeId AND g.SchoolId = s.SchoolId
                    JOIN dbo.SchoolSubjects subject ON subject.Id = x.SubjectId AND subject.SchoolId = x.SchoolId
                    WHERE x.SchoolTeacherId = r.Id AND x.SchoolId = r.SchoolId AND x.AcademicYearId = {year} AND x.Status = 'Active') AS Teaching,
                   (SELECT COUNT(*) FROM dbo.TeachingAssignments x JOIN dbo.Sections s ON s.Id = x.SectionId AND s.SchoolId = x.SchoolId AND s.Status = 'Active'
                    WHERE x.SchoolTeacherId = r.Id AND x.SchoolId = r.SchoolId AND x.AcademicYearId = {year} AND x.Status = 'Active') AS Assigned
            FROM dbo.SchoolTeachers r JOIN dbo.Teachers t ON t.Id = r.TeacherId
            WHERE r.SchoolId = {m.SchoolId} AND r.Status = 'Active'
            ORDER BY t.FullName, r.Id
            """).ToListAsync(ct);
        if (a["search"] is { } search) rows = rows.Where(r => RecordTable.Contains($"{r.Name} {r.Teaching}", search)).ToList();
        var (page, total, number) = RecordArgs.Page(rows, a, options.Value.PageSize);
        return RecordOutcome.Ok(new RecordResult(Name, "معلمو المدرسة", "School teachers",
            [new("name", "المعلم", "Teacher", RecordValueKind.Person), new("teaching", "المواد والشعب", "Subjects and classes"), new("assigned", "عدد الإسنادات", "Assigned classes", RecordValueKind.Number)],
            page.Select(r => (IReadOnlyDictionary<string, string>)new Dictionary<string, string> { ["name"] = r.Name, ["teaching"] = r.Teaching ?? c.T("لا توجد شعب مسندة", "No classes assigned"), ["assigned"] = RecordArgs.Number(r.Assigned) }).ToList(),
            [new("teachers", "عدد المعلمين", "Teachers", RecordArgs.Number(total)), new("unassigned", "بلا شعب مسندة", "Without a class", RecordArgs.Number(rows.Count(r => r.Assigned == 0)))], total, number, options.Value.PageSize,
            [new ChatLink(c.T("المعلمون", "Teachers"), $"/schools/{m.SchoolId}/academic-years/{year}/teachers"),
             .. page.Take(3).Select(r => new ChatLink(r.Name, $"/schools/{m.SchoolId}/academic-years/{year}/teachers/{r.Id}"))]));
    }
}

public sealed class SchoolClassesTool(RecordScopes scopes, IOptions<RecordOptions> options) : RecordTool("school.classes", AiRole.SchoolAdmin,
    "Classes (grade sections) of the user's school this year with their number of students and subjects taught.",
    new RecordParameter("section", "a grade or a class (optional)"), new RecordParameter("status", "archived = the closed classes instead of the open ones (optional)"))
{
    public override IReadOnlyList<string> Columns => ["grade", "section", "students", "subjects"];

    private sealed record Row(Guid Id, string Grade, byte? Level, string Section, int Subjects);

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (await scopes.ManagerAsync(c, ct) is not { } m) return NoAccess(c);
        if (m.YearId is not { } year) return NoYear(c);
        // An archived class, or a class of an archived grade, takes no part in the year any more. It is only shown when it is asked for, never counted with the others.
        var archived = a["status"] is { } state && RecordArgs.Key(state) is var key && (key.Contains("archiv") || key.Contains("مؤرشف") || key.Contains("ارشيف") || key.Contains("مورشف"));
        var rows = await scopes.Db.Database.SqlQuery<Row>($"""
            SELECT s.Id, g.Name AS Grade, g.NumericLevel AS [Level], s.Name AS Section,
                   (SELECT COUNT(*) FROM dbo.TeachingAssignments x WHERE x.SectionId = s.Id AND x.SchoolId = s.SchoolId AND x.Status = 'Active') AS Subjects
            FROM dbo.Sections s JOIN dbo.Grades g ON g.Id = s.GradeId AND g.SchoolId = s.SchoolId
            WHERE s.SchoolId = {m.SchoolId} AND s.AcademicYearId = {year} AND {archived} = CASE WHEN s.Status = 'Active' AND g.Status = 'Active' THEN 0 ELSE 1 END
            ORDER BY g.NumericLevel, g.Name, s.Name
            """).ToListAsync(ct);
        if (a["section"] is { } place)
        {
            // "Grade 9" means all of its classes, and "9 A" one of them.
            var (one, near) = RecordArgs.Resolve(place, rows, r => $"{r.Grade} {r.Section}");
            var level = GradeNames.FindStandardLevel(place);
            var found = one is not null ? [one] : level is not null && rows.Any(r => r.Level == level) ? rows.Where(r => r.Level == level).ToList() : near.Count > 0 && near.Select(r => r.Grade).Distinct().Count() == 1 ? near.ToList() : [];
            if (found.Count == 0) return RecordArgs.AskChoice(c, "الشعبة", "class", (near.Count > 0 ? near : rows).Select(r => $"{r.Grade} {r.Section}"), near.Count > 0 ? null : place);
            rows = found;
        }
        var students = await scopes.PlacedStudentsAsync(m.SchoolId, rows.Select(r => r.Id).ToList(), c.UtcNow, ct);
        var (page, total, number) = RecordArgs.Page(rows, a, options.Value.PageSize);
        return RecordOutcome.Ok(new RecordResult(Name, archived ? "الشعب المؤرشفة" : "الشعب", archived ? "Archived classes" : "Classes",
            [new("grade", "الصف", "Grade"), new("section", "الشعبة", "Section"), new("students", "الطلبة", "Students", RecordValueKind.Number),
             new("subjects", "المواد المسندة", "Subjects assigned", RecordValueKind.Number)],
            page.Select(r => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>
            {
                ["grade"] = r.Grade, ["section"] = r.Section, ["students"] = RecordArgs.Number(students.Count(s => s.SectionId == r.Id)), ["subjects"] = RecordArgs.Number(r.Subjects)
            }).ToList(),
            [new("classes", "عدد الشعب", "Classes", RecordArgs.Number(total)), new("students", "مجموع الطلبة", "Students in all classes", RecordArgs.Number(students.Count))],
            total, number, options.Value.PageSize, [new ChatLink(c.T("الشعب", "Classes"), $"/schools/{m.SchoolId}/academic-years/{year}/sections")]));
    }
}

public sealed class SchoolStudentsTool(RecordScopes scopes, IOptions<RecordOptions> options) : RecordTool("school.students", AiRole.SchoolAdmin,
    "Students of the user's school this year with their class and student code; can filter by class or part of a name.",
    new RecordParameter("section", "class/section as the user wrote it, e.g. 'grade 9 A' (optional)"), new RecordParameter("search", "part of a student's name (optional)"))
{
    public override IReadOnlyList<string> Columns => ["name", "code", "class"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (await scopes.ManagerAsync(c, ct) is not { } m) return NoAccess(c);
        if (m.YearId is not { } year) return NoYear(c);
        var sections = await SchoolChoices.SectionsAsync(scopes, m.SchoolId, year, ct);
        var (section, ask) = SchoolChoices.Section(c, a["section"], sections);
        if (ask is not null) return ask;
        var students = await scopes.PlacedStudentsAsync(m.SchoolId, section is null ? sections.Select(s => s.Id).ToList() : [section.Id], c.UtcNow, ct);
        if (a["search"] is { } search) students = students.Where(s => RecordTable.Contains(s.Name, search)).ToList();
        var (page, total, number) = RecordArgs.Page(students, a, options.Value.PageSize);
        return RecordOutcome.Ok(new RecordResult(Name, section is null ? "طلبة المدرسة" : "طلبة " + section.Label, section is null ? "School students" : "Students of " + section.Label,
            [new("name", "الطالب", "Student", RecordValueKind.Person), new("code", "الرقم", "Code"), new("class", "الشعبة", "Class")],
            page.Select(s => (IReadOnlyDictionary<string, string>)new Dictionary<string, string> { ["name"] = s.Name, ["code"] = s.Code, ["class"] = s.Class }).ToList(),
            [new("students", "عدد الطلبة", "Students", RecordArgs.Number(total))], total, number, options.Value.PageSize,
            [new ChatLink(c.T("سجل الطلبة", "Student roster"), $"/schools/{m.SchoolId}/academic-years/{year}/roster"),
             .. page.Take(3).Select(s => new ChatLink(s.Name, $"/schools/{m.SchoolId}/academic-years/{year}/roster/{s.EnrollmentId}"))]));
    }
}

public sealed class SchoolAttendanceTool(RecordScopes scopes, IOptions<RecordOptions> options) : RecordTool("school.attendance", AiRole.SchoolAdmin,
    "Attendance of the user's school between two dates: present, absent and late counts per student; can filter by class or one student.",
    new RecordParameter("section", "class/section as the user wrote it (optional)"), new RecordParameter("student", "a student's name (optional)"),
    RecordPeriod.Parameter)
{
    public override IReadOnlyList<string> Columns => ["name", "class", "present", "absent", "late", "rate"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (await scopes.ManagerAsync(c, ct) is not { } m) return NoAccess(c);
        if (m.YearId is not { } year) return NoYear(c);
        var sections = await SchoolChoices.SectionsAsync(scopes, m.SchoolId, year, ct);
        var (section, askSection) = SchoolChoices.Section(c, a["section"], sections);
        if (askSection is not null) return askSection;
        var students = await scopes.PlacedStudentsAsync(m.SchoolId, section is null ? sections.Select(s => s.Id).ToList() : [section.Id], c.UtcNow, ct);
        var (student, askStudent) = SchoolChoices.Student(c, a["student"], students, required: false);
        if (askStudent is not null) return askStudent;
        var (period, askPeriod) = RecordPeriod.Read(c, a);
        if (askPeriod is not null) return askPeriod;
        var today = RecordPeriod.LocalDay(c.UtcNow);
        var (from, to) = period is null ? (today.AddDays(-29), today) : (period.From, period.To);   // without a period: the last 30 days, and the answer says so
        var records = await RecordQueries.AttendanceAsync(scopes.Db, m.SchoolId, year, from, to, ct);
        var scope = student is null ? students : [student];
        var rows = scope.Select(s =>
        {
            var mine = records.Where(r => r.EnrollmentId == s.EnrollmentId && (section is null || r.SectionId == section.Id)).ToList();
            return (Student: s, Present: mine.Count(r => r.Classification == "Present"), Absent: mine.Count(r => r.Classification == "Absent"), Late: mine.Count(r => r.Classification == "Late"));
        }).Where(r => student is not null || r.Present + r.Absent + r.Late > 0).OrderByDescending(r => r.Absent).ThenBy(r => r.Student.Name).ToList();
        var (page, total, number) = RecordArgs.Page(rows, a, options.Value.PageSize);
        var range = $"{RecordArgs.Date(from)} – {RecordArgs.Date(to)}";
        return RecordOutcome.Ok(new RecordResult(Name, "الحضور والغياب", "Attendance",
            [new("name", "الطالب", "Student", RecordValueKind.Person), new("class", "الشعبة", "Class"), new("present", "حاضر", "Present", RecordValueKind.Number),
             new("absent", "غائب", "Absent", RecordValueKind.Number), new("late", "متأخر", "Late", RecordValueKind.Number),
             new("rate", "نسبة الحضور", "Attendance rate", RecordValueKind.Number)],
            page.Select(r => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>
            {
                ["name"] = r.Student.Name, ["class"] = r.Student.Class, ["present"] = RecordArgs.Number(r.Present), ["absent"] = RecordArgs.Number(r.Absent), ["late"] = RecordArgs.Number(r.Late), ["rate"] = RecordQueries.AttendanceRate(r.Present, r.Absent, r.Late)
            }).ToList(),
            [
                new("period", "الفترة", "Period", range, RecordValueKind.Date),
                new("present", "مجموع الحضور", "Total present", RecordArgs.Number(rows.Sum(r => r.Present))),
                new("absent", "مجموع الغياب", "Total absent", RecordArgs.Number(rows.Sum(r => r.Absent))),
                new("late", "مجموع التأخر", "Total late", RecordArgs.Number(rows.Sum(r => r.Late))),
                new("rate", "نسبة الحضور", "Attendance rate", RecordQueries.AttendanceRate(rows.Sum(r => r.Present), rows.Sum(r => r.Absent), rows.Sum(r => r.Late))),
                new("unrecorded", "طلبة بلا سجل حضور في الفترة", "Students without a record in the period", RecordArgs.Number(scope.Count(s => records.All(r => r.EnrollmentId != s.EnrollmentId))))
            ],
            total, number, options.Value.PageSize,
            [new ChatLink(c.T("المتابعة الأكاديمية", "Academic monitoring"), $"/schools/{m.SchoolId}/academic-monitoring?YearId={year}{(section is null ? "" : "&SectionId=" + section.Id)}&Kind=Attendance")],
            "الفترة " + range + (section is null ? "" : "، " + section.Label), "Period " + range + (section is null ? "" : ", " + section.Label)));
    }
}

public sealed class SchoolTimetableTool(RecordScopes scopes) : RecordTool("school.timetable", AiRole.SchoolAdmin,
    "The published weekly timetable of one class of the user's school.",
    new RecordParameter("section", "class/section as the user wrote it"))
{
    public override IReadOnlyList<string> Columns => ["day", "period", "subject", "teacher"];

    private sealed record Cell(int DayNumber, int PeriodNumber, string SubjectName, string TeacherName);

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (await scopes.ManagerAsync(c, ct) is not { } m) return NoAccess(c);
        if (m.YearId is not { } year) return NoYear(c);
        var sections = await SchoolChoices.SectionsAsync(scopes, m.SchoolId, year, ct);
        if (a["section"] is null) return RecordArgs.AskChoice(c, "الشعبة", "class", sections.Select(s => s.Label));
        var (section, ask) = SchoolChoices.Section(c, a["section"], sections);
        if (section is null) return ask!;
        var cells = await scopes.Db.Database.SqlQuery<Cell>($"""
            SELECT CAST(cell.DayNumber AS int) AS DayNumber, CAST(cell.PeriodNumber AS int) AS PeriodNumber, cell.SubjectName, cell.TeacherName
            FROM dbo.TimetableRevisions revision
            JOIN dbo.TimetableCells cell ON cell.RevisionId = revision.Id AND cell.SchoolId = revision.SchoolId AND cell.SectionId = revision.SectionId
            WHERE revision.SchoolId = {m.SchoolId} AND revision.AcademicYearId = {year} AND revision.SectionId = {section.Id}
              AND revision.Published = 1 AND revision.[Current] = 1
            ORDER BY cell.DayNumber, cell.PeriodNumber
            """).ToListAsync(ct);
        return RecordOutcome.Ok(new RecordResult(Name, "جدول " + section.Label, "Timetable of " + section.Label,
            [new("day", "اليوم", "Day"), new("period", "الحصة", "Period", RecordValueKind.Number), new("subject", "المادة", "Subject"), new("teacher", "المعلم", "Teacher", RecordValueKind.Person)],
            cells.Select(x => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>
            {
                ["day"] = RecordScopes.Day(x.DayNumber, c.Arabic), ["period"] = RecordArgs.Number(x.PeriodNumber), ["subject"] = x.SubjectName, ["teacher"] = x.TeacherName
            }).ToList(),
            [new("periods", "عدد الحصص الأسبوعية", "Weekly periods", RecordArgs.Number(cells.Count))], cells.Count, 1, Math.Max(1, cells.Count),
            [new ChatLink(c.T("الجداول", "Timetables"), $"/schools/{m.SchoolId}/academic-years/{year}/timetables?sectionId={section.Id}")]));
    }
}

public sealed class SchoolStudentResultsTool(RecordScopes scopes) : RecordTool("school.student_results", AiRole.SchoolAdmin,
    "Released academic results of one student of the user's school: published exam marks and released assignment results.",
    new RecordParameter("student", "the student's name as the user wrote it"))
{
    public override IReadOnlyList<string> Columns => ["kind", "subject", "title", "result", "date"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (await scopes.ManagerAsync(c, ct) is not { } m) return NoAccess(c);
        if (m.YearId is not { } year) return NoYear(c);
        var sections = await SchoolChoices.SectionsAsync(scopes, m.SchoolId, year, ct);
        var students = await scopes.PlacedStudentsAsync(m.SchoolId, sections.Select(s => s.Id).ToList(), c.UtcNow, ct);
        var (student, ask) = SchoolChoices.Student(c, a["student"], students, required: true);
        if (student is null) return ask!;
        var marks = await RecordQueries.PublishedMarksAsync(scopes.Db, m.SchoolId, student.EnrollmentId, ct);
        var released = await RecordQueries.ReleasedAssignmentsAsync(scopes.Db, m.SchoolId, student.StudentId, ct);
        var rows = marks.Select(x => (Kind: c.T("اختبار", "Exam"), x.Subject, x.Title, Result: x.State == "Recorded" ? RecordQueries.Result(x.Score, x.MaximumScore) : RecordQueries.MarkState(x.State, c.Arabic),
                Date: x.PublishedAt is { } p ? RecordScopes.LocalDate(p) : "-"))
            .Concat(released.Select(x => (Kind: c.T("واجب", "Assignment"), x.Subject, x.Title, Result: RecordQueries.Result(x.Score, x.MaximumScore), Date: RecordScopes.LocalDate(x.ReleasedAt))))
            .ToList();
        return RecordOutcome.Ok(new RecordResult(Name, "النتائج المعلنة: " + student.Name, "Released results: " + student.Name,
            [new("kind", "النوع", "Type", RecordValueKind.Status), new("subject", "المادة", "Subject"), new("title", "العنوان", "Title"),
             new("result", "النتيجة", "Result", RecordValueKind.Number), new("date", "تاريخ الإعلان", "Released", RecordValueKind.Date)],
            rows.Select(r => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>
            {
                ["kind"] = r.Kind, ["subject"] = r.Subject, ["title"] = r.Title, ["result"] = r.Result, ["date"] = r.Date
            }).ToList(),
            [new("student", "الطالب", "Student", student.Name, RecordValueKind.Person), new("class", "الشعبة", "Class", student.Class, RecordValueKind.Text),
             new("exams", "اختبارات معلنة", "Published exams", RecordArgs.Number(marks.Count)), new("assignments", "واجبات معلنة", "Released assignments", RecordArgs.Number(released.Count))],
            rows.Count, 1, Math.Max(1, rows.Count),
            [new ChatLink(student.Name, $"/schools/{m.SchoolId}/academic-years/{year}/roster/{student.EnrollmentId}"),
             new ChatLink(c.T("التقييمات", "Evaluations"), $"/schools/{m.SchoolId}/evaluations")]));
    }
}
