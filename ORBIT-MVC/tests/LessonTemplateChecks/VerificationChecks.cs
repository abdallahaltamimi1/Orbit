using Orbit.Ai.Rag;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.Planning;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Adapters;
using Orbit.Web.Data;

/// <summary>
/// Whether a question's evidence really answers it, what the outcome of a lesson is, and what may reach students. The independent answer always agrees
/// with the key here, because that is the case that used to be enough. No database, no model.
/// </summary>
internal static class VerificationChecks
{
    public static void Run(Action<bool, string> check)
    {
        Evidence(check);
        Outcomes(check);
        Sharing(check);
        OlderLessons(check);
    }

    private static (string Result, string? Evidence, string? Doubt) Key(string passage, string prompt, string key, params string[] others)
    {
        var question = others.Length == 0 ? new LearningQuestion(1, "SHORT", prompt, [], key, "", "") : new LearningQuestion(1, "MC", prompt, [.. others.Prepend(key)], "1", "", "");
        return TeacherKeyCheck.Check(question, new AiAnswer(AnswerStatus.Grounded, key + " [S1]",
            [new("S1", "book", "Book", 1, 1, 1, null, "", true) { Passage = passage }], "en", null, TimeSpan.Zero, "", 1, []));
    }

    private const string Measurement = "الأرقام المعنوية هي الأرقام المؤكدة في القياس مع رقم أخير مقدر. مثال: في القياس 4.07 m ثلاثة أرقام معنوية، وفي القياس 0.052 m رقمان معنويان.\n" +
        "يقل الخطأ العشوائي عند تكرار القياس وأخذ المتوسط. خطأ شائع: الظن أن كتابة أرقام أكثر تجعل القياس أدق. دقة القياس تحددها الأداة وطريقة استخدامها.";
    private const string Science = "Mass is measured in kilograms, and length is measured in metres. Water boils at 100 degrees at sea level and freezes at 0 degrees.\n" +
        "The liver makes bile. The kidneys filter the blood. Force is a vector quantity. Velocity is a vector quantity. Mass is a scalar quantity.\n" +
        "Many people think that the heart makes bile. The mitochondria release energy. They are found in animal cells.\n" +
        "The first survey found 40 birds in the forest. The second survey found 25 birds in the desert. The Nile is longer than the Congo river.";
    private const string History = "تأسست المدينة سنة 762 على يد الخليفة المنصور. كان في المدينة سوق كبير وجامع. ازدهرت التجارة لأن المدينة تقع على نهر دجلة.";

