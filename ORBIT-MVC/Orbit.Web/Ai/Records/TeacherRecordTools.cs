using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Data;
using Orbit.Web.Routing;

namespace Orbit.Web.Ai.Records;

/// <summary>
/// Teacher tools. The scope is the teacher's own ACTIVE teaching assignments in their one approved school (re-read on every call through
/// <see cref="SchoolChannelAccess.Assignments"/>): classes, subjects, timetable cells and students of those classes only. Student
/// information is limited to released results, the teacher's own subject's published exam marks and attendance in the teacher's classes.
/// Students' private AI conversations and sessions are never read.
/// </summary>
internal static class TeacherChoices
{
    public static string Label(SchoolChannelAccess.ChannelAssignment a) => $"{a.Grade} {a.Section}";

    public static (List<SchoolChannelAccess.ChannelAssignment> Picked, RecordOutcome? Ask) Classes(RecordContext c, string? words, IReadOnlyList<SchoolChannelAccess.ChannelAssignment> mine)
    {
        if (words is null) return (mine.ToList(), null);
        var sections = mine.GroupBy(a => a.SectionId).Select(g => g.First()).ToList();
        var (match, candidates) = RecordArgs.Resolve(words, sections, Label);
        if (match is not null) return (mine.Where(a => a.SectionId == match.SectionId).ToList(), null);
        // The words may name a subject the teacher teaches instead of a class.
        var subjects = mine.GroupBy(a => a.SubjectId).Select(g => g.First()).ToList();
        var (subject, _) = RecordArgs.Resolve(words, subjects, a => a.Subject);
        if (subject is not null) return (mine.Where(a => a.SubjectId == subject.SubjectId).ToList(), null);
        return ([], RecordArgs.AskChoice(c, "الشعبة", "class", (candidates.Count > 0 ? candidates : sections).Select(Label), candidates.Count > 0 ? null : words));
    }
}

public sealed class TeacherClassesTool(RecordScopes scopes) : RecordTool("teacher.classes", AiRole.Teacher,
    "The classes and subjects the teacher teaches this year, with the number of students in each class.")
{
    public override IReadOnlyList<string> Columns => ["subject", "class", "students"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        var mine = await scopes.TeacherAsync(c, ct);
        if (mine.Count == 0 || c.SchoolId is not { } school) return NothingTaught(c);
        var students = await scopes.PlacedStudentsAsync(school, mine.Select(x => x.SectionId).Distinct().ToList(), c.UtcNow, ct);
        var rows = mine.Select(x => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>
        {
            ["subject"] = x.Subject, ["class"] = TeacherChoices.Label(x), ["students"] = RecordArgs.Number(students.Count(s => s.SectionId == x.SectionId))
        }).ToList();
        return RecordOutcome.Ok(new RecordResult(Name, "صفوفي ومواد تدريسي", "My classes and subjects",
            [new("subject", "المادة", "Subject"), new("class", "الشعبة", "Class"), new("students", "الطلبة", "Students", RecordValueKind.Number)],
            rows,
            [new("classes", "عدد الشعب", "Classes", RecordArgs.Number(mine.Select(x => x.SectionId).Distinct().Count())),
             new("subjects", "عدد المواد", "Subjects", RecordArgs.Number(mine.Select(x => x.SubjectId).Distinct().Count())),
             new("students", "مجموع الطلبة", "Students in my classes", RecordArgs.Number(students.Select(s => s.EnrollmentId).Distinct().Count()))],
            rows.Count, 1, Math.Max(1, rows.Count), [new ChatLink(c.T("جدولي", "My timetable"), AppRoutes.TeacherTimetable)]));
    }
}

