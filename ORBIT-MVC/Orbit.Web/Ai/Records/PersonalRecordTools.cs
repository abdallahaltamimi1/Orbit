using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Data;
using Orbit.Web.Lab;
using Orbit.Web.Resources;
using Orbit.Web.Routing;

namespace Orbit.Web.Ai.Records;

/// <summary>The student's own points, level, badges and weekly challenges, calculated by the reader of the Achievements page.</summary>
public sealed class StudentAchievementsTool(RecordScopes scopes, StudentProgressReader reader, IStringLocalizer<WorkspaceResource> texts, IOptions<RecordOptions> options) : RecordTool("student.achievements", AiRole.Student,
    "The student's own achievements: points (XP), level, points to the next level, days in a row, badges and weekly challenges.", new RecordParameter("status", "earned or not earned yet (optional)"))
{
    public override IReadOnlyList<string> Columns => ["title", "kind", "progress", "status"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (!await scopes.PersonalLearnerAsync(c, ct)) return NoAccess(c);
        var (state, ask) = SharedTools.State(c, a["status"], ("open", "لم يكتمل بعد", "Not earned yet", ["not", "لم", "مش", "باقي", "ناقص", "remaining", "locked"]), ("earned", "مكتمل", "Earned", ["مكتسب", "حصلت", "completed", "done"]));
        if (ask is not null) return ask;
        using var language = new RecordLanguage(c);
        var progress = await reader.ReadAsync(c.UserId, new DateTimeOffset(DateTime.SpecifyKind(c.UtcNow, DateTimeKind.Utc)), ct);
        var rows = progress.Badges.Select(b => (Title: texts["Progress.Badge." + b.Key].Value, Kind: c.T("وسام", "Badge"), b.Shown, b.Target, Done: b.Earned))
            .Concat(progress.Challenges.Select(x => (Title: texts["Progress.Challenge." + x.Key, x.Target].Value, Kind: c.T("تحدي الأسبوع", "Weekly challenge"), x.Shown, x.Target, Done: x.Done)))
            .Where(r => state is null || r.Done == (state == "earned")).OrderByDescending(r => r.Done).ToList();
        var facts = new List<RecordFact>
        {
            new("points", "نقاطي", "My points", RecordArgs.Number(progress.Xp)), new("level", "مستواي", "My level", RecordArgs.Number(progress.Level)),
            new("badges", "الأوسمة المكتسبة", "Badges earned", $"{RecordArgs.Number(progress.EarnedBadges)} / {RecordArgs.Number(progress.Badges.Count)}"), new("streak", "أيام متتالية", "Days in a row", RecordArgs.Number(progress.Streak))
        };
        if (progress.NextLevel is { } next) facts.Insert(2, new("to_next", "نقاط متبقية للمستوى التالي", "Points to the next level", RecordArgs.Number(next - progress.Xp)));
        return RecordTable.Of(this, c, a, options.Value.PageSize, ("إنجازاتي", "My achievements"),
            [new("title", "الإنجاز", "Achievement"), new("kind", "النوع", "Type", RecordValueKind.Status), new("progress", "التقدم", "Progress", RecordValueKind.Number), new("status", "الحالة", "Status", RecordValueKind.Status)],
            rows, r => [r.Title, r.Kind, $"{RecordArgs.Number(r.Shown)} / {RecordArgs.Number(r.Target)}", r.Done ? c.T("مكتمل", "Earned") : c.T("لم يكتمل بعد", "Not earned yet")], facts,
            [new(c.T("إنجازاتي", "Achievements"), AppRoutes.Achievements)]);
    }
}

