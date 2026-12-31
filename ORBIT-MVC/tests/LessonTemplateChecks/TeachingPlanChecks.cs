using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.Planning;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Adapters;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model;

/// <summary>Checks of the teaching plan that need no database and no model.</summary>
internal static class TeachingPlanChecks
{
    public static void Run(Action<bool, string> check)
    {
        var codes = TeacherLessonOptions.Strategies.Select(x => x.Code).ToList();
        check(codes.All(code => TeachingStrategies.Find(code) is not null), "every offered strategy has its phases");
        foreach (var arabic in new[] { true, false })
        foreach (var duration in new[] { 16, 40, 45, 90, 240 })
        foreach (var count in Enumerable.Range(1, TeachingStrategies.MaxStrategies))
        {
            var plan = Plan(codes.Take(count).ToList(), duration, arabic);
            var name = $"{count} strategies, {duration} minutes, {(arabic ? "ar" : "en")}";
            check(plan.Problem(duration) == "Ok", $"the times add up and the four stages are present: {name}");
            check(codes.Take(count).All(code => plan.Phases.Any(x => x.Strategy == code)), $"every chosen strategy has a phase: {name}");
            check(LessonPlanText.ReadEdited(LessonPlanText.Write(plan, arabic), plan)?.Phases.SequenceEqual(plan.Phases) == true, $"written activities are read back unchanged: {name}");
        }
        check(TeachingStrategies.Phases(codes.Take(6).ToList(), null, 10, false) is null, "too many strategies for a short lesson are refused");

        var lesson = Plan(["direct"], 45, false);
        const string body = "TeacherA: Asks what a force is.\nStudentsA: Name two forces they know.\nResources: textbook; spring scale\nCheck: One question after each phase.";
        LessonPlanText.Fill(lesson, body, LessonPlanText.Read(body));
        check(lesson.Phases[0] is { Teacher: "Asks what a force is.", General: false } && lesson.Phases[1].General, "labelled lines fill their phase, the others keep the general text");
        var sections = LessonPlanText.WithPlan(TeacherStudioParser.CreateKeys.Select(key => new TeacherStudioSection(key, key, "- Define force. [S1]")).ToList(), lesson, false, "textbook; spring scale", null, null);
        check(TeacherStudioParser.Valid(sections, "Create"), "a planned lesson is a valid lesson");
        var preparation = PreparationFromLesson.Build(Orbit.Web.Ai.TeacherStudio.Model.LessonDocument.Of(new TeacherStudioPage(new Orbit.Web.Data.TeacherAiDraft
            { Topic = "Forces", Workflow = "Create", Language = "en", DurationMinutes = 45, AssessmentJson = new TeacherAssessment { Plan = lesson }.Write() }, sections, [], true, null)));
        check(TeacherStudioParser.Valid(preparation, "Prepare"), "the preparation built from the lesson is valid");
        check(preparation.Where(x => TeacherStudioParser.PrepareDurationKeys.Contains(x.Key)).Sum(x => int.Parse(x.Body)) == 45, "the stage times of the preparation add up");
        check(!preparation.Any(x => x.Body.Contains("[S1]")), "the preparation shows no source markers");
        check(!string.Join('\n', LessonPlanText.ForStudents(sections, lesson, false).Select(x => x.Body)).Contains("Asks what a force is."), "students do not receive the teacher's role");
        TeachingText(check);
        MissingContent(check);
        OneActivity(check);
        AnswerKeys(check);
        StudentSlides(check);
    }

