using System.Text.RegularExpressions;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Ai.Providers.Ollama;
using Orbit.Web.Ai.TeacherStudio;

namespace Orbit.Web.Ai;

/// <summary>
/// Isolated VERIFICATION configuration (Phase 5.2.5). Real AI answers are impossible in production for now - the quota policy
/// is closed and the model service is a separate deployment - so end-to-end checks of the chatbot run with two stand-ins:
/// an "allow" quota policy and a scripted model. Both are installed ONLY when all of this is true:
///   * the host runs in the "AreaMigrationTest" environment (which itself only starts with one of the approved, exactly named
///     isolated LocalDB catalogs - see OrbitAuthentication), and
///   * "Orbit:Ai:Verification:Enabled" is true.
/// Asking for it anywhere else stops the application at start-up, so it can never be switched on by accident in a real deployment.
/// The scripted model never calls out: it answers from the first source it is given, so retrieval and permissions are still
/// the real ones being tested.
/// </summary>
public static class VerificationAiSetup
{
    public const string SettingName = "Orbit:Ai:Verification:Enabled";

    /// <summary>
    /// Phase 5.2.9: verify with the REAL local model (Ollama). Only the quota policy is replaced, by a small bounded one
    /// (see <see cref="BoundedVerificationQuotaPolicy"/>); the model, retrieval, authorization, rate limits, provider
    /// concurrency limit, cancellation and feature switches are all the production ones. Same isolation rule as above.
    /// </summary>
    public const string RealProviderSettingName = "Orbit:Ai:Verification:RealProvider";

    public static IServiceCollection AddVerificationAiIfRequested(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var scripted = configuration.GetValue<bool>(SettingName);
        var real = configuration.GetValue<bool>(RealProviderSettingName);
        if (!scripted && !real) return services;
        if (!environment.IsEnvironment("AreaMigrationTest"))
            throw new InvalidOperationException($"{SettingName} and {RealProviderSettingName} are only allowed in the isolated AreaMigrationTest environment.");
        if (scripted && real)
            throw new InvalidOperationException($"{SettingName} (scripted model) and {RealProviderSettingName} (real model) cannot both be on.");

        if (real)
        {
            var rawPath = configuration["Orbit:Ai:Verification:RawEvidencePath"];
            if (!string.IsNullOrWhiteSpace(rawPath))
            {
                if (!Path.IsPathFullyQualified(rawPath) ||
                    !Path.GetFullPath(rawPath).StartsWith(@"C:\Projects\ORBIT-Verification\phase529\", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Raw model evidence must stay in the isolated Phase 3 evidence directory.");
                services.Replace(ServiceDescriptor.Singleton<IChatModelProvider>(sp =>
                    new VerificationRecordingChatProvider(sp.GetRequiredService<OllamaProvider>(), rawPath)));
            }
            // The real model stays registered. Only a bounded quota is added so verification cannot run unlimited requests.
            services.AddOptions<BoundedVerificationQuotaOptions>().BindConfiguration(BoundedVerificationQuotaOptions.SectionName)
                .Validate(o => o.MaxRequestsPerUser is >= 1 and <= 1000 && o.MaxRequestsInTotal is >= 1 and <= 5000,
                    "Orbit:Ai:Verification:Quota limits must be 1-1000 per user and 1-5000 in total.")
                .ValidateOnStart();
            services.Replace(ServiceDescriptor.Singleton<IAiQuotaPolicy, BoundedVerificationQuotaPolicy>());
            return services;
        }

        services.Replace(ServiceDescriptor.Singleton<IAiQuotaPolicy, VerificationQuotaPolicy>());
        services.Replace(ServiceDescriptor.Singleton<IChatModelProvider, ScriptedChatProvider>());
        return services;
    }

    private static IServiceCollection Replace(this IServiceCollection services, ServiceDescriptor descriptor)
    {
        foreach (var existing in services.Where(s => s.ServiceType == descriptor.ServiceType).ToList()) services.Remove(existing);
        services.Add(descriptor);
        return services;
    }
}

/// <summary>Raw prompts and replies for the explicitly isolated real-model verification host only.</summary>
public sealed class VerificationRecordingChatProvider(IChatModelProvider inner, string path) : IChatModelProvider
{
    private static readonly object Gate = new();
    public string Name => inner.Name;
    public bool IsLocal => inner.IsLocal;
    public async Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        var response = await inner.ChatAsync(request, cancellationToken);
        var record = JsonSerializer.Serialize(new { at = DateTimeOffset.UtcNow, request, response });
        lock (Gate) File.AppendAllText(path, record + Environment.NewLine);
        return response;
    }
    public IAsyncEnumerable<string> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default)
        => inner.StreamAsync(request, cancellationToken);
    public Task<ProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default)
        => inner.CheckHealthAsync(cancellationToken);
}

