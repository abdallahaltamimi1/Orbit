using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Ai.Text;

namespace Orbit.Ai.Harness;

/// <summary>
/// Manual evaluation of the hosted models configured under Orbit:Ai:Providers:Hosted (NVIDIA first). The owner starts it; ORBIT never does.
///   plan   shows every text that would be sent and makes no call
///   check  sends one short sentence to each model, to prove the key and the model name
///   run    sends the fixed invented cases and writes a page to read and score
///   ask    sends one invented question typed by the owner
///   lesson-json  shows, or with --send makes, one structured lesson request (<see cref="HostedLessonProbe"/>)
/// It uses ORBIT's own adapter with the same settings file as the web application, so what is measured is what would be used.
/// </summary>
public static class HostedEvaluation
{
    /// <summary>Hard limit of requests to one model in one run. A normal run needs about 12 to 30.</summary>
    private const int MaxRequestsPerModel = 40;

    private sealed record CaseResult(string Model, HostedCase Case, string Status, string Reason, string Answer, double Seconds, int Requests,
        int PromptTokens, int OutputTokens, int ReasoningChars);

    public static async Task<int> RunAsync(Cli cli)
    {
        var action = cli.Positional.FirstOrDefault() ?? "plan";
        if (action is not ("plan" or "check" or "run" or "ask" or "lesson-json")) { Console.WriteLine("Use: hosted-eval plan|check|run|ask|lesson-json --config <appsettings file> [--models a,b] [--out <folder>] [--text \"...\"]"); return 1; }
        var all = ReadProviders(cli.Get("config") ?? throw new ArgumentException("--config <appsettings file> is required."));
        var names = cli.Get("models")?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? [.. all.Keys];
        if (names.FirstOrDefault(name => !all.ContainsKey(name)) is { } unknown) { Console.WriteLine($"Unknown model entry '{unknown}'. Available: {string.Join(", ", all.Keys)}"); return 1; }

        if (action == "plan") return Plan(names, all);
        if (action == "lesson-json")
        {
            if (names.Count() != 1) { Console.WriteLine("Name one model with --models."); return 1; }
            using var provider = Services(names[0], all);
            return await HostedLessonProbe.RunAsync(cli, names[0], all[names[0]], provider, default);
        }
        foreach (var setting in names.Select(name => all[name].ApiKeySetting).Distinct())
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(setting))) { Console.WriteLine($"The key {setting} is not set. No request was made."); return 2; }

        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        var results = new List<CaseResult>();
        foreach (var name in names)
        {
            if (stop.IsCancellationRequested) break;
            Console.WriteLine($"\n== {name}: {all[name].Model}");
            using var services = Services(name, all);
            var model = services.GetRequiredService<CountingProvider>();
            if (action == "ask")
            {
                await AskAsync(model, cli.Get("text") ?? throw new ArgumentException("--text is required."), stop.Token);
                continue;
            }
            if (action == "check") { await AskAsync(model, "Reply with one short sentence in Arabic that says the connection works.", stop.Token); continue; }
            await SeedAsync(services, stop.Token);
            foreach (var item in HostedEvaluationCases.All)
            {
                var result = await RunCaseAsync(name, item, model, services, all[name].StructuredOutput, stop.Token);
                results.Add(result);
                Console.WriteLine($"{result.Status,-6} {item.Id} ({item.Language}) {result.Seconds,6:0.0} s  {result.Reason}");
                if (stop.IsCancellationRequested) break;
                // A wrong key, an unknown model or finished credits will not get better with the next case.
                if (result.Status == "ERROR" && result.Reason.StartsWith("Stopped", StringComparison.Ordinal)) break;
            }
        }
        if (action != "run") return 0;
        var folder = Directory.CreateDirectory(cli.Get("out") ?? Path.Combine(Path.GetTempPath(), "orbit-hosted-eval")).FullName;
        var file = Path.Combine(folder, $"evaluation-{DateTime.Now:yyyyMMdd-HHmmss}");
        File.WriteAllText(file + ".html", Page(results, all), new UTF8Encoding(true));
        File.WriteAllText(file + ".json", JsonSerializer.Serialize(results.Select(r => new { r.Model, r.Case.Id, r.Case.Language, r.Status, r.Reason, r.Answer, r.Seconds, r.Requests, r.PromptTokens, r.OutputTokens, r.ReasoningChars }),
            new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), new UTF8Encoding(true));
        Console.WriteLine($"\nResults to read and score: {file}.html");
        return 0;
    }

    private static Dictionary<string, HostedProviderOptions> ReadProviders(string path)
    {
        var hosted = JsonNode.Parse(File.ReadAllText(path))?["Orbit"]?["Ai"]?["Providers"]?["Hosted"]
            ?? throw new InvalidOperationException("The settings file has no Orbit:Ai:Providers:Hosted entries.");
        return hosted.Deserialize<Dictionary<string, HostedProviderOptions>>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    private static int Plan(IReadOnlyList<string> names, Dictionary<string, HostedProviderOptions> all)
    {
        Console.WriteLine("PLAN ONLY: no request is made.\n");
        foreach (var name in names) Console.WriteLine($"{name}: {all[name].Model} at {all[name].BaseUrl} (JSON schema: {(all[name].StructuredOutput ? "yes" : "no, plain text")})");
        Console.WriteLine($"\nCases per model: {HostedEvaluationCases.All.Count}. Hard limit: {MaxRequestsPerModel} requests per model.");
        Console.WriteLine("\nInvented source texts:\n" + HostedEvaluationCases.ArabicSource + "\n\n" + HostedEvaluationCases.EnglishSource + "\n");
        foreach (var item in HostedEvaluationCases.All) Console.WriteLine($"[{item.Id}] {item.Title} ({item.Language})\n{item.Input}\n");
        return 0;
    }

    /// <summary>ORBIT's real engine with an in-memory store that holds only the two invented texts, and the chosen hosted model.</summary>
    private static ServiceProvider Services(string name, Dictionary<string, HostedProviderOptions> all)
    {
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Error).AddSimpleConsole());
        services.AddOrbitAi(o =>
        {
            o.Ollama.EmbeddingModel = "";   // word search only: the local model is not needed
            o.Providers.Hosted = all;
            // Approved here only, because this process can reach nothing but the invented texts.
            o.Providers.HostedTextbookTransmissionApproved = o.Providers.HostedUserTextApproved = true;
        }, storePath: ":memory:", requireAuthorizedSources: false);
        services.AddSingleton(sp => new CountingProvider(sp.GetRequiredKeyedService<IChatModelProvider>(name), MaxRequestsPerModel));
        services.AddSingleton<IChatModelProvider>(sp => sp.GetRequiredService<CountingProvider>());
        return services.BuildServiceProvider();
    }

    private static async Task SeedAsync(IServiceProvider services, CancellationToken ct)
    {
        var admin = new AiPrincipal("evaluation", AiRole.PlatformAdmin);
        foreach (var (language, text) in new[] { ("ar", HostedEvaluationCases.ArabicSource), ("en", HostedEvaluationCases.EnglishSource) })
            await services.GetRequiredService<IngestionService>().IngestAsync(admin, new KnowledgeSource
            {
                Id = "invented-" + language, Title = "Invented evaluation text", Subject = "Physics", GradeLevel = "9", Language = language,
                Scope = SourceScope.Curriculum, Authorization = AuthorizationStatus.Authorized, LicenseNote = "Written for this evaluation."
            }, new MemoryStream(Encoding.UTF8.GetBytes(text)), $"invented-{language}.txt", ct: ct);
    }

    private static async Task AskAsync(CountingProvider model, string text, CancellationToken ct)
    {
        try
        {
            var reply = await model.ChatAsync(new ChatRequest([new ChatMessage(ChatRole.User, text)], Temperature: 0.2, MaxOutputTokens: 800), ct);
            Console.WriteLine($"{(reply.Text.Length == 0 ? "(empty answer)" : reply.Text)}\n-- {reply.Elapsed.TotalSeconds:0.0} s, tokens in/out {reply.PromptTokens}/{reply.OutputTokens}, reasoning kept apart: {reply.ReasoningChars} characters{(reply.Truncated ? ", CUT OFF" : "")}");
        }
        catch (AiProviderException error) { Console.WriteLine($"FAILED: {error.Kind}. {error.Message}"); }
    }

    private static async Task<CaseResult> RunCaseAsync(string name, HostedCase item, CountingProvider model, IServiceProvider services, bool schema, CancellationToken ct)
    {
        var before = (model.Requests, model.PromptTokens, model.OutputTokens, model.ReasoningChars);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        CaseResult Done(string status, string reason, string answer) => new(name, item, status, reason, answer, watch.Elapsed.TotalSeconds,
            model.Requests - before.Requests, model.PromptTokens - before.PromptTokens, model.OutputTokens - before.OutputTokens, model.ReasoningChars - before.ReasoningChars);
        try
        {
            if (item.Lesson)
            {
                var lesson = await services.GetRequiredService<RagService>().AskAsync(new AiRequest(new AiPrincipal("evaluation-teacher", AiRole.Teacher, "evaluation"),
                    EducationalTask.TeacherLessonPlan, (item.Language == "ar" ? "CREATE: حضّر درسًا مدته 45 دقيقة عن: " : "CREATE: prepare a 45-minute lesson about: ") + item.Input,
                    "Physics", "9", item.Language, SourceIds: ["invented-" + item.Language], RetrievalQuery: item.Input, MaxOutputTokens: 2600), ct);
                // The engine turns provider problems into a status, so the last error is read from the counter.
                if (!lesson.IsSuccess && model.LastError is { } problem) return Failed(problem);
                return lesson.IsSuccess ? Done("PASS", "accepted by ORBIT's verification", lesson.Text)
                    : Done("FAIL", $"refused by ORBIT: {lesson.Status}. {string.Join(" ", lesson.Warnings)}", model.LastText);
            }
            var arabic = item.Language == "ar";
            var system = $"{item.Instruction}\nWrite in {(arabic ? "Modern Standard Arabic" : "English")}." +
                (item.Fields.Length == 0 ? "" : $"\nReply only with a JSON object with these properties: {string.Join(", ", item.Fields.Select(f => f.EndsWith("[]") ? f[..^2] + " (a list of texts)" : f + " (text)"))}.") +
                (item.Id == "R1" ? "" : $"\n<source>\n{(arabic ? HostedEvaluationCases.ArabicSource : HostedEvaluationCases.EnglishSource)}\n</source>");
            var reply = await model.ChatAsync(new ChatRequest([new ChatMessage(ChatRole.System, system), new ChatMessage(ChatRole.User, item.Input)],
                Temperature: 0.2, MaxOutputTokens: 900, Schema: schema && item.Fields.Length > 0 ? Schema(item.Fields) : null), ct);
            if (reply.Truncated) return Done("FAIL", "the answer was cut off", reply.Text);
            if (reply.Text.Length == 0) return Done("FAIL", "empty answer", "");
            var values = new Dictionary<string, string>();
            if (item.Fields.Length > 0)
            {
                if (ReadJson(reply.Text, item.Fields, values) is { } jsonProblem) return Done("FAIL", jsonProblem, reply.Text);
                // Codes and units are not sentences, so the language is judged on the longer texts.
                var sentences = string.Join(' ', values.Where(v => v.Key is not ("result" or "answer" or "unit")).Select(v => v.Value));
                var share = ArabicText.ArabicRatio(sentences);
                if (arabic ? share < 0.6 : share > 0.1) return Done("FAIL", "wrong language", reply.Text);
            }
            return item.Check?.Invoke(values, reply.Text) is { } wrong ? Done("FAIL", wrong, reply.Text) : Done("PASS", "automatic checks passed; please read it", reply.Text);
        }
        catch (AiProviderException error) { return Failed(error); }

        CaseResult Failed(AiProviderException error) => Done("ERROR",
            (error.Kind is AiErrorKind.Unauthorized or AiErrorKind.ModelNotFound or AiErrorKind.Rejected or AiErrorKind.Cancelled ? "Stopped. " : "") + $"{error.Kind}: {error.Message}", "");
    }

    private static ResponseSchema Schema(string[] fields)
    {
        var properties = new JsonObject();
        foreach (var field in fields)
            if (field.EndsWith("[]")) properties[field[..^2]] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } };
            else properties[field] = new JsonObject { ["type"] = "string" };
        var required = new JsonArray([.. fields.Select(f => (JsonNode)f.Replace("[]", ""))]);
        return new ResponseSchema("evaluation", new JsonObject { ["type"] = "object", ["additionalProperties"] = false, ["required"] = required, ["properties"] = properties }.ToJsonString());
    }

    /// <summary>Reads the JSON object (also inside a code fence) and returns what is wrong with it, or null.</summary>
    private static string? ReadJson(string text, string[] fields, Dictionary<string, string> values)
    {
        var (from, to) = (text.IndexOf('{'), text.LastIndexOf('}'));
        if (from < 0 || to <= from) return "no JSON object";
        try
        {
            using var document = JsonDocument.Parse(text[from..(to + 1)]);
            foreach (var field in fields)
            {
                var key = field.Replace("[]", "");
                if (!document.RootElement.TryGetProperty(key, out var value)) return $"missing '{key}'";
                values[key] = value.ValueKind switch
                {
                    JsonValueKind.Array => string.Join('\n', value.EnumerateArray().Select(v => v.ToString())),
                    JsonValueKind.String => value.GetString()!,
                    JsonValueKind.Number => value.GetRawText(),
                    _ => ""
                };
                if (string.IsNullOrWhiteSpace(values[key])) return $"empty '{key}'";
            }
            return null;
        }
        catch (JsonException) { return "invalid JSON"; }
    }

    private static string Page(IReadOnlyList<CaseResult> results, Dictionary<string, HostedProviderOptions> all)
    {
        static string H(string text) => WebUtility.HtmlEncode(text);
        var page = new StringBuilder("<!DOCTYPE html><html lang=\"en\"><meta charset=\"utf-8\"><title>ORBIT hosted model evaluation</title>" +
            "<style>body{font:16px/1.5 system-ui;margin:2rem auto;max-width:70rem;padding:0 1rem}table{border-collapse:collapse;width:100%}td,th{border:1px solid #999;padding:.4rem;text-align:start;vertical-align:top}" +
            "pre{white-space:pre-wrap;background:#f3f3f3;color:#111;padding:.75rem;font:inherit}</style><h1>ORBIT hosted model evaluation</h1>" +
            $"<p>{DateTime.Now:yyyy-MM-dd HH:mm}. Invented texts only. PASS means the automatic checks passed. It does not mean the content is good: read each answer and score it 1 to 4.</p>" +
            "<table><tr><th>Model</th><th>Passed</th><th>Arabic</th><th>English</th><th>Errors</th><th>Median time</th><th>Slowest</th><th>Requests</th><th>Tokens in / out</th></tr>");
        foreach (var group in results.GroupBy(r => r.Model))
        {
            var times = group.Where(r => r.Status != "ERROR").Select(r => r.Seconds).Order().ToList();
            string Passed(IEnumerable<CaseResult> rows) => $"{rows.Count(r => r.Status == "PASS")} of {rows.Count()}";
            page.Append($"<tr><td>{H(group.Key)}<br>{H(all[group.Key].Model)}</td><td>{Passed(group)}</td><td>{Passed(group.Where(r => r.Case.Language == "ar"))}</td><td>{Passed(group.Where(r => r.Case.Language == "en"))}</td>" +
                $"<td>{group.Count(r => r.Status == "ERROR")}</td><td>{(times.Count == 0 ? "-" : $"{times[times.Count / 2]:0.0} s")}</td><td>{(times.Count == 0 ? "-" : $"{times[^1]:0.0} s")}</td>" +
                $"<td>{group.Sum(r => r.Requests)}</td><td>{group.Sum(r => r.PromptTokens)} / {group.Sum(r => r.OutputTokens)}</td></tr>");
        }
        page.Append("</table>");
        foreach (var item in results.GroupBy(r => r.Case))
        {
            page.Append($"<h2>{item.Key.Id}. {H(item.Key.Title)} ({item.Key.Language})</h2><p><b>Look for:</b> {H(item.Key.LookFor)}</p><pre dir=\"auto\">{H(item.Key.Input)}</pre>");
            foreach (var r in item)
                page.Append($"<h3>{H(r.Model)}: {r.Status}</h3><p>{H(r.Reason)}. {r.Seconds:0.0} s, {r.Requests} request(s), reasoning kept apart: {r.ReasoningChars} characters.</p>" +
                    $"<pre dir=\"auto\">{H(r.Answer.Length == 0 ? "(no answer)" : r.Answer)}</pre><p>Correct ___ / 4 &nbsp; Language ___ / 4 &nbsp; Useful ___ / 4</p>");
        }
        return page.Append("</html>").ToString();
    }
}