    private const string Concepts = "Idea: A net force changes the motion of an object. [S1]\nTerm: Acceleration: the change of velocity in each second. [S1]\n" +
        "Law: At constant mass, the acceleration is proportional to the net force. [S1]\nFormula: F = m a [S1]\nSymbols: F net force (N); m mass (kg); a acceleration (m/s²)\n" +
        "Mistake: A moving object always needs a net force.\nCorrection: A net force is needed to change the motion. [S1]";
    private const string Examples = "Given: A net force of 12 N acts on a mass of 4 kg. [S1]\nFind: the acceleration\nStep 1: a = F / m [S1]\nStep 2: 12 N ÷ 4 kg = 3 m/s² [S1]\nAnswer: 3 m/s² [S1]";
    private const string Activity = "TeacherA: Asks what changes motion.\nStudentsA: Predict what the cart does.\nQuestion: How does the net force affect the acceleration?\nPrediction: What do you expect and why?\n" +
        "Materials: cart; spring scale\nStep 1: Pull the cart with a small net force, then with a larger one.\nStep 2: Record the reading.\nIndependent: net force\nDependent: acceleration\nControlled: mass\n" +
        "Table: Force (N); Acceleration (m/s²)\nAnalysis: What happens when the force grows?\nConclusion: The acceleration grows with the net force. [S1]";

    /// <summary>The labelled teaching text is read the same way from the model's labels and from the saved Arabic labels.</summary>
    private static void TeachingText(Action<bool, string> check)
    {
        foreach (var arabic in new[] { true, false })
        {
            var (phases, investigation) = LessonTeachingText.TakeInvestigation(Activity, arabic);
            check(LessonPlanText.Read(phases) is { HasPhases: true } && !phases.Contains("Materials"), "the practical activity is taken out of the timed activities");
            var content = LessonTeachingText.Content([new("Concepts", "", LessonTeachingText.Localize(Concepts, arabic)), new("Examples", "", LessonTeachingText.Localize(Examples, arabic)),
                new(LessonTeachingText.Investigation, "", investigation ?? "")]);
            check(content is { Ideas.Count: 1, Terms: [{ Name: "Acceleration" }], Laws.Count: 1, Formula: "F = m a", Symbols.Count: 3, Mistakes: [{ Right.Length: > 0 }] }, "the concepts are read back");
            check(content.Examples is [{ Steps.Count: 2, Answer: "3 m/s²" }] && content.Examples[0].Find == "Calculate the acceleration.", $"the worked example is read back with a clear task ({(arabic ? "ar" : "en")}: {string.Join(" | ", content.Examples.Select(x => x.Find + " / " + x.Answer + " / " + x.Steps.Count))})");
            check(content.Investigation is { Materials.Count: 2, Steps.Count: 2, Columns.Count: 2, Analysis.Count: 1, Suggested: true }, "the practical activity is read back as a suggested one");
        }
    }

    /// <summary>Lines about missing material are never content, and an unusable example or activity is reported instead of shown.</summary>
    private static void MissingContent(Action<bool, string> check)
    {
        foreach (var text in new[] { "لا توجد مواد مذكورة في المصدر", "لا يوجد", "غير مذكور في المصدر.", "لا توجد رموز", "None", "N/A", "Not given in the source", "There are no materials in the source.", "-" })
            check(LessonTeachingText.SaysMissing(text), $"a missing-content line is not content: {text}");
        foreach (var text in new[] { "لا توجد قوة محصلة على جسم ساكن [S1]", "لا يوجد للماء النقي لون", "No net force acts on a body at rest.", "No source of heat is needed.", "لا يوجد مصدر للضوء في القمر", "Plants need light.", "كرة؛ مسطرة" })
            check(!LessonTeachingText.SaysMissing(text), $"a true sentence stays: {text}");
        TeacherStudioSection[] Lesson(string examples, string activity) => [new("Concepts", "", Concepts), new("Examples", "", examples), new(LessonTeachingText.Investigation, "", activity)];
        IReadOnlyList<string> Missing(string examples, string activity) => LessonTeachingText.Missing(LessonTeachingText.Clean(Lesson(examples, activity), false));
        const string activity = "Question: What happens?\nMaterials: not given in the source\nStep: Push the box.\nStep: Push it harder.\nTable: Force (N); 5";
        check(Missing(Examples, activity).SequenceEqual(["Materials", "Variables"]), "missing parts of an activity are reported to the teacher");
        check(Missing(Examples, "Question: What happens?").Contains("Procedure"), "an activity without steps is reported");
        foreach (var bad in new[] { "Given: Two bodies push each other apart with equal forces.\nFind: Two bodies push.\nStep: Use the rule.\nAnswer: They are equal.",
                     "Given: The forces are equal and opposite.\nFind: What are the forces?\nStep: Use the rule.\nAnswer: The forces are equal and opposite.", "Given: A cart.\nFind: What moves it?\nAnswer: A force." })
            check(Missing(bad, activity).Contains("WorkedExample"), "an example without a real question or solution is not used");
        check(LessonTeachingText.Content(LessonTeachingText.Clean(Lesson(Examples, "Question: Why?\nStep: Push the box. [S1]\nStep: Pull it. [S1]"), false)).Investigation?.Suggested == false, "an activity whose steps are all in a source is a textbook activity");
        check(LessonTeachingText.Content([new("Examples", "", LessonTeachingText.NoExample(false))]).ExampleText.Count == 0, "ORBIT's note to the teacher is not a slide text");
        // An investigation leads a combined lesson, whatever the order of the choice.
        check(Plan(["direct", "inq"], 45, false).InvestigatesFirst && !Plan(["direct"], 45, false).InvestigatesFirst, "the plan says which part comes first");
    }

