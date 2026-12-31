using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.Model;
using Orbit.Web.Ai.TeacherStudio.Planning;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Adapters;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Rendering.Pptx;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>
/// One complete lesson through the real teacher service, engine and hosted provider, on the isolated database, with invented sources only. The network is
/// the only thing that is replaced, and only in the offline modes:
///   --hosted-lesson folder --rehearse [--limit n]   scripted answers, no network
///   --hosted-lesson folder --send                   the hosted model, once per folder
///   --hosted-lesson folder --replay recorded [--without-corrections]   the recorded answers of a run, no network
/// "--case tests/lesson-evaluation/physics-ohm" chooses the lesson; without it the first evaluated lesson (Hooke's law) is used.
/// Every HTTP request is counted below the provider, so its own retries count too.
/// </summary>
internal static class HostedLessonEvaluation
{
    private const string Provider = "nvidia-super";
    /// <summary>
    /// An alarm for a loop, not a budget: more requests than the engine's own bounds allow. Two generations, each with a text fallback, two corrections and three
    /// reviews (14), three rounds of questions, twelve answers and two more for the last pair (17), and one repeated request in four (9).
    /// </summary>
    private const int LoopAlarm = 2 * (1 + 1 + 2 + 3) + 3 + 12 + 2 + 9;
    private static readonly JsonSerializerOptions Readable = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static async Task<int> RunAsync(TestWorld world, string[] args)
    {
        string? After(string name) => Array.IndexOf(args, name) is >= 0 and var at && at + 1 < args.Length ? args[at + 1] : null;
        var folder = Directory.CreateDirectory(After("--hosted-lesson") ?? throw new ArgumentException("--hosted-lesson <folder>")).FullName;
        var (send, recorded) = (args.Contains("--send"), After("--replay"));
        var mark = Path.Combine(folder, "requests.log");
        if (File.Exists(mark)) { Console.WriteLine("This folder already holds a run. Nothing was sent."); return 3; }
        if (send && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ORBIT_NVIDIA_API_KEY"))) { Console.WriteLine("No key is set. Nothing was sent."); return 2; }
        var limit = Math.Min(LoopAlarm, int.TryParse(After("--limit"), out var asked) ? asked : LoopAlarm);
        var lesson = After("--case") is { } at ? EvaluationCase.Read(at) : EvaluationCase.Hooke;

        await world.ResetAiTablesAsync();
        // The text is stored like on the site, with the local model of the meaning search (Ollama).
        var local = new Dictionary<string, string?> { ["Orbit:Ai:Ollama:BaseUrl"] = "http://localhost:11434", ["Orbit:Ai:Ollama:EmbeddingModel"] = "bge-m3", ["Orbit:Ai:Ollama:NumGpu"] = "0" };
        await using var storing = TestWorld.BuildServices(true, local);
        var (node, _) = await SeedAsync(world, storing, lesson);
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, AiFeature.TeacherLessonStudio, true, default));

        // The provider entry of ORBIT's own settings and the routes, limits and approvals of the teacher trial (Start-TeacherDemo.ps1).
        var settings = new ConfigurationBuilder().AddJsonFile(Path.Combine(Repository(), "Orbit.Web", "appsettings.Development.json")).Build().GetSection($"Orbit:Ai:Providers:Hosted:{Provider}")
            .GetChildren().ToDictionary(x => $"Orbit:Ai:Providers:Hosted:{Provider}:{x.Key}", x => x.Value);
        settings[$"Orbit:Ai:Providers:Hosted:{Provider}:Timeout"] = "00:04:00";
        settings["Orbit:Ai:Providers:HostedAllowed"] = "true";
        foreach (var task in new[] { "TeacherLessonPlan", "PracticeQuestions", "AnswerQuestion" }) settings["Orbit:Ai:Providers:Routes:" + task] = Provider;
        settings["Orbit:Ai:Providers:HostedTestUserIds:0"] = world.Teacher.UserId;
        foreach (var (key, value) in local) settings[key] = value;
        foreach (var language in new[] { "ar", "en" })   // the official forms are only read
            settings["Orbit:TeacherStudio:PreparationTemplate:Paths:" + language] = Path.Combine(Repository(), "Orbit.Web", "App_Data", "lesson-templates", $"lesson-preparation-{language}.docx");
        if (!send) settings[$"Orbit:Ai:Providers:Hosted:{Provider}:MinRequestIntervalMs"] = "0";