/// <summary>Books of the exchange, with the school rule of its page. The contact details of a request stay on that page.</summary>
public sealed class StudentExchangeTool(RecordScopes scopes, IOptions<RecordOptions> options) : RecordTool("student.book_exchange", AiRole.Student,
    "Book exchange: the student's own offered books, requests they sent or received, and books that others offer.",
    new RecordParameter("show", "my books, requests sent, requests received or available books (optional)"), new RecordParameter("search", "words of a book title (optional)"))
{
    public override IReadOnlyList<string> Columns => ["title", "kind", "type", "status", "price", "date"];

    private sealed record Line(string List, string Title, string Type, string Status, decimal? Price, DateTimeOffset At);

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (!await scopes.PersonalLearnerAsync(c, ct)) return NoAccess(c);
        var (show, ask) = SharedTools.State(c, a["show"], ("received", "طلبات وصلتني", "Requests received", ["وصل", "incoming", "على كتبي"]), ("sent", "طلبات أرسلتها", "Requests sent", ["ارسل", "طلباتي", "outgoing", "my request"]),
            ("available", "كتب متاحة", "Available books", ["متاح", "متوفر", "معروض", "others"]), ("mine", "كتبي", "My books", ["كتبي", "my"]));
        if (ask is not null) return ask;
        var db = scopes.Db;
        // The same rule as the exchange page: books open to everyone, and those of the school in which the student is enrolled now.
        var schools = await (from student in db.Set<StudentRecord>() join enrollment in db.Set<StudentEnrollment>() on student.Id equals enrollment.StudentId
                             join member in db.Set<SchoolStudent>() on enrollment.SchoolStudentId equals member.Id join school in db.Set<School>() on enrollment.SchoolId equals school.Id
                             join year in db.Set<AcademicYear>() on enrollment.AcademicYearId equals year.Id
                             where student.UserId == c.UserId && enrollment.Status == "Enrolled" && enrollment.EndedAt == null && enrollment.EnrolledAt <= c.UtcNow && member.SchoolId == enrollment.SchoolId &&
                                   member.StudentId == student.Id && member.Status == "Enrolled" && school.Status == "Approved" && year.SchoolId == school.Id && year.Status == "Active"
                             select school.Id).Distinct().ToListAsync(ct);
        var books = db.Set<ExchangeListing>().AsNoTracking().Where(x => (x.SchoolId == null || schools.Contains(x.SchoolId.Value)) && x.DeletedAt == null && x.Category == "book" && (x.Type == "sale" || x.Type == "lend" || x.Type == "donate"));
        var requests = db.Set<ExchangeRequest>().AsNoTracking();
        var lines = new List<Line>();
        var listed = await books.Select(x => new { x.Title, x.Type, x.Price, x.CreatedAt, Mine = x.OwnerId == c.UserId, Left = x.Quantity - requests.Count(r => r.ListingId == x.Id && r.Status == "Accepted") }).ToListAsync(ct);
        lines.AddRange(listed.Where(x => x.Mine || x.Left > 0).Select(x => new Line(x.Mine ? "mine" : "available", x.Title, x.Type, x.Left > 0 ? "Open" : "Taken", x.Price, x.CreatedAt)));
        lines.AddRange((await (from request in requests join book in books on request.ListingId equals book.Id where request.RequesterId == c.UserId || book.OwnerId == c.UserId
                               select new { Sent = request.RequesterId == c.UserId, book.Title, book.Type, request.Status, book.Price, request.CreatedAt }).ToListAsync(ct))
            .Select(x => new Line(x.Sent ? "sent" : "received", x.Title, x.Type, x.Status, x.Price, x.CreatedAt)));
        string Count(string list) => RecordArgs.Number(lines.Count(x => x.List == list));
        IReadOnlyList<RecordFact> facts = [new("mine", "كتبي المعروضة", "My books", Count("mine")), new("received", "طلبات وصلتني", "Requests received", Count("received")), new("sent", "طلبات أرسلتها", "Requests sent", Count("sent")), new("available", "كتب متاحة من غيري", "Books others offer", Count("available"))];
        var rows = lines.Where(x => show is null ? x.List != "available" : x.List == show).ToList();
        if (a["search"] is { } search) rows = rows.Where(x => RecordTable.Contains(x.Title, search)).ToList();
        string List(string x) => x switch { "mine" => c.T("كتابي", "My book"), "sent" => c.T("طلب أرسلته", "Request sent"), "received" => c.T("طلب وصلني", "Request received"), _ => c.T("كتاب متاح", "Available book") };
        string Type(string x) => x switch { "sale" => c.T("بيع", "Sale"), "lend" => c.T("إعارة", "Loan"), _ => c.T("تبرع", "Donation") };
        string Status(string x) => x switch { "Open" => c.T("متاح", "Available"), "Taken" => c.T("محجوز بالكامل", "All taken"), "Accepted" => c.T("مقبول", "Accepted"), "Rejected" => c.T("مرفوض", "Rejected"), _ => c.T("بانتظار الرد", "Waiting for an answer") };
        return RecordTable.Of(this, c, a, options.Value.PageSize, ("تبادل الكتب", "Book exchange"),
            [new("title", "الكتاب", "Book"), new("kind", "البند", "Entry", RecordValueKind.Status), new("type", "النوع", "Type", RecordValueKind.Status), new("status", "الحالة", "Status", RecordValueKind.Status),
             new("price", "السعر", "Price", RecordValueKind.Number), new("date", "التاريخ", "Date", RecordValueKind.Date)],
            rows.OrderByDescending(x => x.At).ToList(), x => [x.Title, List(x.List), Type(x.Type), Status(x.Status), x.Type == "sale" && x.Price is { } price ? RecordArgs.Number(price) : "-", RecordScopes.LocalDate(x.At)],
            facts, [new(c.T("تبادل الكتب", "Book exchange"), "/exchange")]);
    }
}

