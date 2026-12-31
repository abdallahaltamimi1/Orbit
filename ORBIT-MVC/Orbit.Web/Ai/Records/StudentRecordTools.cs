using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Data;
using Orbit.Web.Routing;

namespace Orbit.Web.Ai.Records;

/// <summary>
/// Student tools: the student's OWN records only. The scope is the student's current enrollment and single current placement in the
/// active year of their school (re-read on every call). Results are released ones only; drafts, answer keys and other students are never read.
/// </summary>
public sealed class StudentScheduleTool(RecordScopes scopes) : RecordTool("student.schedule", AiRole.Student,
    "The student's own published weekly class timetable, optionally for one day.",
    new RecordParameter("day", "a weekday name or today/tomorrow, as the question says it, e.g. Sunday or الأحد (optional)"))
{
    public override IReadOnlyList<string> Columns => ["day", "period", "subject", "teacher"];

    private sealed record Cell(int DayNumber, int PeriodNumber, string SubjectName, string TeacherName);

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (await scopes.StudentAsync(c, ct) is not { } me) return NotPlaced(c);
        int? wanted = null;
        var cells = await scopes.Db.Database.SqlQuery<Cell>($"""
            SELECT CAST(cell.DayNumber AS int) AS DayNumber, CAST(cell.PeriodNumber AS int) AS PeriodNumber, cell.SubjectName, cell.TeacherName
            FROM dbo.TimetableRevisions revision
            JOIN dbo.TimetableCells cell ON cell.RevisionId = revision.Id AND cell.SchoolId = revision.SchoolId AND cell.SectionId = revision.SectionId
            WHERE revision.SchoolId = {me.SchoolId} AND revision.AcademicYearId = {me.YearId} AND revision.SectionId = {me.SectionId}
              AND revision.Published = 1 AND revision.[Current] = 1
            ORDER BY cell.DayNumber, cell.PeriodNumber
            """).ToListAsync(ct);
        if (a["day"] is { } day)
        {
            if (RecordScopes.DayNumber(day, c.UtcNow) is not { } found) return RecordArgs.AskChoice(c, "اليوم", "day", Enumerable.Range(0, 5).Select(d => RecordScopes.Day(d, c.Arabic)), day);
            wanted = found;
            cells = cells.Where(x => x.DayNumber == found).ToList();
        }
        return RecordOutcome.Ok(new RecordResult(Name, "جدولي الأسبوعي", "My weekly timetable",
            [new("day", "اليوم", "Day"), new("period", "الحصة", "Period", RecordValueKind.Number), new("subject", "المادة", "Subject"), new("teacher", "المعلم", "Teacher", RecordValueKind.Person)],
            cells.Select(x => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>
            {
                ["day"] = RecordScopes.Day(x.DayNumber, c.Arabic), ["period"] = RecordArgs.Number(x.PeriodNumber), ["subject"] = x.SubjectName, ["teacher"] = x.TeacherName
            }).ToList(),
            [new("class", "شعبتي", "My class", $"{me.Grade} {me.Section}", RecordValueKind.Text), new("periods", "عدد الحصص", "Periods", RecordArgs.Number(cells.Count))],
            cells.Count, 1, Math.Max(1, cells.Count), [new ChatLink(c.T("جدولي", "My timetable"), AppRoutes.StudentTimetable)],
            wanted is { } ar ? "اليوم: " + RecordScopes.Day(ar, true) : null, wanted is { } en ? "Day: " + RecordScopes.Day(en, false) : null));
    }
}

