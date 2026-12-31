using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Contracts;
using Orbit.Web.Ai;
using Orbit.Web.Data;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis.Smart;
using static TeacherStudioChecks;

/// <summary>
/// AI Reports with the real hosted model: does its text pass the checks, and does every number in it come from the server. Invented school only.
///   --smart-live folder          a rehearsal with replies written by hand, no network
///   --smart-live folder --send   the hosted model, never more than twelve requests, once per folder
/// </summary>
internal static partial class ReportFigureChecks
{
    private const int SmartLiveLimit = 12;

    public static async Task<int> SmartLiveAsync(TestWorld world, string[] args)
    {
        var folder = Directory.CreateDirectory(args[Array.IndexOf(args, "--smart-live") + 1]).FullName;
        var send = args.Contains("--send");
        if (File.Exists(Path.Combine(folder, "requests.log"))) { Console.WriteLine("This folder already holds a run. Nothing was sent."); return 3; }
        if (send && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ORBIT_NVIDIA_API_KEY"))) { Console.WriteLine("No key is set. Nothing was sent."); return 2; }
        await world.ResetAiTablesAsync();
        await SeedAsync(world);
        await TeacherDataAsync(world);
        Users["admin"] = world.PlatformAdmin;

        const string Provider = "nvidia-super", Entry = "Orbit:Ai:Providers:Hosted:" + Provider;
        var settings = new ConfigurationBuilder().AddJsonFile(Path.Combine(HostedLessonEvaluation.Repository(), "Orbit.Web", "appsettings.Development.json")).Build().GetSection(Entry)
            .GetChildren().ToDictionary(x => $"{Entry}:{x.Key}", x => x.Value);
        settings[Entry + ":MaxRetries"] = "0";
        settings["Orbit:Ai:Providers:HostedAllowed"] = "true";
        settings["Orbit:Ai:Providers:Routes:ReportAnalysis"] = Provider;
        var approved = new[] { Manager, TeacherOf("T1"), PlatformAdmin };
        for (var i = 0; i < approved.Length; i++) settings[$"Orbit:Ai:Providers:HostedTestUserIds:{i}"] = approved[i].UserId;
        settings["Orbit:Reports:Analysis:Enabled"] = settings["Orbit:Reports:Analysis:SyntheticDataOnly"] = "true";
        using var network = new HostedLessonEvaluation.CountingNetwork(folder, SmartLiveLimit, send ? null : SmartRehearsed);
        var charged = new CountingConfirmation();
        await using var provider = TestWorld.BuildServices(true, settings, s =>
        {
            s.AddOrbitReports(); s.AddIdentityCore<OrbitUser>().AddEntityFrameworkStores<OrbitIdentityContext>();
            Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy());
            Replace<Orbit.Web.Ai.Entitlement.IAiUsageConfirmation>(s, charged);
            if (!send) Replace<IConfiguration>(s, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>(settings) { ["Orbit:Ai:Enabled"] = "true", ["ORBIT_NVIDIA_API_KEY"] = "offline" }).Build());
            s.AddHttpClient("orbit-ai-hosted-" + Provider).AddHttpMessageHandler(() => new HostedLessonEvaluation.NetworkStep(network));
        });