    /// <summary>The teacher's answer keys: the same answer in another form is confirmed, a changed one is not.</summary>
    private static void AnswerKeys(Action<bool, string> check)
    {
        const string passage = "Every body stays at rest until a net force acts on it. The cell membrane controls which substances enter and leave the cell. Water boils at 100 degrees.";
        Orbit.Ai.Rag.AiAnswer Answer(string text) => new(Orbit.Ai.Rag.AnswerStatus.Grounded, text + " [S1]",
            [new("S1", "book", "Book", 1, 1, 1, null, passage[..20], true) { Passage = passage }], "en", null, TimeSpan.Zero, "", 1, []);
        Orbit.Web.Ai.StudentLearning.LearningQuestion Short(string key) => new(1, "SHORT", "What does the membrane do?", [], key, "", "");
        bool Confirmed(string key, string given) => TeacherKeyCheck.Check(Short(key), Answer(given)).Result == TeacherKeyCheck.Confirmed;
        check(Confirmed("controls which substances enter and leave", "It controls which substances enter and leave the cell"), "the same answer in a sentence is confirmed from the whole passage");
        check(!Confirmed("controls which substances enter", "It does not control which substances enter"), "a changed negation is not confirmed");
        check(!Confirmed("100 degrees", "90 degrees"), "a changed number is not confirmed");
        NumericKeys(check);
        const string tool = "دقة القياس تحددها الأداة وطريقة استخدامها.";
        Orbit.Web.Ai.StudentLearning.LearningQuestion Choice(params string[] options) => new(1, "MC", "ما الذي يحدد دقة القياس؟", [.. options], "2", "", "");
        var cleaned = RestrictiveWording.Clean(Choice("حجم العدد المكتوب فقط", "الأداة وطريقة استخدامها فقط", "لون الجسم فقط"), [tool]);
        check(cleaned.Options.All(x => !RestrictiveWording.Has(x)) && !RestrictiveWording.Unsupported(cleaned, [tool]), "an unsupported \"only\" in every choice is taken out");
        var half = Choice("الأداة فقط", "الأداة وطريقة استخدامها فقط", "لون الجسم فقط");
        check(ReferenceEquals(RestrictiveWording.Clean(half, [tool]), half) && RestrictiveWording.Unsupported(half, [tool]), "a choice that would become half right keeps its word, and the question is refused");
        check(!RestrictiveWording.Unsupported(Short("the membrane only"), ["Only the membrane controls the entry."]), "a restriction of the source stays");
        var reasons = new List<string>();
        TeacherStudioService.ParseQuestions("Here are the questions:\nMC|a?|b|b|c|1 [S1]\nMC|a?|b|c|d|5 [S1]\nSHORT|a?|b", (_, reason) => reasons.Add(reason));
        check(reasons.Count == 4 && reasons.Distinct().Count() == 4, "every unreadable question line has its own reason");
        check(TeacherStudioService.ParseQuestions("1. MC | Which part? | membrane | wall | nucleus | 1 [S1]\nMC|broken line [S1]\nSHORT|What boils?|water [S1]").Count == 2, "one unreadable question does not cost the others");
    }

