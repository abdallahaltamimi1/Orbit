using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Retrieval;
using Orbit.Web.Ai.Admin;
using Orbit.Ai.Security;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// Structured questions and learning activities for a draft, kept editable by the teacher.
/// Questions are written by the same source-grounded engine task as student practice questions (retrieval from the lesson's approved
/// sources, source authorization and citation checks), and every answer key must then pass the existing <see cref="PracticeKeyVerifier"/>:
/// the deterministic calculation check and one independent solve from the sources. A question whose key cannot be confirmed is not added.
/// Learning activities are not newly generated: they are taken from the lesson's own, already verified activity text.
/// </summary>
public sealed partial class TeacherStudioService
{
    private const int AssessmentTokens = 900;

    [GeneratedRegex(@"\s*\[S\d+\]")] private static partial Regex CitationMarkers();
    [GeneratedRegex(@"^\s*(?:[-*•]|\d+[.)])\s*")] private static partial Regex ListPrefix();

    public static string WithoutMarkers(string text) => CitationMarkers().Replace(text, "").Trim();

    /// <summary>The request for the teacher's question set, in the draft's language, in the engine's own practice-question line format.</summary>
    public static string QuestionRequest(string topic, string language) => language == "ar"
        ? "أنشئ أسئلة تقويم تكويني لدرس: " + topic + "\n\n" +
          "اكتب أربعة أسطر فقط ولا شيء غيرها، وبالعربية: سطران لأسئلة اختيار من متعدد يبدأ كل منهما بـ MC، وسطران لأسئلة إجابة قصيرة يبدأ كل منهما بـ SHORT. افصل بين الحقول بالرمز | .\n" +
          "استخدم أسئلة مفاهيمية أو تعريفات يكون نص جوابها موجودًا في المصدر. لا تنشئ مسائل حسابية.\n" +
          "هذا مثال للشكل فقط، لموضوع مختلف، فلا تنسخ محتواه:\n" +
          "MC|ما وحدة قياس الكتلة في النظام الدولي؟|الكيلوغرام|المتر|الثانية|1|فكر في الوحدة التي تُقاس بها كمية المادة في الجسم|يخلط بعض الطلبة بين الكتلة والطول [S1]\n" +
          "SHORT|ما رمز وحدة قياس القوة؟|N|ابحث عن الحرف الذي يُكتب بعد قيمة القوة|يظن بعض الطلبة أن الرمز هو J [S1]\n" +
          "في سطر MC: السؤال ثم ثلاثة خيارات مختلفة ثم رقم الخيار الصحيح (1 أو 2 أو 3) ثم تلميح لا يذكر الجواب ثم فهم خاطئ شائع. " +
          "في سطر SHORT: السؤال ثم الجواب المتوقع (كلمات قليلة) ثم تلميح ثم فهم خاطئ شائع. في نهاية كل سطر ضع رمز المصدر مثل [S1]."
        : "Create formative assessment questions for the lesson: " + topic + "\n\n" +
          "Write exactly four lines and nothing else: two multiple-choice lines starting with MC and two short-answer lines starting with SHORT. Separate the fields with the | symbol.\n" +
          "Use conceptual or definition questions whose answer text appears in the source. Do not create calculation problems.\n" +
          "This example shows the layout only, for a different topic, so do not copy its content:\n" +
          "MC|What is the SI unit of mass?|kilogram|metre|second|1|Think of the unit used for the amount of matter in an object|Some students confuse mass with length [S1]\n" +
          "SHORT|What is the symbol of the unit of force?|N|Look for the letter written after a force value|Some students think the symbol is J [S1]\n" +
          "In an MC line: the question, three different choices, the number of the correct choice (1, 2 or 3), a hint that does not give the answer, and a common misconception. " +
          "In a SHORT line: the question, the expected answer (a few words), a hint, and a common misconception. End each line with a source marker such as [S1].";

    /// <summary>The model's question lines (2 to 6 MC/SHORT lines, at least one of each), read by the student practice parser's own rules.</summary>
    public static IReadOnlyList<LearningQuestion> ParseQuestions(string text)
    {
        var count = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Count(line => line.StartsWith("MC|", StringComparison.Ordinal) || line.StartsWith("SHORT|", StringComparison.Ordinal));
        return count is >= 2 and <= 6 ? LearningPracticeParser.Parse(text, count) : [];
    }