public sealed class TeacherScheduleTool(RecordScopes scopes) : RecordTool("teacher.schedule", AiRole.Teacher,
    "The teacher's own weekly teaching timetable (published), optionally for one day.",
    new RecordParameter("day", "a weekday name or today/tomorrow, as the question says it, e.g. Sunday or الأحد (optional)"))
{
    public override IReadOnlyList<string> Columns => ["day", "period", "subject", "class"];

    private sealed record Cell(Guid AssignmentId, int DayNumber, int PeriodNumber, string SubjectName);

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        var mine = await scopes.TeacherAsync(c, ct);
        if (mine.Count == 0 || c.SchoolId is not { } school) return NothingTaught(c);
        var year = mine[0].AcademicYearId;
        var cells = (await scopes.Db.Database.SqlQuery<Cell>($"""
            SELECT cell.AssignmentId, CAST(cell.DayNumber AS int) AS DayNumber, CAST(cell.PeriodNumber AS int) AS PeriodNumber, cell.SubjectName
            FROM dbo.TimetableRevisions revision
            JOIN dbo.TimetableCells cell ON cell.RevisionId = revision.Id AND cell.SchoolId = revision.SchoolId AND cell.SectionId = revision.SectionId
            WHERE revision.SchoolId = {school} AND revision.AcademicYearId = {year} AND revision.Published = 1 AND revision.[Current] = 1
            ORDER BY cell.DayNumber, cell.PeriodNumber
            """).ToListAsync(ct)).Where(x => mine.Any(m => m.Id == x.AssignmentId)).ToList();
        int? wanted = null;
        if (a["day"] is { } day)
        {
            if (RecordScopes.DayNumber(day, c.UtcNow) is not { } found) return RecordArgs.AskChoice(c, "اليوم", "day", Enumerable.Range(0, 5).Select(d => RecordScopes.Day(d, c.Arabic)), day);
            wanted = found;
            cells = cells.Where(x => x.DayNumber == found).ToList();
        }
        return RecordOutcome.Ok(new RecordResult(Name, "جدولي الأسبوعي", "My weekly timetable",
            [new("day", "اليوم", "Day"), new("period", "الحصة", "Period", RecordValueKind.Number), new("subject", "المادة", "Subject"), new("class", "الشعبة", "Class")],
            cells.Select(x => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>
            {
                ["day"] = RecordScopes.Day(x.DayNumber, c.Arabic), ["period"] = RecordArgs.Number(x.PeriodNumber), ["subject"] = x.SubjectName,
                ["class"] = TeacherChoices.Label(mine.First(m => m.Id == x.AssignmentId))
            }).ToList(),
            [new("periods", "عدد الحصص", "Periods", RecordArgs.Number(cells.Count))], cells.Count, 1, Math.Max(1, cells.Count),
            [new ChatLink(c.T("جدولي", "My timetable"), AppRoutes.TeacherTimetable)],
            wanted is { } ar ? "اليوم: " + RecordScopes.Day(ar, true) : null, wanted is { } en ? "Day: " + RecordScopes.Day(en, false) : null));
    }
}

