using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.StudentLearning.Laboratory;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Lab;
using static TeacherStudioChecks;

/// <summary>
/// The physics laboratory: the formulas against values worked out by hand and against the page, saved sessions and who may reach them, what the analysis says about
/// real readings, and the tutor with a scripted model that keeps every request. No real model is asked.
/// </summary>
internal static partial class LabChecks
{
    private static Dictionary<string, JsonElement> Set(params (string Key, object Value)[] values) => values.ToDictionary(x => x.Key, x => JsonSerializer.SerializeToElement(x.Value));
    private static LabSettings Read(LabExperiment experiment, params (string, object)[] values) => LabSettings.Read(experiment, Set(values))!;
    private static LabState State(string id, bool finished, params (string, object)[][] runs)
    {
        var experiment = LabCatalog.Find(id)!;
        var rows = runs.Select((run, i) => Read(experiment, run) is var s ? new LabRow(i + 1, s, experiment.Measure(s)) : null!).ToList();
        return new(experiment, rows, rows.LastOrDefault()?.Settings ?? Read(experiment), null, null, null, finished);
    }
    private static bool Near(double? value, double expected, double tolerance) => value is { } v && Math.Abs(v - expected) <= tolerance;

    public static async Task RunAsync(TestWorld world)
    {
        Formulas();
        SameAsThePage();
        Analysis();
        Catalog();
        Doors();
        await SessionsAsync(world);
        await TutorAsync(world);
    }

    // ---- Physics -----------------------------------------------------------------------------------------------------------------------------

    private static void Formulas()
    {
        Verify.Section("Laboratory: the formulas against values worked out by hand");
        var cart = LabPhysics.Cart(0.5, 0.05, 0, 0.8);
        Verify.That(Near(cart.Acceleration, 0.4905 / 0.55, 1e-12) && Near(cart.Time, Math.Sqrt(1.6 / (0.4905 / 0.55)), 1e-12), "cart: 0.05 kg pulls 0.55 kg, so a = 0.4905 N / 0.55 kg = 0.8918 m/s²");
        var rubbed = LabPhysics.Cart(0.5, 0.05, 0.02, 0.8);
        Verify.That(Near(rubbed.Weight - 0.55 * rubbed.Acceleration, 0.02 * 0.5 * 9.81, 1e-12), "cart: the missing force is exactly the friction μ m g");
        Verify.That(LabPhysics.Cart(1.25, 0.05, 0.06, 0.8) is { Moves: false, Acceleration: 0, Time: null }, "cart: a friction larger than the pull holds it, and never pushes it backwards");
        Verify.That(Near(LabPhysics.FallTime(1.5, 10, 0.001), Math.Sqrt(3 / 9.81), 1e-6), "fall: without the effect of the air the time is √(2h/g)");
        Verify.That(LabPhysics.FallTime(1.5, 0.0640, 0.0125) is var steel && steel > Math.Sqrt(3 / 9.81) && steel < Math.Sqrt(3 / 9.81) * 1.001 && LabPhysics.FallTime(1.5, 0.0027, 0.02) > steel * 1.03, "fall: the air delays steel by less than 0.1 % and a table tennis ball by more than 3 %");
        // The same fall, step by step, as an independent second way.
        var (speed, fallen, clock) = (0d, 0d, 0d);
        var drag = 9.81 / Math.Pow(LabPhysics.TerminalSpeed(0.0027, 0.02), 2);
        while (fallen < 1.5) { var middle = speed + (9.81 - drag * speed * speed) * 0.5e-5; fallen += middle * 1e-5; speed += (9.81 - drag * middle * middle) * 1e-5; clock += 1e-5; }
        Verify.That(Near(LabPhysics.FallTime(1.5, 0.0027, 0.02), clock, 3e-5), "fall: the formula with air agrees with a step by step calculation");
        Verify.That(LabPhysics.Current(6, 100, false, true) is var r && Near(r.Amps, 6 / 100.1, 1e-6) && Near(r.Volts / r.Amps, 100, 0.01), "circuit: 100 Ω at 6 V gives 59.9 mA, with the real resistance of the ammeter");
        Verify.That(Near(LabPhysics.Current(12, null, false, true).Resistance, 120, 0.2) && LabPhysics.Current(1, null, false, true).Resistance < 45, "circuit: the lamp has 120 Ω at its 12 V and much less when it is cool");
        Verify.That(LabPhysics.Current(6, 100, true, true) is { Amps: < 1e-6, Volts: > 5.99 } && LabPhysics.Current(6, 100, false, false) is { Amps: 0, Volts: 0 }, "circuit: exchanged meters stop the current and still show 6 V; an open switch shows zero");
        Verify.That(Near(LabPhysics.PendulumPeriod(1, 0.001), 2 * Math.PI / Math.Sqrt(9.81), 1e-9) && Near(LabPhysics.PendulumPeriod(1, 60) / LabPhysics.PendulumPeriod(1, 0.001), 1.07318, 1e-5), "pendulum: 2π√(L/g) for a small angle, and 7.318 % longer at 60°");
        Verify.That(Near(LabPhysics.Refract(45, 1, 1.517).Refracted, 27.78, 0.01) && Near(LabPhysics.Refract(30, 1.517, 1).Critical, 41.24, 0.01), "light: 45° into glass becomes 27.8°, and the critical angle of glass is 41.2°");
        Verify.That(LabPhysics.Refract(41, 1.517, 1).Refracted is not null && LabPhysics.Refract(42, 1.517, 1).Refracted is null, "light: just above the critical angle no ray leaves the glass");
        Verify.That(LabPhysics.Reading(0.0005, 0.001) == 0.001 && LabPhysics.Reading(1.2344, 0.001) == 1.234 && LabPhysics.Reading(27.78, 0.5) == 28, "an instrument rounds to its resolution");
    }