    private static void Evidence(Action<bool, string> check)
    {
        // The source sentence really answers the question.
        foreach (var (passage, prompt, key, others) in new (string, string, string, string[])[]
                 {
                     (Measurement, "ما الرقم الأخير في القياس الدقيق؟", "رقم مقدر", []),
                     (Measurement, "ما تأثير تكرار القياس وأخذ المتوسط؟", "يقل الخطأ العشوائي", []),
                     (Measurement, "ما الذي يحدد دقة القياس؟", "الأداة وطريقة استخدامها", ["لون الجسم", "كتابة أرقام أكثر"]),
                     (Science, "In which unit is mass measured?", "kilograms", ["metres", "degrees"]),
                     (Science, "At what temperature does water boil at sea level?", "100 degrees", ["0 degrees", "50 degrees"]),
                     (Science, "Which organ makes bile?", "The liver", ["The heart", "The kidneys"]),
                     (Science, "Where are the mitochondria found?", "in animal cells", []),
                     (Science, "Which river is longer than the Congo river?", "The Nile", ["The Tigris", "The Danube"]),
                     (History, "في أي سنة تأسست المدينة؟", "762", []),
                     (History, "لماذا ازدهرت التجارة في المدينة؟", "تقع على نهر دجلة", ["فيها سوق كبير", "أسسها الخليفة المنصور"])
                 })
        {
            var (result, _, doubt) = Key(passage, prompt, key, others);
            check(result == TeacherKeyCheck.Confirmed && doubt is null, $"evidence that answers the question confirms it: {prompt} ({result})");
        }
        // The same words or number stand in the source, but do not decide the question. Neither value may be confirmed.
        foreach (var (passage, prompt, one, two) in new[]
                 {
                     (Measurement, "أي قياس أدق بناءً على أصغر تدريج للأداة؟", "4.07 m", "0.052 m"),
                     (Measurement, "أي القياسين أكثر دقة؟", "4.07 m", "0.052 m"),
                     (Science, "Which survey was more accurate?", "The first survey", "The second survey"),
                     (Science, "Which temperature was measured more precisely?", "100 degrees", "0 degrees"),
                     (Science, "Which habitat is healthier?", "the forest", "the desert"),
                     (History, "أيهما أهم للمدينة؟", "سوق كبير", "نهر دجلة")
                 })
            foreach (var (key, other) in new[] { (one, two), (two, one) })
            {
                var (result, evidence, doubt) = Key(passage, prompt, key, other, "both are equal");
                check(result != TeacherKeyCheck.Confirmed && evidence is null && doubt == TeacherKeyCheck.Underdetermined, $"a comparison the source does not make is underdetermined for either value: {prompt} {key} ({doubt})");
            }
        void Doubt(string expected, string prompt, string key, params string[] others)
        {
            var (result, _, doubt) = Key(Science, prompt, key, others);
            check(result != TeacherKeyCheck.Confirmed && doubt == expected, $"{expected}: {prompt} ({result})");
        }
        Doubt(TeacherKeyCheck.TwoAnswers, "Which of these is a vector quantity?", "Force", "Velocity", "Mass");
        Doubt(TeacherKeyCheck.Opposite, "Which of these is not a vector quantity?", "Force", "Mass", "Energy");
        Doubt(TeacherKeyCheck.NotAnswered, "What do the kidneys produce for digestion?", "bile");
        Doubt(TeacherKeyCheck.GivesAnswer, "The liver makes bile. What does the liver make?", "bile");
        var wrong = Key("Many people think that the heart makes bile.", "Which organ makes bile?", "The heart", "The liver", "The lungs");
        check(wrong.Result != TeacherKeyCheck.Confirmed, "a sentence that reports a common mistake is no evidence");
        check(Key(Science, "Which organ makes bile?", "The spleen", "The liver", "The heart") is { Result: not TeacherKeyCheck.Confirmed, Doubt: null }, "an answer the source never states is refused, not sent to the teacher");
    }

    private static readonly LessonTeachingPlan Teaching = new()
    {
        Strategies = ["direct"], Check = "A short question.",
        Phases = TeachingStrategies.Phases(["direct"], null, 45, false)!.Select(x => x with { Teacher = "Explain net force with a cart.", Students = "Pull a cart and note the reading.", General = false }).ToList()
    };

    private static TeacherStudioPage Page(TeacherAssessment assessment, params (string Key, string Body)[] bodies)
    {
        var sections = LessonPlanText.WithPlan(TeacherStudioParser.CreateKeys.Select(key => new TeacherStudioSection(key, key, bodies.FirstOrDefault(x => x.Key == key).Body ?? "- Explain net force. [S1]")).ToList(),
            Teaching, false, null, null, null);
        assessment.Plan = Teaching;
        return new(new TeacherAiDraft { Topic = "Net force", Workflow = "Create", Language = "en", SubjectCode = "physics", GradeCode = "10", DurationMinutes = 45, LessonSource = "Official",
            AssessmentJson = assessment.Write() }, sections, [], true, null);
    }

    /// <summary>The page of a lesson that was checked and saved now: its canonical lesson is stored with it. An older lesson has none.</summary>
    private static TeacherStudioPage Recorded(TeacherStudioPage page)
    {
        page.Draft.SectionsJson = System.Text.Json.JsonSerializer.Serialize(page.Sections, System.Text.Json.JsonSerializerOptions.Web);
        if (TeacherAssessment.Read(page.Draft.AssessmentJson).Verification?.Complete == true) TeacherStudioService.RecordLesson(page.Draft, null, Orbit.Web.Ai.TeacherStudio.Model.LessonChange.Checked);
        return page with { Sections = TeacherStudioService.ReadSections(page.Draft) };
    }

