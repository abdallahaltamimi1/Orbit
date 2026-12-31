using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Actions;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>
/// Does the real model understand what a person wants to HAPPEN? <c>--assistant-roles-live "new folder" --intents --part 5 --send</c>, by hand only, after the owner approved the requests.
/// The four roles, Jordanian and formal Arabic and English, a correction, a negation and a need without a verb. Without --send prepared replies are used and nothing leaves this computer.
/// </summary>
internal static partial class ReportFigureChecks
{
    private const int IntentRequests = 12;   // for the whole run; the network refuses the thirteenth

    /// <param name="Before">A message sent first in the same conversation. It is one that ORBIT answers by its rules alone, so no reply of a model is ever invented for it.</param>
    /// <param name="Card">An action whose card is open before the message.</param>
    /// <param name="Replies">What a model that understands would answer; used without --send.</param>
    private sealed record IntentCase(string Who, string Text, string Expected, Func<ChatReply, bool> Fits, string[] Replies, string? Before = null, string? Card = null);

    private static string Wish(string operation, string intent, string values = "") => $"{{\"operation\":\"{operation}\",\"intent\":\"{intent}\",\"values\":[{values}],\"also\":[]}}";
    private static string Act(string relation, string action) => $"{{\"relation\":\"{relation}\",\"steps\":[{{\"action\":\"{action}\",\"values\":[]}}]}}";
    private static bool HasCard(ChatReply r, string title) => r.Card is { } card && card.Title == title;   // the card shows no action id

    private static readonly IntentCase[] IntentCases =
    [
        new("T", "اضف قنوات تعليميه", "a card for a new channel, never the list", r => HasCard(r, "إنشاء قناة لشُعبي"), [Act("new", "teacher.channel")]),
        new("T", "لا، قصدي أضيف وحدة جديدة", "a correction: a card for a new channel, without a name", r => HasCard(r, "إنشاء قناة لشُعبي") && r.Card!.Fields.Where(f => f.Name == "name").All(f => f.Shown.Length == 0), [Wish("create", "change"), Act("new", "teacher.channel")], Before: "وديني عالقنوات"),
        new("T", "لا بدي قناة عامة", "a correction of the open card, not a cancellation", r => HasCard(r, "إنشاء قناة عامة") && r.Card!.Fields.Where(f => f.Name == "name").All(f => f.Shown.Length == 0), [Act("new", "teacher.public_channel")], Card: "teacher.channel"),
        new("T", "محتاج مكان أنزل فيه دروس لطلاب التاسع", "a need without a verb: the choice between a lesson and a channel", r => (r.Choices ?? []).Select(c => c.Id).ToHashSet().IsSupersetOf(["teacher.lesson", "teacher.channel"]), [Wish("create", "change"), Act("new", "teacher.channel")]),
        new("M", "خذني عالمكان اللي بنوزع فيه المعلمين", "opens or offers teacher distribution", r => r.Links.Any(l => l.Href.EndsWith("/teachers", StringComparison.Ordinal) || l.Href.EndsWith("/academic-years", StringComparison.Ordinal)), [Wish("navigate", "open:Nav.TeacherDistribution")]),
        new("M", "كيف يمكنني توزيع المعلمين على الشعب؟", "formal Arabic: the steps, no card", r => r.Card is null && r.Text.Contains("1."), [Wish("explain", "how:distribute-teachers")]),
        new("M", "قديش عدد المعلمين عنا", "a count from the records", r => r.Records is { Rows.Count: 3 }, [Wish("count", "school.teachers")]),
        new("S", "شو ضايل علي واجبات", "the own open assignments: exactly Fractions", r => r.Records is { Rows: [var only] } && only.Contains("Fractions"), [Wish("list", "student.assignments", "{\"name\":\"status\",\"value\":\"pending\"}")]),
        new("S", "ما بدي أحذف إشي، بس ورجيني قنواتي", "a negation: the channels are shown, nothing is refused", r => r.Card is null && r.Links.Any(l => l.Href == "/channel-workspace") && !r.Text.StartsWith("هذا التغيير", StringComparison.Ordinal), [Wish("list", "channels")]),
        new("A", "Which schools are still waiting for approval?", "English: a list, no change", r => r.Card is null && !r.Text.StartsWith("This change", StringComparison.Ordinal) && r.Status == ChatStatus.Answered, [Wish("list", "platform.schools", "{\"name\":\"status\",\"value\":\"pending\"}")])
    ];

