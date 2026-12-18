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
        var source = FirstSourceRegex().Match(system);
        var body = source.Success ? source.Groups[1].Value.Trim() : "";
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
        if (system.Contains("TASK: The student is stuck", StringComparison.Ordinal))
            return Reply("Think about how mass and acceleration relate to force. [S1]");
        if (system.Contains("TASK: Draft source-grounded teacher material", StringComparison.Ordinal))
        {
            // Source facts are cited sentence by sentence (each is checked against its source); the teaching sentence carries no marker,
            // so the fixture never cites a source for something the source does not say.
            // Real sentences only: contents-page fragments (dot leaders) are not facts a source can support.
            var allSentences = System.Text.RegularExpressions.Regex.Split(body, @"(?<=[.!?؟])\s+")
                .Select(part => System.Text.RegularExpressions.Regex.Replace(part, @"\s+", " ").Trim()).Where(part => part.Length > 0).ToList();
            var realSentences = allSentences.Where(s => !s.Contains("....") && s.Split(' ').Count(w => w.Any(char.IsLetter)) >= 4).ToList();
            var citedFacts = string.Join(" ", (realSentences.Count > 0 ? realSentences : allSentences).Select(part => part + " [S1]"));
            if (question.Contains("SECTION_ONLY", StringComparison.Ordinal))
                return Reply(citedFacts + " Revised classroom explanation for this section.");
            var keys = question.Contains("PREPARE lesson:", StringComparison.Ordinal)
                ? TeacherStudioParser.PrepareAiKeys : TeacherStudioParser.CreateKeys;
            // A preparation requested in Arabic is answered in Arabic (the Phase 2C language guard refuses an English answer, without charge).
            // One real source sentence stays cited in the first section (it is what the source verifier checks); the Arabic teaching text around
            // it carries no marker, so the fixture never cites a source for something the source does not say.
            if (question.Contains("PREPARE lesson:", StringComparison.Ordinal) && system.Contains("Modern Standard Arabic", StringComparison.Ordinal))
            {
                const string arabicLine = "يوجه المعلم الطلبة إلى تطبيق نشاط الدرس على المثال المذكور في المصدر ضمن مجموعات ثنائية صغيرة.";
                var fact = (realSentences.Count > 0 ? realSentences : allSentences).FirstOrDefault() ?? "";
                return Reply(string.Join("\n", keys.Select((key, index) =>
                    $"{index + 1}) {key}\n{arabicLine} {arabicLine} {arabicLine}{(index == 0 ? " " + fact + " [S1]" : "")}")));
            }
            return Reply(string.Join("\n", keys.Select((key, index) =>
                $"{index + 1}) {key}\n{citedFacts}\nTeacher-guided practice for this section.")));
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
