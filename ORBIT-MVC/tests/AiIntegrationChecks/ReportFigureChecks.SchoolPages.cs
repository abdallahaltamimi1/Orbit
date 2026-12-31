using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Areas.School.Controllers;
using Orbit.Web.Areas.School.Models.AcademicYears;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis;
using static TeacherStudioChecks;

/// <summary>The school workspace: the direct way to the dashboard, the single academic year page, the lists of people and the AI Reports questions.</summary>
internal static partial class ReportFigureChecks
{
    private static ControllerContext As(string user) => new() { HttpContext = new DefaultHttpContext { User = TestWorld.SignedIn(Users[user], "School") } };

    private static async Task SchoolPagesAsync(TestWorld world)
    {
        Verify.Section("School workspace: dashboard, academic year page, dropdowns and AI Reports questions");
        // Only the parts these two actions use are filled in.
        async Task<IActionResult> Account(string user, Func<AccountController, Task<IActionResult>> work) => await Run(services, async s =>
            await work(new AccountController(s.GetRequiredService<OrbitIdentityContext>(), null!, s.GetRequiredService<UserManager<OrbitUser>>(), null!, null!, null!, null!, null!, null!, null!,
                ActivatorUtilities.CreateInstance<SchoolLogoStorage>(s), null!, null!) { ControllerContext = As(user) }));
        Verify.That(await Account("manager", c => c.SchoolDashboard(default)) is RedirectToActionResult { ActionName: nameof(AccountController.SchoolManagement) }, "the old My Schools address leads a manager to the dashboard");
        Verify.That(await Account("manager", c => c.SchoolManagement(null, default)) is ViewResult { Model: IReadOnlyList<AccountController.SchoolLink> { Count: > 0 } }, "the dashboard opens without choosing a school first");
        Verify.That(await Account("manager", c => c.SchoolManagement(world.SchoolB, default)) is ForbidResult, "the dashboard of another school is refused");
        Verify.That(await Account("T1", c => c.SchoolManagement(null, default)) is RedirectToActionResult { ActionName: nameof(AccountController.SchoolDashboard) } && await Account("T1", c => c.SchoolDashboard(default)) is ViewResult,
            "a manager without an approved school sees the registration page, and is not sent round in a circle");

        async Task<IActionResult> Years(Guid? year, Guid? school = null) => await Run(services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            return await new AcademicYearsController(db, new SchoolAccess(db), s.GetRequiredService<UserManager<OrbitUser>>(), null!, null!) { ControllerContext = As("manager") }.Index(school ?? Id["school"], year, null, default);
        });
        async Task<string> States() => await Run(services, async s => string.Join(",", await s.GetRequiredService<OrbitIdentityContext>().Set<AcademicYear>().Where(y => y.SchoolId == Id["school"]).OrderBy(y => y.StartDate).Select(y => y.Status).ToListAsync()));
        var before = await States();
        Verify.That(await Years(null) is ViewResult { ViewName: "Sections", Model: GradesPage { Year.Status: "Active", Years.Count: > 1, Grades.Count: > 0 } }, "the year page starts with the grades and sections of the active year");
        Verify.That(await Years(Id["Y1"]) is ViewResult { Model: GradesPage { Year: { } shown } } && shown.Id == Id["Y1"], "another year is shown when it is chosen");
        Verify.That(await States() == before && before.Split(',').Count(x => x == "Active") == 1, "showing a year does not activate it");
        Verify.That(await Years(Guid.NewGuid()) is NotFoundResult && await Years(null, world.SchoolB) is ForbidResult, "an unknown year is not found, and another school is refused");

        async Task<IReadOnlyList<ReportOption>> People(string report, string filter, ReportQuery query) => (await ReportAsync(report, query)).View.Filters.Single(f => f.Name == filter).Options;
        Verify.That((await People("students", "student", new())).Count == 0, "no list of students before a class is chosen");
        var inClass = await People("students", "student", new() { Section = Id["9B"] });
        var hani = inClass.Single(o => o.Label.StartsWith("Hani Rami", StringComparison.Ordinal)).Value;
        foreach (var report in new[] { "students", "participation" })
            Same($"{report}: one student from the list", Rows(await ReportAsync(report, new() { Section = Id["9B"], Student = Guid.Parse(hani) }), "name"), "Hani Rami");
        Verify.That((await TryAsync("students", new() { Section = Id["9A"], Student = Guid.Parse(hani) })).Failure == "InvalidFilter" && (await TryAsync("students", new() { Student = Guid.Parse(hani) })).Failure == "InvalidFilter",
            "a student who is not in the chosen class is refused");
        foreach (var report in new[] { "teachers", "workload" })
        {
            var teacher = (await People(report, "teacher", new()))[0];
            var rows = (await ReportAsync(report, new() { Teacher = Guid.Parse(teacher.Value) })).AllRows;
            Verify.That(rows.Count == 1 && rows[0].Values.Values.Contains(teacher.Label), $"{report}: one teacher from the list");
        }

        foreach (var (page, english, arabic, expected) in new[]
                 {
                     ("academic-monitoring", "Which section has the lowest assignment submission rate?", "ما الشعبة الأقل في نسبة تسليم الواجبات؟", "class-engagement"),
                     ("school-students", "How many students are enrolled?", "كم عدد الطلاب المسجلين الآن؟", "students"),
                     ("school-teachers", "Which teacher has the highest teaching workload?", "من هو المعلم الأعلى في عبء التدريس؟", "workload"),
                     ("school-teachers", "Compare teacher activity using available report metrics.", "قارن نشاط المعلمين حسب المؤشرات المتاحة في التقارير.", "workload"),
                     ("school-sections", "Compare assignment submission rates between sections.", "قارن نسبة تسليم الواجبات بين الشعب.", "class-engagement"),
                     ("school-recruitment", "How many applications are awaiting review?", "كم عدد طلبات التوظيف بانتظار المراجعة؟", "applications"),
                     ("school-dashboard", "How has student engagement changed over time?", "كيف تغير تفاعل الطلاب مع الوقت؟", "participation-trend"),
                     ("school-timetables", "What is the state of the class timetables?", "ما حالة جداول الشعب؟", "timetables"),
                     ("school-subjects", "Who teaches each subject?", "من يدرس كل مادة؟", "teaching"),
                     ("school-promotions", "Compare the academic years.", "قارن السنوات الدراسية.", "years")
                 })
            Verify.That(ReportQuestions.Match(english)?.Key == expected && ReportQuestions.Match(arabic)?.Key == expected && AssistantPages.Find(page, ReportAudience.School)!.Questions.Contains((arabic, english)),
                $"{page}: \"{english}\" is answered by {expected} in both languages ({ReportQuestions.Match(english)?.Key}, {ReportQuestions.Match(arabic)?.Key})");
        Verify.That(ReportQuestions.AsksForFollowUp("Which students need additional follow-up?") && ReportQuestions.AsksForFollowUp("من الطلبة الذين يحتاجون متابعة إضافية؟"), "the follow-up question uses the follow-up rule");
        await MonitoringPagesAsync(world);
    }
}