/// <summary>The student's own experiments in the physics lab.</summary>
public sealed class StudentLabTool(RecordScopes scopes, IOptions<RecordOptions> options) : RecordTool("student.lab", AiRole.Student,
    "The student's own physics lab experiments: started and completed, number of readings and last activity.", new RecordParameter("status", "completed or in progress (optional)"))
{
    public override IReadOnlyList<string> Columns => ["title", "status", "readings", "date"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (!await scopes.PersonalLearnerAsync(c, ct)) return NoAccess(c);
        if (!await LabAvailability.IsReadyAsync(scopes.Db, ct)) return RecordOutcome.Ask("سجل المختبر غير مفعّل في هذه النسخة من أوربت.", "The lab history is not set up in this ORBIT yet.");
        var (state, ask) = SharedTools.State(c, a["status"], (LabSessionStatus.Active, "قيد التنفيذ", "In progress", ["not", "progress", "لم", "ناقص", "ما خلص"]), (LabSessionStatus.Completed, "مكتملة", "Completed", ["مكتمل", "خلصت", "done", "finished"]));
        if (ask is not null) return ask;
        var rows = await scopes.Db.Set<LabExperimentSession>().AsNoTracking().Where(x => x.StudentUserId == c.UserId).OrderByDescending(x => x.LastActivityAt)
            .Select(x => new { x.ExperimentId, x.Status, Readings = x.Measurements.Count, x.LastActivityAt }).ToListAsync(ct);
        var completed = rows.Count(x => x.Status == LabSessionStatus.Completed);
        var (all, different) = (rows.Count, rows.Select(x => x.ExperimentId).Distinct().Count());
        if (state is not null) rows = rows.Where(x => x.Status == state).ToList();
        return RecordTable.Of(this, c, a, options.Value.PageSize, ("تجاربي في المختبر", "My lab experiments"),
            [new("title", "التجربة", "Experiment"), new("status", "الحالة", "Status", RecordValueKind.Status), new("readings", "القراءات", "Readings", RecordValueKind.Number), new("date", "آخر نشاط", "Last activity", RecordValueKind.Date)],
            rows, x => [LabCatalog.Find(x.ExperimentId)?.Title is { } title ? c.T(title.Ar, title.En) : x.ExperimentId, x.Status == LabSessionStatus.Completed ? c.T("مكتملة", "Completed") : c.T("قيد التنفيذ", "In progress"), RecordArgs.Number(x.Readings), RecordScopes.LocalDate(x.LastActivityAt)],
            [new("sessions", "كل الجلسات", "All sessions", RecordArgs.Number(all)), new("completed", "المكتملة", "Completed", RecordArgs.Number(completed)), new("experiments", "تجارب جرّبتها", "Different experiments", $"{RecordArgs.Number(different)} / {RecordArgs.Number(LabCatalog.All.Count)}")],
            [new(c.T("المختبر", "Lab"), AppRoutes.Lab)]);
    }
}