    /// <summary>Keys that ORBIT calculates with a rule or relation of the source, in both languages and in other forms of the same number.</summary>
    private static void NumericKeys(Action<bool, string> check)
    {
        string[] passages = ["كل رقم غير الصفر رقم معنوي. الصفر الواقع بين رقمين غير صفريين رقم معنوي. الأصفار التي على يسار أول رقم غير صفري لا تعد أرقامًا معنوية. لذلك 1 km = 1000 m، و 1 kg = 1000 g. السرعة: v = d / t."];
        NumericKeyResult Key(string prompt, string key, params string[] options) =>
            TeacherNumericKey.Check(new(1, options.Length > 0 ? "MC" : "SHORT", prompt, [.. options], key, "", ""), passages).Result;
        foreach (var key in new[] { "رقمان معنويان", "2", "٢", "رقمان" }) check(Key("ما عدد الأرقام المعنوية في القياس 0.052 m؟", key) == NumericKeyResult.Proven, $"a count in any form is proven: {key}");
        check(Key("كم عدد الأرقام المعنوية في القياس ٤٫٠٧ م؟", "2", "رقمان", "ثلاثة أرقام", "أربعة أرقام") == NumericKeyResult.Proven, "Arabic digits and a word option are read");
        check(Key("ما عدد الأرقام المعنوية في القياس 0.052 m؟", "ثلاثة أرقام") == NumericKeyResult.Wrong, "a wrong count is refused");
        check(Key("ما عدد الأرقام المعنوية في القياس 1500 m؟", "2") == NumericKeyResult.NotDecided, "zeros that may or may not count are not decided");
        check(Key("ما عدد الأرقام المعنوية في القياس 2.50 m؟", "3") == NumericKeyResult.NotDecided, "a rule that is not in the source proves nothing");
        foreach (var key in new[] { "400 m", "٤٠٠ متر", "400" }) check(Key("حوّل 0.4 km إلى متر.", key) == NumericKeyResult.Proven, $"a conversion in any form is proven: {key}");
        check(Key("حوّل 0.4 km إلى متر.", "40 m") == NumericKeyResult.Wrong, "a wrong conversion is refused");
        check(Key("Convert 2 h to s.", "7200 s") == NumericKeyResult.NotDecided, "a conversion the source does not state proves nothing");
        const string question = "تقطع دراجة 60 m في 12 s. ما سرعتها؟";
        (Orbit.Ai.Calculation.SchoolQuantity Result, string Relation)? Solved(string text) => Orbit.Ai.Rag.DerivedCalculation.Verify(question, text, passages);
        check(Solved("v = d / t = 60 m / 12 s = 5 m/s [S1]") is { Result: { Value: 5, Unit: "m/s" } }, "a calculated result that is not printed is confirmed by its relation");
        foreach (var bad in new[] { "v = d / t = 60 m / 12 s = 6 m/s", "v = d × t = 60 m × 12 s = 720 m/s", "v = d / t = 60 m / 10 s = 6 m/s", "v = d / t = 12 s / 60 m = 0.2 m/s", "5 m/s" })
            check(Solved(bad) is null, $"a wrong or unproven calculation is refused: {bad}");
        var request = TeacherStudioService.QuestionRequest("القياس", "ar", Enumerable.Repeat(new string('ه', 300), 5).ToList(), Enumerable.Range(1, 5).Select(x => new TeacherStudioService.QuestionSlot(x, "MC")).ToList(), Enumerable.Repeat(new string('س', 300), 6).ToList());
        check(request.Length <= 2000, "a request with long objectives still fits the engine's limit");
    }