public sealed class TeacherLessonPlansTool(RecordScopes scopes, IOptions<RecordOptions> options) : RecordTool("teacher.lesson_plans", AiRole.Teacher,
    "The teacher's own lesson plans and AI lesson drafts with their status and last update; can filter by status or title words.",
    new RecordParameter("status", "draft or ready (optional)"), new RecordParameter("search", "words of a lesson title or topic (optional)"), RecordPeriod.Parameter)
{
    public override IReadOnlyList<string> Columns => ["title", "kind", "detail", "status", "updated"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (c.Who.Role != AiRole.Teacher || c.SchoolId is not { } school) return NoAccess(c);
        var db = scopes.Db;
        var plans = await db.Set<LessonPlan>().AsNoTracking().Where(p => p.TeacherId == c.UserId && p.DeletedAt == null)
            .Select(p => new { p.Id, p.Title, p.Subject, p.GradeLevel, p.Status, p.UpdatedAt }).ToListAsync(ct);
        // Archived drafts are not active work; a database without the draft migration simply has no AI drafts to list.
        var drafts = !await Orbit.Web.Ai.TeacherStudio.TeacherStudioAccess.SchemaReadyAsync(db, ct) ? [] : await db.Set<TeacherAiDraft>().AsNoTracking().Where(d => d.TeacherUserId == c.UserId && d.SchoolId == school && d.ArchivedAt == null)
            .Select(d => new { d.Id, d.Topic, d.Workflow, d.UpdatedAt }).ToListAsync(ct);
        var rows = plans.Select(p => (Title: p.Title, Kind: c.T("خطة درس", "Lesson plan"), Detail: $"{p.Subject} {p.GradeLevel}".Trim(),
                    Status: p.Status == "Ready" ? c.T("جاهزة", "Ready") : c.T("مسودة", "Draft"), Code: p.Status, p.UpdatedAt, Href: $"/lesson-planner/{p.Id}"))
            .Concat(drafts.Select(d => (Title: d.Topic, Kind: d.Workflow == "Prepare" ? c.T("تحضير بالذكاء الاصطناعي", "AI preparation") : c.T("درس بالذكاء الاصطناعي", "AI lesson"),
                    Detail: "", Status: c.T("مسودة", "Draft"), Code: "Draft", d.UpdatedAt, Href: $"/teacher/ai-studio/{d.Id}")))
            .OrderByDescending(r => r.UpdatedAt).ToList();
        if (a["status"] is { } status)
        {
            var key = RecordArgs.Key(status);
            var wantReady = key.Contains("ready") || key.Contains(RecordArgs.Key("جاهز"));
            var wantDraft = key.Contains("draft") || key.Contains(RecordArgs.Key("مسود"));
            if (wantReady == wantDraft) return RecordArgs.AskChoice(c, "حالة الدرس", "lesson status", [c.T("مسودة", "Draft"), c.T("جاهز", "Ready")], status);
            rows = rows.Where(r => r.Code == (wantReady ? "Ready" : "Draft")).ToList();
        }
        var (period, askPeriod) = RecordPeriod.Read(c, a);
        if (askPeriod is not null) return askPeriod;
        if (period is not null) rows = rows.Where(r => period.Holds(r.UpdatedAt)).ToList();
        if (a["search"] is { } search) rows = rows.Where(r => RecordTable.Contains(r.Title + r.Detail, search)).ToList();
        var (page, total, number) = RecordArgs.Page(rows, a, options.Value.PageSize);
        return RecordOutcome.Ok(new RecordResult(Name, "خطط دروسي", "My lesson plans",
            [new("title", "العنوان", "Title"), new("kind", "النوع", "Type", RecordValueKind.Status), new("detail", "المادة والصف", "Subject and grade"),
             new("status", "الحالة", "Status", RecordValueKind.Status), new("updated", "آخر تحديث", "Updated", RecordValueKind.Date)],
            page.Select(r => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>
            {
                ["title"] = r.Title, ["kind"] = r.Kind, ["detail"] = r.Detail.Length > 0 ? r.Detail : "-", ["status"] = r.Status, ["updated"] = RecordScopes.LocalDate(r.UpdatedAt)
            }).ToList(),
            [new("plans", "عدد الخطط", "Plans", RecordArgs.Number(total))], total, number, options.Value.PageSize,
            [new ChatLink(c.T("مخطط الدروس", "Lesson planner"), "/lesson-planner"), .. page.Take(3).Select(r => new ChatLink(r.Title, r.Href))],
            period is null ? null : "آخر تحديث " + period.Text, period is null ? null : "Updated " + period.Text));
    }
}

public sealed class TeacherAssignmentsTool(RecordScopes scopes, IOptions<RecordOptions> options) : RecordTool("teacher.assignments", AiRole.Teacher,
    "Assignments in the teacher's own class channels with due date, status, submissions, submissions to review and released results.",
    new RecordParameter("status", "draft, published or closed (optional)"), new RecordParameter("search", "words of an assignment title (optional)"), RecordPeriod.Parameter)
{
    public override IReadOnlyList<string> Columns => ["title", "status", "due", "submitted", "to_review", "released"];

    private static readonly (string Code, string Ar, string En)[] Statuses = [("Draft", "مسودة", "Draft"), ("Published", "منشور", "Published"), ("Closed", "مغلق", "Closed")];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if ((await scopes.TeacherAsync(c, ct)).Count == 0 || c.SchoolId is not { } school) return NothingTaught(c);
        var (status, ask) = AdminLabels.Pick(c, Statuses, a["status"], "حالة الواجب", "assignment status");
        if (ask is not null) return ask;
        var db = scopes.Db;
        var channels = scopes.Channels.TeacherChannels(c.UserId);
        var rows = await db.Set<EducationalAssignment>().AsNoTracking()
            .Where(x => x.SchoolId == school && channels.Contains(x.ChannelId) && (status == null || x.Status == status))
            .Select(x => new
            {
                x.Id, x.ChannelId, x.Title, x.Status, x.DueAt,
                Submitted = db.Set<AssignmentSubmission>().Count(s => s.AssignmentId == x.Id),
                Released = db.Set<AssignmentSubmission>().Count(s => s.AssignmentId == x.Id && db.Set<AssignmentEvaluation>().Any(e => e.SubmissionId == s.Id && e.State == "Published")),
            }).OrderByDescending(x => x.DueAt).ToListAsync(ct);
        var (period, askPeriod) = RecordPeriod.Read(c, a);
        if (askPeriod is not null) return askPeriod;
        var list = rows.Where(x => (period is null || period.Holds(x.DueAt)) && (a["search"] is not { } search || RecordTable.Contains(x.Title, search))).ToList();
        var (page, total, number) = RecordArgs.Page(list, a, options.Value.PageSize);
        return RecordOutcome.Ok(new RecordResult(Name, "واجباتي", "My assignments",
            [new("title", "الواجب", "Assignment"), new("status", "الحالة", "Status", RecordValueKind.Status), new("due", "موعد التسليم", "Due", RecordValueKind.Date),
             new("submitted", "التسليمات", "Submitted", RecordValueKind.Number), new("to_review", "بانتظار التقييم", "To review", RecordValueKind.Number),
             new("released", "النتائج المعلنة", "Results released", RecordValueKind.Number)],
            page.Select(x => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>
            {
                ["title"] = x.Title, ["status"] = AdminLabels.Show(Statuses, x.Status, c.Arabic), ["due"] = RecordScopes.LocalDate(x.DueAt),
                ["submitted"] = RecordArgs.Number(x.Submitted), ["to_review"] = RecordArgs.Number(x.Submitted - x.Released), ["released"] = RecordArgs.Number(x.Released)
            }).ToList(),
            [new("assignments", "عدد الواجبات", "Assignments", RecordArgs.Number(total)),
             // The reports count published work only. With the split, the two numbers explain each other.
             .. status is null ? Statuses.Select(s => new RecordFact(s.Code.ToLowerInvariant(), "منها " + s.Ar, s.En, RecordArgs.Number(list.Count(x => x.Status == s.Code)))) : [],
             new("to_review", "تسليمات بانتظار التقييم", "Submissions to review", RecordArgs.Number(list.Sum(x => x.Submitted - x.Released)))],
            total, number, options.Value.PageSize,
            page.Take(3).Select(x => new ChatLink(x.Title, $"/school-channels/{x.ChannelId}/assignments/{x.Id}")).ToList(),
            period is null ? null : "موعد التسليم " + period.Text, period is null ? null : "Due " + period.Text));
    }
}

