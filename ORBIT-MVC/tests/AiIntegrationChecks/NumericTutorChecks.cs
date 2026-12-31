using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.StudentLearning.Numeric;
using Orbit.Web.Ai.StudentLearning.Tutor;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>
/// Numerical questions of the student tutor. A stand-in model writes the question exactly as the real one did when a right "1" was marked wrong:
/// a calculation whose "answer" is a definition. No request leaves the computer.
/// </summary>
internal static partial class NumericTutorChecks
{
    /// <summary>The question and the answer the real model wrote on 2026-12-29.</summary>
    private const string Asked = "إذا زادت سرعة دراجة من 2 م/ث إلى 6 م/ث خلال 4 ثوانٍ، فما التسارع؟", Definition = "التسارع هو التغير في السرعة مقسومًا على الزمن.";

    /// <summary>Writes one fixed question. Its judge marks every answer wrong, so a right verdict can only come from ORBIT's own calculation.</summary>
    private sealed class Model(string question, string answer) : IChatModelProvider
    {
        public int Judged;
        public string Name => "numeric-sim";
        public bool IsLocal => false;
        public Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken ct = default) =>
            Task.FromResult(new ChatResponse(Answer(request.Messages[0].Content, request.Messages[^1].Content), "numeric-model", Name, TimeSpan.FromMilliseconds(5), 10, 10, false));

