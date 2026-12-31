using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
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
using Orbit.Web.Ai.Jobs;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model;
using Orbit.Web.Ai.Video;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>
/// Educational video generation on the AI Job service: script from verified lesson scenes, narration, FFmpeg rendering (real FFmpeg),
/// captions, owner-only streaming, cancellation, recovery and clean-up, for teacher Create lessons and student personal lessons, in Arabic
/// and English. Lesson text comes from the SCRIPTED model; narration from a deterministic test voice, plus one live check with the real
/// Windows English voice when it is installed. Frames are saved for a visual check of Arabic shaping and diagrams.
/// </summary>
internal static class VideoChecks
{
    public static readonly string OutputFolder = @"C:\Projects\ORBIT-Verification\ai-video-20261220\test-videos";
    public static readonly string FrameFolder = @"C:\Projects\ORBIT-Verification\ai-video-20261220\frames";

    /// <summary>A test voice: a quiet tone lasting about one second per 15 characters, written as a real 16-bit WAV file.</summary>
    private sealed class ToneVoice(TimeSpan delay = default) : ISpeechSynthesizer
    {
        public int Calls;
        public bool CanSpeak(string language) => true;
        public async Task SynthesizeAsync(string text, string language, string wavPath, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            if (delay > TimeSpan.Zero) await Task.Delay(delay, ct);
            const int rate = 22050;
            var samples = (int)(rate * Math.Clamp(text.Length / 15.0, 1, 30));
            await using var file = new FileStream(wavPath, FileMode.Create);
            await using var w = new BinaryWriter(file);
            w.Write("RIFF"u8.ToArray()); w.Write(36 + samples * 2); w.Write("WAVEfmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8.ToArray()); w.Write(samples * 2);
            for (var i = 0; i < samples; i++) w.Write((short)(1500 * Math.Sin(2 * Math.PI * 220 * i / rate)));
        }
    }

    /// <summary>The temporary "option C" deployment: an English voice only, Arabic videos silent with captions.</summary>
    private sealed class EnglishOnlyVoice : ISpeechSynthesizer
    {
        private readonly ToneVoice tone = new();
        public bool CanSpeak(string language) => language == "en";
        public Task SynthesizeAsync(string text, string language, string wavPath, CancellationToken ct) =>
            language == "en" ? tone.SynthesizeAsync(text, language, wavPath, ct) : throw new InvalidOperationException("no voice for " + language);
    }

    private sealed class ChargeLog : IAiUsageConfirmation
    {
        public int Count;
        public Task ConfirmSuccessfulUseAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default)
        {
            Interlocked.Increment(ref Count);
            return Task.CompletedTask;
        }
    }

