using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Ai.Jobs;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model;
using Orbit.Web.Ai.Video;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>
/// Real narration with the local Piper engine (Arabic: ar_JO-kareem, evaluation only; English: en_US-ljspeech, public domain):
/// scientific speech normalisation, the licence guard, Arabic and English lesson videos through the AI Job service, cancellation while
/// Piper is speaking, and complete sample lessons with CPU, memory, time and size measured. Needs the Piper tools folder; skipped without it.
/// Sample lesson text is written by ORBIT for this test (correct physics, not textbook content).
/// </summary>
internal static class PiperChecks
{
    public const string Tools = @"C:\Projects\ORBIT-tools\piper-2023.11.14-2";
    public static readonly string Samples = @"C:\Projects\ORBIT-Verification\ai-video-20261220\piper-samples";

    /// <summary>The voice settings used for every Piper run (the same values a deployment would configure).</summary>
    public static Dictionary<string, string?> VoiceSettings() => new()
    {
        ["Orbit:Ai:Video:Voices:ar:Engine"] = "piper", ["Orbit:Ai:Video:Voices:ar:ExecutablePath"] = Path.Combine(Tools, "engine", "piper", "piper.exe"),
        ["Orbit:Ai:Video:Voices:ar:ModelPath"] = Path.Combine(Tools, "voices", "ar_JO-kareem-low.onnx"),
        ["Orbit:Ai:Video:Voices:ar:LengthScale"] = "0.75", ["Orbit:Ai:Video:Voices:ar:SentenceSilence"] = "0.35",
        ["Orbit:Ai:Video:Voices:ar:ClearedForCommercialUse"] = "false",
        ["Orbit:Ai:Video:Voices:en:Engine"] = "piper", ["Orbit:Ai:Video:Voices:en:ExecutablePath"] = Path.Combine(Tools, "engine", "piper", "piper.exe"),
        ["Orbit:Ai:Video:Voices:en:ModelPath"] = Path.Combine(Tools, "voices", "en_US-ljspeech-medium.onnx"),
        ["Orbit:Ai:Video:Voices:en:LengthScale"] = "1.1", ["Orbit:Ai:Video:Voices:en:SentenceSilence"] = "0.35",
        ["Orbit:Ai:Video:Voices:en:ClearedForCommercialUse"] = "true"
    };

    public static async Task RunAsync(TestWorld world)
    {
        Verify.Section("Piper narration: scientific speech, licence guard, real Arabic and English videos, cancellation, performance");
        SpeechChecks();
        GuardChecks();
        if (!File.Exists(Path.Combine(Tools, "engine", "piper", "piper.exe")))
        {
            Console.WriteLine("  SKIP  real Piper narration: the Piper tools folder is not on this machine");
            return;
        }
        // Only the working store is cleared; the review page and notes kept next to the samples stay.
        if (Directory.Exists(Path.Combine(Samples, "store"))) Directory.Delete(Path.Combine(Samples, "store"), recursive: true);
        Directory.CreateDirectory(Samples);
        await StudentArabicJobAsync(world);
        await CancelWhileSpeakingAsync(world);
        var report = new List<string> { "language,scenes,video_seconds,narration_wall_s,render_wall_s,total_wall_s,piper_peak_mb,ffmpeg_peak_mb,piper_cpu_s,ffmpeg_cpu_s,mp4_kb,vtt_kb" };
        foreach (var arabic in new[] { true, false }) report.Add(await SampleLessonAsync(arabic));
        await File.WriteAllLinesAsync(Path.Combine(Samples, "performance.csv"), report);
        foreach (var line in report) Console.WriteLine("  PERF  " + line);
    }

