using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Documents;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis;
using static TeacherStudioChecks;
using S = DocumentFormat.OpenXml.Spreadsheet;

/// <summary>
/// The 16 school reports against one invented school whose figures were worked out by hand (see the comments in <see cref="SeedAsync"/>).
/// An expected value here is never copied from a report. Everything runs in the isolated test database.
/// </summary>
internal static partial class ReportFigureChecks
{
    private static readonly Dictionary<string, Guid> Id = [];
    private static readonly Dictionary<string, Guid> Users = [];
    private static ServiceProvider services = null!;

    /// <param name="schoolPagesOnly">Only the checks of the school workspace, which take a few seconds.</param>
    /// <param name="assistantOnly">Only the checks of the ORBIT assistant.</param>
    /// <param name="classroomOnly">Only the checks of the channel classrooms, videos, assignments and recommendations.</param>
    /// <param name="actionsOnly">Only the checks of the actions that the assistant carries out.</param>
    public static async Task RunAsync(TestWorld world, bool schoolPagesOnly = false, bool assistantOnly = false, bool classroomOnly = false, bool actionsOnly = false, bool studentWorkspaceOnly = false)
    {
        await world.ResetAiTablesAsync();
        await SeedAsync(world);
        await using var built = TestWorld.BuildServices(true, VisualStudioSettings(), s => { s.AddOrbitReports(); s.AddIdentityCore<OrbitUser>().AddEntityFrameworkStores<OrbitIdentityContext>(); });
        services = built;
        if (actionsOnly) { await TeacherDataAsync(world); await ActionsAsync(world); return; }
        if (studentWorkspaceOnly) { await TeacherDataAsync(world); await MonitoringPagesAsync(world, studentOnly: true); return; }
        if (classroomOnly) { await TeacherDataAsync(world); await MonitoringPagesAsync(world, classroomOnly: true); return; }
        if (schoolPagesOnly) { await TeacherDataAsync(world); await SchoolPagesAsync(world); return; }
        if (assistantOnly) { await TeacherDataAsync(world); Users["admin"] = world.PlatformAdmin; await UnifiedAssistantAsync(world); return; }
        await FiguresAsync();
        await PeriodsAndFiltersAsync(world);
        await SharedCalculationAsync();
        await TutorPrivacyAsync(world);
        await EveryReportAsync(ReportAudience.School, 16, ReportAsync);
        var filtered = await CallAsync(c => c.Excel("students", new() { Section = Id["9B"], Search = "Hani" }, default));
        Same("the Excel of a filtered report holds the filtered rows only", filtered is FileContentResult file ? string.Join(";", ReadExcel(file.FileContents).Sheets[0].Skip(1).Select(line => line.Split('|')[0])) : "no file", "Hani Rami");
        await TeacherReportsAsync(world);
        await PlatformReportsAsync(world);
        await EveryReportAsync(ReportAudience.Admin, 10, AdminAsync);
        await SchoolPagesAsync(world);
        await AssistantAsync(world);
        await UnifiedAssistantAsync(world);
        await ChangedClassAsync(world);
        await PdfAsync();
        await PdfFailuresAsync();
        await MonitoringPagesAsync(world, classroomOnly: true);   // these two are last: they add records, which would change the figures above
        await ActionsAsync(world);
    }