    /// <summary>The prediction, the table and the analysis belong to the variables of the activity, and no result is written.</summary>
    private static void OneActivity(Action<bool, string> check)
    {
        const string mixed = "Question: How does the ruler's graduation affect the reading?\nPrediction: What happens when the ruler's graduation changes?\nStep: Measure a pencil.\nStep: Measure a book.\n" +
            "Independent: measured object\nDependent: length\nTable: Length (cm)\nAnalysis: Which reading is best?";
        ClassInvestigation Read(string text) => LessonTeachingText.Content([new(LessonTeachingText.Investigation, "", text)]).Investigation!;
        check(LessonTeachingText.Mismatches(Read(mixed)).Contains("Question"), "a question about something else than the variables is noticed");
        var aligned = Read(LessonTeachingText.Align(mixed, true, false)!);
        check(aligned.Prediction.Contains("measured object") && aligned.Columns.Count == 2 && aligned.Analysis.Count == 2, "prediction, table and analysis follow the variables");
        check(Read(LessonTeachingText.Align(mixed, false, false)!).Prediction.Length == 0, "a strategy without a prediction gets none");
        var (_, investigation) = LessonTeachingText.TakeInvestigation(Activity, false);
        check(LessonTeachingText.Mismatches(Read(investigation!)).Count == 0, "a consistent activity has no mismatch");
        // Without variables the steps must still lead to an answer.
        foreach (var (text, answers) in new[]
                 {
                     ("Question: أي القياسات أدق: 4.07 m أم 0.052 m ولماذا؟\nMaterials: مسطرة\nStep: يقيس الطالب طول جسم باستخدام المسطرة\nStep: يسجل القياس بعدد ووحدة\nTable: القياس", false),
                     ("Question: كم رقمًا معنويًا في كل قياس من القياسين 4.07 m و 0.052 m؟\nStep: اكتب القياسين 4.07 m و 0.052 m\nStep: حدد الأرقام المعنوية في كل قياس", true),
                     ("Question: Which leaf has the most veins?\nStep: Collect three leaves.\nStep: Count the veins of each leaf.", true),
                     ("Question: Why did the empire lose its trade routes?\nStep: Colour a map.\nStep: Show it to the class.", false)
                 })
            check(LessonTeachingText.Mismatches(Read(text)).Contains("Answer") != answers, $"the steps can answer the question: {answers}");
        check(!LessonTeachingText.Repeats("الصفر الواقع بين رقمين غير صفريين رقم معنوي", ["كل رقم غير الصفر رقم معنوي"]), "a longer rule that adds a condition is not a repetition");
    }