        using var network = new CountingNetwork(folder, limit, send ? null : recorded is null ? lesson.Rehearsed : new Recorded(recorded, args.Contains("--without-corrections"), args.Contains("--adapted")).Answer);
        var charges = new Charges();
        using var log = new FileLog(Path.Combine(folder, "engine.log"));
        using var services = TestWorld.BuildServices(true, settings, s =>
        {
            Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy());
            Replace<IAiUsageConfirmation>(s, charges);
            s.AddLogging(x => x.SetMinimumLevel(LogLevel.Debug).AddProvider(log).AddFilter((_, category, level) => category?.StartsWith("Orbit.", StringComparison.Ordinal) == true || level >= LogLevel.Warning));
            // An offline mode never needs a key, and its answers never come from the network.
            if (!send) Replace<IConfiguration>(s, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>(settings) { ["Orbit:Ai:Enabled"] = "true", ["ORBIT_NVIDIA_API_KEY"] = "offline",
                ["Orbit:Ai:Ingestion:UploadDirectory"] = TestWorld.UploadFolder, ["Orbit:Ai:Ingestion:OriginalDirectory"] = TestWorld.OriginalFolder }).Build());
            s.AddHttpClient("orbit-ai-hosted-" + Provider).AddHttpMessageHandler(() => new NetworkStep(network));
        });

        var input = new TeacherStudioInput { NodeId = node, Topic = lesson.Topic, Language = lesson.Language, Workflow = "Create", Strategy = lesson.Strategy, Format = "pptx", DurationMinutes = lesson.Minutes, Planned = true };
        var watch = Stopwatch.StartNew();
        var result = await Studio(services, s => s.GenerateAsync(world.Teacher, input, default));
        watch.Stop();
        var page = result.Id is { } id ? await Studio(services, s => s.GetAsync(world.Teacher, id, default)) : null;
        var view = result.Id is { } saved ? await Studio(services, s => s.GetPlanAsync(world.Teacher, saved, default)) : null;

        void Save(string name, object? value) => File.WriteAllText(Path.Combine(folder, name), value as string ?? JsonSerializer.Serialize(value, Readable), new UTF8Encoding(false));
        var set = page is null ? null : TeacherAssessment.Read(page.Draft.AssessmentJson);
        var requests = network.Requests;
        Save("summary.json", new
        {
            Mode = send ? "hosted" : recorded is null ? "rehearsal" : args.Contains("--adapted") ? "replay adapted to changed prompts, new questions are invented" : "replay", Lesson = lesson.Topic, result.Status, TotalSeconds = Math.Round(watch.Elapsed.TotalSeconds, 1), Limit = limit, HttpRequests = requests.Count, network.RefusedByLimit,
            PromptTokens = requests.Sum(x => x.PromptTokens ?? 0), OutputTokens = requests.Sum(x => x.OutputTokens ?? 0), ByKind = requests.GroupBy(x => x.Kind).ToDictionary(x => x.Key, x => x.Count()),
            Charged = charges.Count, view?.Outcome, Items = page?.Lesson?.Items().GroupBy(x => x.Check.Status).ToDictionary(x => x.Key, x => x.Count()),
            HandWrittenItems = view?.Items.Where(x => HandWritten(x.Text)).GroupBy(x => x.Status).ToDictionary(x => x.Key, x => x.Count()),
            Questions = set?.Questions.Count, HandWrittenQuestions = set?.Questions.Count(x => HandWritten(x.Prompt)), Confirmed = set?.Questions.Count(x => x.Check == QuestionCheck.Confirmed), Findings = set?.Verification?.Findings, view?.AssessmentProblem, view?.MissingContent, view?.Alignment
        });
        Save("requests.json", requests);
        if (page is not null)
        {
            Save("sections.txt", string.Join("\n\n", page.Sections.Select(x => $"## {x.Key}: {x.Heading}\n{x.Body}")));
            Save("items.json", view!.Items);
            Save("questions.json", set!.Questions.Select(x => new { Origin = HandWritten(x.Prompt) ? HandWrittenOrigin : send || recorded is not null ? "model" : HandWrittenOrigin, Question = x }));
            Save("plan.json", set.Plan);
            // The three documents of the lesson, so that they can be opened and compared with sections.txt.
            foreach (var students in new[] { false, true })
                File.WriteAllBytes(Path.Combine(folder, students ? "slides-students.pptx" : "slides-teacher.pptx"), PptxDeckRenderer.Render(
                    StudentDeckBuilder.Build(page, lesson.SubjectName, lesson.GradeName, students)));
            Save("preparation.txt", string.Join("\n\n", PreparationFromLesson.Build(LessonDocument.Of(page)).Select(x => $"## {x.Key}: {x.Heading}\n{x.Body}")));
            // The real Word file, made like the export of the site makes it.
            var built = await Studio(services, s => s.BuildPreparationAsync(world.Teacher, page.Draft.Id, false, default));
            if (built.Id is { } preparationId && await Studio(services, s => s.GetAsync(world.Teacher, preparationId, default)) is { } preparation &&
                services.GetRequiredService<LocalizedPreparationTemplates>().Fill(LessonPreparationTemplate.Values(preparation, lesson.SubjectName, lesson.GradeName, lesson.Unit), lesson.Language) is { } word)
                File.WriteAllBytes(Path.Combine(folder, "preparation.docx"), word);
            else Console.WriteLine("The Word preparation was not made: " + built.Status);
            Save("worksheet.txt", LessonWorksheet.Of(LessonDocument.Of(page, LessonAudience.Students), 8000)?.Text ?? "");
        }
        Console.WriteLine(File.ReadAllText(Path.Combine(folder, "summary.json")));
        await world.ResetAiTablesAsync();
        return 0;
    }

    internal static string Repository()
    {
        for (var at = new DirectoryInfo(Environment.CurrentDirectory); at is not null; at = at.Parent) if (File.Exists(Path.Combine(at.FullName, "Orbit.Web", "Orbit.Web.csproj"))) return at.FullName;
        throw new InvalidOperationException("Run this from the repository.");
    }

    private static async Task<(Guid Lesson, string Source)> SeedAsync(TestWorld world, IServiceProvider storing, EvaluationCase of)
    {
        async Task<Guid> Node(Guid? parent, string kind, string code, string? arabic = null) => Guid.Parse((await Run(storing,
            s => s.GetRequiredService<AiCurriculumService>().AddAsync(world.PlatformAdmin, new CurriculumNodeInput(parent, kind, code, arabic ?? code, code, 0), default))).Value!);
        var edition = await Node(await Node(await Node(null, "Country", "JO"), "Curriculum", "national"), "Edition", "2026");
        var subject = await Node(await Node(edition, "Grade", of.Grade), "Subject", of.Subject, of.SubjectArabic);
        var lesson = await Node(await Node(subject, "Unit", "unit", of.Unit), "Lesson", "lesson", of.Topic);
        var bytes = Encoding.UTF8.GetBytes(of.Source);
        var created = await Run(storing, s => s.GetRequiredService<AiSourceAdminService>()
            .CreateAsync(world.Admin, new SourceInput("نص تجريبي مكتوب لهذا التقييم", "Curriculum", subject, of.Language, null, null), new UploadedFile("invented.txt", bytes.Length, new MemoryStream(bytes)), default));
        foreach (var job in await Run(storing, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiIngestionJob>().AsNoTracking().ToListAsync()))
            await Run(storing, async s => { await s.GetRequiredService<AiIngestionRunner>().RunAsync(job.Id, default); return true; });
        await Run(storing, s => s.GetRequiredService<AiSourceAdminService>().ApproveVersionAsync(world.Admin, created.Value!, 1, "invented for this evaluation", default, "Owned"));
        return (lesson, created.Value!);
    }

    private sealed class Charges : IAiUsageConfirmation
    {
        public int Count;
        public Task ConfirmSuccessfulUseAsync(Orbit.Ai.Security.AiPrincipal principal, Orbit.Ai.Rag.EducationalTask task, CancellationToken ct = default) { Interlocked.Increment(ref Count); return Task.CompletedTask; }
    }

    // ---- The network: counted, limited, recorded --------------------------------------------------------------------------------------------

    internal sealed record HttpCall(int Number, string Kind, string StartedAt, double Seconds, int Status, int? PromptTokens, int? OutputTokens, string? Finish, bool Repeated, string? Error);

    /// <summary>Shared by all handlers of a run. The count is written to disk before a request leaves, so nothing can send more than the limit.</summary>
    internal sealed class CountingNetwork(string folder, int limit, Func<JsonNode, string>? offline) : IDisposable
    {
        private readonly SemaphoreSlim _gate = new(1, 1);
        private readonly HashSet<string> _seen = [];
        public List<HttpCall> Requests { get; } = [];
        public int RefusedByLimit { get; private set; }

        public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, Func<Task<HttpResponseMessage>> send, CancellationToken ct)
        {
            var body = await request.Content!.ReadAsStringAsync(ct);
            var json = JsonNode.Parse(body)!;
            var (kind, number, started, repeated) = (Kind(json), 0, DateTime.Now, false);
            await _gate.WaitAsync(ct);   // only the counting is one at a time; the requests themselves may overlap
            try
            {
                if (Requests.Count >= limit) { RefusedByLimit++; throw new AiProviderException(AiErrorKind.Unavailable, Provider, "The evaluation's request limit is reached."); }
                (number, started) = (Requests.Count + 1, DateTime.Now);
                await File.AppendAllTextAsync(Path.Combine(folder, "requests.log"), $"{number}\t{started:HH:mm:ss.fff}\t{kind}\n", CancellationToken.None);
                await File.WriteAllTextAsync(Path.Combine(folder, $"{number:00}-request.json"), body, CancellationToken.None);   // the body holds no key; the header is not written
                repeated = !_seen.Add(Hash(json));
                Requests.Add(new(number, kind, started.ToString("HH:mm:ss"), 0, 0, null, null, null, repeated, "no answer"));
            }
            finally { _gate.Release(); }
            var watch = Stopwatch.StartNew();
            void Record(HttpCall call) { lock (_seen) Requests[number - 1] = call with { Seconds = Math.Round(watch.Elapsed.TotalSeconds, 1) }; }
            try
            {
                var response = offline is null ? await send() : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(offline(json), Encoding.UTF8, "application/json") };
                var text = await response.Content.ReadAsStringAsync(ct);
                await File.WriteAllTextAsync(Path.Combine(folder, $"{number:00}-response.json"), text, CancellationToken.None);
                JsonNode? answer = null;
                try { answer = JsonNode.Parse(text); } catch (JsonException) { }
                Record(new(number, kind, started.ToString("HH:mm:ss"), 0, (int)response.StatusCode, (int?)answer?["usage"]?["prompt_tokens"], (int?)answer?["usage"]?["completion_tokens"],
                    answer?["choices"]?[0]?["finish_reason"]?.ToString(), repeated, null));
                return response;
            }
            catch (Exception error)
            {
                Record(Requests[number - 1] with { Error = error.GetType().Name });
                throw;
            }
        }
        public void Dispose() => _gate.Dispose();
    }

    internal sealed class NetworkStep(CountingNetwork network) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => network.SendAsync(request, () => base.SendAsync(request, ct), ct);
    }

    private static string Hash(JsonNode body) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body["messages"]!.ToJsonString())));
    internal static string Last(JsonNode body) => body["messages"]!.AsArray()[^1]!["content"]!.ToString();

    internal static string Kind(JsonNode body)
    {
        var (system, asked, schema) = (body["messages"]![0]!["content"]!.ToString(), Last(body), body["response_format"]?["json_schema"]?["name"]?.ToString());
        return schema == "orbit_lesson" ? "generation" : schema == "orbit_lesson_correction" ? "correction" : schema is not null ? "other schema: " + schema
            : system.StartsWith("You compare the numbered lines", StringComparison.Ordinal) ? "review" : system.Contains("For a two-question student session", StringComparison.Ordinal) ? "questions"
            : system.StartsWith("Translate", StringComparison.Ordinal) ? "translation" : system.Contains(Orbit.Ai.Rag.PromptBuilder.ArabicTeacherTask, StringComparison.Ordinal) || system.Contains("TASK: Draft source-grounded teacher material", StringComparison.Ordinal) ? "text fallback"
            : "answer check or other";
    }

    // ---- Offline answers ----------------------------------------------------------------------------------------------------------------------

    /// <summary>The one question a replay adds that no model wrote. Every output file marks it, so it is never counted as a result of the model.</summary>
    private const string HandWrittenPrompt = "أثرت قوة مقدارها 8 N في نابض فاستطال 0.02 m. ما ثابت النابض؟", HandWrittenOrigin = "written by hand for this test";
    private static bool HandWritten(string text) => text.Contains(HandWrittenPrompt, StringComparison.Ordinal);

    internal static string Completion(string text, string origin = HandWrittenOrigin) => new JsonObject
    {
        ["model"] = "offline", ["origin"] = origin, ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = text }, ["finish_reason"] = "stop" }), ["usage"] = new JsonObject { ["prompt_tokens"] = 1, ["completion_tokens"] = 1 }
    }.ToJsonString();

    /// <summary>
    /// The answers of an earlier run, found by the exact messages. A correction can be left out, to see the lesson without it. Adapted: after a prompt was changed the
    /// same answers are found by what they are about: the lesson, a corrected part by its id, a doubt by the text of its line, an answer by its question. What the
    /// model was never asked cannot be recorded; for new questions an invented line is given, so the run shows ORBIT's handling and says nothing about the model.
    /// </summary>
    private sealed class Recorded
    {
        private readonly Dictionary<string, string> _answers = [];
        private readonly bool _without;
        private readonly List<(string Kind, JsonNode Body, string Text)> _calls = [];
        private readonly bool _adapted;
        public Recorded(string folder, bool withoutCorrections, bool adapted)
        {
            (_without, _adapted) = (withoutCorrections, adapted);
            foreach (var file in Directory.GetFiles(folder, "*-request.json").Order())
                if (file.Replace("-request.json", "-response.json") is var answer && File.Exists(answer))
                {
                    var (body, text) = (JsonNode.Parse(File.ReadAllText(file))!, File.ReadAllText(answer));
                    _answers[Hash(body)] = text;
                    _calls.Add((Kind(body), body, JsonNode.Parse(text)!["choices"]![0]!["message"]!["content"]!.ToString()));
                }
        }

        private static Dictionary<int, string> Lines(string text) => System.Text.RegularExpressions.Regex.Matches(text, @"(?m)^(?:LINE )?(\d+)[.:] ?(.+)$").GroupBy(x => int.Parse(x.Groups[1].Value)).ToDictionary(x => x.Key, x => x.First().Groups[2].Value.Trim());

        private string? Adapted(JsonNode body)
        {
            var (kind, asked) = (Kind(body), Last(body));
            if (kind == "generation") return _calls.First(x => x.Kind == kind).Text;
            if (kind == "review")
            {
                var doubts = _calls.Where(x => x.Kind == kind).SelectMany(x => Lines(Last(x.Body)) is var lines ? Lines(x.Text).Where(y => lines.ContainsKey(y.Key)).Select(y => (Line: lines[y.Key], Why: y.Value)) : []).ToList();
                if (doubts.Count == 0) throw new InvalidOperationException("The recorded doubts could not be read.");
                var said = Lines(asked).SelectMany(x => doubts.Where(y => y.Line == x.Value).Take(1).Select(y => $"LINE {x.Key}: {y.Why}")).ToList();
                return said.Count == 0 ? "NONE" : string.Join('\n', said);
            }
            if (kind == "correction")
            {
                var result = new JsonObject();
                foreach (var call in _calls.Where(x => x.Kind == kind))
                    foreach (var (list, parts) in JsonNode.Parse(call.Text)!.AsObject())
                        foreach (var part in parts!.AsArray().Where(x => asked.Contains($"\"{x!["id"]}\"")))
                        {
                            if (result[list] is null) result[list] = new JsonArray();
                            result[list]!.AsArray().Add(part!.DeepClone());
                        }
                return result.ToJsonString();
            }
                        return _calls.FirstOrDefault(x => x.Kind == kind && Last(x.Body) == asked).Text;
        }
        private static string? NewQuestion(JsonNode body) => Kind(body) == "questions" ? $"SHORT|(2) {HandWrittenPrompt}|400 N/m|استخدم العلاقة المطبوعة| [S1]"
            : HandWritten(Last(body)) && Kind(body) != "review" ? "k = F / x = 8 N / 0.02 m = 400 N/m [S1]" : null;
        public string Answer(JsonNode body) => _without && Kind(body) == "correction" ? Completion("{}")
            : _answers.GetValueOrDefault(Hash(body)) ?? (_adapted ? NewQuestion(body) is { } own ? Completion(own, HandWrittenOrigin) : Adapted(body) is { } text ? Completion(text, "recorded model answer") : null : null) ?? throw new AiProviderException(AiErrorKind.Unavailable, Provider, "This request is not in the recording: " + Kind(body));
    }

    private sealed class FileLog(string file) : ILoggerProvider, ILogger
    {
        private readonly StreamWriter _to = new(file, false, new UTF8Encoding(false)) { AutoFlush = true };
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> format) { lock (_to) _to.WriteLine($"{DateTime.Now:HH:mm:ss} {level}: {format(state, error)}"); }
        public void Dispose() => _to.Dispose();
    }
}
