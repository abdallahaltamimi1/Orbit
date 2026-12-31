using Orbit.Web.Ai;
using Orbit.Ai.Contracts;
using System.Diagnostics;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Web.Ai.Chat;
using Orbit.Ai.Security;
using Orbit.Web.Commercial.Payments.PayPal;
using Orbit.Web.Data;
using Orbit.Web.Reports;
using static TeacherStudioChecks;

/// <summary>
/// The chat of all four roles with the real hosted model: <c>--assistant-roles-live "new folder" --part 5 --send</c>. Run by hand only, after the owner approved the requests.
/// Everything is the invented school of these checks. Without --send the same run uses prepared replies and nothing leaves this computer.
/// </summary>
internal static partial class ReportFigureChecks
{
    private const int RequestsForEachRole = 2;   // so four roles can never send more than eight

    /// <summary>
    /// The retest of the four questions that failed on 2026-12-29 (--retest): one request each. The teacher's first question is answered by a prepared reply, so only the follow-up is sent.
    /// A fifth request is possible only for a question that ended without a reply.
    /// </summary>
    private static async Task RetestAsync(ServiceProvider provider, bool send, Queue<string> prepared, Action<string> choose, Func<string, HostedLessonEvaluation.CountingNetwork> network, Action<string> note)
    {
        var spare = true;
        foreach (var (who, first, text, reply) in new (string, (string Text, string Reply)?, string, string)[]
        {
            ("T", ("مين من طلابي غاب أكثر من مرة؟", Pick("teacher.attendance", ("where", "absent > 1"))), "طيب وكيف تسليمهم للواجبات؟", Pick("teacher.student_engagement", ("among", "previous"))),
            ("M", null, "قارنلي بين الشعب بنسبة تسليم الواجبات، مين الأفضل ومين الأضعف؟", Pick("reports")),
            ("M", null, "كم متقدم انقبل وكم واحد انرفض على وظايفنا؟", Pick("school.applicants", ("group", "status"))),
            ("A", null, "كم حساب موقوف عنا؟", Pick("platform.accounts", ("status", "suspended")))
        })
        {
            var (user, role) = Person(who);
            for (var attempt = 0; attempt < 2; attempt++)
            {
                string? conversation = null;
                Task<ChatReply> Say(string words) => AsAsync(provider, user, role, "en", (s, person) => s.GetRequiredService<AiChatService>().SendAsync(person, conversation, words, default));
                if (first is { } start)
                {
                    choose("prepared");
                    prepared.Enqueue(start.Reply);
                    conversation = (await Say(start.Text)).ConversationId;
                }
                var name = $"{role}-{text.Split(' ')[1]}-{attempt + 1}";
                choose(name);
                if (!send) prepared.Enqueue(reply);
                var watch = Stopwatch.StartNew();
                var answer = await Say(text);
                note($"== {role}: {text}\n   {watch.Elapsed.TotalSeconds:0.0} s, {network(name).Requests.Count} request(s), {network(name).RefusedByLimit} stopped by the limit\n   {Line(answer)}");
                var timedOut = network(name).Requests is [{ Status: 0 }];
                if (!timedOut || !spare) break;
                spare = false;
            }
        }
    }

