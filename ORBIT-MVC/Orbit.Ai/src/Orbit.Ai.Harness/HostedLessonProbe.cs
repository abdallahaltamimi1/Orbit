using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Lessons;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;

namespace Orbit.Ai.Harness;

/// <summary>
/// One structured lesson request to one hosted model, to see whether it follows ORBIT's lesson schema. Without --send it only shows what would be sent.
/// With --send it makes exactly one request: no retry, and the folder keeps a mark, written before the request, that stops a second run.
/// Every source text below was written for this test. It is from no book and names nobody.
/// </summary>
public static class HostedLessonProbe
{
    /// <summary>
    /// A field that only the schema mentions, never the prompt. When it comes back with this value, the schema reached the model's output; when it is
    /// missing, the provider accepted the schema and ignored it.
    /// </summary>
    private const string CanaryField = "formCode", CanaryValue = "LX-7";

    public static readonly string[] Sources =
    [
        "الكثافة هي كتلة وحدة الحجم من المادة. تُحسب الكثافة بقسمة كتلة الجسم على حجمه، ويعبر عن ذلك بالعلاقة ρ = m / V، حيث ρ الكثافة وm الكتلة وV الحجم. " +
        "تقاس الكتلة بوحدة الغرام (g)، ويقاس الحجم بوحدة السنتيمتر المكعب (cm³)، فتكون وحدة الكثافة غرامًا لكل سنتيمتر مكعب (g/cm³). كثافة المادة النقية لا تتغير بتغير حجم القطعة عند ثبات درجة الحرارة.",
        "لقياس حجم جسم صلب غير منتظم الشكل نستخدم مخبارًا مدرجًا فيه ماء. نقرأ حجم الماء قبل وضع الجسم، ثم نقرأه بعد غمر الجسم كله، ويكون حجم الجسم هو الفرق بين القراءتين. " +
        "مثال: قطعة معدنية كتلتها 54 g وحجمها 20 cm³، فتكون كثافتها 2.7 g/cm³. نقيس الكتلة بميزان قبل غمر الجسم في الماء حتى لا يؤثر الماء العالق في القراءة.",
        "يطفو الجسم على سطح السائل إذا كانت كثافته أقل من كثافة السائل، ويغوص إذا كانت كثافته أكبر. كثافة الماء 1 g/cm³. يطفو الخشب على الماء لأن كثافته أقل من كثافة الماء. " +
        "خطأ شائع: الظن أن الجسم الثقيل يغوص دائمًا. الصواب أن الطفو يعتمد على الكثافة لا على الكتلة وحدها، ولذلك تطفو السفينة لأن متوسط كثافتها مع الهواء داخلها أقل من كثافة الماء."
    ];

    public static readonly LessonDesign Design = new("الكثافة والطفو", 45, ["Inquiry", "Cooperative learning"],
        [new("Engage and predict", 5), new("Investigate in groups", 18), new("Explain", 12), new("Apply", 6), new("Close", 4)],
        InvestigatesFirst: true, Predicts: true, ExplainsFirst: false, CustomTitle: false, Unit: null, AvailableResources: null, Diagrams: true, Homework: true, Wish: null);

    public static IReadOnlyList<RetrievedChunk> Passages() =>
        Sources.Select((text, i) => new RetrievedChunk(new Chunk { Id = $"invented-{i + 1}", SourceId = "invented-ar", Version = 1, PageStart = i + 1, PageEnd = i + 1, Ordinal = i, Text = text },
            new KnowledgeSource { Id = "invented-ar", Title = "نص تجريبي مكتوب لهذا الاختبار", Subject = "Science", GradeLevel = "8", Language = "ar", Scope = SourceScope.Curriculum, Authorization = AuthorizationStatus.Authorized }, 1, 1, 0)).ToList();

    public static async Task<int> RunAsync(Cli cli, string name, HostedProviderOptions options, IServiceProvider services, CancellationToken ct)
    {
        // Exactly one request: nothing is asked again, whatever happens.
        options.MaxRetries = 0;
        var ask = new AiRequest(new AiPrincipal("evaluation-teacher", AiRole.Teacher, "evaluation"), EducationalTask.TeacherLessonPlan, LessonPrompt.Request(Design, arabic: true),
            "Science", "8", "ar", RequestOwnsStructure: true);
        var schema = JsonNode.Parse(LessonSchema.Lesson(Design).Json)!;
        schema["properties"]![CanaryField] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(CanaryValue) };
        schema["required"]!.AsArray().Add(CanaryField);
        var messages = PromptBuilder.Build(ask, "ar", Passages(), 9000);
        var request = new ChatRequest(messages, Temperature: 0.2, MaxOutputTokens: 8000, Timeout: TimeSpan.FromMinutes(5), Schema: new("orbit_lesson", schema.ToJsonString()));

        Console.WriteLine($"{name}: {options.Model}\nSchema {request.Schema!.Json.Length} characters, prompt {messages.Sum(x => x.Content.Length)} characters, at most {request.MaxOutputTokens} output tokens, no retries.");
        if (!cli.Has("send"))
        {
            foreach (var message in messages) Console.WriteLine($"\n--- {message.Role}\n{message.Content}");
            Console.WriteLine("\nPLAN ONLY: no request was made.");
            return 0;
        }
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(options.ApiKeySetting))) { Console.WriteLine($"The key {options.ApiKeySetting} is not set. No request was made."); return 2; }
        var folder = Directory.CreateDirectory(cli.Get("out") ?? throw new ArgumentException("--out <folder> is required.")).FullName;
        var mark = Path.Combine(folder, "lesson-probe-sent.txt");
        if (File.Exists(mark)) { Console.WriteLine($"This request was already sent ({File.ReadAllText(mark).Trim()}). No request was made."); return 3; }
        File.WriteAllText(mark, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        ChatResponse reply;
        try { reply = await services.GetRequiredKeyedService<IChatModelProvider>(name).ChatAsync(request, ct); }
        catch (AiProviderException error)
        {
            Console.WriteLine($"FAILED after {watch.Elapsed.TotalSeconds:0.0} s: {error.Kind}. {error.Message}");
            File.WriteAllText(Path.Combine(folder, "lesson-probe-error.txt"), $"{error.Kind}: {error.Message} ({watch.Elapsed.TotalSeconds:0.0} s)");
            return 4;
        }
        File.WriteAllText(Path.Combine(folder, "lesson-probe-reply.json"), reply.Text, new UTF8Encoding(false));
        var reading = GeneratedLessonReader.Read(reply.Text, Sources.Length);
        string? canary = null;
        try { canary = JsonNode.Parse(reply.Text)?[CanaryField]?.ToString(); } catch (JsonException) { }
        var result = new
        {
            reply.Model, Seconds = Math.Round(watch.Elapsed.TotalSeconds, 1), reply.PromptTokens, reply.OutputTokens, Finish = reply.Finish.ToString(), reply.ReasoningChars, Characters = reply.Text.Length,
            SchemaOnlyField = canary ?? "(missing)", Failure = reading.Failure ?? "(none)", Parts = reading.Lesson?.Items().Count() ?? 0, Problems = reading.Problems.Select(x => $"{x.ItemId}: {x.Rule}: {x.Detail}")
        };
        var text = JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        File.WriteAllText(Path.Combine(folder, "lesson-probe-result.json"), text, new UTF8Encoding(false));
        Console.WriteLine(text);
        return 0;
    }
}
