using System.Text.Json;
using Orbit.Ai.Lessons;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.Model;
using Orbit.Web.Ai.TeacherStudio.Planning;
using Orbit.Web.Data;

/// <summary>
/// A lesson of typed parts on its way into the canonical lesson, and the teaching rules it has to pass. Invented lessons of two subjects and languages.
/// No database, no model.
/// </summary>
internal static class GeneratedLessonChecks
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly List<TeacherStudioSource> Sources = [new("book", 1, "Invented book", 10, 11, "S1"), new("book", 1, "Invented book", 12, 12, "S2")];
    // The engine numbered the passages 3 and 1; the lesson calls them S1 and S2.
    private static readonly Dictionary<int, int> Numbers = new() { [3] = 1, [1] = 2 };
    private const string Sentence = "يزداد زمن الدورة عندما يزداد طول الخيط.";

    private static SourceQuote From(int source) => new(source, "");
    private static readonly SourceQuote Nowhere = new(0, "");

    private static readonly GeneratedActivity Swing = new("كيف يؤثر طول الخيط في زمن الدورة؟", "ماذا تتوقع أن يحدث لزمن الدورة عند زيادة طول الخيط؟", ["خيط", "كرة", "ساعة إيقاف"],
        ["علق الكرة بخيط قصير.", "غير طول الخيط ثلاث مرات.", "سجل زمن عشر دورات كل مرة."], true, ["طول الخيط"], ["زمن الدورة"], ["كتلة الكرة"],
        [new("طول الخيط", "cm"), new("زمن الدورة", "s")], ["ما العلاقة بين طول الخيط وزمن الدورة في جدولك؟"], Sentence, "يربط الطالب بين المتغيرين.", From(3)) { Id = "activity-1" };
    private static readonly GeneratedExample Example = new(new("أكمل بندول 10 دورات في 20 s.", 1), "كم زمن الدورة الواحدة؟", [new("نستخدم T = t / n", 1), new("20 s ÷ 10 = 2 s", 0)], new("زمن الدورة 2 s", 0), ["O2"], From(1)) { Id = "example-1" };

    private static readonly GeneratedLesson Pendulum = new()
    {
        Objectives = [new("O1", "يستنتج أثر طول الخيط في زمن الدورة.") { Id = "obj-1" }, new("O2", "يحسب زمن الدورة من عدد الدورات.") { Id = "obj-2" }],
        PriorKnowledge = [new("يتحرك البندول ذهابًا وإيابًا.", [], From(3)) { Id = "prior-1", Kind = "Prior" }],
        Explanations = [new(Sentence, ["O1"], From(3)) { Id = "exp-1" }, new("نكرر القياس لنقلل أثر الخطأ.", ["O1", "O2"], Nowhere) { Id = "exp-2" }],
        Definitions = [new("زمن الدورة", "الزمن اللازم لإكمال دورة واحدة", From(3)) { Id = "def-1" }],
        Formulas = [new("T = t / n", [new("T", "زمن الدورة", "s"), new("t", "الزمن الكلي", "s"), new("n", "عدد الدورات", "")], From(1)) { Id = "formula-1" }],
        Misconceptions = [new("زمن الدورة يعتمد على كتلة الكرة.", "زمن الدورة يعتمد على طول الخيط.", From(3)) { Id = "mistake-1" }],
        Examples = [Example], Activities = [Swing],
        Phases = [new("A", "يعرض المعلم بندولين ويسأل عن الفرق بينهما.", "يلاحظ الطلبة الحركة ويكتبون سؤالًا.") { Id = "phase-1" }],
        Support = [new("Homework", "ابحث عن بندول في بيتك وصف حركته.") { Id = "support-1" }, new("Resources", "خيط، كرة، ساعة إيقاف") { Id = "support-2" }],
        Summary = [new("زمن الدورة يعتمد على طول الخيط.", ["O1"], From(3)) { Id = "sum-1", Kind = "Summary" }],
        Questions = [new("SHORT", "O2", "كيف نحسب زمن الدورة؟", [], "نقسم الزمن الكلي على عدد الدورات", "", From(1)) { Id = "q-1" }]
    };
    private static readonly GeneratedLesson City = new()
    {
        Objectives = [new("O1", "Explain why the city grew beside the river.") { Id = "obj-1" }],
        Explanations = [new("The city grew because boats could stop at its harbour.", ["O1"], From(3)) { Id = "exp-1" }],
        Definitions = [new("Harbour", "a sheltered place where boats stop", From(3)) { Id = "def-1" }],
        Applications = [new("Many cities still use their harbour for trade.", [], From(1)) { Id = "life-1", Kind = "Life" }]
    };

    private static LessonTeachingPlan Plan(bool arabic, int minutes, params string[] strategies) => new()
    {
        Strategies = [.. strategies], Check = arabic ? "سؤال قصير بعد كل مرحلة." : "A short question after each phase.", Phases = TeachingStrategies.Phases(strategies, null, minutes, arabic)!
    };

    /// <summary>The verdicts the engine would give: verified for the named parts only.</summary>
    private static CheckedLesson Checked(GeneratedLesson lesson, params string[] verified) => new(lesson,
        lesson.Items().ToDictionary(x => x.Id, x => new ItemVerdict(verified.Contains(x.Id), x.Id == "exp-1" ? new EvidenceSentence(3, Sentence, true) : null)), [], 2);

    private static TeacherAiDraft Store(MappedLesson mapped, LessonTeachingPlan plan, bool arabic, LessonVerification? verification = null)
    {
        var draft = new TeacherAiDraft
        {
            Topic = "Invented", Workflow = "Create", Language = arabic ? "ar" : "en", SubjectCode = "any", GradeCode = "8", DurationMinutes = plan.Phases.Sum(x => x.Minutes), LessonSource = "Official",
            Strategy = string.Join(',', plan.Strategies), SourcesJson = JsonSerializer.Serialize(Sources, Web), SectionsJson = JsonSerializer.Serialize(mapped.Sections, Web),
            AssessmentJson = new TeacherAssessment { Plan = plan, Verification = verification ?? new() { Complete = true } }.Write()
        };
        TeacherStudioService.RecordLesson(draft, null, LessonChange.Checked, mapped.Lesson);
        return draft;
    }
    private static EducationalLesson Read(TeacherAiDraft draft) => LessonRevision.Of(new(draft, TeacherStudioService.ReadSections(draft), Sources, true, null));

    public static void Run(Action<bool, string> check)
    {
        Mapping(check);
        Optional(check);
        Untrusted(check);
        Later(check);
        Rules(check);
        Recorded(check);
    }

    /// <summary>The real answer of the hosted request of 2026-12-23, unchanged: read, completed, judged by the teaching rules and mapped. No request is made.</summary>
    private static void Recorded(Action<bool, string> check)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        string? file = null;
        foreach (var start in new[] { new DirectoryInfo(Environment.CurrentDirectory), folder })
            for (var at = start; at is not null && file is null; at = at.Parent)
                if (Path.Combine(at.FullName, "Orbit.Ai", "tests", "fixtures", "structured-lesson-20261223.json") is var path && File.Exists(path)) file = path;
        if (file is null) { check(false, "the recorded answer was not found; run the checks from the repository"); return; }
        var reply = JsonDocument.Parse(File.ReadAllText(file)).RootElement.GetProperty("reply");
        var reading = GeneratedLessonReader.Read(reply.ValueKind == JsonValueKind.String ? reply.GetString()! : reply.GetRawText(), 3);
        var plan = Plan(true, 45, "inq");
        var rules = new LessonTeachingRules(plan);
        var lesson = rules.Complete(reading.Lesson!, true);
        foreach (var x in rules.Check(lesson, true)) Console.WriteLine($"        recorded answer: {x.ItemId} {x.Rule} blocks={x.Blocks}: {x.Text}");
        var mapped = GeneratedLessonMapper.Map(new(lesson, lesson.Items().ToDictionary(x => x.Id, _ => new ItemVerdict(false, null)), [], 1), new Dictionary<int, int> { [1] = 1, [2] = 2 }, plan, true);
        var stored = Read(Store(mapped, plan, true));
        check(TeacherStudioParser.Valid(mapped.Sections, "Create") && stored.Problems().Count == 0, "the recorded hosted answer becomes a complete lesson");
        check(LessonTextAdapter.Write(stored).Select(x => x.Body).SequenceEqual(mapped.Sections.Select(x => x.Body.Replace("\r", "").Trim())), "and its text is written from the typed parts");
        check(stored.Items().All(x => x.Check.Status != ItemStatus.Verified), "without a verdict of the engine nothing in it is verified");
    }

    private static readonly string[] AllCited = ["prior-1", "exp-1", "def-1", "formula-1", "mistake-1", "activity-1", "sum-1"];

    private static void Mapping(Action<bool, string> check)
    {
        var plan = Plan(true, 60, "inq", "coop");
        var mapped = GeneratedLessonMapper.Map(Checked(Pendulum, AllCited), Numbers, plan, true);
        var draft = Store(mapped, plan, true);
        var lesson = Read(draft);
        check(TeacherStudioParser.Valid(mapped.Sections, "Create"), "typed parts give a lesson with every required section");
        check(LessonTextAdapter.Write(lesson).Select(x => x.Body).SequenceEqual(TeacherStudioService.ReadSections(draft).Select(x => x.Body.Replace("\r", "").Trim())), "the pages show exactly the text that the canonical lesson writes");
        check(lesson.Problems().Count == 0, $"every item has one id and one place ({string.Join(' ', lesson.Problems())})");
        var explained = lesson.Explanations.First(x => x.Text.Contains("يزداد"));
        check(explained.Check is { Status: ItemStatus.Verified, Evidence: { Reference: "S1", Sentence: Sentence } }, "the supporting sentence is kept with the lesson's own source number");
        check(explained.Serves is [var served] && lesson.Objectives[0].Id == served && lesson.Explanations[1].Serves!.SequenceEqual(lesson.Objectives.Select(x => x.Id)), "a statement names the stable ids of its objectives");
        check(lesson.Explanations[1].Check.Status == ItemStatus.NotProven && lesson.Examples[0].Check.Status != ItemStatus.Verified, "a part without a source is not called verified");
        check(lesson.Definitions[0].Meaning.EndsWith("[S1]") && lesson.Formulas[0].Expression.EndsWith("[S2]") && lesson.Formulas[0].Symbols is [{ Unit: "s" }, _, _], "source numbers follow the lesson's list, and symbols keep their units");
        check(lesson.Experiments[0] is { Variables.Independent: ["طول الخيط"], Results.Columns: [{ Unit: "cm" }, { Unit: "s" }] }, "variables and empty results columns stay typed");
        check(plan.Phases[0].Teacher.Contains("بندولين") && plan.Phases[1].Teacher.Length > 0 && plan.Phases.Sum(x => x.Minutes) == 60, "a phase gets its own task, one without a task keeps the strategy's wording, and the minutes stay the plan's");
        check(mapped.Questions is [{ Objective: 2, Question.Kind: "SHORT" }] && lesson.Assessment.Count == 0, "proposed questions keep their objective and are not in the lesson yet");
        check(mapped.Sections.Single(x => x.Key == "Summary").Body.Split('\n')[^1].Contains("الواجب المنزلي: "), "homework stands last in the summary, where the slides look for it");
        // The same lesson read back from its text: the exporters and older code see the same types.
        draft.AssessmentJson = new TeacherAssessment { Plan = plan }.Write();
        var read = Read(draft);
        check(read.Definitions.Count == lesson.Definitions.Count && read.Formulas.Count == lesson.Formulas.Count && read.Examples.Count == lesson.Examples.Count && read.Experiments.Count == lesson.Experiments.Count &&
            read.Misconceptions.Count == lesson.Misconceptions.Count && read.Explanations.Count == lesson.Explanations.Count, "code that still reads the text finds the same parts");
    }

    private static void Optional(Action<bool, string> check)
    {
        var plan = Plan(false, 30, "talk");
        var mapped = GeneratedLessonMapper.Map(Checked(City, "exp-1", "def-1", "life-1"), Numbers, plan, false);
        var lesson = Read(Store(mapped, plan, false));
        check(TeacherStudioParser.Valid(mapped.Sections, "Create") && lesson is { Formulas.Count: 0, Experiments.Count: 0, Examples.Count: 0, Diagrams.Count: 0 }, "an English history lesson needs no formula, example, diagram or experiment");
        check(mapped.Sections.All(x => x.Key != LessonTeachingText.Investigation) && lesson.Problems().Count == 0, "and has no empty activity section");
        check(lesson.Claims.Any(x => x.Kind == ScientificClaim.PriorKnowledge && x.Check.Status != ItemStatus.Verified), "a missing introduction becomes a task for the class, not a claim");
        check(lesson.Claims.Where(x => x.Kind == ScientificClaim.Summary).All(x => lesson.Explanations.Any(y => y.Text == x.Text)), "a missing summary only repeats what the lesson already explains");
    }

    private static void Untrusted(Action<bool, string> check)
    {
        var plan = Plan(true, 60, "inq", "coop");
        // The engine calls a part verified that names no source: the citation rule wins.
        var forged = Read(Store(GeneratedLessonMapper.Map(Checked(Pendulum, [.. AllCited, "exp-2", "obj-1"]), Numbers, plan, true), plan, true));
        check(forged.Explanations[1].Check.Status != ItemStatus.Verified && forged.Objectives[0].Check.Status != ItemStatus.Verified, "a verdict alone does not verify an item that cites nothing");
        // A part whose source did not get into the lesson's list.
        plan = Plan(true, 60, "inq", "coop");
        var unknown = Read(Store(GeneratedLessonMapper.Map(Checked(Pendulum, AllCited), new Dictionary<int, int> { [1] = 2 }, plan, true), plan, true));
        check(unknown.Explanations[0].Check is { Status: not ItemStatus.Verified, Evidence: null } && !unknown.Explanations[0].Text.Contains("[S"), "a source that is not stored gives no citation, no evidence and no check");
        // An open point about the text wins over the engine's verdict.
        plan = Plan(true, 60, "inq", "coop");
        var mapped = GeneratedLessonMapper.Map(Checked(Pendulum, AllCited), Numbers, plan, true);
        var open = LessonVerification.Add(null, [new Orbit.Ai.Rag.ContentFinding(Orbit.Ai.Rag.ContentFinding.Statement, Sentence)], mapped.Sections, complete: true);
        var doubted = Read(Store(mapped, plan, true, open));
        check(open.Findings.Count == 0 || doubted.Explanations[0].Check.Status == ItemStatus.NeedsReview, $"an open point is shown at the item it is about ({open.Findings.Count}, {doubted.Explanations[0].Check.Status})");
    }

    private static void Later(Action<bool, string> check)
    {
        var plan = Plan(true, 60, "inq", "coop");
        var draft = Store(GeneratedLessonMapper.Map(Checked(Pendulum, AllCited), Numbers, plan, true), plan, true);
        var before = Read(draft);
        var sections = JsonSerializer.Deserialize<List<TeacherStudioSection>>(draft.SectionsJson, Web)!;
        draft.SectionsJson = JsonSerializer.Serialize(sections.Select(x => x with { Body = x.Body.Replace(Sentence, "يقل زمن الدورة عندما يزداد طول الخيط.") }).ToList(), Web);
        TeacherStudioService.RecordLesson(draft, before, LessonChange.Teacher);
        var after = Read(draft);
        var target = before.Explanations[0].Id;
        check(after.Find(target)?.Check is { Status: ItemStatus.TeacherEdited, Evidence: null }, "a teacher's edit ends the check and its evidence");
        check(before.Definitions[0].Check == after.Definitions[0].Check && before.Formulas[0].Id == after.Formulas[0].Id && after.Explanations[0].Serves!.SequenceEqual(before.Explanations[0].Serves!), "the other parts keep ids, checks and links");
        // Storage: older lessons have neither field, and a lesson without evidence is written as before.
        var json = before.WithoutEvidence().ToJson();
        check(!json.ToString()!.Contains("evidence", StringComparison.OrdinalIgnoreCase) && EducationalLesson.FromJson(json) is { } old && old.Explanations[0].Check is { Status: ItemStatus.Verified, Evidence: null }, "a lesson without supporting sentences is read like before");
        check(EducationalLesson.FromJson(before.ToJson())!.Explanations[0].Check.Evidence?.Sentence == Sentence, "and the sentences are stored and read back");
    }

    private static void Rules(Action<bool, string> check)
    {
        var inquiry = Plan(true, 60, "inq", "coop");
        var rules = new LessonTeachingRules(inquiry);
        List<string> Found(GeneratedLesson x) => rules.Check(rules.Complete(x, true), true).Select(y => $"{y.ItemId} {y.Rule}").ToList();
        GeneratedLesson With(GeneratedActivity x) => Pendulum with { Activities = [x] };

        var clean = Found(Pendulum);
        check(clean.Count == 0, $"a sound lesson has no teaching problem ({string.Join("; ", clean)})");
        check(ReferenceEquals(rules.Complete(Pendulum, true).Explanations[0], Pendulum.Explanations[0]), "a part that needs nothing is not touched");
        check(Found(Pendulum with { Examples = [Example with { Given = new("أكمل بندول 10 دورات في 20 s، فكان زمن الدورة 2 s.", 1) }] }).Contains("example-1 AnswerLeak"), "a result that already stands in the situation is found");
        check(Found(Pendulum with { Examples = [Example with { Steps = [new("أكمل بندول 10 دورات في 20 s.", 1)] }] }).Contains("example-1 UnclearExample"), "an example that explains nothing is found");
        check(Found(With(Swing with { Independent = [], Dependent = [], ResultsColumns = [], Measures = false })).Contains("activity-1 NoResultsTable"), "steps that take readings need a table, also when the model says that nothing is measured");
        check(Found(With(Swing with { Prediction = "يزداد زمن الدورة عندما يزداد طول الخيط، فهل توافق؟" })).Any(x => x == "activity-1 AnswerLeak"), "a prediction that says the conclusion is found");
        check(Found(With(Swing with { Question = "لماذا يزداد زمن الدورة عندما يزداد طول الخيط؟" })).Any(x => x == "activity-1 AnswerLeak"), "a question that says the conclusion is found");

        var completed = rules.Complete(With(Swing with { ResultsColumns = [new("طول الخيط", "cm")], Analysis = [], Prediction = "" }), true).Activities[0];
        check(completed.ResultsColumns.Select(x => x.Name).SequenceEqual(["طول الخيط", "زمن الدورة"]) && completed.Prediction.EndsWith("ولماذا؟") && completed.Analysis.Count == 1, "a missing column, prediction and analysis question are made from the activity's own variables");
        check(rules.Complete(With(Swing with { ResultsColumns = [new("طول الخيط 20 cm", ""), new("زمن الدورة", "s")] }), true).Activities[0].ResultsColumns.All(x => !x.Name.Any(char.IsDigit)), "a column that already holds a reading is not kept: no invented results");
        check(new LessonTeachingRules(Plan(true, 45, "direct")).Complete(Pendulum, true).Activities[0].Prediction == "", "a strategy without predictions gets none");
        check(rules.Complete(Pendulum with { Questions = [Pendulum.Questions[0] with { Prompt = "نقسم الزمن الكلي على عدد الدورات، فكيف نحسب زمن الدورة؟" }] }, true).Questions.Count == 0, "a question that holds its own answer is not used");
        check(Found(Pendulum with { Phases = [Pendulum.Phases[0] with { Teacher = "يخبر المعلم الطلبة: " + Sentence }] }).Contains("phase-1 AnswerLeak"), "in an inquiry lesson the first phase may not say the rule");
        check(new LessonTeachingRules(Plan(true, 45, "direct")).Check(Pendulum with { Phases = [Pendulum.Phases[0] with { Teacher = "يخبر المعلم الطلبة: " + Sentence }] }, true).All(x => x.ItemId != "phase-1"), "in direct teaching it may");
        check(rules.Check(City, false).Count == 0, "the rules ask for nothing in a lesson without an example or activity");
    }
}