    public static async Task<int> AssistantRolesLiveAsync(TestWorld world, string[] args)
    {
        var send = args.Contains("--send");
        var folder = Directory.CreateDirectory(args[Array.IndexOf(args, "--assistant-roles-live") + 1]).FullName;
        if (Directory.EnumerateFileSystemEntries(folder).Any()) { Console.WriteLine("This folder already holds a run. Nothing was sent."); return 3; }
        var web = Path.Combine(HostedLessonEvaluation.Repository(), "Orbit.Web");
        var keyFile = new ConfigurationBuilder().AddJsonFile(Path.Combine(web, "Properties", "launchSettings.json")).Build()["profiles:https:environmentVariables:Orbit__Ai__HostedTrial__KeyFile"];
        var key = send ? PayPalCredentialFile.ReadSecret(keyFile ?? "") : "offline";
        if (key is null) { Console.WriteLine("No usable key. Nothing was sent."); return 2; }

        Console.OutputEncoding = Encoding.UTF8;
        await world.ResetAiTablesAsync();
        await SeedAsync(world);
        await using var built = TestWorld.BuildServices(true, VisualStudioSettings(), s => { s.AddOrbitReports(); s.AddIdentityCore<OrbitUser>().AddEntityFrameworkStores<OrbitIdentityContext>(); });
        services = built;
        await TeacherDataAsync(world);
        await ExamsAsync(world);
        await CoverageSeedAsync(world);

        // The settings of the site for its hosted model, with the reports analysis on as in ORBIT's development database.
        var settings = HostedSettings();
        settings["Orbit:Ai:Assistant:Provider"] = "nvidia-super";
        settings["Orbit:Ai:Assistant:Timeout"] = "00:00:10";
        settings["ORBIT_NVIDIA_API_KEY"] = key;
        settings["Orbit:Reports:Analysis:AllReportAccounts"] = "true";   // as the approvals file sets it for ORBIT_Development
        var prepared = new Queue<string>();
        var networks = Four.ToDictionary(x => x.Role, x => new HostedLessonEvaluation.CountingNetwork(Directory.CreateDirectory(Path.Combine(folder, x.Role)).FullName, RequestsForEachRole,
            send ? null : _ => System.Text.Json.JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = prepared.Dequeue() }, finish_reason = "stop" } } })));
        var current = "";
        var local = new ScriptedModel(true) { Throw = new AiProviderException(AiErrorKind.Unavailable, "local", "no local model in this run") };
        await using var provider = TestWorld.BuildServices(true, settings, s =>
        {
            s.AddOrbitReports(); s.AddIdentityCore<OrbitUser>().AddEntityFrameworkStores<OrbitIdentityContext>();
            // The routes of the site: reports go to the hosted model, everything else to the local one, which only fails here. The last registration wins.
            s.AddSingleton<IChatModelProvider>(p => new Orbit.Ai.Providers.RoutingChatProvider(local, new Dictionary<string, IChatModelProvider> { ["ReportAnalysis"] = p.GetRequiredKeyedService<IChatModelProvider>("nvidia-super") }));
            Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy());
            Replace<Orbit.Web.Ai.Entitlement.IAiUsageConfirmation>(s, new CountingConfirmation());
            s.AddHttpClient("orbit-ai-hosted-nvidia-super").AddHttpMessageHandler(() => new RoleNetwork(() => networks[current]));
        });

        var log = new StringBuilder();
        void Note(string line) { Console.WriteLine(line); log.AppendLine(line); File.WriteAllText(Path.Combine(folder, "answers.txt"), log.ToString()); }
        if (args.Contains("--retest"))
        {
            Func<System.Text.Json.Nodes.JsonNode, string> offline = _ => System.Text.Json.JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = prepared.Dequeue() }, finish_reason = "stop" } } });
            networks.Clear();
            await RetestAsync(provider, send, prepared, name =>
            {
                current = name;
                if (!networks.ContainsKey(name)) networks[name] = new(Directory.CreateDirectory(Path.Combine(folder, name)).FullName, name == "prepared" ? 5 : 1, send && name != "prepared" ? null : offline);
            }, name => networks[name], Note);
        }
        else if (args.Contains("--intents"))
        {
            Func<System.Text.Json.Nodes.JsonNode, string> offline = _ => System.Text.Json.JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = prepared.Dequeue() }, finish_reason = "stop" } } });
            networks.Clear();
            networks["setup"] = new(Directory.CreateDirectory(Path.Combine(folder, "setup")).FullName, 0, null);   // what comes before a tested message needs no model; if it did, nothing would be sent
            networks["live"] = new(Directory.CreateDirectory(Path.Combine(folder, "live")).FullName, IntentRequests, send ? null : offline);
            await IntentsLiveAsync(provider, prepared, name => current = name, () => networks["live"].Requests, Path.Combine(folder, "live"), Note);
            var (calls, held) = (networks["live"].Requests, await PrivateValuesInAsync(provider, string.Join("\n", Directory.GetFiles(Path.Combine(folder, "live"), "*-request.json").Select(f => System.Text.RegularExpressions.Regex.Unescape(File.ReadAllText(f))))));
            Note($"model: {settings["Orbit:Ai:Providers:Hosted:nvidia-super:Model"]}; retries allowed: {settings["Orbit:Ai:Providers:Hosted:nvidia-super:MaxRetries"]}; requests: {calls.Count} of at most {IntentRequests}; stopped by the limit: {networks["live"].RefusedByLimit}; wanted during the setup: {networks["setup"].RefusedByLimit}");
            Note($"tokens: {calls.Sum(c => c.PromptTokens ?? 0)} in, {calls.Sum(c => c.OutputTokens ?? 0)} out; private values found: {(held.Count == 0 ? "none" : string.Join(", ", held))}");
        }
        else foreach (var (who, questions) in new (string Who, (string Text, string[] Replies)[] Questions)[]
        {
            ("S", [("كم مرة غبت وشو علامتي بامتحان الفيزياء؟", [Both(("student.attendance", []), ("student.progress", [("subject", "الفيزياء")]))]), ("شو الواجبات اللي لسا ما سلمتها؟", [Pick("student.assignments", ("status", "pending"))])]),
            ("T", [("مين من طلابي غاب أكثر من مرة؟", [Pick("teacher.attendance", ("where", "absent > 1"))]), ("طيب وكيف تسليمهم للواجبات؟", [Pick("teacher.student_engagement", ("among", "previous"))])]),
            // An analysis needs both requests: one to sort the question, one to plan the report. The second question is asked only when a request is left.
            ("M", [("قارنلي بين الشعب بنسبة تسليم الواجبات، مين الأفضل ومين الأضعف؟", [Pick("reports"), Plan(more: "\"reports\":[\"class-engagement\"]")]), ("كم متقدم انقبل وكم واحد انرفض على وظايفنا؟", [Pick("school.applicants", ("group", "status"))])]),
            ("A", [("قارن بين المدارس بعدد الطلاب ونسبة تسليم الواجبات", [Pick("reports"), Plan(more: "\"reports\":[\"schools\"]")]), ("كم حساب موقوف عنا؟", [Pick("platform.accounts")])]),
        })
        {
            var (user, role) = Person(who);
            current = role;
            string? conversation = null;
            foreach (var (text, replies) in questions)
            {
                if (networks[role].Requests.Count >= RequestsForEachRole) { Note($"== {role}: not asked, both requests are used: {text}"); continue; }
                prepared.Clear();
                foreach (var reply in replies) prepared.Enqueue(reply);
                var (before, watch) = (networks[role].Requests.Count, Stopwatch.StartNew());
                var answer = await AsAsync(provider, user, role, "en", (s, person) => s.GetRequiredService<AiChatService>().SendAsync(person, conversation, text, default));
                conversation = answer.ConversationId;
                Note($"== {role}: {text}\n   {watch.Elapsed.TotalSeconds:0.0} s, {networks[role].Requests.Count - before} request(s), {networks[role].RefusedByLimit} stopped by the limit\n   {Line(answer)}");
            }
        }
        // What left this computer must not hold a name or a figure of the invented people.
        var sent = string.Join("\n", Directory.GetFiles(folder, "*-request.json", SearchOption.AllDirectories).Select(f => System.Text.RegularExpressions.Regex.Unescape(File.ReadAllText(f))));
        var leaked = new[] { "أحمد علي", "Basma", "Ahmad", "0790000000", "18 / 20", "Science trip", "a private remark" }.Where(sent.Contains).ToList();
        Note($"requests in total: {networks.Where(n => n.Key != "prepared").Sum(n => n.Value.Requests.Count)}; private values in them: {(leaked.Count == 0 ? "none" : string.Join(", ", leaked))}");
        foreach (var network in networks.Values) network.Dispose();
        return leaked.Count == 0 ? 0 : 1;
    }

    private sealed class RoleNetwork(Func<HostedLessonEvaluation.CountingNetwork> network) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => network().SendAsync(request, () => base.SendAsync(request, ct), ct);
    }
}
