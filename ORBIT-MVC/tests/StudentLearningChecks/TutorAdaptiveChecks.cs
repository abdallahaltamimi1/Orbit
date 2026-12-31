using Orbit.Ai.Rag;
using Orbit.Web.Ai.StudentLearning.Tutor;

/// <summary>The adaptive loop's rules without a model. The Arabic texts are from the manual test of 2026-12-22, where the tutor repeated an example and changed the idea.</summary>
internal static class TutorAdaptiveChecks
{
    private const string Force = "ماذا يحدث للتسارع عندما تبقى الكتلة ثابتة وتزداد القوة المحصلة؟", ForceAnswer = "عندما تبقى الكتلة ثابتة يزداد التسارع كلما زادت القوة المحصلة.";
    private const string Mass = "ماذا يحدث للتسارع عندما تبقى القوة المحصلة ثابتة وتزداد الكتلة؟", MassAnswer = "يقل التسارع كلما زادت الكتلة إذا بقيت القوة المحصلة ثابتة.";
    private const string Shown = "صندوق كتلته 4 kg تؤثر فيه قوة محصلة مقدارها 12 N، فيكون تسارعه 3 m/s². [S1]";

    // Fixed, so every run checks exactly the same thing. A seeded Random always gives the same order of values.
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);
    private const int Seeds = 25;

    public static void Run(Action<bool, string> check)
    {
        var options = new TutorOptions();
        var idea = TutorIdea.Detect(Force, ForceAnswer);
        check(idea is { Relation: "F = m a", Cause: "F", Effect: "a", Constant: "m" }, "force and acceleration read as one idea");
        check(TutorIdea.Detect(Mass, MassAnswer) is { Cause: "m", Effect: "a", Constant: "F" }, "mass and acceleration read as another idea");
        check(TutorIdea.Detect("What happens to the acceleration when the mass stays the same and the net force increases?", null) is { Constant: "m" }, "English idea");
        check(TutorIdea.Detect("ما القصور الذاتي؟", "ممانعة الجسم لتغيير حالته الحركية.") is null, "an idea without two quantities is not guessed");

        // A wrong answer is kept with its question; only the same idea, answered without help, corrects it.
        var concept = new TutorConcept { Key = "c1", Name = "قانون نيوتن الثاني", Relations = ["F = m a"] };
        var state = new TutorState { Concepts = [concept], Current = "c1" };
        TutorQuestion Ask(string id, string prompt, string expected, string? reassesses = null)
        {
            var question = new TutorQuestion { Id = id, Concept = "c1", Prompt = prompt, Expected = expected, Level = concept.Level, Reassesses = reassesses };
            state.Questions.Add(question);
            return question;
        }
        void Answer(TutorQuestion question, string result) => TutorProgress.Record(state, question, "x", result, null, Now, options);
        var single = new TutorState { Current = "first", Guided = true, Concepts = [new TutorConcept { Key = "first" }] };
        var checkOne = new TutorQuestion { Id = "only", Concept = "first", Prompt = Force, Expected = ForceAnswer };
        single.Questions.Add(checkOne);
        TutorProgress.Record(single, checkOne, ForceAnswer, "Correct", null, Now, options);
        check(TutorProgress.Next(single) == "Summary", "one correct answer ends a single idea");
        check(TutorProgress.Allowed(single, options).Contains("Practice") && TutorProgress.Open(single) is null, "practice only on request");
        single.Upcoming = ["Mass"];
        check(TutorProgress.Next(single) == "Idea", "another idea is available by choice");
        Answer(Ask("q1", Force, ForceAnswer), "Incorrect");
        check(TutorProgress.Next(state) == "Reteach", "one incorrect answer calls for a simpler explanation");
        var wrong = TutorProgress.Misconception(concept);
        check(wrong is { QuestionId: "q1" } && wrong.Idea!.Same(idea), "the wrong idea is kept with its question");
        check(wrong!.Point == "second-force" && TutorText.Targets(Force, ForceAnswer, concept, wrong) == true && TutorText.Targets(Mass, MassAnswer, concept, wrong) == false, "a question about mass does not check the idea about force");
        check(!TutorProgress.Allowed(state, options).Contains("Focus"), "no new concept before the new check");
        var hinted = Ask("q2", Force, ForceAnswer, wrong!.Id);
        hinted.Hinted = true;
        Answer(hinted, "Correct");
        check(TutorProgress.Misconception(concept) is not null, "a correct answer after a hint is not enough");
        Answer(Ask("q3", Force, ForceAnswer, wrong.Id), "Correct");
        check(TutorProgress.Misconception(concept) is null && concept.Level == 1, "corrected, and the level waits");
        check(TutorProgress.Next(state) == "Summary", "one correct replacement can finish an unplanned lesson");
        Answer(Ask("q4", Mass, MassAnswer), "Correct");
        check(concept.Level == 2 && TutorProgress.Allowed(state, options).Contains("Focus"), "two correct answers raise the level");

        ThirdLaw(check, options);
        Points(check);
        Leaks(check);

        // Repetition.
        check(TutorText.RepeatsExample("تؤثر قوة محصلة 12 N في صندوق كتلته 4 kg فيتسارع بمقدار 3 m/s² [S1].", [Shown]), "the same numbers are the same example");
        check(!TutorText.RepeatsExample("يدفع عامل عربة تسوق فارغة ثم مملوءة بالقوة نفسها، فتتسارع الفارغة أكثر [S1].", [Shown]), "another example is accepted");
        check(TutorText.RepeatsQuestion(Force, [Force]) && !TutorText.RepeatsQuestion(Mass, [Force]), "similar words with another idea are not a repetition");

        // Everything ORBIT writes: new numbers, the right idea, and a key the calculation check confirms.
        foreach (var arabic in new[] { true, false })
        foreach (var pair in new TutorIdea[]
                 {
                     new("F = m a", "F", "a", "m"), new("F = m a", "m", "a", "F"), new("F = m a", "m", "F", "a"), new("W = F d", "F", "W", "d"), new("W = F d", "d", "W", "F"), new("W = F d", "d", "F", "W"),
                     new("v = d / t", "v", "d", "t"), new("v = d / t", "t", "d", "v"), new("v = d / t", "v", "t", "d"), new("P = W / t", "W", "P", "t"), new("P = W / t", "t", "P", "W"), new("P = W / t", "t", "W", "P")
                 })
        {
            var label = $"{pair.Relation}, {pair.Cause} to {pair.Effect}, {(arabic ? "ar" : "en")}";
            for (var seed = 0; seed < Seeds; seed++)
            {
                var example = TutorCalculation.ComparisonExample(pair, arabic, After(Shown), new Random(seed));
                check(example is not null && !TutorText.SameNumbers(example, [Shown]), $"comparison example: {label}, seed {seed}");
                var question = TutorCalculation.ComparisonQuestion(pair, 1, arabic, After(Shown, example!), new Random(seed));
                check(question is not null && question.Idea == pair && !CalculationCheck.SameQuantity(question.Expected, question.SlipValue!), $"comparison question: {label}, seed {seed}");
                check(!TutorLeak.Reveals(question!.Prompt, question.Expected, [Shown, example!]), $"the example does not give the answer: {label}, seed {seed}");
                var again = TutorCalculation.ComparisonQuestion(pair, 1, arabic, After(Shown, example!), new Random(seed));
                check(again!.Prompt == question.Prompt, $"the same seed gives the same question: {label}, seed {seed}");
            }
        }
    }

    /// <summary>The recorded session of the second manual test: "the bigger object exerts a bigger force" was followed by a question about the two bodies.</summary>
    private static void ThirdLaw(Action<bool, string> check, TutorOptions options)
    {
        const string first = "ماذا يحدث لقوتا الفعل ورد الفعل عند التصادم بين جسمين؟", expected = "القوتان متساويتان في المقدار، لكن الجسم الأقل كتلة يتسارع أكثر.";
        const string given = "الجسم الأكبر يؤثر بقوة أكبر على الجسم الأصغر.";
        const string bodies = "عند التصادم بين جسمين، هل تؤثر قوة الفعل وقوة رد الفعل في جسم واحد أم في جسمين مختلفين؟", bodiesAnswer = "تؤثر قوتا الفعل ورد الفعل في جسمين مختلفين.";
        const string definition = "عندما يصطدم جسمان، تؤثر كل منهما في الأخرى بقوة متساوية في المقدار ومعاكسة في الاتجاه، لكن الجسم الأقل كتلة يتسارع أكثر [S1].";
        var concept = new TutorConcept { Key = "c1", Name = "قانون نيوتن الثالث" };
        var state = new TutorState { Concepts = [concept], Current = "c1" };
        void Answer(TutorQuestion question, string text, string result)
        {
            question.Concept = "c1";
            state.Questions.Add(question);
            TutorProgress.Record(state, question, text, result, null, Now, options, null);
        }
        Answer(new() { Id = "q1", Prompt = first, Expected = expected }, given, "Incorrect");
        var wrong = TutorProgress.Misconception(concept);
        check(wrong is { Point: "third-size", ConceptId: "c1", StudentAnswer: given, Status: "Open", Statement.Length: > 0, Understanding.Length: > 0 }, "the exact wrong idea is about the size of the forces");
        check(TutorText.Targets(bodies, bodiesAnswer, concept, wrong!) == false, "a question about the two bodies does not check the size of the forces");
        var cases = TutorPoint.Find("third-size")!.Cases;
        check(cases.All(c => TutorText.Targets(c.Question.Ar, c.Expected.Ar, concept, wrong!) == true), "ORBIT's own questions check the size of the forces");
        check(!TutorText.IsConcrete(definition, []) && TutorText.IsConcrete("يدفع السباح جدار المسبح إلى الخلف، فيدفعه الجدار إلى الأمام. [S1]", []), "the rule in other words is not an example");
        Answer(new() { Id = "q2", Prompt = first, Expected = expected, Reassesses = wrong!.Id, Repeated = true }, expected, "Correct");
        check(wrong.Status == "Rechecking", "repeating a question whose answer was shown is not enough");
        Answer(new() { Id = "q3", Prompt = cases[0].Question.Ar, Expected = cases[0].Expected.Ar, Reassesses = wrong.Id }, "متساويتان", "Correct");
        check(wrong.Status == "Corrected", "a new situation in the student's own words corrects it");
    }

    private static TutorSeen After(params string[] shown) => new(shown, shown, []);

    /// <summary>An example and the questions around it: no shared answer, in any unit, for every relation, level and quantity, over a whole session.</summary>
    private static void Leaks(Action<bool, string> check)
    {
        const string solved = "A box of mass 4 kg has a net force of 12 N. F = m a, a = 12 N / 4 kg = 3 m/s².";
        foreach (var (prompt, expected, leaks, label) in new[]
                 {
                     ("A cart of mass 4 kg accelerates at 3 m/s². What is the net force?", "12 N", true, "the same case, another quantity asked"),
                     ("An object of mass 4000 g accelerates at 3 m/s². What is the net force on it?", "12 N", true, "the same case in grams"),
                     ("A net force of 0.012 kN acts on an object of mass 4000 g. What is its acceleration?", "3 m/s²", true, "the same case in other units"),
                     ("A cart of mass 6 kg accelerates at 2 m/s². What is the net force?", "12 N", true, "another case with the same answer"),
                     ("عربة كتلتها ٤ كغ تسارعها ٣ م/ث². ما القوة المحصلة؟", "١٢ نيوتن", true, "the same case in Arabic digits and units"),
                     ("A cart of mass 5 kg accelerates at 2 m/s². What is the net force?", "10 N", false, "another case"),
                     ("A cart of mass 4 kg accelerates at 5 m/s². What is the net force?", "20 N", false, "one given value in common")
                 })
            check(TutorLeak.Reveals(prompt, expected, [solved]) == leaks, "leak: " + label);
        // Without numbers: only a sentence that says the answer itself counts, not one about the same idea.
        const string asked = "لماذا تنزلق السيارة على الطريق الجليدي؟", answer = "تنزلق السيارة لأن قوة الاحتكاك بين العجلات والجليد صغيرة.";
        check(TutorLeak.Reveals(asked, answer, ["في الشتاء تنزلق السيارة لأن قوة الاحتكاك بين العجلات والجليد صغيرة جدًا. [S1]"]), "leak: the example says the answer");
        check(!TutorLeak.Reveals(asked, answer, ["يمشي الولد على أرض خشنة ولا ينزلق، لأن الاحتكاك كبير. [S1]"]), "no leak: another situation of the same idea");

        // A session per relation: examples and questions take turns, and nothing already shown answers the next question.
        foreach (var relation in new[] { "F = m a", "W = F d", "v = d / t", "P = W / t" })
        foreach (var level in new[] { 1, 2, 3 })
        for (var seed = 0; seed < Seeds; seed++)
        {
            var random = new Random(seed);
            var (examples, numbers) = (new List<string>(), new List<string>());
            for (var turn = 1; turn <= 3; turn++)
            {
                var label = $"{relation}, level {level}, turn {turn}, seed {seed}";
                var question = TutorCalculation.Create(relation, level, seed % 2 == 0, new(examples, numbers, []), random);
                check(question is not null && !TutorLeak.Reveals(question.Prompt, question.Expected, examples), "question without a leak: " + label);
                numbers.Add(question!.Prompt + " " + question.Expected);
                var example = TutorCalculation.Example(relation, level, seed % 2 == 0, new(examples, numbers, [question]), random, null);
                check(example is not null && !TutorLeak.Reveals(question.Prompt, question.Expected, [example]), "example beside an open question: " + label);
                examples.Add(example!);
                numbers.Add(example!);
            }
        }
    }

    /// <summary>Every situation ORBIT wrote: concrete, in one language, and about its own point only.</summary>
    private static void Points(Action<bool, string> check)
    {
        foreach (var point in TutorPoint.All)
        {
            check(point.States(point.Right.Ar) && point.States(point.Right.En), "the rule is recognised: " + point.Id);
            foreach (var one in point.Cases)
            {
                foreach (var other in point.Cases)
                    check(!TutorLeak.Reveals(other.Question.Ar, other.Expected.Ar, [one.Example.Ar]) && !TutorLeak.Reveals(other.Question.En, other.Expected.En, [one.Example.En]), "no example answers a question of its point: " + point.Id + ": " + one.Example.En + " / " + other.Question.En);
                check(TutorText.IsConcrete(one.Example.Ar, []) && TutorText.IsConcrete(one.Example.En, []), "concrete example: " + point.Id);
                foreach (var text in new[] { one.Example, one.Question, one.Expected, one.Hint })
                    check(EducationalContentCheck.EnglishWord(text.Ar) is null && EducationalContentCheck.FirstProblem(text.Ar) is null && EducationalContentCheck.FirstProblem(text.En) is null, "clean text: " + point.Id);
            }
        }
    }
}
