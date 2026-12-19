using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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
/// AI core hardening (Step 4): Create Lesson completion and truncation, the Prepare request without stage minutes, and that an incomplete
/// answer is refused BEFORE the usage confirmation. Every answer comes from the SCRIPTED verification provider: these checks prove ORBIT's
/// validation paths, not the quality of a real model's lesson.
/// </summary>
internal static class AiCoreStep4Checks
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

    private sealed class CountingChat(IChatModelProvider inner) : IChatModelProvider
    {
        public int LessonCalls;
        public string LastRequest = "";
        public string Name => inner.Name;
        public bool IsLocal => inner.IsLocal;
        public Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken ct = default)
        {
            if (!(request.Messages.FirstOrDefault()?.Content.StartsWith("Translate the user") ?? false))
            {
                Interlocked.Increment(ref LessonCalls);
                LastRequest = request.Messages.Last().Content;
            }
            return inner.ChatAsync(request, ct);
        }
        public IAsyncEnumerable<string> StreamAsync(ChatRequest request, CancellationToken ct = default) => inner.StreamAsync(request, ct);
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken ct = default) => inner.CheckHealthAsync(ct);
    }

    public static async Task RunAsync(TestWorld world)
    {
        await world.ResetAiTablesAsync();
        Verify.Section("AI core step 4: completion and truncation, Prepare request hardening (scripted model)");
        var (lesson, _, _) = await SeedAsync(world);
        var charges = new CountingConfirmation();
        var chat = new CountingChat(new ScriptedChatProvider());
        using var services = TestWorld.BuildServices(true, customize: s =>
        {
            Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy());
            Replace<IChatModelProvider>(s, chat);
            Replace<IAiUsageConfirmation>(s, charges);
        });
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, AiFeature.TeacherLessonStudio, true, default));
        async Task<int> Drafts() => await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<TeacherAiDraft>().CountAsync());
        async Task<(TeacherStudioResult Result, int Charged, int Saved, int Calls)> Generate(string workflow, string trigger, string language = "en")
        {
            var (before, drafts, calls) = (charges.Count, await Drafts(), chat.LessonCalls);
            var result = await Studio(services, s => s.GenerateAsync(world.Teacher, new TeacherStudioInput
            {
                NodeId = lesson, Topic = ("force mass acceleration " + trigger).Trim(), Language = language, Workflow = workflow, Strategy = "coop", Format = "docx"
            }, default));
            return (result, charges.Count - before, await Drafts() - drafts, chat.LessonCalls - calls);
        }

        // ---- Create Lesson completion ----
        var complete = await Generate("Create", "");
        Verify.That(complete.Result.Status == "Ok" && complete.Charged == 1 && complete.Saved == 1,
            $"a complete Create Lesson is accepted, charged once and saved (status {complete.Result.Status}, charged {complete.Charged})");
        var cut = await Generate("Create", "CREATECUT");
        Verify.That(cut.Result.Status == "InvalidModelOutput" && cut.Charged == 0 && cut.Saved == 0 && cut.Calls == 2,
            $"a Create answer that reached the output limit is refused after one retry, never charged, never saved (status {cut.Result.Status}, charged {cut.Charged}, calls {cut.Calls})");
        var tail = await Generate("Create", "CREATETAIL");
        Verify.That(tail.Result.Status == "InvalidModelOutput" && tail.Charged == 0 && tail.Saved == 0,
            $"a Create answer whose Summary stops mid-sentence (no provider signal) is refused, not charged, not saved (status {tail.Result.Status})");
        var once = await Generate("Create", "CREATECUTONCE");
        Verify.That(once.Result.Status == "Ok" && once.Charged == 1 && once.Saved == 1 && once.Calls == 2,
            $"a first attempt cut off at the limit is retried; the complete second answer is saved and charged exactly once (charged {once.Charged}, calls {once.Calls})");
        if (once.Result.Id is { } onceId)
        {
            var page = await Studio(services, s => s.GetAsync(world.Teacher, onceId, default));
            Verify.That(page is not null && !LessonCompletion.UnfinishedEnding(page.Sections[^1].Body),
                "the saved Create lesson ends with a finished sentence");
        }

        // ---- Prepare: completion is checked before charging; the request carries no stage minutes ----
        var prepareCut = await Generate("Prepare", "CUTOFF");
        Verify.That(prepareCut.Result.Status == "InvalidModelOutput" && prepareCut.Charged == 0 && prepareCut.Saved == 0,
            $"a preparation cut off at the output limit is now refused before the usage confirmation (charged {prepareCut.Charged}; before Step 4 it was confirmed, then discarded)");
        foreach (var language in new[] { "en", "ar" })
        {
            var prepared = await Generate("Prepare", "", language);
            var request = chat.LastRequest;
            var page = prepared.Result.Id is { } id ? await Studio(services, s => s.GetAsync(world.Teacher, id, default)) : null;
            Verify.That(prepared.Result.Status == "Ok" && !request.Contains("Stage minutes") && !request.Contains("أزمنة المراحل") &&
                        page is not null && TeacherStudioParser.PrepareDurationKeys.Select(k => page.Sections.Single(x => x.Key == k).Body).SequenceEqual(["5", "20", "15", "5"]),
                $"{language}: the preparation request has no stage minutes, and the saved draft still gets the official 5/20/15/5 durations from the backend");
        }

        // ---- Regenerate: an incomplete section is refused before the usage confirmation ----
        if (complete.Result.Id is { } createdId)
        {
            var draft = await Studio(services, s => s.GetAsync(world.Teacher, createdId, default));
            var before = charges.Count;
            var regenerated = await Studio(services, s => s.RegenerateAsync(world.Teacher, createdId, "Summary", Convert.ToHexString(draft!.Draft.Version), default));
            Verify.That(regenerated.Status == "Ok" && charges.Count - before == 1, $"a complete regenerated Create section is accepted (status {regenerated.Status})");
        }
    }
}