    private static TeacherQuestion Question(string id, string? state, string? source = "Book", string? reason = null) =>
        new(id, "short", $"What is quantity {id}?", [], "SECRET", null, source, 1, state, reason);

    private const string Doubted = "The net force always equals the weight.";

    private static void Outcomes(Action<bool, string> check)
    {
        LessonVerification Checked(params ContentFinding[] found) => LessonVerification.Add(null, found, [new("Concepts", "Concepts", $"- {Doubted} [S1]\n- Another line.")], complete: true);
        string? Of(TeacherAssessment assessment, string concepts = Doubted) => LessonOutcome.Of(Recorded(Page(assessment, ("Concepts", "- " + concepts + " [S1]"))));
        var found = Checked(new ContentFinding(ContentFinding.Statement, Doubted, "changed meaning"));
        check(found.Findings is [{ Located: true, Accepted: false }], "a doubted line is found in the lesson, whatever its markers");
        check(Of(new() { Verification = found, Questions = [Question("a", QuestionCheck.Confirmed)] }) == LessonOutcome.NeedsTeacherReview, "a doubted line needs the teacher");
        check(Of(new() { Verification = found, Questions = [Question("a", QuestionCheck.Confirmed)] }, "The net force is the sum of all forces.") != LessonOutcome.NeedsTeacherReview, "a corrected line closes its point by itself");
        found.Findings[0] = found.Findings[0] with { Accepted = true };
        check(Of(new() { Verification = found, Questions = [Question("a", QuestionCheck.Confirmed)] }) != LessonOutcome.NeedsTeacherReview, "an accepted line closes its point");
        check(Of(new() { Verification = Checked(new ContentFinding(ContentFinding.ReviewIncomplete, "")) }) == LessonOutcome.NeedsTeacherReview, "a review that did not finish is never success");
        check(Of(new() { Verification = Checked(new ContentFinding(ContentFinding.LeftOut, "A removed line")) }) != LessonOutcome.NeedsTeacherReview, "a line that is not in the lesson blocks nothing");
        check(Checked([.. Enumerable.Range(1, 40).Select(i => new ContentFinding(ContentFinding.Statement, $"Doubted line number {i}"))]) is var many && many.Findings.Count == 13 && many.Findings[^1].Rule == LessonFinding.More,
            "more doubts than the list holds are never forgotten silently");
        check(Of(new() { Verification = Checked(), Questions = [Question("a", QuestionCheck.Confirmed), Question("b", QuestionCheck.Review, reason: TeacherKeyCheck.TwoAnswers)] }) == LessonOutcome.NeedsTeacherReview, "an unproven question needs the teacher");
        check(Of(new() { Verification = Checked(), Questions = [Question("a", QuestionCheck.Confirmed)] }) == LessonOutcome.ContentIncomplete, "a lesson without a worked example is not complete");
        check(Of(new() { Questions = [Question("a", QuestionCheck.Confirmed)] }) == LessonOutcome.NotRecorded, "an older lesson is not claimed to be verified");
        var waiting = Page(new() { Verification = Checked(), Questions = [Question("a", QuestionCheck.Review)] });
        check(TeacherStudioService.AssessmentProblem(waiting) == "AssessmentMissing", "a question that waits for the teacher does not complete the assessment");
        check(TeacherAssessment.Read(new TeacherAssessment { Verification = found }.Write()).Verification?.Findings.SequenceEqual(found.Findings) == true, "the points are stored and read back unchanged");
        // A finding in a section that is written again.
        var again = LessonVerification.Add(Checked(new ContentFinding(ContentFinding.Statement, Doubted)), [new(ContentFinding.Statement, "Another line")], [new("Concepts", "Concepts", "Another line.")], false);
        check(again is { Complete: true, Findings: [{ Text: "Another line" }] }, "a section that is written again replaces its own points only");
    }