public sealed class TeacherRosterTool(RecordScopes scopes, IOptions<RecordOptions> options) : RecordTool("teacher.roster", AiRole.Teacher,
    "The students in the teacher's own classes, optionally for one class.",
    new RecordParameter("section", "class/section or subject as the user wrote it (optional)"))
{
    public override IReadOnlyList<string> Columns => ["name", "class"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        var mine = await scopes.TeacherAsync(c, ct);
        if (mine.Count == 0 || c.SchoolId is not { } school) return NothingTaught(c);
        var (picked, ask) = TeacherChoices.Classes(c, a["section"], mine);
        if (ask is not null) return ask;
        var students = await scopes.PlacedStudentsAsync(school, picked.Select(x => x.SectionId).Distinct().ToList(), c.UtcNow, ct);
        var (page, total, number) = RecordArgs.Page(students, a, options.Value.PageSize);
        return RecordOutcome.Ok(new RecordResult(Name, "طلبة صفوفي", "Students in my classes",
            [new("name", "الطالب", "Student", RecordValueKind.Person), new("class", "الشعبة", "Class")],
            page.Select(s => (IReadOnlyDictionary<string, string>)new Dictionary<string, string> { ["name"] = s.Name, ["class"] = s.Class }).ToList(),
            [new("students", "عدد الطلبة", "Students", RecordArgs.Number(total))], total, number, options.Value.PageSize,
            [new ChatLink(c.T("المتابعة الأكاديمية", "Academic monitoring"), $"/schools/{school}/academic-monitoring")]));
    }
}