    /// <summary>What the voices actually receive for typical lesson lines (measured problems: units spelled as letters, "=" skipped in Arabic).</summary>
    private static void SpeechChecks()
    {
        Verify.That(SpokenScience.Read("The force is 6 N and the mass is 2.5 kg.", false) == "The force is 6 newtons and the mass is 2.5 kilograms." &&
                    SpokenScience.Read("a = 6 / 2 = 3 m/s²", false) == "a equals 6 divided by 2 equals 3 metres per second squared" &&
                    SpokenScience.Read("72 km/h = 20 m/s", false) == "72 kilometres per hour equals 20 metres per second" &&
                    SpokenScience.Read("1 N", false) == "1 newton" &&
                    SpokenScience.Read("1 N = 1 kg·m/s²", false) == "1 newton equals 1 kilogram metre per second squared",
            "English: units after numbers are read as words (singular for 1), operators as words");
        Verify.That(SpokenScience.Read("F = m × a", false) == "F equals m times a" && SpokenScience.Read("a = F / m", false) == "a equals F divided by m" &&
                    !SpokenScience.Read("F = m × a", false).Contains("metres"),
            "the mass symbol in a formula is never read as \"metres\" (units are recognised only after a number)");
        Verify.That(SpokenScience.Read("Δt = 3 s", false) == "delta t equals 3 seconds" && SpokenScience.Read("E ≈ 9.8 J", false) == "E is about 9.8 joules",
            "Δ and ≈ are spoken (Δt was merged into \"deltat\" by the voice)");
        Verify.That(SpokenScience.Read("القوة 6 N والكتلة 2.5 kg", true) == "القوة 6 نيوتن والكتلة 2.5 كيلوغرام" &&
                    SpokenScience.Read("a = 6 / 2 = 3 m/s²", true) == "a يساوي 6 مقسوما على 2 يساوي 3 متر لكل ثانية تربيع" &&
                    SpokenScience.Read("F = m × a", true) == "F يساوي m في a",
            "Arabic: units become Arabic words and «=»/«×» are spoken (the Arabic voice skipped them); Latin symbols keep their letter names");
        Verify.That(SpokenScience.Read("الفيزياء · الصف التاسع", true) == "الفيزياء، الصف التاسع" &&
                    SpokenScience.Read("Physics · Grade 9", false) == "Physics, Grade 9",
            "a \"·\" between words is a pause, not a multiplication (the title was read «الفيزياء ضرب الصف التاسع»)");
        Verify.That(SpokenScience.Read("أستخدم الوحدات: N و kg و m/s²", true) == "أستخدم الوحدات: N و كيلوغرام و متر لكل ثانية تربيع" &&
                    SpokenScience.Read("Use SI units: N, kg and m/s².", false) == "Use SI units: N, kilograms and metres per second squared.",
            "units written on their own are read as unit names (m/s² was read \"m divided by s squared\"); a lone single letter stays a symbol");
    }

    /// <summary>A voice not cleared for commercial use works only for evaluation (Development, the isolated test environment).</summary>
    private static void GuardChecks()
    {
        bool Speaks(string environment, bool cleared)
        {
            var options = Options.Create(new VideoOptions { Voices = new() { ["ar"] = new VoiceOptions
            {
                Engine = "piper", ExecutablePath = Path.Combine(Tools, "engine", "piper", "piper.exe"), ModelPath = Path.Combine(Tools, "voices", "ar_JO-kareem-low.onnx"),
                ClearedForCommercialUse = cleared
            } } });
            return new ConfiguredSpeechSynthesizer(options, new TestEnvironment { EnvironmentName = environment }, NullLogger<ConfiguredSpeechSynthesizer>.Instance).CanSpeak("ar");
        }
        if (!File.Exists(Path.Combine(Tools, "voices", "ar_JO-kareem-low.onnx"))) { Console.WriteLine("  SKIP  licence guard: voice file absent"); return; }
        Verify.That(!Speaks("Production", false) && !Speaks("Staging", false) && Speaks("Development", false) && Speaks("AreaMigrationTest", false) &&
                    Speaks("Production", true),
            "licence guard: an evaluation-only voice is refused outside Development/test; a cleared voice works in Production");
    }

