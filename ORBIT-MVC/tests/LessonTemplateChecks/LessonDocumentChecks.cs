using System.Text.Json;
using Orbit.Ai.Rag;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.Model;
using Orbit.Web.Ai.TeacherStudio.Planning;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Adapters;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model;
using Orbit.Web.Data;
using static LessonModelChecks;

/// <summary>
/// The documents of a lesson, all made from its canonical model: that nothing is lost or invented on the way, that students see no answer early, and that
/// lessons saved before the model give the same documents as before. Invented lessons. No database, no model.
/// </summary>
internal static class LessonDocumentChecks
{
    private const string Reveals = "تزداد استطالة الشريط كلما زاد الثقل المعلق";

    // Six columns, a variable without a column, an expected prediction and an analysis line that already gives the result.
    private static readonly Sample Stretch = Pendulum with
    {
        Name = "Rubber band", Bodies = [.. Pendulum.Bodies.Where(x => x.Key != "Investigation"), ("Investigation",
            $"- سؤال النشاط: كيف يؤثر الثقل المعلق في استطالة الشريط؟\n- التوقع: {Reveals}\n- المواد: شريط مطاطي؛ أثقال؛ مسطرة\n- خطوة: علّق الثقل بالشريط.\n- خطوة: سجّل القراءة.\n" +
            "- المتغير المستقل: الثقل المعلق (N)\n- المتغير التابع: استطالة الشريط (cm)\n- المتغيرات المضبوطة: نوع الشريط\n" +
            "- أعمدة جدول البيانات: الثقل المعلق؛ الطول الأصلي (cm)؛ الطول النهائي (cm)؛ درجة الحرارة (°C)؛ زمن الانتظار (s)\n" +
            $"- سؤال التحليل: {Reveals}\n- سؤال التحليل: ارسم العلاقة بين الكميتين.\n- الاستنتاج: {Reveals} [S1]\n- نتيجة التعلم من النشاط: يصف الطلبة العلاقة.\n- مصدر النشاط: نشاط مقترح من ORBIT")]
    };

    public static void Run(Action<bool, string> check)
    {
        SameContent(check);
        AllDocumentsAgree(check);
        NoEarlyAnswers(check);
        Tables(check);
        Doubts(check);
        ObjectiveLinks(check);
        Older(check);
        Length(check);
    }