public sealed class TeacherStudentProgressTool(RecordScopes scopes) : RecordTool("teacher.student_progress", AiRole.Teacher,
    "Progress of one student in the teacher's own classes: released assignment results, published exam marks and attendance in the teacher's subjects.",
    new RecordParameter("student", "the student's name as the user wrote it"),
    RecordPeriod.Parameter)
{
    public override IReadOnlyList<string> Columns => ["kind", "subject", "title", "result", "date"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        var mine = await scopes.TeacherAsync(c, ct);
        if (mine.Count == 0 || c.SchoolId is not { } school) return NothingTaught(c);
        var students = await scopes.PlacedStudentsAsync(school, mine.Select(x => x.SectionId).Distinct().ToList(), c.UtcNow, ct);
        var (student, ask) = SchoolChoices.Student(c, a["student"], students, required: true);
        if (student is null) return ask!;
        var teaching = mine.Where(x => x.SectionId == student.SectionId).ToList();   // the teacher's subjects in this student's class
        var channels = await scopes.Channels.TeacherChannels(c.UserId).ToListAsync(ct);
        var released = (await RecordQueries.ReleasedAssignmentsAsync(scopes.Db, school, student.StudentId, ct)).Where(x => channels.Contains(x.ChannelId)).ToList();
        var marks = (await RecordQueries.PublishedMarksAsync(scopes.Db, school, student.EnrollmentId, ct)).Where(x => teaching.Any(t => t.Id == x.TeachingAssignmentId)).ToList();
        var (period, askPeriod) = RecordPeriod.Read(c, a);
        if (askPeriod is not null) return askPeriod;
        if (period is not null)
        {
            marks = marks.Where(m => m.PublishedAt is { } at && period.Holds(at)).ToList();
            released = released.Where(r => period.Holds(r.ReleasedAt)).ToList();
        }
        var today = RecordPeriod.LocalDay(c.UtcNow);
        var (from, to) = period is null ? (today.AddDays(-365), today) : (period.From, period.To);
        var attendance = (await RecordQueries.AttendanceAsync(scopes.Db, school, teaching[0].AcademicYearId, from, to, ct))
            .Where(r => r.EnrollmentId == student.EnrollmentId && teaching.Any(t => t.SectionId == r.SectionId && (r.SubjectId == null || r.SubjectId == t.SubjectId))).ToList();
        var rows = marks.Select(x => (Kind: c.T("اختبار", "Exam"), x.Subject, x.Title, Result: x.State == "Recorded" ? RecordQueries.Result(x.Score, x.MaximumScore) : RecordQueries.MarkState(x.State, c.Arabic),
                Date: x.PublishedAt is { } p ? RecordScopes.LocalDate(p) : "-"))
            .Concat(released.Select(x => (Kind: c.T("واجب", "Assignment"), x.Subject, x.Title, Result: RecordQueries.Result(x.Score, x.MaximumScore), Date: RecordScopes.LocalDate(x.ReleasedAt))))
            .ToList();
        return RecordOutcome.Ok(new RecordResult(Name, "تقدم الطالب: " + student.Name, "Student progress: " + student.Name,
            [new("kind", "النوع", "Type", RecordValueKind.Status), new("subject", "المادة", "Subject"), new("title", "العنوان", "Title"),
             new("result", "النتيجة", "Result", RecordValueKind.Number), new("date", "تاريخ الإعلان", "Released", RecordValueKind.Date)],
            rows.Select(r => (IReadOnlyDictionary<string, string>)new Dictionary<string, string> { ["kind"] = r.Kind, ["subject"] = r.Subject, ["title"] = r.Title, ["result"] = r.Result, ["date"] = r.Date }).ToList(),
            [
                new("student", "الطالب", "Student", student.Name, RecordValueKind.Person), new("class", "الشعبة", "Class", student.Class, RecordValueKind.Text),
                new("present", "حضور في موادي", "Present in my subjects", RecordArgs.Number(attendance.Count(r => r.Classification == "Present"))),
                new("absent", "غياب في موادي", "Absent in my subjects", RecordArgs.Number(attendance.Count(r => r.Classification == "Absent"))),
                new("late", "تأخر في موادي", "Late in my subjects", RecordArgs.Number(attendance.Count(r => r.Classification == "Late"))),
                new("period", "فترة الحضور", "Attendance period", $"{RecordArgs.Date(from)} – {RecordArgs.Date(to)}", RecordValueKind.Date)
            ],
            rows.Count, 1, Math.Max(1, rows.Count), [new ChatLink(c.T("المتابعة الأكاديمية", "Academic monitoring"), $"/schools/{school}/academic-monitoring")]));
    }
}