/// <summary>Allows every request. Verification only: it exists so successful chat answers can be tested while the real policy stays closed.</summary>
public sealed class VerificationQuotaPolicy : IAiQuotaPolicy
{
    public Task<bool> TryConsumeAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default) => Task.FromResult(true);
}

public sealed class BoundedVerificationQuotaOptions
{
    public const string SectionName = "Orbit:Ai:Verification:Quota";
    /// <summary>Most model requests one signed-in person may start during one run of the verification host.</summary>
    public int MaxRequestsPerUser { get; set; } = 150;
    /// <summary>Most model requests the whole verification host will accept in one run.</summary>
    public int MaxRequestsInTotal { get; set; } = 600;
}

/// <summary>
/// A BOUNDED verification quota for the real-model run: each person and the host as a whole get a fixed number of requests,
/// counted in memory (a restart starts again at zero). It is not a product quota and its numbers are not proposals for one:
/// they only stop a verification script from running away on a laptop. Production keeps <see cref="ClosedAiQuotaPolicy"/>.
/// </summary>
public sealed class BoundedVerificationQuotaPolicy(IOptions<BoundedVerificationQuotaOptions> options) : IAiQuotaPolicy
{
    private readonly object gate = new();
    private readonly Dictionary<string, int> perUser = new();
    private int total;

    public Task<bool> TryConsumeAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default)
    {
        lock (gate)
        {
            perUser.TryGetValue(principal.UserId, out var used);
            if (total >= options.Value.MaxRequestsInTotal || used >= options.Value.MaxRequestsPerUser) return Task.FromResult(false);
            perUser[principal.UserId] = used + 1;
            total++;
            return Task.FromResult(true);
        }
    }
}

/// <summary>
/// A deterministic stand-in for the model. It copies the start of the first source it receives and cites it ([S1]), so an
/// answer is exactly as visible as the retrieval allowed. A few markers in the QUESTION switch on failure modes for testing:
/// S.L.O.W.W.O.R.D (waits 8 s, honouring cancellation), F.A.I.L.D.O.W.N (service unavailable), F.A.I.L.T.I.M.E (timeout),
/// H.T.M.L.W.O.R.D (adds raw HTML to the reply, to prove the page never renders model output as markup). The markers are
/// spelled with dots so that search ignores them (single letters are not search words) and they never change what is retrieved.
/// </summary>
public sealed partial class ScriptedChatProvider : IChatModelProvider
{
    public string Name => "scripted-verification";