public sealed class StudentSubjectsTool(RecordScopes scopes) : RecordTool("student.subjects", AiRole.Student,
    "The subjects the student studies this year in their class, with each subject's teacher.")
{
    public override IReadOnlyList<string> Columns => ["subject", "teacher"];

    private sealed record Row(string Subject, string Teacher);

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (await scopes.StudentAsync(c, ct) is not { } me) return NotPlaced(c);
        var rows = await scopes.Db.Database.SqlQuery<Row>($"""
            SELECT subject.Name AS Subject, t.FullName AS Teacher
            FROM dbo.TeachingAssignments x
            JOIN dbo.SchoolSubjects subject ON subject.Id = x.SubjectId AND subject.SchoolId = x.SchoolId AND subject.Status = 'Active'
            JOIN dbo.SchoolTeachers r ON r.Id = x.SchoolTeacherId AND r.SchoolId = x.SchoolId AND r.Status = 'Active'
            JOIN dbo.Teachers t ON t.Id = r.TeacherId
            WHERE x.SchoolId = {me.SchoolId} AND x.AcademicYearId = {me.YearId} AND x.SectionId = {me.SectionId} AND x.Status = 'Active'
            ORDER BY subject.Name
            """).ToListAsync(ct);
        return RecordOutcome.Ok(new RecordResult(Name, "موادي", "My subjects",
            [new("subject", "المادة", "Subject"), new("teacher", "المعلم", "Teacher", RecordValueKind.Person)],
            rows.Select(r => (IReadOnlyDictionary<string, string>)new Dictionary<string, string> { ["subject"] = r.Subject, ["teacher"] = r.Teacher }).ToList(),
            [new("class", "شعبتي", "My class", $"{me.Grade} {me.Section}", RecordValueKind.Text), new("subjects", "عدد المواد", "Subjects", RecordArgs.Number(rows.Count))],
            rows.Count, 1, Math.Max(1, rows.Count), [new ChatLink(c.T("جدولي", "My timetable"), AppRoutes.StudentTimetable)]));
    }
}