/// <summary>Counts requests and tokens, keeps the last answer and error for the report, and stops at the limit.</summary>
public sealed class CountingProvider(IChatModelProvider inner, int limit) : IChatModelProvider
{
    public int Requests { get; private set; }
    public int PromptTokens { get; private set; }
    public int OutputTokens { get; private set; }
    public int ReasoningChars { get; private set; }
    public string LastText { get; private set; } = "";
    public AiProviderException? LastError { get; private set; }

    public string Name => inner.Name;
    public bool IsLocal => inner.IsLocal;
    public ProviderCapabilities Capabilities => inner.Capabilities;
    public async Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        (LastText, LastError) = ("", null);
        try
        {
            if (Requests >= limit) throw new AiProviderException(AiErrorKind.Rejected, Name, $"The evaluation limit of {limit} requests was reached.");
            Requests++;
            var reply = await inner.ChatAsync(request, cancellationToken);
            PromptTokens += reply.PromptTokens ?? 0;
            OutputTokens += reply.OutputTokens ?? 0;
            ReasoningChars += reply.ReasoningChars;
            LastText = reply.Text;
            return reply;
        }
        catch (AiProviderException error) { LastError = error; throw; }
    }
    public async IAsyncEnumerable<string> StreamAsync(ChatRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    { yield return (await ChatAsync(request, cancellationToken)).Text; }
    public Task<ProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default) => inner.CheckHealthAsync(cancellationToken);
}