    private static void Sharing(Action<bool, string> check)
    {
        TeacherStudioSection concepts = new("Concepts", "Concepts", $"- {Doubted} [S1]"), summary = new("Summary", "Summary", "- Forces add up. [S1]");
        var assessment = new TeacherAssessment
        {
            Questions = [Question("a", QuestionCheck.Confirmed), Question("b", QuestionCheck.Review), Question("c", null), Question("d", null, source: null), Question("e", QuestionCheck.Teacher)],
            Activities = [new("x", "Doubt", 5, Doubted), new("y", "Cart", 5, "Pull a cart.")],
            Verification = LessonVerification.Add(null, [new(ContentFinding.Statement, Doubted)], [concepts, summary], true)
        };
        check(TeacherLessonSharing.Unverified(assessment, [concepts], false) == "ShareUnverified", "a section with a doubted line is not shared");
        check(TeacherLessonSharing.Unverified(assessment, [summary], true) is null, "a section without one is");
        check(TeacherLessonSharing.Unverified(assessment, [summary, new("Assessment", "Assessment", "1. What is quantity b?")], false) == "ShareQuestionsUnverified", "an unproven question in a section's text is not shared");
        check(TeacherLessonSharing.Unverified(new() { Questions = [Question("b", QuestionCheck.Review)] }, [summary], true) == "ShareQuestionsUnverified", "a set without a confirmed question is not shared");
        check(assessment.ForStudents().Questions.Select(x => x.Id).SequenceEqual(["a", "d", "e"]), "students get confirmed questions and the teacher's own");
        check(assessment.ForStudents().Activities is [{ Id: "y" }], "an activity that repeats a doubted line is not sent");
        check(assessment.Confirmed().Questions.Select(x => x.Id).SequenceEqual(["a", "c", "d", "e"]), "the teacher's documents leave out only what waits for review");
        var page = Page(assessment, ("Concepts", concepts.Body));
        string Slides(bool students) => string.Join("\n", StudentDeckBuilder.Build(page, "Physics", "10", forStudents: students).Slides.Select(x => System.Text.Json.JsonSerializer.Serialize(x)));
        check(!Slides(false).Contains("quantity b") && Slides(false).Contains("quantity c") && !Slides(true).Contains("quantity c") && Slides(true).Contains("quantity a"), "the slides follow the same rule");
        check(Slides(false).Contains("wait for your review") && !Slides(true).Contains("wait for your review"), "only the teacher's notes name the open points");
        var worksheet = LessonWorksheetAssignmentDraft.FromAiDraft(page.Draft)!.Instructions;
        check(worksheet.Contains("quantity a") && !worksheet.Contains("quantity b") && !worksheet.Contains("quantity c") && !worksheet.Contains("SECRET") && !worksheet.Contains(Doubted), "an assignment gets only what students may see");
        check(TeacherStudioService.ReviewItems(page).Select(x => x.Reason).SequenceEqual(["Statement", "OlderQuestion", "OlderQuestion"]) || TeacherStudioService.ReviewItems(page).Count == 3, "the teacher sees every open item");
    }

    private static void OlderLessons(Action<bool, string> check)
    {
        // Written by the version before this one: no check of a question and no list of points.
        const string json = """{"questions":[{"id":"q1","type":"mcq","prompt":"What is quantity one?","options":["a","b"],"answer":"2","explanation":null,"source":"Book","objective":1}],"activities":[{"id":"x","title":"Cart","minutes":5,"steps":"Pull a cart."}],"plan":null}""";
        var old = TeacherAssessment.Read(json);
        check(old is { Verification: null, Questions: [{ Check: null, Answer: "2", Objective: 1 }], Activities.Count: 1 } && old.Valid(), "an older lesson is read unchanged");
        check(old.Usable.Count == 1 && old.Confirmed().LessonSection(false, 4000).Contains("quantity one"), "its questions stay in the teacher's documents");
        check(old.ForStudents().Questions.Count == 0 && TeacherLessonSharing.Unverified(old, [new("Summary", "Summary", "Forces add up.")], true) == "ShareQuestionsUnverified", "its generated keys are looked at once before students get them");
        check(TeacherLessonSharing.Unverified(old, [new("Summary", "Summary", "Forces add up.")], false) is null, "its text is shared as before");
        check(LessonVerification.Add(null, [], [], false) is { Complete: false }, "one rewritten section does not make an older lesson verified");
    }
}