public sealed class StudentAssignmentsTool(RecordScopes scopes, IOptions<RecordOptions> options) : RecordTool("student.assignments", AiRole.Student,
    "The student's own assignments: due dates, whether each was submitted (or late) and the released result.",
    new RecordParameter("status", "pending, overdue, submitted, late or graded (optional)"), new RecordParameter("search", "words of an assignment title or a subject (optional)"), RecordPeriod.Parameter)
{
    public override IReadOnlyList<string> Columns => ["title", "subject", "due", "status", "result"];


    private static readonly (string Code, string Ar, string En, string[] Words)[] States =
    [
        ("overdue", "لم تُسلَّم وفات موعدها", "Not submitted and past the due date", ["overdue", "past due", "فات", "متأخر علي", "فاتني"]),
        ("late", "سُلّمت بعد موعدها", "Submitted late", ["late", "متأخر", "بعد الموعد"]),
        ("pending", "لم تُسلَّم بعد", "Not submitted yet", ["pend", "due", "missing", "not submitted", "open", "مطلوب", "متبقي", "ضايل", "باقي", "لم يسلم", "لم تسلم", "لم اسلم", "ما سلم", "غير مسل"]),
        ("graded", "المصححة", "Graded", ["grad", "result", "correct", "علام", "نتيج", "مصحح", "تصحيح"]),
        ("submitted", "المسلّمة بانتظار التصحيح", "Submitted, not yet graded", ["submit", "سلمت", "مسلم", "تسليم"])
    ];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (await scopes.StudentAsync(c, ct) is not { } me) return NotPlaced(c);
        var db = scopes.Db;
        var channels = scopes.Channels.StudentChannels(c.UserId, c.UtcNow);
        var assignments = await db.Set<EducationalAssignment>().AsNoTracking()
            .Where(x => x.SchoolId == me.SchoolId && x.Status != "Draft" && channels.Contains(x.ChannelId)
                        && db.Set<AssignmentSection>().Any(s => s.AssignmentId == x.Id && s.SectionId == me.SectionId && s.ChannelId == x.ChannelId))
            .Select(x => new
            {
                x.Id, x.ChannelId, x.Title, x.DueAt, x.MaximumScore, Subject = db.Set<SchoolSubject>().Where(s => s.Id == x.SubjectId).Select(s => s.Name).FirstOrDefault(),
                Submission = db.Set<AssignmentSubmission>().Where(s => s.AssignmentId == x.Id && s.StudentId == me.StudentId).Select(s => new { s.SubmittedAt, s.Late }).FirstOrDefault()
            }).OrderByDescending(x => x.DueAt).ToListAsync(ct);
        var released = (await RecordQueries.ReleasedAssignmentsAsync(db, me.SchoolId, me.StudentId, ct)).ToDictionary(r => r.AssignmentId);
        var rows = assignments.Select(x => (x.Id, x.ChannelId, x.Title, Subject: x.Subject ?? "-", x.DueAt, Due: RecordScopes.LocalDate(x.DueAt), Overdue: x.Submission is null && x.DueAt < c.UtcNow,
                State: released.ContainsKey(x.Id) ? "graded" : x.Submission is null ? "pending" : "submitted", Late: x.Submission?.Late ?? false,
                Result: released.TryGetValue(x.Id, out var r) ? RecordQueries.Result(r.Score, r.MaximumScore) : "-")).ToList();
        var all = rows;   // the figures count every assignment, whatever filter the question asked for
        string? filterAr = null, filterEn = null;
        if (a["status"] is { } status)
        {
            var key = RecordArgs.Key(status);
            var want = States.FirstOrDefault(s => s.Code == key);
            if (want.Code is null) want = States.FirstOrDefault(s => s.Words.Any(w => key.Contains(RecordArgs.Key(w), StringComparison.Ordinal)));
            if (want.Code is null && key != "all") return RecordArgs.AskChoice(c, "حالة الواجب", "assignment status", States.Select(s => c.T(s.Ar, s.En)), status);
            if (want.Code is { } code)
            {
                rows = rows.Where(r => code switch { "overdue" => r.Overdue, "late" => r.Late, _ => r.State == code }).ToList();
                (filterAr, filterEn) = ($"المعروض: {want.Ar} فقط", $"Showing: {want.En.ToLowerInvariant()} only");
            }
        }
        var (period, askPeriod) = RecordPeriod.Read(c, a);
        if (askPeriod is not null) return askPeriod;
        if (period is not null)
        {
            rows = rows.Where(r => period.Holds(r.DueAt)).ToList();
            (filterAr, filterEn) = (string.Join(" · ", new[] { filterAr, "موعد التسليم " + period.Text }.OfType<string>()), string.Join(" · ", new[] { filterEn, "Due " + period.Text }.OfType<string>()));
        }
        if (a["search"] is { } search) rows = rows.Where(r => RecordTable.Contains(r.Title + " " + r.Subject, search)).ToList();
        string Show(string state, bool late, bool overdue) => state switch
        {
            "graded" => c.T("صُحّح وأُعلنت النتيجة", "Graded"),
            "submitted" => late ? c.T("سُلّم متأخرًا", "Submitted late") : c.T("سُلّم", "Submitted"),
            _ => overdue ? c.T("لم يُسلّم وفات الموعد", "Not submitted, past due") : c.T("لم يُسلّم بعد", "Not submitted")
        };
        var (page, total, number) = RecordArgs.Page(rows, a, options.Value.PageSize);
        return RecordOutcome.Ok(new RecordResult(Name, "واجباتي", "My assignments",
            [new("title", "الواجب", "Assignment"), new("subject", "المادة", "Subject"), new("due", "موعد التسليم", "Due", RecordValueKind.Date), new("status", "الحالة", "Status", RecordValueKind.Status),
             new("result", "النتيجة", "Result", RecordValueKind.Number)],
            page.Select(r => (IReadOnlyDictionary<string, string>)new Dictionary<string, string> { ["title"] = r.Title, ["subject"] = r.Subject, ["due"] = r.Due, ["status"] = Show(r.State, r.Late, r.Overdue), ["result"] = r.Result }).ToList(),
            [new("assignments", "كل واجباتي", "All my assignments", RecordArgs.Number(all.Count)),
             new("pending", "لم تُسلّم بعد", "Not submitted yet", RecordArgs.Number(all.Count(r => r.State == "pending"))),
             new("overdue", "فات موعدها", "Past due", RecordArgs.Number(all.Count(r => r.Overdue))),
             new("graded", "مصححة", "Graded", RecordArgs.Number(all.Count(r => r.State == "graded")))],
            total, number, options.Value.PageSize,
            page.Take(3).Select(r => new ChatLink(r.Title, $"/school-channels/{r.ChannelId}/assignments/{r.Id}")).ToList(), filterAr, filterEn));
    }
}