/// <summary>Published vacancies of approved schools, the rule of the public jobs page.</summary>
public sealed class OpenVacanciesTool(RecordScopes scopes, IOptions<RecordOptions> options) : RecordTool("teacher.open_vacancies", AiRole.Teacher,
    "Teaching vacancies that are open now at any school: subject, place, kind of work, years of experience, and whether the teacher already applied.",
    new RecordParameter("subject", "a subject (optional)"), new RecordParameter("location", "a city or place (optional)"), new RecordParameter("search", "words of the title or school (optional)"))
{
    public override IReadOnlyList<string> Columns => ["title", "school", "subject", "location", "employment", "experience", "date", "applied"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        var db = scopes.Db;
        if (c.Who.Role != Role || !await db.Users.AsNoTracking().AnyAsync(u => u.Id == c.UserId && u.AccountStatus == "Active", ct)) return NoAccess(c);
        var rows = await (from job in db.Set<RecruitmentOpportunity>().AsNoTracking()
                          join school in db.Set<School>().AsNoTracking() on job.SchoolId equals school.Id
                          join subject in db.Set<SubjectCatalogEntry>().AsNoTracking() on job.SubjectId equals subject.Id
                          where job.Status == "Published" && school.Status == "Approved"
                          orderby job.CreatedAt descending
                          select new { job.Id, job.Title, School = school.Name, SubjectAr = subject.NameAr, SubjectEn = subject.NameEn, job.Location, job.Employment, job.Experience, job.CreatedAt,
                              Applied = db.Set<RecruitmentApplication>().Any(x => x.OpportunityId == job.Id && db.Set<TeacherRecord>().Any(t => t.Id == x.TeacherId && t.UserId == c.UserId)) }).ToListAsync(ct);
        var open = rows.Count;
        if (a["subject"] is { } subjectWords)
        {
            var found = rows.Where(x => RecordTable.Contains(x.SubjectEn, subjectWords) || x.SubjectAr is { } ar && RecordTable.Contains(ar, subjectWords)).ToList();
            if (found.Count == 0 && open > 0) return RecordArgs.AskChoice(c, "المادة", "subject", rows.Select(x => c.T(x.SubjectAr ?? x.SubjectEn, x.SubjectEn)), subjectWords);
            rows = found;
        }
        if (a["location"] is { } place)
        {
            var found = rows.Where(x => RecordTable.Contains(x.Location, place)).ToList();
            if (found.Count == 0 && rows.Count > 0) return RecordArgs.AskChoice(c, "الموقع", "place", rows.Select(x => x.Location), place);
            rows = found;
        }
        if (a["search"] is { } search) rows = rows.Where(x => RecordTable.Contains(x.Title + " " + x.School, search)).ToList();
        return RecordTable.Of(this, c, a, options.Value.PageSize, ("الشواغر المفتوحة", "Open vacancies"),
            [new("title", "الشاغر", "Vacancy"), new("school", "المدرسة", "School"), new("subject", "المادة", "Subject"), new("location", "الموقع", "Place"), new("employment", "نوع العمل", "Kind of work", RecordValueKind.Status),
             new("experience", "سنوات الخبرة المطلوبة", "Years of experience asked", RecordValueKind.Number), new("date", "تاريخ النشر", "Posted", RecordValueKind.Date), new("applied", "تقدّمت إليه", "Applied", RecordValueKind.Status)],
            rows, x => [x.Title, x.School, c.T(x.SubjectAr ?? x.SubjectEn, x.SubjectEn), x.Location.Length == 0 ? "-" : x.Location, x.Employment.Length == 0 ? "-" : x.Employment, RecordArgs.Number(x.Experience), RecordScopes.LocalDate(x.CreatedAt), x.Applied ? c.T("نعم", "Yes") : c.T("لا", "No")],
            [new("open", "المفتوحة الآن", "Open now", RecordArgs.Number(open)), new("shown", "المعروضة", "Listed", RecordArgs.Number(rows.Count))], [new(c.T("الوظائف", "Jobs"), "/jobs")]);
    }
}

