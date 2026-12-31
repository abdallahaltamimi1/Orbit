using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Ai.Records;
using Orbit.Web.Data;
using Orbit.Web.Reports;
using static TeacherStudioChecks;

/// <summary>
/// The chat assistant for all four roles (--assistant-coverage --part 5): every record tool runs against the invented school, whose figures are worked out by hand in the seeds.
/// The hosted model is a stand-in that returns a given entry of the list. So these checks prove routing, rights and figures. They do not prove that a real model picks that entry.
/// </summary>
internal static partial class ReportFigureChecks
{
    private static readonly (string User, string Role)[] Four = [("a1", "Student"), ("T1", "Teacher"), ("manager", "School"), ("admin", "Admin")];

    public static async Task AssistantCoverageAsync(TestWorld world)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        await world.ResetAiTablesAsync();
        await SeedAsync(world);
        await using var built = TestWorld.BuildServices(true, VisualStudioSettings(), s => { s.AddOrbitReports(); s.AddIdentityCore<OrbitUser>().AddEntityFrameworkStores<OrbitIdentityContext>(); });
        services = built;
        await TeacherDataAsync(world);
        await ExamsAsync(world);
        await CoverageSeedAsync(world);
        var local = new ScriptedModel(true) { Throw = new AiProviderException(AiErrorKind.Unavailable, "local", "the educational model is not part of these checks") };
        var hosted = new ScriptedModel(true, local: false);
        await using var on = AssistantServices(local, new CountingConfirmation(), new() { ["Orbit:Reports:Analysis:Enabled"] = "false", ["Orbit:Ai:Assistant:Provider"] = "backup", ["Orbit:Ai:Providers:HostedAllowed"] = "true" }, backup: hosted);
        if (Environment.GetCommandLineArgs().Contains("--limits")) { await BoundariesAsync(on, hosted); return; }   // this part alone
        await EveryToolAsync(on);
        await QuestionsAsync(on, hosted, world.SchoolA);
        await ReplayAsync(on, hosted);
        await HiddenAsync(on, hosted);
        await ReliabilityAsync(on, hosted);
        ManyNamesStayHidden();
        await BoundariesAsync(on, hosted);
    }

    /// <summary>
    /// a1 in physics: two days absent, one late, five present, so 6 of 8. One announcement for everybody and one for the teachers. One interview next week. Two achievements with 35 points.
    /// </summary>
    private static Task CoverageSeedAsync(TestWorld world) => Run(world.Services, async s =>
    {
        var db = s.GetRequiredService<OrbitIdentityContext>();
        var now = DateTimeOffset.UtcNow;
        var school = Id["school"];
        Users["admin"] = world.PlatformAdmin;
        MonitoringRecord Mark(string student, string section, string classification, int daysAgo) => new()
        {
            Id = Guid.NewGuid(), SchoolId = school, AcademicYearId = Id["Y2"], EnrollmentId = Id[student + "-Y2"], PlacementId = Id[student + "-Y2-place"], SectionId = Id[section], SubjectId = Id["Physics"],
            CreatedById = Users["T1"], Kind = "Attendance", Classification = classification, Notes = "a private remark", CreatedAt = now.AddDays(-daysAgo), UpdatedAt = now.AddDays(-daysAgo)
        };
        db.AddRange(Mark("a1", "9A", "Absent", 1), Mark("a1", "9A", "Absent", 2), Mark("a1", "9A", "Late", 3), Mark("a2", "9A", "Present", 1), Mark("a2", "9A", "Absent", 2), Mark("b1", "9B", "Present", 1));
        db.AddRange(Enumerable.Range(4, 5).Select(day => Mark("a1", "9A", "Present", day)));

        SchoolAnnouncement Announce(string title, int daysAgo) => new() { Id = Guid.NewGuid(), SchoolId = school, CreatedById = Users["manager"], Title = title, Content = "Text of " + title, Status = "Published", PublishedAt = now.AddDays(-daysAgo), CreatedAt = now.AddDays(-daysAgo), UpdatedAt = now.AddDays(-daysAgo) };
        var (trip, staff) = (Announce("Science trip", 1), Announce("Staff meeting notes", 2));
        db.AddRange(trip, staff);
        await db.SaveChangesAsync();
        db.AddRange(new SchoolAnnouncementRecipient { AnnouncementId = trip.Id, UserId = Users["a1"] }, new SchoolAnnouncementRecipient { AnnouncementId = trip.Id, UserId = Users["T1"] }, new SchoolAnnouncementRecipient { AnnouncementId = staff.Id, UserId = Users["T1"] });

        var application = await db.Set<RecruitmentApplication>().FirstAsync(a => a.SchoolId == school && a.Status == "Shortlisted");
        db.Add(new RecruitmentInterview { Id = Guid.NewGuid(), SchoolId = school, OpportunityId = application.OpportunityId, ApplicationId = application.Id, Mode = "Online", ExternalUrl = "https://example.test/room", Notes = "a private remark", StartAt = now.AddDays(3), EndAt = now.AddDays(3).AddHours(1), UpdatedAt = now });
        db.AddRange(new StudentAchievement { UserId = Users["a1"], Key = "first-topic", Xp = 15, AwardedAt = now.AddDays(-2) }, new StudentAchievement { UserId = Users["a1"], Key = "five-topics", Xp = 20, AwardedAt = now.AddDays(-1) });
        db.Add(new ExchangeListing { Id = Guid.NewGuid(), SchoolId = school, OwnerId = Users["a2"], Title = "Physics book", Description = "Like new", Contact = "0790000000", Price = 5, CreatedAt = now, UpdatedAt = now });
        db.Add(new LabExperimentSession { Id = Guid.NewGuid(), StudentUserId = Users["a1"], ExperimentId = "ohm", Status = LabSessionStatus.Completed, CreatedAt = now.AddDays(-1), LastActivityAt = now, CompletedAt = now });
        return await db.SaveChangesAsync();
    });

    private static Task<T> AsAsync<T>(ServiceProvider provider, string user, string role, string language, Func<IServiceProvider, AiPrincipal, Task<T>> work) => Run(provider, async s =>
    {
        CultureInfo.CurrentUICulture = new CultureInfo(language);
        // The person is signed in as on the website. Pages such as the lesson studio check the request itself, not only the person of the chat.
        var http = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = s, User = TestWorld.SignedIn(Users[user], role) };
        http.Request.Scheme = "https";
        s.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>().HttpContext = http;
        return await work(s, await s.GetRequiredService<IAiPrincipalResolver>().ResolveAsync(http.User));
    });

    private static RecordContext ContextOf(AiPrincipal who, string language) => new(who, Guid.Parse(who.UserId), Guid.TryParse(who.SchoolId, out var school) ? school : null, language, DateTime.UtcNow);

    /// <summary>Every tool answers or asks for the one thing it needs, in both languages, and the columns a model is told about exist. Without that check a sort by a missing column would only fail for a user.</summary>
    private static async Task EveryToolAsync(ServiceProvider on)
    {
        foreach (var (user, role) in Four)
        {
            Verify.Section($"Assistant coverage: every tool of the {role} role");
            var names = await AsAsync(on, user, role, "en", (s, who) => Task.FromResult(s.GetRequiredService<RecordToolRegistry>().For(who.Role).Select(t => t.Name).ToList()));
            Verify.That(names.Count == names.Distinct().Count(), $"{names.Count} tools, each name once");
            foreach (var name in names)
            {
                var problems = new List<string>();
                var line = "";
                foreach (var language in new[] { "en", "ar" })
                {
                    try
                    {
                        var (tool, outcome) = await AsAsync(on, user, role, language, async (s, who) =>
                        {
                            var found = s.GetRequiredService<RecordToolRegistry>().Find(who.Role, name)!;
                            return (found, await found.RunAsync(ContextOf(who, language), RecordArguments.None, default));
                        });
                        if (outcome.Result is not { } result) { line = "asks: " + outcome.ClarificationEn; continue; }
                        line = $"{result.TotalRows} rows | {string.Join(", ", result.Columns.Select(c => c.Key))} | {string.Join("; ", result.Facts.Select(f => $"{f.LabelEn}: {f.Value}"))}";
                        problems.AddRange(tool.Columns.Where(c => result.Columns.All(x => x.Key != c)).Select(c => $"the column \"{c}\" does not exist"));
                        if (tool.Columns.Count > 0 && result.Columns.Count == 0) problems.Add("a table is promised and there is none");
                        if (string.IsNullOrWhiteSpace(result.Title(language))) problems.Add("no title");
                        problems.AddRange(result.Links.Where(l => !l.Href.StartsWith('/')).Select(l => "a link outside ORBIT: " + l.Href));
                        if (JsonSerializer.Serialize(result).Contains("private remark")) problems.Add("a private remark is shown");
                    }
                    catch (Exception e) { problems.Add($"{e.GetType().Name}: {e.Message.Split('\n')[0]}"); }
                }
                Verify.That(problems.Count == 0, $"{name}: {string.Join(" / ", problems.Distinct())}{(line.Length > 330 ? line[..330] + "..." : line)}");
            }
        }
    }
}