    /// <summary>The scripted answer to the engine's question what a student means. It copies the student's words, so the search in the approved sources still decides.</summary>
    public static string TopicReading(string asked)
    {
        var typed = System.Text.RegularExpressions.Regex.Match(asked, "<student_text>(.*)</student_text>", System.Text.RegularExpressions.RegexOptions.Singleline).Groups[1].Value;
        if (typed.Contains("banana", StringComparison.OrdinalIgnoreCase)) return "VERDICT: UNRELATED\nCONCEPT_AR: NONE\nCONCEPT_EN: NONE\nWORDS: NONE\nRELATED_AR: NONE\nRELATED_EN: NONE";
        // The invented books of the checks are about force; a title that mentions it, or one of its quantities, means that.
        var force = System.Text.RegularExpressions.Regex.IsMatch(typed, "force|newton|mass|accelerat|قو[ةى]|القوه|نيوتن|كتل|تسارع", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        // A short question inside a lesson ("And on ice?") names no concept of its own.
        if (!force && asked.Contains("<open_lesson>")) return "VERDICT: UNCLEAR\nCONCEPT_AR: NONE\nCONCEPT_EN: NONE\nWORDS: NONE\nRELATED_AR: NONE\nRELATED_EN: NONE";
        var words = System.Text.RegularExpressions.Regex.Replace(typed, @"\b[A-Z]{4,}\w*\b", "").Trim();
        var arabic = Orbit.Ai.Text.ArabicText.ContainsArabic(words);
        return $"VERDICT: TOPIC\nCONCEPT_AR: {(force ? "القوة" : arabic ? words : "NONE")}\nCONCEPT_EN: {(force ? "force" : arabic ? "NONE" : words)}\nWORDS: {typed}\nRELATED_AR: NONE\nRELATED_EN: NONE";
    }
    public bool IsLocal => true;

    public async Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        var asked = request.Messages.LastOrDefault(m => m.Role == ChatRole.User)?.Content ?? "";
        // The engine may ask for a translation of the question (to search sources in another language): answer with the same text.
        if (request.Messages.FirstOrDefault()?.Content.StartsWith("Translate the user") == true) return Reply(asked);
        var question = asked.Replace(".", "");
        if (question.Contains("SLOWWORD")) await Task.Delay(TimeSpan.FromSeconds(8), cancellationToken);
        if (question.Contains("FAILDOWN")) throw new AiProviderException(AiErrorKind.Unavailable, Name, "scripted: service unavailable");
        if (question.Contains("FAILTIME")) throw new AiProviderException(AiErrorKind.Timeout, Name, "scripted: timeout");

        var system = request.Messages.FirstOrDefault(m => m.Role == ChatRole.System)?.Content ?? "";
        // The check of a lesson topic (see CurriculumGate): "BANANA" is not a school topic; any other text means the concept it names itself. Words in capitals only steer this script.
        if (system.StartsWith("You read what a school student typed", StringComparison.Ordinal)) return Reply(TopicReading(asked));
        var source = FirstSourceRegex().Match(system);
        var body = source.Success ? source.Groups[1].Value.Trim() : "";
        // AI quizzes (SCRIPTED VERIFICATION ONLY): six lines about the test book's Newton passage. One multiple-choice question has a wrong
        // key and must be left out by the checks. "QUIZFAIL" in the topic quotes sentences that are not in the book (nothing confirmable).
        if (asked.StartsWith("Create a short quiz", StringComparison.Ordinal) || asked.StartsWith("أنشئ اختبارًا قصيرًا", StringComparison.Ordinal))
        {
            var invented = question.Contains("QUIZFAIL", StringComparison.Ordinal);
            string Q(string quote) => "QUOTE: [S1] " + (invented ? "Gravity pulls every object towards the centre of the Earth" : quote);
            return Reply(string.Join("\n",
                $"MC|Force is measured in|newtons|kilograms|seconds|1|The unit of force is the newton|{Q("Force is measured in newtons")}",
                $"MC|Acceleration is measured in|kilograms|metres per second squared|newtons|1|Acceleration has its own unit|{Q("Mass is measured in kilograms and acceleration in metres per second squared")}",
                $"TF|Mass is measured in kilograms|true|The kilogram is the unit of mass|{Q("Mass is measured in kilograms and acceleration in metres per second squared")}",
                $"TF|Force is measured in kilograms|false|Force is measured in newtons|Kilograms measure mass, not force|{Q("Force is measured in newtons")}",
                $"NUM|A net force of 6 N acts on a 2 kg trolley. What is its acceleration?|3 m/s²|Acceleration equals force divided by mass|{Q("force equals mass times acceleration, so the force is 6 newtons")}",
                $"MC|Newton's second law states that force equals|mass times acceleration|mass divided by acceleration|mass plus acceleration|1|Force is the product of mass and acceleration|{Q("Newton's second law states that force equals mass times acceleration")}"));
        }
        // The quiz's independent solver: the option (or statement) printed in the passages, with a sentence of the book.
        if (system.StartsWith("Answer only from the passages", StringComparison.Ordinal))
        {
            var lines = asked.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var passages = asked.ToLowerInvariant();
            const string quote = "QUOTE: [S1] Force is measured in newtons";
            if (lines.LastOrDefault(l => l.StartsWith("Statement: ", StringComparison.Ordinal)) is { } statementLine)
            {
                var statement = statementLine["Statement: ".Length..].ToLowerInvariant();
                return Reply($"ANSWER: {(passages.Contains(statement + " and") || passages.Contains(statement + ".") ? "true" : "false")}\n{quote}");
            }
            var options = lines.Select((l, i) => (l, i)).Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.l, @"^\d\. ")).ToList();
            if (options.Count == 0) return Reply("I cannot tell.");
            var stem = lines[options[0].i - 1].ToLowerInvariant();
            var match = options.FirstOrDefault(o => passages.Contains(stem + " " + o.l[3..].ToLowerInvariant()));
            return Reply(match.l is null ? "ANSWER: none\n" + quote : $"ANSWER: {match.l[0]}\n{quote}");
        }
        // A fixed, source-grounded response exercises the structured practice parser without relying on a live model.
        if (system.Contains("For a two-question student session", StringComparison.Ordinal))
            return Reply("MC|Which unit measures force?|newtons|kilograms|metres per second squared|1|Look for the unit of force.|Confusing force with mass. [S1]\n" +
                "SHORT|What does force equal?|mass times acceleration|Read the equation in the source.|Confusing force with mass. [S1]");
        if (asked.StartsWith("Solve these questions only from the approved sources", StringComparison.Ordinal))
            return Reply("MC|newtons [S1]\nSHORT|mass times acceleration [S1]");
        if (asked.StartsWith("Choose one correct option from the approved sources", StringComparison.Ordinal) ||
            asked.StartsWith("اختر خيارا واحدا صحيحا من المصادر المعتمدة", StringComparison.Ordinal))
            return Reply("newtons [S1]");
        if (asked.StartsWith("Solve the following question from approved sources only", StringComparison.Ordinal) ||
            asked.StartsWith("حل السؤال التالي من المصادر المعتمدة فقط", StringComparison.Ordinal))
            return Reply("mass times acceleration [S1]");
        // Stage 4 personal lesson (SCRIPTED VERIFICATION ONLY: it exercises the keyed parser, the scene mapping and the player with fixed
        // text made of the first source's own sentences; it says nothing about a real model's lessons). "LESSONFAIL" in the topic returns
        // text that is not a lesson, to exercise the labelled fallback.
        if (asked.StartsWith("Write a personal lesson for a student", StringComparison.Ordinal))
        {
            if (question.Contains("LESSONFAIL", StringComparison.Ordinal)) return Reply("Force is measured in newtons [S1].");
            var lessonArabic = system.Contains("Modern Standard Arabic", StringComparison.Ordinal);
            if (lessonArabic)
                return Reply(string.Join("\n",
                    "HOOK: لماذا تتحرك العربة الفارغة أسرع من العربة الممتلئة عند دفعهما بالقوة نفسها؟ [S1]",
                    "OBJECTIVE: أن تربط بين القوة والكتلة والتسارع. [S1]",
                    "OBJECTIVE: أن تعرف وحدة قياس القوة. [S1]",
                    "CONCEPT: القانون الثاني لنيوتن | القوة تساوي الكتلة مضروبة في التسارع، وتكتب F = m a. [S1]",
                    "CONCEPT: وحدات القياس | تقاس القوة بالنيوتن، والكتلة بالكيلوغرام، والتسارع بالمتر لكل ثانية مربعة. [S1]",
                    "STEPS: قوة مؤثرة > تسارع الجسم > تغير سرعته [S1]",
                    "TABLE: الكمية | الوحدة",
                    "ROW: القوة | نيوتن (N)",
                    "ROW: الكتلة | كيلوغرام (kg)",
                    "SUMMARY: القوة تساوي الكتلة في التسارع. [S1]",
                    "SUMMARY: تقاس القوة بالنيوتن. [S1]"));
            var sentences = System.Text.RegularExpressions.Regex.Split(body, @"(?<=[.!?])\s+").Select(s => s.Trim())
                .Where(s => s.Split(' ').Count(w => w.Any(char.IsLetter)) >= 4).Take(3).ToList();
            if (sentences.Count == 0) return Reply("NO_ANSWER_IN_SOURCES");
            string S(int i) => sentences[Math.Min(i, sentences.Count - 1)].TrimEnd('.') + " [S1]";
            return Reply(string.Join("\n",
                "HOOK: " + S(0), "OBJECTIVE: " + S(0), "OBJECTIVE: " + S(1),
                "CONCEPT: Newton's second law | " + S(0), "CONCEPT: Units | " + S(1),
                "STEPS: force > mass > acceleration [S1]",
                "TABLE: Quantity | Unit", "ROW: force | newtons",
                "EXAMPLE_GIVEN: " + S(0), "EXAMPLE_FIND: " + S(1), "EXAMPLE_STEP: " + S(0), "EXAMPLE_STEP: force = mass x acceleration [S1]", "EXAMPLE_ANSWER: " + S(1),
                "ACTIVITY: Compare masses | " + S(2) + "; " + S(0),
                "SUMMARY: " + S(0), "SUMMARY: " + S(1)));
        }
        if (system.Contains("TASK: The student is stuck", StringComparison.Ordinal))
            return Reply("Think about how mass and acceleration relate to force. [S1]");
        if (system.Contains("TASK: Draft source-grounded teacher material", StringComparison.Ordinal) ||
            system.Contains(Orbit.Ai.Rag.PromptBuilder.ArabicTeacherTask, StringComparison.Ordinal))
        {
            // SCRIPTED VERIFICATION ONLY: this provider exercises ORBIT's parsing, validation, citation and export paths with fixed text. It says
            // nothing about the quality of a real model's lesson.
            // Source facts are cited sentence by sentence (each is checked against its source); a teaching sentence carries no marker, so the
            // fixture never cites a source for something the source does not say. Real sentences only: contents-page fragments (dot
            // leaders) are not facts a source can support.
            var allSentences = System.Text.RegularExpressions.Regex.Split(body, @"(?<=[.!?؟])\s+")
                .Select(part => System.Text.RegularExpressions.Regex.Replace(part, @"\s+", " ").Trim()).Where(part => part.Length > 0).ToList();
            var realSentences = allSentences.Where(s => !s.Contains("....") && s.Split(' ').Count(w => w.Any(char.IsLetter)) >= 4).ToList();
            var facts = realSentences.Count > 0 ? realSentences : allSentences;
            var citedFacts = string.Join(" ", facts.Select(part => part + " [S1]"));
            var arabic = system.Contains(Orbit.Ai.Rag.PromptBuilder.ArabicTeacherTask, StringComparison.Ordinal) ||
                         system.Contains("Modern Standard Arabic", StringComparison.Ordinal);
            var evidence = "Evidence:\n" + string.Join("\n", facts.Take(2).Select(fact => "- [S1] " + fact));
            if (question.Contains("SECTION_ONLY", StringComparison.Ordinal))
            {
                // A preparation field (keyed contract): the field text without a label or markers, then its evidence list.
                if (question.Contains("field only", StringComparison.Ordinal) || question.Contains("أعد كتابة الحقل", StringComparison.Ordinal))
                    return Reply((arabic ? "- يطبق الطلبة نشاط المرحلة في مجموعات ثنائية بتوجيه من المعلم." : "- Pairs practise the stage activity with the teacher's guidance.") +
                                 "\n" + evidence);
                return Reply(citedFacts + " Revised classroom explanation for this section.");
            }
            var preparing = question.Contains("PREPARE lesson:", StringComparison.Ordinal) || question.Contains("تحضير درس:", StringComparison.Ordinal);
            if (!preparing)
            {
                // Create Lesson completion triggers (Step 4; scripted only):
                //   CREATECUT     - the provider reports the output limit (Truncated) on a complete-looking answer;
                //   CREATETAIL    - no provider signal, but the Summary stops mid-sentence ("..., and");
                //   CREATECUTONCE - only the first attempt reaches the limit (the internal retry then succeeds).
                var firstTry = !asked.Contains("IMPORTANT: your previous answer could not be read", StringComparison.Ordinal);
                var create = string.Join("\n", TeacherStudioParser.CreateKeys.Select((key, index) =>
                    $"{index + 1}) {key}\n{citedFacts}\nTeacher-guided practice for this section."));
                if (question.Contains("CREATETAIL", StringComparison.Ordinal)) create += "\nStudents then compare their results with the textbook and";
                var cut = question.Contains("CREATECUT", StringComparison.Ordinal) && (!question.Contains("CREATECUTONCE", StringComparison.Ordinal) || firstTry);
                return cut ? Reply(create) with { Truncated = true } : Reply(create);
            }

            // Preparation. Fields that meet the deterministic educational rules (PreparationQuality) in the requested language.
            // Verification triggers (they exist only in this scripted provider; the teacher types them as the lesson title):
            //   LEGACYNUMBERED - answer in the earlier numbered shape ("1) Outcomes" ...) instead of keyed fields (backward compatibility);
            //   UNSUPPORTED    - the plan states a quantity its sources do not contain (refused by the claim check);
            //   NOSUPPORT      - the Explanation teacher action has no support / extension step (refused by PreparationQuality);
            //   MISSINGFIELD   - one field is missing (unreadable); MISSINGONCE - only the first answer misses it (one internal retry);
            //   CUTOFF         - the answer reaches the output limit (never accepted, even though it parses).
            var retried = asked.Contains("your previous answer could not", StringComparison.Ordinal) || asked.Contains("تعذّر استخدام إجابتك السابقة", StringComparison.Ordinal);
            string Field(string key) => (arabic, key) switch
            {
                (true, "Outcomes") => "- يحدد الطالب الكميات الفيزيائية المذكورة في مثال المصدر.\n- يفسر الطالب كيف تتغير الكميات المقيسة معا في مثال المصدر.",
                (true, "ExplanationTeacher") => question.Contains("NOSUPPORT", StringComparison.Ordinal)
                    ? "- يشرح المعلم نشاط الدرس بمثال من المصدر في مجموعات ثنائية."
                    : "- يشرح المعلم نشاط الدرس بمثال من المصدر.\n- دعم: ورقة عمل موجهة للطلبة الذين يجدون صعوبة.\n- توسع: مثال أصعب للطلبة المتقدمين.",
                (true, _) when key.EndsWith("Learner") => "- يطبق الطلبة نشاط الدرس على المثال في مجموعات ثنائية.",
                (true, _) => "- يوجه المعلم نشاط الدرس على المثال في مجموعات ثنائية.",
                (false, "Outcomes") => "- Identify the physical quantities named in the source example.\n- Explain how the measured quantities in the source example change together.",
                (false, "ExplanationTeacher") => question.Contains("NOSUPPORT", StringComparison.Ordinal)
                    ? "- Explain the lesson activity with a source example in pairs."
                    : "- Explain the lesson activity with a source example.\n- Support: a guided worksheet for struggling students.\n- Extension: a harder example for advanced students.",
                (false, _) when key.EndsWith("Learner") => "- Students carry out the lesson activity on the example in pairs.",
                _ => "- Guide the lesson activity on the example in pairs."
            };
            if (question.Contains("LEGACYNUMBERED", StringComparison.Ordinal))
            {
                // The earlier numbered shape: one real source sentence is cited in the prior-knowledge section (what the claim check verifies).
                // In Arabic it stays a short quotation inside Arabic text, so the section is still Arabic by the Phase 2C language rule.
                var cited = arabic ? $"{Field("PriorKnowledge")}\n- {Field("PriorKnowledge")[2..]} {facts.FirstOrDefault()} [S1]" : $"{Field("PriorKnowledge")}\n{citedFacts}";
                return Reply(string.Join("\n", TeacherStudioParser.PrepareAiKeys.Select((key, index) =>
                    $"{index + 1}) {key}\n{(key == "PriorKnowledge" ? cited : Field(key))}")));
            }
            var skip = question.Contains("MISSINGFIELD", StringComparison.Ordinal) || (question.Contains("MISSINGONCE", StringComparison.Ordinal) && !retried)
                ? "ClosingLearner" : null;
            var unsupported = question.Contains("UNSUPPORTED", StringComparison.Ordinal) ? " The speed of light is 300 m/s." : "";
            var fields = TeacherStudioParser.PrepareAiKeys.Where(key => key != skip)
                .Select(key => $"{key}: {Field(key)}{(key == "EngagementTeacher" ? unsupported : "")}");
            var answer = string.Join("\n", fields) + "\n" + evidence;
            return question.Contains("CUTOFF", StringComparison.Ordinal) ? Reply(answer) with { Truncated = true } : Reply(answer);
        }
        var sample = body.Length > 240 ? body[..240] : body;
        var reply = string.Join(" ", System.Text.RegularExpressions.Regex.Split(sample, @"(?<=[.!?؟])\s+")
            .Where(part => !string.IsNullOrWhiteSpace(part))
            .Select(part => part.Trim().TrimEnd('.', '!', '?', '؟') + " [S1]."));
        if (question.Contains("HTMLWORD")) reply += "\n<img src=x onerror=alert(1)> <b>bold</b> [S1]";
        return Reply(reply);
    }

    private ChatResponse Reply(string text) => new(text, "scripted", Name, TimeSpan.FromMilliseconds(5), null, null, false);

    public async IAsyncEnumerable<string> StreamAsync(ChatRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        yield return (await ChatAsync(request, cancellationToken)).Text;
    }

    public Task<ProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new ProviderHealth(true, "scripted", ["scripted"], null));

    [GeneratedRegex(@"<source id=""S1""[^>]*>\s*(.*?)\s*</source>", RegexOptions.Singleline)]
    private static partial Regex FirstSourceRegex();
}
