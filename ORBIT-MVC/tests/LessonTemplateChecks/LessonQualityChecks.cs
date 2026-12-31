using System.Text.Json;
using Orbit.Ai.Lessons;
using Orbit.Ai.Rag;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.Model;
using Orbit.Web.Ai.TeacherStudio.Planning;
using Orbit.Web.Data;

/// <summary>
/// Whether questions measure their objectives, whether an activity's table fits its variables, and whether sound content is refused. Invented examples of
/// several subjects, two languages and different skills, and the recorded answers of one hosted lesson. No database, no model.
/// </summary>
internal static class LessonQualityChecks
{
    public static void Run(Action<bool, string> check)
    {
        Definitions(check);
        Coverage(check);
        Activities(check);
        RecordedActivities(check);
        Located(check);
    }

    private static JsonElement Fixture(string name)
    {
        // Same folder as the engine's fixtures, found from the place of this project.
        var folder = new DirectoryInfo(Environment.CurrentDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "Orbit.Ai", "tests", "fixtures"))) folder = folder.Parent;
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(folder!.FullName, "Orbit.Ai", "tests", "fixtures", name))).RootElement;
    }
    private static JsonElement Reply(JsonElement fixture) => fixture.GetProperty("reply") is { ValueKind: JsonValueKind.String } text ? JsonDocument.Parse(text.GetString()!).RootElement : fixture.GetProperty("reply");
    private static List<string> Texts(JsonElement list) => list.EnumerateArray().Select(x => x.GetString()!).ToList();

    // ---- "What is X?" ------------------------------------------------------------------------------------------------------------------------------

    private static (string Result, string? Evidence, string? Doubt) Key(string passage, string prompt, string key, params string[] others)
    {
        var question = others.Length == 0 ? new LearningQuestion(1, "SHORT", prompt, [], key, "", "") : new LearningQuestion(1, "MC", prompt, [.. others.Prepend(key)], "1", "", "");
        return TeacherKeyCheck.Check(question, new AiAnswer(AnswerStatus.Grounded, key + " [S1]", [new("S1", "book", "Book", 1, 1, 1, null, "", true) { Passage = passage }], "en", null, TimeSpan.Zero, "", 1, []));
    }

    private static void Definitions(Action<bool, string> check)
    {
        var recorded = Fixture("hosted-lesson-20261223.json");
        var source = recorded.GetProperty("source") is { ValueKind: JsonValueKind.String } one ? one.GetString()! : string.Join('\n', Texts(recorded.GetProperty("source")));
        const string biology = "The cell wall is a stiff layer around the plant cell. The cell membrane is a thin layer around every cell. The cell wall supports the plant cell.";
        const string history = "الهدنة هي وقف القتال مدة محددة. معاهدة السلام هي اتفاق ينهي الحرب. وقعت الهدنة قبل اتفاق ينهي الحرب بسنة.";
        foreach (var (passage, prompt, key, others) in new (string, string, string, string[])[]
                 {
                     (source, "ما الاستطالة؟", "الزيادة في طول النابض عن طوله الأصلي", ["طول النابض الأصلي", "طول النابض بعد تعليق الثقل"]),
                     (source, "الاستطالة هي:", "الزيادة في طول النابض عن طوله الأصلي", ["طول النابض الأصلي", "طول النابض بعد تعليق الثقل"]),
                     (biology, "What is the cell wall?", "a stiff layer around the plant cell", ["a thin layer around every cell", "the plant cell"]),
                     (history, "ما الهدنة؟", "وقف القتال مدة محددة", ["اتفاق ينهي الحرب", "القتال"])
                 })
            check(Key(passage, prompt, key, others) is { Result: TeacherKeyCheck.Confirmed, Doubt: null }, $"a printed definition confirms its key, also when other choices use the same words: {prompt}");
        // The other choice of the same question, and a term the source defines twice, are never confirmed.
        check(Key(source, "ما الاستطالة؟", "طول النابض الأصلي", "الزيادة في طول النابض عن طوله الأصلي", "طول النابض بعد تعليق الثقل").Result != TeacherKeyCheck.Confirmed, "a choice that only shares words with the definition is not the answer");
        check(Key(biology, "What is the cell wall?", "a thin layer around every cell", "a stiff layer around the plant cell").Result != TeacherKeyCheck.Confirmed, "the definition of another term is not the answer");
        const string twice = "A solution is a liquid with something dissolved in it. A solution is an answer to a problem.";
        check(Key(twice, "What is a solution?", "a liquid with something dissolved in it", "an answer to a problem", "a solid").Result != TeacherKeyCheck.Confirmed, "a term with two printed meanings has two answers");
        check(Key("Force is a vector quantity. Velocity is a vector quantity.", "Which of these is a vector quantity?", "Force", "Velocity", "Mass") is { Doubt: TeacherKeyCheck.TwoAnswers }, "two right choices are still found");
    }

    // ---- Questions and objectives ------------------------------------------------------------------------------------------------------------------

    private static TeacherQuestion Question(int objective, LearningSkill? shows, string? check = QuestionCheck.Confirmed) =>
        new($"q{objective}{shows}{check}", "SHORT", "?", [], "x", "", null, objective, check, null, shows?.ToString());

    private static void Coverage(Action<bool, string> check)
    {
        static TeacherAssessment Of(params TeacherQuestion[] questions) => new() { Questions = [.. questions] };
        foreach (var (objective, low, enough) in new[]
                 {
                     ("يحسب الطالب الكثافة باستخدام العلاقة ρ = m / V.", LearningSkill.Remember, LearningSkill.Calculate),
                     ("Calculate the area of a rectangle.", LearningSkill.Understand, LearningSkill.Calculate),
                     ("Compare the causes of the two wars.", LearningSkill.Remember, LearningSkill.Analyze),
                     ("يعرب الطالب الجملة الاسمية.", LearningSkill.Remember, LearningSkill.Apply),
                     ("Explain how plants make food.", LearningSkill.Remember, LearningSkill.Understand)
                 })
        {
            string[] one = [objective];
            check(PreparationFromLesson.WithoutQuestion(one, Of(Question(1, low))).SequenceEqual([1]), $"a {low} question does not cover: {objective}");
            check(PreparationFromLesson.WithoutQuestion(one, Of(Question(1, low), Question(1, enough))).Count == 0, $"a {enough} question does: {objective}");
            check(PreparationFromLesson.WithoutQuestion(one, Of(Question(1, null))).Count == 0 && PreparationFromLesson.WithoutQuestion(one, Of(Question(1, low, QuestionCheck.Teacher))).Count == 0,
                "a question saved before this check, and one the teacher took over, count as before");
            check(PreparationFromLesson.WithoutQuestion(one, Of(Question(1, enough, QuestionCheck.Review))).Count == 1, "an open question covers nothing, whatever it shows");
        }
        // Work with the hands: one supporting question is enough to stop asking, and the objective still waits for the teacher.
        string[] design = ["Design a poster about recycling."];
        check(PreparationFromLesson.ToAskFor(design, []).Count == 1 && PreparationFromLesson.ToAskFor(design, [Question(1, LearningSkill.Understand)]).Count == 0 && PreparationFromLesson.WithoutQuestion(design, Of(Question(1, LearningSkill.Understand))).Count == 1,
            "an objective that no written question can show is not asked for again and again, and is not called assessed");
        // Storage: the new field is only written when it is known, and an unknown name never hides a question.
        check(!Of(Question(1, null)).Write()!.Contains("shows", StringComparison.OrdinalIgnoreCase) && TeacherAssessment.Read(Of(Question(1, LearningSkill.Apply)).Write()).Questions[0].Shows == "Apply", "the skill is stored only for questions that have one");
        check((Question(1, null) with { Shows = "Levitate" }).Measures(design[0]), "an unknown skill name counts as an older question");
        // The recorded lesson: one of its questions asks for the relation although the objective is to calculate with it.
        var recorded = Fixture("hosted-lesson-20261223.json");
        var reply = Reply(recorded);
        var source = recorded.GetProperty("source") is { ValueKind: JsonValueKind.String } text ? text.GetString()! : string.Join('\n', Texts(recorded.GetProperty("source")));
        var objectives = reply.GetProperty("objectives").EnumerateArray().Select(x => x.GetProperty("text").GetString()!).ToList();
        var keys = reply.GetProperty("objectives").EnumerateArray().Select(x => x.GetProperty("key").GetString()!).ToList();
        var questions = reply.GetProperty("questions").EnumerateArray().Select(x => Question(keys.IndexOf(x.GetProperty("objective").GetString()!) + 1,
            QuestionSkill.Of(x.GetProperty("prompt").GetString()!, x.GetProperty("answer").GetString()!, [source]))).ToArray();
        check(PreparationFromLesson.WithoutQuestion(objectives, Of(questions)).SequenceEqual([2]), $"the recorded lesson: the calculation objective has only a recall question ({string.Join(", ", questions.Select(x => x.Shows))})");
        var solved = QuestionSkill.Of("أثرت قوة مقدارها 8 N في نابض فاستطال 0.02 m. ما ثابت النابض؟", "400 N/m", [source]);
        check(PreparationFromLesson.WithoutQuestion(objectives, Of([.. questions, Question(2, solved)])).Count == 0, "a calculation with new values closes it");
    }

    // ---- Activities --------------------------------------------------------------------------------------------------------------------------------

    private static GeneratedActivity Work(string question, string[] steps, string[] changed, string[] measured, string[] same, params (string Name, string Unit)[] columns) =>
        new(question, "", ["material"], steps, changed.Length + measured.Length > 0, changed, measured, same, columns.Select(x => new GeneratedColumn(x.Name, x.Unit)).ToList(), [question], "", "", new(1, "")) { Id = "activity-1" };

    private static readonly LessonTeachingPlan Direct = new() { Strategies = ["direct"], Check = "?", Phases = TeachingStrategies.Phases(["direct"], null, 45, false)! };
    private static readonly LessonTeachingRules Rules = new(Direct);
    private static GeneratedActivity Completed(GeneratedActivity x, bool arabic) => Rules.Complete(new() { Activities = [x] }, arabic).Activities[0];
    private static List<string> Problems(GeneratedActivity x, bool arabic) => Rules.Check(Rules.Complete(new() { Activities = [x] }, arabic), arabic).Select(y => $"{y.Rule}: {y.Detail}").ToList();

    private static void Activities(Action<bool, string> check)
    {
        // Biology, two measured variables: only one has a column.
        var plants = Work("How does the light affect the height and the number of leaves of a seedling?", ["Put each seedling at another light intensity.", "Measure the height every week.", "Count the leaves."],
            ["light intensity (lux)"], ["height of the seedling (cm)", "number of leaves"], ["amount of water"], ("height of the seedling", ""));
        var done = Completed(plants, false);
        check(done.ResultsColumns.Select(x => $"{x.Name}|{x.Unit}").SequenceEqual(["light intensity|lux", "height of the seedling|cm", "number of leaves|"]), $"every variable gets its own column, with its unit ({string.Join("; ", done.ResultsColumns)})");
        check(Problems(plants, false).Count == 0, $"and then nothing is left to correct ({string.Join("; ", Problems(plants, false))})");
        var ids = ActivityMeasurements.Of(done.Independent, done.Dependent, done.Controlled, done.ResultsColumns.Select(x => (x.Name, (string?)x.Unit)));
        check(ids.Quantities.Select(x => x.Id).SequenceEqual(["IV1", "DV1", "DV2", "CV1"]) && ids.Columns.Select(x => x.QuantityId).SequenceEqual(["IV1", "DV1", "DV2"]), "variables have ids and every column names the variable it is for");
        check(done.ResultsColumns.All(x => !x.Name.Any(char.IsDigit)), "no value is written into the table");

        // Chemistry: the steps measure something the table cannot hold.
        var salt = Work("كيف تؤثر كتلة الملح في درجة غليان الماء؟", ["أضف كتلة مختلفة من الملح في كل مرة.", "قس درجة الغليان.", "قس الضغط الجوي عند كل محاولة."], ["كتلة الملح (g)"], ["درجة غليان الماء"], ["حجم الماء"], ("كتلة الملح", "g"), ("درجة غليان الماء", ""));
        check(Problems(salt, true) is [var pressure] && pressure.StartsWith("NoResultsTable") && pressure.Contains("الضغط"), $"a measured quantity without a column is found ({string.Join("; ", Problems(salt, true))})");
        // Physics: a unit of another kind.
        var spring = Work("كيف تتغير استطالة النابض مع القوة؟", ["غير القوة المؤثرة في النابض.", "قس استطالة النابض."], ["القوة (N)"], ["استطالة النابض (cm)"], [], ("القوة", "N"), ("استطالة النابض", "kg"));
        check(Problems(spring, true) is [var unit] && unit.StartsWith("ActivityMismatch") && unit.Contains("DV1"), $"a unit that cannot belong to the variable is found ({string.Join("; ", Problems(spring, true))})");
        check(Problems(spring with { ResultsColumns = [new("القوة", "N"), new("استطالة النابض", "mm")] }, true).Count == 0, "another unit of the same kind is right");
        // Earth science: a dependent variable that nobody measures.
        var rain = Work("How does the slope affect the soil that is lost?", ["Change the slope of the tray.", "Pour the water on the tray."], ["slope of the tray"], ["infiltration rate"], []);
        check(Problems(rain, false).Any(x => x.Contains("never measured")), "a dependent variable that no step is about is found");
        // Too many columns: reported, not hidden.
        var wide = Work("How does the slope affect the speed?", ["Change the slope.", "Measure the speed."], ["slope"], ["speed"], [], ("first run", ""), ("second run", ""), ("third run", ""), ("fourth run", ""), ("fifth run", ""), ("mean", ""));
        check(Completed(wide, false).ResultsColumns.Count == 6 && Problems(wide, false).Count(x => x.StartsWith("NoResultsTable")) == 2, "a table without room keeps its columns, and the missing ones are named");

        // History, language and art: nothing is measured, so nothing is asked for and nothing is added.
        foreach (var (watching, arabic) in new[]
                 {
                     (Work("What does the letter tell us about the harbour?", ["Read the letter in pairs.", "Underline what it says about the harbour.", "Discuss who wrote it."], [], [], []), false),
                     (Work("ما الأفعال الماضية في النص؟", ["اقرأ النص قراءة صامتة.", "ضع خطًا تحت كل فعل ماض في النص."], [], [], []), true)
                 })
            check(Completed(watching, arabic).ResultsColumns.Count == 0 && Problems(watching, arabic).Count == 0, $"an activity without measurements needs no table: {watching.Question} ({string.Join("; ", Problems(watching, arabic))})");

        // The written form of an activity (a lesson from the text path) follows the same rules.
        var body = "- Question: How does the light affect the height of a seedling?\n- Step: Change the light.\n- Step: Measure the height of the seedling.\n- Independent: light\n- Dependent: height of the seedling (cm); number of leaves\n- Table: height of the seedling\n- Analysis: How does the height change with the light?";
        var aligned = LessonTeachingText.Align(body, false, false)!;
        check(aligned.Contains("light; height of the seedling (cm); number of leaves"), $"a written activity gets the same columns ({aligned.Split('\n').FirstOrDefault(x => x.Contains("able"))})");
    }

    private static void RecordedActivities(Action<bool, string> check)
    {
        foreach (var (file, column) in new[] { ("hosted-lesson-20261223.json", "الثقل المعلق بالنابض"), ("structured-lesson-20261223.json", "نوع الجسم الصلب") })
        {
            var x = Reply(Fixture(file)).GetProperty("activities")[0];
            var work = new GeneratedActivity(x.GetProperty("question").GetString()!, x.GetProperty("prediction").GetString()!, Texts(x.GetProperty("materials")), Texts(x.GetProperty("steps")).Where(y => y.Length > 1).ToList(), true,
                Texts(x.GetProperty("independent")), Texts(x.GetProperty("dependent")), Texts(x.GetProperty("controlled")),
                x.GetProperty("resultsColumns").EnumerateArray().Select(y => new GeneratedColumn(y.GetProperty("name").GetString()!, y.GetProperty("unit").GetString()!)).ToList(),
                Texts(x.GetProperty("analysis")).Where(y => y.Length > 1).ToList(), x.GetProperty("conclusion").GetString()!, "", new(1, "")) { Id = "activity-1" };
            var done = Completed(work, true);
            check(done.ResultsColumns.Count == work.ResultsColumns.Count + 1 && done.ResultsColumns[0] == new GeneratedColumn(column, "") && done.ResultsColumns.Skip(1).SequenceEqual(work.ResultsColumns), $"recorded activity: the column for what is changed was missing and is added empty ({string.Join("; ", done.ResultsColumns.Select(y => y.Name))})");
            var left = Problems(work, true).Where(y => y.StartsWith("NoResultsTable")).ToList();
            check(left.Count == 0, $"recorded activity: no other column is missing ({string.Join("; ", left)})");
        }
    }

    // ---- Where a doubt belongs ---------------------------------------------------------------------------------------------------------------------

    private static void Located(Action<bool, string> check)
    {
        const string line = "The harbour made the city rich.";
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var plan = new LessonTeachingPlan { Strategies = ["direct"], Check = "?", Phases = TeachingStrategies.Phases(["direct"], null, 45, false)! };
        List<TeacherStudioSource> sources = [new("book", 1, "Invented book", 10, 11, "S1")];
        // The explanation has a doubt; the summary says the same words and was confirmed by its own source.
        var lesson = new GeneratedLesson
        {
            Objectives = [new("O1", "Explain why the city grew.") { Id = "obj-1" }],
            Explanations = [new(line, ["O1"], new(1, "")) { Id = "exp-1" }, new("Boats could stop there in every season.", ["O1"], new(1, "")) { Id = "exp-2" }],
            Summary = [new(line, ["O1"], new(1, "")) { Id = "sum-1", Kind = "Summary" }]
        };
        var made = new CheckedLesson(lesson, lesson.Items().ToDictionary(x => x.Id, x => new ItemVerdict(x.Id is "exp-2" or "sum-1", null)), [], 1);
        var mapped = GeneratedLessonMapper.Map(made, new Dictionary<int, int> { [1] = 1 }, plan, false);
        TeacherAiDraft Store(string? part)
        {
            var verification = LessonVerification.Add(null, [new ContentFinding(ContentFinding.Statement, line) { ItemId = part }], mapped.Sections, complete: true);
            var draft = new TeacherAiDraft { Topic = "Invented", Workflow = "Create", Language = "en", SubjectCode = "history", GradeCode = "8", DurationMinutes = 45, LessonSource = "Official", Strategy = "direct",
                SourcesJson = JsonSerializer.Serialize(sources, web), SectionsJson = JsonSerializer.Serialize(mapped.Sections, web), AssessmentJson = new TeacherAssessment { Plan = plan, Verification = verification }.Write() };
            TeacherStudioService.RecordLesson(draft, null, LessonChange.Checked, mapped.Lesson);
            return draft;
        }
        EducationalLesson Read(TeacherAiDraft draft) => LessonRevision.Of(new(draft, TeacherStudioService.ReadSections(draft), sources, true, null));
        // The summary first, then the explanation.
        static List<LessonItem> Same(EducationalLesson x) => x.Items().Where(y => y.Lines().Any(z => z.Text.Contains("harbour made"))).ToList();
        var named = Store("exp-1");
        var lessonNow = Read(named);
        check(Same(lessonNow)[1].Check.Status == ItemStatus.NeedsReview && Same(lessonNow)[0].Check.Status == ItemStatus.Verified, $"a doubt stays with its own part, and verified content with the same words keeps its check ({Same(lessonNow)[1].Check.Status}, {Same(lessonNow)[0].Check.Status})");
        check(TeacherAssessment.Read(named.AssessmentJson).Verification!.Findings[0].ItemId == Same(lessonNow)[1].Id, "the doubt names the part by its id in the saved lesson");
        var old = Read(Store(null));
        check(Same(old)[0].Check.Status == ItemStatus.NeedsReview && Same(old)[1].Check.Status == ItemStatus.NeedsReview, "a doubt without an id is found by its text, as before");
        // Moving the doubted words to another part does not lose the doubt.
        var before = lessonNow;
        var sections = JsonSerializer.Deserialize<List<TeacherStudioSection>>(named.SectionsJson, web)!;
        named.SectionsJson = JsonSerializer.Serialize(sections.Select(x => x with { Body = x.Body.Contains("Boats could stop") ? x.Body.Replace(line, "Trade grew.").Replace("Boats could stop there in every season.", line) : x.Body }).ToList(), web);
        TeacherStudioService.RecordLesson(named, before, LessonChange.Teacher);
        var moved = Read(named).Explanations.Where(x => x.Text.Contains("harbour made")).ToList();
        check(moved.Count > 0 && moved.All(x => x.Check.Status is not ItemStatus.Verified), "doubted words in another place are not called verified");
    }
}