/// <summary>
/// Who an assignment is addressed to and who has not submitted: the students placed in a section the assignment targets (the same
/// rule that makes it visible to a student, never channel membership), each with submitted / late / not submitted / result released.
/// Only the teacher's own class channels and published or closed assignments; names and states only, never submission text.
/// </summary>
public sealed class TeacherAssignmentRosterTool(RecordScopes scopes, IOptions<RecordOptions> options) : RecordTool("teacher.assignment_roster", AiRole.Teacher,
    "For one of the teacher's own assignments: every student it is addressed to, who submitted, who submitted late, and who has not submitted.",
    new RecordParameter("assignment", "words of the assignment title as the user wrote them"),
    new RecordParameter("state", "missing, submitted or all (optional, default all)"))
{
    public override IReadOnlyList<string> Columns => ["name", "state"];

    private static readonly (string Code, string Ar, string En)[] States =
        [("missing", "لم يسلّم", "Not submitted"), ("submitted", "سلّم", "Submitted"), ("all", "الكل", "All")];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if ((await scopes.TeacherAsync(c, ct)).Count == 0 || c.SchoolId is not { } school) return NothingTaught(c);
        var (state, askState) = AdminLabels.Pick(c, States, a["state"], "الحالة", "state");
        if (askState is not null) return askState;
        var db = scopes.Db;
        var channels = scopes.Channels.TeacherChannels(c.UserId);
        var mine = await db.Set<EducationalAssignment>().AsNoTracking()
            .Where(x => x.SchoolId == school && channels.Contains(x.ChannelId) && x.Status != "Draft")
            .OrderByDescending(x => x.DueAt).Select(x => new { x.Id, x.ChannelId, x.Title, x.DueAt }).ToListAsync(ct);
        var matches = a["assignment"] is { } words ? mine.Where(x => RecordTable.Contains(x.Title, words)).ToList() : mine;
        if (matches.Count != 1) return RecordArgs.AskChoice(c, "الواجب", "assignment", (matches.Count == 0 ? mine : matches).Select(x => x.Title), matches.Count == 0 ? a["assignment"] : null);
        var assignment = matches[0];
        var targets = await db.Set<AssignmentSection>().AsNoTracking()
            .Where(t => t.AssignmentId == assignment.Id && t.ChannelId == assignment.ChannelId).Select(t => t.SectionId).ToListAsync(ct);
        var audience = (await scopes.Channels.StudentChannelSections(null, c.UtcNow, assignment.ChannelId).ToListAsync(ct))
            .Where(r => targets.Contains(r.SectionId)).Select(r => r.UserId).Distinct().ToList();
        var students = await (from student in db.Set<StudentRecord>().AsNoTracking()
                              join account in db.Users.AsNoTracking() on student.UserId equals account.Id
                              where audience.Contains(account.Id)
                              select new { student.Id, Name = account.DisplayName ?? student.FullName }).ToListAsync(ct);
        var submissions = await db.Set<AssignmentSubmission>().AsNoTracking().Where(s => s.AssignmentId == assignment.Id)
            .Select(s => new { s.StudentId, s.Late, Released = db.Set<AssignmentEvaluation>().Any(e => e.SubmissionId == s.Id && e.State == "Published") })
            .ToListAsync(ct);
        var rows = students.Select(s =>
        {
            var sub = submissions.FirstOrDefault(x => x.StudentId == s.Id);
            var code = sub is null ? "missing" : sub.Released ? "released" : sub.Late ? "late" : "submitted";
            return (s.Name, Code: code);
        }).Where(r => state is null or "all" || (state == "missing") == (r.Code == "missing"))
          .OrderBy(r => r.Code == "missing" ? 0 : 1).ThenBy(r => r.Name, StringComparer.Ordinal).ToList();
        var missing = students.Count(s => submissions.All(x => x.StudentId != s.Id));
        var (page, total, number) = RecordArgs.Page(rows, a, options.Value.PageSize);
        string Show(string code) => code switch
        {
            "missing" => c.T("لم يسلّم", "Not submitted"), "late" => c.T("سلّم متأخرًا", "Submitted late"),
            "released" => c.T("سلّم · النتيجة معلنة", "Submitted · result released"), _ => c.T("سلّم", "Submitted")
        };
        return RecordOutcome.Ok(new RecordResult(Name, "قائمة تسليم الواجب", "Assignment roster",
            [new("name", "الطالب", "Student", RecordValueKind.Person), new("state", "الحالة", "State", RecordValueKind.Status)],
            page.Select(r => (IReadOnlyDictionary<string, string>)new Dictionary<string, string> { ["name"] = r.Name, ["state"] = Show(r.Code) }).ToList(),
            [new("assignment", "الواجب", "Assignment", assignment.Title, RecordValueKind.Text), new("addressed", "الموجّه إليهم", "Addressed to", RecordArgs.Number(students.Count)),
             new("submitted", "سلّموا", "Submitted", RecordArgs.Number(students.Count - missing)), new("missing", "لم يسلّموا", "Not submitted", RecordArgs.Number(missing))],
            total, number, options.Value.PageSize,
            [new ChatLink(assignment.Title, $"/school-channels/{assignment.ChannelId}/assignments/{assignment.Id}/submissions?filter=missing")]));
    }
}
