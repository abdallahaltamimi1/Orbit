using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.StudentLearning.Tutor;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.Planning;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Infrastructure;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis;
using Orbit.Web.Resources;
using static TeacherStudioChecks;

/// <summary>
/// School reports, the student tutor, the lesson plan and the development test page. AdminSecurityChecks says which AI services each of them may
/// receive; this file checks what each one lets a person reach: the real controllers are called with
/// other owners, other schools and other roles, against the isolated database. It runs after RecordsChecks, whose school A it uses.
/// </summary>
internal static class ControllerBoundaryChecks
{
    private const string OnlyB = "ONLY-IN-SCHOOL-B";

    public static async Task RunAsync(TestWorld world)
    {
        Contracts();
        await RateLimitsAsync();
        await ReportsAsync(world);
        await LessonPlanAsync(world);
        await TutorAsync(world);
        await SmallGroupsAsync(world);
    }

    // ---- Rate limits: the real middleware and policies, without a web server ----------------------------------------------------------------

    private static async Task RateLimitsAsync()
    {
        Verify.Section("Controller boundaries: expensive work is limited per person, by its cost");
        static string? Policy(Type controller, string action) => (controller.GetMethod(action)!.GetCustomAttribute<EnableRateLimitingAttribute>() ?? controller.GetCustomAttribute<EnableRateLimitingAttribute>())?.PolicyName;
        Verify.That(Policy(typeof(ReportsController), "List") == WorkRateLimits.ReportRead && Policy(typeof(ReportsController), "Data") == WorkRateLimits.ReportRead && Policy(typeof(ReportsTestController), "Index") == WorkRateLimits.ReportRead && Policy(typeof(TeacherReportsTestController), "Index") == WorkRateLimits.ReportRead &&
            Policy(typeof(TeacherReportsController), "List") == WorkRateLimits.ReportRead && Policy(typeof(TeacherReportsController), "Data") == WorkRateLimits.ReportRead && Policy(typeof(TeacherReportsController), "Excel") == "report-export" &&
            Policy(typeof(TeacherReportsController), "Pdf") == "report-export" &&
            Policy(typeof(AdminReportsController), "List") == WorkRateLimits.ReportRead && Policy(typeof(AdminReportsController), "Data") == WorkRateLimits.ReportRead && Policy(typeof(AdminReportsController), "Excel") == "report-export" &&
            Policy(typeof(AdminReportsController), "Pdf") == "report-export" &&
            Policy(typeof(ReportsController), "Excel") == "report-export" && Policy(typeof(ReportsController), "Pdf") == "report-export" &&
            Policy(typeof(ReportsController), "Analysis") == WorkRateLimits.ReportAnalysis && Policy(typeof(ReportsController), "Ask") == WorkRateLimits.ReportAnalysis &&
            Policy(typeof(TeacherLessonPlanController), "Build") == WorkRateLimits.LessonFiles && Policy(typeof(TeacherAiStudioController), "Export") == WorkRateLimits.LessonFiles &&
            Policy(typeof(Orbit.Web.Areas.Teacher.Controllers.LessonPlansController), "ExportTemplate") == WorkRateLimits.LessonFiles, "every report and lesson file action has the limit of its cost");
        await using var services = new ServiceCollection().AddLogging().AddMetrics().AddRateLimiter(x => { x.RejectionStatusCode = 429; x.AddWorkLimits(); }).BuildServiceProvider();
        var app = new ApplicationBuilder(services);
        app.UseRateLimiter();
        app.Run(context => { context.Response.StatusCode = 200; return Task.CompletedTask; });
        var pipeline = app.Build();
        async Task<int> Allowed(string policy, Guid user, int calls)
        {
            var allowed = 0;
            for (var i = 0; i < calls; i++)
            {
                var context = new DefaultHttpContext { RequestServices = services, User = TestWorld.SignedIn(user, "School") };
                context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(new EnableRateLimitingAttribute(policy)), policy));
                await pipeline(context);
                if (context.Response.StatusCode == 200) allowed++;
            }
            return allowed;
        }
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        var counts = new Dictionary<string, int>();
        foreach (var (policy, limit) in WorkRateLimits.PerMinute) counts[policy] = await Allowed(policy, first, limit + 5);
        // The count starts again each minute, so a run over that border may allow more, never fewer.
        Verify.That(WorkRateLimits.PerMinute.All(x => counts[x.Key] >= x.Value) && WorkRateLimits.PerMinute.Any(x => counts[x.Key] == x.Value), $"each limit stops the next request, and none uses up another ({string.Join(", ", counts.Select(x => $"{x.Key} {x.Value}"))})");
        Verify.That(await Allowed(WorkRateLimits.ReportAnalysis, second, 5) == 5, "the limit of one person does not stop another");
    }

    // ---- Small groups ------------------------------------------------------------------------------------------------------------------------

    /// <summary>Lessons with groups of different sizes, read through every way a manager can receive the report.</summary>
    private static async Task SmallGroupsAsync(TestWorld world)
    {
        Verify.Section("School reports: learning results of fewer than five students never leave the server");
        await world.ResetAiTablesAsync();
        const int Secret = 1234;
        var place = await Run(world.Services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            var now = DateTime.UtcNow;
            var year = await db.Set<AcademicYear>().SingleAsync(x => x.SchoolId == world.SchoolA && x.Status == "Active");
            var nine = await db.Set<Grade>().SingleAsync(x => x.SchoolId == world.SchoolA);
            var ten = new Grade { Id = Guid.NewGuid(), SchoolId = world.SchoolA, Name = "Grade 10", NormalizedName = "GRADE 10", NumericLevel = 10, CreatedAt = now, UpdatedAt = now };
            db.Add(ten);
            await db.SaveChangesAsync();
            Section New(Guid grade, string name) => new() { Id = Guid.NewGuid(), SchoolId = world.SchoolA, AcademicYearId = year.Id, GradeId = grade, Name = name, NormalizedName = name, CreatedAt = now, UpdatedAt = now };
            var sections = new[] { New(nine.Id, "P"), New(nine.Id, "Q"), New(nine.Id, "R"), New(ten.Id, "P") };
            db.AddRange(sections);
            await db.SaveChangesAsync();
            var people = new List<List<Guid>>();
            foreach (var (section, count) in sections.Zip([5, 5, 2, 6]))
            {
                var users = new List<Guid>();
                for (var i = 0; i < count; i++)
                {
                    var user = Guid.NewGuid();
                    var code = "G" + user.ToString("N")[..8];
                    db.Users.Add(new OrbitUser { Id = user, UserName = $"u{user:N}", NormalizedUserName = $"U{user:N}", Email = $"{user:N}@example.test", NormalizedEmail = $"{user:N}@EXAMPLE.TEST", DisplayName = code,
                        SecurityStamp = Guid.NewGuid().ToString("N"), ConcurrencyStamp = Guid.NewGuid().ToString("N") });
                    var record = new StudentRecord { Id = Guid.NewGuid(), UserId = user, FullName = code };
                    var member = new SchoolStudent { Id = Guid.NewGuid(), SchoolId = world.SchoolA, StudentId = record.Id, StudentCode = code, NormalizedCode = code.ToUpperInvariant(), Status = "Enrolled" };
                    db.Add(record);
                    db.Add(member);
                    await db.SaveChangesAsync();
                    var enrolled = new StudentEnrollment { Id = Guid.NewGuid(), SchoolId = world.SchoolA, AcademicYearId = year.Id, SchoolStudentId = member.Id, StudentId = record.Id, EnrolledAt = now.AddDays(-3), CreatedAt = now, UpdatedAt = now };
                    db.Add(enrolled);
                    await db.SaveChangesAsync();
                    db.Add(new EnrollmentPlacement { Id = Guid.NewGuid(), SchoolId = world.SchoolA, AcademicYearId = year.Id, EnrollmentId = enrolled.Id, SectionId = section.Id, EffectiveFrom = now.AddDays(-3),
                        GradeNameSnapshot = section.GradeId == ten.Id ? "Grade 10" : "Grade 9", SectionNameSnapshot = section.Name, ActorId = world.SchoolAdminA, CreatedAt = now });
                    await db.SaveChangesAsync();
                    users.Add(user);
                }
                people.Add(users);
            }
            void Lesson(string name, IEnumerable<Guid> students, Func<int, (int Correct, int Attempts)> result)
            {
                var node = new AiCurriculumNode { Id = Guid.NewGuid(), Kind = "Country", Code = name, NameAr = name, NameEn = name, CreatedAt = now, UpdatedAt = now };
                db.Add(node);
                foreach (var (student, i) in students.Select((x, i) => (x, i)))
                    db.Add(new AiLearningSession { Id = Guid.NewGuid(), StudentUserId = student, SchoolId = world.SchoolA, CurriculumEditionId = node.Id, CurriculumNodeId = node.Id, GradeCode = "9", SubjectCode = "Physics", Topic = name,
                        CorrectCount = result(i).Correct, AttemptCount = result(i).Attempts, CreatedAt = DateTimeOffset.UtcNow, LastActivityAt = DateTimeOffset.UtcNow });
            }
            Lesson("Forces", [.. people[0], .. people[1]], _ => (2, 4));                                  // two full sections
            Lesson("Energy", [.. people[0], .. people[1], .. people[2]], _ => (1, 4));                    // one section of two students
            Lesson("Light", [.. people[0], .. people[3].Take(2)], _ => (3, 4));                           // one grade of two students
            Lesson("Sound", people[0].Take(4), i => i == 0 ? (Secret, Secret * 2) : (1, 2));              // four students
            Lesson("Heat", people[0], i => i == 0 ? (Secret, Secret * 2) : (0, 0));                       // five opened it, one answered
            await db.SaveChangesAsync();
            return (Nine: nine.Id, Ten: ten.Id, P: sections[0].Id, R: sections[2].Id);
        });
        await using var services = TestWorld.BuildServices(true, customize: s => { s.AddOrbitReports(); s.AddIdentityCore<OrbitUser>().AddEntityFrameworkStores<OrbitIdentityContext>(); });
        async Task<ReportResult> Report(ReportQuery query) => (await Run(services, s => s.GetRequiredService<ReportService>().RunAsync(world.SchoolAdminA, "learning-topics", query, default))).Result!;
        // The lessons whose numbers are shown. A hidden one must have no number at all.
        async Task<string> Shown(ReportQuery query)
        {
            var report = await Report(query);
            var numbers = new[] { "students", "sessions", "attempts", "rate" };
            var broken = report.AllRows.Where(x => numbers.Any(n => x.Values[n] is null) && numbers.Any(n => x.Values[n] is not null)).ToList();
            return (broken.Count > 0 ? "PARTLY " : "") + string.Join(",", report.AllRows.Where(x => x.Values["rate"] is not null).Select(x => x.Values["lesson"]).Order());
        }
        var results = new[]
        {
            await Shown(new()), await Shown(new() { Grade = place.Nine }), await Shown(new() { Grade = place.Ten }), await Shown(new() { Section = place.P }), await Shown(new() { Section = place.R })
        };
        Verify.That(results[0] == "Energy,Forces,Light", $"the whole school: lessons with five students who answered ({results[0]})");
        Verify.That(results[1] == "Energy,Forces" && results[2] == "", $"a grade: hidden when another grade of the lesson is small, because the school's total minus this grade would show it ({results[1]} | {results[2]})");
        Verify.That(results[3] == "Forces" && results[4] == "", $"a section: hidden when another section of the grade is small ({results[3]} | {results[4]})");
        Verify.That((await Run(services, s => s.GetRequiredService<ReportService>().RunAsync(world.SchoolAdminA, "learning-topics", new() { Grade = place.Ten, Section = place.P }, default))).Failure == ReportFailure.InvalidFilter,
            "a class with another grade is refused");
        Verify.That(await Shown(new() { Search = "Sound" }) == "" && await Shown(new() { Sort = "attempts", Direction = "desc" }) == results[0] &&
            (await Report(new() { Sort = "attempts", Direction = "desc" })).AllRows.TakeLast(2).Select(x => x.Values["lesson"]).Order().SequenceEqual(["Heat", "Sound"]), "searching for a hidden lesson or sorting by its results shows nothing about them");
        var narrow = await Report(new() { From = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2)) });
        Verify.That(narrow.AllRows.Count == 5 && narrow.View.Filters.All(x => x.Type != ReportFilterType.DateRange), "a date range changes nothing and is not offered, so two ranges cannot be compared");

        var whole = await Report(new() { PageSize = 100 });
        var attempts = Convert.ToInt32(whole.View.Facts.Single(x => x.Key == "attempts").Value);
        Verify.That(attempts == Convert.ToInt32(whole.AllRows.Sum(x => Convert.ToInt32(x.Values["attempts"] ?? 0))) && whole.View.Charts.All(x => !x.Categories.Contains("Sound") && !x.Categories.Contains("Heat")), "the totals and the chart hold the shown lessons only");
        var controller = async (Func<ReportsController, Task<IActionResult>> work) => await Run(services, s => work(As(new ReportsController(s.GetRequiredService<ReportService>(), s.GetRequiredService<ReportAnalysisService>(),
            s.GetRequiredService<Orbit.Web.Documents.IPdfConverter>(), s.GetRequiredService<UserManager<OrbitUser>>(), s.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ReportsController>>()), world.SchoolAdminA, "School")));
        static string Parts(byte[] office)
        {
            using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(office));
            return string.Join("\n", zip.Entries.Select(x => { using var reader = new StreamReader(x.Open()); return reader.ReadToEnd(); }));
        }
        var outputs = new Dictionary<string, string>
        {
            ["data"] = JsonSerializer.Serialize(((JsonResult)await controller(c => c.Data("learning-topics", new() { PageSize = 100 }, default))).Value),
            ["Excel"] = Parts(((FileContentResult)await controller(c => c.Excel("learning-topics", new(), default))).FileContents),
            ["PDF source"] = Parts(ReportExport.Word(whole)),
            ["analysis"] = JsonSerializer.Serialize(((JsonResult)await controller(c => c.Analysis("learning-topics", new(), default))).Value),
            ["question"] = JsonSerializer.Serialize(((JsonResult)await controller(c => c.Ask(new ReportQuestion { Question = "Which concepts are difficult?" }, default))).Value)
        };
        var secrets = new[] { Secret, Secret * 2, Secret + 3, Secret * 2 + 6, attempts + Secret * 2, attempts + Secret * 2 + 6, attempts + Secret * 4 + 6 }.Select(x => x.ToString()).ToList();
        var leaks = outputs.Where(x => secrets.Any(y => System.Text.RegularExpressions.Regex.IsMatch(x.Value, $@"(?<!\d){y}(?!\d)"))).Select(x => x.Key).ToList();
        Verify.That(leaks.Count == 0 && outputs.Values.All(x => x.Length > 100), $"the results of a small group are in no output: {string.Join(", ", outputs.Keys)} {string.Join(", ", leaks)}");
        Verify.That(outputs["Excel"].Contains("Forces", StringComparison.Ordinal) && outputs["PDF source"].Contains("Sound", StringComparison.Ordinal), "the files hold the shown lessons, and the names of the hidden ones");
    }

    private static int Code(IActionResult result) => result switch
    {
        ForbidResult => 403,
        IStatusCodeActionResult { StatusCode: { } code } => code,
        JsonResult or FileResult => 200,
        _ => 0
    };

    private static T As<T>(T controller, Guid user, string role) where T : Controller
    {
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = TestWorld.SignedIn(user, role) } };
        return controller;
    }

    // ---- 1. What the attributes and constructors say --------------------------------------------------------------------------------------

    private static void Contracts()
    {
        Verify.Section("Controller boundaries: role, anti-forgery and verbs of the reviewed controllers");
        foreach (var (type, role) in new[] { (typeof(ReportsController), "School"), (typeof(TeacherReportsController), "Teacher"), (typeof(AdminReportsController), "Admin"), (typeof(TeacherReportsTestController), "Teacher"), (typeof(StudentAiTutorController), "Student"), (typeof(TeacherLessonPlanController), "Teacher"), (typeof(TeacherLessonTestController), "Teacher") })
        {
            // Also the actions of a base class of ORBIT, which the report controllers share.
            var actions = type.GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.DeclaringType!.Assembly == type.Assembly && !m.IsSpecialName).ToArray();
            Verify.That(type.GetCustomAttributes<AuthorizeAttribute>(true).Single().Roles == role && !type.GetCustomAttributes<AllowAnonymousAttribute>(true).Any() &&
                !actions.Any(a => a.GetCustomAttributes<AllowAnonymousAttribute>().Any()), $"{type.Name}: only the {role} role, and no action is anonymous");
            Verify.That(actions.All(a => a.GetCustomAttributes<HttpMethodAttribute>().Count() == 1), $"{type.Name}: every action names one HTTP verb ({actions.Length} actions)");
            var posts = actions.Where(a => a.GetCustomAttributes<HttpPostAttribute>().Any()).ToList();
            Verify.That(actions.All(a => a.GetCustomAttributes<HttpGetAttribute>().Any() || posts.Contains(a)) &&
                (posts.Count == 0 || type.GetCustomAttributes<AutoValidateAntiforgeryTokenAttribute>(true).Any()), $"{type.Name}: {posts.Count} POST actions, all with anti-forgery validation");
        }
    }

    // ---- 2. School reports -------------------------------------------------------------------------------------------------------------------

    private static async Task ReportsAsync(TestWorld world)
    {
        Verify.Section("Controller boundaries: a school manager reaches the reports of their own approved school only");
        using var services = TestWorld.BuildServices(true, customize: s => { s.AddOrbitReports(); s.AddIdentityCore<OrbitUser>().AddEntityFrameworkStores<OrbitIdentityContext>(); });
        var b = await SeedSchoolBAsync(world);
        async Task<IActionResult> Call(Guid user, string role, Func<ReportsController, Task<IActionResult>> work) => await Run(services, s => work(As(new ReportsController(
            s.GetRequiredService<ReportService>(), s.GetRequiredService<ReportAnalysisService>(), s.GetRequiredService<Orbit.Web.Documents.IPdfConverter>(), s.GetRequiredService<UserManager<OrbitUser>>(),
            s.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ReportsController>>()), user, role)));
        static string Text(IActionResult result) => JsonSerializer.Serialize((result as JsonResult)?.Value ?? (result as ObjectResult)?.Value);

        var keys = await Run(services, s => Task.FromResult(s.GetServices<IReport>().Where(r => r.Audience.HasFlag(ReportAudience.School)).Select(r => r.Key).ToList()));
        var (leaksToA, leaksToB, seenByA, failed) = (new List<string>(), new List<string>(), new List<string>(), new List<string>());
        foreach (var key in keys)
        {
            var a = await Call(world.SchoolAdminA, "School", c => c.Data(key, new ReportQuery { PageSize = 100 }, default));
            var other = await Call(world.SchoolAdminB, "School", c => c.Data(key, new ReportQuery { PageSize = 100 }, default));
            if (Code(a) != 200 || Code(other) != 200) failed.Add(key);
            if (Text(a).Contains(OnlyB, StringComparison.Ordinal)) leaksToA.Add(key);
            // The marks of school A: its people, its work and its two subjects. Which reports hold them shows for which ones this check can find a leak.
            bool HoldsA(IActionResult x) => new[] { "Lina Haddad", "Omar Khaled", "Sara Nasser", "Rami Saleh", "Huda Odeh", "Forces worksheet", "Physics", "Vacancy of A" }.Any(y => Text(x).Contains(y, StringComparison.Ordinal));
            if (HoldsA(a)) seenByA.Add(key);
            if (HoldsA(other)) leaksToB.Add(key);
        }
        Verify.That(keys.Count == 16 && failed.Count == 0, $"all 16 reports open for the managers of two schools {string.Join(", ", failed)}");
        Verify.That(seenByA.Count >= 10, $"{seenByA.Count} reports hold names or subjects of school A for its own manager, so a leak would be visible there (none in: {string.Join(", ", keys.Except(seenByA))})");
        Verify.That(leaksToA.Count == 0 && leaksToB.Count == 0, $"no report shows a name of the other school {string.Join(", ", leaksToA.Concat(leaksToB))}");

        foreach (var (who, name) in new[] { (world.SchoolAdminRemoved, "a removed manager"), (world.SchoolAdminPending, "the manager of a school that is not approved"), (world.TeacherA, "a teacher"), (world.StudentA, "a student"), (world.PlatformAdmin, "a platform admin") })
            Verify.That(Code(await Call(who, "School", c => c.List(null, default))) == 403 && Code(await Call(who, "School", c => c.Data("students", new(), default))) == 403,
                $"{name} gets 403 from the database check, even with the role claim");
        var foreign = new ReportQuery { School = world.SchoolB };
        var codes = new List<int>
        {
            Code(await Call(world.SchoolAdminA, "School", c => c.List(world.SchoolB, default))), Code(await Call(world.SchoolAdminA, "School", c => c.Data("students", foreign, default))),
            Code(await Call(world.SchoolAdminA, "School", c => c.Excel("students", foreign, default))), Code(await Call(world.SchoolAdminA, "School", c => c.Pdf("students", foreign, default))),
            Code(await Call(world.SchoolAdminA, "School", c => c.Analysis("students", foreign, default))),
            Code(await Call(world.SchoolAdminA, "School", c => c.Ask(new ReportQuestion { Question = "Which students need help?", School = world.SchoolB }, default)))
        };
        Verify.That(codes.All(x => x == 403), $"another school's id gets 403 from the list, data, Excel, PDF, analysis and question ({string.Join(", ", codes)})");
        Verify.That(Code(await Call(world.SchoolAdminA, "School", c => c.Data("students", new ReportQuery { Year = b.Year }, default))) == 404, "an academic year of another school is answered as not found");
        var filtered = await Call(world.SchoolAdminA, "School", c => c.Data("students", new ReportQuery { Section = b.Section }, default));
        var unknown = await Call(world.SchoolAdminA, "School", c => c.Data("students", new ReportQuery { Section = Guid.NewGuid() }, default));
        Verify.That(Code(filtered) == 400 && Text(filtered) == Text(unknown) && Text(filtered).Contains("filters", StringComparison.Ordinal) && !Text(filtered).Contains(OnlyB, StringComparison.Ordinal), "a class of another school as a filter is refused with the same answer as a class that does not exist");
        var both = Text(await Call(world.SchoolAdminBoth, "School", c => c.Data("students", new ReportQuery { School = world.SchoolA, PageSize = 100 }, default)));
        Verify.That(both.Contains("Lina Haddad", StringComparison.Ordinal) && !both.Contains(OnlyB, StringComparison.Ordinal), "a manager of two schools gets one school at a time");
        Verify.That(await Run(services, s => Task.FromResult(s.GetRequiredService<IReportExplainer>() is InactiveReportExplainer &&
            !s.GetRequiredService<Microsoft.Extensions.Options.IOptions<ReportAnalysisOptions>>().Value.Enabled)), "no model is connected to the report analysis");
    }

    /// <summary>Puts a marker into the names of school B's year, grade and student (made by RecordsChecks), so they are recognisable in any report.</summary>
    private static async Task<(Guid Year, Guid Section)> SeedSchoolBAsync(TestWorld world) => await Run(world.Services, async s =>
    {
        var db = s.GetRequiredService<OrbitIdentityContext>();
        var year = await db.Set<AcademicYear>().SingleAsync(x => x.SchoolId == world.SchoolB);
        year.Name = OnlyB + " year";
        var grade = await db.Set<Grade>().SingleAsync(x => x.SchoolId == world.SchoolB);
        grade.Name = OnlyB + " grade";
        (await db.Set<StudentRecord>().SingleAsync(x => x.UserId == world.StudentB)).FullName = OnlyB + " student";
        // A vacancy with an application in each school, so a leak in the two recruitment reports would be seen too.
        var subject = new SubjectCatalogEntry { Id = Guid.NewGuid(), Code = "boundary", NormalizedCode = "BOUNDARY", NameEn = "Boundary subject", NameAr = "مادة" };
        db.Add(subject);
        foreach (var (school, title) in new[] { (world.SchoolA, "Vacancy of A"), (world.SchoolB, OnlyB + " vacancy") })
        {
            var (user, vacancy) = (Guid.NewGuid(), Guid.NewGuid());
            db.Users.Add(new OrbitUser { Id = user, UserName = $"u{user:N}", NormalizedUserName = $"U{user:N}", Email = $"{user:N}@example.test", NormalizedEmail = $"{user:N}@EXAMPLE.TEST", DisplayName = title,
                SecurityStamp = Guid.NewGuid().ToString("N"), ConcurrencyStamp = Guid.NewGuid().ToString("N") });
            var applicant = new TeacherRecord { Id = Guid.NewGuid(), UserId = user, FullName = title + " applicant" };
            db.Add(applicant);
            db.Add(new RecruitmentOpportunity { Id = vacancy, SchoolId = school, SubjectId = subject.Id, Title = title, Location = "Amman", Employment = "FullTime", Experience = 1, Grades = "9", Skills = "x", Qualifications = "x", Description = "x",
                Status = "Published", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            db.Add(new RecruitmentApplication { Id = Guid.NewGuid(), SchoolId = school, OpportunityId = vacancy, TeacherId = applicant.Id, TeacherName = applicant.FullName, Qualification = "BSc", ExperienceYears = 1, Message = "x", Status = "Pending",
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow });
        }
        await db.SaveChangesAsync();
        return (year.Id, (await db.Set<Section>().SingleAsync(x => x.SchoolId == world.SchoolB)).Id);
    });

    // ---- 3. The lesson plan and the test page ------------------------------------------------------------------------------------------------

    private static async Task LessonPlanAsync(TestWorld world)
    {
        Verify.Section("Controller boundaries: only the owner reaches the plan, the review and the documents of a lesson");
        await world.ResetAiTablesAsync();
        var (node, _, _) = await SeedAsync(world);
        using var services = Build();
        await SwitchAsync(world, AiFeature.TeacherLessonStudio, true);
        var made = await Studio(services, s => s.GenerateAsync(world.Teacher, new TeacherStudioInput { NodeId = node, Topic = "force mass acceleration", Language = "en", Workflow = "Create", Strategy = "recommend", Format = "pptx" }, default));
        if (made.Id is not { } id) { Verify.That(false, $"a lesson to test with is made ({made.Status})"); return; }
        async Task<string> Version() => Convert.ToHexString((await Studio(services, s => s.GetAsync(world.Teacher, id, default)))!.Draft.Version);
        var version = await Version();
        async Task<int> Call(Guid user, string role, Func<TeacherLessonPlanController, Task<IActionResult>> work) => Code(await Run(services, s => work(As(new TeacherLessonPlanController(
            s.GetRequiredService<TeacherStudioAccess>(), s.GetRequiredService<TeacherStudioService>(), s.GetRequiredService<LessonOutputService>(),
            s.GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizer<TeacherAiResource>>()), user, role))));
        var actions = new (string Name, Func<TeacherLessonPlanController, Task<IActionResult>> Work)[]
        {
            ("plan", c => c.Plan(id, default)), ("save plan", c => c.SavePlan(id, new(version, [], null), default)), ("strategy", c => c.ChangeStrategy(id, new(version, ["inq"], null, null), default)),
            ("accept", c => c.Accept(id, "x", version, default)), ("outputs", c => c.Outputs(id, default)), ("preparation", c => c.Build(id, "preparation", true, default)), ("slides", c => c.Build(id, "pptx", true, default))
        };
        Verify.That(await Call(world.TeacherA, "Teacher", c => c.Plan(id, default)) == 200 && await Call(world.TeacherA, "Teacher", c => c.Outputs(id, default)) == 200, "the owner opens the plan and the documents");
        foreach (var (user, role, name) in new[] { (world.TeacherA2, "Teacher", "another teacher of the same school"), (world.IndependentTeacher, "Teacher", "a teacher without a school"), (world.TeacherInTwoSchools, "Teacher", "a teacher of two schools"), (world.TeacherA, "School", "the owner's account under another role") })
        {
            var codes = new List<int>();
            foreach (var action in actions) codes.Add(await Call(user, role, action.Work));
            Verify.That(codes.All(x => x == 404), $"{name} gets 404 from all {actions.Length} lesson actions ({string.Join(", ", codes)})");
        }
        Verify.That(await Version() == version, "the refused requests changed nothing in the lesson");
        await SwitchAsync(world, AiFeature.TeacherLessonStudio, false);
        Verify.That(await Call(world.TeacherA, "Teacher", c => c.Plan(id, default)) == 404 && await Call(world.TeacherA, "Teacher", c => c.Strategies(default)) == 404, "with the feature switched off the owner gets 404 too");

        async Task<int> TestPage(string environment, Guid user, string role) => Code(await Run(services, s => As(new TeacherLessonTestController(null!, new TestEnvironment { EnvironmentName = environment },
            s.GetRequiredService<TeacherStudioAccess>(), s.GetRequiredService<TeacherLessonCatalog>(), s.GetRequiredService<TeacherStudioService>()), user, role).Index(default)));
        await SwitchAsync(world, AiFeature.TeacherLessonStudio, true);
        Verify.That(await TestPage("Production", world.TeacherA, "Teacher") == 404 && await TestPage("Staging", world.TeacherA, "Teacher") == 404, "the test page does not exist outside the development and test environments");
        Verify.That(await TestPage("Development", world.StudentA, "Student") == 404, "in development it still needs a teacher account");
    }

    // ---- 4. The student tutor -----------------------------------------------------------------------------------------------------------------

    private static async Task TutorAsync(TestWorld world)
    {
        Verify.Section("Controller boundaries: only the student reaches their own tutor session, and an open answer stays on the server");
        await world.ResetAiTablesAsync();
        var (_, subject, _, _, _) = await StudentAiLearningChecks.SeedAsync(world);
        using var services = Build();
        await SwitchAsync(world, AiFeature.StudentLearning, true);
        var made = await Run(services, s => s.GetRequiredService<StudentAiLearningService>().CreateAsync(world.Student, subject, "force mass acceleration", "Smart", "en", default));
        if (made.SessionId is not { } id) { Verify.That(false, $"a session to test with is made ({made.Status})"); return; }
        // The session is written directly: no model is needed to test who may read it.
        await Run(services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            var tutor = new TutorState { Current = "c1", StartedAt = DateTimeOffset.UtcNow, Concepts = [new TutorConcept { Key = "c1", Name = "Force" }],
                Questions = [new TutorQuestion { Id = "q1", Concept = "c1", Prompt = "What is force measured in?", Expected = "SECRET-EXPECTED", Hint = "SECRET-HINT", Working = "SECRET-WORKING" }],
                Steps = [new TutorStep(1, "c1", "Question", "What is force measured in?", [], "q1", null, DateTimeOffset.UtcNow)] };
            (await db.Set<AiLearningSession>().SingleAsync(x => x.Id == id)).StateJson = JsonSerializer.Serialize(new LearningState { Tutor = tutor }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            return await db.SaveChangesAsync();
        });
        async Task<IActionResult> Call(Guid user, string role, Func<StudentAiTutorController, Task<IActionResult>> work) => await Run(services, s => work(As(new StudentAiTutorController(
            s.GetRequiredService<AiFeatureService>(), s.GetRequiredService<IAiPrincipalResolver>(), s.GetRequiredService<StudentAiLearningService>(), s.GetRequiredService<AiCurriculumService>()), user, role)));
        static string Text(IActionResult result) => JsonSerializer.Serialize((result as ObjectResult)?.Value);

        var own = await Call(world.StudentA, "Student", c => c.Current(id, default));
        Verify.That(Code(own) == 200 && Text(own).Contains("What is force measured in?", StringComparison.Ordinal), "the student opens their own session");
        Verify.That(!Text(own).Contains("SECRET", StringComparison.Ordinal), "the expected answer, the hint and the working of an open question are not sent");
        var turn = new TutorTurn(Guid.NewGuid(), null, "Finish", null, null);
        var actions = new Func<StudentAiTutorController, Task<IActionResult>>[] { c => c.Current(id, default), c => c.Open(id, new TutorOpen(null, false), default), c => c.Turn(id, turn, default) };
        foreach (var (user, role, name) in new[] { (world.StudentB, "Student", "a student of another school"), (world.IndependentStudent, "Student", "a student without a school"), (world.TeacherA, "Teacher", "a teacher"), (world.SchoolAdminA, "School", "the school's manager") })
        {
            var codes = new List<int>();
            foreach (var action in actions) codes.Add(Code(await Call(user, role, action)));
            Verify.That(codes.All(x => x == 404), $"{name} gets 404 when reading, opening or answering it ({string.Join(", ", codes)})");
        }
        Verify.That(Text(await Call(world.StudentB, "Student", c => c.Sessions(default))) == "[]" && Text(await Call(world.StudentA, "Student", c => c.Sessions(default))).Contains(id.ToString(), StringComparison.Ordinal),
            "the list of sessions holds the student's own sessions only");
        var hosted = await Call(world.StudentA, "Student", c => c.Open(id, new TutorOpen(null, true), default));
        Verify.That(Code(hosted) == 403 && Text(hosted).Contains("ExperimentalNotAllowed", StringComparison.Ordinal), "a student who is not a listed test account cannot switch to the hosted model");
        await SwitchAsync(world, AiFeature.StudentLearning, false);
        Verify.That(Code(await Call(world.StudentA, "Student", c => c.Current(id, default))) == 404 && Code(await Call(world.StudentA, "Student", c => c.Options(default))) == 404, "with the feature switched off the student gets 404 too");
    }

    private static ServiceProvider Build() => TestWorld.BuildServices(true, customize: s =>
    {
        Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy());
        Replace<IChatModelProvider>(s, new ScriptedChatProvider());
    });

    private static async Task SwitchAsync(TestWorld world, AiFeature feature, bool on) =>
        await Run(world.Services, async s => { await s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, feature, on, default); return true; });
}