    private static void SameAsThePage()
    {
        Verify.Section("Laboratory: the page and the server have the same physics");
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "ORBIT.sln"))) folder = folder.Parent;
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder!.FullName, "tests", "lab-physics-reference.json")));
        var (count, wrong) = (0, new List<string>());
        foreach (var row in file.RootElement.EnumerateArray())
        {
            count++;
            var experiment = LabCatalog.Find(row.GetProperty("experiment").GetString())!;
            var settings = LabSettings.Read(experiment, row.GetProperty("settings").EnumerateObject().ToDictionary(x => x.Name, x => x.Value));
            if (settings is null) { wrong.Add("not accepted: " + row); continue; }
            var values = experiment.Measure(settings);
            foreach (var value in row.GetProperty("values").EnumerateObject())
            {
                double? page = value.Value.ValueKind == JsonValueKind.Null ? null : value.Value.GetDouble(), server = values.GetValueOrDefault(value.Name);
                if (page is null != server is null || page is { } a && server is { } b && Math.Abs(a - b) > 1e-9) wrong.Add($"{row}: {value.Name} is {server}");
            }
        }
        Verify.That(count > 900 && wrong.Count == 0, $"{count} settings give the same reading on the page and on the server" + (wrong.Count > 0 ? ": " + wrong[0] : ""));
        var changed = LabCatalog.All.SelectMany(e => e.Variables.Where(v => Math.Abs(Math.Round((v.Default - v.Min) / v.Step) * v.Step + v.Min - v.Default) > 1e-9 || v.Default < v.Min || v.Default > v.Max).Select(v => e.Id + "." + v.Key)).ToList();
        Verify.That(changed.Count == 0, "every default stands on a step of its control" + string.Join(", ", changed));
    }

    private static void Analysis()
    {
        Verify.Section("Laboratory: what the readings of a student show");
        (string, object)[] Cart(double hanging, string friction = "none", double cart = 0.5) => [("hanging", hanging), ("cart", cart), ("friction", friction), ("distance", 0.6)];
        var newton = State("newton", false, Cart(0.02), Cart(0.04), Cart(0.06), Cart(0.08));
        Verify.That(newton.Fits() is [{ Graph.Key: "force" } force] && Near(1 / force.Fit.Slope, 0.6, 0.12) && force.Fit.Fits > 0.99, "Newton: acceleration against force is a straight line whose slope is one over the mass");
        Verify.That(State("newton", true, Cart(0.05, "light")).Findings().Any(f => f.Kind == LabFindingKind.Unexpected && f.Text.En.Contains("0.098 N is the friction")), "Newton: the friction is found from the readings (μ m g = 0.098 N)");
        Verify.That(State("newton", true, Cart(0.01, "strong", 1.25)).Findings().Any(f => f.Text.En.Contains("did not move")), "Newton: a cart that did not move is explained");
        Verify.That(State("newton", false, Cart(0.02), Cart(0.04, "light", 1)).Findings().Any(f => f.Kind == LabFindingKind.Mistake && f.Text.En.Contains("more than one thing changed")), "changing two things at once is found");
        Verify.That(!State("newton", false, Cart(0.02), Cart(0.04)).Findings().Any(f => f.Kind == LabFindingKind.Mistake) && !State("newton", false, Cart(0.02), Cart(0.04)).Findings().Any(f => f.Reveals), "one change at a time is no mistake, and the result waits for enough readings");

        (string, object)[] Fall(double height, string ball = "steel") => [("height", height), ("ball", ball)];
        var fall = State("freefall", false, Fall(0.4), Fall(0.8), Fall(1.2), Fall(1.5));
        Verify.That(fall.Fits() is [{ Graph.Key: "square" } square] && Near(2 * square.Fit.Slope, 9.81, 0.03) && Near(square.Fit.Intercept, 0, 0.002), "fall: the curve of height against time gets no line; height against t² gives g = 9.8 m/s² and goes through zero");
        Verify.That(State("freefall", true, Fall(1.5, "pingpong")).Findings().Any(f => f.Kind == LabFindingKind.Unexpected), "fall: the light ball is explained by the air");

        (string, object)[] Wire(double voltage, string component = "r220", string meters = "right", string circuit = "closed") => [("voltage", voltage), ("component", component), ("meters", meters), ("circuit", circuit)];
        var ohm = State("ohm", false, Wire(2), Wire(4), Wire(8), Wire(12));
        Verify.That(ohm.Fits() is [var line] && Near(line.Fit.Slope, 220, 1), "Ohm: the slope of voltage against current is the resistance");
        Verify.That(State("ohm", false, Wire(2, "lamp"), Wire(6, "lamp"), Wire(9, "lamp"), Wire(12, "lamp")) is var lamp && lamp.Fits().Count == 0 && lamp.Findings().Any(f => f.Text.En.Contains("did not stay constant")), "Ohm: a lamp gets no straight line, and its rising resistance is named");
        Verify.That(State("ohm", false, Wire(6, "r100", "swapped")).Findings().Any(f => f.Kind == LabFindingKind.Mistake) && State("ohm", false, Wire(6, "r100", "right", "open")).Findings().Any(f => f.Kind == LabFindingKind.Mistake), "Ohm: exchanged meters and an open switch are found");

        (string, object)[] Swing(double length, double angle = 10, string bob = "brass") => [("length", length), ("angle", angle), ("bob", bob), ("swings", 5)];
        var swing = State("pendulum", true, Swing(0.3), Swing(0.6), Swing(0.9), Swing(1.2));
        Verify.That(swing.Fits().First(x => x.Graph.Key == "square") is var t2 && Near(4 * Math.PI * Math.PI / t2.Fit.Slope, 9.81, 0.06), "pendulum: T² against the length gives g again");
        Verify.That(State("pendulum", true, Swing(0.6), Swing(0.6, 10, "wood")) is var bobs && Equals(bobs.Rows[0]["period"], bobs.Rows[1]["period"]) && State("pendulum", true, Swing(0.6, 60)).Findings().Any(f => f.Kind == LabFindingKind.Unexpected), "pendulum: the ball makes no difference, a large angle does");
        var pendulum = LabCatalog.Find("pendulum")!;
        LabRow Timed(double hand) => Read(pendulum, Swing(1)) is var s ? new(1, s, pendulum.Measure(s, hand)) : null!;
        Verify.That(pendulum.Findings([Timed(10.2)]).Any(f => f.Kind == LabFindingKind.Tip && f.Text.En.Contains("reaction time")) && pendulum.Findings([Timed(8.1)]).Any(f => f.Kind == LabFindingKind.Mistake && f.Text.En.Contains("miscounted")), "pendulum: the student's stopwatch is compared; a miscounted swing is noticed");

        (string, object)[] Ray(double angle, string setup = "into", string material = "glass") => [("angle", angle), ("setup", setup), ("material", material)];
        var light = State("light", false, Ray(20), Ray(35), Ray(50), Ray(65));
        Verify.That(light.Fits().First(x => x.Graph.Key == "snell") is var snell && Near(snell.Fit.Slope, 1.517, 0.03), "light: sine against sine gives the refractive index of glass");
        Verify.That(State("light", true, Ray(50, "out")) is var total && total.Rows[0]["refracted"] is null && total.Findings().Any(f => f.Text.En.Contains("critical angle")), "light: total internal reflection is recognised");
    }

    private static void Catalog()
    {
        Verify.Section("Laboratory: the catalogue and the lessons it belongs to");
        Verify.That(LabCatalog.All.Select(x => x.Id).SequenceEqual(["newton", "freefall", "ohm", "pendulum", "light"]) && LabCatalog.All.All(x => x.Subject == "physics"), "five experiments, physics only");
        var texts = LabCatalog.All.SelectMany(e => new[] { e.Title, e.Aim, e.HowTo, e.Law, e.Prediction.Question, e.Prediction.Why }.Concat(e.Hints).Concat(e.Questions).Concat(e.Variables.Select(v => v.Name)).Concat(e.Choices.SelectMany(c => c.Options.Select(o => o.Name).Append(c.Name))).Concat(e.Columns.Select(c => c.Name)).Concat(e.Graphs.Select(g => g.Name))).ToList();
        Verify.That(texts.All(t => t.Ar.Any(c => c is >= '؀' and <= 'ۿ') && t.En.Length > 0 && !t.En.Any(c => c is >= '؀' and <= 'ۿ')), $"all {texts.Count} texts exist in Arabic and in English");
        Verify.That(LabCatalog.All.All(e => e.Prediction.Options.Any(o => o.Key == e.Prediction.Right) && e.Hints.Count == 3 && !e.Hints.Any(h => h.En.Contains(e.Prediction.Why.En))), "every prediction has its right answer, and no hint contains it");
        Verify.That(LabCatalog.For("قانون نيوتن الثاني")?.Id == "newton" && LabCatalog.For("السقوط الحر")?.Id == "freefall" && LabCatalog.For("قانون أوم")?.Id == "ohm" && LabCatalog.For("البندول البسيط")?.Id == "pendulum" && LabCatalog.For("انكسار الضوء")?.Id == "light" && LabCatalog.For("Free fall and gravity")?.Id == "freefall", "a lesson title leads to its experiment");
        Verify.That(LabCatalog.For("الخلية النباتية") is null && LabCatalog.For("") is null && LabCatalog.For(null) is null, "another lesson leads to none");
        var ohm = LabCatalog.Find("ohm")!;
        Verify.That(LabSettings.Read(ohm, Set(("voltage", 13))) is null && LabSettings.Read(ohm, Set(("component", "r9"))) is null && LabSettings.Read(ohm, Set(("time", 1))) is null && LabSettings.Read(ohm, Set(("voltage", "6"))) is null && LabSettings.Read(ohm, Set(("voltage", 5.9)))!.Number("voltage") == 6, "settings outside the controls are refused; a value between two steps goes to the nearest");
    }

    private static void Doors()
    {
        Verify.Section("Laboratory: which doors are open");
        var type = typeof(LabController);
        var open = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(m => m.GetCustomAttribute<AllowAnonymousAttribute>() is not null).Select(m => m.Name).Order().ToList();
        Verify.That(open.SequenceEqual(["Experiment", "Library", "Try"]) && type.GetCustomAttribute<AuthorizeAttribute>()?.Roles == "Student" && type.GetCustomAttribute<AllowAnonymousAttribute>() is null && type.GetCustomAttribute<AutoValidateAntiforgeryTokenAttribute>() is not null, "only the library, an experiment and the calculation without saving are public; everything saved needs a student");
        Verify.That(type.GetConstructors().Single().GetParameters() is [{ ParameterType: var only }] && only == typeof(LabSessionService), "the laboratory controller receives no AI service");
        var tried = LabSessionService.Try(new("ohm", [new(Set(("voltage", 6)), null)], null, null, null));
        Verify.That(tried is { Id: null, Rows: [{ } row] } && Near(row.Values["volts"], 5.99, 1e-9), "a visitor gets calculated readings, and nothing is saved");
        Verify.That(LabSessionService.Try(new("chemistry", [], null, null, null)) is null && LabSessionService.Try(new("ohm", [.. Enumerable.Repeat(new LabReadingRequest(null, null), 41)], null, null, null)) is null && LabSessionService.Try(new("ohm", [], "no-such", null, null)) is null, "an unknown experiment, too many readings and an unknown prediction are refused");
    }

    // ---- Saved sessions ------------------------------------------------------------------------------------------------------------------------

    private static Task<T> Lab<T>(IServiceProvider services, Func<LabSessionService, Task<T>> work) => Run(services, s => work(s.GetRequiredService<LabSessionService>()));

    private static async Task SessionsAsync(TestWorld world)
    {
        Verify.Section("Laboratory: saved sessions, resume, repeat, history and ownership");
        var (me, other) = (world.StudentA, world.StudentB);
        var first = (await Lab(world.Services, l => l.OpenAsync(me, "ohm", false, default)))!;
        var id = first.Id!.Value;
        Verify.That((await Lab(world.Services, l => l.OpenAsync(me, "ohm", true, default)))!.Id == id && await Lab(world.Services, l => l.OpenAsync(me, "magic", false, default)) is null, "an open attempt is continued, not doubled; an unknown experiment opens nothing");
        var both = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Lab(world.Services, l => l.OpenAsync(other, "light", false, default))));
        Verify.That(both.Select(v => v!.Id).Distinct().Count() == 1, "four tabs that start together share one session");
        Verify.That((await Lab(world.Services, l => l.FinishAsync(me, id, default))).Status == "Incomplete", "an experiment without prediction, readings and conclusion cannot be finished");
        Verify.That((await Lab(world.Services, l => l.SaveNotesAsync(me, id, new(null, "double", null, null), default))).Status == "Ok", "the prediction is saved");
        foreach (var volts in new[] { 2d, 4, 6, 8, 10 }) await Lab(world.Services, l => l.MeasureAsync(me, id, new(Set(("voltage", volts)), null), default));
        Verify.That((await Lab(world.Services, l => l.SaveNotesAsync(me, id, new(null, "half", null, null), default))).Status == "PredictionClosed", "after the first reading the prediction cannot be changed to the right one");
        var removed = await Lab(world.Services, l => l.RemoveAsync(me, id, 2, default));
        var next = await Lab(world.Services, l => l.MeasureAsync(me, id, new(Set(("voltage", 12)), null), default));
        Verify.That(removed.View!.Rows.Select(r => r.Number).SequenceEqual([1, 2, 3, 4]) && next.View!.Rows.Count == 5 && (double)next.View.Settings["voltage"] == 12, "a reading can be removed, the rows stay numbered, and the equipment stays as it was left");
        Verify.That((await Lab(world.Services, l => l.MeasureAsync(me, id, new(Set(("voltage", 99)), null), default))).Status == "Invalid", "a voltage that the supply cannot give is refused");
        await Lab(world.Services, l => l.SaveNotesAsync(me, id, new(null, null, "The numbers grow together.", "Current grows with voltage."), default));
        var back = await Lab(world.Services, l => l.ReadAsync(me, id, default));
        Verify.That(back is { Status: "Active", Prediction: "double", Conclusion: "Current grows with voltage.", Rows.Count: 5, Missing.Count: 0, Outcome: null }, "everything is there again after leaving; the right answer is not shown yet");

        Verify.That(await Lab(world.Services, l => l.ReadAsync(other, id, default)) is null && (await Lab(world.Services, l => l.MeasureAsync(other, id, new(null, null), default))).Status == "NotFound" && (await Lab(world.Services, l => l.RemoveAsync(other, id, 1, default))).Status == "NotFound" &&
            (await Lab(world.Services, l => l.SaveNotesAsync(other, id, new(null, null, "x", null), default))).Status == "NotFound" && (await Lab(world.Services, l => l.FinishAsync(other, id, default))).Status == "NotFound" && await Lab(world.Services, l => l.StateAsync(other, id, default)) is null, "another student can neither read, change, finish nor report this session");
        // Two requests with the same stored version: the second one must not overwrite the first silently.
        await using (var a = world.Services.CreateAsyncScope()) await using (var b = world.Services.CreateAsyncScope())
        {
            var (dbA, dbB) = (a.ServiceProvider.GetRequiredService<OrbitIdentityContext>(), b.ServiceProvider.GetRequiredService<OrbitIdentityContext>());
            var (one, two) = (await dbA.Set<LabExperimentSession>().SingleAsync(x => x.Id == id), await dbB.Set<LabExperimentSession>().SingleAsync(x => x.Id == id));
            one.Observation = "first"; await dbA.SaveChangesAsync();
            two.Observation = "second";
            var conflict = false;
            try { await dbB.SaveChangesAsync(); } catch (DbUpdateConcurrencyException) { conflict = true; }
            Verify.That(conflict, "two windows cannot overwrite each other without noticing");
        }
        var finished = await Lab(world.Services, l => l.FinishAsync(me, id, default));
        Verify.That(finished is { Status: "Ok", View: { Status: "Completed", Outcome.Right: true } }, "finishing shows whether the prediction was right");
        Verify.That((await Lab(world.Services, l => l.MeasureAsync(me, id, new(null, null), default))).Status == "Finished" && (await Lab(world.Services, l => l.SaveNotesAsync(me, id, new(null, null, "x", null), default))).Status == "Finished", "a finished experiment does not change any more");
        var again = (await Lab(world.Services, l => l.OpenAsync(me, "ohm", true, default)))!;
        Verify.That(again.Id != id && again.Rows.Count == 0 && (await Lab(world.Services, l => l.ReadAsync(me, id, default)))!.Rows.Count == 5, "repeating starts a new attempt and keeps the finished one");
        var history = await Lab(world.Services, l => l.HistoryAsync(me, default));
        Verify.That(history.Count == 2 && history.Count(h => h.Completed) == 1 && (await Lab(world.Services, l => l.HistoryAsync(other, default))).All(h => h.Experiment.Id == "light"), "the history holds both attempts, and only the student's own");

        // The pages of the controller, for the owner, another student and a visitor.
        async Task<IActionResult> Page(Guid? user, Func<LabController, Task<IActionResult>> open) => await Run(world.Services, async s =>
        {
            var controller = new LabController(s.GetRequiredService<LabSessionService>()) { ControllerContext = new() { HttpContext = new DefaultHttpContext { RequestServices = s, User = user is { } u ? TestWorld.SignedIn(u, "Student") : new() } } };
            controller.TempData = new TempDataDictionary(controller.HttpContext, new NoTempData());   // View() asks for it; the laboratory never uses it
            return await open(controller);
        });
        Verify.That(await Page(me, c => c.Report(id, default)) is ViewResult { Model: LabReport { State.Rows.Count: 5 } } && await Page(other, c => c.Report(id, default)) is NotFoundResult && await Page(me, c => c.Report(again.Id!.Value, default)) is NotFoundResult, "the report opens for its student only, and only when the experiment is finished");
        Verify.That(await Page(null, c => c.Library(null, default)) is ViewResult { Model: LabLibrary { Saved: false, History.Count: 0, Experiments.Count: 5 } } && await Page(me, c => c.Library(null, default)) is ViewResult { Model: LabLibrary { Saved: true, History.Count: 2 } }, "the library shows a history to a student and none to a visitor");
        Verify.That(await Page(null, c => c.Library("projectile", default)) is LocalRedirectResult { Url: "/lab/simulations?experiment=projectile" } && await Page(null, c => c.Experiment("chemistry", null, default)) is NotFoundResult, "old links to a simulation still work; an unknown experiment is not found");
    }

    private sealed class NoTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    // ---- The tutor -----------------------------------------------------------------------------------------------------------------------------

    /// <summary>Answers from a list and keeps what it was sent.</summary>
    private sealed class Model(bool local = false) : IChatModelProvider
    {
        public readonly List<ChatRequest> Sent = [];
        public Queue<string> Answers = new();
        public string Review = "OK";
        public AiErrorKind? Fails;
        public string Name => "hosted-sim";
        public bool IsLocal => local;
        public bool IsLocalFor(string? purpose) => local;
        public ProviderCapabilities CapabilitiesFor(string? purpose) => ProviderCapabilities.TextOnly(local);
        public IEnumerable<ChatRequest> Written => Sent.Where(r => !r.Messages[0].Content.StartsWith("You check the ANSWER", StringComparison.Ordinal));
        public Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken ct = default)
        {
            Sent.Add(request);
            if (Fails is { } kind) throw new AiProviderException(kind, Name, "simulated");
            var text = request.Messages[0].Content.StartsWith("You check the ANSWER", StringComparison.Ordinal) ? Review : Answers.Count > 0 ? Answers.Dequeue() : "Compare your readings and change one thing at a time.";
            return Task.FromResult(new ChatResponse(text, "hosted-model", Name, TimeSpan.FromMilliseconds(5), 10, 10, false));
        }
        public async IAsyncEnumerable<string> StreamAsync(ChatRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default) { await Task.CompletedTask; yield break; }
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }
    private sealed class Charges : IAiUsageConfirmation
    {
        public readonly List<EducationalTask> All = [];
        public Task ConfirmSuccessfulUseAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default) { All.Add(task); return Task.CompletedTask; }
    }
    private sealed class ClosedQuota : IAiQuotaPolicy { public Task<bool> TryConsumeAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default) => Task.FromResult(false); }

    private static async Task TutorAsync(TestWorld world)
    {
        Verify.Section("Laboratory tutor: only calculated facts leave ORBIT, and only checked answers come back (scripted model)");
        var (model, charges, who) = (new Model(), new Charges(), world.Student);
        ServiceProvider Build(Model provider, bool allowed = true, IAiQuotaPolicy? quota = null) => TestWorld.BuildServices(true, new() { ["Orbit:Ai:Providers:HostedAllowed"] = "true", [allowed ? "Orbit:Ai:Providers:HostedAccess:Student:0" : "Unused"] = "Tutor" },
            s => { Replace<IAiQuotaPolicy>(s, quota ?? new VerificationQuotaPolicy()); Replace<IAiUsageConfirmation>(s, charges); Replace<IChatModelProvider>(s, provider); });
        await using var services = Build(model);
        Task<(string Status, LabTutorReply? Reply)> Ask(LabTutorRequest request, Guid session, IServiceProvider? from = null, AiPrincipal? person = null) => Run(from ?? services, s => s.GetRequiredService<StudentAiLearningService>().LabTutorAsync(person ?? who, session, request with { Language = request.Language ?? "en" }, default));

        var id = (await Lab(services, l => l.OpenAsync(world.StudentA, "freefall", false, default)))!.Id!.Value;
        await Lab(services, l => l.SaveNotesAsync(world.StudentA, id, new(null, "steel", null, null), default));
        foreach (var height in new[] { 0.4, 0.8, 1.2 }) await Lab(services, l => l.MeasureAsync(world.StudentA, id, new(Set(("height", height)), null), default));

        string Seconds(double height) => LabPhysics.Reading(LabPhysics.FallTime(height, 0.0640, 0.0125), 0.0001).ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + " s";
        Verify.That((await Ask(new("Explain", null, null), id)).Status == "ConsentNeeded" && model.Sent.Count == 0, "nothing is sent before the student agrees");
        Verify.That((await Ask(new("Hint", null, null), id, person: world.OtherSchoolStudent)).Status == "NotFound" && model.Sent.Count == 0, "the tutor does not open the experiment of another student");
        Verify.That(await Ask(new("Hint", null, null, Agreed: true), id) is { Status: "Ok", Reply.Prepared: false } && (await Lab(services, l => l.ReadAsync(world.StudentA, id, default)))!.TutorAgreed, "after agreeing once the tutor answers, and the choice is kept for this session");
        var hint = string.Join("\n", model.Sent[0].Messages.Select(m => m.Content));
        Verify.That(hint.Contains("Reading 3: height 120 cm") && hint.Contains("Time " + Seconds(1.2)) && hint.Contains("The student chose: The steel ball, clearly"), "the model reads the real settings and readings");
        Verify.That(!hint.Contains("h = ½ g t²") && !hint.Contains("mean acceleration") && !hint.Contains("Nearly at the same time") && charges.All.Count == 0, "a hint is written without the law, the result or the right prediction, and costs nothing");
        Verify.That(model.Sent[^1].Messages[0].Content.Contains("Nearly at the same time"), "the reviewer knows the solution, so that it can stop an answer that tells it");
        Verify.That(!new[] { who.UserId, who.SchoolId!, id.ToString(), "@", "school A", "School A" }.Any(hint.Contains) && model.Sent.All(r => r.Purpose == "Tutor"), "no id, address or school is in the request, and it uses the route of the student tutor");

        model.Sent.Clear();
        model.Answers = new(["The acceleration would be 9.83 m/s² on the Moon base.", $"Your three times grow with the height: {Seconds(0.4)}, {Seconds(0.8)} and {Seconds(1.2)}."]);
        var corrected = await Ask(new("Ask", "Why do the times differ?", null), id);
        Verify.That(corrected is { Status: "Ok", Reply: { Prepared: false, Text: var said } } && said.Contains(Seconds(1.2)) && model.Written.Count() == 2 && model.Written.Last().Messages[^1].Content.Contains("9.83 is not in FACTS"), "an invented number is refused, and the answer is written again with real ones: " + corrected);
        Verify.That(charges.All.SequenceEqual([EducationalTask.Tutor]), "an explanation is charged once, after it was checked");
        model.Answers = new(["It takes 3.7 s.", "It takes 3.8 s."]);
        Verify.That((await Ask(new("Ask", "How long?", null), id)).Status == "NotVerified" && charges.All.Count == 1, "an answer that stays wrong is not shown and not charged");
        model.Answers = new(["It takes 3.7 s.", "It takes 3.8 s."]);
        Verify.That(await Ask(new("Check", null, null), id) is { Status: "Ok", Reply: { Prepared: true, Text.Length: > 20 } } && charges.All.Count == 1, "for a check of the readings ORBIT's own findings appear instead, without a charge");
        model.Review = "WRONG: it tells the solution";
        Verify.That(await Ask(new("Hint", null, null, 1), id) is { Status: "Ok", Reply: { Prepared: true } } second && second.Reply.Text == LabCatalog.Find("freefall")!.Hints[1].En, "a hint that the reviewer refuses is replaced by the prepared hint of this step");
        model.Review = "OK";
        model.Answers = new(["الزمن يزداد كلما زاد الارتفاع. قارن القراءات الثلاث."]);
        Verify.That(await Ask(new("Hint", null, null, Language: "ar"), id) is { Reply.Prepared: false } && model.Written.Last().Messages[0].Content.Contains("Jordanian schoolbooks"), "Arabic answers are asked for and accepted in Arabic");
        model.Sent.Clear();
        Verify.That((await Ask(new("Ask", "my name is Rami, why?", null), id)).Status == "PersonalDetails" && (await Ask(new("Ask", "why?", [new("user", "write to rami@example.com")]), id)).Status == "PersonalDetails" && model.Sent.Count == 0, "personal details in the question or in earlier turns stop the request");
        Verify.That((await Ask(new("Ask", "", null), id)).Status == "Invalid" && (await Ask(new("Ask", new string('x', 601), null), id)).Status == "Invalid" && (await Ask(new("Sing", null, null), id)).Status == "Invalid" && (await Ask(new("Report", null, null), id)).Status == "Invalid" && model.Sent.Count == 0, "an empty or long question, an unknown mode and a report before the end are refused");

        await Lab(services, l => l.SaveNotesAsync(world.StudentA, id, new(null, null, "I am with student name: Rami Haddad", "The time grows with the height."), default));
        await Lab(services, l => l.MeasureAsync(world.StudentA, id, new(Set(("height", 1.5)), null), default));
        await Lab(services, l => l.FinishAsync(world.StudentA, id, default));
        model.Answers = new(["You changed only the height, which makes your readings easy to compare. Your conclusion fits them."]);
        var report = await Ask(new("Report", null, null), id);
        var sent = string.Join("\n", model.Written.Last().Messages.Select(m => m.Content));
        Verify.That(report is { Status: "Ok", Reply.Prepared: false } && sent.Contains("The time grows with the height.") && !sent.Contains("Rami") && sent.Contains("h = ½ g t²"), "the report uses the student's conclusion and the law; an observation with a name stays in ORBIT");
        var asked = model.Sent.Count;
        Verify.That((await Ask(new("Report", null, null), id)).Reply!.Text == report.Reply!.Text && model.Sent.Count == asked && (await Lab(services, l => l.ReadAsync(world.StudentA, id, default)))!.Feedback == report.Reply.Text, "the feedback is saved with the report and not written twice");

        var open = (await Lab(services, l => l.OpenAsync(world.StudentA, "pendulum", false, default)))!.Id!.Value;
        await using (var closed = Build(model, quota: new ClosedQuota())) Verify.That((await Ask(new("Explain", null, null, Agreed: true), open, closed)).Status == "QuotaClosed", "without credit the tutor says so");
        var local = new Model(local: true);
        await using (var own = Build(local)) Verify.That(await Ask(new("Hint", null, null, Agreed: true), open, own) is { Reply.Prepared: true } && (await Ask(new("Ask", "why?", null, Agreed: true), open, own)).Status == "ExternalNotAllowed" && local.Sent.Count == 0, "without the hosted service the prepared guidance appears, and the local model is never asked");
        var unused = new Model();
        await using (var forbidden = Build(unused, allowed: false)) Verify.That(await Ask(new("Hint", null, null, Agreed: true), open, forbidden) is { Reply.Prepared: true } && unused.Sent.Count == 0, "a role without permission for the hosted tutor sends nothing");
        var twice = new Model { Answers = new(["Look at the swing time, not at the ball.Look at the swing time, not at the ball."]) };
        await using (var doubled = Build(twice)) Verify.That((await Ask(new("Hint", null, null), open, doubled)).Reply is { Prepared: false, Text: "Look at the swing time, not at the ball." }, "an answer that the model wrote twice in a row is shown once");
        foreach (var (kind, status) in new[] { (AiErrorKind.RateLimited, "ProviderBusy"), (AiErrorKind.Timeout, "Timeout"), (AiErrorKind.Unauthorized, "ProviderKey") })
        {
            var broken = new Model { Fails = kind };
            await using var failing = Build(broken);
            Verify.That((await Ask(new("Ask", "why?", null, Agreed: true), open, failing)).Status == status && await Ask(new("Hint", null, null), open, failing) is { Reply.Prepared: true }, $"when the service fails ({kind}) the student is told, and hints still work");
        }

        var facts = new LabFacts(State("ohm", true, [("voltage", 6)], [("voltage", 12)]), answers: true);
        Verify.That(facts.Invented("At 6.0 V the meter shows 59.9 mA, about 60 mA.") is null && facts.Invented("عند ٦٫٠ V كان التيار ٥٩٫٩ mA") is null && facts.Invented("Take 2 more readings, then compare all 4.") is null, "facts may be repeated, rounded and written with Arabic digits; small counts are allowed");
        Verify.That(facts.Invented("The current is 75 mA.") == "75" && facts.Invented("The current is 5 A.") == "5" && facts.Invented("المقاومة 130.5 Ω") == "130.5", "a number that ORBIT did not calculate is found, also a small one with a unit");
    }
}
