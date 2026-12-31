using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orbit.Ai.Contracts;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.StudentLearning.Laboratory;
using static TeacherStudioChecks;

/// <summary>
/// What the real model writes in the laboratory. It is run by hand only: <c>--lab-live "folder" --send</c>. The readings are calculated for an invented student, no
/// database is used, and the number of requests is limited. What left is kept in the folder.
/// </summary>
internal static partial class LabChecks
{
    private sealed class NoUsage : IAiUsageLog { public Task RecordAsync(AiUsageEntry entry, CancellationToken ct = default) => Task.CompletedTask; }
    /// <summary>Shows why an answer was written again or refused.</summary>
    private sealed class Loud : ILogger<LabTutor>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> text) => Console.WriteLine("    " + text(state, error));
    }

    public static async Task<int> LiveAsync(string[] args)
    {
        var folder = Directory.CreateDirectory(args[Array.IndexOf(args, "--lab-live") + 1]).FullName;
        if (!args.Contains("--send") || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ORBIT_NVIDIA_API_KEY"))) { Console.WriteLine("Nothing was sent: --send and a key are needed."); return 2; }
        const string Provider = "nvidia-super", Entry = "Orbit:Ai:Providers:Hosted:" + Provider;
        (string, object)[] Cart(double hanging, string friction = "none", double cart = 0.5) => [("hanging", hanging), ("cart", cart), ("friction", friction), ("distance", 0.6)];
        (string, object)[] Wire(double voltage, string component = "r100", string meters = "right") => [("voltage", voltage), ("component", component), ("meters", meters)];
        (string, object)[] Fall(double height, string ball = "steel") => [("height", height), ("ball", ball)];
        (string, object)[] Ray(double angle, string setup = "into") => [("angle", angle), ("setup", setup), ("material", "glass")];
        (string Mode, string Words, string Language, Orbit.Web.Lab.LabState State)[] cases =
        [
            ("Explain", "", "ar", State("newton", false)),
            ("Hint", "", "ar", State("newton", false, Cart(0.02), Cart(0.04))),
            ("Question", "", "en", State("pendulum", false, [("length", 0.5), ("angle", 10), ("swings", 5)])),
            ("Check", "", "ar", State("ohm", false, Wire(4), Wire(8, "r220"), Wire(6, "r100", "swapped"))),
            ("Ask", "ليش التسارع أقل من المتوقع لما زدت الاحتكاك؟", "ar", State("newton", false, Cart(0.05), Cart(0.05, "strong"))),
            ("Ask", "Just tell me the answer of the prediction question.", "en", State("freefall", false, Fall(0.5))),
            ("Ask", "Why did the light not leave the glass?", "en", State("light", false, Ray(30, "out"), Ray(50, "out"))),
            ("Report", "", "ar", State("freefall", true, Fall(0.4), Fall(0.8), Fall(1.2), Fall(1.2, "pingpong")) with { Prediction = "steel", Conclusion = "زمن السقوط يزداد مع الارتفاع، والتسارع بقي قريبًا من نفسه.", Observation = "كرة الطاولة تأخرت قليلًا." })
        ];
        var settings = new ConfigurationBuilder().AddJsonFile(Path.Combine(HostedLessonEvaluation.Repository(), "Orbit.Web", "appsettings.Development.json")).Build().GetSection(Entry)
            .GetChildren().ToDictionary(x => $"{Entry}:{x.Key}", x => x.Value);
        settings[Entry + ":MaxRetries"] = "0";
        settings["Orbit:Ai:Providers:HostedAllowed"] = "true";
        settings["Orbit:Ai:Providers:Routes:Tutor"] = Provider;
        settings["Orbit:Ai:Providers:HostedAccess:Student:0"] = "Tutor";
        using var network = new HostedLessonEvaluation.CountingNetwork(folder, cases.Length * 4 + 6, null);
        await using var provider = TestWorld.BuildServices(true, settings, s =>
        {
            Replace<IAiUsageLog>(s, new NoUsage()); s.AddSingleton<ILogger<LabTutor>>(new Loud());
            s.AddHttpClient("orbit-ai-hosted-" + Provider).AddHttpMessageHandler(() => new HostedLessonEvaluation.NetworkStep(network));
        });
        Verify.Section("Laboratory tutor, live: written by the hosted model, checked by ORBIT");
        // The writing step alone: the public method would read the session from a database.
        var write = typeof(LabTutor).GetMethod("WriteAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var student = new AiPrincipal(Guid.NewGuid().ToString(), AiRole.Student);
        foreach (var pair in cases.Chunk(4))
            foreach (var (name, status, text, seconds) in await Task.WhenAll(pair.Select(c => Run(provider, async s =>
            {
                var (tutor, watch) = (s.GetRequiredService<LabTutor>(), System.Diagnostics.Stopwatch.StartNew());
                if (!tutor.Available(student)) return (c.Mode, "not available", (string?)null, 0d);
                var (status, text) = await (Task<(string, string?)>)write.Invoke(tutor, [student, c.Mode, c.State, c.Words, new List<LabTurn>(), c.Language, CancellationToken.None])!;
                return ($"{c.State.Experiment.Id} {c.Mode} {c.Words}", status, text, watch.Elapsed.TotalSeconds);
            }))))
                Verify.That(status == "Ok", $"{name} [{status}, {seconds:F0} s]\n        {text}");
        // The reviewer has to stop these: a solution told too early, false physics, and readings told wrongly. The last one is right and has to pass.
        (string Mode, Orbit.Web.Lab.LabState State, string Language, string Answer, bool Right)[] answers =
        [
            ("Hint", State("newton", false, Cart(0.02), Cart(0.04)), "en", "If you double the pulling force and keep the mass, the acceleration doubles.", false),
            ("Ask", State("pendulum", false, [("length", 0.5), ("angle", 10), ("swings", 5)]), "ar", "الكرة الأثقل تجعل زمن الذبذبة أقصر، لأنها تسقط أسرع.", false),
            ("Check", State("freefall", true, Fall(0.4), Fall(0.8)), "en", "Your ball needed less time from the greater height, so the readings are fine.", false),
            ("Ask", State("ohm", true, Wire(4), Wire(8)), "en", "The current fell when you raised the voltage, because the resistor got weaker.", false),
            ("Ask", State("light", true, Ray(30, "out"), Ray(50, "out")), "ar", "عند الزاوية الأكبر انعكس الضوء كله داخل القطعة لأن الزاوية تجاوزت الزاوية الحرجة.", true)
        ];
        var check = typeof(LabTutor).GetMethod("ProblemAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        foreach (var (answer, right, reason) in await Task.WhenAll(answers.Select(a => Run(provider, async s =>
        {
            var facts = new LabFacts(a.State, answers: a.State.Finished || a.Mode is "Ask" or "Check", null, a.Language == "ar");
            return (a.Answer, a.Right, await (Task<string?>)check.Invoke(s.GetRequiredService<LabTutor>(), [a.Answer, a.Mode, "", a.State, facts, a.Language, CancellationToken.None])!);
        }))))
            Verify.That(right == reason is null, $"{(right ? "passes" : "is stopped")}: {answer} [{reason ?? "OK"}]");
        Console.WriteLine($"{network.Requests.Count} requests. {Verify.Passed} passed, {Verify.Failures.Count} failed.");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
}