        private string Answer(string system, string asked)
        {
            if (system.StartsWith("You read what a school student typed")) return ScriptedChatProvider.TopicReading(asked);
            if (system.Contains("independent science reviewer")) return "NONE";
            if (system.Contains("compare a school student's answer")) { Judged++; return "RESULT: Incorrect\nREASON: التسارع هو التغير في السرعة لكل وحدة زمن.\nGAP: NONE\nREASONING: NONE"; }
            if (system.Contains("exact wrong idea")) return "SAME: YES";
            var text = "";
            if (asked.Contains("EXPLANATION:"))
                text = asked.Contains("already read an explanation") ? "EXPLANATION: تخيل سيارة تسرع عند الإشارة الخضراء. كلما كبر الفرق في السرعة خلال المدة نفسها كان التسارع أكبر.\nEXAMPLE: تنطلق حافلة ببطء ثم تسرع، بينما تصل دراجة نارية إلى السرعة نفسها أسرع منها.\n"
                    : "EXPLANATION: التسارع يصف كيف تتغير سرعة الجسم مع مرور الزمن.\nEXAMPLE: يضغط سائق على دواسة الوقود فتزداد سرعة السيارة شيئًا فشيئًا.\n";
            return text + (asked.Contains("QUESTION:") ? $"QUESTION: {question}\nANSWER: {answer}\nHINT: ما الذي تغير وفي كم من الزمن؟" : "");
        }
        public async IAsyncEnumerable<string> StreamAsync(ChatRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default) { await Task.CompletedTask; yield break; }
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }

    private static ServiceProvider Build(Model model)
    {
        var settings = new Dictionary<string, string?> { ["Orbit:Ai:Providers:HostedAllowed"] = "true" };
        var tasks = new[] { "Explain", "AnswerQuestion", "PracticeQuestions", "Hint", "Summarize", "Tutor" };
        for (var i = 0; i < tasks.Length; i++) settings[$"Orbit:Ai:Providers:HostedAccess:Student:{i}"] = tasks[i];
        return TestWorld.BuildServices(true, settings, s => { Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy()); Replace<IChatModelProvider>(s, model); });
    }

    public static async Task RunAsync(TestWorld world)
    {
        Verify.Section("Student tutor: numerical questions (simulated provider)");
        Answers();
        Solutions();
        Questions();
        await world.ResetAiTablesAsync();
        var (node, _, _) = await SeedAsync(world);
        await FlowAsync(world, node);
    }

    /// <summary>A whole tutor session through the real service: the question is asked, answered and marked.</summary>
    private static async Task FlowAsync(TestWorld world, Guid node)
    {
        var who = world.Independent;
        var number = 0;
        async Task<(TutorQuestion? Question, TutorView? View, Model Model)> Play(string question, string expected, string? given)
        {
            var model = new Model(question, expected);
            await using var services = Build(model);
            Task<T> Learn<T>(Func<StudentAiLearningService, Task<T>> work) => Run(services, s => work(s.GetRequiredService<StudentAiLearningService>()));
            var started = await Learn(s => s.StartTutorAsync(who, new(node, "force mass acceleration " + ++number, null, "ar", true), default));
            if (started is not { View: { } view, SessionId: { } session }) { Verify.That(false, "the session starts: " + started.Status); return (null, null, model); }
            var open = (await Learn(s => s.GetAsync(who, session, default)))!.State.Tutor!.Questions[^1];
            if (given is null) return (open, view, model);
            var (status, next) = await Learn(s => s.TutorTurnAsync(who, session, new(Guid.NewGuid(), view.Version, "Answer", given, open.Id), default));
            Verify.That(status == "Ok", $"the answer «{given}» is taken ({status})");
            if (status == "Ok" && next!.Steps[^1].Feedback is { Result: "Incorrect" } && open.Kind == "num")
            {
                // After a wrong calculation the lesson must go on: a new explanation, an answer to its question, and the next step.
                var (again, taught) = await Learn(s => s.TutorTurnAsync(who, session, new(Guid.NewGuid(), next.Version, "Continue", null, null), default));
                Verify.That(again == "Ok" && taught!.Steps.Any(x => x.Kind == "Reteach"), $"after a wrong calculation the idea is explained again ({again})");
                if (taught?.Steps.LastOrDefault(x => x.Question?.Open == true)?.Question is { } last)
                {
                    var (replied, after) = await Learn(s => s.TutorTurnAsync(who, session, new(Guid.NewGuid(), taught.Version, "Answer", "2", last.Id), default));
                    Verify.That(last.Kind == "num" && last.Prompt.Contains("من 4 م/ث إلى 12 م/ث") && after?.Steps.LastOrDefault(x => x.Feedback is not null)?.Feedback?.Result == "Correct", $"the same calculation is asked again with other numbers and marked ({last.Prompt})");
                    var (moved, _) = after is null ? (replied, null) : await Learn(s => s.TutorTurnAsync(who, session, new(Guid.NewGuid(), after.Version, "Continue", null, null), default));
                    Verify.That(moved == "Ok", $"and the student can go on afterwards ({last.Kind}: {last.Prompt} / {replied} / {moved})");
                }
            }
            return (open, next, model);
        }

        var (asked, right, judge) = await Play(Asked, Definition, "1");
        var mark = right?.Steps.LastOrDefault(s => s.Feedback is not null)?.Feedback;
        Verify.That(mark?.Result == "Correct", $"the reported case: 2 to 6 m/s in 4 s, the answer 1 is correct ({mark?.Result})");
        Verify.That(asked is { Kind: "num", Expected: "1 m/s²" } && judge.Judged == 0, $"its expected answer is the number, and no model judges it ({asked?.Kind}: {asked?.Expected})");

        var (_, wrong, _) = await Play(Asked, Definition, "2");
        mark = wrong?.Steps.LastOrDefault(s => s.Feedback is not null)?.Feedback;
        Verify.That(mark is { Result: "Incorrect", CorrectAnswer: "1 m/s²" } && mark.Explanation.Contains("(6 m/s − 2 m/s) ÷ 4 s = 1 m/s²"), $"a wrong answer shows the result, its unit and the steps ({mark?.CorrectAnswer} | {mark?.Explanation})");
        Verify.That(!Definition.Contains(mark?.CorrectAnswer ?? Definition), "and never a definition");

        foreach (var given in new[] { "1.0", "١", "1 m/s²", "١ م/ث²", "100 cm/s²", "a = (6 - 2) / 4 = 1" })
            Verify.That((await Play(Asked, Definition, given)).View?.Steps.LastOrDefault(s => s.Feedback is not null)?.Feedback?.Result == "Correct", $"«{given}» is correct in a session");

        // A calculation without a decidable result is not asked at all: the student gets a question in words.
        var (instead, _, _) = await Play("صندوق كتلته 5 kg تدفعه قوة 20 N على أرض خشنة فيها احتكاك، فما تسارعه؟", Definition, null);
        Verify.That(instead is not null && !NumericProblem.IsNumeric(instead.Prompt, instead.Expected), $"a calculation ORBIT cannot verify is never asked ({instead?.Kind}: {instead?.Prompt})");
        // A question in words still goes to the judge.
        var (words, _, judging) = await Play("لماذا تتغير سرعة الدراجة عندما يضغط الراكب على المكابح؟", "تتغير سرعتها لأن قوة الاحتكاك تبطئ العجلات.", "لأن الهواء بارد");
        Verify.That(words?.Kind == "short" && judging.Judged == 1, "a conceptual question is judged by its meaning as before");
        await SavedSessionAsync(world, node);
    }

    /// <summary>A session saved before this fix has the calculation open as a question in words. It is marked rightly when the student returns.</summary>
    private static async Task SavedSessionAsync(TestWorld world, Guid node)
    {
        var who = world.Independent;
        async Task<(TutorFeedback? Feedback, int Judged)> Return(string prompt, string expected, string given)
        {
            var model = new Model("لماذا يحتاج الجسم إلى قوة حتى تتغير سرعته؟", "يحتاج إلى قوة لأن السرعة لا تتغير من دون قوة محصلة.");
            await using var services = Build(model);
            var started = await Run(services, s => s.GetRequiredService<StudentAiLearningService>().StartTutorAsync(who, new(node, "force mass acceleration " + Guid.NewGuid().ToString("N")[..4], null, "ar", true), default));
            var session = started.SessionId!.Value;
            await Run(services, async s =>
            {
                var db = s.GetRequiredService<OrbitIdentityContext>();
                var row = await db.Set<AiLearningSession>().SingleAsync(x => x.Id == session);
                var state = JsonSerializer.Deserialize<LearningState>(row.StateJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
                (state.Tutor!.Questions[^1].Prompt, state.Tutor.Questions[^1].Expected) = (prompt, expected);
                row.StateJson = JsonSerializer.Serialize(state, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                return await db.SaveChangesAsync();
            });
            var view = (await Run(services, s => s.GetRequiredService<StudentAiLearningService>().TutorAsync(who, session, default))).View!;
            var (_, next) = await Run(services, s => s.GetRequiredService<StudentAiLearningService>().TutorTurnAsync(who, session, new(Guid.NewGuid(), view.Version, "Answer", given, view.Steps.Last(x => x.Question is not null).Question!.Id), default));
            return (next?.Steps.LastOrDefault(x => x.Feedback is not null)?.Feedback, model.Judged);
        }
        var saved = await Return(Asked, Definition, "1");
        Verify.That(saved is { Feedback.Result: "Correct", Judged: 0 }, $"a calculation saved before the fix is marked rightly ({saved.Feedback?.Result})");
        var open = await Return("صندوق كتلته 5 kg تدفعه قوة 20 N على أرض خشنة فيها احتكاك، فما تسارعه؟", Definition, "3");
        Verify.That(open is { Feedback.Result: "NotAssessed", Judged: 0 }, $"a saved calculation without a verified result is not counted as wrong ({open.Feedback?.Result})");
    }

    private static void Answers()
    {
        void Mark(string given, string expected, NumericMark mark) => Verify.That(NumericAnswer.Judge(given, expected) == mark, $"«{given}» for {expected}: {mark} ({NumericAnswer.Judge(given, expected)})");
        foreach (var given in new[] { "1", "1.0", "١", "١٫٠", "1,0", "+1", "1 m/s²", "1m/s^2", "1 m/s2", "1 M/S^2", "1 m s^-2", "١ م/ث²", "1 م/ث2", "1 م/ث/ث", "1 متر/ثانية²", "1 متر لكل ثانية مربعة", "متر في الثانية المربعة 1", "1 metre per second squared", "100 cm/s²", "4/4", "واحد", "التسارع = 1", "التسارع يساوي ١ م/ث²",
            "a = (6-2)/4 = 1 m/s²", "الجواب هو 1.", "1 تقريبًا", "1.01" }) Mark(given, "1 m/s²", NumericMark.Correct);
        foreach (var given in new[] { "2", "-1", "0", "10", "0.1", "1.1", "8/4", "اثنان", "2 m/s²", "3 م/ث" }) Mark(given, "1 m/s²", NumericMark.Incorrect);
        foreach (var given in new[] { "1 m/s", "1 N", "1 كغ" }) Mark(given, "1 m/s²", NumericMark.WrongUnit);
        foreach (var given in new[] { "التسارع هو تغير السرعة", "1 أو 2", "لا أعرف", "1 تفاحة", "" }) Mark(given, "1 m/s²", NumericMark.Unreadable);
        Mark("72 km/h", "20 m/s", NumericMark.Correct); Mark("20", "20 m/s", NumericMark.Correct); Mark("72", "20 m/s", NumericMark.Incorrect);
        Mark("2,500", "2500 J", NumericMark.Correct); Mark("2.5 kJ", "2500 J", NumericMark.Correct); Mark("٢٥٠٠ جول", "2500 J", NumericMark.Correct);
        Mark("33.3", "33.333 m/s", NumericMark.Correct); Mark("0.33", "0.33333 m", NumericMark.Correct); Mark("5 × 10^-7", "5 × 10^-7 m", NumericMark.Correct); Mark("0.0000005 m", "5 × 10^-7 m", NumericMark.Correct);
        Mark("-2", "-2 m/s²", NumericMark.Correct); Mark("−2", "-2 m/s²", NumericMark.Correct); Mark("2", "-2 m/s²", NumericMark.Incorrect);
        Mark("20 كغ.م/ث", "20 kg·m/s", NumericMark.Correct); Mark("20 N·s", "20 kg·m/s", NumericMark.Correct); Mark("20 kg", "20 kg·m/s", NumericMark.WrongUnit);
        Mark("49", "50", NumericMark.Incorrect); Mark("50.0", "50", NumericMark.Correct); Mark("0", "0 N", NumericMark.Correct); Mark("خمسة وعشرين نيوتن", "25 N", NumericMark.Correct);
    }

    private static void Solutions()
    {
        void Solves(string prompt, string? answer)
        {
            var found = NumericProblem.Solve(prompt);
            Verify.That(found?.Answer == answer, $"{prompt} => {answer ?? "undecided"} ({found?.Answer ?? "undecided"})");
            if (found is not null) Verify.That(found.Working.TrimEnd().EndsWith(found.Answer, StringComparison.Ordinal) || found.Value < 0 || found.Unit.Length == 0 || found.Unknown == "a", $"its steps end with the result: {found.Working.ReplaceLineEndings(" / ")}");
        }
        // Changes of speed, in every order and wording.
        Solves(Asked, "1 m/s²");
        Solves("ماذا يحدث لتسارع دراجة إذا زادت سرعتها من صفر إلى عشرة أمتار في الثانية خلال ثانيتين؟", "5 m/s²");
        Solves("إذا زادت سرعة كرة من عشرة أمتار في الثانية إلى عشرين متراً في الثانية خلال ثانيتين، ما هو تغير سرعتها؟", "10 m/s");
        Solves("سرعة ابتدائية 2 م/ث وسرعة نهائية 6 م/ث خلال زمن 4 ث. احسب التسارع.", "1 m/s²");
        Solves("السرعة النهائية 6 m/s والسرعة الابتدائية 2 m/s والزمن 4 s، ما مقدار التسارع؟", "1 m/s²");
        Solves("A car with an initial velocity of 2 m/s and a final velocity of 6 m/s takes 4 seconds. What is its acceleration?", "1 m/s²");
        Solves("A car goes from 2 to 6 m/s in 4 s. What is its acceleration?", "1 m/s²");
        Solves("A car has 2 m/s initial velocity and 6 m/s final velocity after 4 s. Calculate the acceleration.", "1 m/s²");
        Solves("What is the acceleration of a train that slows from 20 m/s to 10 m/s in 5 s?", "-2 m/s²");
        Solves("A car travelling at 20 m/s comes to a stop in 5 s. What is its acceleration?", "-4 m/s²");
        Solves("تنطلق سيارة من السكون وتصل سرعتها إلى 72 km/h خلال 10 s. ما تسارعها؟", "2 m/s²");
        Solves("تنطلق سيارة من السكون بتسارع 3 م/ث² لمدة 4 ثوانٍ. ما سرعتها النهائية؟", "12 m/s");
        Solves("تتحرك كرة بسرعة ابتدائية 2 m/s بتسارع 3 m/s² لمدة 4 s. ما سرعتها النهائية؟", "14 m/s");
        Solves("ما الزمن اللازم لتزداد سرعة سيارة من 5 m/s إلى 15 m/s بتسارع 2 m/s²؟", "5 s");
        // Relations of three quantities.
        Solves("تؤثر قوة محصلة مقدارها 10 N في جسم كتلته 2 kg. ما مقدار تسارعه؟", "5 m/s²");
        Solves("ما القوة اللازمة لإكساب جسم كتلته 500 g تسارعًا مقداره 4 m/s²؟", "2 N");
        Solves("An object with a net force of 12 N accelerates at 3 m/s². What is its mass?", "4 kg");
        Solves("تدفع قوة مقدارها 20 نيوتن صندوقًا مسافة 3 أمتار في اتجاه القوة. احسب الشغل.", "60 J");
        Solves("A car covers 120 km in 2 hours. What is its average speed?", "60 km/h");
        Solves("A car covers 120 km in 2 hours. What is its average speed in m/s?", "16.667 m/s");
        Solves("كم مترًا يقطع عداء سرعته 5 م/ث خلال دقيقتين؟", "600 m");
        Solves("How long does a car need to cover 100 m at 20 m/s?", "5 s");
        Solves("تبذل آلة شغلًا مقداره 600 J خلال 30 s. ما قدرتها؟", "20 W");
        Solves("ما زخم كرة كتلتها 2 كغ وسرعتها 3 م/ث؟", "6 kg·m/s");
        Solves("What is the kinetic energy of a 2 kg ball moving at 3 m/s?", "9 J");
        Solves("ما وزن جسم كتلته 5 kg؟", "49 N");
        Solves("ما كثافة جسم كتلته 27 g وحجمه 10 cm³؟", "2.7 g/cm³");
        Solves("What is the resistance when the voltage is 12 V and the current is 3 A?", "4 Ω");
        Solves("What is the pressure when a force of 100 N acts on an area of 2 m²?", "50 Pa");
        Solves("تؤثر في صندوق قوتان: 10 N نحو اليمين و4 N نحو اليسار. ما القوة المحصلة؟", "6 N");
        Solves("موجة ترددها 5 Hz وطولها الموجي 2 m. ما سرعتها؟", "10 m/s");
        Solves("كم ثانية في 3 دقائق؟", "180 s"); Solves("Convert 2.5 km to m.", "2500 m");
        Solves("ما ناتج 3 + 4 × 2؟", "11"); Solves("ما قيمة x في المعادلة 2x + 3 = 7؟", "2");
        // Not decided: a number, an angle, friction or a direction that could change the result.
        foreach (var prompt in new[] { "3 boxes of mass 5 kg are pushed with 30 N. What is their acceleration?", "ما الشغل إذا أثرت قوة 10 N بزاوية 60° وتحرك الجسم 2 m؟", "صندوق كتلته 5 kg تدفعه قوة 20 N مع وجود احتكاك، ما تسارعه؟",
            "قوتان 3 N و 4 N متعامدتان. ما محصلتهما؟", "سيارتان سرعتاهما 10 m/s و 20 m/s، ما التسارع خلال 5 s؟", "ما وزن جسم كتلته 5 kg على القمر؟", "تتحرك سيارة بتسارع 2 m/s² لمدة 3 s، ما المسافة؟", "ما الشغل المبذول إذا حمل طفل حقيبة وزنها 20 N ومشى 10 m؟" }) Solves(prompt, null);
    }

    private static void Questions()
    {
        TutorQuestion? Made(string prompt, string expected) => TutorNumeric.Verified(new TutorQuestion { Prompt = prompt, Expected = expected }, true);
        Verify.That(Made(Asked, Definition) is { Kind: "num", Expected: "1 m/s²", Relation: "a = Δv / t", Working: not null, SlipValue: "1.5 m/s²" }, "a calculation gets ORBIT's own result instead of the model's definition");
        Verify.That(Made(Asked, "التسارع يساوي 1 م/ث².") is { Kind: "num", Expected: "1 m/s²" }, "a right result of the model becomes the same numerical question");
        Verify.That(NumericProblem.WithOtherNumbers("إذا زادت سرعة كرة من عشرة أمتار في الثانية إلى عشرين متراً في الثانية خلال ثانيتين، ما تسارعها؟").FirstOrDefault() is { } other && NumericProblem.Solve(other)?.Answer == "10 m/s²", "a question with numbers in words can be asked again too");
        Verify.That(Made(Asked, "التسارع يساوي 3 م/ث².") is null, "a model that states another result makes the question unusable");
        foreach (var (prompt, expected) in new[] { ("ما تعريف التسارع؟", Definition), ("ما وحدة قياس التسارع؟", "المتر لكل ثانية مربعة."), ("إذا زادت سرعة كرة من 2 م/ث إلى 6 م/ث، فماذا يحدث لتسارعها؟", "يصبح لها تسارع لأن سرعتها تغيرت."),
            ("إذا حمل طفل كيساً ثقيلاً ومشى مسافة عشرة أمتار، هل يحدث شغل على الكيس بسبب قوة الحمل؟", "لا يحدث شغل لأن قوة الحمل عمودية على الحركة."), ("ما نص قانون نيوتن 2؟", "القوة تساوي الكتلة في التسارع."), ("What happens to the acceleration when a force of 10 N becomes 20 N?", "It doubles because the force doubles.") })
            Verify.That(Made(prompt, expected) is { Kind: "short" } kept && kept.Expected == expected, $"a question in words stays one: {prompt}");
        var choice = new TutorQuestion { Prompt = Asked, Expected = "1 م/ث²", Options = ["1 م/ث²", "2 م/ث²", "8 م/ث²"] };
        Verify.That(TutorNumeric.Verified(choice, true) == choice && choice.Kind == "short", "a question with choices keeps its fixed answer");

        LearningQuestion Practice(string prompt, string key) => new(1, "SHORT", prompt, [], key, "", "");
        Verify.That(PracticeKeyVerifier.VerifyCalculation(Practice(Asked, "1 m/s²")) == true && PracticeKeyVerifier.VerifyCalculation(Practice(Asked, "2 m/s²")) == false && PracticeKeyVerifier.VerifyCalculation(Practice(Asked, Definition)) == false, "practice: only the calculated result is accepted as key");
        Verify.That(new[] { "1", "١", "1.0", "1 م/ث²" }.All(x => PracticeKeyVerifier.IsSameNumber(Practice(Asked, "1 m/s²"), x)) && !PracticeKeyVerifier.IsSameNumber(Practice(Asked, "1 m/s²"), "2"), "practice: the same number is accepted with and without its unit");
        Verify.That(PracticeReview.Why(new LearningState(), Practice(Asked, "1 m/s²"))?.Contains("÷ 4 s = 1 m/s²") == true, "practice: the finished question shows the steps");
    }
}