    private static void StudentSlides(Action<bool, string> check)
    {
        foreach (var code in new[] { "inq", "direct" })
        {
            var plan = Plan([code], 45, false);
            var (phases, investigation) = LessonTeachingText.TakeInvestigation(Activity, false);
            LessonPlanText.Fill(plan, phases, LessonPlanText.Read(phases));
            var bodies = new Dictionary<string, string> { ["Concepts"] = Concepts, ["Examples"] = Examples };
            var sections = LessonPlanText.WithPlan(TeacherStudioParser.CreateKeys.Select(key => new TeacherStudioSection(key, key, bodies.GetValueOrDefault(key, "- Explain net force. [S1]"))).ToList(),
                plan, false, null, null, null, investigation);
            TeacherStudioPage Page(params TeacherQuestion[] questions) => new(new Orbit.Web.Data.TeacherAiDraft
            {
                Topic = "Newton's second law", Workflow = "Create", Language = "en", SubjectCode = "physics", GradeCode = "10", DurationMinutes = 45, LessonSource = "Official",
                AssessmentJson = new TeacherAssessment { Plan = plan, Questions = [.. questions] }.Write()
            }, sections, [], true, null);
            var ready = Page(new TeacherQuestion("q1", "short", "What is the net force?", [], "SECRET ANSWER", Objective: 1));
            var deck = StudentDeckBuilder.Build(ready, "Physics", "Grade 10");
            int At(SlideLayout layout) => deck.Slides.ToList().FindIndex(x => x.Layout == layout);
            check(deck.Slides.Sum(x => x.Notes.DurationMinutes) == 45, $"the phase times are all in the notes: {code}");
            check(deck.Slides.Count <= StudentDeckBuilder.MaxSlides(45), $"the slides fit the duration: {code} {deck.Slides.Count}");
            check(At(SlideLayout.Diagram) > 0 && At(SlideLayout.Chart) > 0, $"the known law has its diagram and chart: {code}");
            check(deck.Slides.Any(x => x.Notes.ModelAnswers?.Contains("SECRET ANSWER") == true) && !deck.Slides.Any(x => x.Question?.Text.Contains("SECRET") == true), $"the answer is only in the notes: {code}");
            check((At(SlideLayout.Activity) < At(SlideLayout.WorkedExample)) == (code == "inq"), $"inquiry investigates before the explanation: {code}");
            check(!StudentDeckBuilder.Build(ready, "Physics", "Grade 10", forStudents: true).Slides.Any(x => x.Notes.ModelAnswers?.Count > 0 || x.Notes.TeachingSteps.Count > 0), $"a shared copy has no notes: {code}");
            check(TeacherStudioService.AssessmentProblem(ready) is null && TeacherStudioService.AssessmentProblem(Page()) == "AssessmentMissing", $"a missing assessment is reported: {code}");
            check(StudentDeckBuilder.Build(Page(), "Physics", "Grade 10").Slides[0].Notes.TeachingSteps.Any(x => x.Contains("assessment is not complete")), $"a missing assessment is only in the teacher's notes: {code}");
            // Much more content than fits: the optional slides leave, the teaching never does.
            var many = Concepts + "\n" + string.Join('\n', new[] { "Inertia keeps a body in its state of motion.", "Friction opposes sliding between two surfaces.", "Tension pulls along a stretched rope.",
                "Gravity attracts bodies towards the Earth.", "Pressure spreads a push over an area.", "Momentum depends on mass and velocity together." }.Select(x => "Idea: " + x));
            var full = ready with { Sections = sections.Select(x => x.Key == "Concepts" ? x with { Body = many } : x).ToList() };
            var slides = StudentDeckBuilder.Build(full, "Physics", "Grade 10").Slides;
            check(new[] { SlideLayout.Diagram, SlideLayout.WorkedExample, SlideLayout.ConceptTable, SlideLayout.Activity, SlideLayout.Question, SlideLayout.Summary }.All(x => slides.Any(y => y.Layout == x)) &&
                slides.Any(x => x.Section?.Paragraphs.Any(y => y.Contains("Momentum")) == true) && slides.Any(x => x.ConceptTable?.Rows[0].Contains("Trial") == true), $"a shorter deck keeps all its teaching: {code}");
            var bare = StudentDeckBuilder.Build(ready with { Sections = sections.Where(x => x.Key is not ("Concepts" or "Examples" or LessonTeachingText.Investigation)).ToList() }, "Physics", "Grade 10").Slides;
            check(bare.All(x => x.Activity is null) && bare.Any(x => x.Section is not null), $"a plan without teaching content is not shown as a lesson: {code}");
            check(sections.TakeWhile(x => x.Key != "Concepts").Any(x => x.Key == LessonTeachingText.Investigation) == (code == "inq"), $"the saved lesson has the same order as the slides: {code}");
        }
    }

    private static LessonTeachingPlan Plan(List<string> codes, int duration, bool arabic) =>
        new() { Strategies = codes, Phases = TeachingStrategies.Phases(codes, null, duration, arabic)!, Check = arabic ? "سؤال قصير." : "A short question." };
}