/// <summary>The teacher's own job applications.</summary>
public sealed class TeacherApplicationsTool(RecordScopes scopes, IStringLocalizer<TeacherPagesResource> texts, IOptions<RecordOptions> options) : RecordTool("teacher.job_applications", AiRole.Teacher,
    "The teacher's own job applications: vacancy, school, status and date.", new RecordParameter("status", "pending, in review, shortlisted, accepted or rejected (optional)"), RecordPeriod.Parameter)
{
    public override IReadOnlyList<string> Columns => ["vacancy", "school", "status", "date"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        var db = scopes.Db;
        if (c.Who.Role != Role || !await db.Users.AsNoTracking().AnyAsync(u => u.Id == c.UserId && u.AccountStatus == "Active", ct)) return NoAccess(c);
        using var language = new RecordLanguage(c);
        string Text(string status) => texts["Career.Status." + status].Value;
        var (state, ask) = SharedTools.State(c, a["status"], ("Shortlisted", Text("Shortlisted"), "Shortlisted", ["القائمة المختصرة", "مختصر", "مرشح"]), ("Accepted", Text("Accepted"), "Accepted", ["مقبول", "انقبل", "قبول"]),
            ("Rejected", Text("Rejected"), "Rejected", ["مرفوض", "انرفض", "رفض"]), ("Review", Text("Review"), "In review", ["مراجعة", "review"]), ("Pending", Text("Pending"), "Pending", ["معلق", "انتظار", "waiting", "new"]));
        if (ask is not null) return ask;
        var (period, askPeriod) = RecordPeriod.Read(c, a);
        if (askPeriod is not null) return askPeriod;
        var rows = await (from application in db.Set<RecruitmentApplication>().AsNoTracking()
                          join teacher in db.Set<TeacherRecord>().AsNoTracking() on application.TeacherId equals teacher.Id
                          join job in db.Set<RecruitmentOpportunity>().AsNoTracking() on application.OpportunityId equals job.Id
                          join school in db.Set<School>().AsNoTracking() on application.SchoolId equals school.Id
                          where teacher.UserId == c.UserId orderby application.CreatedAt descending
                          select new { job.Title, School = school.Name, application.Status, application.CreatedAt }).ToListAsync(ct);
        if (period is not null) rows = rows.Where(x => period.Holds(x.CreatedAt)).ToList();
        var facts = rows.GroupBy(x => x.Status).Select(g => new RecordFact(g.Key.ToLowerInvariant(), Text(g.Key), Text(g.Key), RecordArgs.Number(g.Count()))).Prepend(new("applications", "كل الطلبات", "All applications", RecordArgs.Number(rows.Count))).ToList();
        if (state is not null) rows = rows.Where(x => x.Status == state).ToList();
        return RecordTable.Of(this, c, a, options.Value.PageSize, ("طلبات التوظيف الخاصة بي", "My job applications"),
            [new("vacancy", "الشاغر", "Vacancy"), new("school", "المدرسة", "School"), new("status", "الحالة", "Status", RecordValueKind.Status), new("date", "تاريخ التقديم", "Applied", RecordValueKind.Date)],
            rows, x => [x.Title, x.School, Text(x.Status), RecordScopes.LocalDate(x.CreatedAt)], facts, [new(c.T("طلباتي", "My applications"), "/applications")], RecordTable.Scope(period));
    }
}

