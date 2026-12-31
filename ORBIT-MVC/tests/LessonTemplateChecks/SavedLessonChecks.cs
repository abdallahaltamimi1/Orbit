using System.Text.Json;
using Orbit.Ai.Lessons;
using Orbit.Ai.Validation;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.Model;
using Orbit.Web.Ai.TeacherStudio.Planning;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Adapters;
using Orbit.Web.Data;

/// <summary>
/// The four problems of the lesson saved in the manual acceptance test of 2026-12-24: a result inside "given", a calculated answer without a calculation, an
/// activity that cannot be done, and right questions about a conditional relation that were refused. Then the same rules on invented cases of other subjects
/// and in English, each with wrong ones beside the right ones. No database, no model.
/// </summary>
internal static class SavedLessonChecks
{
    private static readonly LessonTeachingRules Rules = new(new LessonTeachingPlan());

    public static void Run(Action<bool, string> check)
    {
        Saved(check);
        Examples(check);
        Activities(check);
        Relations(check);
    }

    private static JsonElement Fixture()
    {
        var folder = new DirectoryInfo(Environment.CurrentDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "Orbit.Ai", "tests", "fixtures"))) folder = folder.Parent;
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(folder!.FullName, "Orbit.Ai", "tests", "fixtures", "saved-lesson-20261224.json"))).RootElement;
    }

    private static List<string> Refused(string given, string question, string[] steps, string answer, bool arabic) =>
        Rules.Check(new() { Examples = [new(new(given, 1), question, steps.Select(x => new CitedText(x, 1)).ToList(), new(answer, 1), [], new(1, "")) { Id = "example-1" }] }, arabic).Select(x => x.Rule).ToList();

    private static List<string> ActivityProblems(string question, string prediction, string[] steps, string conclusion, params GeneratedColumn[] columns) =>
        Rules.Check(new() { Activities = [new(question, prediction, [], steps, columns.Length > 0, [], [], [], columns, [], conclusion, "", new(1, "")) { Id = "experiment-1" }] }, true).Select(x => x.Rule).ToList();

    // ---- The saved lesson itself -------------------------------------------------------------------------------------------------------------------

    private static void Saved(Action<bool, string> check)
    {
        var saved = Fixture();
        var draft = new TeacherAiDraft { Id = Guid.NewGuid(), Topic = saved.GetProperty("topic").GetString()!, Workflow = "Create", Language = "ar", Strategy = "pbl,game", Format = "pptx", DurationMinutes = 45, LessonSource = "Official",
            SectionsJson = saved.GetProperty("sections").GetRawText(), SourcesJson = saved.GetProperty("sources").GetRawText(), AssessmentJson = saved.GetProperty("assessment").GetRawText() };
        var page = LessonModelChecks.Page(draft);
        var teaching = LessonDocument.Of(page).Teaching;
        check(teaching.Examples.Count == 0, "saved lesson: the example that holds its own answer is not taught");
        check(teaching.Investigation is null && teaching.ActivityGaps.Contains("Procedure"), $"saved lesson: the activity without instructions is incomplete ({string.Join(", ", teaching.ActivityGaps)})");
        check(LessonDocument.Of(page).LeftOut.Any(x => x.Id.StartsWith("experiment", StringComparison.Ordinal) && x.Reason == LeftOutItem.Incomplete), $"saved lesson: the activity is named as incomplete ({string.Join(", ", LessonDocument.Of(page).LeftOut)})");
        check(LessonDocument.Of(page).Lesson.Examples.Count == 1 && LessonDocument.Of(page).LeftOut.Any(x => x.Id.StartsWith("example", StringComparison.Ordinal) && x.Reason == LeftOutItem.Incomplete), "saved lesson: the example stays on the lesson page for the teacher and is named as incomplete");
        var missing = LessonTeachingText.Missing(page.Sections);
        check(missing.Contains("WorkedExample") && missing.Contains("Procedure"), $"saved lesson: the teacher is told what is missing ({string.Join(", ", missing)})");
        var slides = JsonSerializer.Serialize(StudentDeckBuilder.Build(page, "Physics", "9", forStudents: true).Slides, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        check(!slides.Contains("فيكون تسارعه") && !slides.Contains("ما تسارع صندوق كتلته"), "saved lesson: neither is on the slides");

        var source = saved.GetProperty("source").GetString()!;
        foreach (var x in saved.GetProperty("assessment").GetProperty("questions").EnumerateArray().Where(x => x.GetProperty("check").GetString() == "review"))
        {
            var options = x.GetProperty("options").EnumerateArray().Select(y => y.GetString()!).ToList();
            var question = new LearningQuestion(1, "MC", x.GetProperty("prompt").GetString()!, options, "1", "", "");
            check(AnswerValidators.Check(question, [source], true) is { Result: NumericKeyResult.Proven, Evidence: { } evidence } && evidence.Contains("ثابتة"), $"saved lesson: a right question is confirmed by the sentence with its condition: {question.Prompt}");
            foreach (var wrong in new[] { "2", "3" })
                check(AnswerValidators.Check(question with { CorrectAnswer = wrong }, [source], true).Result == NumericKeyResult.Wrong, $"saved lesson: the same question with the wrong key {wrong} is refused");
        }
    }

    // ---- Worked examples ---------------------------------------------------------------------------------------------------------------------------

    private static void Examples(Action<bool, string> check)
    {
        const string box = "صندوق كتلته 4 kg تؤثر فيه قوة محصلة مقدارها 12 N.", asked = "ما تسارع الصندوق؟", result = "تسارع الصندوق 3 m/s².";
        foreach (var (given, question, steps, answer, arabic, problem) in new (string, string, string[], string, bool, string?)[]
                 {
                     // The answer stands in the situation.
                     (box.TrimEnd('.') + "، فيكون تسارعه 3 m/s².", asked, ["نستخدم العلاقة F = m a.", "a = F / m = 12 N / 4 kg = 3 m/s²"], result, true, LessonRule.AnswerLeak),
                     ("A car travels 100 m in 20 s, so its speed is 5 m/s.", "What is the speed of the car?", ["Use v = d / t.", "v = 100 m / 20 s = 5 m/s"], "The speed is 5 m/s.", false, LessonRule.AnswerLeak),
                     ("A car travels 100 m in 20 s at 5 m/s.", "What is the speed of the car?", ["The car moves steadily.", "Its speed is 5 m/s."], "The speed is 5 m/s.", false, LessonRule.AnswerLeak),
                     // The calculation is missing, or it gives something else.
                     (box, asked, ["نستخدم القانون الثاني لنيوتن.", "القوة المحصلة 12 N والكتلة 4 kg."], result, true, LessonRule.NoCalculation),
                     (box, asked, ["نستخدم العلاقة F = m a.", "a = F / m = 12 N / 4 kg = 4 m/s²"], result, true, LessonRule.NoCalculation),
                     ("A car travels 100 m in 20 s.", "What is the speed of the car?", ["The distance is 100 m.", "The time is 20 s."], "The speed is 5 m/s.", false, LessonRule.NoCalculation),
                     // Shown in signs or in words.
                     (box, asked, ["نستخدم العلاقة F = m a.", "a = F / m = 12 N / 4 kg = 3 m/s²"], result, true, null),
                     (box, asked, ["نستخدم العلاقة F = m a.", "نقسم القوة المحصلة 12 N على الكتلة 4 kg فنحصل على 3 m/s²."], result, true, null),
                     ("A car travels 100 m in 20 s.", "What is the speed of the car?", ["Use v = d / t.", "v = 100 m ÷ 20 s = 5 m/s"], "The speed is 5 m/s.", false, null),
                     // The value is really known: the answer is about the other force.
                     ("يدفع كتاب طاولة إلى الأسفل بقوة 10 N.", "ما قوة دفع الطاولة للكتاب؟", ["القوتان متساويتان في المقدار حسب القانون الثالث.", "قوة الكتاب 10 N، فقوة الطاولة 10 N أيضًا."], "تدفع الطاولة الكتاب إلى الأعلى بقوة 10 N.", true, null),
                     // Nothing is calculated.
                     ("في الجملة «قرأ الولد الكتاب» ثلاث كلمات.", "ما الفاعل في الجملة؟", ["نبحث عن الفعل، وهو قرأ.", "نسأل: من الذي قرأ؟ الولد."], "الفاعل هو الولد.", true, null),
                     ("A plant stands in a dark room for a week.", "Why do its leaves turn yellow?", ["The plant needs light to make chlorophyll.", "The room is dark, so no chlorophyll is made."], "Without light the plant makes no chlorophyll.", false, null)
                 })
        {
            var found = Refused(given, question, steps, answer, arabic);
            check(problem is null ? found.Count == 0 : found.Contains(problem), $"example {(problem ?? "accepted")}: {given} -> {steps[^1]} ({string.Join(", ", found)})");
            if (problem is not null) check(LessonTeachingText.Content([new("Examples", "", $"Given: {given}\nFind: {question}\n{string.Join('\n', steps.Select(x => "Step: " + x))}\nAnswer: {answer}")]).Examples.Count == 0, "and it is not on the slides either");
        }
    }

    // ---- Activities --------------------------------------------------------------------------------------------------------------------------------

    private static void Activities(Action<bool, string> check)
    {
        const string question = "كيف تؤثر كتلة العربة في تسارعها؟";
        GeneratedColumn[] table = [new("كتلة العربة", "kg"), new("زمن الحركة", "s")];
        bool Incomplete(params string[] steps) => ActivityProblems(question, "", steps, "يقل التسارع كلما زادت الكتلة.", table).Contains(LessonRule.IncompleteActivity);
        check(Incomplete("ادفع العربة."), "one instruction is no activity");
        check(Incomplete("ادفع العربة.", "ادفع العربة"), "the same instruction twice is one");
        check(Incomplete("ادفع العربة.", "مثال: عربة كتلتها 4 kg تؤثر فيها قوة 12 N."), "a copied example is no instruction");
        check(Incomplete("ادفع العربة.", "يقل التسارع كلما زادت الكتلة."), "the conclusion is no instruction");
        check(!Incomplete("ادفع العربة وهي فارغة.", "ضع كتلة في العربة وادفعها مرة أخرى."), "two different instructions are enough");

        TeachingContent Read(string text) => LessonTeachingText.Content([new(LessonTeachingText.Investigation, "", text)]);
        const string measured = "Question: How does the slope change the time?\nStep: Raise the board.\nStep: Measure the time of the ball.";
        check(Read(measured) is { Investigation: null, ActivityGaps: ["ResultsTable"] }, "students measure without a table: the activity is incomplete and not shown");
        check(Read(measured + "\nTable: Slope; Time (s)") is { Investigation: not null, ActivityGaps: [] }, "with a table it is shown");
        check(Read("Question: What does the letter tell us?\nStep: Read the letter.\nStep: Underline the dates.") is { Investigation: not null, ActivityGaps: [] }, "an activity that measures nothing needs no table");
        check(Read("Question: What does the letter tell us?\nStep: Read the letter.") is { Investigation: null, ActivityGaps: ["Procedure"] }, "one step alone is incomplete in every subject");
    }

    // ---- "Y increases as Z increases while X is constant" ------------------------------------------------------------------------------------------

    private static void Relations(Action<bool, string> check)
    {
        const string newton = "عندما تبقى الكتلة ثابتة يزداد التسارع كلما زادت القوة المحصلة.\nعندما تبقى القوة المحصلة ثابتة يقل التسارع كلما زادت الكتلة.";
        const string gas = "When the temperature stays constant, the pressure decreases as the volume increases. When the volume stays constant, the pressure increases as the temperature increases.";
        const string circuit = "When the voltage is constant, the current decreases as the resistance increases.";
        string[] ar = ["يزداد", "يقل", "لا يتغير"], en = ["It increases", "It decreases", "It stays the same"], boxes = ["الصندوق كتلته 4 kg", "الصندوق كتلته 8 kg", "يتسارعان بنفس المقدار"];
        const string two = "عند تأثير قوة محصلة واحدة في صندوقين، أحدهما كتلته 4 kg والآخر كتلته 8 kg، أيهما يتسارع ";
        string[] wires = ["The wire of 2 Ω", "The wire of 6 Ω", "Both have the same current"];
        const string ohms = "Two wires get the same voltage, one with a resistance of 2 Ω and one with a resistance of 6 Ω. Which has the ";
        // passage | question | options | right key, 0 when ORBIT must leave it undecided
        foreach (var (passage, prompt, options, right) in new (string, string, string[], int)[]
                 {
                     (newton, "ماذا يحدث للتسارع إذا زادت القوة المحصلة والكتلة ثابتة؟", ar, 1),
                     (newton, "ماذا يحدث للتسارع إذا زادت الكتلة وبقيت القوة المحصلة ثابتة؟", ar, 2),
                     (newton, "ماذا يحدث للتسارع إذا قلت الكتلة وبقيت القوة المحصلة ثابتة؟", ar, 1),
                     (newton, two + "أكثر؟", boxes, 1),
                     (newton, two + "أقل؟", boxes, 2),
                     (gas, "What happens to the pressure when the volume increases and the temperature stays constant?", en, 2),
                     (gas, "What happens to the pressure when the temperature increases and the volume stays constant?", en, 1),
                     (gas, "At constant temperature, what happens to the pressure if the volume decreases?", en, 1),
                     (circuit, ohms + "larger current?", wires, 1),
                     (circuit, ohms + "smaller current?", wires, 2),
                     // No condition, another one, or a quantity that the source does not name.
                     (newton, "ماذا يحدث للتسارع إذا زادت القوة المحصلة؟", ar, 0),
                     (newton, "ماذا يحدث للتسارع إذا زادت القوة المحصلة والسرعة ثابتة؟", ar, 0),
                     (newton, "ماذا يحدث للتسارع إذا زادت القوة والكتلة ثابتة؟", ar, 0),
                     (newton, "ماذا يحدث للسرعة إذا زادت القوة المحصلة والكتلة ثابتة؟", ar, 0),
                     (gas, "What happens to the pressure when the volume increases?", en, 0),
                     (gas, "What happens to the density when the volume increases and the temperature stays constant?", en, 0),
                     (gas, "What does not happen to the pressure when the volume increases and the temperature stays constant?", en, 0),
                     // How much is another question.
                     (newton, "ماذا يحدث للتسارع إذا زادت القوة المحصلة والكتلة ثابتة؟", ["يتضاعف", "يقل", "لا يتغير"], 0),
                     // Equal values, no sameness, or two things that differ.
                     (newton, two.Replace("8 kg", "4000 g") + "أكثر؟", boxes, 0),
                     (newton, "صندوقان أحدهما كتلته 4 kg والآخر كتلته 8 kg، أيهما يتسارع أكثر؟", boxes, 0),
                     (circuit, "Two wires get the same current, one with a resistance of 2 Ω and one with a resistance of 6 Ω. Which has the larger current?", wires, 0),
                     (circuit, "Two wires get the same voltage, one with a length of 2 m and one with a length of 6 m. Which has the larger current?", ["The wire of 2 m", "The wire of 6 m", "Both have the same current"], 0),
                     // The source says it with a limit, says both, or does not say it.
                     ("When the voltage is constant, the current decreases as the resistance increases, unless the wire melts.", ohms + "larger current?", wires, 0),
                     (circuit + " When the voltage is constant, the current increases as the resistance increases.", ohms + "larger current?", wires, 0),
                     ("The voltage pushes the current through the resistance of the wire.", ohms + "larger current?", wires, 0)
                 })
            foreach (var key in Enumerable.Range(1, options.Length))
            {
                var judged = AnswerValidators.Check(new LearningQuestion(1, "MC", prompt, [.. options], key.ToString(), "", ""), [passage], false).Result;
                var expected = right == 0 ? NumericKeyResult.NotDecided : key == right ? NumericKeyResult.Proven : NumericKeyResult.Wrong;
                check(judged == expected, $"relation {expected}: {prompt} key {options[key - 1]} ({judged})");
            }
        foreach (var (answer, expected) in new[] { ("يزداد التسارع", NumericKeyResult.Proven), ("يقل التسارع", NumericKeyResult.Wrong), ("لا يزداد", NumericKeyResult.NotDecided), ("يزداد ثم يقل", NumericKeyResult.NotDecided), ("تزداد السرعة", NumericKeyResult.NotDecided) })
            check(AnswerValidators.Check(new LearningQuestion(1, "SHORT", "ماذا يحدث للتسارع إذا زادت القوة المحصلة والكتلة ثابتة؟", [], answer, "", ""), [newton], true).Result == expected, $"relation, written answer {expected}: {answer}");
    }
}