    /// <summary>A verified practice question as a teacher question: the hint and the common misconception become the teacher's explanation.</summary>
    public static TeacherQuestion ToTeacherQuestion(LearningQuestion q, string source, bool arabic)
    {
        var notes = new List<string>();
        if (q.Hint.Length > 0) notes.Add((arabic ? "تلميح: " : "Hint: ") + q.Hint);
        if (q.Misconception.Length > 0) notes.Add((arabic ? "فهم خاطئ شائع: " : "Common misconception: ") + q.Misconception);
        var explanation = string.Join(" ", notes);
        return new TeacherQuestion(NewItemId(), q.Kind == "MC" ? "mcq" : "short", q.Prompt, q.Kind == "MC" ? q.Options.ToList() : [],
            q.CorrectAnswer, explanation.Length == 0 ? null : explanation[..Math.Min(explanation.Length, TeacherAssessment.MaxExplanation)], source);
    }

    private static string ShortTitle(string line)
    {
        if (line.Length <= 60) return line;
        var space = line.LastIndexOf(' ', 60);
        return (space > 20 ? line[..space] : line[..60]).TrimEnd(',', '،') + "…";
    }

    public static string NewItemId() => Guid.NewGuid().ToString("N")[..12];

    /// <summary>
    /// The lesson's own activities as editable learning activities, without any new AI call: a created lesson's Activities section (one
    /// activity per list line), or a preparation's four learner actions with their stage minutes. Citation markers are removed (students
    /// receive these without the source list).
    /// </summary>
    public static List<TeacherActivity> ActivitiesFromLesson(TeacherStudioPage page)
    {
        var arabic = page.Draft.Language == "ar";
        var result = new List<TeacherActivity>();
        if (page.Draft.Workflow == "Create")
        {
            var body = page.Sections.FirstOrDefault(x => x.Key == "Activities")?.Body ?? "";
            var lines = body.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(line => WithoutMarkers(ListPrefix().Replace(line, ""))).Where(line => line.Length >= 8).Take(TeacherAssessment.MaxActivities).ToList();
            foreach (var line in lines)
            {
                var cut = line.IndexOfAny([':', '،', '.']);
                // A short lead-in ("Group work: ...") is the title; otherwise the first words, cut at a word boundary, never mid-word.
                var title = cut is > 3 and < 80 ? line[..cut] : ShortTitle(line);
                result.Add(new TeacherActivity(NewItemId(), title.Trim(), Math.Max(5, page.Draft.DurationMinutes / Math.Max(2, lines.Count + 1)),
                    line[..Math.Min(line.Length, TeacherAssessment.MaxSteps)]));
            }
            return result;
        }
        string[][] stages = arabic
            ? [["EngagementLearner", "EngagementDuration", "التهيئة والاندماج"], ["ExplanationLearner", "ExplanationDuration", "الشرح والتفصيل"],
               ["ElaborationLearner", "ElaborationDuration", "التوسع ودعم التميز"], ["ClosingLearner", "ClosingDuration", "تأكيد التعلم"]]
            : [["EngagementLearner", "EngagementDuration", "Engagement"], ["ExplanationLearner", "ExplanationDuration", "Explanation"],
               ["ElaborationLearner", "ElaborationDuration", "Elaboration"], ["ClosingLearner", "ClosingDuration", "Closing"]];
        foreach (var stage in stages)
        {
            var steps = WithoutMarkers(page.Sections.FirstOrDefault(x => x.Key == stage[0])?.Body ?? "");
            if (steps.Length < 8) continue;
            var minutes = int.TryParse(page.Sections.FirstOrDefault(x => x.Key == stage[1])?.Body, out var m) && m is >= 1 and <= 240 ? m : 10;
            result.Add(new TeacherActivity(NewItemId(), stage[2], minutes, steps[..Math.Min(steps.Length, TeacherAssessment.MaxSteps)]));
        }
        return result;
    }