    private static Dictionary<string, string?> Settings(bool silent = false, Dictionary<string, string?>? more = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Orbit:Ai:Video:Enabled"] = "true", ["Orbit:Ai:Video:OutputDirectory"] = OutputFolder, ["Orbit:Ai:Video:AllowSilentVideo"] = silent ? "true" : "false",
            ["Orbit:Ai:Jobs:HeartbeatInterval"] = "00:00:00.200", ["Orbit:Ai:Jobs:StaleAfter"] = "00:00:01", ["Orbit:Ai:Jobs:MaxDuration"] = "00:05:00"
        };
        foreach (var (k, v) in more ?? []) settings[k] = v;
        return settings;
    }

    private static ServiceProvider Build(ChargeLog charges, ISpeechSynthesizer? voice, Dictionary<string, string?> settings) =>
        TestWorld.BuildServices(true, settings, s =>
        {
            Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy());
            Replace<IChatModelProvider>(s, new ScriptedChatProvider());
            Replace<IAiUsageConfirmation>(s, charges);
            if (voice is not null) Replace<ISpeechSynthesizer>(s, voice);
        });

    public static async Task RunAsync(TestWorld world)
    {
        await world.ResetAiTablesAsync();
        if (Directory.Exists(OutputFolder)) Directory.Delete(OutputFolder, recursive: true);
        if (Directory.Exists(FrameFolder)) Directory.Delete(FrameFolder, recursive: true);
        Directory.CreateDirectory(FrameFolder);
        Verify.Section("Educational video: verified script, narration, FFmpeg rendering, captions, owner-only access, cancel, recovery (real FFmpeg)");
        ScriptChecks();

        var (lesson, _, _) = await SeedAsync(world);
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, AiFeature.TeacherLessonStudio, true, default));
        var charges = new ChargeLog();
        var voice = new ToneVoice();
        using var services = Build(charges, voice, Settings());
        var processor = services.GetRequiredService<AiJobProcessor>();
        var storage = services.GetRequiredService<VideoStorage>();
        var teacher = TestWorld.SignedIn(world.TeacherA, "Teacher");
        Task<T> J<T>(IServiceProvider root, Func<AiJobService, Task<T>> work) => Run(root, s => work(s.GetRequiredService<AiJobService>()));
        Task<AiJob> Row(Guid id) => Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiJob>().AsNoTracking().SingleAsync(x => x.Id == id));

        // Two Create lessons from the scripted model (the video needs a saved lesson; Prepare lessons are Word plans, not slides).
        async Task<Guid> Draft(string language, string workflow = "Create") =>
            (await Studio(services, s => s.GenerateAsync(world.Teacher, new TeacherStudioInput
            {
                NodeId = lesson, Topic = "force mass acceleration", Language = language, Workflow = workflow, Strategy = "coop", Format = "pptx"
            }, default))).Id ?? Guid.Empty;
        var english = await Draft("en");
        var arabic = await Draft("ar");
        var prepare = await Draft("en", "Prepare");
        Verify.That(english != Guid.Empty && arabic != Guid.Empty, "two Create lessons (English, Arabic) exist to film");
        JsonElement For(Guid draft) => JsonSerializer.SerializeToElement(new { draftId = draft });

        // ---- English teacher video ----
        var chargesBefore = charges.Count;
        var submitted = await J(services, s => s.SubmitAsync(teacher, TeacherLessonVideoJobHandler.KindName, "video-key-en01", For(english), default));
        var jobId = submitted.Job?.Id ?? Guid.Empty;
        await processor.RunAsync(jobId, default);
        var done = await Row(jobId);
        var probe = await services.GetRequiredService<FfmpegTool>().ProbeAsync(storage.VideoPath(done.ResultId), default);
        var captions = storage.Exists(done.ResultId) ? await File.ReadAllTextAsync(storage.CaptionsPath(done.ResultId)) : "";
        Verify.That(submitted.Status == "Queued" && done is { Status: "Completed", Progress: 100 } && storage.Exists(done.ResultId),
            $"a teacher lesson video job completes and its files are in place (status {done.Status}, outcome {done.Outcome})");
        Verify.That(probe is { Seconds: > 5 } p && p.Streams.Contains("video") && p.Streams.Contains("audio") && p.Streams.Contains("subtitle"),
            $"the MP4 has video, narration audio and a caption track ({probe?.Seconds:0.0} s, streams {string.Join(",", probe?.Streams ?? [])})");
        Verify.That(captions.StartsWith("WEBVTT") && captions.Contains("-->") && !captions.Contains("[S1]") && captions.Contains("Newton", StringComparison.OrdinalIgnoreCase),
            "WebVTT captions follow the narration, without citation markers");
        Verify.That(charges.Count == chargesBefore, "making a video from a saved lesson makes no model call and charges nothing");
        Verify.That((await J(services, s => s.GetAsync(teacher, jobId, default)))?.ResultUrl == $"/ai/videos/{done.ResultId}", "the finished job links to the video");
        await Frame(storage.VideoPath(done.ResultId), "teacher-en-3s.png", 3);
        await Frame(storage.VideoPath(done.ResultId), "teacher-en-mid.png", (probe?.Seconds ?? 10) / 2);

        // ---- Arabic teacher video ----
        var arabicJob = (await J(services, s => s.SubmitAsync(teacher, TeacherLessonVideoJobHandler.KindName, "video-key-ar01", For(arabic), default))).Job!.Id;
        await processor.RunAsync(arabicJob, default);
        var arabicDone = await Row(arabicJob);
        var arabicCaptions = storage.Exists(arabicDone.ResultId) ? await File.ReadAllTextAsync(storage.CaptionsPath(arabicDone.ResultId)) : "";
        Verify.That(arabicDone.Status == "Completed" && arabicCaptions.Any(ch => ch is >= '\u0600' and <= '\u06FF'),
            $"an Arabic lesson becomes an Arabic video with Arabic captions (status {arabicDone.Status}/{arabicDone.Outcome})");
        await Frame(storage.VideoPath(arabicDone.ResultId), "teacher-ar-3s.png", 3);
        await Frame(storage.VideoPath(arabicDone.ResultId), "teacher-ar-mid.png", 12);

        // ---- Authorization and input checks ----
        var otherTeacher = TestWorld.SignedIn(world.TeacherA2, "Teacher");
        Verify.That((await J(services, s => s.SubmitAsync(otherTeacher, TeacherLessonVideoJobHandler.KindName, "video-key-ot01", For(english), default))).Status == "NotFound" &&
                    (await J(services, s => s.SubmitAsync(teacher, TeacherLessonVideoJobHandler.KindName, "video-key-pr01", For(prepare), default))).Status == "Invalid" &&
                    (await J(services, s => s.SubmitAsync(TestWorld.SignedIn(world.StudentA, "Student"), TeacherLessonVideoJobHandler.KindName, "video-key-st01", For(english), default))).Status == "NotFound",
            "another teacher cannot film this teacher's lesson, a Prepare (Word) plan is not filmed, and a student cannot use the teacher kind");
        var owner = await Serve(services, teacher, done.ResultId);
        var stranger = await Serve(services, otherTeacher, done.ResultId);
        var asStudent = await Serve(services, TestWorld.SignedIn(world.TeacherA, "Student"), done.ResultId);
        Verify.That(owner.Video is PhysicalFileResult { EnableRangeProcessing: true, ContentType: "video/mp4" } && owner.Captions is PhysicalFileResult &&
                    stranger.Video is NotFoundResult && stranger.Captions is NotFoundResult && asStudent.Video is NotFoundResult,
            "only the owner can stream the video (with seeking) and read its captions; anyone else gets 404");
        using (var off = Build(charges, voice, Settings(more: new() { ["Orbit:Ai:Video:Enabled"] = "false" })))
        {
            Verify.That((await J(off, s => s.SubmitAsync(teacher, TeacherLessonVideoJobHandler.KindName, "video-key-off1", For(english), default))).Status == "NotFound" &&
                        (await Serve(off, teacher, done.ResultId)).Video is NotFoundResult,
                "with video switched off nothing can be submitted or streamed");
        }

        // ---- No voice for the language ----
        using (var noVoice = Build(charges, null, Settings()))
        {
            var refusedJob = (await J(noVoice, s => s.SubmitAsync(teacher, TeacherLessonVideoJobHandler.KindName, "video-key-nv01", For(arabic), default))).Job!.Id;
            await noVoice.GetRequiredService<AiJobProcessor>().RunAsync(refusedJob, default);
            var refused = await Row(refusedJob);
            Verify.That(refused is { Status: "Failed", Outcome: "NarrationUnavailable" } && !storage.Exists(refused.ResultId),
                $"without a voice for the lesson's language the job fails clearly (NarrationUnavailable) instead of producing a silent video ({refused.Outcome})");
        }
        using (var silent = Build(charges, null, Settings(silent: true)))
        {
            var silentJob = (await J(silent, s => s.SubmitAsync(teacher, TeacherLessonVideoJobHandler.KindName, "video-key-sl01", For(arabic), default))).Job!.Id;
            await silent.GetRequiredService<AiJobProcessor>().RunAsync(silentJob, default);
            var silentDone = await Row(silentJob);
            Verify.That(silentDone.Status == "Completed" && storage.Exists(silentDone.ResultId),
                "when the deployment allows it, a silent captioned video is made instead");
            Verify.That(silentDone.Outcome == "Silent" && File.Exists(storage.CaptionsPath(silentDone.ResultId)) &&
                        (await File.ReadAllTextAsync(storage.CaptionsPath(silentDone.ResultId))).Any(ch => ch is >= '\u0600' and <= '\u06FF'),
                $"a silent video is recorded as such (outcome {silentDone.Outcome}, not Ok) and keeps its Arabic captions");
        }
        using (var optionC = Build(charges, new EnglishOnlyVoice(), Settings(silent: true)))
        {
            var silentArabicJob = (await J(optionC, s => s.SubmitAsync(teacher, TeacherLessonVideoJobHandler.KindName, "video-key-oc01", For(arabic), default))).Job!.Id;
            var narratedEnglishJob = (await J(optionC, s => s.SubmitAsync(teacher, TeacherLessonVideoJobHandler.KindName, "video-key-oc02", For(english), default))).Job!.Id;
            await optionC.GetRequiredService<AiJobProcessor>().RunAsync(silentArabicJob, default);
            await optionC.GetRequiredService<AiJobProcessor>().RunAsync(narratedEnglishJob, default);
            var (silentArabicDone, narratedEnglishDone) = (await Row(silentArabicJob), await Row(narratedEnglishJob));
            Verify.That(silentArabicDone is { Status: "Completed", Outcome: "Silent" } && narratedEnglishDone is { Status: "Completed", Outcome: "Ok" },
                $"with an English voice only, Arabic videos are made silent (labelled) while English stays narrated ({silentArabicDone.Outcome}/{narratedEnglishDone.Outcome})");
        }

        // ---- Cancellation while narrating ----
        using (var slow = Build(charges, new ToneVoice(TimeSpan.FromSeconds(1)), Settings()))
        {
            var slowJob = (await J(slow, s => s.SubmitAsync(teacher, TeacherLessonVideoJobHandler.KindName, "video-key-cn01", For(english), default))).Job!.Id;
            var slowRow = await Row(slowJob);
            var running = slow.GetRequiredService<AiJobProcessor>().RunAsync(slowJob, default);
            for (var i = 0; i < 50 && (await Row(slowJob)).Stage != "Narration"; i++) await Task.Delay(100);
            await J(slow, s => s.CancelAsync(teacher, slowJob, default));
            await running;
            var stopped = await Row(slowJob);
            Verify.That(stopped.Status == "Cancelled" && !storage.Exists(slowRow.ResultId) && !Directory.Exists(storage.WorkFolder(slowRow.ResultId)),
                $"a video cancelled while narrating stops, leaves no video and no work files ({stopped.Status})");
        }

        // ---- Recovery and clean-up ----
        await Run(world.Services, async s => await s.GetRequiredService<OrbitIdentityContext>().Database.ExecuteSqlRawAsync(
            "UPDATE ai.AiJobs SET Status='Running', HeartbeatAt=DATEADD(MINUTE,-10,SYSDATETIMEOFFSET()), FinishedAt=NULL WHERE Id={0}", jobId));
        var callsBefore = voice.Calls;
        await processor.RecoverAsync(default);
        Verify.That((await Row(jobId)).Status == "Completed" && voice.Calls == callsBefore,
            "a video job interrupted after its files were written is completed by recovery without rendering again");
        await Run(world.Services, async s => await s.GetRequiredService<OrbitIdentityContext>().Database.ExecuteSqlRawAsync(
            "UPDATE ai.AiJobs SET FinishedAt=DATEADD(DAY,-40,SYSDATETIMEOFFSET()) WHERE Id={0}", arabicJob));
        await processor.RecoverAsync(default);
        Verify.That(!storage.Exists(arabicDone.ResultId) &&
                    !await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiJob>().AnyAsync(x => x.Id == arabicJob)),
            "an expired video job is deleted together with its video files (no orphan files)");

        await StudentVideoAsync(world, charges);
        await LiveVoiceAsync(world, lesson, charges);
        await SampleFramesAsync(services);
        ControllerChecks();
    }

    /// <summary>
    /// A fixed sample lesson (test text, not textbook content) in Arabic and English with every visual kind, rendered by the real pipeline.
    /// One frame per scene, taken when the scene is fully revealed, is saved for a visual check (Arabic shaping and direction, diagrams).
    /// </summary>
    private static async Task SampleFramesAsync(IServiceProvider services)
    {
        var notes = new SlideNotes(5, []);
        LessonDeckSpec Sample(bool ar) => new(new DeckMeta(ar ? "القانون الثاني لنيوتن" : "Newton's second law", "Physics", "9", ar ? "ar" : "en", 45, "Official"),
        [
            new SlideSpec(SlideLayout.Title, notes, Title: new TitleContent(ar ? "القانون الثاني لنيوتن" : "Newton's second law", ar ? "الفيزياء · الصف التاسع" : "Physics · Grade 9",
                ar ? "لماذا تتسارع العربة الخفيفة أكثر من الثقيلة؟" : "Why does a light cart speed up more than a heavy one?", "book-open")),
            new SlideSpec(SlideLayout.Flowchart, notes, Flowchart: new FlowchartContent(ar ? "من القوة إلى التسارع" : "From force to acceleration",
                ar ? [new("قوة محصلة"), new("كتلة الجسم"), new("التسارع")] : [new("Net force"), new("Mass of the body"), new("Acceleration")],
                ar ? ["تؤثر في", "تحدد"] : ["acts on", "gives"])),
            new SlideSpec(SlideLayout.WorkedExample, notes, WorkedExample: new WorkedExampleContent(ar ? "مثال محلول" : "Worked example",
                ar ? "m = 2 kg ، F = 6 N" : "m = 2 kg, F = 6 N", "a",
                [new WorkedStep(ar ? "نستخدم العلاقة:" : "Use the relation:"), new WorkedStep("a = F / m", true), new WorkedStep("a = 6 / 2 = 3 m/s²", true)], "3 m/s²")),
            new SlideSpec(SlideLayout.ConceptTable, notes, ConceptTable: new ConceptTableContent(ar ? "الكميات ووحداتها" : "Quantities and units", "",
                ar ? [["الكمية", "الرمز", "الوحدة"], ["القوة", "F", "N"], ["الكتلة", "m", "kg"], ["التسارع", "a", "m/s²"]]
                   : [["Quantity", "Symbol", "Unit"], ["Force", "F", "N"], ["Mass", "m", "kg"], ["Acceleration", "a", "m/s²"]], CalloutFormula: "F = m × a"))
        ]);
        var renderer = services.GetRequiredService<IServiceScopeFactory>().CreateScope().ServiceProvider.GetRequiredService<LessonVideoRenderer>();
        var storage = services.GetRequiredService<VideoStorage>();
        foreach (var ar in new[] { true, false })
        {
            var script = VideoScriptBuilder.Build(Sample(ar), 24, 1200);
            var id = Guid.NewGuid();
            var result = await renderer.RenderAsync(id, script, new NoProgress(), default);
            Verify.That(result.Succeeded, $"the {(ar ? "Arabic" : "English")} sample lesson (title, flowchart, worked example, table) renders ({result.Outcome})");
            if (!result.Succeeded) continue;
            // Scene ends, from the same timing the renderer used (the test voice lasts text length / 15 seconds).
            var seconds = script.Scenes.Select(s => (double?)Math.Clamp(s.Narration.Length / 15.0, 1, 30)).ToList();
            var timings = VideoComposer.Timings(script, seconds);
            for (var i = 0; i < timings.Count; i++)
                await Frame(storage.VideoPath(id), $"sample-{(ar ? "ar" : "en")}-{i + 1}-{script.Scenes[i].Visual.ToString().ToLowerInvariant()}.png", timings[i].Start + timings[i].Duration - 0.7);
            var samples = Path.Combine(FrameFolder, "..", "samples");
            Directory.CreateDirectory(samples);
            File.Copy(storage.VideoPath(id), Path.Combine(samples, $"sample-{(ar ? "ar" : "en")}.mp4"), true);
            File.Copy(storage.CaptionsPath(id), Path.Combine(samples, $"sample-{(ar ? "ar" : "en")}.vtt"), true);
            storage.Delete(id);
        }
    }

    private sealed class NoProgress : IAiJobProgress
    {
        public Task ReportAsync(int percent, string stage, CancellationToken ct) => Task.CompletedTask;
    }

    /// <summary>The script is built only from visible, verified scene text; notes and answers are never narrated.</summary>
    private static void ScriptChecks()
    {
        var notes = new SlideNotes(5, ["SECRET TEACHING STEP"], "Check?", "Misconception", ["MODEL ANSWER 42"]);
        var deck = new LessonDeckSpec(new DeckMeta("Forces", "Physics", "9", "en", 45, "Official"),
        [
            new SlideSpec(SlideLayout.WorkedExample, notes, WorkedExample: new WorkedExampleContent("Example", "m = 2 kg, F = 6 N [S1]", "a",
                [new WorkedStep("a = F / m", true), new WorkedStep("a = 6 / 2 = 3 m/s²", true)], "3 m/s² [S1]")),
            new SlideSpec(SlideLayout.Assessment, notes, Assessment: new AssessmentContent("Check", [new AssessmentQuestion("What is the unit of force?")])),
            new SlideSpec(SlideLayout.Flowchart, notes, Flowchart: new FlowchartContent("Steps", [new("Force"), new("Mass"), new("Acceleration")], ["divide", "gives"]))
        ]);
        var script = VideoScriptBuilder.Build(deck, 24, 1200);
        var all = string.Join(" | ", script.Scenes.Select(s => s.Narration));
        Verify.That(!all.Contains("SECRET") && !all.Contains("MODEL ANSWER") && !all.Contains("[S1]"),
            "narration uses only the visible scene text: no teacher notes, no model answers, no citation markers");
        Verify.That(all.Contains("a equals F divided by m") && script.Scenes[0].Items.Count(i => i.IsFormula) >= 2 && script.Scenes[0].Items[0].Text.Contains("Given"),
            "equations are shown as written and read aloud in words (\"a equals F divided by m\")");
        Verify.That(script.Scenes[2].Visual == VideoVisual.Flow && script.Scenes[2].Items.Count == 3 && script.Scenes[2].FlowEdges.Count == 2 &&
                    script.Scenes[2].Items.Select(i => i.Start).SequenceEqual(script.Scenes[2].Items.Select(i => i.Start).Order()),
            "a flowchart scene keeps its boxes and arrow labels, revealed in the order they are spoken");
        Verify.That(VideoScriptBuilder.Spoken("F = m × a", arabic: true) == "F يساوي m في a", "Arabic narration reads equations with Arabic words");
        var ass = VideoComposer.Ass(script, VideoComposer.Timings(script, script.Scenes.Select(_ => (double?)4).ToList()), 1280, 720, "Arial");
        Verify.That(ass.Contains("\\p1") && ass.Contains("\\fscx80\\fscy80\\t(") && !ass.Contains("{S1}") && ass.Contains("Encoding"),
            "the composition draws shapes (boxes, arrows), scales equations in, and never lets lesson text act as a formatting tag");
        var shortHeading = VideoComposer.Heading("Newton's second law");
        var longHeading = VideoComposer.Heading("الوحدات الأساسية والوحدات المشتقة في النظام الدولي للوحدات المستخدمة في القياس");
        var hugeHeading = VideoComposer.Heading(string.Join(' ', Enumerable.Repeat("measurement units and quantities", 8)));
        Verify.That(shortHeading is { Size: null, Y: 28 } && !shortHeading.Text.Contains("\\N") &&
                    longHeading.Size == 30 && longHeading.Text.Split("\\N").Length == 2 &&
                    hugeHeading.Text.Split("\\N").Length == 2 && hugeHeading.Text.EndsWith('…'),
            "a scene heading always fits the header band: one line at full size, a long one on two smaller lines, never three (live bug 2026-12-21)");
        var silentAss = VideoComposer.Ass(script, VideoComposer.Timings(script, script.Scenes.Select(_ => (double?)null).ToList()), 1280, 720, "Arial", narrated: false);
        var label = VideoComposer.SilentLabel(script.Language);
        Verify.That(!ass.Contains(label) && silentAss.Split('\n').Count(line => line.StartsWith("Dialogue:") && line.Contains(label)) == script.Scenes.Count &&
                    VideoComposer.SilentLabel("ar") == "بدون تعليق صوتي" && VideoComposer.SilentLabel("en") == "No narration",
            "a video without narration says so on every scene (\"بدون تعليق صوتي\" / \"No narration\"); a narrated one does not");
        Verify.That(VideoComposer.IsolateLatinRuns("الجواب: 3 m/s²") == "الجواب: \u20663 m/s²\u2069" &&
                    VideoComposer.IsolateLatinRuns("سطر\\Nآخر") == "سطر\\Nآخر",
            "in Arabic text a mixed Latin/number run keeps its own order (\"3 m/s²\" is not shown as \"m/s² 3\"); line breaks are untouched");
        var injected = VideoComposer.Wrap("x {\\pos(0,0)} y", 40);
        Verify.That(!injected.Contains('{') && !injected.Contains("\\pos"), "braces and backslashes in lesson text are neutralised before they reach the renderer");
    }

    /// <summary>A student's personal lesson (with a flowchart and a table) becomes a video for that student only.</summary>
    private static async Task StudentVideoAsync(TestWorld world, ChargeLog charges)
    {
        await world.ResetAiTablesAsync();
        var (_, subject, _, _, _) = await StudentAiLearningChecks.SeedAsync(world);
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, AiFeature.StudentLearning, true, default));
        using var services = Build(charges, new ToneVoice(), Settings());
        var storage = services.GetRequiredService<VideoStorage>();
        var (roleId, created) = await GrantStudentRole(world);
        try
        {
            var me = TestWorld.SignedIn(world.IndependentStudent, "Student");
            var started = await Run(services, s => s.GetRequiredService<StudentAiLearningService>().StartLessonAsync(world.Independent, subject, "force mass acceleration", "Smart", "en", "standard", default));
            var input = JsonSerializer.SerializeToElement(new { sessionId = started.SessionId });
            var other = await Run(services, s => s.GetRequiredService<AiJobService>().SubmitAsync(TestWorld.SignedIn(world.StudentA, "Student"), StudentLessonVideoJobHandler.KindName, "svideo-key-ot1", input, default));
            var job = await Run(services, s => s.GetRequiredService<AiJobService>().SubmitAsync(me, StudentLessonVideoJobHandler.KindName, "svideo-key-001", input, default));
            await services.GetRequiredService<AiJobProcessor>().RunAsync(job.Job!.Id, default);
            var row = await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiJob>().AsNoTracking().SingleAsync(x => x.Id == job.Job.Id));
            Verify.That(started.Status == "LessonReady" && other.Status == "NotFound" && row.Status == "Completed" && storage.Exists(row.ResultId),
                $"a student's personal lesson becomes that student's video; another student cannot film it ({row.Status}/{row.Outcome})");
            var probe = await services.GetRequiredService<FfmpegTool>().ProbeAsync(storage.VideoPath(row.ResultId), default);
            Verify.That(probe is { Seconds: > 5 }, $"the student video is a real video ({probe?.Seconds:0.0} s)");
            Verify.That((await Serve(services, me, row.ResultId)).Video is PhysicalFileResult &&
                        (await Serve(services, TestWorld.SignedIn(world.StudentA, "Student"), row.ResultId)).Video is NotFoundResult,
                "the student streams their own lesson video; another student gets 404");
        }
        finally { await RevokeStudentRole(world, roleId, created); }
    }

    /// <summary>The real Windows English voice (SAPI), when installed: real narration, real timing.</summary>
    private static async Task LiveVoiceAsync(TestWorld world, Guid lesson, ChargeLog charges)
    {
        if (!OperatingSystem.IsWindows()) { Console.WriteLine("  SKIP  live SAPI voice: not Windows"); return; }
        await world.ResetAiTablesAsync();
        var (seeded, _, _) = await SeedAsync(world);
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, AiFeature.TeacherLessonStudio, true, default));
        using var services = Build(charges, null, Settings(more: new()
        {
            ["Orbit:Ai:Video:Voices:en:Engine"] = "sapi", ["Orbit:Ai:Video:Voices:en:VoiceName"] = "Microsoft Zira Desktop"
        }));
        var draft = (await Studio(services, s => s.GenerateAsync(world.Teacher, new TeacherStudioInput
        { NodeId = seeded, Topic = "force mass acceleration", Language = "en", Workflow = "Create", Strategy = "coop", Format = "pptx" }, default))).Id!.Value;
        var teacher = TestWorld.SignedIn(world.TeacherA, "Teacher");
        var job = await Run(services, s => s.GetRequiredService<AiJobService>().SubmitAsync(teacher, TeacherLessonVideoJobHandler.KindName, "video-key-live1",
            JsonSerializer.SerializeToElement(new { draftId = draft }), default));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await services.GetRequiredService<AiJobProcessor>().RunAsync(job.Job!.Id, default);
        watch.Stop();
        var row = await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiJob>().AsNoTracking().SingleAsync(x => x.Id == job.Job.Id));
        var storage = services.GetRequiredService<VideoStorage>();
        var probe = storage.Exists(row.ResultId) ? await services.GetRequiredService<FfmpegTool>().ProbeAsync(storage.VideoPath(row.ResultId), default) : null;
        Verify.That(row.Status == "Completed" && probe is { Seconds: > 10 },
            $"live: the installed English Windows voice narrates a real lesson video ({row.Status}/{row.Outcome}/{row.ErrorCode}, {probe?.Seconds:0} s video, rendered in {watch.Elapsed.TotalSeconds:0} s)");
        if (storage.Exists(row.ResultId))
        {
            Directory.CreateDirectory(Path.Combine(FrameFolder, "..", "samples"));
            File.Copy(storage.VideoPath(row.ResultId), Path.Combine(FrameFolder, "..", "samples", "teacher-en-live-voice.mp4"), true);
            File.Copy(storage.CaptionsPath(row.ResultId), Path.Combine(FrameFolder, "..", "samples", "teacher-en-live-voice.vtt"), true);
        }
    }

    private static void ControllerChecks()
    {
        var controller = typeof(LessonVideosController);
        Verify.That(controller.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true)
                        .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Any(a => a.Roles == "Teacher,Student"),
            "the video endpoints are teacher/student only");
    }

    /// <summary>Calls the streaming endpoints as a given user.</summary>
    private static async Task<(IActionResult Video, IActionResult Captions)> Serve(IServiceProvider root, ClaimsPrincipal user, Guid id)
    {
        await using var scope = root.CreateAsyncScope();
        var s = scope.ServiceProvider;
        var controller = new LessonVideosController(s.GetRequiredService<OrbitIdentityContext>(), s.GetRequiredService<VideoStorage>(),
            s.GetRequiredService<AiFeatureGate>(), s.GetRequiredService<IOptions<VideoOptions>>())
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } } };
        return (await controller.Video(id, default), await controller.Captions(id, default));
    }

    /// <summary>Saves one frame of a video as PNG for a visual check.</summary>
    private static async Task Frame(string video, string name, double second)
    {
        if (!File.Exists(video)) return;
        var start = new System.Diagnostics.ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var a in new[] { "-y", "-v", "error", "-ss", second.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), "-i", video, "-frames:v", "1", Path.Combine(FrameFolder, name) })
            start.ArgumentList.Add(a);
        using var p = System.Diagnostics.Process.Start(start)!;
        await p.WaitForExitAsync();
    }

    private static Task<(Guid RoleId, bool Created)> GrantStudentRole(TestWorld world) => Run(world.Services, async s =>
    {
        var db = s.GetRequiredService<OrbitIdentityContext>();
        var role = await db.Roles.SingleOrDefaultAsync(r => r.Name == "Student");
        var created = role is null;
        role ??= new Microsoft.AspNetCore.Identity.IdentityRole<Guid>("Student") { Id = Guid.NewGuid(), NormalizedName = "STUDENT", ConcurrencyStamp = Guid.NewGuid().ToString("N") };
        if (created) db.Roles.Add(role);
        db.UserRoles.Add(new Microsoft.AspNetCore.Identity.IdentityUserRole<Guid> { UserId = world.IndependentStudent, RoleId = role.Id });
        await db.SaveChangesAsync();
        return (role.Id, created);
    });

    private static Task RevokeStudentRole(TestWorld world, Guid roleId, bool created) => Run(world.Services, async s =>
    {
        var db = s.GetRequiredService<OrbitIdentityContext>();
        await db.UserRoles.Where(x => x.UserId == world.IndependentStudent && x.RoleId == roleId).ExecuteDeleteAsync();
        if (created) await db.Roles.Where(x => x.Id == roleId).ExecuteDeleteAsync();
        return 0;
    });
}
