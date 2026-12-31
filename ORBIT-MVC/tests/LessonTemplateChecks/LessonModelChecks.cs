using System.Text.Json;
using System.Text.Json.Nodes;
using Orbit.Ai.Rag;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.Model;
using Orbit.Web.Ai.TeacherStudio.Planning;
using Orbit.Web.Data;

/// <summary>
/// The canonical lesson: what is read from a lesson's text, that nothing is lost on the way back, that ids stay, and what may be said about text
/// that a teacher changed. Invented lessons of several subjects. No database, no model.
/// </summary>
internal static class LessonModelChecks
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public static void Run(Action<bool, string> check)
    {
        RoundTrip(check);
        Types(check);
        Ids(check);
        Verification(check);
        Edits(check);
        Objectives(check);
        Approval(check);
        Older(check);
        Storage(check);
    }

    // ---- Invented lessons -------------------------------------------------------------------------------------------------------------------

    internal sealed record Sample(string Name, string Language, string Subject, string Grade, int Minutes, string[] Strategies, (string Key, string Body)[] Bodies);

    internal static readonly Sample Pendulum = new("Arabic physics, 60 minutes, two strategies, formula and experiment", "ar", "physics", "9", 60, ["inq", "coop"],
    [
        ("Objectives", "- يستنتج أثر طول الخيط في زمن الدورة. [S1]\n- يحسب زمن الدورة من عدد الدورات. [S2]\n- يفسر سبب تكرار القياس."),
        ("Introduction", "- يتحرك البندول ذهابًا وإيابًا. [S1]"),
        ("Concepts", "- الفكرة: يزداد زمن الدورة عندما يزداد طول الخيط. [S1]\n- تعريف: زمن الدورة: الزمن اللازم لإكمال دورة واحدة. [S1]\n- القانون: يتناسب زمن الدورة مع الجذر التربيعي للطول عند الزوايا الصغيرة. [S1]\n" +
            "- العلاقة الرياضية: T = t / n [S2]\n- الرموز والوحدات: T زمن الدورة (s)؛ t الزمن الكلي (s)؛ n عدد الدورات\n- خطأ شائع: زمن الدورة يعتمد على كتلة الكرة.\n- التصحيح: لا يعتمد زمن الدورة على كتلة الكرة. [S1]"),
        ("Examples", "- المعطيات: أكمل بندول 10 دورات في 20 s. [S2]\n- المطلوب: كم زمن الدورة الواحدة؟\n- خطوة: نستخدم T = t / n [S2]\n- خطوة: 20 s ÷ 10 = 2 s\n- الجواب: زمن الدورة 2 s. [S2]\n- من الحياة اليومية: تعمل ساعة الحائط القديمة ببندول. [S1]"),
        ("Investigation", "- سؤال النشاط: كيف يؤثر طول الخيط في زمن الدورة؟\n- التوقع: ماذا تتوقع أن يحدث لزمن الدورة عند زيادة طول الخيط؟\n- المواد: خيط؛ كرة صغيرة؛ ساعة إيقاف\n- خطوة: غيّر طول الخيط ثلاث مرات.\n- خطوة: قس زمن عشر دورات لكل طول.\n" +
            "- المتغير المستقل: طول الخيط\n- المتغير التابع: زمن الدورة\n- المتغيرات المضبوطة: كتلة الكرة\n- أعمدة جدول البيانات: طول الخيط (cm)؛ زمن الدورة (s)\n- سؤال التحليل: ما العلاقة بين طول الخيط وزمن الدورة؟\n- الاستنتاج: يزداد زمن الدورة عندما يزداد طول الخيط. [S1]\n" +
            "- مصدر النشاط: نشاط مقترح من ORBIT مبني على مفاهيم الدرس، وليس من الكتاب المدرسي"),
        ("Summary", "- زمن الدورة يعتمد على الطول. [S1]")
    ]);
    internal static readonly Sample City = new("English history, 30 minutes, no formula and no experiment", "en", "history", "7", 30, ["talk"],
    [
        ("Objectives", "- Explain why the city grew beside the river. [S1]\n- Compare the market before and after the bridge. [S2]"),
        ("Introduction", "- Rivers carried goods between towns. [S1]"),
        ("Concepts", "- Idea: The city grew because boats could stop at its harbour. [S1]\n- Definition: Harbour: a sheltered place where boats stop. [S1]\n- Trade moved to the bridge after it was built. [S2]"),
        ("Examples", "- Given: The old map shows ten shops near the harbour. [S2]\n- Find: Why were the shops near the harbour?\n- Step: Goods arrived there by boat. [S1]\n- Answer: The shops were close to the arriving goods. [S1]"),
        ("Summary", "- The river shaped the city. [S1]")
    ]);
    internal static readonly Sample Leaf = new("Arabic biology, 45 minutes, a diagram and no formula", "ar", "biology", "8", 45, ["direct"],
    [
        ("Objectives", "- يصف أجزاء الورقة. [S1]\n- يوضح وظيفة الثغور. [S2]"),
        ("Introduction", "- للنبات جذور وساق وأوراق. [S1]"),
        ("Concepts", "- الفكرة: تتبادل الورقة الغازات عبر الثغور. [S2]\n- تعريف: الثغر: فتحة صغيرة في سطح الورقة. [S2]\n\n- الرسوم التوضيحية: مقطع عرضي في ورقة مع أسماء الطبقات"),
        ("Examples", "- ورقة الصبار سميكة وتخزن الماء. [S1]"),
        ("Summary", "- الثغور تنظم تبادل الغازات. [S2]")
    ]);

    private static readonly List<TeacherStudioSource> Sources = [new("book", 1, "Invented book", 10, 11, "S1"), new("book", 1, "Invented book", 12, 12, "S2")];

    internal static TeacherAiDraft Draft(Sample sample, bool planned = true, LessonVerification? verification = null, params TeacherQuestion[] questions)
    {
        var arabic = sample.Language == "ar";
        var keys = TeacherStudioParser.CreateKeys;
        var sections = keys.Select(key => new TeacherStudioSection(key, key, sample.Bodies.FirstOrDefault(x => x.Key == key).Body ?? "- Work in pairs on the task.")).ToList();
        LessonTeachingPlan? plan = null;
        if (planned)
        {
            plan = new() { Strategies = [.. sample.Strategies], Check = arabic ? "سؤال قصير بعد كل مرحلة." : "A short question after each phase.",
                Phases = TeachingStrategies.Phases(sample.Strategies, null, sample.Minutes, arabic)!.Select((x, i) => x with
                {
                    Teacher = arabic ? $"يوجه المعلم المجموعة {i + 1} إلى المهمة." : $"Guide group {i + 1} to its task.", Students = arabic ? $"ينفذ الطلبة المهمة رقم {i + 1}." : $"Work on task number {i + 1}.", General = false
                }).ToList() };
            sections = LessonPlanText.WithPlan(sections, plan, arabic, null, null, null, sample.Bodies.FirstOrDefault(x => x.Key == "Investigation").Body).ToList();
        }
        var draft = new TeacherAiDraft
        {
            Topic = sample.Name, Workflow = "Create", Language = sample.Language, SubjectCode = sample.Subject, GradeCode = sample.Grade, DurationMinutes = sample.Minutes, LessonSource = "Official",
            Strategy = string.Join(',', sample.Strategies), SourcesJson = JsonSerializer.Serialize(Sources, Web), SectionsJson = JsonSerializer.Serialize(sections, Web),
            AssessmentJson = new TeacherAssessment { Plan = plan, Verification = verification, Questions = [.. questions] }.Write()
        };
        if (planned && questions.Length > 0) Change(draft, "Assessment", _ => TeacherAssessment.Read(draft.AssessmentJson).Confirmed().LessonSection(arabic, TeacherStudioParser.MaxNumberedSectionLength));
        return draft;
    }

    internal static TeacherStudioPage Page(TeacherAiDraft draft) => new(draft, TeacherStudioService.ReadSections(draft), Sources, true, null);
    private static EducationalLesson Lesson(TeacherAiDraft draft) => LessonRevision.Of(Page(draft));
    internal static TeacherAiDraft New(Sample sample, params TeacherQuestion[] questions)
    {
        var draft = Draft(sample, true, new() { Complete = true }, questions);
        TeacherStudioService.RecordLesson(draft, null, LessonChange.Checked);
        return draft;
    }
    private static void Change(TeacherAiDraft draft, string key, Func<string, string> edit)
    {
        var sections = JsonSerializer.Deserialize<List<TeacherStudioSection>>(draft.SectionsJson, Web)!;
        draft.SectionsJson = JsonSerializer.Serialize(sections.Select(x => x.Key == key ? x with { Body = edit(x.Body) } : x).ToList(), Web);
    }
    internal static EducationalLesson Edit(TeacherAiDraft draft, string key, Func<string, string> edit, LessonChange change = LessonChange.Teacher)
    {
        var before = Lesson(draft);
        Change(draft, key, edit);
        TeacherStudioService.RecordLesson(draft, before, change);
        return Lesson(draft);
    }
    internal static TeacherQuestion Question(string id, int objective, string? state = QuestionCheck.Confirmed) => new(id, "short", $"What is quantity {id}?", [], "An answer", null, "Invented book", objective, state);
    private static bool Same(IReadOnlyList<TeacherStudioSection> a, IReadOnlyList<TeacherStudioSection> b) =>
        a.Count == b.Count && a.Zip(b).All(x => x.First.Key == x.Second.Key && x.First.Heading == x.Second.Heading && x.First.Body.Replace("\r", "").Trim() == x.Second.Body);

    // ---- The checks -------------------------------------------------------------------------------------------------------------------------

    private static void RoundTrip(Action<bool, string> check)
    {
        foreach (var sample in new[] { Pendulum, City, Leaf })
            foreach (var planned in new[] { true, false })
            {
                var draft = Draft(sample, planned, null, planned ? [Question("a", 1), Question("b", 2)] : []);
                var page = Page(draft);
                var lesson = LessonRevision.Of(page);
                check(Same(page.Sections, LessonTextAdapter.Write(lesson)), $"the text comes back exactly: {sample.Name}, planned {planned}");
                check(lesson.Problems().Count == 0, $"every item has one id and one place ({string.Join(' ', lesson.Problems())})");
                var stored = EducationalLesson.FromJson(lesson.ToJson());
                check(stored is not null && stored.Items().Select(x => x.Id).SequenceEqual(lesson.Items().Select(x => x.Id)) && JsonSerializer.Serialize(stored.ToJson()) == JsonSerializer.Serialize(lesson.ToJson()), "it is stored and read back unchanged");
                check(lesson.Profile == new LessonProfile(sample.Name, sample.Language, sample.Subject, sample.Grade, sample.Minutes) && lesson.References.Select(x => x.Id).SequenceEqual(["S1", "S2"]), "it knows its subject, grade, duration, language and sources");
                check(planned == (lesson.Plan is not null) && (!planned || lesson.Plan!.Strategies.SequenceEqual(sample.Strategies) && lesson.Phases.Count == lesson.Plan.Phases.Count && lesson.Plan.Phases.Sum(x => x.Minutes) == sample.Minutes), "and its strategies and phases");
            }
        // Text that fits nothing: other list marks, empty lines, labels without a text, a table, two languages, an unfinished example.
        var odd = Draft(City with { Bodies = [("Objectives", "1. Explain the harbour. [S1]\n2) Compare maps.\n\nok"), ("Introduction", "No list mark here."), ("Concepts", "**Formula:**\nIdea:\n* Idea: Boats stop.\n| a | b |\n\n\nTerm: no definition\nCorrection: alone\nMistake: Boats fly."),
            ("Examples", "Step: a step alone\nGiven: ten shops\nGiven: two streets\nFind: how many?\nالجواب: عشرة\nGiven: again"), ("Summary", "  indented\n• point")] }, false);
        check(Same(Page(odd).Sections, LessonTextAdapter.Write(Lesson(odd))) && Lesson(odd).Problems().Count == 0, "unusual text is kept as it is");
    }

    private static void Types(Action<bool, string> check)
    {
        var lesson = Lesson(New(Pendulum));
        check(lesson.Objectives.Count == 3 && lesson.Explanations is [{ Labelled: true }] && lesson.Definitions is [{ Term: "زمن الدورة" }], "objectives, explanations and definitions have their own types");
        check(lesson.Formulas is [{ Symbols: [{ Symbol: "T", Unit: "s" }, { Symbol: "t" }, { Symbol: "n", Unit: "" }] } formula] && formula.Expression.StartsWith("T = t / n"), "a formula has its symbols and units");
        check(lesson.Misconceptions is [{ Right.Length: > 0 }] && lesson.Claims.Select(x => x.Kind).Order().SequenceEqual(["Application", "Law", "PriorKnowledge", "Summary"]), "a wrong idea is never stored as a claim");
        check(lesson.Examples is [{ Steps.Count: 2 } example] && !example.Asked.Contains("2 s") && example.Answer.Contains("2 s"), "what is asked and what is answered are separate");
        check(lesson.Experiments is [{ Materials.Count: 3, Steps.Count: 2, Variables: { Independent: ["طول الخيط"], Dependent: ["زمن الدورة"], Controlled.Count: 1 }, Results.Columns: [{ Name: "طول الخيط", Unit: "cm" }, { Name: "زمن الدورة", Unit: "s" }] }],
            "an experiment has its variables and an empty results table");
        var filled = Lesson(Draft(Pendulum with { Bodies = [.. Pendulum.Bodies.Select(x => x.Key == "Investigation" ? (x.Key, x.Body.Replace("زمن الدورة (s)", "زمن الدورة = 2 s")) : x)] }));
        check(filled.Experiments is [{ Results.Columns: [{ Unit: "cm" }] }], "a measured value is never a column of the results table");
        var city = Lesson(New(City));
        check(city is { Formulas.Count: 0, Experiments.Count: 0, Diagrams.Count: 0, Examples.Count: 1 } && city.Problems().Count == 0, "a lesson without a formula, an experiment or a diagram is complete as a model");
        check(Lesson(New(Leaf)).Diagrams is [{ Description: "مقطع عرضي في ورقة مع أسماء الطبقات" }], "a diagram is optional and described in words");
    }

    private static void Ids(Action<bool, string> check)
    {
        var older = Draft(Pendulum);
        check(Lesson(older).Items().Select(x => x.Id).SequenceEqual(Lesson(older).Items().Select(x => x.Id)), "a lesson that is only read has the same ids every time");
        var draft = New(Pendulum);
        var before = Lesson(draft);
        var after = Edit(draft, "Concepts", x => string.Join('\n', x.Split('\n').Reverse()));
        check(after.Definitions[0].Id == before.Definitions[0].Id && after.Explanations[0].Id == before.Explanations[0].Id, "moving lines keeps their ids");
        draft = New(City with { Bodies = [.. City.Bodies.Select(x => x.Key == "Examples" ? (x.Key, "- Trade moved to the bridge after it was built. [S2]") : x)] });
        before = Lesson(draft);
        string InExamples(EducationalLesson x) => x.Outline.First(y => y.Key == "Examples").Items[0];
        after = Edit(draft, "Concepts", x => x.Replace("Trade moved", "All trade moved"));
        check(InExamples(after) == InExamples(before) && after.Find(InExamples(after))?.Check.Status == ItemStatus.Verified && after.Explanations.Count(x => x.Check.Status == ItemStatus.TeacherEdited) == 1,
            "a sentence that stands in two sections is two items, and only the edited one loses its check");
        draft = New(Pendulum);
        after = Edit(draft, "Summary", x => x + "\n" + x);
        check(after.Problems().Count == 0 && after.Claims.Count(x => x.Kind == ScientificClaim.Summary) == 2, "the same sentence twice gives two items with two ids");
    }

    private static void Verification(Action<bool, string> check)
    {
        var lesson = Lesson(New(Pendulum, Question("a", 1), Question("b", 2, QuestionCheck.Teacher), Question("c", 3, QuestionCheck.Review)));
        string Status(LessonItem item) => item.Check.Status;
        check(lesson.Definitions[0].Check is { Status: ItemStatus.Verified, Basis: ItemCheck.BySource } && lesson.ReferencesOf(lesson.Definitions[0]) is [{ Id: "S1", PageStart: 10 }], "a checked statement names the source it rests on");
        check(Status(lesson.Examples[0]) == ItemStatus.NotProven, "an example with a step that names no source is not called verified");
        check(Status(lesson.Phases[0]) == ItemStatus.NotRequired && Status(lesson.Objectives[2]) == ItemStatus.NotRequired, "tasks and aims need no source");
        check(lesson.Assessment.Select(Status).SequenceEqual([ItemStatus.Verified, ItemStatus.TeacherApproved, ItemStatus.NeedsReview]), "a proven key, an approved one and a doubted one are three different states");

        var sections = Page(Draft(City)).Sections;
        var points = LessonVerification.Add(null, [new(ContentFinding.Statement, "Trade moved to the bridge after it was built.", "changed meaning")], sections, true);
        var doubted = Draft(City, true, points);
        TeacherStudioService.RecordLesson(doubted, null, LessonChange.Checked);
        lesson = Lesson(doubted);
        check(lesson.Items().Where(x => x.Check.Status == ItemStatus.NeedsReview).ToList() is [Explanation { Check: { Rule: ContentFinding.Statement, Reason: "changed meaning" } } item] && item.Check.FindingId == points.Findings[0].Id, "a doubt stands on its own item only");
        check(TeacherLessonSharing.WaitingItems(lesson, [sections.First(x => x.Key == "Concepts")]).Count == 1 && TeacherLessonSharing.WaitingItems(lesson, [sections.First(x => x.Key == "Summary")]).Count == 0, "and stops only its own section from being shared");
        var unstable = Draft(City, true, new() { Complete = true });
        unstable.SourcesJson = JsonSerializer.Serialize(Sources.Select(x => x with { Marker = null }), Web);
        TeacherStudioService.RecordLesson(unstable, null, LessonChange.Checked);
        check(Lesson(unstable).Items().All(x => x.Check.Status != ItemStatus.Verified), "a citation number that may point to another source verifies nothing");
    }

    private static void Edits(Action<bool, string> check)
    {
        var draft = New(Pendulum, Question("a", 1), Question("b", 2), Question("c", 3));
        var before = Lesson(draft);
        check(LessonOutcome.Of(Page(draft)) == LessonOutcome.Verified, $"a complete, checked lesson is verified ({LessonOutcome.Of(Page(draft))})");
        var after = Edit(draft, "Concepts", x => x.Replace("لإكمال دورة واحدة", "لإكمال دورتين"));
        check(after.Definitions[0].Id == before.Definitions[0].Id && after.Definitions[0].Check == new ItemCheck(ItemStatus.TeacherEdited), "an edited item keeps its id and loses its check, although it still names a source");
        check(after.Items().Where(x => x.Id != after.Definitions[0].Id).All(x => x.Check == before.Find(x.Id)?.Check), "every other item keeps its own");
        check(LessonOutcome.Of(Page(draft)) == LessonOutcome.TeacherReviewed, "the lesson is then the teacher's, not verified");
        after = Edit(draft, "Concepts", x => x.Replace("لإكمال دورتين", "لإكمال دورة واحدة"));
        check(after.Definitions[0].Check.Status == ItemStatus.TeacherEdited, "typing the old words again does not bring a check back");
        after = Edit(draft, "Concepts", x => x.Replace("- الفكرة: يزداد زمن الدورة عندما يزداد طول الخيط. [S1]", "- الفكرة: يزداد زمن الدورة عندما يزداد طول الخيط."));
        check(after.Explanations[0].Check.Status == ItemStatus.TeacherEdited, "taking the source away is a change too");
        after = Edit(draft, "Examples", x => x.Replace("20 s ÷ 10 = 2 s", "20 s ÷ 10 = 3 s"));
        check(after.Examples[0].Check.Status == ItemStatus.TeacherEdited && after.Examples[0].Id == before.Examples[0].Id, "one changed step ends the check of the whole example");
        after = Edit(draft, "Summary", x => x + "\n- الكواكب تدور حول الشمس. [S1]");
        check(after.Claims[^1].Check.Status == ItemStatus.TeacherEdited, "a sentence the teacher adds is not verified, whatever it cites");
        after = Edit(draft, "Introduction", _ => "- البندول جسم معلق يتأرجح. [S2]", LessonChange.Checked);
        check(after.Claims.First(x => x.Kind == ScientificClaim.PriorKnowledge).Check.Status == ItemStatus.Verified && after.Definitions[0].Check.Status == ItemStatus.TeacherEdited, "a section written again is checked again, and the teacher's own text stays the teacher's");
        // The text was changed by something that does not know the model.
        Change(draft, "Introduction", _ => "- نص آخر تمامًا. [S1]");
        after = Lesson(draft);
        check(after.Claims.First(x => x.Kind == ScientificClaim.PriorKnowledge).Check.Status == ItemStatus.NotRecorded && after.Definitions[0].Id == before.Definitions[0].Id && LessonOutcome.Of(Page(draft)) == LessonOutcome.NotRecorded, "text changed behind the model is noticed and not claimed to be checked");
        // A phase.
        draft = New(City);
        before = Lesson(draft);
        var set = TeacherAssessment.Read(draft.AssessmentJson);
        var plan = LessonPlanText.Copy(set.Plan!, [.. set.Plan!.Phases.Select((x, i) => i == 1 ? x with { Students = "Draw the harbour from the old map." } : x)], set.Plan.Check);
        (set.Plan, set.Lesson, draft.AssessmentJson) = (plan, null, null);
        draft.AssessmentJson = set.Write();
        Change(draft, LessonPlanText.Activities, _ => LessonPlanText.Write(plan, false));
        TeacherStudioService.RecordLesson(draft, before, LessonChange.Teacher);
        after = Lesson(draft);
        check(after.Phases[1].Check.Status == ItemStatus.TeacherEdited && after.Phases.Where((_, i) => i != 1).All(x => x.Check.Status == ItemStatus.NotRequired) && after.Phases[0].Id == before.Phases[0].Id, "an edited phase is marked, the others are not");
    }

    private static void Objectives(Action<bool, string> check)
    {
        var draft = New(City, Question("a", 1), Question("b", 2));
        var before = Lesson(draft);
        int?[] Numbers() => TeacherAssessment.Read(draft.AssessmentJson).Questions.Select(x => x.Objective).ToArray();
        check(before.Assessment[0].ObjectiveId == before.Objectives[0].Id && before.Assessment[1].ObjectiveId == before.Objectives[1].Id, "a question names its objective by id");
        var after = Edit(draft, "Objectives", x => string.Join('\n', x.Split('\n').Reverse()));
        check(Numbers().SequenceEqual([2, 1]) && after.Assessment[0].ObjectiveId == before.Objectives[0].Id, "when objectives are moved, the questions go with them");
        check(Page(draft).Sections.First(x => x.Key == "Assessment").Body.Contains("quantity a? [Objective 2]") && after.Outline.First(x => x.Key == "Assessment").From == LessonSectionOutline.FromQuestions, "and the lesson's text shows the new numbers");
        Edit(draft, "Objectives", x => x.Replace("Explain why the city", "Explain clearly why the old city"));
        check(Numbers().SequenceEqual([2, 1]), "a corrected objective keeps its question");
        Edit(draft, "Objectives", x => x.Replace("- Explain clearly why the old city grew beside the river. [S1]", "- List three taxes of the empire."));
        check(Numbers()[0] is null && Numbers()[1] == 1 && LessonOutcome.Of(Page(draft)) == LessonOutcome.AssessmentIncomplete, "a new objective is not checked by the question of the one it replaced");
    }

    private static void Approval(Action<bool, string> check)
    {
        var draft = New(City, Question("a", 1), Question("b", 2));
        var lesson = Edit(draft, "Concepts", x => x.Replace("sheltered place", "quiet place"));
        var id = lesson.Definitions[0].Id;
        var approved = LessonRevision.Approve(lesson, id, null);
        check(approved?.Find(id)?.Check.Status == ItemStatus.TeacherApproved, "the teacher approves an item");
        TeacherStudioService.RecordLesson(draft, approved, LessonChange.Other);
        check(Lesson(draft).Find(id)?.Check is { Status: ItemStatus.TeacherApproved, Basis: null } && LessonOutcome.Of(Page(draft)) == LessonOutcome.TeacherReviewed, "it is stored as approved by the teacher, never as verified");
        check(LessonRevision.Approve(lesson, lesson.Claims[0].Id, null) is null && LessonRevision.Approve(lesson, "nothing", null) is null, "a verified item is not turned into an approved one");
        check(Edit(draft, "Concepts", x => x.Replace("quiet place", "calm place")).Find(id)?.Check.Status == ItemStatus.TeacherEdited, "a new edit ends the approval as well");
        // An open doubt inside an item that the teacher also changed elsewhere.
        var points = LessonVerification.Add(null, [new(ContentFinding.Statement, "Goods arrived there by boat.")], Page(Draft(City)).Sections, true);
        draft = Draft(City, true, points);
        TeacherStudioService.RecordLesson(draft, null, LessonChange.Checked);
        lesson = Edit(draft, "Examples", x => x.Replace("ten shops", "nine shops"));
        check(lesson.Examples[0].Check.Status == ItemStatus.NeedsReview, "changing another part of an item does not close its doubt");
        lesson = Edit(draft, "Examples", x => x.Replace("Goods arrived there by boat.", "Goods came to the harbour."));
        check(lesson.Examples[0].Check.Status == ItemStatus.TeacherEdited, "changing the doubted line does, and the item is the teacher's");
    }

    private static void Older(Action<bool, string> check)
    {
        var draft = Draft(Pendulum, true, null, Question("a", 1, null));
        var saved = draft.AssessmentJson;
        var lesson = Lesson(draft);
        check(lesson.Items().All(x => x.Check.Status is ItemStatus.NotRecorded or ItemStatus.NotRequired) && lesson.Definitions[0].Check.Status == ItemStatus.NotRecorded, "nothing is claimed about a lesson from before the model");
        check(draft.AssessmentJson == saved && LessonOutcome.Of(Page(draft)) == LessonOutcome.NotRecorded, "reading it changes nothing");
        lesson = Edit(draft, "Summary", x => x.Replace("الطول", "طول الخيط"));
        check(lesson.Claims.Single(x => x.Kind == ScientificClaim.Summary).Check.Status == ItemStatus.TeacherEdited && lesson.Definitions[0].Check.Status == ItemStatus.NotRecorded, "its first edit is recorded, and the rest stays unrecorded");
        var free = Draft(Leaf, false);
        free.AssessmentJson = null;
        check(Lesson(free) is { Plan: null, Phases.Count: 0, Assessment.Count: 0 } and { Objectives.Count: 2 }, "a lesson without a plan or questions is read too");
    }

    private static void Storage(Action<bool, string> check)
    {
        var draft = New(Pendulum, Question("a", 1));
        var good = draft.AssessmentJson!;
        foreach (var (damage, name) in new (Action<JsonObject>, string)[]
                 {
                     (x => x["lesson"]!["schemaVersion"] = EducationalLesson.CurrentVersion + 1, "a newer version"), (x => x["lesson"] = "text", "another kind of value"),
                     (x => x["lesson"]!["objectives"] = 5, "a damaged list"), (x => x["lesson"]!["claims"]![0]!["id"] = x["lesson"]!["objectives"]![0]!["id"]!.GetValue<string>(), "a repeated id"),
                     (x => x["lesson"]!["outline"] = null, "a missing outline")
                 })
        {
            var json = JsonNode.Parse(good)!.AsObject();
            damage(json);
            draft.AssessmentJson = json.ToJsonString();
            var lesson = Lesson(draft);
            check(TeacherAssessment.Read(draft.AssessmentJson) is { Questions.Count: 1, Plan: not null } && lesson.Problems().Count == 0 && Same(Page(draft).Sections, LessonTextAdapter.Write(lesson)) &&
                  lesson.Items().All(x => x is AssessmentItem || x.Check.Status != ItemStatus.Verified), $"{name} costs neither the lesson nor its questions, and proves nothing");
        }
        // The longest usual case: 60 minutes in Arabic with a full set of questions.
        var many = Enumerable.Range(1, 12).Select(i => new TeacherQuestion("q" + i, "mcq", string.Concat(Enumerable.Repeat("ما العلاقة بين طول الخيط وزمن الدورة؟ ", 4)) + i, ["يزداد", "يقل", "يبقى ثابتًا", "لا علاقة"], "1",
            string.Concat(Enumerable.Repeat("لأن الزمن يزداد مع الطول. ", 6)), "كتاب", 1, QuestionCheck.Confirmed)).ToArray();
        string Longer(string body) => string.Join('\n', Enumerable.Range(1, 4).Select(i => body.Replace(".", $" في الحالة {i}.")));
        var big = New(Pendulum with { Bodies = [.. Pendulum.Bodies.Select(x => x.Key is "Concepts" or "Examples" ? (x.Key, Longer(x.Body)) : x)] }, many);
        check(big.AssessmentJson!.Length < 45000 && TeacherAssessment.Read(big.AssessmentJson).Lesson is not null && big.AssessmentJson.Contains("زمن الدورة"), $"a long Arabic lesson fits with its model ({big.AssessmentJson.Length} characters)");
        var huge = Draft(City, true, new() { Complete = true }, [.. Enumerable.Range(1, 30).Select(i => new TeacherQuestion("q" + i, "short", new string('a', 480) + i, [], new string('b', 290), new string('c', 490), "Book", 1, QuestionCheck.Confirmed))]);
        Change(huge, "Concepts", _ => string.Join('\n', Enumerable.Range(1, 60).Select(i => $"- Idea: {new string('d', 300)} {i}. [S1]")));
        TeacherStudioService.RecordLesson(huge, null, LessonChange.Checked);
        check(huge.AssessmentJson!.Length <= 60000 && TeacherAssessment.Read(huge.AssessmentJson).Questions.Count == 30 && Lesson(huge).Explanations.All(x => x.Check.Status == ItemStatus.NotRecorded), "a lesson that is too long for the column keeps its questions, and nothing is claimed about its text");
        var preparation = new TeacherAiDraft { Workflow = "Prepare", SectionsJson = "[]" };
        TeacherStudioService.RecordLesson(preparation, null, LessonChange.Teacher);
        check(preparation.AssessmentJson is null, "a preparation is a document of a lesson and gets no model of its own");
    }

    /// <summary>Reads lessons exported from an isolated database (one JSON array of drafts) and says whether each one fits the model. Nothing is written.</summary>
    public static void Stored(string file, Action<bool, string> check)
    {
        foreach (var draft in JsonSerializer.Deserialize<List<TeacherAiDraft>>(File.ReadAllText(file))!)
        {
            draft.Workflow = "Create";
            var page = new TeacherStudioPage(draft, TeacherStudioService.ReadSections(draft), JsonSerializer.Deserialize<List<TeacherStudioSource>>(draft.SourcesJson, Web)!, true, null);
            var lesson = LessonRevision.Of(page);
            check(Same(page.Sections, LessonTextAdapter.Write(lesson)) && lesson.Problems().Count == 0, $"stored lesson: {lesson.Objectives.Count} objectives, {lesson.Claims.Count} claims, {lesson.Explanations.Count} explanations, " +
                $"{lesson.Definitions.Count} definitions, {lesson.Formulas.Count} formulas, {lesson.Examples.Count} examples, {lesson.Experiments.Count} experiments, {lesson.Phases.Count} phases, {lesson.Assessment.Count} questions; unread sections {lesson.Outline.Count(x => x.Saved is not null)}");
            var before = draft.AssessmentJson?.Length ?? 0;
            TeacherStudioService.RecordLesson(draft, lesson, LessonChange.Other);
            check(TeacherAssessment.Read(draft.AssessmentJson).Lesson is not null && draft.AssessmentJson!.Length < 45000, $"stored lesson fits with its model ({before} to {draft.AssessmentJson!.Length} characters)");
        }
    }
}
