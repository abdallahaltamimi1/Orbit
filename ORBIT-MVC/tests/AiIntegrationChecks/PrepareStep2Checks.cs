using System.Text.Json;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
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
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Adapters;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Rendering.Pptx;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>
/// AI core integration step 2: the keyed Prepare contract (and the legacy numbered shape), the educational checks, stable citations in
/// drafts and exports, and the teacher's name. Every answer comes from the SCRIPTED verification provider: these checks prove ORBIT's
/// parsing, validation, charging and export paths, not the quality of a real model's lesson.
/// </summary>
internal static class PrepareStep2Checks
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

    private static readonly Regex Marker = new(@"\[S(\d+)\]");

    public static async Task RunAsync(TestWorld world)
    {
        await world.ResetAiTablesAsync();
        Verify.Section("AI core step 2: keyed Prepare contract, citations, exports and the teacher's name (scripted model)");
        var (lesson, _, _) = await SeedAsync(world);
        var charges = new CountingConfirmation();
        using var services = TestWorld.BuildServices(true, customize: s =>
        {
            Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy());
            Replace<IChatModelProvider>(s, new ScriptedChatProvider());
            Replace<IAiUsageConfirmation>(s, charges);
        });
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, AiFeature.TeacherLessonStudio, true, default));
        TeacherStudioInput Prepare(string trigger, string language) => new()
        {
            NodeId = lesson, Topic = ("force mass acceleration " + trigger).Trim(), Language = language, Workflow = "Prepare", Strategy = "coop", Format = "docx"
        };
        async Task<int> Drafts() => await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<TeacherAiDraft>().CountAsync());
        async Task<(TeacherStudioResult Result, TeacherStudioPage? Page, int Charged)> Generate(TeacherStudioInput input)
        {
            var before = charges.Count;
            var result = await Studio(services, s => s.GenerateAsync(world.Teacher, input, default));
            var page = result.Id is { } id ? await Studio(services, s => s.GetAsync(world.Teacher, id, default)) : null;
            return (result, page, charges.Count - before);
        }
        bool MarkersMatch(TeacherStudioPage page) => LessonCitations.HasStableMarkers(page.Sources) &&
            page.Sections.SelectMany(x => Marker.Matches(x.Body)).All(m => page.Sources.Any(s => s.Marker == "S" + m.Groups[1].Value));

        // ---- Keyed contract, English and Arabic ----
        var (english, englishPage, englishCharge) = await Generate(Prepare("", "en"));
        Verify.That(english.Status == "Ok" && englishPage?.Sections.Count == TeacherStudioParser.PrepareKeys.Length &&
                    englishPage.Sections.First(x => x.Key == "Outcomes").Heading == "Learning outcomes",
            $"an English preparation is read from the KEYED contract (status {english.Status}; headings are the contract's own names)");
        Verify.That(englishPage is not null && englishPage.Sections.Where(x => TeacherStudioParser.PrepareAiKeys.Contains(x.Key))
                        .All(x => !x.Body.Contains("Evidence") && !Marker.IsMatch(x.Body)) &&
                    englishPage.Sections.Single(x => x.Key == "Reflection").Body == "",
            "keyed fields hold no evidence list and no markers; the reflection starts empty for the teacher");
        Verify.That(englishPage is not null && MarkersMatch(englishPage) && englishPage.Sources.Any(x => x.Evidence is { Count: > 0 }),
            "the cited sources carry stable markers (S1, S2, ...) and the verified evidence is stored with its source");
        Verify.That(englishCharge == 1, $"an accepted preparation is charged once (charged {englishCharge})");

        var (arabic, arabicPage, _) = await Generate(Prepare("", "ar"));
        Verify.That(arabic.Status == "Ok" && arabicPage?.Sections.First(x => x.Key == "Outcomes").Heading == "النتاجات التعليمية" &&
                    arabicPage.Sections.Where(x => TeacherStudioParser.PrepareAiKeys.Contains(x.Key))
                        .All(x => PreparationContentLanguage.CheckField(x.Key, x.Body, "ar").Verdict == FieldLanguageVerdict.Matches),
            $"an Arabic preparation is read from the keyed contract, every field Arabic, with Arabic headings (status {arabic.Status})");

        // ---- Legacy numbered answers are still accepted ----
        var (legacyEn, legacyEnPage, _) = await Generate(Prepare("LEGACYNUMBERED", "en"));
        var (legacyAr, legacyArPage, _) = await Generate(Prepare("LEGACYNUMBERED", "ar"));
        Verify.That(legacyEn.Status == "Ok" && legacyEnPage?.Sections.First(x => x.Key == "Outcomes").Heading == "Outcomes" && MarkersMatch(legacyEnPage) &&
                    legacyAr.Status == "Ok" && legacyArPage?.Sections.Count == TeacherStudioParser.PrepareKeys.Length,
            $"a preparation answered in the earlier NUMBERED shape is still read, in English and Arabic (status {legacyEn.Status}/{legacyAr.Status})");

        // ---- Refusals: none of them is saved, none is charged ----
        var drafts = await Drafts();
        var (unsupported, _, unsupportedCharge) = await Generate(Prepare("UNSUPPORTED", "en"));
        Verify.That(unsupported.Status == "Rejected" && unsupportedCharge == 0,
            $"an unsupported scientific claim (an invented quantity) is refused by the claim check, uncharged (status {unsupported.Status})");
        var (noSupport, _, noSupportCharge) = await Generate(Prepare("NOSUPPORT", "en"));
        Verify.That(noSupport.Status == "InvalidModelOutput" && noSupportCharge == 0,
            $"a preparation without support and extension steps fails the educational checks, is retried once and is never charged (status {noSupport.Status})");
        var (cutOff, _, _) = await Generate(Prepare("CUTOFF", "en"));
        Verify.That(cutOff.Status == "InvalidModelOutput", $"a preparation that reached the output limit is never accepted (status {cutOff.Status})");
        var (missing, _, missingCharge) = await Generate(Prepare("MISSINGFIELD", "en"));
        Verify.That(missing.Status == "InvalidModelOutput", $"a preparation with a missing field is refused as unreadable (status {missing.Status})");
        // Readiness audit B2 (fixed 2026-12-20): an answer that passed verification but cannot be read was charged before parsing, once per
        // attempt. The charge now happens only after the draft is saved.
        Verify.That(missingCharge == 0, $"an unreadable preparation is never charged, on either attempt (charged {missingCharge})");
        Verify.That(await Drafts() == drafts, "no refused preparation was saved");
        var (missingOnce, _, missingOnceCharge) = await Generate(Prepare("MISSINGONCE", "en"));
        Verify.That(missingOnce.Status == "Ok" && missingOnceCharge == 1,
            $"a missing field in the first answer is recovered by the one internal retry and charged exactly once (charged {missingOnceCharge})");

        // ---- Regenerating one keyed field ----
        if (englishPage is not null)
        {
            var regenerated = await Studio(services, s => s.RegenerateAsync(world.Teacher, englishPage.Draft.Id, "EngagementTeacher",
                Convert.ToHexString(englishPage.Draft.Version), default));
            var after = await Studio(services, s => s.GetAsync(world.Teacher, englishPage.Draft.Id, default));
            var field = after?.Sections.Single(x => x.Key == "EngagementTeacher").Body ?? "";
            Verify.That(regenerated.Status == "Ok" && field.StartsWith("- Pairs practise") && !field.Contains("Evidence") && after is not null && MarkersMatch(after) &&
                        after.Sections.Single(x => x.Key == "Outcomes").Body == englishPage.Sections.Single(x => x.Key == "Outcomes").Body,
                $"a regenerated preparation field keeps the keyed contract (no label, no evidence in the field) and the other fields (status {regenerated.Status})");
            Verify.That((await Studio(services, s => s.RegenerateAsync(world.Teacher, englishPage.Draft.Id, "Reflection",
                Convert.ToHexString(after!.Draft.Version), default))).Status == "Invalid", "the teacher's reflection is never AI-generated");
        }
        if (arabicPage is not null)
        {
            var regenerated = await Studio(services, s => s.RegenerateAsync(world.Teacher, arabicPage.Draft.Id, "ElaborationLearner",
                Convert.ToHexString(arabicPage.Draft.Version), default));
            var after = await Studio(services, s => s.GetAsync(world.Teacher, arabicPage.Draft.Id, default));
            Verify.That(regenerated.Status == "Ok" && after is not null &&
                        PreparationContentLanguage.CheckField("ElaborationLearner", after.Sections.Single(x => x.Key == "ElaborationLearner").Body, "ar").Verdict == FieldLanguageVerdict.Matches,
                $"a regenerated Arabic field is Arabic (status {regenerated.Status})");
        }

        // ---- Create Lesson: contract unchanged, citations stable in the draft and its exports ----
        var create = await Studio(services, s => s.GenerateAsync(world.Teacher, new TeacherStudioInput
            { NodeId = lesson, Topic = "force mass acceleration", Language = "en", Workflow = "Create", Strategy = "recommend", Format = "docx" }, default));
        var createPage = create.Id is { } createId ? await Studio(services, s => s.GetAsync(world.Teacher, createId, default)) : null;
        Verify.That(create.Status == "Ok" && createPage?.Sections.Count == 7 && createPage.Sections.First().Heading == "Objectives" && MarkersMatch(createPage),
            "a created lesson keeps its seven numbered sections; its markers are the draft's own S1.. and each names a stored source");
        if (createPage is not null)
        {
            using (var word = WordprocessingDocument.Open(new MemoryStream(new TeacherStudioExport().Word(createPage)), false))
            {
                var paragraphs = word.MainDocumentPart!.Document!.Body!.Elements<DocumentFormat.OpenXml.Wordprocessing.Paragraph>().Select(p => p.InnerText).ToList();
                var sourcesAt = paragraphs.IndexOf("Sources");
                var listed = paragraphs.Skip(sourcesAt + 1).ToList();
                var printed = paragraphs.Take(sourcesAt).SelectMany(p => Marker.Matches(p)).Select(m => "S" + m.Groups[1].Value).Distinct().ToList();
                Verify.That(sourcesAt > 0 && printed.Count > 0 && printed.All(m => listed.Any(l => l.StartsWith($"[{m}] "))) &&
                            listed.Count == createPage.Sources.Count,
                    "the Word export prints only markers that match an entry of its numbered Sources list");
            }
            using (var deck = PresentationDocument.Open(new MemoryStream(PptxDeckRenderer.Render(
                       TeacherStudioDeckAdapter.Build(createPage, createPage.Draft.SubjectCode, createPage.Draft.GradeCode))), false))
                Verify.That(deck.PresentationPart!.SlideParts.All(x => !Marker.IsMatch(x.Slide!.InnerText)) &&
                            deck.PresentationPart.SlideParts.Any(x => x.Slide!.InnerText.Contains("Approved physics")),
                    "slides show clean text and keep the Sources slide");

            // A draft saved before stable markers existed: its engine numbers cannot be matched with certainty, so no marker is printed.
            await Run(world.Services, async s =>
            {
                var db = s.GetRequiredService<OrbitIdentityContext>();
                var row = await db.Set<TeacherAiDraft>().SingleAsync(x => x.Id == createPage.Draft.Id);
                var legacySources = createPage.Sources.Select(x => new { x.SourceId, x.Version, x.Title, x.PageStart, x.PageEnd }).ToList();
                row.SourcesJson = JsonSerializer.Serialize(legacySources, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                var sections = createPage.Sections.Select((x, i) => i == 0 ? x with { Body = x.Body + " Legacy engine marker [S3]." } : x).ToList();
                row.SectionsJson = JsonSerializer.Serialize(sections, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                await db.SaveChangesAsync();
                return true;
            });
            var legacy = await Studio(services, s => s.GetAsync(world.Teacher, createPage.Draft.Id, default));
            using (var word = WordprocessingDocument.Open(new MemoryStream(new TeacherStudioExport().Word(legacy!)), false))
            {
                var text = word.MainDocumentPart!.Document!.Body!.InnerText;
                Verify.That(legacy is not null && !LessonCitations.HasStableMarkers(legacy.Sources) && !Marker.IsMatch(text) &&
                            text.Contains("Legacy engine marker.") && text.Contains("Approved physics"),
                    "a legacy draft (sources without markers) exports with its markers removed and its sources still listed - nothing re-pointed by guess");
            }
        }

        // ---- The teacher's name: the authenticated teacher's own record, nothing else ----
        if (englishPage is not null)
        {
            var draft = englishPage.Draft;
            Verify.That(await Studio(services, s => s.ResolveTeacherNameAsync(world.Teacher, draft, default)) == "Teacher",
                "the template's teacher name is the signed-in teacher's registered full name");
            Verify.That(await Studio(services, s => s.ResolveTeacherNameAsync(world.OtherTeacher, draft, default)) is null &&
                        await Studio(services, s => s.ResolveTeacherNameAsync(new AiPrincipal(world.TeacherA.ToString(), AiRole.Student, world.SchoolA.ToString()), draft, default)) is null,
                "another teacher, or the same account in another role, gets no name for this draft");
            List<Guid> unlinked = [];
            // No registered teacher record for this account (temporarily unlinked, then restored).
            await Run(world.Services, async s =>
            {
                var db = s.GetRequiredService<OrbitIdentityContext>();
                unlinked = await db.Set<TeacherRecord>().Where(x => x.UserId == world.TeacherA).Select(x => x.Id).ToListAsync();
                foreach (var record in db.Set<TeacherRecord>().Where(x => x.UserId == world.TeacherA)) record.UserId = null;
                await db.SaveChangesAsync();
                return true;
            });
            var fallback = await Studio(services, s => s.ResolveTeacherNameAsync(world.Teacher, draft, default));
            await Run(world.Services, async s =>
            {
                var db = s.GetRequiredService<OrbitIdentityContext>();
                foreach (var record in db.Set<TeacherRecord>().Where(x => unlinked.Contains(x.Id))) record.UserId = world.TeacherA;
                await db.SaveChangesAsync();
                return true;
            });
            Verify.That(fallback == "Test user", "without a registered full name the account's display name is used");
            var values = LessonPreparationTemplate.Values(englishPage with { Sections = englishPage.Sections.Select(x => x.Key == "Outcomes" ? x with { Body = x.Body + " [S1]" } : x).ToList() },
                "Physics", "9", null, teacherName: "Teacher");
            Verify.That(values["TeacherName"] == "Teacher" && values.Values.All(v => !Marker.IsMatch(v)),
                "the template values carry the teacher's name and no citation markers");
        }
    }
}
