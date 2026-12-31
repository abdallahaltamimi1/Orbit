using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Security;
using Orbit.Web.Data;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis.Smart;
using static TeacherStudioChecks;

/// <summary>The permanent history of the AI reports (ai.SmartReports): what is stored, who may open it, how long it stays, and the prepared SQL files.</summary>
internal static partial class ReportFigureChecks
{
    private static readonly JsonSerializerOptions Page = new(JsonSerializerDefaults.Web);

    private static async Task SmartHistoryAsync(TestWorld world)
    {
        Verify.Section("AI Reports: the permanent history");
        Task<T> Db<T>(Func<OrbitIdentityContext, Task<T>> work) => Run(world.Services, s => work(s.GetRequiredService<OrbitIdentityContext>()));
        Task<int> Sql(string sql) => Db(db => db.Database.ExecuteSqlRawAsync(sql));
        // Every call uses its own provider, like an application that was started again in between: nothing can come from memory.
        async Task<T> Fresh<T>(Func<SmartReports, Task<T>> work, Dictionary<string, string?>? settings = null)
        {
            await using var provider = AssistantServices(new ScriptedModel(false), more: new(settings ?? []) { ["Orbit:Reports:Analysis:Enabled"] = "false" });
            return await Run(provider, s => work(s.GetRequiredService<SmartReports>()));
        }
        Task<SmartReport?> Open(Guid id, AiPrincipal? who = null) => Fresh(r => r.FindAsync(who ?? Manager, id, default));
        Task<SmartHistoryPage> History(AiPrincipal? who = null) => Fresh(r => r.HistoryAsync(who ?? Manager, default));

        // ---- What is stored
        await Sql("DELETE FROM ai.SmartReports");
        var made = await MadeAsync("Show the five most engaged students of the academic year");
        var row = await Db(db => db.Set<SavedSmartReport>().AsNoTracking().SingleAsync(r => r.Id == made.Id));
        Verify.That(row.OwnerUserId == Users["manager"] && row.SchoolId == Id["school"] && row.Language == "en" && !row.WrittenByAi && row.Fingerprint.Length == 64, "a report is stored with its owner, its school, its language and the time");
        var people = await Db(async db => (await db.Set<StudentRecord>().Where(p => db.Set<SchoolStudent>().Any(m => m.StudentId == p.Id && m.SchoolId == Id["school"])).Select(p => p.FullName).ToListAsync())
            .Concat(await db.Set<TeacherRecord>().Where(p => db.Set<SchoolTeacher>().Any(m => m.TeacherId == p.Id && m.SchoolId == Id["school"])).Select(p => p.FullName).ToListAsync()).Where(n => n.Trim().Length > 1).Distinct().ToList());
        var codes = await Db(db => db.Set<SchoolStudent>().Where(m => m.SchoolId == Id["school"]).Select(m => m.StudentCode).ToListAsync());
        Verify.That(made.Tables[0].Rows.Any(r => people.Contains((string)r.Values["name"]!)), "(the report itself does name students)");
        var stored = row.SnapshotJson + row.SpecificationJson + row.Title + row.RequestText;
        Verify.That(!people.Any(stored.Contains) && !codes.Any(code => stored.Contains($"\"{code}\"")), "no name and no number of a student or teacher is stored" + Found(stored, people));
        var opened = await Open(made.Id);
        Same("opened after a restart, the page gets exactly the same report", JsonSerializer.Serialize(opened, Page), JsonSerializer.Serialize(made, Page));

        foreach (var text in new[] { "إعداد تقرير شامل عن أداء المدرسة", "Which teachers published the most educational content?", "Show students requiring academic follow-up, with recommendations", "Monthly submission rate", "Show the list of students", "Show the assignments report", "job applications" })
        {
            var (result, _) = await SmartAsync(smart!, text);
            if (result.Report is not { } report) { Console.WriteLine($"        (\"{text}\" is not a report: {result.Kind})"); continue; }
            var again = (await Open(report.Id))!;
            var kept = await Db(db => db.Set<SavedSmartReport>().Where(r => r.Id == report.Id).Select(r => r.SnapshotJson).SingleAsync());
            var outsiders = report.Tables.SelectMany(t => t.Columns.Where(c => c.Kind == ReportValueKind.Person).SelectMany(c => t.Rows.Select(r => r.Values.GetValueOrDefault(c.Key) as string))).OfType<string>().Where(n => n.Any(char.IsLetter) && !people.Any(n.StartsWith)).Distinct().ToList();
            var same = outsiders.Count > 0 || JsonSerializer.Serialize(again, Page) == JsonSerializer.Serialize(report, Page) && ReadExcel(ReportExport.Excel(again)).Sheets.SelectMany(s => s).SequenceEqual(ReadExcel(ReportExport.Excel(report)).Sheets.SelectMany(s => s));
            Verify.That(same && !people.Concat(outsiders).Any(kept.Contains), $"\"{text}\": the same page and the same Excel file afterwards, and no name in the database ({report.Tables.Sum(t => t.Rows.Count)} rows{(outsiders.Count > 0 ? $", {outsiders.Count} people from outside the school are not kept" : "")})" + (same ? "" : " the page differs") + Found(kept, people.Concat(outsiders)));
        }
        var typed = await MadeAsync("Submission rate by subject of teacher Ahmad Nasser", r => r.Answers = new() { ["teacher"] = Id["T1"].ToString() });
        var asked = await Db(db => db.Set<SavedSmartReport>().Where(r => r.Id == typed.Id).Select(r => r.RequestText).SingleAsync());
        Verify.That(!asked.Contains("Nasser") && (await History()).Items.Any(i => i.Id == typed.Id && i.Request.Contains("Ahmad Nasser")), "a name typed into the request is not stored, and the list shows it to the manager");

        // ---- Names of today
        await Db(async db => { var student = await db.Set<StudentRecord>().SingleAsync(s => s.FullName == "أحمد علي"); student.FullName = "أحمد علي حسن"; return await db.SaveChangesAsync(); });
        Verify.That((await Open(made.Id))!.Tables[0].Rows[0].Values["name"] is "أحمد علي حسن", "a corrected name appears corrected in an old report");
        await Db(async db => { var student = await db.Set<StudentRecord>().SingleAsync(s => s.FullName == "أحمد علي حسن"); student.FullName = "أحمد علي"; return await db.SaveChangesAsync(); });
        var person = new SmartPerson('S', Guid.NewGuid(), "Ali", "17");
        var small = made with { Request = "Ali and Alignment ⟦S:" + Id["school"].ToString("N") + "⟧", Tables = [], Facts = [new("n", "Rows", 17)] };
        var written = SmartSnapshot.Write(small, new SmartSpec([], new SmartScope()), [person]);
        Verify.That(written.Request.StartsWith($"⟦S:{person.Id:N}⟧ and Alignment [S:") && SmartSnapshot.Read(written, [person], false).Report.Request.StartsWith("Ali and Alignment [S:"), "a short name is hidden only as a whole word, and nobody can write a reference into a request");
        Verify.That(SmartSnapshot.Read(written, [], false).Report.Request.StartsWith("(name not kept) and"), "a person who is no longer in the records of the school is no longer named");

        // ---- Who may open, change and delete
        var strangers = new (string Who, AiPrincipal Principal)[]
        {
            ("another account that claims to be a manager", new(Users["T1"].ToString(), AiRole.SchoolAdmin, Id["school"].ToString())), ("the manager as a teacher", new(Users["manager"].ToString(), AiRole.Teacher, Id["school"].ToString())),
            ("a student", new(Users["a1"].ToString(), AiRole.Student, Id["school"].ToString())), ("the platform admin", new(Users["manager"].ToString(), AiRole.PlatformAdmin, null))
        };
        foreach (var (who, principal) in strangers)
        {
            var open = await Open(made.Id, principal) is null && (await History(principal)).Items.Count == 0;
            var delete = !await Fresh(r => r.RemoveAsync(principal, made.Id, default));
            var update = (await Fresh(r => r.AgainAsync(principal, made.Id, _ => Task.CompletedTask, default))).Kind;
            var change = (await Fresh(r => r.CreateAsync(principal, new SmartReportRequest { Text = "Only show Grade 9", Refines = made.Id }, _ => Task.CompletedTask, default))).Kind;
            Verify.That(open && delete && update == SmartEventKind.Failed && change == SmartEventKind.Failed, $"{who}: no list, no report, no deletion, no update and no change");
        }
        await Sql($"UPDATE dbo.SchoolMemberships SET Status = 'Removed' WHERE UserId = '{Users["manager"]}'");
        Verify.That(await Open(made.Id) is null && (await History()).Items.Count == 0 && !await Fresh(r => r.RemoveAsync(Manager, made.Id, default)) && (await Fresh(r => r.AgainAsync(Manager, made.Id, _ => Task.CompletedTask, default))).Kind == SmartEventKind.Failed,
            "after the manager lost the school, the stored reports of that school are closed for every action");
        await Sql($"UPDATE dbo.SchoolMemberships SET Status = 'Active' WHERE UserId = '{Users["manager"]}'");
        Verify.That(await Open(made.Id) is not null, "(and open again with the right)");

        // ---- Work with a stored report
        var updated = await Fresh(r => r.AgainAsync(Manager, made.Id, _ => Task.CompletedTask, default));
        Verify.That(updated.Report is { } newer && newer.Id != made.Id && SmartRows(newer.Tables[0], "name", "activities") == SmartRows(made.Tables[0], "name", "activities") && await Open(made.Id) is not null, "\"update the data\" of a stored report makes a second one and keeps the first");
        var sections = await MadeAsync("Submission rate by section from 2026-10-01 to 2026-10-31");
        var changed = await Fresh(r => r.CreateAsync(Manager, new SmartReportRequest { Text = "Only show Grade 9", Refines = sections.Id }, _ => Task.CompletedTask, default));
        Verify.That(changed.Report is { } nine && nine.Tables[0].Rows.All(r => ((string)r.Values["name"]!).StartsWith("Grade 9")) && nine.Period == sections.Period, "a stored report can be changed: its period and measures are kept");
        var repeated = await Fresh(r => r.CreateAsync(Manager, new SmartReportRequest { Text = "Submission rate by section from 2026-10-01 to 2026-10-31" }, _ => Task.CompletedTask, default));
        Verify.That(repeated.Report is { Reused: true } reused && reused.Id == sections.Id, "the same request minutes later shows the stored report instead of calculating it again");
        Verify.That(await Fresh(r => r.RemoveAsync(Manager, sections.Id, default)) && await Open(sections.Id) is null && !await Db(db => db.Set<SavedSmartReport>().AnyAsync(r => r.Id == sections.Id)), "deleting removes the row itself");

        // ---- Cancel while the server works: the work ends, nothing is stored, and the next report can start at once
        var rows = await Db(db => db.Set<SavedSmartReport>().CountAsync());
        foreach (var at in new[] { SmartStage.Retrieving, SmartStage.Calculating, SmartStage.Analyzing, SmartStage.Preparing })
        {
            await using var provider = AssistantServices(new ScriptedModel(false), more: new() { ["Orbit:Reports:Analysis:Enabled"] = "false" });
            using var cancel = new CancellationTokenSource();
            var stopped = false;
            try
            {
                await Run(provider, s => s.GetRequiredService<SmartReports>().CreateAsync(Manager, new SmartReportRequest { Text = "Late submissions by subject" }, step => { if (step.Stage == at) cancel.Cancel(); return Task.CompletedTask; }, cancel.Token));
            }
            catch (OperationCanceledException) { stopped = true; }
            var now = await Db(db => db.Set<SavedSmartReport>().CountAsync());
            var next = await Run(provider, s => s.GetRequiredService<SmartReports>().FiltersAsync(Manager, new ReportQuery(), default)) is not null && provider.GetRequiredService<SmartReportStore>().TryStart(Users["manager"]);
            Verify.That(stopped && now == rows && next, $"cancelled at {at}: the work ends, nothing is stored, and the person can start again");
        }

        // ---- How long, and how many
        await Sql("DELETE FROM ai.SmartReports");
        var (old, recent) = (await MadeAsync("Submission rate by grade"), await MadeAsync("Submission rate by subject"));
        await Sql($"UPDATE ai.SmartReports SET CreatedAt = DATEADD(day, -91, SYSDATETIMEOFFSET()) WHERE Id = '{old.Id}'");
        await Sql($"UPDATE ai.SmartReports SET CreatedAt = DATEADD(day, -89, SYSDATETIMEOFFSET()) WHERE Id = '{recent.Id}'");
        var page = await History();
        Verify.That(page is { Permanent: true, RetentionDays: 90, Items.Count: 1 } && page.Items[0].Id == recent.Id && await Open(old.Id) is null, "a report of 91 days is closed at once, one of 89 days is not");
        await using (var provider = AssistantServices(new ScriptedModel(false)))
            Same("the daily deletion removes exactly the old one", $"{await Run(provider, s => s.GetRequiredService<SmartReportHistory>().CleanAsync(default))} {await Db(db => db.Set<SavedSmartReport>().CountAsync())}", "1 1");
        Verify.That((await Fresh(r => r.HistoryAsync(Manager, default), new() { ["Orbit:Reports:History:RetentionDays"] = "30" })) is { RetentionDays: 30, Items.Count: 0 }, "a shorter period applies at once to stored reports");
        var refused = false;
        try { await Fresh(r => r.HistoryAsync(Manager, default), new() { ["Orbit:Reports:History:RetentionDays"] = "0" }); } catch (Microsoft.Extensions.Options.OptionsValidationException) { refused = true; }
        Verify.That(refused, "a retention of 0 days is refused as a mistake in the settings");
        await Sql("DELETE FROM ai.SmartReports");
        for (var i = 1; i <= 3; i++) await Fresh(r => r.CreateAsync(Manager, new SmartReportRequest { Text = $"Show the {i + 1} most engaged students of the academic year" }, _ => Task.CompletedTask, default), new() { ["Orbit:Reports:History:MaxPerPerson"] = "2" });
        Same("no more than the allowed number for each person, the newest ones", string.Join(" ", (await History()).Items.Select(i => i.Request.Split(' ')[2])), "4 3");

        // ---- When the table cannot be written, and when it does not exist
        await Sql("ALTER TABLE ai.SmartReports WITH NOCHECK ADD CONSTRAINT CK_Check_Refuses CHECK (1 = 0)");
        await using (var provider = AssistantServices(new ScriptedModel(false), more: new() { ["Orbit:Reports:Analysis:Enabled"] = "false" }))
        {
            var unsaved = await SmartAsync(provider, "Submission rate by section");
            var list = await Run(provider, s => s.GetRequiredService<SmartReports>().HistoryAsync(Manager, default));
            Verify.That(unsaved.Event.Report is { } shown && list.Items.Any(i => i.Id == shown.Id && i.Temporary) && list.Items.Count(i => i.Temporary) == 1, "a report that could not be saved is shown and marked as temporary");
        }
        await Sql("ALTER TABLE ai.SmartReports DROP CONSTRAINT CK_Check_Refuses");
        await SmartSqlFilesAsync(Db);
    }

