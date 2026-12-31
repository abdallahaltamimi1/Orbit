using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Documents;
using Orbit.Web.Reports;
using static TeacherStudioChecks;

/// <summary>
/// The platform admin reports. The database also holds the people of other checks, so the figures of the whole platform are worked out for
/// February 2024, when only the invented "Compare School" exists (see <see cref="SeedPlatformAsync"/>).
/// </summary>
internal static partial class ReportFigureChecks
{
    private static readonly string[] AdminKeys = ["recruitment", "applications", "accounts", "platform-growth", "schools", "school-requests", "academic-activity", "subscriptions", "payments", "audit-log"];

    private static async Task<(ReportResult? Result, string Failure)> TryAdminAsync(string user, string key, ReportQuery? query = null, string language = "en") => await Run(services, async s =>
    {
        CultureInfo.CurrentUICulture = new CultureInfo(language);
        var (result, failure) = await s.GetRequiredService<ReportService>().RunAsync(Users[user], key, query ?? new(), default, ReportAudience.Admin);
        return (result, failure.ToString());
    });

    private static async Task<ReportResult> AdminAsync(string key, ReportQuery? query = null, string language = "en")
    {
        var (result, failure) = await TryAdminAsync("admin", key, query ?? new() { PageSize = 100 }, language);
        return result ?? throw new InvalidOperationException($"admin {key}: {failure}");
    }