    private static async Task<int> IntentsLiveAsync(ServiceProvider provider, Queue<string> prepared, Action<string> choose, Func<IReadOnlyList<HostedLessonEvaluation.HttpCall>> calls, string folder, Action<string> note)
    {
        var right = 0;
        var results = new JsonArray();
        foreach (var one in IntentCases)
        {
            var (user, role) = Person(one.Who);
            string? conversation = null;
            Task<ChatReply?> With(Func<AiChatService, AiPrincipal, Task<ChatReply?>> work) => AsAsync(provider, user, role, "ar", (s, person) => work(s.GetRequiredService<AiChatService>(), person));
            choose("setup");
            if (one.Before is { } before) conversation = (await With(async (chat, person) => await chat.SendAsync(person, null, before, default)))!.ConversationId;
            if (one.Card is { } action) conversation = (await With((chat, person) => chat.OpenActionAsync(person, null, action, null, default)))!.ConversationId;
            prepared.Clear();
            foreach (var reply in one.Replies) prepared.Enqueue(reply);
            choose("live");
            var (used, watch) = (calls().Count, Stopwatch.StartNew());
            var answer = (await With(async (chat, person) => await chat.SendAsync(person, conversation, one.Text, default)))!;
            var seconds = Math.Round(watch.Elapsed.TotalSeconds, 1);
            var fits = one.Fits(answer);
            if (fits) right++;
            var requests = new JsonArray(calls().Skip(used).Select(call => (JsonNode)Recorded(folder, call)).ToArray());
            results.Add(new JsonObject
            {
                ["role"] = role, ["message"] = one.Text, ["expected"] = one.Expected, ["pass"] = fits, ["seconds"] = seconds, ["requests"] = requests,
                ["status"] = answer.Status.ToString(), ["kind"] = answer.Kind, ["response"] = answer.Text, ["card"] = answer.Card?.Title, ["cardState"] = answer.Card?.State, ["opens"] = answer.OpenPage,
                ["links"] = new JsonArray(answer.Links.Select(l => (JsonNode)$"{l.Label} -> {l.Href}").ToArray()), ["records"] = answer.Records?.Title
            });
            File.WriteAllText(Path.Combine(folder, "results.json"), results.ToJsonString(Readable));   // after each message, so that a stopped run keeps what it has
            note($"{(fits ? "PASS" : "FAIL")} {role}: {one.Text}\n   expected: {one.Expected}; {requests.Count} request(s), {seconds} s\n   {Line(answer)}{(answer.Card is { } card ? " card: " + card.Title : "")}{(answer.OpenPage ? " opens" : "")}");
        }
        note($"{right} of {IntentCases.Length} understood");
        return IntentCases.Length - right;
    }

    /// <summary>One request as it left and what came back, unchanged. Time and tokens are those of the network and of the service.</summary>
    private static JsonObject Recorded(string folder, HostedLessonEvaluation.HttpCall call)
    {
        var body = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, $"{call.Number:00}-request.json")))!;
        var file = Path.Combine(folder, $"{call.Number:00}-response.json");
        string? said = null;
        try { said = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file))?["choices"]?[0]?["message"]?["content"]?.ToString() : null; } catch (JsonException) { }
        return new()
        {
            ["number"] = call.Number, ["reader"] = body["response_format"]?["json_schema"]?["name"]?.ToString(), ["model"] = body["model"]?.ToString(), ["sent"] = HostedLessonEvaluation.Last(body),
            ["reply"] = said, ["httpStatus"] = call.Status, ["seconds"] = call.Seconds, ["promptTokens"] = call.PromptTokens, ["outputTokens"] = call.OutputTokens, ["finish"] = call.Finish, ["error"] = call.Error
        };
    }

    /// <summary>Every name, address, title and id of the invented school that is written in a request. The values are read from the test database, so none is forgotten.</summary>
    private static async Task<List<string>> PrivateValuesInAsync(ServiceProvider provider, string sent) => await Run(provider, async s =>
    {
        var db = s.GetRequiredService<OrbitIdentityContext>();
        var values = new List<string?>();
        values.AddRange(await db.Users.Select(u => u.Email).ToListAsync());
        values.AddRange(await db.Users.Select(u => u.UserName).ToListAsync());
        values.AddRange(await db.Users.Select(u => u.DisplayName).ToListAsync());
        values.AddRange((await db.Users.Select(u => u.Id).ToListAsync()).Select(id => id.ToString()));
        values.AddRange(await db.Set<StudentRecord>().Select(x => x.FullName).ToListAsync());
        values.AddRange((await db.Set<School>().Select(x => x.Id).ToListAsync()).Select(id => id.ToString()));
        values.AddRange(await db.Set<School>().Select(x => x.Name).ToListAsync());
        values.AddRange(await db.Set<EducationalChannel>().Select(x => x.NameEn).ToListAsync());
        values.AddRange(await db.Set<EducationalChannel>().Select(x => x.NameAr).ToListAsync());
        values.AddRange(await db.Set<EducationalAssignment>().Select(x => x.Title).ToListAsync());
        var checkedValues = values.OfType<string>().Where(v => v.Trim().Length > 2).Distinct().ToList();
        Console.WriteLine($"checked against {checkedValues.Count} private values");
        return checkedValues.Where(v => sent.Contains(v, StringComparison.OrdinalIgnoreCase)).ToList();
    });
}