        var readable = new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        foreach (var (who, audience, text) in new[]
                 {
                     (Manager, ReportAudience.School, "Are the ninth graders falling behind in homework?"),
                     (TeacherOf("T1"), ReportAudience.Teacher, "كيف وضع تسليم الواجبات في شعبي؟"),
                     (PlatformAdmin, ReportAudience.Admin, "How are subscriptions and user accounts doing this month?")
                 })
        {
            // One report needs at most four requests: the plan and the text, each corrected once.
            if (SmartLiveLimit - network.Requests.Count < 4) { Console.WriteLine($"Not asked, too few requests are left: {text}"); break; }
            var before = network.Requests.Count;
            var made = await RoleAsync(provider, who, audience, text);
            var last = made.Report;
            var language = last?.Arabic == true ? "ar" : "en";
            Verify.That(last is { Planned: true }, $"{audience}: planned by the model: {string.Join(" + ", last?.Tables.Select(t => $"{t.Title} [{t.Measure ?? t.Id}]") ?? [])} | {string.Join("; ", last?.Filters.Select(x => $"{x.Label}={x.Value}") ?? [])} | {last?.Period}");
            Verify.That(last is { Narrative.Writing: SmartWriting.Written }, $"{(send ? "hosted" : "rehearsed")} ({language}): a text that passed every check, in {network.Requests.Count - before} requests: {text} [{made.Kind} {last?.Narrative.Writing} {made.Message}]");
            if (last is null) continue;
            if (last.Narrative.Writing != SmartWriting.Written) continue;   // the text by fixed rules is not the model's
            var spoken = new[] { last.Narrative.Summary }.Concat(new[] { last.Narrative.Findings, last.Narrative.Patterns, last.Narrative.Attention, last.Narrative.Recommendations }.SelectMany(x => x).Select(x => x.Text)).ToList();
            foreach (var line in spoken) Console.WriteLine("    " + line);
            var known = Numbers(JsonSerializer.Serialize(new { last.Facts, last.Tables, last.Period, last.Filters }, readable)).ToHashSet();
            var strange = spoken.SelectMany(Numbers).Where(n => !known.Contains(n)).Distinct().ToList();
            Verify.That(strange.Count == 0, "every number of the text is a figure of the server" + (strange.Count > 0 ? ": " + string.Join(", ", strange) : ""));
        }
        var sent = Directory.GetFiles(folder, "*-request.json").Order().Select(File.ReadAllText).ToList();
        var secrets = Users.Values.Select(id => id.ToString()).Concat(["Basma", "Nabil", "Cyrine", "Faris", "Ahmad", "Dana Karam", "Figures School", "@"]);
        var leaked = secrets.Where(x => sent.Any(body => Regex.Unescape(body).Contains(x, StringComparison.OrdinalIgnoreCase))).ToList();
        Verify.That(sent.Count > 0 && leaked.Count == 0, "no name, account id or address is in any request" + (leaked.Count > 0 ? ": " + string.Join(", ", leaked) : ""));
        Verify.That(network.Requests.Count <= SmartLiveLimit, $"{network.Requests.Count} of at most {SmartLiveLimit} requests were used");
        foreach (var call in network.Requests) Console.WriteLine($"  request {call.Number}: HTTP {call.Status}, {call.Seconds} s, {call.PromptTokens}/{call.OutputTokens} tokens, {call.Finish} {call.Error}");
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed. Confirmed uses: {charged.Count}");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }

    private static IEnumerable<string> Numbers(string text) => Regex.Matches(text, @"\d+(?:\.\d+)?").Select(m => m.Value);

    /// <summary>A reply written by hand, to prove the whole path before a real request is spent.</summary>
    private static string SmartRehearsed(JsonNode body)
    {
        var one = "{\"text\":\"The figure is {{E1}}.\",\"evidence\":[\"E1\"]}";
        // The first request of a report reads what was asked, the second one writes the text.
        var content = body.ToJsonString() is var sent && sent.Contains("report_topic") ? sent.Contains("the admin of a school platform") ? Plan(more: "\"reports\":[\"accounts\"]") : Plan(Rows("Section", "SubmissionRate"))
            : $"{{\"summary\":{one},\"findings\":[{one}],\"patterns\":[],\"attention\":[],\"recommendations\":[{one}]}}";
        return new JsonObject
        {
            ["model"] = "offline", ["choices"] = new JsonArray(new JsonObject
            {
                ["message"] = new JsonObject { ["content"] = content }, ["finish_reason"] = "stop"
            }), ["usage"] = new JsonObject { ["prompt_tokens"] = 1, ["completion_tokens"] = 1 }
        }.ToJsonString();
    }
}