public sealed class StudentMaterialsTool(RecordScopes scopes, IOptions<RecordOptions> options) : RecordTool("student.materials", AiRole.Student,
    "Learning materials shared with the student's classes: lesson plans shared by teachers and lesson posts in class channels.",
    new RecordParameter("search", "words of a title (optional)"), RecordPeriod.Parameter)
{
    public override IReadOnlyList<string> Columns => ["title", "kind", "channel", "date"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (await scopes.StudentAsync(c, ct) is not { } me) return NotPlaced(c);
        var db = scopes.Db;
        var channels = await scopes.Channels.StudentChannels(c.UserId, c.UtcNow).ToListAsync(ct);
        var active = await db.Set<EducationalChannel>().AsNoTracking().Where(x => channels.Contains(x.Id) && x.Status == "Active" && x.Kind == "School")
            .Select(x => new { x.Id, x.NameEn, x.NameAr }).ToListAsync(ct);
        var ids = active.Select(x => x.Id).ToList();
        string Channel(Guid id) => active.First(x => x.Id == id) is var ch && c.Arabic && !string.IsNullOrWhiteSpace(ch.NameAr) ? ch.NameAr! : active.First(x => x.Id == id).NameEn;
        var plans = await (from share in db.Set<LessonPlanShare>().AsNoTracking()
                           join plan in db.Set<LessonPlan>().AsNoTracking() on share.LessonPlanId equals plan.Id
                           where ids.Contains(share.ChannelId) && share.RevokedAt == null && plan.Status == "Ready" && plan.DeletedAt == null
                           select new { share.Id, share.ChannelId, plan.Title, share.SharedAt }).ToListAsync(ct);
        var posts = await db.Set<ChannelPost>().AsNoTracking().Where(p => ids.Contains(p.ChannelId) && p.Kind == "Lesson" && p.DeletedAt == null && !p.IsHidden)
            .Select(p => new { p.Id, p.ChannelId, p.Title, p.CreatedAt }).ToListAsync(ct);
        var rows = plans.Select(p => (Title: p.Title, Kind: c.T("خطة درس", "Lesson plan"), Channel: Channel(p.ChannelId), Date: p.SharedAt, Href: $"/lesson-planner/shared/{p.Id}"))
            .Concat(posts.Select(p => (Title: p.Title, Kind: c.T("درس في القناة", "Channel lesson"), Channel: Channel(p.ChannelId), Date: p.CreatedAt, Href: $"/channel-workspace/{p.ChannelId}")))
            .OrderByDescending(r => r.Date).ToList();
        var (period, askPeriod) = RecordPeriod.Read(c, a);
        if (askPeriod is not null) return askPeriod;
        if (period is not null) rows = rows.Where(r => period.Holds(r.Date)).ToList();
        if (a["search"] is { } search) rows = rows.Where(r => RecordTable.Contains(r.Title + r.Channel, search)).ToList();
        var (page, total, number) = RecordArgs.Page(rows, a, options.Value.PageSize);
        return RecordOutcome.Ok(new RecordResult(Name, "موادي التعليمية", "My learning materials",
            [new("title", "العنوان", "Title"), new("kind", "النوع", "Type", RecordValueKind.Status), new("channel", "القناة", "Channel"), new("date", "التاريخ", "Date", RecordValueKind.Date)],
            page.Select(r => (IReadOnlyDictionary<string, string>)new Dictionary<string, string> { ["title"] = r.Title, ["kind"] = r.Kind, ["channel"] = r.Channel, ["date"] = RecordScopes.LocalDate(r.Date) }).ToList(),
            [new("materials", "عدد المواد", "Materials", RecordArgs.Number(total))], total, number, options.Value.PageSize,
            page.Take(3).Select(r => new ChatLink(r.Title, r.Href)).ToList(), period is null ? null : "الفترة " + period.Text, period is null ? null : "Period " + period.Text));
    }
}