/// <summary>Periods in which the teacher has no lesson. The day is as long as the longest day in the school's own published timetables.</summary>
public sealed class TeacherFreePeriodsTool(RecordScopes scopes) : RecordTool("teacher.free_periods", AiRole.Teacher, "The teacher's free periods in the week: periods without a lesson, per day.",
    new RecordParameter("day", "a weekday name or today/tomorrow, as the question says it (optional)"))
{
    public override IReadOnlyList<string> Columns => ["day", "free", "count", "lessons"];

    private sealed record Cell(Guid AssignmentId, int DayNumber, int PeriodNumber);

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        var mine = await scopes.TeacherAsync(c, ct);
        if (mine.Count == 0 || c.SchoolId is not { } school) return NothingTaught(c);
        var year = mine[0].AcademicYearId;
        var cells = await scopes.Db.Database.SqlQuery<Cell>($"""
            SELECT cell.AssignmentId, CAST(cell.DayNumber AS int) AS DayNumber, CAST(cell.PeriodNumber AS int) AS PeriodNumber
            FROM dbo.TimetableRevisions revision
            JOIN dbo.TimetableCells cell ON cell.RevisionId = revision.Id AND cell.SchoolId = revision.SchoolId AND cell.SectionId = revision.SectionId
            WHERE revision.SchoolId = {school} AND revision.AcademicYearId = {year} AND revision.Published = 1 AND revision.[Current] = 1
            """).ToListAsync(ct);
        if (cells.Count == 0) return RecordOutcome.Ask("لم تنشر المدرسة جدولًا بعد، لذلك لا أستطيع حساب الحصص الفارغة.", "The school has not published a timetable yet, so I cannot work out free periods.");
        var days = cells.Select(x => x.DayNumber).Distinct().Order().ToList();
        if (a["day"] is { } day)
        {
            if (RecordScopes.DayNumber(day, c.UtcNow) is not { } found) return RecordArgs.AskChoice(c, "اليوم", "day", days.Select(d => RecordScopes.Day(d, c.Arabic)), day);
            days = [found];
        }
        var last = cells.Max(x => x.PeriodNumber);
        var rows = days.Select(d =>
        {
            var busy = cells.Where(x => x.DayNumber == d && mine.Any(m => m.Id == x.AssignmentId)).Select(x => x.PeriodNumber).ToHashSet();
            return (Day: d, Free: Enumerable.Range(1, last).Where(p => !busy.Contains(p)).ToList(), Busy: busy.Count);
        }).ToList();
        return RecordTable.Of(this, c, a, Math.Max(1, rows.Count), ("الحصص الفارغة", "Free periods"),
            [new("day", "اليوم", "Day"), new("free", "الحصص الفارغة", "Free periods"), new("count", "عددها", "How many", RecordValueKind.Number), new("lessons", "حصص عندك", "Your lessons", RecordValueKind.Number)],
            rows, r => [RecordScopes.Day(r.Day, c.Arabic), r.Free.Count == 0 ? "-" : string.Join(c.T("، ", ", "), r.Free), RecordArgs.Number(r.Free.Count), RecordArgs.Number(r.Busy)],
            [new("free", "مجموع الحصص الفارغة", "Free periods in all", RecordArgs.Number(rows.Sum(r => r.Free.Count))), new("periods", "أطول يوم في جدول المدرسة", "Longest day of the school", RecordArgs.Number(last))],
            [new(c.T("جدولي", "My timetable"), AppRoutes.TeacherTimetable)]);
    }
}