    /// <summary>
    /// The teacher studio settings of the application as Visual Studio starts it: its own files and the profile in launchSettings.json. An earlier version
    /// of these checks set the path of LibreOffice itself, so they passed while the application had none and every PDF export answered 503.
    /// </summary>
    private static Dictionary<string, string?> VisualStudioSettings()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Orbit.Web", "appsettings.json"))) folder = folder.Parent ?? throw new InvalidOperationException("Orbit.Web was not found above the checks.");
        var web = Path.Combine(folder.FullName, "Orbit.Web");
        var settings = new ConfigurationBuilder().AddJsonFile(Path.Combine(web, "appsettings.json")).AddJsonFile(Path.Combine(web, "appsettings.Development.json")).Build().AsEnumerable().ToDictionary(x => x.Key, x => x.Value);
        foreach (var variable in new ConfigurationBuilder().AddJsonFile(Path.Combine(web, "Properties", "launchSettings.json")).Build().GetSection("profiles:https:environmentVariables").GetChildren())
            settings[variable.Key.Replace("__", ":", StringComparison.Ordinal)] = variable.Value;
        return settings.Where(x => x.Key.StartsWith("Orbit:TeacherStudio:", StringComparison.OrdinalIgnoreCase)).ToDictionary(x => x.Key, x => x.Value);
    }

    // ---- Helpers ------------------------------------------------------------------------------------------------------------------------

    private static async Task<(ReportResult? Result, string Failure)> TryAsync(string key, ReportQuery? query = null, string language = "en") => await Run(services, async s =>
    {
        CultureInfo.CurrentUICulture = new CultureInfo(language);
        var (result, failure) = await s.GetRequiredService<ReportService>().RunAsync(Users["manager"], key, query ?? new(), default);
        return (result, failure.ToString());
    });

    private static async Task<ReportResult> ReportAsync(string key, ReportQuery? query = null, string language = "en")
    {
        var (result, failure) = await TryAsync(key, query ?? new() { PageSize = 100 }, language);
        return result ?? throw new InvalidOperationException($"{key}: {failure}");
    }

    private static string Text(object? value) => value switch
    {
        null => "-",
        string text => text,
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        _ => Convert.ToDecimal(value, CultureInfo.InvariantCulture).ToString("0.##", CultureInfo.InvariantCulture)
    };

    /// <summary>"first column|second column" per row, in the order of the report.</summary>
    private static string Rows(ReportResult report, params string[] keys) => string.Join("; ", report.AllRows.Select(row => string.Join("|", keys.Select(key => Text(row.Values.GetValueOrDefault(key))))));
    private static string Facts(ReportResult report) => string.Join(" ", report.View.Facts.Select(fact => $"{fact.Key}={Text(fact.Value)}"));
    private static string Chart(ReportResult report, string id, int series = 0) => report.View.Charts.FirstOrDefault(chart => chart.Id == id) is { } chart
        ? string.Join(" ", chart.Categories.Select((category, i) => $"{category}={Text(chart.Series[series].Values[i])}")) : "no chart";

    private static void Same(string what, string actual, string expected) => Verify.That(actual == expected, actual == expected ? what : $"{what}\n          expected: {expected}\n          actual:   {actual}");

    private static async Task<IActionResult> CallAsync(Func<ReportsController, Task<IActionResult>> work) => await Run(services, async s =>
    {
        CultureInfo.CurrentUICulture = new CultureInfo("en");
        var controller = new ReportsController(s.GetRequiredService<ReportService>(), s.GetRequiredService<ReportAnalysisService>(), s.GetRequiredService<IPdfConverter>(), s.GetRequiredService<UserManager<OrbitUser>>(),
            s.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ReportsController>>())
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = TestWorld.SignedIn(Users["manager"], "School") } } };
        return await work(controller);
    });

    private static int Code(IActionResult result) => result switch { IStatusCodeActionResult { StatusCode: { } code } => code, ObjectResult { Value: ProblemDetails { Status: { } status } } => status, JsonResult or FileResult => 200, ForbidResult => 403, _ => 0 };

    // ---- 1. Figures ---------------------------------------------------------------------------------------------------------------------

    private static async Task FiguresAsync()
    {
        Verify.Section("Report figures: people and structure, against numbers worked out by hand");
        var students = await ReportAsync("students");
        Same("students: records by status", Facts(students), "total=16 enrolled=14 completed=0 withdrawn=1 transferred=1 unplaced=1");
        Same("students: the chart counts enrolled students per grade", Chart(students, "by-grade"), "Grade 9=11 Grade 10=2");
        Same("students: a registration late in the evening in UTC has the date of Amman", Rows(await ReportAsync("students", new() { Search = "Nour" }), "name", "enrolled", "section"), "Nour Basem|2026-11-01|A");
        Same("students: last year", Facts(await ReportAsync("students", new() { Year = Id["Y1"] })), "total=3 enrolled=0 completed=3 withdrawn=0 transferred=0 unplaced=0");

        var registrations = await ReportAsync("registrations");
        Same("registrations: every month, also the one where nobody joined", Rows(registrations, "month", "joined", "withdrawn", "transferred", "completed"), "2026-09|14|0|0|0; 2026-10|0|1|0|0; 2026-11|2|0|1|0");
        Same("registrations: totals", Facts(registrations), "joined=16 left=2");
        Same("registrations: the line of students who left", Chart(registrations, "by-month", 1), "2026-09=0 2026-10=1 2026-11=1");

        var teachers = await ReportAsync("teachers");
        Same("teachers: totals", Facts(teachers), "teachers=4 active=3 without=0");
        Same("teachers: classes and assignments of each one", string.Join("; ", Rows(teachers, "name", "subjects", "classes", "assignments", "status").Split("; ").Order()),
            "Ahmad Nasser|Mathematics|1|1|Active; Ahmad Nasser|Physics|2|2|Active; Dana Karam|Mathematics|1|1|Active; Sami Issa||0|0|Inactive");
        Same("teachers: the chart by subject", Chart(teachers, "by-subject"), "Mathematics=2 Physics=1");

        var teaching = await ReportAsync("teaching");
        Same("teaching: totals count active assignments only", Facts(teaching), "active=4 teachers=3 classes=3");
        Same("teaching: one row per assignment, with the ended one", Rows(teaching, "grade", "section", "subject", "status"), "Grade 9|A|Mathematics|Active; Grade 9|A|Physics|Active; Grade 9|B|Physics|Active; Grade 10|A|Mathematics|Active; Grade 10|A|Physics|Ended");

        var workload = await ReportAsync("workload");
        Same("workload: no published timetable gives no number, not zero", Rows(workload, "periods", "days", "classes", "timetabled", "subjects", "students"), "2|2|2|1|1|11; 1|1|1|1|1|6; -|-|1|0|1|2");
        Same("workload: totals", Facts(workload), "teachers=3 average=1.5 highest=2 lowest=1 unknown=1");

        var classes = await ReportAsync("classes");
        Same("classes: each section", Rows(classes, "grade", "section", "students", "subjects", "teachers", "periods", "status"), "Grade 9|A|6|2|2|3|Active; Grade 9|B|5|1|1|-|Active; Grade 9|C|0|0|0|-|Archived; Grade 10|A|2|1|1|-|Active");
        Same("classes: totals (13 students in 4 sections are 3.25, shown as 3.3)", Facts(classes), "grades=2 sections=4 students=13 average=3.3 untimetabled=3");

        var years = await ReportAsync("years");
        Same("years: the change is empty for the first and for the coming year", Rows(years, "year", "students", "change", "withdrawn", "transferred", "sections", "teachers", "assignments", "promoted", "repeated", "graduated"),
            "2025/2026|3|-|0|0|1|0|1|1|0|1; 2026/2027|14|11|1|1|4|3|6|0|0|0; 2027/2028|0|-|0|0|0|0|0|0|0|0");

        var timetables = await ReportAsync("timetables");
        Same("timetables: the published periods in order", Rows(timetables, "section", "day", "period", "subject"), "A|Sunday|1|Physics; A|Sunday|2|Mathematics; A|Tuesday|2|Physics");
        Same("timetables: the chart by day", Chart(timetables, "by-day"), "Sunday=2 Monday=0 Tuesday=1 Wednesday=0 Thursday=0");

        Verify.Section("Report figures: assignments, shared lessons and participation");
        var assignments = await ReportAsync("assignments");
        Same("assignments: who was in the class at publication counts, and an assignment for nobody has no rate", Rows(assignments, "title", "published", "expected", "submitted", "rate", "late", "lateRate", "pending", "early", "evaluated", "status"),
            "Open task|2026-12-10|-|-|-|-|-|6|1|0|Published; Energy|2026-12-01|6|1|16.7|0|0|-|-|0|Closed; Fractions|2026-12-01|6|0|0|0|-|-|-|0|Published; For an empty class|2026-11-01|0|0|-|0|-|-|-|0|Published; " +
            "Forces|2026-10-01|13|6|46.2|1|16.7|-|-|1|Published; Sets|2026-09-10|1|1|100|0|0|-|-|0|Published");
        Same("assignments: totals", Facts(assignments), "assignments=6 expected=26 submitted=8 missing=18 late=1 rate=30.8 lateRate=12.5 pending=6");
        Same("assignments: the rate by subject", Chart(assignments, "by-subject"), "Mathematics=14.3 Physics=36.8");
        Same("assignments: one class of an assignment for two classes", Rows(await ReportAsync("assignments", new() { Section = Id["9B"] }), "title", "classes", "expected", "submitted", "rate"), "Forces|Grade 9 B|6|2|33.3");
        Same("assignments: one of two teachers with the same name", Rows(await ReportAsync("assignments", new() { Teacher = Id["T1"] }), "title"), "Open task; Energy; For an empty class; Forces");

        var lessons = await ReportAsync("shared-lessons");
        Same("shared lessons: private, hidden and ordinary posts are left out", Rows(lessons, "title", "source", "subject", "shared", "status"), "Fractions intro|Channel lesson|Mathematics|2026-11-02|Shared; Newton|Lesson plan|Physics|2026-10-05|Shared; Old plan|Lesson plan|Physics|2026-09-20|No longer shared");
        Same("shared lessons: two teachers with the same name are two teachers", Facts(lessons), "lessons=3 plans=2 posts=1 teachers=2");

        var participation = await ReportAsync("participation");
        var byName = participation.AllRows.ToDictionary(row => (string)row.Values["name"]!, row => string.Join("|", new[] { "expected", "submitted", "late", "rate", "comments", "last" }.Select(key => Text(row.Values.GetValueOrDefault(key)))));
        Same("participation: one student with work and comments", byName["أحمد علي"], "3|2|0|66.7|2|2026-12-11");
        Same("participation: a late submission", byName["Basma Nabil"], "3|1|1|33.3|0|2026-10-20");
        Same("participation: nothing submitted is 0%", byName["Faris Omar"], "3|0|0|0|0|-");
        Same("participation: nothing expected is no rate", byName["Omar Unplaced"], "0|0|0|-|0|-");
        Same("participation: a student who left still counts, with the status shown", byName["Laila Gone"] + "|" + Rows(await ReportAsync("participation", new() { Search = "Laila" }), "status", "class"), "1|1|0|100|0|2026-10-02|Withdrawn|Grade 9 B");
        const string Totals = "students=16 active=8 activeRate=50 comments=3", Work = "expected=26 submitted=8 rate=30.8 lateRate=12.5 pending=6";
        Same("participation: totals", Facts(participation), $"{Totals} {Work}");
        Same("participation: the spread", Chart(participation, "spread"), "0%=7 1-49%=2 50-79%=1 80-100%=4");
        Verify.That(!participation.View.Columns.Any(column => column.Key == "lessons") && !participation.View.Facts.Any(fact => fact.Key == "lessons") && participation.AllRows.All(row => !row.Values.ContainsKey("lessons")),
            "participation: no named student has a number of AI tutor lessons");

        var engagement = await ReportAsync("class-engagement");
        Same("class engagement: each class", Rows(engagement, "class", "students", "active", "activeRate", "expected", "submitted", "late", "rate", "pending", "early", "comments"),
            "Grade 9 A|7|4|57.1|19|5|1|26.3|6|1|2; Grade 9 B|6|3|50|6|2|0|33.3|0|0|1; Grade 10 A|2|1|50|1|1|0|100|0|0|0; Not placed|1|0|0|0|0|0|-|0|0|0");
        Same("class engagement: the same totals as participation", Facts(engagement), $"classes=3 {Totals} {Work}");
        Same("class engagement: the chart holds the classes only", Chart(engagement, "rates"), "Grade 9 A=26.3 Grade 9 B=33.3 Grade 10 A=100");

        var trend = await ReportAsync("participation-trend");
        Same("participation over time: every week, quiet ones as zero", Rows(trend, "week", "active", "submissions", "comments"),
            "2026-08-30|0|0|0; 2026-09-06|1|1|0; 2026-09-13|0|0|0; 2026-09-20|0|0|0; 2026-09-27|3|3|0; 2026-10-04|4|2|3; 2026-10-11|0|0|0; 2026-10-18|1|1|0; 2026-10-25|0|0|0; 2026-11-01|0|0|0; 2026-11-08|0|0|0; 2026-11-15|0|0|0; 2026-11-22|0|0|0; 2026-11-29|1|1|0; 2026-12-06|1|1|0");
        Same("participation over time: the same students, and all nine submissions, one more than in the submission rate", Facts(trend), $"weeks=15 {Totals} submissions=9");

        Verify.Section("Report figures: recruitment");
        var recruitment = await ReportAsync("recruitment");
        Same("recruitment: each vacancy", Rows(recruitment, "title", "subject", "employment", "status", "applications", "waiting", "shortlisted", "interviews", "accepted", "rejected"),
            "Math teacher|Mathematics|Part time|Draft|0|0|0|0|0|0; Physics teacher|Physics|Full time|Published|5|2|1|2|1|1");
        Same("recruitment: totals", Facts(recruitment), "vacancies=2 open=1 applications=5 waiting=2 interviews=2 accepted=1");
        Same("recruitment: applications by stage", Chart(recruitment, "stages"), "Waiting=2 Shortlisted=1 Accepted=1 Rejected=1");
        var applications = await ReportAsync("applications");
        Same("applications: totals", Facts(applications), "applications=5 pending=1 review=1 shortlisted=1 accepted=1 rejected=1");
        Same("applications: a cancelled interview has no date", Rows(applications, "vacancy", "status", "interview"), "Physics teacher|Rejected|-; Physics teacher|Accepted|2026-11-21; Physics teacher|Shortlisted|2026-11-20; Physics teacher|In review|-; Physics teacher|Pending|-");
        var subject = recruitment.View.Filters.Single(filter => filter.Name == "subject");
        Same("recruitment: the subjects offered are those of the school's vacancies", string.Join(",", subject.Options.Select(option => option.Label).Order()), "Mathematics,Physics");
        if (subject.Options.FirstOrDefault(option => option.Label == "Physics") is { } physics)
            Same("recruitment: choosing one keeps its vacancies", Rows(await ReportAsync("recruitment", new() { Subject = Guid.Parse(physics.Value) }), "title"), "Physics teacher");
    }

    // ---- 2. Periods, filters, sorting ---------------------------------------------------------------------------------------------------

    private static async Task PeriodsAndFiltersAsync(TestWorld world)
    {
        Verify.Section("Report filters: periods, cascades and combinations");
        var day = new DateOnly(2026, 12, 1);
        Same("a one-day period uses the calendar of Amman", Rows(await ReportAsync("assignments", new() { From = day, To = day }), "title"), "Energy; Fractions");
        Same("a one-day period counts the students of that day", Facts(await ReportAsync("participation", new() { From = day, To = day })), "students=14 active=0 activeRate=0 comments=0 expected=12 submitted=1 rate=8.3 lateRate=0 pending=0");
        Same("a grade", Facts(await ReportAsync("students", new() { Grade = Id["G10"] })), "total=2 enrolled=2 completed=0 withdrawn=0 transferred=0 unplaced=0");
        Same("a grade and one of its classes", Facts(await ReportAsync("students", new() { Grade = Id["G9"], Section = Id["9B"] })), "total=6 enrolled=5 completed=0 withdrawn=1 transferred=0 unplaced=0");
        Same("a status", Rows(await ReportAsync("students", new() { Status = "Withdrawn" }), "name", "ended"), "Laila Gone|2026-10-15");
        var none = await ReportAsync("participation", new() { Section = Id["9C"] });
        Verify.That(none.View.Availability == ReportAvailability.Empty, $"a class without students is Empty, not NotRecorded: the school does have this data ({none.View.Availability})");
        var noClass = await ReportAsync("class-engagement", new() { Grade = Id["G9"], From = new DateOnly(2027, 5, 1) }) is { } x ? x.View.Availability : default;
        Verify.That(noClass != ReportAvailability.NotRecorded, $"a filter never turns recorded data into NotRecorded ({noClass})");
        Verify.That((await ReportAsync("participation", new() { Year = Id["Y3"] })).View.Availability == ReportAvailability.NotRecorded, "a year without any data is NotRecorded");

        async Task Refused(string what, string key, ReportQuery query)
        {
            var codes = new[] { Code(await CallAsync(c => c.Data(key, query, default))), Code(await CallAsync(c => c.Excel(key, query, default))), Code(await CallAsync(c => c.Pdf(key, query, default))), Code(await CallAsync(c => c.Analysis(key, query, default))) };
            Verify.That(codes.All(code => code == 400), $"{what}: refused with 400 for the page, Excel, PDF and analysis ({string.Join(", ", codes)})");
        }
        var foreign = await Run(services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            return (Teacher: (await db.Set<SchoolTeacher>().FirstAsync(t => t.SchoolId == world.SchoolB)).Id, Any: Guid.NewGuid());
        });
        await Refused("a class of another year", "students", new() { Section = Id["9A-old"] });
        await Refused("a class that is not in the chosen grade", "students", new() { Grade = Id["G10"], Section = Id["9A"] });
        await Refused("a teacher of another school", "teaching", new() { Teacher = foreign.Teacher });
        await Refused("a grade that does not exist", "students", new() { Grade = foreign.Any });
        await Refused("a subject nobody teaches this year", "assignments", new() { Subject = Id["Chemistry"] });
        await Refused("a teacher who does not teach the chosen class", "teaching", new() { Section = Id["9B"], Teacher = Id["T3"] });
        await Refused("an unknown status", "students", new() { Status = "Nonsense" });

        async Task<string> Options(string key, string name, ReportQuery query) => string.Join(",", (await ReportAsync(key, query)).View.Filters.Single(filter => filter.Name == name).Options.Select(option => option.Label).Order());
        Same("the subjects offered are taught this year", await Options("teaching", "subject", new()), "Mathematics,Physics");
        Same("the subjects offered fit the chosen class", await Options("teaching", "subject", new() { Section = Id["9B"] }), "Physics");
        Same("the teachers offered teach this year", await Options("teaching", "teacher", new()), "Ahmad Nasser,Ahmad Nasser,Dana Karam");
        Same("the teachers offered fit the chosen class and subject", await Options("teaching", "teacher", new() { Section = Id["9A"], Subject = Id["Math"] }), "Ahmad Nasser");
        Same("the classes offered belong to the chosen year", await Options("students", "section", new() { Year = Id["Y1"] }), "Grade 9 A");

        var plain = Facts(await ReportAsync("class-engagement"));
        Same("a filter the report does not offer changes nothing", Facts(await ReportAsync("class-engagement", new() { Section = Id["9A"], Status = "x" })), plain);
        Same("search is ignored where the report has no search", Rows(await ReportAsync("registrations", new() { Search = "2026-10" }), "month"), "2026-09; 2026-10; 2026-11");

        Verify.Section("Report search and sorting");
        Same("search finds an Arabic name without its hamza", Rows(await ReportAsync("students", new() { Search = "احمد" }), "name"), "أحمد علي");
        var searched = await ReportAsync("students", new() { Search = "احمد" });
        Same("search narrows the table, not the summary", Facts(searched), "total=16 enrolled=14 completed=0 withdrawn=1 transferred=1 unplaced=1");
        Verify.That(searched.View.Notes.Any(note => note.Contains("search", StringComparison.OrdinalIgnoreCase)), "and the report says so, also in its files");
        var byClass = (await ReportAsync("participation", new() { Sort = "class", Direction = "asc", PageSize = 100 })).AllRows.Select(row => (string)row.Values["class"]!).ToList();
        Same("sorting participation by class keeps each class together", string.Join(",", byClass.Where((name, i) => i == 0 || byClass[i - 1] != name)), "Grade 9 A,Grade 9 B,Grade 10 A,Not placed");
        var page2 = await ReportAsync("students", new() { Page = 2, PageSize = 5, Sort = "code", Direction = "asc" });
        Same("page 2 of 5", $"{page2.View.Rows.Count} {page2.View.TotalRows} " + string.Join(",", page2.View.Rows.Select(row => row.Values["code"])), "5 16 R06,R07,R08,R09,R10");
        var percent = typeof(SchoolReport).GetMethod("Percent", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [1, 16]);
        Same("1 of 16 is 6.25%, rounded like Excel does", Text(percent), "6.3");
    }

    // ---- 2b. One calculation for Academic Monitoring and the reports ----------------------------------------------------------------------

    private static async Task<IActionResult> MonitoringAsync(AcademicMonitoringController.Filters filter, string user = "manager", string role = "School") => await Run(services, async s =>
    {
        var db = s.GetRequiredService<OrbitIdentityContext>();
        var controller = new AcademicMonitoringController(db, new SchoolAccess(db), new AcademicMonitoringQueries(db), s.GetRequiredService<ParticipationMetrics>(),
            new ExamGradeQueries(db), new SchoolChannelAccess(db), s.GetRequiredService<UserManager<OrbitUser>>())
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = TestWorld.SignedIn(Users[user], role) } } };
        return await controller.Index(Id["school"], filter, default);
    });

    private static async Task<string> MonitoringFigures(AcademicMonitoringController.Filters filter, string user = "manager", string role = "School")
    {
        // Reconcile operational rows with the same report expectations, without a dashboard in Monitoring.
        filter.Tab = "assignments";
        var parts = new List<ParticipationMetrics.Compliance>();
        while (true)
        {
            if (await MonitoringAsync(filter, user, role) is not ViewResult { Model: AcademicMonitoringController.Overview page }) return "no page";
            parts.AddRange(page.WorkItems.Select(row => row.Due < DateTimeOffset.UtcNow
                ? new ParticipationMetrics.Compliance(row.Expected, row.Received, row.Late, 0, 0)
                : new ParticipationMetrics.Compliance(0, 0, 0, row.Expected, row.Received)));
            if (!page.HasNext) break;
            filter.Page++;
        }
        var w = ParticipationMetrics.Compliance.Sum(parts);
        return $"{w.Submitted}/{w.Expected} rate={Text(w.SubmissionRate)} late={w.Late} lateRate={Text(w.LateRate)} pending={w.Pending} early={w.Early}";
    }

    private static string Work(ReportResult report)
    {
        ReportFact Fact(string key) => report.View.Facts.Single(fact => fact.Key == key);
        var (rate, late, pending) = (Fact("rate"), Fact("lateRate"), Fact("pending"));
        return $"{rate.Note!.Replace(" of ", "/")} rate={Text(rate.Value)} late={late.Note!.Split(' ')[0]} lateRate={Text(late.Value)} pending={Text(pending.Value)} early={pending.Note!.Split(' ')[0]}";
    }

    private static async Task SharedCalculationAsync()
    {
        Verify.Section("One calculation: Academic Monitoring and the reports give the same figures for the same filters");
        Same("monitoring: the active year when none is chosen", await MonitoringFigures(new()), "8/26 rate=30.8 late=1 lateRate=12.5 pending=6 early=1");
        Same("monitoring: an earlier year when chosen", await MonitoringFigures(new() { YearId = Id["Y1"] }), "1/3 rate=33.3 late=0 lateRate=0 pending=0 early=0");
        Same("monitoring: a class of an earlier year opens that year", await MonitoringFigures(new() { SectionId = Id["9A-old"] }), "1/3 rate=33.3 late=0 lateRate=0 pending=0 early=0");
        Same("monitoring: a class that does not fit the chosen year is dropped", await MonitoringFigures(new() { YearId = Id["Y1"], SectionId = Id["9A"] }), "1/3 rate=33.3 late=0 lateRate=0 pending=0 early=0");
        Same("monitoring: a teacher sees the own classes and subject only", await MonitoringFigures(new(), "T2", "Teacher"), "0/6 rate=0 late=0 lateRate=- pending=0 early=0");
        Verify.That(await MonitoringAsync(new() { YearId = Guid.NewGuid() }) is BadRequestResult && await MonitoringAsync(new(), "a1", "School") is ForbidResult, "monitoring: an unknown year and a person without the school are refused");
        Same("reports: students who finished the earlier year count in it", Facts(await ReportAsync("participation", new() { Year = Id["Y1"] })), "students=3 active=1 activeRate=33.3 comments=0 expected=3 submitted=1 rate=33.3 lateRate=0 pending=0");

        var different = new List<string>();
        foreach (var (name, query, page) in new (string, Func<ReportQuery>, AcademicMonitoringController.Filters?)[]
        {
            ("everything", () => new(), new()), ("earlier year", () => new() { Year = Id["Y1"] }, new() { YearId = Id["Y1"] }), ("grade 9", () => new() { Grade = Id["G9"] }, new() { GradeId = Id["G9"] }),
            ("9 A", () => new() { Section = Id["9A"] }, new() { SectionId = Id["9A"] }), ("9 B", () => new() { Section = Id["9B"] }, new() { SectionId = Id["9B"] }),
            ("physics", () => new() { Subject = Id["Physics"] }, new() { SubjectId = Id["Physics"] }), ("grade 9 mathematics", () => new() { Grade = Id["G9"], Subject = Id["Math"] }, new() { GradeId = Id["G9"], SubjectId = Id["Math"] }),
            ("October", () => new() { From = new(2026, 10, 1), To = new(2026, 10, 31) }, null), ("4 October", () => new() { From = new(2026, 10, 4), To = new(2026, 10, 4) }, null)
        })
        {
            // The comparison has no class filter: its row of the class must hold the same numbers.
            var asked = query();
            var student = await ReportAsync("participation", query());
            var results = new List<string> { Work(student), Work(await ReportAsync("assignments", query())) };
            if (page is not null) results.Add(await MonitoringFigures(page));
            var compared = query();
            compared.Section = null;
            var comparison = await ReportAsync("class-engagement", compared);
            string Activity(ReportResult report) => string.Join(" ", Facts(report).Split(' ').Where(fact => fact.StartsWith("students", StringComparison.Ordinal) || fact.StartsWith("active", StringComparison.Ordinal) || fact.StartsWith("comments", StringComparison.Ordinal)));
            var activity = new List<string> { Activity(student) };
            if (asked.Section is null) { results.Add(Work(comparison)); activity.Add(Activity(comparison)); }
            else
            {
                var row = comparison.AllRows.Single(r => (string)r.Values["class"]! == (asked.Section == Id["9A"] ? "Grade 9 A" : "Grade 9 B")).Values;
                activity.Add($"students={Text(row["students"])} active={Text(row["active"])} activeRate={Text(row["activeRate"])} comments={Text(row["comments"])}");
                results.Add($"{Text(row["submitted"])}/{Text(row["expected"])} rate={Text(row["rate"])} late={Text(row["late"])} lateRate={Text(row["lateRate"])} pending={Text(row["pending"])} early={Text(row["early"])}");
            }
            if (asked.Subject is null) activity.Add(Activity(await ReportAsync("participation-trend", query())));
            if (results.Distinct().Count() > 1 || activity.Distinct().Count() > 1) different.Add($"{name}: {string.Join(" | ", results.Concat(activity))}");
        }
        Verify.That(different.Count == 0, $"nine filter choices: the same submission and activity figures on the page and in every report that has them {string.Join("\n          ", different)}");
        var excel = await CallAsync(c => c.Excel("participation", new() { Section = Id["9B"] }, default));
        var summary = excel is FileContentResult file ? string.Join("\n", ReadExcel(file.FileContents).Sheets[1]) : "";
        Verify.That(summary.Contains("Submission rate|0.333", StringComparison.Ordinal) && summary.Contains("Active student rate|0.5", StringComparison.Ordinal), "the Excel file of a filtered report holds the same rates");
    }

    // ---- 2c. Teacher reports ---------------------------------------------------------------------------------------------------------------

    private static async Task<(ReportResult? Result, string Failure)> TryTeacherAsync(string user, string key, ReportQuery? query = null, string language = "en") => await Run(services, async s =>
    {
        CultureInfo.CurrentUICulture = new CultureInfo(language);
        var (result, failure) = await s.GetRequiredService<ReportService>().RunAsync(Users[user], key, query ?? new(), default, ReportAudience.Teacher);
        return (result, failure.ToString());
    });

    private static async Task<ReportResult> TeacherAsync(string user, string key, ReportQuery? query = null, string language = "en")
    {
        var (result, failure) = await TryTeacherAsync(user, key, query, language);
        return result ?? throw new InvalidOperationException($"{user} {key}: {failure}");
    }

    private static async Task<IActionResult> CallTeacherAsync(string user, string role, Func<TeacherReportsController, Task<IActionResult>> work) => await Run(services, async s =>
    {
        CultureInfo.CurrentUICulture = new CultureInfo("en");
        return await work(new TeacherReportsController(s.GetRequiredService<ReportService>(), s.GetRequiredService<IPdfConverter>(), s.GetRequiredService<UserManager<OrbitUser>>(), s.GetRequiredService<Microsoft.Extensions.Logging.ILogger<TeacherReportsController>>())
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = TestWorld.SignedIn(Users[user], role) } } });
    });

    private static string Options(ReportResult report, string filter) => string.Join(", ", report.View.Filters.Single(f => f.Name == filter).Options.Select(o => o.Label));

    /// <summary>The roles of the teachers, a class of last year and the release of one evaluation.</summary>
    private static async Task TeacherDataAsync(TestWorld world) =>
        await Run(world.Services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            var role = (await db.Roles.SingleAsync(r => r.NormalizedName == "TEACHER")).Id;
            foreach (var teacher in new[] { "T1", "T2", "T3", "T4" }) db.Add(new IdentityUserRole<Guid> { UserId = Users[teacher], RoleId = role });
            db.Add(new TeachingAssignment { Id = Guid.NewGuid(), SchoolId = Id["school"], AcademicYearId = Id["Y1"], SectionId = Id["9A-old"], SubjectId = Id["Physics"], SchoolTeacherId = Id["T1"], Status = "Active", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
            // The release of 18 of 20 for a1, as the application records it. The evaluation of a2 is still a draft.
            var evaluation = await db.Set<AssignmentEvaluation>().SingleAsync(e => e.SubmissionId == Id["Forces-a1"]);
            db.Add(new AssignmentEvaluationAudit { Id = Guid.NewGuid(), EvaluationId = evaluation.Id, Revision = 1, ActorId = Users["T1"], OccurredAt = At("2026-10-05 08:00"), Action = "Published", NewScore = 18, NewFeedback = "Good", NewState = "Published" });
            await db.SaveChangesAsync();
            return true;
        });

    /// <summary>
    /// T1 teaches physics in 9 A and 9 B, T2 mathematics in 9 A, T3 mathematics in 10 A, T4 is inactive. The comments are in the mathematics channel of 9 A.
    /// T1 by hand: Forces 7 + 6 and Energy 6 = 19 expected; a1, a2 late, a3, t1, b1, b6 and a1 = 7 submitted; Open task 6, one early.
    /// </summary>
    private static async Task TeacherReportsAsync(TestWorld world)
    {
        Verify.Section("Teacher reports: figures worked out by hand");
        await TeacherDataAsync(world);
        const string Work = "expected=19 submitted=7 rate=36.8 lateRate=14.3 pending=6", Activity = "students=13 active=6 activeRate=46.2 comments=0";
        var classes = await TeacherAsync("T1", "my-classes");
        Same("my classes", Rows(classes, "class", "subject", "students", "assignments", "expected", "submitted", "rate", "late", "pending", "early", "evaluated", "average", "waiting"),
            "Grade 9 A|Physics|7|3|13|5|38.5|1|6|1|1|90|5; Grade 9 B|Physics|6|1|6|2|33.3|0|0|0|0|-|2");
        Same("my classes: totals", Facts(classes), $"classes=2 subjects=1 students=13 assignments=3 {Work} average=90 waiting=7");
        Same("my classes: the evaluation chart keeps a missing value empty", Chart(classes, "results"), "Grade 9 A · Physics=90 Grade 9 B · Physics=-");
        var assignments = await TeacherAsync("T1", "assignments");
        Same("assignments: own classes only, with evaluations", Rows(assignments, "title", "classes", "expected", "submitted", "rate", "pending", "evaluated", "average", "waiting"),
            "Open task|Grade 9 A|-|-|-|6|0|-|1; Energy|Grade 9 A|6|1|16.7|-|0|-|1; Forces|Grade 9 A, Grade 9 B|13|6|46.2|-|1|90|5");
        Same("assignments: totals", Facts(assignments), $"assignments=3 expected=19 submitted=7 missing=12 late=1 rate=36.8 lateRate=14.3 pending=6 average=90 waiting=7");
        Same("assignments: performance chart, oldest first", Chart(assignments, "by-assignment") + " / " + Chart(assignments, "by-assignment", 1), "Forces=46.2 Energy=16.7 Open task=- / Forces=90 Energy=- Open task=-");
        Same("assignments: an assignment of two classes shows and counts one class when it is chosen", Rows(await TeacherAsync("T1", "assignments", new() { Section = Id["9B"] }), "title", "classes", "expected", "evaluated", "waiting"), "Forces|Grade 9 B|6|0|2");
        var engagement = await TeacherAsync("T1", "class-engagement");
        Same("section comparison", Rows(engagement, "class", "students", "active", "expected", "submitted", "comments"), "Grade 9 A|7|4|13|5|0; Grade 9 B|6|2|6|2|0");
        foreach (var key in new[] { "participation", "class-engagement", "participation-trend" })
            Verify.That(Facts(await TeacherAsync("T1", key)).Contains(Activity, StringComparison.Ordinal), $"{key}: the same students and activity as the others");
        Same("the comments of 9 A belong to the mathematics teacher, the one of 9 B to nobody here", Facts(await TeacherAsync("T2", "class-engagement")), "classes=1 students=7 active=1 activeRate=14.3 comments=2 expected=6 submitted=0 rate=0 lateRate=- pending=0");
        Same("trend: eight submissions, one of them early", Rows(await TeacherAsync("T1", "participation-trend"), "submissions").Split("; ").Sum(int.Parse).ToString(CultureInfo.InvariantCulture), "8");
        Same("an earlier year", Facts(await TeacherAsync("T1", "participation", new() { Year = Id["Y1"] })), "students=3 active=1 activeRate=33.3 comments=0 expected=3 submitted=1 rate=33.3 lateRate=0 pending=0");

        Verify.Section("Teacher reports: one student");
        var a1 = await TeacherAsync("T1", "student", new() { Student = Id["a1"] });
        Same("every assignment of the student", Rows(a1, "title", "subject", "class", "due", "submitted", "statusCode", "result"),
            "Open task|Physics|Grade 9 A|2099-01-01|2026-12-11|Submitted|-; Energy|Physics|Grade 9 A|2026-12-08|2026-12-02|Submitted|-; Forces|Physics|Grade 9 A|2026-10-08|2026-10-03|Submitted|90");
        Same("the class is compared on the same assignments (5 of 13)", Facts(a1), "student=أحمد علي class=Grade 9 A enrollment=Enrolled rate=100 lateRate=0 pending=1 classRate=38.5 submissions=3 comments=0 average=90 waiting=2");
        Same("charts: compared with the class", Chart(a1, "compare") + " / " + Chart(a1, "compare", 1) + " / " + Chart(a1, "results"), "Physics=100 / Physics=38.5 / Forces=90");
        Same("charts: every week from the first to the last", a1.View.Charts.Single(chart => chart.Id == "activities").Categories.Count.ToString(CultureInfo.InvariantCulture) + " " + Chart(a1, "activities").Split(' ')[0], "11 2026-09-27=1");
        Same("a late one, two missing or open", Rows(await TeacherAsync("T1", "student", new() { Student = Id["a2"] }), "title", "statusCode", "result"), "Open task|Open|-; Energy|Missing|-; Forces|Late|-");
        Same("the same student for the mathematics teacher: other work, no physics", Rows(await TeacherAsync("T2", "student", new() { Student = Id["a1"] }), "title", "subject", "statusCode") + " " + Facts(await TeacherAsync("T2", "student", new() { Student = Id["a1"] })),
            "Fractions|Mathematics|Missing student=أحمد علي class=Grade 9 A enrollment=Enrolled rate=0 lateRate=- pending=0 classRate=0 submissions=0 comments=2 average=- waiting=0");
        Same("a student who left keeps the report", Facts(await TeacherAsync("T1", "student", new() { Student = Id["b6"] })), "student=Laila Gone class=Grade 9 B enrollment=Withdrawn rate=100 lateRate=0 pending=0 classRate=33.3 submissions=1 comments=0 average=- waiting=1");
        var nobody = await TeacherAsync("T1", "student");
        Verify.That(nobody.AllRows.Count == 0 && nobody.View.Facts.Count == 0 && nobody.View.Availability == ReportAvailability.Empty && nobody.View.Filters.Single(f => f.Name == "student").Required && nobody.View.Notes.Any(n => n.Contains("Choose a student", StringComparison.Ordinal)), "without a student: no figures, only the request to choose one");
        var people = await TeacherAsync("T1", "participation");
        Verify.That(people.AllRows.Count == 13 && people.AllRows.All(row => row.Url!.StartsWith("/teacher/reports/student?school=", StringComparison.Ordinal)), "each student in the engagement report links to the student report");
        var links = 0;
        foreach (var row in people.AllRows)
        {
            var one = await TeacherAsync("T1", "student", new() { Student = Guid.Parse(row.Url!.Split("student=")[1]) });
            if (Text(one.View.Facts.Single(f => f.Key == "rate").Value) == Text(row.Values["rate"]) && Text(one.View.Facts.Single(f => f.Key == "pending").Value) == Text(row.Values["pending"]) && Text(one.View.Facts.Single(f => f.Key == "student").Value) == (string)row.Values["name"]!) links++;
        }
        Same("and all 13 reports show the rate of that row", links.ToString(CultureInfo.InvariantCulture), "13");

        Verify.Section("Teacher reports: dependent filters and authorization");
        Same("students of all own classes", Options(nobody, "student").Split(", ").Length.ToString(CultureInfo.InvariantCulture), "13");
        var narrowed = await TeacherAsync("T1", "student", new() { Section = Id["9B"] });
        Same("a class narrows the students, with class and code in the text", Options(narrowed, "student"), "Ghada Samir · Grade 9 B · R07, Hani Rami · Grade 9 B · R08, Ibtisam Zaid · Grade 9 B · R09, Jad Karim · Grade 9 B · R10, Kinan Fadi · Grade 9 B · R11, Laila Gone · Grade 9 B · R12");
        Same("only own grades, classes, subjects and years", $"{Options(narrowed, "grade")} / {Options(narrowed, "section")} / {Options(narrowed, "subject")} / {Options(narrowed, "year")}", "Grade 9 / Grade 9 A, Grade 9 B / Physics / 2026/2027, 2025/2026");
        Same("an ended assignment gives nothing", $"{Options(await TeacherAsync("T2", "assignments"), "section")} / {Options(await TeacherAsync("T2", "assignments"), "subject")}", "Grade 9 A / Mathematics");
        Verify.That((await TeacherAsync("T1", "assignments")).View.Filters.All(f => f.Type != ReportFilterType.Teacher) && (await TeacherAsync("T1", "participation-trend")).View.Filters.Any(f => f.Type == ReportFilterType.Subject), "no teacher filter, and the trend can be narrowed to a subject");
        var refused = new List<string>();
        foreach (var (what, user, key, query, expected) in new (string, string, string, ReportQuery, string)[]
        {
            ("a class of another teacher", "T1", "participation", new() { Section = Id["10A"] }, "InvalidFilter"), ("a class with an ended assignment", "T2", "participation", new() { Section = Id["10A"] }, "InvalidFilter"),
            ("another teacher's subject in the own class", "T1", "assignments", new() { Section = Id["9A"], Subject = Id["Math"] }, "InvalidFilter"), ("another teacher's student", "T2", "student", new() { Student = Id["b1"] }, "InvalidFilter"),
            ("a student who is not in the chosen class", "T1", "student", new() { Section = Id["9A"], Student = Id["b1"] }, "InvalidFilter"), ("a student without a class", "T1", "student", new() { Student = Id["u1"] }, "InvalidFilter"),
            ("a grade of another teacher", "T3", "my-classes", new() { Grade = Id["G9"] }, "InvalidFilter"), ("a year without an own class", "T2", "participation", new() { Year = Id["Y1"] }, "NotFound"),
            ("the tutor practice report", "T1", "learning-topics", new(), "NotFound"), ("the student list of the school", "T1", "students", new(), "NotFound"), ("the teacher list", "T1", "teachers", new(), "NotFound"), ("the applications", "T1", "applications", new(), "NotFound"),
            ("another school", "T1", "participation", new() { School = world.SchoolA }, "NoAccess"), ("an inactive teacher", "T4", "participation", new(), "NoAccess"), ("a school manager without a teacher record", "manager", "participation", new(), "NoAccess"), ("a student", "a1", "participation", new(), "NoAccess")
        })
            if ((await TryTeacherAsync(user, key, query)).Failure is var failure && failure != expected) refused.Add($"{what}: {failure}");
        Verify.That(refused.Count == 0, $"sixteen requests outside the own classes are refused {string.Join("; ", refused)}");
        Verify.That((await Run(services, s => s.GetRequiredService<ReportService>().RunAsync(Users["T1"], "participation", new(), default))).Failure == ReportFailure.NoAccess && (await TryAsync("my-classes")).Failure == "NotFound" && (await TryAsync("student")).Failure == "NotFound",
            "a teacher does not reach the school's reports, and a manager not the teacher's own ones");
        var ignored = await TeacherAsync("T1", "assignments", new() { Teacher = Id["T2"] });
        Same("a teacher id in the address changes nothing", Rows(ignored, "title"), "Open task; Energy; Forces");

        var codes = new List<int>();
        foreach (var query in new Func<ReportQuery>[] { () => new() { Student = Id["b1"] }, () => new() { School = world.SchoolA } })
            foreach (var work in new Func<TeacherReportsController, Task<IActionResult>>[] { c => c.Data("student", query(), default), c => c.Excel("student", query(), default), c => c.Pdf("student", query(), default) }) codes.Add(Code(await CallTeacherAsync("T2", "Teacher", work)));
        Same("data, Excel and PDF refuse alike", string.Join(" ", codes), "400 400 400 403 403 403");
        Same("the role alone is not enough", $"{Code(await CallTeacherAsync("manager", "Teacher", c => c.List(null, default)))} {Code(await CallTeacherAsync("T1", "Teacher", c => c.List(null, default)))}", "403 200");
        var list = await Run(services, s => s.GetRequiredService<ReportService>().ListAsync(Users["T1"], null, default, ReportAudience.Teacher));
        Same("the list of a teacher", string.Join(" ", list!.Select(item => item.Url)), "/teacher/reports/assignments /teacher/reports/participation /teacher/reports/class-engagement /teacher/reports/participation-trend /teacher/reports/my-classes /teacher/reports/student");

        // The bare test page, for the owner's manual test.
        async Task<IActionResult> TestPage(string environment, string user, string? key, ReportQuery query) => await Run(services, async s =>
        {
            CultureInfo.CurrentUICulture = new CultureInfo("en");
            return await new TeacherReportsTestController(s.GetRequiredService<ReportService>(), s.GetRequiredService<UserManager<OrbitUser>>(), new TestEnvironment { EnvironmentName = environment })
            { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = TestWorld.SignedIn(Users[user], "Teacher") } } }.Index(key, query, default);
        });
        Verify.That(await TestPage("Production", "T1", null, new()) is NotFoundResult && await TestPage("Staging", "T1", "student", new()) is NotFoundResult && await TestPage("Development", "manager", null, new()) is ForbidResult &&
            await TestPage("Development", "T2", "student", new() { Student = Id["b1"] }) is BadRequestObjectResult, "the test page exists in Development only and refuses the same people and choices");
        var html = (await TestPage("Development", "T1", "student", new() { Student = Id["a1"] }) as ContentResult)?.Content ?? "";
        var engaged = (await TestPage("Development", "T1", "participation", new()) as ContentResult)?.Content ?? "";
        Verify.That(html.Contains("/teacher/reports/test/my-classes", StringComparison.Ordinal) && html.Contains("href=\"/teacher/reports/student/export.pdf", StringComparison.Ordinal) && html.Contains("Forces", StringComparison.Ordinal) &&
            engaged.Contains("/teacher/reports/test/student?school=", StringComparison.Ordinal) && !html.Contains("\"/reports/", StringComparison.Ordinal), "the test page links to the teacher's own addresses only");

        // The switch "basic reports" of a school for one teacher, which exists already.
        async Task Permission(bool allowed) => await Run(world.Services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            if (await db.Set<SchoolTeacherSubscriptionPermission>().SingleOrDefaultAsync(p => p.SchoolTeacherId == Id["T3"]) is { } row) row.BasicReports = allowed;
            else db.Add(new SchoolTeacherSubscriptionPermission { SchoolTeacherId = Id["T3"], BasicReports = allowed, UpdatedByUserId = Users["manager"], UpdatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            return true;
        });
        await Permission(false);
        var off = (await TryTeacherAsync("T3", "my-classes")).Failure;
        await Permission(true);
        Same("a school can switch reports off for one teacher", $"{off} {(await TryTeacherAsync("T3", "my-classes")).Failure}", "NoAccess None");

        Verify.Section("Teacher reports: the same as the manager's for one class and subject, no private data, both languages");
        var different = new List<string>();
        foreach (var key in new[] { "assignments", "participation" })
        foreach (var (from, to) in new (DateOnly?, DateOnly?)[] { (null, null), (new(2026, 10, 1), new(2026, 10, 31)), (new(2026, 10, 4), new(2026, 10, 4)) })
        {
            ReportQuery Query() => new() { Section = Id["9A"], Subject = Id["Physics"], From = from, To = to };
            string[] same = ["title", "name", "expected", "submitted", "late", "rate", "pending", "early", "comments", "last"];
            var (mine, school) = (await TeacherAsync("T1", key, Query()), await ReportAsync(key, Query()));
            if (Rows(mine, same) != Rows(school, same)) different.Add($"{key} {from}: {Rows(mine, same)} | {Rows(school, same)}");
        }
        Same("teacher and manager see the same figures for 9 A physics", string.Join("; ", different), "");
        var problems = new List<string>();
        foreach (var key in list!.Select(item => item.Key))
        foreach (var language in new[] { "en", "ar" })
        {
            var report = await TeacherAsync("T1", key, new() { Student = Id["a1"], PageSize = 100 }, language);
            var (sheets, errors, formulas) = ReadExcel(ReportExport.Excel(report));
            var expected = report.AllRows.Select(row => string.Join("|", report.View.Columns.Select(column => ExcelText(row.Values.GetValueOrDefault(column.Key), column.Kind)))).Prepend(string.Join("|", report.View.Columns.Select(column => column.Label)));
            if (!sheets[0].SequenceEqual(expected) || errors > 0 || formulas > 0) problems.Add($"{key} {language}: Excel differs");
            foreach (var chart in report.View.Charts)
                if (chart.Series.Any(series => series.Values.Count != chart.Categories.Count) || !chart.Categories.Select((category, i) => $"{category}|{string.Join("|", chart.Series.Select(series => ExcelText(series.Values[i], ReportValueKind.Number)))}").All(line => sheets[2].Contains(line))) problems.Add($"{key} {language}: chart {chart.Id}");
            using (var word = WordprocessingDocument.Open(new MemoryStream(ReportExport.Word(report)), false))
                if (new OpenXmlValidator().Validate(word).Any()) problems.Add($"{key} {language}: Word is not valid");
            if (report.View.Charts.Count == 0) problems.Add($"{key} {language}: no chart");
            var texts = report.View.Columns.Select(column => column.Label).Concat(report.View.Facts.Select(fact => fact.Label)).Concat(report.View.Charts.Select(chart => chart.Title)).ToList();
            if (language == "ar" && texts.Any(text => text.Any(char.IsAsciiLetter)) || language == "en" && texts.Any(text => text.Any(ch => ch >= '\u0600' && ch <= '\u06ff'))) problems.Add($"{key} {language}: a text in the other language");
            // Private to the student, or of other classes: the tutor columns, names from 10 A and the drafts of evaluations.
            if (report.View.Columns.Any(column => column.Key is "lessons" or "attempts") || report.AllRows.SelectMany(row => row.Values.Values).OfType<string>().Any(text => text.Contains("Maha", StringComparison.Ordinal) || text.Contains("Nour", StringComparison.Ordinal) || text.Contains("Sets", StringComparison.Ordinal))) problems.Add($"{key} {language}: data of others");
        }
        Same("six reports in two languages: Excel, charts and Word hold the rows of the page, and nothing about the tutor or other classes", string.Join("; ", problems), "");
        var printed = string.Join("\n", ReadExcel(ReportExport.Excel(await TeacherAsync("T1", "student", new() { Student = Id["b6"] }))).Sheets[1]);
        Verify.That(printed.Contains("Student: Laila Gone · Grade 9 B · R12", StringComparison.Ordinal) && printed.Contains("only the classes and subjects assigned to you", StringComparison.Ordinal), "a file names the chosen student and its limited scope");
    }

    /// <summary>One student moves from 9 A to 9 B on 10 October, after a submission. Work and activity stay with the class of their time.</summary>
    private static async Task ChangedClassAsync(TestWorld world)
    {
        Verify.Section("A student who changed class");
        await Run(world.Services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            var (user, now) = (Guid.NewGuid(), DateTime.UtcNow);
            db.Users.Add(new OrbitUser { Id = user, UserName = $"u{user:N}", NormalizedUserName = $"U{user:N}", Email = $"{user:N}@example.test", NormalizedEmail = $"{user:N}@EXAMPLE.TEST", DisplayName = "Zain Mover",
                SecurityStamp = Guid.NewGuid().ToString("N"), ConcurrencyStamp = Guid.NewGuid().ToString("N") });
            var student = new StudentRecord { Id = Guid.NewGuid(), UserId = user, FullName = "Zain Mover" };
            Id["Zain"] = student.Id;
            db.Add(student);
            var member = new SchoolStudent { Id = Guid.NewGuid(), SchoolId = Id["school"], StudentId = student.Id, StudentCode = "R99", NormalizedCode = "R99", Status = "Enrolled" };
            db.Add(member);
            await db.SaveChangesAsync();
            var enrollment = new StudentEnrollment { Id = Guid.NewGuid(), SchoolId = Id["school"], AcademicYearId = Id["Y2"], SchoolStudentId = member.Id, StudentId = student.Id, Status = "Enrolled", EnrolledAt = At("2026-09-06 08:00").UtcDateTime, CreatedAt = now, UpdatedAt = now };
            db.Add(enrollment);
            await db.SaveChangesAsync();
            foreach (var (section, from, until) in new[] { ("9A", "2026-09-06 08:00", "2026-10-10 08:00"), ("9B", "2026-10-10 08:00", null) })
            {
                db.Add(new EnrollmentPlacement { Id = Guid.NewGuid(), SchoolId = Id["school"], AcademicYearId = Id["Y2"], EnrollmentId = enrollment.Id, SectionId = Id[section], EffectiveFrom = At(from).UtcDateTime,
                    EffectiveTo = until is null ? null : At(until).UtcDateTime, GradeNameSnapshot = "Grade 9", SectionNameSnapshot = section, ActorId = Users["manager"], CreatedAt = now });
                await db.SaveChangesAsync();
            }
            db.Add(new AssignmentSubmission { Id = Guid.NewGuid(), AssignmentId = Id["Forces"], SchoolId = Id["school"], AcademicYearId = Id["Y2"], StudentId = student.Id, Text = "Answer", SubmittedAt = At("2026-10-03 08:00"), UpdatedAt = At("2026-10-03 08:00") });
            db.Add(new ChannelComment { Id = Guid.NewGuid(), PostId = Id["News"], AuthorId = user, Body = "Comment", CreatedAt = At("2026-11-03 09:00"), UpdatedAt = At("2026-11-03 09:00") });
            await db.SaveChangesAsync();
            return true;
        });
        // Before: 9 A 7 students, 4 active, 5 of 19, 2 comments; 9 B 6 students, 3 active, 2 of 6, 1 comment.
        Same("the submission stays in 9 A, the comment is in 9 B", Rows(await ReportAsync("class-engagement", new() { Grade = Id["G9"] }), "class", "students", "active", "expected", "submitted", "comments"), "Grade 9 A|8|5|20|6|2; Grade 9 B|7|4|6|2|2");
        Same("the student is one student in the totals", Facts(await ReportAsync("class-engagement")), "classes=3 students=17 active=9 activeRate=52.9 comments=4 expected=27 submitted=9 rate=33.3 lateRate=11.1 pending=6");
        Same("and one row, with the present class", Rows(await ReportAsync("participation", new() { Search = "Zain" }), "class", "expected", "submitted", "comments"), "Grade 9 B|1|1|1");
        Same("the teacher of 9 A only sees the time in 9 A, the teacher of both one student", $"{Facts(await TeacherAsync("T2", "class-engagement"))} / {Rows(await TeacherAsync("T1", "student", new() { Student = Id["Zain"] }), "title", "class")}",
            "classes=1 students=8 active=1 activeRate=12.5 comments=2 expected=6 submitted=0 rate=0 lateRate=- pending=0 / Forces|Grade 9 A");
        Same("Academic Monitoring keeps the submission in 9 A too", await MonitoringFigures(new() { SectionId = Id["9A"] }), "6/20 rate=30 late=1 lateRate=16.7 pending=6 early=1");
    }

    // ---- 3. Tutor data ------------------------------------------------------------------------------------------------------------------

    private static async Task TutorPrivacyAsync(TestWorld world)
    {
        Verify.Section("Report privacy: AI tutor data only as rounded results of a group");
        var topics = await ReportAsync("learning-topics");
        Same("everybody right and everybody wrong are shown as 90 (or more) and 10 (or less)", string.Join("; ", Rows(topics, "lesson", "students", "sessions", "attempts", "rate").Split("; ").Order()),
            "Easy|5|5|10|90; Edge|5|5|20|80; Few|5|5|5|-; Forces|5|5|20|50; Hard|5|5|15|10; Rare|-|-|-|-");
        Verify.That(topics.View.Columns.All(column => column.Key != "correct") && topics.AllRows.All(row => !row.Values.ContainsKey("correct")), "the exact number of correct answers is not in the report");
        Same("learning topics: totals", Facts(topics), "lessons=6 students=5 attempts=70");
        Verify.That(!Rows(topics, "lesson").StartsWith("Forces", StringComparison.Ordinal), "the hardest lesson comes first");
        Same("a class with one tutor student shows the lesson names of the whole school and no number", string.Join("; ", Rows(await ReportAsync("learning-topics", new() { Section = Id["9B"] }), "lesson", "students", "rate").Split("; ").Order()),
            "Easy|-|-; Edge|-|-; Few|-|-; Forces|-|-; Hard|-|-; Rare|-|-");

        Same("class engagement: 9 B has one tutor student, so neither class of the grade shows lessons", Rows(await ReportAsync("class-engagement"), "class", "lessons"), "Grade 9 A|-; Grade 9 B|-; Grade 10 A|-; Not placed|-");
        var weeks = await ReportAsync("participation-trend");
        Same("weeks: a week with one tutor student shows no number", string.Join(" ", weeks.AllRows.Select(row => Text(row.Values["lessons"]))), "5 - - - - 20 - - - - - - - - -");
        // In the first week only 9 A used the tutor, so nothing follows about 9 B. In the week of 4 October one student of 9 B did.
        Same("weeks of one class: hidden when a small class would follow by subtraction", string.Join(" ", (await ReportAsync("participation-trend", new() { Section = Id["9A"] })).AllRows.Select(row => Text(row.Values["lessons"]))), "5 - - - - - - - - - - - - - -");
        var oneDay = await ReportAsync("participation-trend", new() { From = new DateOnly(2026, 10, 4), To = new DateOnly(2026, 10, 4) });
        Same("a period of one day does not cut the tutor lessons of a week into days", Rows(oneDay, "week", "submissions", "lessons"), "2026-10-04|2|20");

        // Four more students of 9 B use the tutor: now every class that has tutor students has five of them.
        await LessonsAsync(world, "Forces", ["b2", "b3", "b4", "b5"], "2026-10-06 09:00", _ => (2, 4));
        Same("class engagement: with five in each class the lessons are shown in steps of five", Rows(await ReportAsync("class-engagement"), "class", "lessons"), "Grade 9 A|25; Grade 9 B|5; Grade 10 A|-; Not placed|-");
        Same("class engagement: not for a subject or a period, where 0 would be wrong", Rows(await ReportAsync("class-engagement", new() { Subject = Id["Physics"] }), "class", "lessons") + " / " +
            Rows(await ReportAsync("class-engagement", new() { From = new DateOnly(2026, 10, 1) }), "class", "lessons"), "Grade 9 A|-; Grade 9 B|-; Grade 10 A|-; Not placed|- / Grade 9 A|-; Grade 9 B|-; Grade 10 A|-; Not placed|-");

        // One new student between two days, with a result far from the others.
        string Forces(ReportResult report) => string.Join("|", new[] { "students", "sessions", "attempts", "rate" }.Select(key => Text(report.AllRows.Single(row => (string)row.Values["lesson"]! == "Forces").Values[key])));
        var before = Forces(await ReportAsync("learning-topics"));
        await LessonsAsync(world, "Forces", ["c1"], "2026-10-07 09:00", _ => (0, 4));
        var after = Forces(await ReportAsync("learning-topics"));
        Same("comparing two days does not show the result of the student who was added", after, before);
        foreach (var key in new[] { "participation", "class-engagement", "participation-trend" })
        {
            var view = await ReportAsync(key);
            Verify.That(Facts(view).Contains("active=8 ", StringComparison.Ordinal), $"{key}: a student who only used the tutor is not counted as active, so the figure does not tell who did");
        }
    }

    // ---- 4. What holds for every report -------------------------------------------------------------------------------------------------

    private static async Task EveryReportAsync(ReportAudience audience, int count, Func<string, ReportQuery?, string, Task<ReportResult>> run)
    {
        Verify.Section($"Every report ({audience}): files, pages, sorting and both languages");
        var keys = await Run(services, s => Task.FromResult(s.GetServices<IReport>().Where(report => report.Audience.HasFlag(audience)).Select(report => report.Key).ToList()));
        var problems = new List<string>[6];
        for (var i = 0; i < problems.Length; i++) problems[i] = [];
        foreach (var key in keys)
        foreach (var language in new[] { "en", "ar" })
        {
            var report = await run(key, null, language);
            var name = $"{key} ({language})";
            // Excel: the data sheet holds the heading and every row, with the same values as the page.
            var (sheets, errors, formulas) = ReadExcel(ReportExport.Excel(report));
            var expected = report.AllRows.Select(row => string.Join("|", report.View.Columns.Select(column => ExcelText(row.Values.GetValueOrDefault(column.Key), column.Kind)))).Prepend(string.Join("|", report.View.Columns.Select(column => column.Label)));
            if (!sheets[0].SequenceEqual(expected) || errors > 0 || formulas > 0) problems[0].Add($"{name} {errors} {formulas}");
            var facts = string.Join("\n", sheets[1]);
            if (report.View.Facts.Any(fact => !facts.Contains($"{fact.Label}|{ExcelText(fact.Value, fact.Kind)}", StringComparison.Ordinal))) problems[1].Add(name);
            foreach (var chart in report.View.Charts)
                if (chart.Series.Any(series => series.Values.Count != chart.Categories.Count) || !chart.Categories.Select((category, i) => $"{category}|{string.Join("|", chart.Series.Select(series => ExcelText(series.Values[i], ReportValueKind.Number)))}")
                        .All(line => sheets[2].Contains(line))) problems[2].Add($"{name} {chart.Id}");
            // Word, the source of the PDF.
            using (var word = WordprocessingDocument.Open(new MemoryStream(ReportExport.Word(report)), false))
            {
                var text = word.MainDocumentPart!.Document!.InnerText;
                if (new OpenXmlValidator().Validate(word).Any() || report.AllRows.Any(row => report.View.Columns.Any(column => !text.Contains(ReportExport.Text(row.Values.GetValueOrDefault(column.Key), column.Kind), StringComparison.Ordinal)))) problems[3].Add(name);
            }
            // An Arabic page has Arabic headings, an English page has none.
            var labels = report.View.Columns.Select(column => column.Label).Append(report.View.Title).Concat(report.View.Notes).Concat(report.View.Facts.Select(fact => fact.Label)).Concat(report.View.Charts.Select(chart => chart.Title));
            if (labels.Any(label => label.Any(ch => ch is >= '\u0600' and <= '\u06FF') != (language == "ar"))) problems[4].Add(name);
            if (language == "ar") continue;
            foreach (var column in report.View.Columns.Where(column => column.Sortable))
            {
                var up = (await run(key, new() { Sort = column.Key, Direction = "asc" }, "en")).AllRows.Select(row => row.Values.GetValueOrDefault(column.Key)).ToList();
                var down = (await run(key, new() { Sort = column.Key, Direction = "desc" }, "en")).AllRows.Select(row => row.Values.GetValueOrDefault(column.Key)).ToList();
                var missingLast = new[] { up, down }.All(values => values.SkipWhile(value => value is not null).All(value => value is null));
                var ordered = column.Kind is not (ReportValueKind.Number or ReportValueKind.Percent or ReportValueKind.Date) || Numbers(up).SequenceEqual(Numbers(up).Order()) && Numbers(down).SequenceEqual(Numbers(down).OrderDescending());
                if (up.Count != report.AllRows.Count || !missingLast || !ordered) problems[5].Add($"{key} {column.Key}");
            }
        }
        Verify.That(keys.Count == count && problems[0].Count == 0, $"Excel: the data sheet holds exactly the rows of the page, valid and without formulas, {count} reports in 2 languages {string.Join(", ", problems[0])}");
        Verify.That(problems[1].Count == 0, $"Excel: the summary sheet holds the figures {string.Join(", ", problems[1])}");
        Verify.That(problems[2].Count == 0, $"Excel: the chart sheet holds the values of every chart {string.Join(", ", problems[2])}");
        Verify.That(problems[3].Count == 0, $"Word for the PDF: every value is there and the file is valid {string.Join(", ", problems[3])}");
        Verify.That(problems[4].Count == 0, $"every label is in the chosen language {string.Join(", ", problems[4])}");
        Verify.That(problems[5].Count == 0, $"every sortable column sorts both ways with missing values last {string.Join(", ", problems[5])}");
    }

    private static List<decimal> Numbers(IEnumerable<object?> values) => values.Where(value => value is not null).Select(value => value is DateOnly date ? date.DayNumber : Convert.ToDecimal(value, CultureInfo.InvariantCulture)).ToList();

    private static string ExcelText(object? value, ReportValueKind kind) => value switch
    {
        null => "",
        string text => text,
        DateOnly date => (date.ToDateTime(TimeOnly.MinValue) - new DateTime(1899, 12, 30)).Days.ToString(CultureInfo.InvariantCulture),
        _ => (Convert.ToDecimal(value, CultureInfo.InvariantCulture) / (kind == ReportValueKind.Percent ? 100 : 1)).ToString("0.######", CultureInfo.InvariantCulture)
    };

    private static (List<List<string>> Sheets, int Errors, int Formulas) ReadExcel(byte[] file)
    {
        using var document = SpreadsheetDocument.Open(new MemoryStream(file), false);
        var workbook = document.WorkbookPart!;
        var formulas = 0;
        var sheets = workbook.Workbook!.Descendants<S.Sheet>().Select(sheet =>
        {
            var part = (WorksheetPart)workbook.GetPartById(sheet.Id!);
            formulas += part.Worksheet!.Descendants<S.CellFormula>().Count();
            return part.Worksheet.Descendants<S.Row>().Select(row => string.Join("|", row.Elements<S.Cell>().Select(cell => cell.InlineString is { } text ? text.InnerText :
                cell.CellValue is { } value ? decimal.Parse(value.Text, NumberStyles.Any, CultureInfo.InvariantCulture).ToString("0.######", CultureInfo.InvariantCulture) : ""))).ToList();
        }).ToList();
        return (sheets, new OpenXmlValidator().Validate(document).Count(), formulas);
    }

    // ---- 5. Real PDF --------------------------------------------------------------------------------------------------------------------

    private static async Task PdfAsync()
    {
        Verify.Section("Report PDF: a real file from LibreOffice");
        var made = new List<string>();
        foreach (var (key, language) in new[] { ("assignments", "en"), ("students", "ar"), ("participation", "ar"), ("class-engagement", "en") })
        {
            var word = ReportExport.Word(await ReportAsync(key, language: language));
            var pdf = await Run(services, s => s.GetRequiredService<IPdfConverter>().ConvertToPdfAsync(word, default));
            if (pdf is null) { made.Add($"{key}: no file"); continue; }
            var path = Path.Combine(AppContext.BaseDirectory, $"report-{key}-{language}{TestWorld.DatabaseName[^6..]}.pdf");
            await File.WriteAllBytesAsync(path, pdf);
            if (!pdf.AsSpan(0, 5).SequenceEqual("%PDF-"u8)) made.Add($"{key}: not a PDF");
        }
        foreach (var (key, language) in new[] { ("student", "ar"), ("my-classes", "en") })
        {
            var pdf = await Run(services, async s => await s.GetRequiredService<IPdfConverter>().ConvertToPdfAsync(ReportExport.Word(await TeacherAsync("T1", key, new() { Student = Id["a1"] }, language)), default));
            if (pdf is null || !pdf.AsSpan(0, 5).SequenceEqual("%PDF-"u8)) { made.Add($"teacher {key}: no file"); continue; }
            await File.WriteAllBytesAsync(Path.Combine(AppContext.BaseDirectory, $"report-teacher-{key}-{language}{TestWorld.DatabaseName[^6..]}.pdf"), pdf);
        }
        foreach (var (key, language) in new[] { ("schools", "ar"), ("payments", "en") })
        {
            var pdf = await Run(services, async s => await s.GetRequiredService<IPdfConverter>().ConvertToPdfAsync(ReportExport.Word(await AdminAsync(key, February(), language)), default));
            if (pdf is null || !pdf.AsSpan(0, 5).SequenceEqual("%PDF-"u8)) { made.Add($"admin {key}: no file"); continue; }
            await File.WriteAllBytesAsync(Path.Combine(AppContext.BaseDirectory, $"report-admin-{key}-{language}{TestWorld.DatabaseName[^6..]}.pdf"), pdf);
        }
        Verify.That(made.Count == 0, $"an English and an Arabic report become PDF files {string.Join(", ", made)}");
    }

    /// <summary>No PDF is never silent: each reason is one error in the log, with the exception where there is one and the trace id of the request.</summary>
    private static async Task PdfFailuresAsync()
    {
        const string Renderer = "Orbit:TeacherStudio:PreparationTemplate:Renderer:";
        var word = ReportExport.Word(await ReportAsync("assignments"));
        async Task<string> Convert(byte[] file, params (string Name, string Value)[] settings)
        {
            var log = new ErrorList();
            using var request = new System.Diagnostics.Activity("request").Start();
            var pdf = await new Orbit.Web.Ai.TeacherStudio.LessonPreparationPagination(new ConfigurationBuilder().AddInMemoryCollection(settings.ToDictionary(x => Renderer + x.Name, x => (string?)x.Value)).Build(), log).ConvertToPdfAsync(file);
            return $"{(pdf is null ? "none" : "pdf")} {string.Join(" / ", log.Lines.Select(line => line.Replace(request.Id!, "(trace)", StringComparison.Ordinal)))}";
        }
        var place = Path.Combine(Path.GetTempPath(), $"orbit-pdf-check-{Guid.NewGuid():N}");
        await File.WriteAllTextAsync(place, "a file, so no folder can be made below it");
        try
        {
            Same("without a setting LibreOffice is found in its standard folder, and an empty setting is no setting", $"{await Convert(word)}| {await Convert(word, ("SofficePath", ""))}", "pdf | pdf ");
            Same("a wrong setting is reported and nothing else is used instead", await Convert(word, ("SofficePath", @"C:\nowhere\soffice.exe")), $@"none PDF export failed: The program in {Renderer}SofficePath does not exist: C:\nowhere\soffice.exe TraceId: (trace) []");
            Same("a program that cannot start", (await Convert(word, ("SofficePath", place))).Split("TraceId: ")[1], "(trace) [Win32Exception]");
            Same("a temporary folder that cannot be used", (await Convert(word, ("TemporaryDirectory", place))).Split("TraceId: ")[1], "(trace) [IOException]");
            Same("an empty Word file is reported", await Convert([]), "none PDF export failed: The Word file is empty. TraceId: (trace) []");
        }
        finally { File.Delete(place); }

        // The addresses that answered 503, called as the application calls them.
        var school = await CallAsync(c => c.Pdf("participation", new(), default));
        var teacher = await CallTeacherAsync("T1", "Teacher", c => c.Pdf("student", new() { Student = Id["a1"] }, default));
        Verify.That(school is FileContentResult { ContentType: "application/pdf" } && teacher is FileContentResult { ContentType: "application/pdf" }, $"the school and the teacher address give a PDF with the settings of Visual Studio ({Code(school)}, {Code(teacher)})");
    }

    private sealed class ErrorList : Microsoft.Extensions.Logging.ILogger<Orbit.Web.Ai.TeacherStudio.LessonPreparationPagination>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel level) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel level, Microsoft.Extensions.Logging.EventId id, TState state, Exception? exception, Func<TState, Exception?, string> text) => Lines.Add($"{text(state, exception)} [{exception?.GetType().Name}]");
    }

    // ---- The invented school ------------------------------------------------------------------------------------------------------------

    private static DateTimeOffset At(string utc) => DateTimeOffset.ParseExact(utc, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    private static Task SeedAsync(TestWorld world) => Run(world.Services, async s =>
    {
        var db = s.GetRequiredService<OrbitIdentityContext>();
        var (now, school) = (DateTime.UtcNow, Guid.NewGuid());
        Id["school"] = school;
        Guid New(string key) => Id[key] = Guid.NewGuid();
        async Task Save(params object[] rows) { db.AddRange(rows); await db.SaveChangesAsync(); }
        async Task<Guid> Account(string key, string name)
        {
            var id = Users[key] = Guid.NewGuid();
            await Save(new OrbitUser { Id = id, UserName = $"u{id:N}", NormalizedUserName = $"U{id:N}", Email = $"{id:N}@example.test", NormalizedEmail = $"{id:N}@EXAMPLE.TEST", DisplayName = name,
                SecurityStamp = Guid.NewGuid().ToString("N"), ConcurrencyStamp = Guid.NewGuid().ToString("N") });
            return id;
        }

        await Save(new School { Id = school, Name = "Figures School", NormalizedName = "FIGURES SCHOOL", Type = "Public", Location = "Amman", Contact = "contact", Status = "Approved" });
        var manager = await Account("manager", "Manager");
        await Save(new IdentityUserRole<Guid> { UserId = manager, RoleId = (await db.Roles.SingleAsync(role => role.Name == "School")).Id },
            new SchoolMembership { SchoolId = school, UserId = manager, MembershipRole = "Manager", Status = "Active", JoinedAt = now });

        // Three years: finished, active, coming.
        AcademicYear Year(string key, int start, string status) => new() { Id = New(key), SchoolId = school, Name = $"{start}/{start + 1}", NormalizedName = $"{start}/{start + 1}", StartDate = new(start, 9, 1), EndDate = new(start + 1, 6, 30),
            Status = status, ActivatedAt = status == "Upcoming" ? null : now, CreatedAt = now, UpdatedAt = now };
        await Save(Year("Y1", 2025, "Archived"), Year("Y2", 2026, "Active"), Year("Y3", 2027, "Upcoming"));
        Grade Level(string key, int level) => new() { Id = New(key), SchoolId = school, Name = $"Grade {level}", NormalizedName = $"GRADE {level}", NumericLevel = (byte)level, CreatedAt = now, UpdatedAt = now };
        await Save(Level("G9", 9), Level("G10", 10));
        Section Class(string key, string year, string grade, string name, string status = "Active") => new() { Id = New(key), SchoolId = school, AcademicYearId = Id[year], GradeId = Id[grade], Name = name, NormalizedName = name, Status = status, CreatedAt = now, UpdatedAt = now };
        await Save(Class("9A-old", "Y1", "G9", "A"), Class("9A", "Y2", "G9", "A"), Class("9B", "Y2", "G9", "B"), Class("9C", "Y2", "G9", "C", "Archived"), Class("10A", "Y2", "G10", "A"));
        SchoolSubject Subject(string key, string name, string arabic) => new() { Id = New(key), SchoolId = school, Name = name, NameEn = name, NameAr = arabic, NormalizedName = name.ToUpperInvariant(), CreatedAt = now, UpdatedAt = now };
        await Save(Subject("Physics", "Physics", "الفيزياء"), Subject("Math", "Mathematics", "الرياضيات"), Subject("Chemistry", "Chemistry", "الكيمياء"));

        // Four teachers. T1 and T2 have the same name on purpose. T4 is inactive and teaches nothing.
        foreach (var (key, name, status) in new[] { ("T1", "Ahmad Nasser", "Active"), ("T2", "Ahmad Nasser", "Active"), ("T3", "Dana Karam", "Active"), ("T4", "Sami Issa", "Inactive") })
        {
            var record = new TeacherRecord { Id = New(key + "-record"), UserId = await Account(key, name), FullName = name };
            await Save(record);
            await Save(new SchoolTeacher { Id = New(key), SchoolId = school, TeacherId = record.Id, Status = status });
        }
        TeachingAssignment Teach(string key, string teacher, string subject, string section, string status = "Active") => new() { Id = New(key), SchoolId = school, AcademicYearId = Id["Y2"], SectionId = Id[section], SubjectId = Id[subject],
            SchoolTeacherId = Id[teacher], Status = status, CreatedAt = now, UpdatedAt = now };
        await Save(Teach("T1-9A", "T1", "Physics", "9A"), Teach("T1-9B", "T1", "Physics", "9B"), Teach("T2-9A", "T2", "Math", "9A"), Teach("T3-10A", "T3", "Math", "10A"), Teach("T2-10A", "T2", "Physics", "10A", "Retired"));

        // Students of 2026/2027: six in 9 A, five in 9 B, two in 10 A, one without a class; one left 9 B on 15 October, one left 9 A on 20 November.
        (string Key, string Name, string? Section, string From, string Status, string? Until)[] people =
        [
            ("a1", "أحمد علي", "9A", "2026-09-06 08:00", "Enrolled", null), ("a2", "Basma Nabil", "9A", "2026-09-06 08:00", "Enrolled", null), ("a3", "Cyrine Adel", "9A", "2026-09-06 08:00", "Enrolled", null),
            ("a4", "=1+1 Dana", "9A", "2026-09-06 08:00", "Enrolled", null), ("a5", "إيمان سعد", "9A", "2026-09-06 08:00", "Enrolled", null), ("a6", "Faris Omar", "9A", "2026-09-06 08:00", "Enrolled", null),
            ("b1", "Ghada Samir", "9B", "2026-09-06 08:00", "Enrolled", null), ("b2", "Hani Rami", "9B", "2026-09-06 08:00", "Enrolled", null), ("b3", "Ibtisam Zaid", "9B", "2026-09-06 08:00", "Enrolled", null),
            ("b4", "Jad Karim", "9B", "2026-09-06 08:00", "Enrolled", null), ("b5", "Kinan Fadi", "9B", "2026-09-06 08:00", "Enrolled", null), ("b6", "Laila Gone", "9B", "2026-09-06 08:00", "Withdrawn", "2026-10-15 08:00"),
            ("c1", "Maha Tareq", "10A", "2026-09-06 08:00", "Enrolled", null), ("c2", "Nour Basem", "10A", "2026-10-31 22:30", "Enrolled", null),
            ("u1", "Omar Unplaced", null, "2026-11-10 08:00", "Enrolled", null), ("t1", "Petra Moved", "9A", "2026-09-06 08:00", "TransferredOut", "2026-11-20 08:00")
        ];
        var number = 0;
        async Task Enroll(string key, string year, string? section, string from, string status, string? until)
        {
            var enrollment = new StudentEnrollment { Id = New($"{key}-{year}"), SchoolId = school, AcademicYearId = Id[year], SchoolStudentId = Id[key + "-member"], StudentId = Id[key], Status = status,
                EnrolledAt = At(from).UtcDateTime, EndedAt = until is null ? null : At(until).UtcDateTime, CreatedAt = now, UpdatedAt = now };
            await Save(enrollment);
            if (section is not null)
                await Save(new EnrollmentPlacement { Id = New($"{key}-{year}-place"), SchoolId = school, AcademicYearId = Id[year], EnrollmentId = enrollment.Id, SectionId = Id[section], EffectiveFrom = enrollment.EnrolledAt, EffectiveTo = enrollment.EndedAt,
                    GradeNameSnapshot = section.StartsWith("10", StringComparison.Ordinal) ? "Grade 10" : "Grade 9", SectionNameSnapshot = section, ActorId = manager, CreatedAt = now });
        }
        foreach (var (key, name, section, from, status, until) in people)
        {
            var code = $"R{++number:00}";
            await Save(new StudentRecord { Id = New(key), UserId = await Account(key, name), FullName = name });
            await Save(new SchoolStudent { Id = New(key + "-member"), SchoolId = school, StudentId = Id[key], StudentCode = code, NormalizedCode = code, Status = "Enrolled" });
            await Enroll(key, "Y2", section, from, status, until);
        }
        // Last year three of them finished: one was promoted, one promotion was corrected later, one graduated.
        foreach (var key in new[] { "a1", "a2", "a3" }) await Enroll(key, "Y1", "9A-old", "2025-09-07 08:00", "Completed", "2026-06-30 08:00");
        await Save(new PromotionBatch { Id = New("batch"), SchoolId = school, SourceYearId = Id["Y1"], TargetYearId = Id["Y2"], ExecutedById = manager, ExecutedAt = At("2026-08-20 08:00") });
        PromotionDecision Decide(string student, string outcome) => new() { Id = New(student + "-decision"), BatchId = Id["batch"], SchoolId = school, SourceYearId = Id["Y1"], TargetYearId = Id["Y2"], SourceEnrollmentId = Id[student + "-Y1"],
            SourcePlacementId = Id[student + "-Y1-place"], TargetEnrollmentId = outcome == "Promote" ? Id[student + "-Y2"] : null, TargetPlacementId = outcome == "Promote" ? Id[student + "-Y2-place"] : null, Outcome = outcome };
        await Save(Decide("a1", "Promote"), Decide("a2", "Promote"), Decide("a3", "Graduate"));
        await Save(new PromotionCorrection { Id = Guid.NewGuid(), DecisionId = Id["a2-decision"], ActorId = manager, Reason = "Entered by mistake", CorrectedAt = At("2026-08-25 08:00") });

        // One published timetable (9 A): physics on Sunday 1 and Tuesday 2, mathematics on Sunday 2.
        await Save(new TimetableRevision { Id = New("revision"), SchoolId = school, AcademicYearId = Id["Y2"], SectionId = Id["9A"], SavedById = manager, SavedAt = now, Published = true, Current = true });
        foreach (var (teacher, subject, name, day, period) in new[] { ("T1", "Physics", "Physics", 0, 1), ("T2", "Math", "Mathematics", 0, 2), ("T1", "Physics", "Physics", 2, 2) })
        {
            var cell = new TimetableCell { Id = Guid.NewGuid(), SchoolId = school, AcademicYearId = Id["Y2"], SectionId = Id["9A"], RevisionId = Id["revision"], AssignmentId = Id[teacher + "-9A"], SubjectId = Id[subject], SchoolTeacherId = Id[teacher],
                DayNumber = (byte)day, PeriodNumber = (byte)period, SubjectName = name, TeacherName = "Ahmad Nasser" };
            await Save(cell);
            await Save(new PublishedTimetableOccupancy { SchoolId = school, AcademicYearId = Id["Y2"], SectionId = Id["9A"], CellId = cell.Id, SchoolTeacherId = Id[teacher], DayNumber = (byte)day, PeriodNumber = (byte)period });
        }

        // Channels, assignments and submissions.
        async Task Channel(string key, string teacher, string subject, string year, params string[] sections)
        {
            await Save(new EducationalChannel { Id = New(key), SchoolId = school, AcademicYearId = Id[year], SubjectId = Id[subject], OwnerUserId = Users[teacher], Kind = "School", NameEn = key, NameAr = "قناة " + key,
                SchoolTargetKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Guid.NewGuid().ToString()))), IsPrivate = true, CreatedAt = now, UpdatedAt = now });
            foreach (var section in sections) await Save(new ChannelSection { ChannelId = Id[key], SchoolId = school, AcademicYearId = Id[year], SectionId = Id[section], SubjectId = Id[subject] });
        }
        await Channel("Physics channel", "T1", "Physics", "Y2", "9A", "9B", "9C");
        await Channel("Math channel", "T2", "Math", "Y2", "9A");
        await Channel("Math channel 10", "T3", "Math", "Y2", "10A");
        await Channel("Old channel", "T1", "Physics", "Y1", "9A-old");
        async Task Work(string title, string channel, string teacher, string subject, string? published, string status, string[] sections, params (string Student, string At, bool Late)[] submissions)
        {
            var created = At(published ?? "2026-10-01 08:00");
            var year = title == "Old work" ? "Y1" : "Y2";
            await Save(new EducationalAssignment { Id = New(title), SchoolId = school, AcademicYearId = Id[year], ChannelId = Id[channel], SubjectId = Id[subject], CreatedById = Users[teacher], Title = title, Instructions = "Do it.", Status = status, MaximumScore = 20,
                DueAt = title == "Open task" ? At("2099-01-01 08:00") : created.AddDays(7), CreatedAt = created, UpdatedAt = created, PublishedAt = published is null ? null : created, ClosedAt = status == "Closed" ? created.AddDays(8) : null });
            foreach (var section in sections) await Save(new AssignmentSection { AssignmentId = Id[title], ChannelId = Id[channel], SectionId = Id[section] });
            foreach (var (student, at, late) in submissions)
                await Save(new AssignmentSubmission { Id = New($"{title}-{student}"), AssignmentId = Id[title], SchoolId = school, AcademicYearId = Id[year], StudentId = Id[student], Text = "Answer", SubmittedAt = At(at), UpdatedAt = At(at), Late = late });
        }
        // Forces: 7 in 9 A (t1 was still there) and 6 in 9 B (b6 was still there) = 13. Submitted: a1, a2 late, a3, b1, b6, t1 = 6.
        await Work("Forces", "Physics channel", "T1", "Physics", "2026-10-01 08:00", "Published", ["9A", "9B"], ("a1", "2026-10-03 08:00", false), ("a2", "2026-10-20 08:00", true), ("a3", "2026-10-04 08:00", false),
            ("b1", "2026-10-03 23:00", false), ("b6", "2026-10-02 08:00", false), ("t1", "2026-10-02 08:00", false));
        await Work("Energy", "Physics channel", "T1", "Physics", "2026-12-01 08:00", "Closed", ["9A"], ("a1", "2026-12-02 08:00", false));
        await Work("Fractions", "Math channel", "T2", "Math", "2026-11-30 22:30", "Published", ["9A"]);          // 1 December in Amman, nobody submitted
        await Work("Sets", "Math channel 10", "T3", "Math", "2026-09-10 08:00", "Published", ["10A"], ("c1", "2026-09-12 08:00", false));   // c2 came later, so one was expected
        await Work("For an empty class", "Physics channel", "T1", "Physics", "2026-11-01 08:00", "Published", ["9C"]);
        await Work("Open task", "Physics channel", "T1", "Physics", "2026-12-10 08:00", "Published", ["9A"], ("a1", "2026-12-11 08:00", false));   // not due yet: six students, one early
        await Work("Old work", "Old channel", "T1", "Physics", "2025-10-01 08:00", "Closed", ["9A-old"], ("a1", "2025-10-03 08:00", false));
        await Work("Not published", "Physics channel", "T1", "Physics", null, "Draft", ["9A"]);
        await Save(new AssignmentEvaluation { Id = Guid.NewGuid(), SubmissionId = Id["Forces-a1"], EvaluatorId = Users["T1"], Score = 18, Feedback = "Good", State = "Published", CreatedAt = At("2026-10-05 08:00"), UpdatedAt = At("2026-10-05 08:00"), ReleasedAt = At("2026-10-05 08:00") },
            new AssignmentEvaluation { Id = Guid.NewGuid(), SubmissionId = Id["Forces-a2"], EvaluatorId = Users["T1"], Score = 9, Feedback = "Draft", State = "Draft", CreatedAt = At("2026-10-21 08:00"), UpdatedAt = At("2026-10-21 08:00") });

        // Lessons: one shared plan, one no longer shared, one private; a lesson post, a hidden one and an ordinary post with three comments and a deleted one.
        LessonPlan Plan(string title) => new() { Id = New(title), TeacherId = Users["T1"], TeachingAssignmentId = Id["T1-9A"], Title = title, Subject = "Physics", Topic = title, GradeLevel = "9", DurationMinutes = 45, Status = "Ready", CreatedAt = now, UpdatedAt = now };
        await Save(Plan("Newton"), Plan("Old plan"), Plan("Private plan"));
        await Save(new LessonPlanShare { Id = Guid.NewGuid(), LessonPlanId = Id["Newton"], ChannelId = Id["Physics channel"], SharedById = Users["T1"], SharedAt = At("2026-10-05 08:00") },
            new LessonPlanShare { Id = Guid.NewGuid(), LessonPlanId = Id["Old plan"], ChannelId = Id["Physics channel"], SharedById = Users["T1"], SharedAt = At("2026-09-20 08:00"), RevokedAt = At("2026-09-25 08:00") });
        ChannelPost Post(string title, string kind, bool hidden) => new() { Id = New(title), ChannelId = Id["Math channel"], AuthorId = Users["T2"], Kind = kind, Title = title, Body = "Text", IsHidden = hidden, CreatedAt = At("2026-11-02 08:00"), UpdatedAt = At("2026-11-02 08:00") };
        await Save(Post("Fractions intro", "Lesson", false), Post("Hidden lesson", "Lesson", true), Post("News", "Post", false));
        ChannelComment Comment(string student, string at, bool deleted = false) => new() { Id = Guid.NewGuid(), PostId = Id["News"], AuthorId = Users[student], Body = "Comment", CreatedAt = At(at), UpdatedAt = At(at), DeletedAt = deleted ? At(at) : null };
        await Save(Comment("a1", "2026-10-04 09:00"), Comment("a1", "2026-10-04 10:00"), Comment("b2", "2026-10-06 09:00"), Comment("a6", "2026-10-06 09:00", true));

        // Recruitment. A vacancy names a subject of ORBIT's common list, not of the school's own list.
        SubjectCatalogEntry Catalog(string key, string name, string arabic) => new() { Id = New(key), Code = key, NormalizedCode = key.ToUpperInvariant(), NameEn = name, NameAr = arabic };
        await Save(Catalog("figures-physics", "Physics", "الفيزياء"), Catalog("figures-math", "Mathematics", "الرياضيات"), Catalog("figures-art", "Art", "الفنون"));
        RecruitmentOpportunity Vacancy(string title, string subject, string employment, string status, string created) => new() { Id = New(title), SchoolId = school, SubjectId = Id[subject], Title = title, Location = "Amman", Employment = employment, Experience = 2,
            Grades = "9", Skills = "x", Qualifications = "x", Description = "x", Status = status, CreatedAt = At(created), UpdatedAt = At(created) };
        await Save(Vacancy("Physics teacher", "figures-physics", "FullTime", "Published", "2026-11-01 08:00"), Vacancy("Math teacher", "figures-math", "PartTime", "Draft", "2026-12-05 08:00"));
        var applied = 0;
        foreach (var status in new[] { "Pending", "Review", "Shortlisted", "Accepted", "Rejected" })
        {
            var record = new TeacherRecord { Id = Guid.NewGuid(), UserId = await Account("applicant-" + status, "Applicant " + status), FullName = "Applicant " + status };
            await Save(record);
            await Save(new RecruitmentApplication { Id = New(status), SchoolId = school, OpportunityId = Id["Physics teacher"], TeacherId = record.Id, TeacherName = record.FullName, Qualification = "BSc", ExperienceYears = 3, Message = "Hello", Status = status,
                CreatedAt = At("2026-11-05 08:00").AddDays(applied), UpdatedAt = At("2026-11-05 08:00").AddDays(applied++) });
        }
        RecruitmentInterview Interview(string application, string status, string at) => new() { Id = Guid.NewGuid(), SchoolId = school, OpportunityId = Id["Physics teacher"], ApplicationId = Id[application], Status = status, Mode = "InPerson", Location = "School",
            StartAt = At(at), EndAt = At(at).AddMinutes(30), UpdatedAt = At(at) };
        await Save(Interview("Shortlisted", "Scheduled", "2026-11-20 08:00"), Interview("Accepted", "Completed", "2026-11-21 08:00"), Interview("Rejected", "Cancelled", "2026-11-22 08:00"));

        // The tutor: b1 is the only one of 9 B. "Rare" has one student. "Edge" was opened at half past midnight on the first day of the year in Amman.
        string[] five = ["a1", "a2", "a3", "a4", "a5"];
        await LessonsAsync(world, "Forces", [.. five, "b1"], "2026-10-05 09:00", _ => (2, 4), completed: 5);
        await LessonsAsync(world, "Forces", ["a1"], "2026-10-12 09:00", _ => (0, 0));
        await LessonsAsync(world, "Easy", five, "2026-10-06 09:00", _ => (2, 2));
        await LessonsAsync(world, "Hard", five, "2026-10-06 09:00", _ => (0, 3));
        await LessonsAsync(world, "Few", five, "2026-10-06 09:00", _ => (1, 1));
        await LessonsAsync(world, "Rare", ["a1"], "2026-10-12 09:00", _ => (1, 2));
        await LessonsAsync(world, "Edge", five, "2026-08-31 21:30", _ => (3, 4));
        return true;
    });

    private static Task<bool> LessonsAsync(TestWorld world, string name, string[] students, string at, Func<int, (int Correct, int Attempts)> result, int completed = 0) => Run(world.Services, async s =>
    {
        var db = s.GetRequiredService<OrbitIdentityContext>();
        if (!Id.ContainsKey("node-" + name))
        {
            db.Add(new AiCurriculumNode { Id = Id["node-" + name] = Guid.NewGuid(), Kind = "Country", Code = "figures-" + name, NameAr = "درس " + name, NameEn = name, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        var node = Id["node-" + name];
        for (var i = 0; i < students.Length; i++)
            db.Add(new AiLearningSession { Id = Guid.NewGuid(), StudentUserId = Users[students[i]], SchoolId = Id["school"], CurriculumEditionId = node, CurriculumNodeId = node, GradeCode = "9", SubjectCode = "Physics", Topic = name,
                CorrectCount = result(i).Correct, AttemptCount = result(i).Attempts, CreatedAt = At(at), LastActivityAt = At(at), CompletedAt = i < completed ? At(at) : null });
        await db.SaveChangesAsync();
        return true;
    });
}