public sealed class StudentProgressTool(RecordScopes scopes) : RecordTool("student.progress", AiRole.Student,
    "The student's own educational progress: published exam marks, released assignment results, attendance totals and completed AI learning sessions.",
    new RecordParameter("subject", "one subject (optional)"), new RecordParameter("kind", "exam or assignment (optional)"), RecordPeriod.Parameter)
{
    public override IReadOnlyList<string> Columns => ["kind", "subject", "title", "result", "date"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (await scopes.StudentAsync(c, ct) is not { } me) return NotPlaced(c);
        var db = scopes.Db;
        var marks = await RecordQueries.PublishedMarksAsync(db, me.SchoolId, me.EnrollmentId, ct);
        var released = await RecordQueries.ReleasedAssignmentsAsync(db, me.SchoolId, me.StudentId, ct);
        if (a["subject"] is { } subject)
        {
            bool Same(string name) => RecordTable.Contains(name, subject);
            var known = marks.Select(m => m.Subject).Concat(released.Select(r => r.Subject)).Distinct().ToList();
            if (known.Count > 0 && !known.Any(Same)) return RecordArgs.AskChoice(c, "المادة", "subject", known, subject);
            marks = marks.Where(m => Same(m.Subject)).ToList();
            released = released.Where(r => Same(r.Subject)).ToList();
        }
        if (a["kind"] is { } kind)
        {
            var exams = RecordArgs.Key(kind) is var k && (k.Contains("exam") || k.Contains(RecordArgs.Key("اختبار")) || k.Contains(RecordArgs.Key("امتحان")));
            if (!exams && !k.Contains("assign") && !k.Contains(RecordArgs.Key("واجب"))) return RecordArgs.AskChoice(c, "النوع", "type", [c.T("اختبار", "Exam"), c.T("واجب", "Assignment")], kind);
            if (exams) released = []; else marks = [];
        }
        var (period, askPeriod) = RecordPeriod.Read(c, a);
        if (askPeriod is not null) return askPeriod;
        if (period is not null)
        {
            marks = marks.Where(m => m.PublishedAt is { } at && period.Holds(at)).ToList();
            released = released.Where(r => period.Holds(r.ReleasedAt)).ToList();
        }
        var today = RecordPeriod.LocalDay(c.UtcNow);
        var (from, to) = period is null ? (today.AddDays(-365), today) : (period.From, period.To);
        var attendance = (await RecordQueries.AttendanceAsync(db, me.SchoolId, me.YearId, from, to, ct)).Where(r => r.EnrollmentId == me.EnrollmentId).ToList();
        var sessions = await db.Set<AiLearningSession>().AsNoTracking().CountAsync(s => s.StudentUserId == c.UserId && s.SchoolId == me.SchoolId && s.CompletedAt != null, ct);
        var recorded = marks.Where(m => m.State == "Recorded" && m.Score is not null && m.MaximumScore > 0).ToList();
        var rows = marks.Select(x => (Kind: c.T("اختبار", "Exam"), x.Subject, x.Title, Result: x.State == "Recorded" ? RecordQueries.Result(x.Score, x.MaximumScore) : RecordQueries.MarkState(x.State, c.Arabic),
                Date: x.PublishedAt is { } p ? RecordScopes.LocalDate(p) : "-"))
            .Concat(released.Select(x => (Kind: c.T("واجب", "Assignment"), x.Subject, x.Title, Result: RecordQueries.Result(x.Score, x.MaximumScore), Date: RecordScopes.LocalDate(x.ReleasedAt))))
            .ToList();
        var facts = new List<RecordFact>
        {
            new("exams", "اختبارات معلنة", "Published exams", RecordArgs.Number(marks.Count)),
            new("assignments", "واجبات معلنة النتيجة", "Graded assignments", RecordArgs.Number(released.Count)),
            new("present", "أيام الحضور", "Present", RecordArgs.Number(attendance.Count(r => r.Classification == "Present"))),
            new("absent", "أيام الغياب", "Absent", RecordArgs.Number(attendance.Count(r => r.Classification == "Absent"))),
            new("late", "مرات التأخر", "Late", RecordArgs.Number(attendance.Count(r => r.Classification == "Late"))),
            new("ai_sessions", "جلسات تعلم ذكي مكتملة", "Completed AI learning sessions", RecordArgs.Number(sessions))
        };
        if (released.Where(r => r.MaximumScore > 0).ToList() is { Count: > 0 } scored)
            facts.Insert(2, new("assignment_average", "متوسط نسب الواجبات", "Average assignment percentage", RecordArgs.Number(Math.Round(scored.Average(r => r.Score / r.MaximumScore * 100), 1)) + "%"));
        if (recorded.Count > 0)
            facts.Insert(1, new("exam_average", "متوسط نسب الاختبارات", "Average exam percentage",
                RecordArgs.Number(Math.Round(recorded.Average(m => m.Score!.Value / m.MaximumScore * 100), 1)) + "%"));
        return RecordOutcome.Ok(new RecordResult(Name, "تقدمي الدراسي", "My progress",
            [new("kind", "النوع", "Type", RecordValueKind.Status), new("subject", "المادة", "Subject"), new("title", "العنوان", "Title"),
             new("result", "النتيجة", "Result", RecordValueKind.Number), new("date", "تاريخ الإعلان", "Released", RecordValueKind.Date)],
            rows.Select(r => (IReadOnlyDictionary<string, string>)new Dictionary<string, string> { ["kind"] = r.Kind, ["subject"] = r.Subject, ["title"] = r.Title, ["result"] = r.Result, ["date"] = r.Date }).ToList(),
            facts, rows.Count, 1, Math.Max(1, rows.Count),
            [new ChatLink(c.T("نتائج الاختبارات", "Exam results"), "/student/exam-results"), new ChatLink(c.T("التعلم الذكي", "AI learning"), "/student/ai-learning")],
            period is null ? $"النتائج: كل المعلن. الحضور: {RecordArgs.Date(from)} – {RecordArgs.Date(to)}" : "الفترة " + period.Text, period is null ? $"Results: everything released. Attendance: {RecordArgs.Date(from)} – {RecordArgs.Date(to)}" : "Period " + period.Text));
    }
}