    /// <summary>
    /// Generates questions and adds them to the draft's set. Up to two attempts for a readable set; then each question's key is confirmed
    /// independently, and unconfirmed questions are left out (status AssessmentPartial says so). Charged once, only when questions were added.
    /// When the draft has no activities yet, the lesson's own activities are added too.
    /// </summary>
    public async Task<TeacherStudioResult> GenerateAssessmentAsync(AiPrincipal who, Guid id, string version, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (page.Draft.ArchivedAt is not null) return new("Archived");
        if (!page.SourcesReadable) return new("SourcesChanged");
        if (Convert.ToHexString(page.Draft.Version) != version) return new("Busy");
        var assessment = TeacherAssessment.Read(page.Draft.AssessmentJson);
        if (assessment.Questions.Count + 2 > TeacherAssessment.MaxQuestions) return new("Limit");
        var arabic = page.Draft.Language == "ar";
        var node = await db.Set<AiCurriculumNode>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == page.Draft.CurriculumNodeId, ct);
        var hint = await PageHintAsync(node, ct);
        IReadOnlyList<LearningQuestion> questions = [];
        AiAnswer? written = null;
        for (var attempt = 1; attempt <= MaxAttempts && questions.Count == 0; attempt++)
        {
            var (status, answer) = await AskTaskAsync(who, page.Draft, EducationalTask.PracticeQuestions, QuestionRequest(page.Draft.Topic, page.Draft.Language),
                page.Draft.Topic, hint, ct);
            if (answer is null) return new(status);
            questions = ParseQuestions(answer.Text);
            if (questions.Count == 0) log.LogInformation("Teacher question set unreadable on attempt {Attempt}", attempt);
            // The same deterministic calculation check as student practice: a set with a provably wrong key is not used at all.
            if (questions.Any(q => PracticeKeyVerifier.VerifyCalculation(q) is false)) { questions = []; continue; }
            written = answer;
        }
        if (questions.Count == 0 || written is null) return new("InvalidModelOutput");
        var confirmed = new List<TeacherQuestion>();
        foreach (var question in questions)
        {
            if (PracticeKeyVerifier.VerifyCalculation(question) is not true)
            {
                // The independent solve searches the lesson's passages with the lesson topic, exactly as the questions were written from
                // them (the question text alone often does not repeat the source's words). It must still choose or state the answer itself,
                // and the passage it cites must contain that answer.
                var search = page.Draft.Topic;
                var (_, solved) = await AskTaskAsync(who, page.Draft, EducationalTask.AnswerQuestion,
                    PracticeKeyVerifier.VerificationRequest(question, page.Draft.Language), search, hint, ct);
                if (solved is null || !PracticeKeyVerifier.VerifySingle(question, solved)) continue;
            }
            var source = written.Citations.FirstOrDefault(c => c.Cited)?.SourceTitle ?? "";
            confirmed.Add(ToTeacherQuestion(question, source, arabic));
        }
        if (confirmed.Count == 0) return new("AssessmentUnconfirmed");
        assessment.Questions.AddRange(confirmed.Take(TeacherAssessment.MaxQuestions - assessment.Questions.Count));
        if (assessment.Activities.Count == 0) assessment.Activities.AddRange(ActivitiesFromLesson(page));
        var saved = await SaveAssessmentAsync(page, assessment, ct);
        if (saved.Status != "Ok") return saved;
        // Charged only now: after a set was written, its keys confirmed, and it was saved.
        await confirmation.ConfirmSuccessfulUseAsync(who, EducationalTask.TeacherLessonPlan, ct);
        return new(confirmed.Count < questions.Count ? "AssessmentPartial" : "AssessmentOk", id);
    }

    /// <summary>Adds the lesson's own activities (no AI call) when the teacher asks for them again, e.g. after editing the lesson.</summary>
    public async Task<TeacherStudioResult> ImportActivitiesAsync(AiPrincipal who, Guid id, string version, CancellationToken ct)
    {
        var page = await EditableAsync(who, id, version, ct);
        if (page.Page is null) return page.Result;
        var assessment = TeacherAssessment.Read(page.Page.Draft.AssessmentJson);
        var found = ActivitiesFromLesson(page.Page);
        if (found.Count == 0) return new("NoActivities");
        assessment.Activities.AddRange(found.Take(TeacherAssessment.MaxActivities - assessment.Activities.Count));
        var saved = await SaveAssessmentAsync(page.Page, assessment, ct);
        return saved.Status == "Ok" ? new("AssessmentSaved", id) : saved;
    }

    /// <summary>Adds a new question (empty Id) or replaces the teacher's question with the same Id.</summary>
    public async Task<TeacherStudioResult> SaveQuestionAsync(AiPrincipal who, Guid id, string version, TeacherQuestion question, CancellationToken ct)
    {
        var page = await EditableAsync(who, id, version, ct);
        if (page.Page is null) return page.Result;
        var assessment = TeacherAssessment.Read(page.Page.Draft.AssessmentJson);
        var clean = question with
        {
            Id = string.IsNullOrWhiteSpace(question.Id) ? NewItemId() : question.Id.Trim(),
            Prompt = question.Prompt.Trim(), Answer = question.Answer.Trim(), Explanation = string.IsNullOrWhiteSpace(question.Explanation) ? null : question.Explanation.Trim(),
            Options = question.Type == "mcq" ? question.Options.Select(o => o.Trim()).Where(o => o.Length > 0).ToList() : []
        };
        if (!TeacherAssessment.Valid(clean)) return new("QuestionInvalid");
        var index = assessment.Questions.FindIndex(q => q.Id == clean.Id);
        if (index >= 0) assessment.Questions[index] = clean with { Source = assessment.Questions[index].Source };
        else if (assessment.Questions.Count >= TeacherAssessment.MaxQuestions) return new("Limit");
        else assessment.Questions.Add(clean with { Source = null });
        var saved = await SaveAssessmentAsync(page.Page, assessment, ct);
        return saved.Status == "Ok" ? new("AssessmentSaved", id) : saved;
    }

    public async Task<TeacherStudioResult> SaveActivityAsync(AiPrincipal who, Guid id, string version, TeacherActivity activity, CancellationToken ct)
    {
        var page = await EditableAsync(who, id, version, ct);
        if (page.Page is null) return page.Result;
        var assessment = TeacherAssessment.Read(page.Page.Draft.AssessmentJson);
        var clean = activity with { Id = string.IsNullOrWhiteSpace(activity.Id) ? NewItemId() : activity.Id.Trim(), Title = activity.Title.Trim(), Steps = activity.Steps.Trim() };
        if (!TeacherAssessment.Valid(clean)) return new("ActivityInvalid");
        var index = assessment.Activities.FindIndex(a => a.Id == clean.Id);
        if (index >= 0) assessment.Activities[index] = clean;
        else if (assessment.Activities.Count >= TeacherAssessment.MaxActivities) return new("Limit");
        else assessment.Activities.Add(clean);
        var saved = await SaveAssessmentAsync(page.Page, assessment, ct);
        return saved.Status == "Ok" ? new("AssessmentSaved", id) : saved;
    }

    /// <summary>Removes one question or activity by its Id.</summary>
    public async Task<TeacherStudioResult> DeleteAssessmentItemAsync(AiPrincipal who, Guid id, string version, string itemId, CancellationToken ct)
    {
        var page = await EditableAsync(who, id, version, ct);
        if (page.Page is null) return page.Result;
        var assessment = TeacherAssessment.Read(page.Page.Draft.AssessmentJson);
        var removed = assessment.Questions.RemoveAll(q => q.Id == itemId) + assessment.Activities.RemoveAll(a => a.Id == itemId);
        if (removed == 0) return new("NotFound");
        var saved = await SaveAssessmentAsync(page.Page, assessment, ct);
        return saved.Status == "Ok" ? new("AssessmentSaved", id) : saved;
    }

    private async Task<(TeacherStudioPage? Page, TeacherStudioResult Result)> EditableAsync(AiPrincipal who, Guid id, string version, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return (null, new("NotFound"));
        if (page.Draft.ArchivedAt is not null) return (null, new("Archived"));
        if (Convert.ToHexString(page.Draft.Version) != version) return (null, new("Busy"));
        return (page, new("Ok"));
    }

    /// <summary>Stores the set after checking it whole, including that the student worksheet and the answer key each fit a lesson plan / assignment field.</summary>
    private async Task<TeacherStudioResult> SaveAssessmentAsync(TeacherStudioPage page, TeacherAssessment assessment, CancellationToken ct)
    {
        var arabic = page.Draft.Language == "ar";
        if (!assessment.Valid() || assessment.StudentWorksheet(arabic).Length > TeacherAssessment.MaxText ||
            assessment.AnswerKey(arabic).Length > TeacherAssessment.MaxText) return new("Limit");
        var json = assessment.Write();
        if (json.Length > 60000) return new("Limit");
        page.Draft.AssessmentJson = assessment.IsEmpty ? null : json;
        page.Draft.UpdatedAt = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return new("Busy"); }
        return new("Ok", page.Draft.Id);
    }

    /// <summary>One engine call for a teacher draft with a given task (quota per call, usage recorded, not charged here).</summary>
    private async Task<(string Status, AiAnswer? Answer)> AskTaskAsync(AiPrincipal who, TeacherAiDraft draft, EducationalTask task, string input,
        string retrievalQuery, PageHint hint, CancellationToken ct)
    {
        if (!await quota.TryConsumeAsync(who, task, ct)) return ("QuotaClosed", null);
        var answer = await engine.AskAsync(new AiRequest(who, task, input,
            Subject: draft.SubjectCode, GradeLevel: draft.GradeCode, ResponseLanguage: draft.Language, Count: 4,
            CurriculumEditionId: draft.CurriculumEditionId.ToString(), RetrievalQuery: retrievalQuery, Pages: hint,
            MaxOutputTokens: AssessmentTokens), ct);
        try
        {
            await usage.RecordAsync(new AiUsageEntry(who.UserId, who.SchoolId, who.Role, task, answer.Status, answer.Model, answer.Elapsed,
                answer.Citations.Count, DateTimeOffset.UtcNow), ct);
        }
        catch (Exception ex) { log.LogWarning(ex, "Teacher AI usage could not be recorded."); }
        if (answer.Status != AnswerStatus.Grounded) return (answer.Status.ToString(), null);
        if (!answer.Citations.Any(c => c.Cited)) return ("NoSources", null);
        return ("Ok", answer);
    }
}
