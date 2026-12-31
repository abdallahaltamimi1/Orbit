using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Contracts;
using Orbit.Web.Ai;
using Orbit.Web.Data;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis;
using static TeacherStudioChecks;

/// <summary>
/// The report assistant with the real hosted model, once: does it use native tools, are the reports run, does its text pass the checks. Invented school only.
///   --hosted-report folder --rehearse   scripted answers in the provider's own form, no network
///   --hosted-report folder --send       the hosted model, never more than five requests, once per folder
/// </summary>
internal static partial class ReportFigureChecks
{
    private const int HostedLimit = 5;

    public static async Task<int> HostedAsync(TestWorld world, string[] args)
    {
        var folder = Directory.CreateDirectory(args[Array.IndexOf(args, "--hosted-report") + 1]).FullName;
        var send = args.Contains("--send");
        if (File.Exists(Path.Combine(folder, "requests.log"))) { Console.WriteLine("This folder already holds a run. Nothing was sent."); return 3; }
        if (send && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ORBIT_NVIDIA_API_KEY"))) { Console.WriteLine("No key is set. Nothing was sent."); return 2; }
        await world.ResetAiTablesAsync();
        await SeedAsync(world);
        await Run(world.Services, async s =>   // the teacher role of the report checks
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            var role = await db.Roles.Where(r => r.NormalizedName == "TEACHER").Select(r => r.Id).FirstOrDefaultAsync();
            if (role == default) db.Roles.Add(new IdentityRole<Guid>("Teacher") { Id = role = Guid.NewGuid(), NormalizedName = "TEACHER" });
            if (!await db.UserRoles.AnyAsync(r => r.UserId == Users["T1"] && r.RoleId == role)) db.Add(new IdentityUserRole<Guid> { UserId = Users["T1"], RoleId = role });
            await db.SaveChangesAsync();
            return true;
        });

        const string Provider = "nvidia-super", Entry = "Orbit:Ai:Providers:Hosted:" + Provider;
        var settings = new ConfigurationBuilder().AddJsonFile(Path.Combine(HostedLessonEvaluation.Repository(), "Orbit.Web", "appsettings.Development.json")).Build().GetSection(Entry)
            .GetChildren().ToDictionary(x => $"{Entry}:{x.Key}", x => x.Value);
        settings[Entry + ":ToolCalling"] = "true";
        settings[Entry + ":MaxRetries"] = "0";
        settings["Orbit:Ai:Providers:HostedAllowed"] = "true";
        settings["Orbit:Ai:Providers:Routes:ReportAnalysis"] = Provider;
        settings["Orbit:Ai:Providers:HostedTestUserIds:0"] = Users["T1"].ToString();
        settings["Orbit:Reports:Analysis:Enabled"] = settings["Orbit:Reports:Analysis:SyntheticDataOnly"] = "true";
        using var network = new HostedLessonEvaluation.CountingNetwork(folder, HostedLimit, send ? null : Rehearsed);
        var charged = new CountingConfirmation();
        await using var provider = TestWorld.BuildServices(true, settings, s =>
        {
            s.AddOrbitReports(); s.AddIdentityCore<OrbitUser>().AddEntityFrameworkStores<OrbitIdentityContext>();
            Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy());
            Replace<Orbit.Web.Ai.Entitlement.IAiUsageConfirmation>(s, charged);
            if (!send) Replace<IConfiguration>(s, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>(settings) { ["Orbit:Ai:Enabled"] = "true", ["ORBIT_NVIDIA_API_KEY"] = "offline" }).Build());
            s.AddHttpClient("orbit-ai-hosted-" + Provider).AddHttpMessageHandler(() => new HostedLessonEvaluation.NetworkStep(network));
        });

        var answers = new List<object>();
        foreach (var (question, language) in new[] { ("Compare the submission rate of Grade 9 A and Grade 9 B.", "en"), ("ما نسبة تسليم الطالبة Basma Nabil؟", "ar") })
        {
            if (HostedLimit - network.Requests.Count < 2) { Console.WriteLine($"Not asked, too few requests are left: {question}"); break; }
            var before = network.Requests.Count;
            var (code, view) = await AskAsync(provider, "T1", "Teacher", new() { Question = question, Page = "teacher-reports" }, language);
            Verify.That(code == 200 && view is { WrittenByAi: true }, $"{(send ? "hosted" : "rehearsed")}: an answer that passed every check, in {network.Requests.Count - before} requests: {question}");
            answers.Add(new { question, language, requests = network.Requests.Count - before, view });
        }
        // What really left: the recorded request bodies.
        var sent = Directory.GetFiles(folder, "*-request.json").Order().Select(File.ReadAllText).ToList();
        var secrets = Users.Values.Select(id => id.ToString()).Concat(["Basma", "Nabil", "Cyrine", "Faris", "Ahmad", "Dana Karam", "Figures School", "@"]);
        var leaked = secrets.Where(x => sent.Any(body => Regex.Unescape(body).Contains(x, StringComparison.OrdinalIgnoreCase))).ToList();
        Verify.That(sent.Count > 0 && leaked.Count == 0, "no name, account id or address is in any request" + (leaked.Count > 0 ? ": " + string.Join(", ", leaked) : ""));
        Verify.That(sent.All(body => JsonNode.Parse(body) is { } json && json["tools"] is JsonArray && json["tool_choice"]?.ToString() == "required"), "every request offered native tools");
        Verify.That(network.Requests.Count <= HostedLimit, $"{network.Requests.Count} of at most {HostedLimit} requests were used");
        var readable = new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        await File.WriteAllTextAsync(Path.Combine(folder, "answers.json"), JsonSerializer.Serialize(answers, readable));
        await File.WriteAllTextAsync(Path.Combine(folder, "requests.json"), JsonSerializer.Serialize(network.Requests, readable));
        foreach (var call in network.Requests) Console.WriteLine($"  request {call.Number}: HTTP {call.Status}, {call.Seconds} s, {call.PromptTokens}/{call.OutputTokens} tokens, {call.Finish} {call.Error}");
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed. Confirmed uses: {charged.Count}");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }

    /// <summary>Written by hand: the replies of a model that does it right, to prove the whole path before a real request is spent.</summary>
    private static string Rehearsed(JsonNode body)
    {
        var messages = body["messages"]!.AsArray();
        var (question, last) = (messages[1]!["content"]!.ToString(), messages[^1]!);
        var one = question.Contains("[STUDENT_A]", StringComparison.Ordinal);
        string tool, arguments;
        if (last["role"]!.ToString() != "tool")
            (tool, arguments) = one ? ("run_report", "{\"report\":\"student\",\"filters\":{\"student\":\"[STUDENT_A]\"}}")
                : ("compare", "{\"report\":\"my-classes\",\"first\":{\"section\":\"Grade 9 A\"},\"second\":{\"section\":\"Grade 9 B\"}}");
        else
        {
            var ids = Regex.Matches(last["content"]!.ToString(), @"(?m)^(E\d+) \| (?:Submission rate|نسبة التسليم)").Select(m => m.Groups[1].Value).ToList();
            (tool, arguments) = ("answer", one ? Answered(Say($"نسبة تسليم [STUDENT_A] هي {{{{{ids[0]}}}}}.", $"\"{ids[0]}\"")) : Answered(Say($"{{{{{ids[0]}.name}}}} is higher than {{{{{ids[1]}.name}}}}: {{{{{ids[0]}}}}} and {{{{{ids[1]}}}}}.", $"\"{ids[0]}\"", Than(ids[0], "higher", ids[1]))));
        }
        return new JsonObject
        {
            ["model"] = "offline", ["choices"] = new JsonArray(new JsonObject
            {
                ["message"] = new JsonObject { ["content"] = null, ["tool_calls"] = new JsonArray(new JsonObject { ["id"] = "c" + messages.Count, ["type"] = "function", ["function"] = new JsonObject { ["name"] = tool, ["arguments"] = arguments } }) },
                ["finish_reason"] = "tool_calls"
            }), ["usage"] = new JsonObject { ["prompt_tokens"] = 1, ["completion_tokens"] = 1 }
        }.ToJsonString();
    }
}