/// <summary>
/// Stage 4: the student's OWN saved personal lessons (AI learning sessions) with where to resume. Read-only; topic, kind, progress
/// and date only - never the lesson text, the tutor's answers or practice keys.
/// </summary>
public sealed class StudentLessonsTool(RecordScopes scopes, IOptions<RecordOptions> options) : RecordTool("student.lessons", AiRole.Student,
    "The student's own saved personal AI lessons with their progress and a link to continue each one.",
    new RecordParameter("search", "words of a lesson topic (optional)"))
{
    public override IReadOnlyList<string> Columns => ["title", "kind", "progress", "updated"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        // Personal lessons need no school enrolment (independent students have them too): the learner's own scope, not the school one.
        if (!await scopes.PersonalLearnerAsync(c, ct)) return NoAccess(c);
        var school = c.SchoolId;
        var sessions = await scopes.Db.Set<AiLearningSession>().AsNoTracking()
            .Where(s => s.StudentUserId == c.UserId && s.SchoolId == school)
            .OrderByDescending(s => s.LastActivityAt).Take(100).ToListAsync(ct);
        var rows = sessions.Select(s => (Session: s, Progress: Orbit.Web.Ai.StudentLearning.StudentAiLearningService.Progress(s))).ToList();
        if (a["search"] is { } search) rows = rows.Where(r => RecordTable.Contains(r.Session.Topic, search)).ToList();
        var (page, total, number) = RecordArgs.Page(rows, a, options.Value.PageSize);
        string Kind((AiLearningSession Session, Orbit.Web.Ai.StudentLearning.LessonProgress? Progress) r) =>
            r.Progress is null ? c.T("جلسة تعلّم", "Learning session")
            : r.Progress.Kind == Orbit.Web.Ai.StudentLearning.PersonalLesson.Structured ? c.T("درس كامل", "Complete lesson") : c.T("شرح بديل", "Fallback explanation");
        string Where((AiLearningSession Session, Orbit.Web.Ai.StudentLearning.LessonProgress? Progress) r) =>
            r.Session.CompletedAt is not null ? c.T("مكتمل", "Completed")
            : r.Progress is { } p ? c.T($"المشهد {p.Scene} من {p.Scenes}", $"Scene {p.Scene} of {p.Scenes}") : c.T("قيد التعلم", "In progress");
        return RecordOutcome.Ok(new RecordResult(Name, "دروسي", "My lessons",
            [new("title", "الموضوع", "Topic"), new("kind", "النوع", "Type", RecordValueKind.Status), new("progress", "التقدم", "Progress", RecordValueKind.Status),
             new("updated", "آخر نشاط", "Last activity", RecordValueKind.Date)],
            page.Select(r => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>
            {
                ["title"] = r.Session.Topic, ["kind"] = Kind(r), ["progress"] = Where(r), ["updated"] = RecordScopes.LocalDate(r.Session.LastActivityAt)
            }).ToList(),
            [new("lessons", "عدد الدروس", "Lessons", RecordArgs.Number(total)),
             new("completed", "المكتملة", "Completed", RecordArgs.Number(rows.Count(r => r.Session.CompletedAt is not null)))],
            total, number, options.Value.PageSize,
            page.Take(3).Select(r => new ChatLink(r.Session.Topic, $"/student/ai-learning/{r.Session.Id}")).ToList()));
    }
}