    /// <summary>Which names were found, to understand a failure.</summary>
    private static string Found(string text, IEnumerable<string> names) => string.Concat(names.Where(text.Contains).Take(3).Select(name => $" | {name}: ...{text.Substring(Math.Max(0, text.IndexOf(name, StringComparison.Ordinal) - 40), 60)}..."));

    /// <summary>Runs the prepared SQL files themselves on the throw-away test database: back, forward, and forward once more.</summary>
    private static async Task SmartSqlFilesAsync(Func<Func<OrbitIdentityContext, Task<int>>, Task<int>> db)
    {
        Verify.Section("AI Reports: the prepared SQL files");
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "ORBIT.sln"))) folder = folder.Parent;
        string File_(string name) => File.ReadAllText(Path.Combine(folder!.FullName, "docs", "migrations", name)).TrimStart('\uFEFF').Replace("\r", "").Replace("\nGO\n", "\n");
        async Task<List<string>> Everything()
        {
            var names = new List<string>();
            await db(async d => { names = await d.Database.SqlQueryRaw<string>("SELECT CONCAT(SCHEMA_NAME(schema_id), '.', name, ' ', type COLLATE DATABASE_DEFAULT) COLLATE DATABASE_DEFAULT AS [Value] FROM sys.objects WHERE is_ms_shipped = 0").ToListAsync(); return 0; });
            return [.. names.Order()];
        }
        var with = await Everything();
        await db(d => d.Database.ExecuteSqlRawAsync(File_("SmartReports.rollback.sql").Replace("{", "{{").Replace("}", "}}")));
        var without = await Everything();
        var gone = with.Except(without).ToList();
        Verify.That(!without.Except(with).Any() && gone.All(name => name.Contains("SmartReports")) && gone.Any(name => name.StartsWith("ai.SmartReports U")), $"the rollback removes only ai.SmartReports with its keys and checks ({gone.Count} objects)");
        for (var i = 0; i < 2; i++) await db(d => d.Database.ExecuteSqlRawAsync(File_("SmartReports.sql").Replace("{", "{{").Replace("}", "}}")));
        Verify.That((await Everything()).SequenceEqual(with), "the script brings back exactly the same, and running it twice changes nothing");
        var pending = 1;
        await db(async d => { pending = (await d.Database.GetPendingMigrationsAsync()).Count(); return 0; });
        Verify.That(pending == 0, "afterwards EF Core sees every migration as applied");
    }

    /// <summary>Before anything else, because the application remembers that the table exists.</summary>
    private static async Task SmartWithoutTableAsync(TestWorld world)
    {
        Verify.Section("AI Reports: before the migration is applied");
        Task Sql(string sql) => Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Database.ExecuteSqlRawAsync(sql));
        await Sql("EXEC sp_rename 'ai.SmartReports', 'SmartReportsAway'");
        try
        {
            await using var provider = AssistantServices(new ScriptedModel(false), more: new() { ["Orbit:Reports:Analysis:Enabled"] = "false" });
            var (made, _) = await SmartAsync(provider, "Submission rate by section");
            var (page, opened, cleaned, deleted) = await Run(provider, async s =>
            {
                var reports = s.GetRequiredService<SmartReports>();
                var list = await reports.HistoryAsync(Manager, default);
                return (list, await reports.FindAsync(Manager, made.Report!.Id, default), await s.GetRequiredService<SmartReportHistory>().CleanAsync(default), await reports.RemoveAsync(Manager, made.Report.Id, default));
            });
            Verify.That(page is { Permanent: false, Items: [{ Temporary: true }] } && opened is not null && cleaned == 0 && deleted, "without the table everything works as before: kept in memory, and the page can say so");
        }
        finally { await Sql("EXEC sp_rename 'ai.SmartReportsAway', 'SmartReports'"); }
    }
}