    private static async Task<IActionResult> CallAdminAsync(string user, Func<AdminReportsController, Task<IActionResult>> work) => await Run(services, async s =>
    {
        CultureInfo.CurrentUICulture = new CultureInfo("en");
        return await work(new AdminReportsController(s.GetRequiredService<ReportService>(), s.GetRequiredService<IPdfConverter>(), s.GetRequiredService<UserManager<OrbitUser>>(), s.GetRequiredService<Microsoft.Extensions.Logging.ILogger<AdminReportsController>>())
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = TestWorld.SignedIn(Users[user], "Admin") } } });
    });

    private static ReportQuery February() => new() { From = new(2024, 2, 1), To = new(2024, 2, 29), PageSize = 100 };
    private static string Previous(ReportResult report) => string.Join(" ", report.View.Facts.Where(fact => fact.Previous is not null).Select(fact => $"{fact.Key}={Text(fact.Previous)}"));

    private static async Task PlatformReportsAsync(TestWorld world)
    {
        (Users["admin"], Users["suspended-admin"]) = (world.PlatformAdmin, world.SuspendedAdmin);
        await SeedPlatformAsync(world);

        Verify.Section("Platform admin reports: figures worked out by hand");
        // February has 29 days, so the period before it is 3 to 31 January. S1 joined on 31 January 22:30 UTC, which is 1 February in Amman.
        var accounts = await AdminAsync("accounts", February());
        Same("accounts of February", Rows(accounts, "name", "role", "status", "school", "created"),
            "S3 Three|Student|Suspended|-|2024-02-20; MA Manager|School|Active|Compare School|2024-02-10; S2 Two|Student|Active|Compare School|2024-02-05; S1 One|Student|Active|Compare School|2024-02-01");
        Same("accounts: figures", Facts(accounts), "accounts=4 student=3 teacher=0 school=1 admin=0 suspended=1");
        Same("accounts: the 29 days before", Previous(accounts), "accounts=1 student=0 teacher=1 school=0 admin=0");
        Verify.That(accounts.View.Facts[0].Note == "before: 1" && accounts.View.Notes.Any(note => note.Contains("2024-01-03 to 2024-01-31", StringComparison.Ordinal)), "the notes name the days of the comparison");
        Same("accounts of one school, active students only", Rows(await AdminAsync("accounts", new() { School = Id["compare"], Role = "Student", Status = "Active" }), "name"), "S2 Two; S1 One");

        var growth = await AdminAsync("platform-growth", new() { From = new(2024, 1, 1), To = new(2024, 2, 29) });
        Same("growth per month", Rows(growth, "month", "accounts", "students", "teachers", "managers", "schools", "activeStudents", "activeTeachers"), "2024-02|4|3|0|1|1|2|1; 2024-01|1|0|1|0|0|0|1");
        Same("growth: the total rises by the accounts of the month", string.Join(" ", growth.AllRows.Select(row => Text(row.Values["total"]))), "5 1");
        Same("growth: people are counted once in a period of two months", Facts(growth), "accounts=5 students=3 teachers=1 schools=1 activeStudents=2 activeTeachers=1");

        var schools = await AdminAsync("schools");
        string School(ReportResult report, string name) => Text(string.Join("|", report.View.Columns.Skip(5).Select(column => Text(report.AllRows.Single(row => (string)row.Values["school"]! == name).Values.GetValueOrDefault(column.Key)))));
        // Figures School: 13 + 6 + 6 + 1 + 3 = 29 expected and 6 + 1 + 0 + 1 + 1 = 9 submitted, 31%. The open task is not due and not in the rate.
        Same("schools: Figures School over all years", School(schools, "Figures School"), "16|3|7|10|3|2|1|3|0|31");
        Same("schools: two students had work due in Compare School, so its rate is hidden", School(await AdminAsync("schools", February()), "Compare School"), "2|1|1|1|0|0|1|2|1|-");
        Verify.That((await AdminAsync("schools", February())).View.Notes.Any(note => note.Contains("hidden for 1 school", StringComparison.Ordinal)), "the report says that a rate is hidden");
        Verify.That(schools.View.Charts.Single(chart => chart.Id == "rate").Categories.Contains("Figures School") && !schools.View.Charts.Single(chart => chart.Id == "rate").Categories.Contains("Compare School"), "the hidden rate is not in the chart either");
        var own = await ReportAsync("assignments");
        Same("the platform uses the submission rows of the school's own report", $"{own.AllRows.Sum(row => Convert.ToInt32(row.Values["expected"]))}", "26");   // this year only: 29 without the 3 of last year

        var requests = await AdminAsync("school-requests", February());
        Same("school requests", Rows(requests, "school", "status", "requested", "decided", "days", "questions", "unanswered"), "Compare School|Approved|2024-02-15|2024-02-20|5|2|1; Compare School|Rejected|2024-02-10|2024-02-12|2|0|0");
        Same("school requests: figures", Facts(requests), "requests=2 pending=0 approved=1 rejected=1 averageDays=3.5");
        Same("school requests: no decision to average before that", Previous(requests), "requests=0 pending=0 approved=0 rejected=0");

        // Fractions was published on 30 November 22:30 UTC and belongs to December in Amman.
        var work = await AdminAsync("academic-activity", new() { School = Id["school"], From = new(2026, 10, 1), To = new(2026, 11, 30) });
        string[] counts = ["month", "assignments", "submissions", "plans", "lessons", "posts", "comments", "presentations"];
        Same("activity of one school per month", Rows(work, counts), "2026-11|1|0|0|1|1|0|0; 2026-10|1|6|0|1|0|3|0");
        Same("activity: the 61 days before", Previous(work), "assignments=1 submissions=1 plans=0 lessons=0 posts=0 comments=0 presentations=0");
        Same("activity of the platform", Rows(await AdminAsync("academic-activity", new() { From = new(2024, 1, 1), To = new(2024, 2, 29) }), counts), "2024-02|1|1|0|0|1|2|1; 2024-01|0|0|1|0|0|0|0");
        Same("activity: a plan without a school is not counted for a school", Rows(await AdminAsync("academic-activity", new() { School = Id["compare"] }), counts), "2024-02|1|1|0|0|1|2|1");

        var subscriptions = await AdminAsync("subscriptions");
        string Subscriber(string name) => string.Join("|", new[] { "kind", "plan", "statusCode", "ends", "daysLeft", "renews" }.Select(key => Text(subscriptions.AllRows.Single(row => (string)row.Values["owner"]! == name).Values[key])));
        var ending = ReportContext.LocalDate(DateTimeOffset.UtcNow.AddDays(10));
        Same("subscription that ends in ten days, renewal off", Subscriber("Compare School"), $"School|School Premium|Expiring|{ending:yyyy-MM-dd}|10|No");
        Same("subscription that ended: the plan is free again", Subscriber("TA Teacher"), "Teacher|Teacher Free|Expired|2024-03-01|-|-");
        Same("a subscription without an end, and none at all", $"{Subscriber("Dana Karam")} / {Subscriber("Figures School")}", "Teacher|Teacher Pro|Paid|-|-|- / School|Free School|Free|-|-|-");
        var free = await AdminAsync("subscriptions", new() { Plan = "teacher-pro", Status = "Paid" });
        Verify.That(free.AllRows.Count > 0 && free.AllRows.All(row => (string)row.Values["plan"]! == "Teacher Pro"), "plan and state filter together");

        // 49.99 + 20.00 in dollars, 3.00 in dinars; 5.50 returned in March belongs to its payment of February.
        var payments = await AdminAsync("payments", February());
        Same("payments", Rows(payments, "date", "invoice", "buyer", "purpose", "mode", "statusCode", "amount", "refunded", "currency"),
            "2024-02-17|INV-F-6|TA Teacher|Plan upgrade|Test|Succeeded|3|0|JOD; 2024-02-16|-|Compare School|Plan upgrade|Test|Pending|30|-|USD; 2024-02-15|-|TA Teacher|Plan upgrade|Test|Failed|10|-|USD; " +
            "2024-02-14|INV-F-2|TA Teacher|AI credits, Extension package|Test|Succeeded|20|5.5|USD; 2024-02-12|INV-F-1|Compare School|Plan upgrade|Test|Succeeded|49.99|0|USD");
        Same("payments: test money is apart and currencies are not added", Facts(payments),
            "revenue=- testCollected-JOD=3 testRefunded-JOD=0 testNet-JOD=3 testCollected-USD=69.99 testRefunded-USD=5.5 testNet-USD=64.49 payments=5 succeeded=3 pending=1 failed=1 cancelled=0");
        Same("payments: the period before", Previous(payments), "testCollected-JOD=0 testRefunded-JOD=0 testNet-JOD=0 testCollected-USD=7 testRefunded-USD=0 testNet-USD=7 payments=1 succeeded=1 pending=0 failed=0 cancelled=0");
        Same("payments of one provider", Rows(await AdminAsync("payments", new() { Provider = "Simulated", From = new(2024, 1, 1), To = new(2024, 12, 31) }), "amount"), "20");

        var log = await AdminAsync("audit-log", February());
        Same("audit log: newest first, in Amman time", Rows(log, "date", "time", "category", "action", "entity", "reason"),
            "2024-02-22|01:30|Accounts|Suspend|S3 Three|Duplicate; 2024-02-20|11:00|Schools|Approved|Compare School|-; 2024-02-19|11:00|AI administration|FeatureEnabled|Feature|Tutor on; " +
            "2024-02-18|11:00|Prices and payments|Set plan price|PlanPrice|New price; 2024-02-13|11:00|Subscriptions|Activate|Compare School|Bought; 2024-02-12|11:00|Schools|Rejected|Compare School|Papers missing");
        Same("audit log: figures", Facts(log), "events=6 account=1 school=2 subscription=1 commercial=1 moderation=0 ai=1");
        Same("audit log of one category", Rows(await AdminAsync("audit-log", new() { Category = "Account", From = new(2024, 2, 1), To = new(2024, 2, 29) }), "action"), "Suspend");

        Same("vacancies of all schools", Rows(await AdminAsync("recruitment", February()), "school", "title", "applications", "waiting"), "Compare School|Art teacher|1|1");
        Same("vacancies of one school are those of its own report", Rows(await AdminAsync("recruitment", new() { School = Id["school"] }), "title", "applications", "interviews", "accepted"), Rows(await ReportAsync("recruitment"), "title", "applications", "interviews", "accepted"));
        var applications = await AdminAsync("applications", new() { School = Id["school"] });
        Verify.That(applications.AllRows.Count == 5 && applications.View.Columns.All(column => column.Key != "teacher") && applications.View.Columns[0].Key == "school" && applications.AllRows.All(row => row.Url is null), "applications: counted for the admin without the applicant");
        Verify.That((await ReportAsync("applications")).View.Columns is { } columns && columns[0].Key == "teacher" && columns.All(column => column.Key != "school"), "applications: the school's own report is unchanged");

        // A running period is compared with equally many days, not with days that have not come yet.
        var today = ReportContext.LocalDate(DateTime.UtcNow);
        var running = await AdminAsync("accounts", new() { From = today.AddDays(-9), To = today.AddDays(20) });
        Verify.That(running.View.Notes.Any(note => note.Contains($"{today.AddDays(-19):yyyy-MM-dd} to {today.AddDays(-10):yyyy-MM-dd}", StringComparison.Ordinal)), "ten days so far are compared with the ten days before");
        Verify.That((await AdminAsync("accounts")).View.Facts.All(fact => fact.Previous is null && fact.Note is null) && (await AdminAsync("accounts", new() { To = today })).View.Facts.All(fact => fact.Previous is null), "without a start date no comparison is claimed");

        await PlatformAccessAsync();
    }

    private static async Task PlatformAccessAsync()
    {
        Verify.Section("Platform admin reports: who may open them and what they never show");
        var refused = new List<string>();
        foreach (var user in new[] { "manager", "T1", "a1", "suspended-admin", "fresh-admin" })
            foreach (var key in AdminKeys) if (await TryAdminAsync(user, key) is not (null, "NoAccess")) refused.Add($"{user} {key}");
        Verify.That(refused.Count == 0, $"a manager, a teacher, a student, a suspended admin and one who must change the password open none of them {string.Join(", ", refused)}");
        var codes = new List<int>();
        foreach (var user in new[] { "manager", "suspended-admin", "admin" })
            foreach (var work in new Func<AdminReportsController, Task<IActionResult>>[] { c => c.List(null, default), c => c.Data("accounts", new(), default), c => c.Excel("accounts", new(), default) }) codes.Add(Code(await CallAdminAsync(user, work)));
        Same("the role claim alone is not enough", string.Join(" ", codes), "403 403 403 403 403 403 200 200 200");

        var all = await Run(services, s => Task.FromResult(s.GetServices<IReport>().ToList()));
        var wrong = new List<string>();
        foreach (var report in all)
        {
            var (admin, school, teacher) = ((await TryAdminAsync("admin", report.Key)).Failure, (await TryAsync(report.Key)).Failure, (await TryTeacherAsync("T1", report.Key)).Failure);
            if (admin == "NotFound" != !AdminKeys.Contains(report.Key) || !report.Audience.HasFlag(ReportAudience.School) && school != "NotFound" || !report.Audience.HasFlag(ReportAudience.Teacher) && teacher != "NotFound") wrong.Add(report.Key);
        }
        Verify.That(wrong.Count == 0 && all.Count == 27, $"each address opens its own reports only: no named student work and no tutor report for the admin, no platform report for a school or teacher ({all.Count}) {string.Join(", ", wrong)}");
        var list = await Run(services, s => s.GetRequiredService<ReportService>().ListAsync(Users["admin"], null, default, ReportAudience.Admin));
        Same("the list of the admin", string.Join(" ", list!.Select(item => item.Url)), string.Join(" ", AdminKeys.Select(key => $"/admin/reports/{key}")));

        string[] bad =
        [
            (await TryAdminAsync("admin", "accounts", new() { School = Guid.NewGuid() })).Failure, (await TryAdminAsync("admin", "accounts", new() { Role = "Boss" })).Failure, (await TryAdminAsync("admin", "accounts", new() { Status = "x" })).Failure,
            (await TryAdminAsync("admin", "subscriptions", new() { Plan = "x" })).Failure, (await TryAdminAsync("admin", "payments", new() { Provider = "x" })).Failure, (await TryAdminAsync("admin", "audit-log", new() { Category = "x" })).Failure
        ];
        Verify.That(bad.All(failure => failure == "InvalidFilter"), $"an unknown school, role, status, plan, provider or category is refused ({string.Join(" ", bad)})");
        var plain = Facts(await AdminAsync("payments"));
        Same("filters a report does not offer change nothing", Facts(await AdminAsync("payments", new() { School = Id["compare"], Year = Id["Y2"], Role = "Student", Category = "Account" })), plain);
        Same("the name of the chosen school is the scope", $"{(await AdminAsync("accounts", new() { School = Id["compare"] })).View.Scope} / {(await AdminAsync("accounts")).View.Scope}", "Compare School / Whole platform");
        Verify.That((await AdminAsync("accounts")).View.Filters.Single(filter => filter.Name == "role").Options.Count == 4 && (await AdminAsync("subscriptions")).View.Filters.Single(filter => filter.Name == "plan").Options.Count == 4, "the choices of the filters come with the report");

        // References, failure texts, refund details, e-mail addresses and applicants, looked for in everything that leaves the server.
        var leaks = new List<string>();
        foreach (var key in AdminKeys)
        {
            var report = await AdminAsync(key, new() { PageSize = 100 });
            var text = JsonSerializer.Serialize(report.View) + JsonSerializer.Serialize(report.AllRows) + string.Join("\n", ReadExcel(ReportExport.Excel(report)).Sheets.SelectMany(sheet => sheet));
            leaks.AddRange(new[] { "SECRET", "@example.test", "@EXAMPLE.TEST" }.Append(key == "applications" ? "Applicant P" : "SECRET").Where(word => text.Contains(word, StringComparison.Ordinal)).Select(word => $"{key} {word}"));
        }
        Verify.That(leaks.Count == 0, $"no e-mail address, payment reference, failure text, refund detail or applicant name {string.Join(", ", leaks)}");
    }

    /// <summary>
    /// "Compare School" of 2024 with two students, one teacher (TA) and one manager. S3 belongs to no school. TA's lesson plan belongs to no class.
    /// </summary>
    private static Task SeedPlatformAsync(TestWorld world) => Run(world.Services, async s =>
    {
        var db = s.GetRequiredService<OrbitIdentityContext>();
        var school = Id["compare"] = Guid.NewGuid();
        var admin = Users["admin"];
        async Task Save(params object[] rows) { db.AddRange(rows); await db.SaveChangesAsync(); }
        async Task<Guid> Account(string key, string name, string role, string created, string status = "Active", bool mustChange = false)
        {
            var id = Users[key] = Guid.NewGuid();
            await Save(new OrbitUser { Id = id, UserName = $"u{id:N}", NormalizedUserName = $"U{id:N}", Email = $"{id:N}@example.test", NormalizedEmail = $"{id:N}@EXAMPLE.TEST", DisplayName = name, AccountStatus = status, MustChangePassword = mustChange,
                CreatedAt = At(created).UtcDateTime, SecurityStamp = Guid.NewGuid().ToString("N"), ConcurrencyStamp = Guid.NewGuid().ToString("N") });
            await Save(new IdentityUserRole<Guid> { UserId = id, RoleId = (await db.Roles.SingleAsync(r => r.Name == role)).Id });
            return id;
        }
        // The other checks only need the claim of a student, so the test database has no such role yet.
        if (!await db.Roles.AnyAsync(r => r.Name == "Student")) await Save(new IdentityRole<Guid>("Student") { Id = Guid.NewGuid(), NormalizedName = "STUDENT", ConcurrencyStamp = Guid.NewGuid().ToString("N") });
        await Account("fresh-admin", "Fresh Admin", "Admin", "2025-01-01 08:00", mustChange: true);
        var teacher = await Account("TA", "TA Teacher", "Teacher", "2024-01-15 08:00");
        await Account("S1", "S1 One", "Student", "2024-01-31 22:30");
        await Account("S2", "S2 Two", "Student", "2024-02-05 08:00");
        var manager = await Account("MA", "MA Manager", "School", "2024-02-10 08:00");
        await Account("S3", "S3 Three", "Student", "2024-02-20 08:00", "Suspended");

        var day = At("2024-02-01 08:00").UtcDateTime;
        await Save(new School { Id = school, Name = "Compare School", NormalizedName = "COMPARE SCHOOL", Type = "Private", Location = "Irbid", Contact = "contact", Status = "Approved", CreatedAt = At("2024-02-10 08:00").UtcDateTime });
        await Save(new SchoolMembership { SchoolId = school, UserId = manager, MembershipRole = "Manager", Status = "Active", JoinedAt = day });
        AcademicYear year = new() { Id = Guid.NewGuid(), SchoolId = school, Name = "2023/2024", NormalizedName = "2023/2024", StartDate = new(2023, 9, 1), EndDate = new(2024, 6, 30), Status = "Active", ActivatedAt = day, CreatedAt = day, UpdatedAt = day };
        Grade grade = new() { Id = Guid.NewGuid(), SchoolId = school, Name = "Grade 9", NormalizedName = "GRADE 9", NumericLevel = 9, CreatedAt = day, UpdatedAt = day };
        SchoolSubject subject = new() { Id = Guid.NewGuid(), SchoolId = school, Name = "Art", NameEn = "Art", NameAr = "الفنون", NormalizedName = "ART", CreatedAt = day, UpdatedAt = day };
        await Save(year, grade, subject);
        Section section = new() { Id = Guid.NewGuid(), SchoolId = school, AcademicYearId = year.Id, GradeId = grade.Id, Name = "A", NormalizedName = "A", Status = "Active", CreatedAt = day, UpdatedAt = day };
        TeacherRecord record = new() { Id = Guid.NewGuid(), UserId = teacher, FullName = "TA Teacher" };
        await Save(section, record);
        await Save(new SchoolTeacher { Id = Guid.NewGuid(), SchoolId = school, TeacherId = record.Id, Status = "Active" });
        var students = new List<Guid>();
        foreach (var key in new[] { "S1", "S2" })
        {
            StudentRecord student = new() { Id = Guid.NewGuid(), UserId = Users[key], FullName = key };
            SchoolStudent member = new() { Id = Guid.NewGuid(), SchoolId = school, StudentId = student.Id, StudentCode = "C-" + key, NormalizedCode = "C-" + key, Status = "Enrolled" };
            StudentEnrollment enrollment = new() { Id = Guid.NewGuid(), SchoolId = school, AcademicYearId = year.Id, SchoolStudentId = member.Id, StudentId = student.Id, Status = "Enrolled", EnrolledAt = day, CreatedAt = day, UpdatedAt = day };
            await Save(student);
            await Save(member);
            await Save(enrollment);
            await Save(new EnrollmentPlacement { Id = Guid.NewGuid(), SchoolId = school, AcademicYearId = year.Id, EnrollmentId = enrollment.Id, SectionId = section.Id, EffectiveFrom = day, GradeNameSnapshot = "Grade 9", SectionNameSnapshot = "A", ActorId = manager, CreatedAt = day });
            students.Add(student.Id);
        }

        EducationalChannel channel = new() { Id = Guid.NewGuid(), SchoolId = school, AcademicYearId = year.Id, SubjectId = subject.Id, OwnerUserId = teacher, Kind = "School", NameEn = "Art", NameAr = "الفنون", IsPrivate = true, CreatedAt = day, UpdatedAt = day,
            SchoolTargetKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Guid.NewGuid().ToString()))) };
        await Save(channel);
        await Save(new ChannelSection { ChannelId = channel.Id, SchoolId = school, AcademicYearId = year.Id, SectionId = section.Id, SubjectId = subject.Id });
        EducationalAssignment drawing = new() { Id = Guid.NewGuid(), SchoolId = school, AcademicYearId = year.Id, ChannelId = channel.Id, SubjectId = subject.Id, CreatedById = teacher, Title = "Drawing", Instructions = "Draw.", Status = "Published", MaximumScore = 10,
            DueAt = At("2024-02-09 08:00"), CreatedAt = At("2024-02-02 08:00"), UpdatedAt = At("2024-02-02 08:00"), PublishedAt = At("2024-02-02 08:00") };
        await Save(drawing);
        await Save(new AssignmentSection { AssignmentId = drawing.Id, ChannelId = channel.Id, SectionId = section.Id });
        await Save(new AssignmentSubmission { Id = Guid.NewGuid(), AssignmentId = drawing.Id, SchoolId = school, AcademicYearId = year.Id, StudentId = students[0], Text = "Answer", SubmittedAt = At("2024-02-03 08:00"), UpdatedAt = At("2024-02-03 08:00") });
        ChannelPost post = new() { Id = Guid.NewGuid(), ChannelId = channel.Id, AuthorId = teacher, Kind = "Post", Title = "Slides", Body = "Text", CreatedAt = At("2024-02-03 08:00"), UpdatedAt = At("2024-02-03 08:00") };
        await Save(post);
        ChannelPostFile File(string name) => new() { Id = Guid.NewGuid(), PostId = post.Id, DisplayName = name, ContentType = name.EndsWith("pdf", StringComparison.Ordinal) ? "application/pdf" : "application/octet-stream", Size = 3, Content = [1, 2, 3], UploadedAt = At("2024-02-03 08:00") };
        ChannelComment Comment(string user, string at) => new() { Id = Guid.NewGuid(), PostId = post.Id, AuthorId = Users[user], Body = "Comment", CreatedAt = At(at), UpdatedAt = At(at) };
        await Save(File("Deck.PPTX"), File("notes.pdf"), Comment("S1", "2024-02-04 08:00"), Comment("S2", "2024-02-07 08:00"));
        await Save(new LessonPlan { Id = Guid.NewGuid(), TeacherId = teacher, Title = "Own plan", Subject = "Art", Topic = "Lines", GradeLevel = "9", DurationMinutes = 45, Status = "Ready", CreatedAt = At("2024-01-20 08:00").UtcDateTime, UpdatedAt = At("2024-01-20 08:00").UtcDateTime });

        SchoolRegistrationReview Review(string status, string created, string decided, string? reason) => new() { Id = Guid.NewGuid(), SchoolId = school, RequestedById = manager, Status = status, Reason = reason, DecidedById = admin,
            CreatedAt = At(created).UtcDateTime, DecidedAt = At(decided).UtcDateTime };
        var approved = Review("Approved", "2024-02-15 08:00", "2024-02-20 08:00", null);
        await Save(Review("Rejected", "2024-02-10 08:00", "2024-02-12 08:00", "Papers missing"), approved);
        SchoolInformationRequest Question(string at, string? answered) => new() { Id = Guid.NewGuid(), ReviewId = approved.Id, Message = "SECRET question", RequestedById = admin, RequestedAt = At(at).UtcDateTime, AnsweredAt = answered is null ? null : At(answered).UtcDateTime };
        await Save(Question("2024-02-16 08:00", "2024-02-17 08:00"));
        await Save(Question("2024-02-18 08:00", null));

        OrbitSubscription Subscription(string kind, Guid owner, string plan, DateTimeOffset? ends) => new() { Id = Guid.NewGuid(), OwnerKind = kind, SchoolId = kind == "School" ? owner : null, TeacherUserId = kind == "Teacher" ? owner : null, PlanId = plan,
            ProActivatedAt = At("2024-02-13 08:00"), ProExpiresAt = ends, CreatedAt = At("2024-02-13 08:00"), UpdatedAt = At("2024-02-13 08:00") };
        var paid = Subscription("School", school, "school-pro", DateTimeOffset.UtcNow.AddDays(10));
        await Save(paid, Subscription("Teacher", teacher, "teacher-pro", At("2024-03-01 08:00")), Subscription("Teacher", Users["T3"], "teacher-pro", null));
        await Save(new CommercialAutoRenewPreference { OwnerKind = "School", OwnerId = school, AutoRenew = false, UpdatedAt = At("2024-02-13 08:00") });

        async Task<Guid> Pay(int number, string kind, Guid owner, string provider, string status, int cents, string at, string currency = "USD", params string[] purposes)
        {
            CommercialOrder order = new() { Id = Guid.NewGuid(), OwnerKind = kind, OwnerId = owner, CreatedByUserId = owner == school ? manager : owner, Status = status == "Succeeded" ? "Paid" : status == "Pending" ? "PendingPayment" : status, Currency = currency, TotalCents = cents,
                CreatedAt = At(at), UpdatedAt = At(at) };
            await Save(order);
            foreach (var purpose in purposes.DefaultIfEmpty("PlanUpgrade"))
                await Save(new CommercialOrderLine { Id = Guid.NewGuid(), OrderId = order.Id, Kind = purpose, ReferenceId = "x", Description = "x", Quantity = 1, UnitPriceCents = cents, LineTotalCents = cents, BillingInterval = "Monthly" });
            await Save(new CommercialPayment { Id = Guid.NewGuid(), OrderId = order.Id, Provider = provider, Status = status, ProviderReference = "SECRET-REF", FailureReason = status == "Failed" ? "SECRET-FAIL" : null, CreatedAt = At(at), CompletedAt = status == "Pending" ? null : At(at) });
            if (status != "Succeeded") return default;
            CommercialInvoice invoice = new() { Id = Guid.NewGuid(), OrderId = order.Id, OwnerKind = kind, OwnerId = owner, InvoiceNumber = $"INV-F-{number}", IssuedAt = At(at), Currency = currency, TotalCents = cents };
            await Save(invoice);
            return invoice.Id;
        }
        await Pay(1, "School", school, "PayPalSandbox", "Succeeded", 4999, "2024-02-12 08:00");
        var refunded = await Pay(2, "Teacher", teacher, "Simulated", "Succeeded", 2000, "2024-02-14 08:00", "USD", "ExtensionPackage", "AiCreditPackage");
        await Pay(3, "Teacher", teacher, "PayPalSandbox", "Failed", 1000, "2024-02-15 08:00");
        await Pay(4, "School", school, "PayPalSandbox", "Pending", 3000, "2024-02-16 08:00");
        await Pay(5, "Teacher", teacher, "PayPalSandbox", "Succeeded", 700, "2024-01-20 08:00");
        await Pay(6, "Teacher", teacher, "JopaccSandbox", "Succeeded", 300, "2024-02-17 08:00", "JOD");
        CommercialRefundRequest Refund(string status, int? cents) => new() { Id = Guid.NewGuid(), InvoiceId = refunded, RequestedByUserId = teacher, Reason = "SECRET reason", Kind = "SevenDayWindow", Status = status, RequestedAt = At("2024-03-04 08:00"),
            ReviewedByAdminId = admin, ReviewedAt = At("2024-03-05 08:00"), RefundAmountCents = cents, RefundProviderReference = cents is null ? null : "SECRET-REF", RefundExecutedAt = cents is null ? null : At("2024-03-05 08:00") };
        await Save(Refund("Denied", null));
        await Save(Refund("Approved", 550));

        await Save(new AdminAccountAudit { Id = Guid.NewGuid(), ActorId = admin, TargetId = Users["S3"], Action = "Suspend", PreviousStatus = "Active", NewStatus = "Suspended", OccurredAt = At("2024-02-21 22:30"), Reason = "Duplicate" },
            new CommercialAdminAudit { Id = Guid.NewGuid(), AdminId = admin, Action = "SetPlanPrice", EntityKind = "PlanPrice", EntityId = "school-pro", Reason = "New price", Details = "SECRET detail", OccurredAt = At("2024-02-18 08:00") },
            new AiAdminAuditEntry { AdminUserId = admin, Action = "FeatureEnabled", TargetKind = "Feature", TargetId = "tutor", Detail = "Tutor on", At = At("2024-02-19 08:00") },
            new SubscriptionAdminAudit { Id = Guid.NewGuid(), SubscriptionId = paid.Id, AdminId = manager, Action = "Activate", Reason = "Bought", PreviousPlanId = "school-starter", NewPlanId = "school-pro", NewProExpiresAt = paid.ProExpiresAt, OccurredAt = At("2024-02-13 08:00") });

        RecruitmentOpportunity vacancy = new() { Id = Guid.NewGuid(), SchoolId = school, SubjectId = Id["figures-art"], Title = "Art teacher", Location = "Irbid", Employment = "FullTime", Experience = 1, Grades = "9", Skills = "x", Qualifications = "x", Description = "x",
            Status = "Published", CreatedAt = At("2024-02-05 08:00"), UpdatedAt = At("2024-02-05 08:00") };
        await Save(vacancy);
        await Save(new RecruitmentApplication { Id = Guid.NewGuid(), SchoolId = school, OpportunityId = vacancy.Id, TeacherId = record.Id, TeacherName = "Applicant P", Qualification = "BA", ExperienceYears = 1, Message = "SECRET message", Status = "Pending",
            CreatedAt = At("2024-02-06 08:00"), UpdatedAt = At("2024-02-06 08:00") });
        return true;
    });
}
