using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>
/// Step 5: provider-independent architecture through the real Prepare Lesson flow. A SIMULATED schema-enforcing provider (it wraps the
/// scripted verification provider and returns its answer as JSON) proves that structured output reaches the same parser, verifier,
/// educational rules, citations and charging order as text; malformed JSON is refused uncharged; a hosted provider receives no textbook
/// text without approval; and start-up validation of the provider settings. No real model, no network.
/// </summary>
internal static class AiCoreStep5Checks
{
    private sealed class CountingConfirmation : IAiUsageConfirmation
    {
        public int Count;
        public Task ConfirmSuccessfulUseAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default)
        {
            Interlocked.Increment(ref Count);
            return Task.CompletedTask;
        }
    }

    /// <summary>Answers like a schema-enforcing provider: the scripted keyed text, re-expressed as JSON. "BADJSON" in the title: broken JSON.</summary>
    private sealed class StructuredScripted(IChatModelProvider inner, bool isLocal = true) : IChatModelProvider
    {
        public int Calls, StructuredCalls;
        public string Name => isLocal ? "structured-sim" : "hosted-sim";
        public bool IsLocal => isLocal;
        public ProviderCapabilities Capabilities => new(isLocal, StructuredOutputSupport.JsonSchema);
        public async Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken ct = default)
        {
            Interlocked.Increment(ref Calls);
            var text = await inner.ChatAsync(request with { Schema = null }, ct);
            if (request.Schema is null) return text;
            Interlocked.Increment(ref StructuredCalls);
            if (request.Messages.Last().Content.Contains("BADJSON", StringComparison.Ordinal)) return text with { Text = "{\"Outcomes\":[\"cut", Structured = true };
            var fields = TeacherStudioParser.Parse(text.Text, "Prepare");
            var json = new Dictionary<string, object>();
            foreach (var section in fields)
                json[section.Key] = section.Body.Split('\n').Select(line => line.Trim().TrimStart('-', ' ')).Where(line => line.Length > 0).ToArray();
            var evidence = LessonCitations.WithoutEvidence(text.Text) is var body && body.Length < text.Text.Length ? text.Text[body.Length..] : "";
            json["evidence"] = Regex.Matches(evidence, @"(?m)^\s*-\s*\[S(\d+)\]\s*(.+)$")
                .Select(m => new { source = int.Parse(m.Groups[1].Value), fact = m.Groups[2].Value.Trim() }).ToArray();
            return text with { Text = JsonSerializer.Serialize(json), Structured = true };
        }
        public IAsyncEnumerable<string> StreamAsync(ChatRequest request, CancellationToken ct = default) => inner.StreamAsync(request, ct);
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken ct = default) => inner.CheckHealthAsync(ct);
    }

    public static async Task RunAsync(TestWorld world)
    {
        await world.ResetAiTablesAsync();
        Verify.Section("AI core step 5: provider selection, structured output and hosted-provider guards (simulated providers)");
        var (lesson, _, _) = await SeedAsync(world);
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, AiFeature.TeacherLessonStudio, true, default));
        async Task<int> Drafts() => await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<TeacherAiDraft>().CountAsync());
        TeacherStudioInput Prepare(string language, string trigger = "") => new()
        {
            NodeId = lesson, Topic = ("force mass acceleration " + trigger).Trim(), Language = language, Workflow = "Prepare", Strategy = "coop", Format = "docx"
        };

        // ---- Text (today) vs structured (Step 5): the same saved preparation ----
        var textCharges = new CountingConfirmation();
        using var text = TestWorld.BuildServices(true, customize: s =>
        {
            Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy());
            Replace<IChatModelProvider>(s, new ScriptedChatProvider());
            Replace<IAiUsageConfirmation>(s, textCharges);
        });
        var charges = new CountingConfirmation();
        var structured = new StructuredScripted(new ScriptedChatProvider());
        using var json = TestWorld.BuildServices(true, new Dictionary<string, string?> { ["Orbit:Ai:Providers:StructuredOutput"] = "true" }, s =>
        {
            Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy());
            Replace<IChatModelProvider>(s, structured);
            Replace<IAiUsageConfirmation>(s, charges);
        });
        foreach (var language in new[] { "en", "ar" })
        {
            var fromText = await Studio(text, s => s.GenerateAsync(world.Teacher, Prepare(language), default));
            var before = (charges.Count, structured.StructuredCalls);
            var fromJson = await Studio(json, s => s.GenerateAsync(world.Teacher, Prepare(language), default));
            var textPage = fromText.Id is { } a ? await Studio(text, s => s.GetAsync(world.Teacher, a, default)) : null;
            var jsonPage = fromJson.Id is { } b ? await Studio(json, s => s.GetAsync(world.Teacher, b, default)) : null;
            Verify.That(fromJson.Status == "Ok" && structured.StructuredCalls - before.StructuredCalls == 1 && charges.Count - before.Count == 1,
                $"{language}: a schema-enforcing provider is asked for JSON once, the preparation is accepted and charged once (status {fromJson.Status})");
            Verify.That(TeacherAssessment.Read(jsonPage?.Draft.AssessmentJson).Models is [{ Length: > 0 }], $"{language}: the saved lesson names the model that wrote it");
            Verify.That(textPage is not null && jsonPage is not null &&
                        textPage.Sections.Select(x => (x.Key, x.Body)).SequenceEqual(jsonPage.Sections.Select(x => (x.Key, x.Body))) &&
                        textPage.Sources.Select(x => x.Marker).SequenceEqual(jsonPage.Sources.Select(x => x.Marker)),
                $"{language}: the JSON answer is saved with exactly the same fields, markers and sources as the same answer given as text");
        }
        var drafts = await Drafts();
        var bad = await Studio(json, s => s.GenerateAsync(world.Teacher, Prepare("en", "BADJSON"), default));
        Verify.That(bad.Status != "Ok" && await Drafts() == drafts,
            $"malformed or cut-off JSON is refused, nothing is saved (status {bad.Status})");
        var chargesBeforeBad = charges.Count;
        await Studio(json, s => s.GenerateAsync(world.Teacher, Prepare("en", "BADJSON"), default));
        Verify.That(charges.Count == chargesBeforeBad, "a refused structured answer is never charged");
        var unsupported = await Studio(json, s => s.GenerateAsync(world.Teacher, Prepare("en", "UNSUPPORTED"), default));
        Verify.That(unsupported.Status != "Ok", $"structured output cannot carry an unsupported quantity past the claim check (status {unsupported.Status})");

        // ---- A hosted provider for lesson plans: no textbook text leaves without approval ----
        var hosted = new StructuredScripted(new ScriptedChatProvider(), isLocal: false);
        var hostedCharges = new CountingConfirmation();
        using var hostedServices = TestWorld.BuildServices(true, new Dictionary<string, string?>
        {
            ["Orbit:Ai:Providers:HostedAllowed"] = "true", ["Orbit:Ai:Providers:HostedAccess:Teacher:0"] = "TeacherLessonPlan"
        }, s =>
        {
            Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy());
            Replace<IChatModelProvider>(s, hosted);
            Replace<IAiUsageConfirmation>(s, hostedCharges);
        });
        var refused = await Studio(hostedServices, s => s.GenerateAsync(world.Teacher, Prepare("en"), default));
        Verify.That(refused.Status == AnswerProblem.TextbookNotApproved && hosted.Calls == 0 && hostedCharges.Count == 0,
            $"a hosted provider receives no textbook passage until transmission is approved (status {refused.Status}, calls {hosted.Calls}, charged {hostedCharges.Count})");

        // The administrator's decision opens and closes the same running application. No other setting changes.
        var ids = (await Run(world.Services, s => s.GetRequiredService<AiSourceAdminService>().ListAsync(default))).Where(x => x.Source.Scope == "Curriculum" && x.ActiveVersion is not null).Select(x => (x.Source.Id, Version: x.ActiveVersion!.Value)).ToList();
        async Task ApproveAll(string basis) { foreach (var (id, version) in ids) await Run(world.Services, s => s.GetRequiredService<AiSourceAdminService>().ApproveVersionAsync(world.PlatformAdmin, id, version, "Invented text for this check", default, basis)); }
        await ApproveAll("Owned");
        var allowed = await Studio(hostedServices, s => s.GenerateAsync(world.Teacher, Prepare("en"), default));
        Verify.That(ids.Count > 0 && allowed.Status == "Ok" && hosted.Calls > 0 && hostedCharges.Count == 1, $"after an approval that covers it the passages reach the hosted provider, and the lesson is charged once (status {allowed.Status}, calls {hosted.Calls})");
        var calls = hosted.Calls;
        await ApproveAll(HostedTextbooks.OrbitOnly);
        var closed = await Studio(hostedServices, s => s.GenerateAsync(world.Teacher, Prepare("en"), default));
        Verify.That(closed.Status == AnswerProblem.TextbookNotApproved && hosted.Calls == calls && hostedCharges.Count == 1, $"after an approval for ORBIT only nothing is sent and nothing is charged (status {closed.Status})");

        // ---- Start-up validation of the provider settings ----
        ValidateOptionsResult Validate(Action<AiOptions> configure)
        {
            var options = new AiOptions();
            configure(options);
            return new AiOptionsValidator(Options.Create(new AiFeatureOptions { Enabled = true })).Validate(null, options);
        }
        Verify.That(Validate(_ => { }).Succeeded, "the default provider settings (local ollama) are valid");
        Verify.That(Validate(o => o.Providers.Chat = "anthropic").Failed && Validate(o => o.Providers.Routes["TeacherLessonPlan"] = "openai").Failed,
            "selecting a hosted provider without HostedAllowed stops the application at start-up");
        Verify.That(Validate(o => { o.Providers.Chat = "anthropic"; o.Providers.HostedAllowed = true; }).Succeeded,
            "with the explicit switch the setting itself is accepted (the provider must still be registered and approved)");
        Verify.That(Validate(o => { o.Providers.HostedAllowed = true; o.Providers.Routes["LessonMagic"] = "anthropic"; }).Failed &&
                    Validate(o => o.Providers.Chat = "Bad Name!").Failed,
            "an unknown task route or a malformed provider name is refused");
        Verify.That(Validate(o => o.Lessons.GenerationTimeout = TimeSpan.FromSeconds(300)).Succeeded && Validate(o => o.Lessons.GenerationTimeout = TimeSpan.Zero).Failed &&
                    Validate(o => o.Lessons.TextTimeout = TimeSpan.FromHours(1)).Failed,
            "the time limits of a lesson are settings with sensible bounds");
    }
}