    /// <summary>A student's Arabic personal lesson becomes a video with REAL Arabic narration through the job service.</summary>
    private static async Task StudentArabicJobAsync(TestWorld world)
    {
        await world.ResetAiTablesAsync();
        var (_, subject, _, _, _) = await StudentAiLearningChecks.SeedAsync(world);
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, AiFeature.StudentLearning, true, default));
        using var services = Build(new() { ["Orbit:Ai:Video:OutputDirectory"] = Path.Combine(Samples, "store") });
        var role = await GrantStudentRole(world);
        try
        {
            var me = TestWorld.SignedIn(world.IndependentStudent, "Student");
            var started = await Run(services, s => s.GetRequiredService<StudentAiLearningService>().StartLessonAsync(world.Independent, subject, "force mass acceleration", "Smart", "ar", "standard", default));
            var job = await Run(services, s => s.GetRequiredService<AiJobService>().SubmitAsync(me, StudentLessonVideoJobHandler.KindName, "piper-student-ar1",
                JsonSerializer.SerializeToElement(new { sessionId = started.SessionId }), default));
            var watch = Stopwatch.StartNew();
            await services.GetRequiredService<AiJobProcessor>().RunAsync(job.Job!.Id, default);
            watch.Stop();
            var row = await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiJob>().AsNoTracking().SingleAsync(x => x.Id == job.Job.Id));
            var storage = services.GetRequiredService<VideoStorage>();
            var probe = storage.Exists(row.ResultId) ? await services.GetRequiredService<FfmpegTool>().ProbeAsync(storage.VideoPath(row.ResultId), default) : null;
            var vtt = storage.Exists(row.ResultId) ? await File.ReadAllTextAsync(storage.CaptionsPath(row.ResultId)) : "";
            var cueLines = vtt.Split('\n').Select(l => l.TrimEnd('\r'))
                .Where(l => l.Trim().Length > 0 && !l.StartsWith("WEBVTT") && !l.Contains("-->") && !int.TryParse(l.Trim(), out _)).ToList();
            Verify.That(cueLines.Count > 0 && cueLines.All(l => l.StartsWith('\u200F')),
                "every Arabic caption starts with a right-to-left mark, so captions that begin with a symbol are still read right to left");
            Verify.That(started.Status == "LessonReady" && row.Status == "Completed" && probe is { Seconds: > 10 } && vtt.Any(c => c is >= '\u0600' and <= '\u06FF'),
                $"a student's Arabic lesson becomes a video narrated by the real Arabic voice, through the job service ({row.Status}/{row.Outcome}, " +
                $"{probe?.Seconds:0} s video in {watch.Elapsed.TotalSeconds:0} s)");
            if (storage.Exists(row.ResultId))
            {
                File.Copy(storage.VideoPath(row.ResultId), Path.Combine(Samples, "student-lesson-ar-job.mp4"), true);
                File.Copy(storage.CaptionsPath(row.ResultId), Path.Combine(Samples, "student-lesson-ar-job.vtt"), true);
            }
        }
        finally { await RevokeStudentRole(world, role); }
    }

    /// <summary>Cancelling while Piper is speaking stops the Piper process, leaves no files and no running process.</summary>
    private static async Task CancelWhileSpeakingAsync(TestWorld world)
    {
        using var services = Build(new() { ["Orbit:Ai:Video:OutputDirectory"] = Path.Combine(Samples, "store") });
        var renderer = services.CreateScope().ServiceProvider.GetRequiredService<LessonVideoRenderer>();
        var storage = services.GetRequiredService<VideoStorage>();
        var script = VideoScriptBuilder.Build(Lesson(arabic: true), 24, 1200);
        var id = Guid.NewGuid();
        using var cancel = new CancellationTokenSource();
        var render = renderer.RenderAsync(id, script, new Stage(stage => { if (stage == "Narration") cancel.CancelAfter(TimeSpan.FromMilliseconds(400)); }), cancel.Token);
        var cancelled = false;
        try { await render; } catch (OperationCanceledException) { cancelled = true; }
        await Task.Delay(500);
        Verify.That(cancelled && !storage.Exists(id) && !Directory.Exists(storage.WorkFolder(id)) && Process.GetProcessesByName("piper").Length == 0,
            "cancelling while Piper speaks stops it: no video, no work files, no Piper process left running");
    }

    /// <summary>A complete sample lesson rendered with real narration, measured: CPU time and peak memory of Piper and FFmpeg, time and size.</summary>
    private static async Task<string> SampleLessonAsync(bool arabic)
    {
        using var services = Build(new() { ["Orbit:Ai:Video:OutputDirectory"] = Path.Combine(Samples, "store") });
        var renderer = services.CreateScope().ServiceProvider.GetRequiredService<LessonVideoRenderer>();
        var storage = services.GetRequiredService<VideoStorage>();
        var script = VideoScriptBuilder.Build(Lesson(arabic), 24, 1200);
        var id = Guid.NewGuid();
        using var monitor = new ProcessMonitor();
        var stages = new Dictionary<string, Stopwatch>();
        var total = Stopwatch.StartNew();
        var result = await renderer.RenderAsync(id, script, new Stage(stage =>
        {
            foreach (var running in stages.Values) running.Stop();
            if (!stages.ContainsKey(stage)) stages[stage] = Stopwatch.StartNew(); else stages[stage].Start();
        }), default);
        total.Stop();
        var name = arabic ? "ar" : "en";
        Verify.That(result.Succeeded, $"complete {(arabic ? "Arabic" : "English")} sample lesson with real narration renders ({result.Outcome}, {result.Seconds:0} s)");
        if (!result.Succeeded) return $"{name},failed";
        File.Copy(storage.VideoPath(id), Path.Combine(Samples, $"lesson-{name}.mp4"), true);
        File.Copy(storage.CaptionsPath(id), Path.Combine(Samples, $"lesson-{name}.vtt"), true);
        var mp4 = new FileInfo(storage.VideoPath(id)).Length / 1024;
        var vtt = new FileInfo(storage.CaptionsPath(id)).Length / 1024.0;
        var narration = stages.GetValueOrDefault("Narration")?.Elapsed.TotalSeconds ?? 0;
        var render = (stages.GetValueOrDefault("Rendering")?.Elapsed.TotalSeconds ?? 0) + (stages.GetValueOrDefault("Checking")?.Elapsed.TotalSeconds ?? 0);
        storage.Delete(id);
        return string.Join(',', name, script.Scenes.Count, result.Seconds.ToString("0.0"), narration.ToString("0.0"), render.ToString("0.0"),
            total.Elapsed.TotalSeconds.ToString("0.0"), monitor.PeakMb("piper"), monitor.PeakMb("ffmpeg"), monitor.CpuSeconds("piper").ToString("0.0"),
            monitor.CpuSeconds("ffmpeg").ToString("0.0"), mp4, vtt.ToString("0.0"));
    }

    /// <summary>A complete short lesson (ORBIT-written sample text) with every visual kind.</summary>
    public static LessonDeckSpec Lesson(bool arabic)
    {
        var n = new SlideNotes(5, []);
        string L(string ar, string en) => arabic ? ar : en;
        return new LessonDeckSpec(new DeckMeta(L("القانون الثاني لنيوتن", "Newton's second law"), "Physics", "9", arabic ? "ar" : "en", 45, "Official"),
        [
            new SlideSpec(SlideLayout.Title, n, Title: new TitleContent(L("القانون الثاني لنيوتن", "Newton's second law"), L("الفيزياء · الصف التاسع", "Physics · Grade 9"),
                L("لماذا تتسارع العربة الخفيفة أكثر من العربة الثقيلة عند دفعهما بالقوة نفسها؟", "Why does a light cart speed up more than a heavy one when both are pushed with the same force?"), "book-open")),
            new SlideSpec(SlideLayout.ObjectivesGrid, n, ObjectivesGrid: new ObjectivesGridContent(L("النتاجات", "Objectives"),
            [
                new("check", L("أوضح العلاقة بين القوة المحصلة والكتلة والتسارع.", "Explain how net force, mass and acceleration are related.")),
                new("check", L("أحسب التسارع باستخدام العلاقة F = m × a.", "Calculate acceleration using F = m × a.")),
                new("check", L("أستخدم الوحدات الدولية: N و kg و m/s².", "Use SI units: N, kg and m/s²."))
            ])),
            new SlideSpec(SlideLayout.Flowchart, n, Flowchart: new FlowchartContent(L("من القوة إلى التسارع", "From force to acceleration"),
                arabic ? [new("قوة محصلة"), new("كتلة الجسم"), new("تسارع الجسم")] : [new("Net force"), new("Mass of the body"), new("Acceleration")],
                arabic ? ["تؤثر في", "تحدد"] : ["acts on", "gives"])),
            new SlideSpec(SlideLayout.WorkedExample, n, WorkedExample: new WorkedExampleContent(L("مثال محلول", "Worked example"),
                L("m = 2 kg ، F = 6 N", "m = 2 kg, F = 6 N"), "a",
                [new WorkedStep(L("نستخدم العلاقة:", "Use the relation:")), new WorkedStep("a = F / m", true), new WorkedStep("a = 6 / 2 = 3 m/s²", true)], "3 m/s²")),
            new SlideSpec(SlideLayout.ConceptTable, n, ConceptTable: new ConceptTableContent(L("الكميات ووحداتها", "Quantities and units"), "",
                arabic ? [["الكمية", "الرمز", "الوحدة"], ["القوة", "F", "N"], ["الكتلة", "m", "kg"], ["التسارع", "a", "m/s²"]]
                       : [["Quantity", "Symbol", "Unit"], ["Force", "F", "N"], ["Mass", "m", "kg"], ["Acceleration", "a", "m/s²"]], CalloutFormula: "F = m × a")),
            new SlideSpec(SlideLayout.Summary, n, Summary: new SummaryContent(L("الخلاصة", "Summary"),
            [
                L("كلما زادت القوة المحصلة زاد التسارع عند ثبات الكتلة.", "A larger net force gives a larger acceleration when the mass stays the same."),
                L("كلما زادت الكتلة قلّ التسارع عند ثبات القوة.", "A larger mass gives a smaller acceleration when the force stays the same."),
                L("وحدة القوة هي النيوتن: 1 N = 1 kg·m/s².", "The unit of force is the newton: 1 N = 1 kg·m/s².")
            ]))
        ]);
    }

    private static ServiceProvider Build(Dictionary<string, string?> extra)
    {
        var settings = VoiceSettings();
        settings["Orbit:Ai:Video:Enabled"] = "true";
        settings["Orbit:Ai:Jobs:MaxDuration"] = "00:10:00";
        foreach (var (k, v) in extra) settings[k] = v;
        return TestWorld.BuildServices(true, settings, s =>
        {
            Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy());
            Replace<IChatModelProvider>(s, new ScriptedChatProvider());
            Replace<IAiUsageConfirmation>(s, new NoCharge());
        });
    }

    private sealed class NoCharge : IAiUsageConfirmation
    {
        public Task ConfirmSuccessfulUseAsync(Orbit.Ai.Security.AiPrincipal principal, Orbit.Ai.Rag.EducationalTask task, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Stage(Action<string> onStage) : IAiJobProgress
    {
        public Task ReportAsync(int percent, string stage, CancellationToken ct) { onStage(stage); return Task.CompletedTask; }
    }

    /// <summary>Samples the child processes every 50 ms: peak working set and CPU time per process name.</summary>
    private sealed class ProcessMonitor : IDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly Dictionary<string, long> _peak = new();
        private readonly Dictionary<int, (string Name, double Cpu)> _cpu = new();
        private readonly Task _loop;

        public ProcessMonitor() => _loop = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                foreach (var name in new[] { "piper", "ffmpeg" })
                    foreach (var p in Process.GetProcessesByName(name))
                        try
                        {
                            lock (_peak)
                            {
                                _peak[name] = Math.Max(_peak.GetValueOrDefault(name), p.PeakWorkingSet64);
                                _cpu[p.Id] = (name, p.TotalProcessorTime.TotalSeconds);
                            }
                        }
                        catch { /* the process ended between listing and reading */ }
                try { await Task.Delay(50, _stop.Token); } catch (OperationCanceledException) { }
            }
        });

        public long PeakMb(string name) { lock (_peak) return _peak.GetValueOrDefault(name) / (1024 * 1024); }
        public double CpuSeconds(string name) { lock (_peak) return _cpu.Values.Where(v => v.Name == name).Sum(v => v.Cpu); }

        public void Dispose()
        {
            _stop.Cancel();
            try { _loop.Wait(); } catch { }
        }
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

    private static Task RevokeStudentRole(TestWorld world, (Guid RoleId, bool Created) role) => Run(world.Services, async s =>
    {
        var db = s.GetRequiredService<OrbitIdentityContext>();
        await db.UserRoles.Where(x => x.UserId == world.IndependentStudent && x.RoleId == role.RoleId).ExecuteDeleteAsync();
        if (role.Created) await db.Roles.Where(x => x.Id == role.RoleId).ExecuteDeleteAsync();
        return 0;
    });
}