    private static string Json(object? value) => JsonSerializer.Serialize(value, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    private static IReadOnlyList<SlideSpec> Slides(TeacherAiDraft draft, bool students = false, IReadOnlyCollection<string>? sections = null, bool questions = true) =>
        StudentDeckBuilder.Build(Page(draft), "Subject", "Grade", students, questions, sections).Slides;
    private static string OnSlides(IEnumerable<SlideSpec> slides) => Json(slides.Select(x => x with { Notes = new SlideNotes(0, []) }));
    private static string Worksheet(TeacherAiDraft draft) => LessonWorksheetAssignmentDraft.FromAiDraft(draft)!.Instructions;

    private static void SameContent(Action<bool, string> check)
    {
        foreach (var sample in new[] { Pendulum, City, Leaf })
        {
            var page = Page(New(sample, Question("a", 1)));
            var document = LessonDocument.Of(page);
            // One difference is meant: the text reader took a picture described in Arabic for an explanation.
            var text = LessonTeachingText.Content(page.Sections);
            text = text with { Ideas = text.Ideas.Where(x => !document.Pictures.Any(x.EndsWith)).ToList() };
            check(Json(document.Teaching) == Json(text), $"the model gives the documents the same teaching material as the text did: {sample.Name}");
            // Every teaching item is in the material, or it is named with the reason.
            var shown = Json(document.Teaching) + Json(document.Pictures);
            var lost = document.Lesson.Items().Where(x => x is Explanation or Definition or Formula or WorkedExample or Misconception or Diagram or PracticalActivity or ScientificClaim { Kind: ScientificClaim.Law or ScientificClaim.Application })
                .Where(x => document.LeftOut.All(y => y.Id != x.Id) && x.Lines().Where(y => y.Label is not ("Symbols" or "Table" or "Materials" or "Independent" or "Dependent" or "Controlled" or "Origin" or "Find"))
                    .Any(y => !shown.Contains(Json(TeacherStudioService.WithoutMarkers(x is Definition term ? term.Meaning : y.Text).Replace("Illustrations: ", "").TrimEnd('.')).Trim('"')))).Select(x => x.Id).ToList();
            check(lost.Count == 0, $"no part of the lesson disappears without a reason: {sample.Name} {string.Join(", ", lost)}");
        }
    }

    private static void AllDocumentsAgree(Action<bool, string> check)
    {
        var draft = New(Pendulum, Question("a", 1), Question("b", 2));
        var document = LessonDocument.Of(Page(draft));
        var slides = OnSlides(Slides(draft));
        var form = PreparationFromLesson.Build(document);
        var worksheet = Worksheet(draft);
        check(slides.Contains("T = t / n") && document.Teaching.Symbols.All(x => slides.Contains(x.Symbol) && slides.Contains(x.Quantity) && (x.Unit.Length == 0 || slides.Contains(x.Unit))), "the relation, its symbols and its units are on the slides");
        check(document.Teaching.Examples is [var example] && example.Steps.All(slides.Contains) && slides.Contains(example.Answer) && slides.Contains(example.Given), "the worked example is there with every step");
        check(TeacherStudioParser.Valid(form, "Prepare") && document.Objectives.All(x => form.Single(y => y.Key == "Outcomes").Body.Contains(x.Text) && slides.Contains(x.Text)), "the official form and the slides have the same objectives");
        var activity = document.Teaching.Investigation!;
        check(form.Any(x => x.Body.Contains(activity.Question)) && slides.Contains(activity.Question) && worksheet.Contains(activity.Question), "one activity stands in all three documents");
        check(new[] { "quantity a", "quantity b" }.All(x => slides.Contains(x) && worksheet.Contains(x)), "and so do the verified questions");
        check(!new[] { slides, worksheet, Json(form) }.Any(x => x.Contains("[S1]") || x.Contains("[S2]")), "none shows a citation mark");
        var picture = New(Leaf);
        check(Slides(picture).Any(x => x.Notes.TeachingSteps.Any(y => y.Contains("مقطع عرضي"))) && !OnSlides(Slides(picture)).Contains("مقطع عرضي"), "a picture described in words is a task for the teacher");
    }

    private static void NoEarlyAnswers(Action<bool, string> check)
    {
        foreach (var students in new[] { false, true })
        {
            var draft = New(Stretch, Question("a", 1));
            var slides = Slides(draft, students);
            var table = slides.ToList().FindIndex(x => x.ConceptTable?.Rows[0].Contains("المحاولة") == true);
            check(table > 0 && !OnSlides(slides.Take(table + 1)).Contains(Reveals), $"no slide up to the results tells the result (students {students})");
            check(OnSlides(slides.Skip(table + 1)).Contains(Reveals) && slides[^1].Layout is SlideLayout.Summary or SlideLayout.Section, $"the conclusion comes with the summary (students {students})");
            check(!OnSlides(slides).Contains("An answer"), $"no slide has the answer of a question (students {students})");
        }
        var lesson = New(Stretch, Question("a", 1));
        check(Slides(lesson).Any(x => x.Notes.TeachingSteps.Any(y => y.Contains(Reveals))), "the teacher reads the expected result in the notes");
        var worksheet = Worksheet(lesson);
        check(!worksheet.Contains(Reveals) && !worksheet.Contains("An answer") && !worksheet.Contains("يصف الطلبة العلاقة") && worksheet.Contains("ارسم العلاقة بين الكميتين"), "the worksheet asks and does not answer");

        var page = Page(lesson);
        var chosen = page.Sections.Where(x => x.Key is "Investigation" or "Summary").ToList();
        var read = LessonDocument.Of(page, LessonAudience.Students, ["Investigation", "Summary"]).ForReading(chosen);
        check(!read.Single(x => x.Key == "Investigation").Body.Contains(Reveals) && read.Single(x => x.Key == "Summary").Body.Contains(Reveals + " [S1]"), "the shared text gives the conclusion at the end, with its source");
        var alone = LessonDocument.Of(page, LessonAudience.Students, ["Investigation"]).ForReading(chosen[..1]);
        check(alone is [var only] && !only.Body.Contains(Reveals) && only.Body.Contains("ارسم العلاقة"), "a shared activity alone does not give it at all");
        Edit(lesson, "Investigation", body => body + "\nانتبه إلى سلامتك عند تعليق الأثقال.");
        var own = LessonDocument.Of(Page(lesson), LessonAudience.Students, ["Investigation"]);
        check(own.ForReading(Page(lesson).Sections.Where(x => x.Key == "Investigation").ToList())[0].Body.Contains("انتبه إلى سلامتك") && own.LeftOut.Any(x => x.Reason == LeftOutItem.Incomplete), "a line the teacher added to the activity is shared, and its absence from the slides is told");
        // A real question stays, also when its words are close to the conclusion.
        check(LessonDocument.Of(Page(New(Pendulum))).Teaching.Investigation!.Prediction.Contains("ماذا تتوقع"), "a prediction question is shown as it is");
    }

    private static void Tables(Action<bool, string> check)
    {
        var draft = New(Stretch, Question("a", 1));
        var work = LessonDocument.Of(Page(draft)).Teaching.Investigation!;
        check(work.Columns.Count == 6 && work.Columns.Contains("الثقل المعلق (N)") && work.Columns.Contains("استطالة الشريط (cm)"), $"every variable has its column and its unit ({string.Join(" | ", work.Columns)})");
        var tables = Slides(draft).Where(x => x.ConceptTable?.Rows[0].Contains("المحاولة") == true).Select(x => x.ConceptTable!).ToList();
        check(tables.Count == 2 && work.Columns.SequenceEqual(tables.SelectMany(x => x.Rows[0].Skip(1))), "a wide table goes on over two slides and no column is dropped");
        check(tables.All(x => x.Rows.Skip(1).All(y => y.Skip(1).All(z => z.Length == 0)) && x.Rows.Count == 5), "its cells are empty: no measurement is invented");
        var worksheet = Worksheet(draft);
        check(worksheet.Contains(string.Join(" | ", work.Columns)) && worksheet.Split('\n').Count(x => x.Contains("______ | ______")) == LessonWorksheet.Trials, "the worksheet has the same table with empty cells");
        check(LessonDocument.Of(Page(New(City))).Teaching.Investigation is null && Slides(New(City)).All(x => x.ConceptTable?.Rows[0].Contains("Trial") != true), "a lesson without an activity gets no table");
    }

    private static void Doubts(Action<bool, string> check)
    {
        var doubted = "يزداد زمن الدورة عندما يزداد طول الخيط";
        var draft = New(Pendulum, Question("a", 1), Question("wait", 1, QuestionCheck.Review), Question("old", 1, null));
        var assessment = TeacherAssessment.Read(draft.AssessmentJson);
        assessment.Verification = LessonVerification.Add(null, [new(ContentFinding.Statement, doubted)], Page(draft).Sections, true);
        assessment.Lesson = null;
        draft.AssessmentJson = assessment.Write();
        var (teacher, students) = (LessonDocument.Of(Page(draft)), LessonDocument.Of(Page(draft), LessonAudience.Students));
        check(Json(teacher.Teaching).Contains(doubted) && !Json(students.Teaching).Contains(doubted) && students.LeftOut.Any(x => x.Reason == LeftOutItem.NeedsReview), "a doubted line stays with the teacher and never reaches students");
        check(!OnSlides(Slides(draft, true)).Contains(doubted) && !OnSlides(Slides(draft)).Contains("quantity wait") && !Worksheet(draft).Contains("quantity wait") && !Worksheet(draft).Contains("quantity old"), "nor does an unconfirmed question");
        var part = OnSlides(Slides(New(Pendulum, Question("a", 1)), true, ["Summary"], questions: false));
        check(!part.Contains("T = t / n") && !part.Contains("quantity a") && part.Contains("زمن الدورة يعتمد على الطول"), "a shared copy holds only the chosen sections");
    }

    private static void ObjectiveLinks(Action<bool, string> check)
    {
        var draft = New(Pendulum, Question("a", 1), Question("b", 2));
        var before = LessonDocument.Of(Page(draft)).Objectives;
        // The teacher moves the first objective to the end. The question about it moves with it.
        Edit(draft, "Objectives", body => { var lines = body.Split('\n'); return string.Join('\n', lines.Skip(1).Append(lines[0])); });
        var document = LessonDocument.Of(Page(draft), LessonAudience.Students);
        check(document.Objectives.Select(x => x.Id).SequenceEqual([before[1].Id, before[2].Id, before[0].Id]), "objectives keep their ids when they are moved");
        var sheet = LessonWorksheet.Of(document, 8000)!;
        check(sheet.Questions.Select(x => x.ObjectiveId).SequenceEqual([before[0].Id, before[1].Id]) && sheet.Text.Contains("quantity a? [الهدف 3]") && sheet.Text.Contains("quantity b? [الهدف 1]"), "every question still names its own objective");
        check(Slides(draft).Any(x => x.Notes.TeachingSteps.Any(y => y.Contains($"يقيس الهدف 3: {before[0].Text}"))), "and so do the slides' notes");
    }

    private static void Older(Action<bool, string> check)
    {
        // No plan: the slides those lessons always had.
        var plain = Draft(Pendulum, planned: false);
        check(Json(StudentDeckBuilder.Build(Page(plain), "Subject", "Grade")) == Json(TeacherStudioDeckAdapter.Build(Page(plain), "Subject", "Grade", false)), "a lesson without a plan keeps its slides");
        // A plan and questions, saved before the model: read from the text, with the same documents.
        foreach (var sample in new[] { Pendulum, City, Leaf })
        {
            var (saved, older) = (New(sample, Question("a", 1)), Draft(sample, true, new() { Complete = true }, Question("a", 1)));
            check(TeacherAssessment.Read(older.AssessmentJson).Lesson is null && Json(Slides(saved)) == Json(Slides(older)) && Worksheet(saved) == Worksheet(older) &&
                Json(PreparationFromLesson.Build(LessonDocument.Of(Page(saved)))) == Json(PreparationFromLesson.Build(LessonDocument.Of(Page(older)))), $"a lesson saved before the model gives the same three documents: {sample.Name}");
        }
        var preparation = new TeacherAiDraft { Workflow = "Prepare", Topic = "T", Language = "en", SectionsJson = "[]", AssessmentJson = new TeacherAssessment { Questions = [Question("a", 1)] }.Write() };
        check(Worksheet(preparation).StartsWith("1. What is quantity a?", StringComparison.Ordinal) && !Worksheet(preparation).Contains('['), "a preparation's own questions make the same worksheet as before");
        check(LessonWorksheetAssignmentDraft.FromAiDraft(New(Pendulum)) is null, "a lesson without questions and activities has no worksheet yet");
    }

    private static void Length(Action<bool, string> check)
    {
        foreach (var minutes in new[] { 30, 45, 60 })
            foreach (var sample in new[] { Pendulum, City, Leaf, Stretch })
            {
                var draft = New(sample with { Minutes = minutes }, Question("a", 1), Question("b", 2));
                var slides = Slides(draft);
                var content = LessonDocument.Of(Page(draft)).Teaching;
                var text = OnSlides(slides);
                // Half an hour with an inquiry, a law and an example is more than eight slides; no essential part is cut to reach the number.
                check(slides.Count <= StudentDeckBuilder.MaxSlides(minutes) + (minutes == 30 ? 3 : 0) && (content.Formula.Length == 0 || text.Contains(content.Formula)) && content.Terms.All(x => text.Contains(x.Meaning)) &&
                    content.Examples.Take(1).All(x => text.Contains(x.Answer)) && (content.Investigation?.Columns ?? []).All(text.Contains), $"{minutes} minutes: {slides.Count} slides, and the essential parts are all there: {sample.Name}");
                // The copy for students names its sources and has every form of the law, without becoming longer than allowed.
                var copy = Slides(draft, students: true);
                check(copy.Count <= StudentDeckBuilder.MaxSlides(minutes) + (minutes == 30 ? 3 : 0) && OnSlides(copy).Contains("Invented book") && content.OtherFormulas.All(OnSlides(copy).Contains) && content.OtherFormulas.All(text.Contains),
                    $"{minutes} minutes, the students' copy: {copy.Count} slides with the sources and every form of the law: {sample.Name}");
            }
    }
}
