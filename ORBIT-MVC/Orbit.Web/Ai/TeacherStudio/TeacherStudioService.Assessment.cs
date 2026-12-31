using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Contracts;
using Orbit.Ai.Lessons;
using Orbit.Ai.Rag;
using Orbit.Ai.Retrieval;
using Orbit.Web.Ai.Admin;
using Orbit.Ai.Security;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.TeacherStudio.General;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// Structured questions and learning activities for a draft, kept editable by the teacher.
/// Questions are written by the same source-grounded engine task as student practice questions (retrieval from the lesson's approved
/// sources, source authorization and citation checks), one question for one lesson objective. Every answer key is then calculated by ORBIT with
/// a rule of the source (<see cref="TeacherNumericKey"/>) or confirmed by one independent solve from the sources (<see cref="TeacherKeyCheck"/>).
/// A question whose key cannot be confirmed is not added, and only the objectives without a confirmed question are asked for again.
/// Learning activities are not newly generated: they are taken from the lesson's own, already verified activity text.
/// </summary>
public sealed partial class TeacherStudioService
{
    private const int AssessmentTokens = 900;

    [GeneratedRegex(@"\s*\[S\d+\]")] private static partial Regex CitationMarkers();
    [GeneratedRegex(@"^\s*(?:[-*•]|\d+[.)])\s*")] private static partial Regex ListPrefix();

    public static string WithoutMarkers(string text) => CitationMarkers().Replace(text, "").Trim();

    /// <summary>One question to write: the number of its objective (0 when the lesson has none) and its kind, "MC" or "SHORT".</summary>
    public sealed record QuestionSlot(int Objective, string Kind);

    /// <summary>
    /// The request for the teacher's questions, in the draft's language and the engine's own practice-question line format: exactly one line for each
    /// slot. <paramref name="avoid"/> holds questions that were refused before, so the model writes other ones. The engine refuses a request over
    /// 2000 characters, so long objectives are shortened until it fits.
    /// </summary>
    public static string QuestionRequest(string topic, string language, IReadOnlyList<string> objectives, IReadOnlyList<QuestionSlot> slots, IReadOnlyList<string>? avoid = null)
    {
        foreach (var length in new[] { 140, 100, 70, 40 })
        {
            var text = QuestionRequest(topic, language == "ar", objectives, slots, (avoid ?? []).TakeLast(length > 70 ? 4 : length > 40 ? 2 : 0).ToList(), length);
            if (text.Length <= 2000) return text;
        }
        return QuestionRequest(topic, language == "ar", [], slots.Take(2).Select(x => x with { Objective = 0 }).ToList(), [], 40);
    }

    private static string QuestionRequest(string topic, bool arabic, IReadOnlyList<string> objectives, IReadOnlyList<QuestionSlot> slots, IReadOnlyList<string> avoid, int length)
    {
        string Short(string text) => text.Length <= length ? text : text[..(text.LastIndexOf(' ', length) is var space && space > 30 ? space : length)];
        string Slot(QuestionSlot x, int i) => $"{i + 1}. {x.Kind}" + (x.Objective >= 1 && x.Objective <= objectives.Count
            ? (arabic ? $" للهدف ({x.Objective}): " : $" for objective ({x.Objective}): ") + Short(objectives[x.Objective - 1]) + Needs(objectives[x.Objective - 1], arabic) : "");
        var list = string.Join('\n', slots.Select(Slot));
        var refused = avoid.Count == 0 ? "" : (arabic ? "لم تُعتمد الأسئلة الآتية، فاكتب أسئلة مختلفة عنها يكون جوابها أوضح في المصدر: " : "These questions were not accepted. Write different ones whose answer the source states more clearly: ") +
            string.Join(" / ", avoid.Select(Short)) + "\n";
        return arabic
            ? $"أنشئ أسئلة تقويم تكويني لدرس: {topic}\n\nاكتب {slots.Count} من الأسطر فقط وبالعربية، سطرًا لكل بند وبالترتيب نفسه، ولا شيء غيرها. افصل بين الحقول بالرمز |.\n{list}\n" +
              "ابدأ نص كل سؤال برقم هدفه بين قوسين، مثل (1)، واجعله يقيس ما يذكره ذلك الهدف نفسه. لكل سؤال جواب صحيح واحد لا خلاف عليه، يذكره المصدر أو ينتج مباشرة من قاعدة أو علاقة مطبوعة في المصدر. " +
              "في السؤال الحسابي اكتب كل قيمة مع وحدتها، واكتب الجواب عددًا مع وحدته فقط. لا تكتب «فقط» أو «دائمًا» في سؤال أو خيار إلا إذا قالها المصدر.\n" + refused +
              "مثال للشكل فقط، لموضوع مختلف:\n" +
              "MC|(1) ما وحدة قياس الكتلة في النظام الدولي؟|الكيلوغرام|المتر|الثانية|1|فكر في الوحدة التي تُقاس بها كمية المادة|يخلط بعض الطلبة بين الكتلة والطول [S1]\n" +
              "SHORT|(2) ما رمز وحدة قياس القوة؟|N|ابحث عن الحرف الذي يُكتب بعد قيمة القوة|يظن بعض الطلبة أن الرمز هو J [S1]\n" +
              "في سطر MC: السؤال ثم ثلاثة خيارات مختلفة في المعنى ثم رقم الخيار الصحيح (1 أو 2 أو 3) ثم تلميح لا يذكر الجواب ثم فهم خاطئ شائع. " +
              "في سطر SHORT: السؤال ثم الجواب المتوقع بكلمات المصدر (كلمات قليلة) ثم تلميح ثم فهم خاطئ شائع. في نهاية كل سطر ضع رمز المصدر مثل [S1]."
            : $"Create formative assessment questions for the lesson: {topic}\n\nWrite only {slots.Count} lines, one for each item and in the same order, and nothing else. Separate the fields with the | symbol.\n{list}\n" +
              "Start the text of every question with the number of its objective in brackets, such as (1), and check what that objective itself says. Every question has one undisputed answer, stated by the source or following directly from a rule or relation printed in the source. " +
              "In a calculation give every value with its unit, and write the answer as a number with its unit only. Never write \"only\" or \"always\" in a question or choice unless the source says it.\n" + refused +
              "Layout only, for a different topic:\n" +
              "MC|(1) What is the SI unit of mass?|kilogram|metre|second|1|Think of the unit used for the amount of matter|Some students confuse mass with length [S1]\n" +
              "SHORT|(2) What is the symbol of the unit of force?|N|Look for the letter written after a force value|Some students think the symbol is J [S1]\n" +
              "In an MC line: the question, three choices with different meanings, the number of the correct choice (1, 2 or 3), a hint that does not give the answer, and a common misconception. " +
              "In a SHORT line: the question, the expected answer in the source's words (a few words), a hint, and a common misconception. End each line with a source marker such as [S1].";
    }

    /// <summary>What a question of this objective has to make the student do, in a few words. Nothing for an objective that only asks to know something.</summary>
    private static string Needs(string objective, bool arabic) => SkillRequirement.Of(objective).Skill switch
    {
        LearningSkill.Calculate => arabic ? " [مسألة حسابية بقيم جديدة، لا سؤال عن العلاقة]" : " [a calculation with new values, not a question about the relation]",
        LearningSkill.Apply => arabic ? " [حالة جديدة يُطبق عليها]" : " [a new case to apply it to]",
        LearningSkill.Analyze => arabic ? " [مقارنة أو علاقة، لا تعريف]" : " [a comparison or relationship, not a definition]",
        LearningSkill.Evaluate => arabic ? " [حكم مع دليله]" : " [a judgement and its evidence]",
        LearningSkill.Understand => arabic ? " [سبب أو كيفية]" : " [why or how]",
        _ => ""
    };

    /// <summary>The model's question lines (up to 6 MC/SHORT lines). Each is read on its own by the student practice parser's rules, so one bad line does not cost the others.</summary>
    /// <param name="discarded">Told about every line that gives no question: the line and why.</param>
    public static IReadOnlyList<LearningQuestion> ParseQuestions(string text, Action<string, string>? discarded = null)
    {
        var questions = new List<LearningQuestion>();
        var read = 0;
        foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            // Models often number the lines or write a space before the first separator.
            var match = QuestionLine().Match(line);
            if (!match.Success) { discarded?.Invoke(line, "malformed: not an MC or SHORT line"); continue; }
            if (++read > 6) { discarded?.Invoke(line, "more than 6 question lines"); continue; }
            var plain = match.Groups["kind"].Value + "|" + match.Groups["rest"].Value;
            if (LearningPracticeParser.Parse(plain, 1, bothKinds: false) is [var question]) questions.Add(question with { Number = questions.Count + 1 });
            else discarded?.Invoke(line, "malformed: " + LineProblem(plain));
        }
        return questions;
    }

    /// <summary>What is wrong with a question line that the parser refused, for the log.</summary>
    private static string LineProblem(string line)
    {
        if (!CitationMarkers().IsMatch(line)) return "no source marker";
        var parts = CitationMarkers().Replace(line, "").Trim().Split('|', StringSplitOptions.TrimEntries);
        if (parts[0] == "MC" ? parts.Length is < 6 or > 8 : parts.Length is < 3 or > 5) return $"{parts.Length} fields in {(parts[0] == "MC" ? "an MC" : "a SHORT")} line";
        if (parts[0] == "MC" && (!int.TryParse(parts[5], out var key) || key is < 1 or > 3)) return "the key is not 1, 2 or 3";
        if (parts[0] == "MC" && parts.Skip(2).Take(3).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 3) return "two equal choices";
        return "an empty or too long field";
    }

    [GeneratedRegex(@"^[\s>*\-•]*(?:\d{1,2}[.)]\s*)?\**(?<kind>MC|SHORT)\**\s*\|(?<rest>.+)$")] private static partial Regex QuestionLine();

    /// <summary>A verified practice question as a teacher question: the hint and the common misconception become the teacher's explanation.</summary>
    public static TeacherQuestion ToTeacherQuestion(LearningQuestion q, string source, bool arabic)
    {
        var notes = new List<string>();
        if (q.Hint.Length > 0) notes.Add((arabic ? "تلميح: " : "Hint: ") + q.Hint);
        if (q.Misconception.Length > 0) notes.Add((arabic ? "فهم خاطئ شائع: " : "Common misconception: ") + q.Misconception);
        var explanation = string.Join(" ", notes.Select((x, i) => i == notes.Count - 1 || ".!?؟".Contains(x.TrimEnd()[^1]) ? x : x.TrimEnd() + "."));
        var (options, key) = q.Kind == "MC" ? Mixed(q.Prompt, q.Options, q.CorrectAnswer) : ([], q.CorrectAnswer);
        return new TeacherQuestion(NewItemId(), q.Kind == "MC" ? "mcq" : "short", q.Prompt, options,
            key, explanation.Length == 0 ? null : explanation[..Math.Min(explanation.Length, TeacherAssessment.MaxExplanation)], source);
    }

    [GeneratedRegex(@"(?:مما\s+سبق|ما\s+ذكر|(?:كل|جميع)\s+(?:ال|ما)|\b(?:all|none|both|neither)\b|\b[A-C]\s+and\s+[A-C]\b)", RegexOptions.IgnoreCase)] private static partial Regex RefersToOptions();

    /// <summary>
    /// The options in another order. A model writes the right one first almost every time, and a student would soon see it. The new place comes from the
    /// question's own letters, so the same question always looks the same. Options that speak about the others stay where they are.
    /// </summary>
    internal static (List<string> Options, string Key) Mixed(string prompt, IReadOnlyList<string> options, string key)
    {
        if (options.Count < 2 || !int.TryParse(key, out var number) || number < 1 || number > options.Count || options.Any(x => RefersToOptions().IsMatch(x))) return (options.ToList(), key);
        var turn = (int)(prompt.Aggregate(17u, (sum, x) => unchecked(sum * 31 + x)) % (uint)options.Count);
        return (options.Select((_, i) => options[(i + turn) % options.Count]).ToList(), ((number - 1 - turn + options.Count) % options.Count + 1).ToString());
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
        if (PlanOf(page.Draft) is { } plan)
            return plan.Phases.Take(TeacherAssessment.MaxActivities).Select(x => new TeacherActivity(NewItemId(), x.Name, x.Minutes, WithoutMarkers(x.Students))).ToList();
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

    // At most three rounds, and never more than this many questions to the engine for one lesson, however many objectives it has.
    private const int QuestionRounds = 3, QuestionAnswers = 12, MinimumQuestions = 3;

    /// <summary>What the rounds of one generation share: the answers asked for so far, the refused questions, and how many questions were written.</summary>
    private sealed class QuestionRun
    {
        public int Round, Asked, Written;
        /// <summary>The texts of refused questions; the next request asks for other ones.</summary>
        public List<string> Refused { get; } = [];
        /// <summary>Refused questions with their choices and key. The same question with another key is a new one.</summary>
        public HashSet<string> Checked { get; } = [];
        /// <summary>Questions that only the teacher can decide. They are used when no round confirmed one for the same objective (see <see cref="KeepForReview"/>).</summary>
        public List<TeacherQuestion> Doubtful { get; } = [];
        /// <summary>Questions that came with a lesson of typed parts. The first round uses them instead of asking for new ones; their keys are confirmed like any other.</summary>
        public QuestionProposals? Proposals { get; set; }
    }

    /// <param name="Passages">What the model had read when it wrote them.</param>
    /// <param name="Formulas">Only for a lesson without a source, which has no passages: its own formulas, for ORBIT's calculation.</param>
    private sealed record QuestionProposals(IReadOnlyList<(int Objective, Orbit.Ai.Lessons.GeneratedQuestion Question)> Questions, IReadOnlyList<string> Passages, string Source, IReadOnlyList<GeneratedFormula>? Formulas = null);

    /// <summary>
    /// A proposal in the form of a question line: its objective is the number in brackets that every line starts with, and the key of a multiple choice
    /// question is the number of the right option (0, which no option has, when the reader's rule should ever change).
    /// </summary>
    private static LearningQuestion ToQuestion((int Objective, Orbit.Ai.Lessons.GeneratedQuestion Question) x, int number) =>
        new(number, x.Question.Kind, $"({x.Objective}) {x.Question.Prompt}", x.Question.Options.ToList(),
            x.Question.Kind == Orbit.Ai.Lessons.GeneratedQuestion.Choice ? (x.Question.Options.ToList().FindIndex(y => string.Equals(y.Trim(), x.Question.Answer.Trim(), StringComparison.OrdinalIgnoreCase)) + 1).ToString() : x.Question.Answer, x.Question.Hint, "");

    /// <summary>At most one doubtful question for each objective that is still open, for the teacher to correct, accept or delete. Returns how many were kept.</summary>
    private static int KeepForReview(QuestionRun run, IReadOnlyList<string> objectives, TeacherAssessment assessment, bool all = false)
    {
        var before = assessment.Questions.Count;
        var open = Planning.PreparationFromLesson.WithoutQuestion(objectives, assessment);
        // A question that would measure its objective is worth more to the teacher than one that would not.
        foreach (var question in run.Doubtful.OrderByDescending(x => x.Objective is { } at && at <= objectives.Count && x.Measures(objectives[at - 1])))
        {
            // A general lesson keeps every proposal: no other question can be generated for it.
            var needed = question.Objective is { } own ? open.Contains(own) : assessment.Usable.Count == 0;
            if ((!needed && !all) || assessment.Questions.Count >= TeacherAssessment.MaxQuestions || assessment.Questions.Any(x => x.Prompt == question.Prompt ||
                (!all && x.Check == QuestionCheck.Review && x.Objective == question.Objective))) continue;
            assessment.Questions.Add(question);
        }
        return assessment.Questions.Count - before;
    }

    /// <summary>
    /// The questions of the next round. First one for every objective without a question (and a third or second one for a lesson with few objectives);
    /// afterwards two different ones for each objective that is still open, because only the first that is confirmed is used.
    /// </summary>
    private static List<QuestionSlot> Slots(int objectives, IReadOnlyList<int> open, int round)
    {
        if (objectives == 0) return [new(0, "MC"), new(0, "SHORT"), new(0, "MC")];
        var wanted = open.Count > 0 ? open : Enumerable.Range(1, objectives).ToList();
        if (round > 1)
        {
            // The last round starts with the objectives that the one before it reached last.
            var next = (round % 2 == 0 ? wanted : wanted.Reverse()).Take(3).ToList();
            return [.. next.Select(x => new QuestionSlot(x, "MC")), .. next.Select(x => new QuestionSlot(x, "SHORT"))];
        }
        var slots = wanted.Take(5).Select((x, i) => new QuestionSlot(x, i % 2 == 0 ? "MC" : "SHORT")).ToList();
        for (var i = 0; objectives <= wanted.Count && slots.Count < MinimumQuestions; i++) slots.Add(new(wanted[i % wanted.Count], slots.Count % 2 == 0 ? "MC" : "SHORT"));
        return slots;
    }

    /// <summary>
    /// Writes one round of questions for the objectives that have none and confirms each key. Nothing is saved or charged here. Status: Ok, or why
    /// there is no set. A question is not checked at all when its objective is already covered, so no answer is paid for twice.
    /// </summary>
    private async Task<(string Status, List<TeacherQuestion> Confirmed)> WriteQuestionsAsync(AiPrincipal who, TeacherStudioPage page,
        IReadOnlyList<string> objectives, IReadOnlyList<TeacherQuestion> existing, QuestionRun run, CancellationToken ct)
    {
        run.Round++;
        var arabic = page.Draft.Language == "ar";
        var node = await db.Set<AiCurriculumNode>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == page.Draft.CurriculumNodeId, ct);
        var hint = await PageHintAsync(node, ct);
        var open = Planning.PreparationFromLesson.ToAskFor(objectives, existing.Where(x => x.Check != QuestionCheck.Review).ToList());
        // When every objective has its question the teacher asked for more, and each one written is checked.
        var extra = objectives.Count > 0 && open.Count == 0;
        var slots = Slots(objectives.Count, open, run.Round);
        var proposals = run.Proposals;
        run.Proposals = null;
        AiAnswer? written = null;
        // A general lesson has no textbook that questions could be written or confirmed from.
        if (proposals is null && GeneralLesson.Is(page.Draft)) return (GeneralQuestions, []);
        if (proposals is null)
        {
            run.Asked++;
            (var status, written) = await AskTaskAsync(who, page.Draft, EducationalTask.PracticeQuestions,
                QuestionRequest(page.Draft.Topic, page.Draft.Language, objectives, slots, run.Refused), page.Draft.Topic, hint, ct, count: slots.Count);
            if (written is null)
            {
                log.LogInformation("Teacher question round {Round}: no questions were written: {Status}", run.Round, status);
                return (status, []);
            }
        }
        var passages = proposals?.Passages ?? written!.Passages;
        // Why a question is not used. The reason is always logged; the text only at Debug level, like all generated text.
        void Discard(object? objective, string kind, string reason, string text)
        {
            log.LogInformation("Teacher question discarded round {Round} objective {Objective} ({Kind}): {Reason}", run.Round, objective ?? "none", kind, reason);
            log.LogDebug("Teacher question discarded text: {Text}", text);
        }
        var questions = proposals is not null ? proposals.Questions.Take(6).Select((x, i) => ToQuestion(x, i + 1)).ToList() : ParseQuestions(arabic ? LessonContentCheck.CorrectTerms(written!.Text, page.Draft.Topic) : written!.Text, (line, reason) => Discard("unknown", "line", reason, line));
        run.Written += questions.Count;
        var delivered = new List<int>();
        void LogMissing()
        {
            foreach (var asked in slots.GroupBy(x => x.Objective))
                if (delivered.Count(x => x == asked.Key || asked.Key == 0) is var given && given < asked.Count())
                    log.LogInformation("Teacher question missing round {Round} objective {Objective}: {Given} of {Asked} requested questions were readable", run.Round, asked.Key, given, asked.Count());
        }
        if (questions.Count == 0) { LogMissing(); return ("InvalidModelOutput", []); }
        var confirmed = new List<TeacherQuestion>();
        var source = proposals?.Source ?? written!.Citations.FirstOrDefault(c => c.Cited)?.SourceTitle ?? "";
        for (var i = 0; i < questions.Count; i++)
        {
            // The number of the objective is a note for ORBIT, not part of the question.
            var number = ObjectiveNumber().Match(questions[i].Prompt);
            var question = number.Success ? questions[i] with { Prompt = questions[i].Prompt[number.Length..].Trim() } : questions[i];
            if (proposals?.Formulas is null) question = RestrictiveWording.Clean(question, passages);
            var text = $"{question.Prompt} | {string.Join(" / ", question.Options)} | key {question.CorrectAnswer}";
            if (question.Prompt.Length < 2) { Discard("none", question.Kind, "malformed: no question text after the objective number", text); continue; }
            var named = number.Success ? (int)char.GetNumericValue(number.Groups["number"].Value[0]) : 0;
            var asked = slots.Any(x => x.Objective == named);
            // A number that was not asked for is often the number of the line. Then the words of the question decide, as they do without a number.
            var objective = asked && named >= 1 && named <= objectives.Count ? named
                : Planning.PreparationFromLesson.ObjectiveOf(objectives, page.Draft.Topic, question.Prompt + " " + string.Join(' ', question.Options) + " " + question.CorrectAnswer);
            // Without a source the words of a question are the only hint, so the objective the lesson names is kept.
            if (proposals?.Formulas is null && objective is { } claimed && Planning.PreparationFromLesson.BelongsTo(objectives, page.Draft.Topic, claimed, question, passages) is var better && better != claimed)
            {
                log.LogInformation("Teacher question reassigned round {Round}: written for {Named}, but its text only fits objective {Objective}", run.Round, claimed, better);
                objective = better;
            }
            if (objective is { } own) delivered.Add(own);
            if (number.Success && !asked && objectives.Count > 0)
            {
                if (objective is null) { Discard(named, question.Kind, "incorrectly assigned: this objective was not asked for and the text fits no objective", text); continue; }
                log.LogInformation("Teacher question reassigned round {Round}: written for {Named}, fits objective {Objective}", run.Round, named, objective);
            }
            var all = existing.Concat(confirmed).ToList();
            var usable = all.Where(x => x.Check != QuestionCheck.Review).ToList();
            var covered = objective is null ? objectives.Count > 0 : !extra && Planning.PreparationFromLesson.IsMeasured(objectives, objective.Value, usable);
            // What the question really makes the student do, whatever the model was asked for. One simpler question may support an objective; it never covers it.
            var shows = QuestionSkill.Of(question.Prompt, question.Kind == "MC" && int.TryParse(question.CorrectAnswer, out var right) ? question.Options.ElementAtOrDefault(right - 1) ?? "" : question.CorrectAnswer, passages);
            var needs = objective is { } aim ? SkillRequirement.Of(objectives[aim - 1]) : new(LearningSkill.Unknown);
            var reason = covered && usable.Count >= MinimumQuestions ? objective is null ? "incorrectly assigned: the text fits no objective of the lesson" : "its objective already has a confirmed question"
                : all.Any(x => x.Prompt == question.Prompt) ? "duplicate of a confirmed question"
                : run.Checked.Contains(text) ? "duplicate of a question that was refused before"
                : !needs.MetBy(shows) && usable.Any(x => x.Objective == objective) ? $"it shows {shows} and its objective needs {needs.Skill}, which already has a supporting question" : null;
            if (reason is not null && reason.StartsWith("it shows", StringComparison.Ordinal)) run.Refused.Add(question.Prompt);
            if (reason is not null) { Discard(objective, question.Kind, reason, text); continue; }

            var judged = AnswerValidators.Check(question, passages, arabic);
            if (proposals?.Formulas is { } relations && judged is { Result: NumericKeyResult.NotDecided, Doubt: null }) judged = new(GeneralKeyCalculator.Check(question, relations));
            var (verdict, evidence) = (judged.Result, judged.Evidence);
            var result = verdict switch { NumericKeyResult.Proven => TeacherKeyCheck.Confirmed, NumericKeyResult.Wrong => "wrong calculation", _ => "" };
            AiAnswer? solved = null;
            var doubt = judged.Doubt;
            // Nothing was compared with a source: a key is confirmed only when ORBIT calculated it, and the teacher decides about every other question.
            if (proposals?.Formulas is not null)
            {
                evidence = null;
                if (verdict == NumericKeyResult.NotDecided) doubt ??= GeneralLesson.QuestionReason;
            }
            if (doubt is not null) result = "not proven: " + doubt;
            else if (verdict == NumericKeyResult.NotDecided && RestrictiveWording.Unsupported(question, passages)) result = RestrictiveWording.UnsupportedKey;
            else if (verdict == NumericKeyResult.NotDecided)
            {
                if (run.Asked >= QuestionAnswers) { Discard(objective, question.Kind, $"not checked: the limit of {QuestionAnswers} engine requests is reached", text); continue; }
                run.Asked++;
                // The independent solve searches the lesson's passages with the lesson topic, exactly as the questions were written from
                // them (the question text alone often does not repeat the source's words). It must still choose or state the answer itself,
                // and a passage it read must contain that answer or the relation it was calculated with.
                (_, solved) = await AskTaskAsync(who, page.Draft, EducationalTask.AnswerQuestion, TeacherKeyCheck.Request(question, page.Draft.Language), page.Draft.Topic, hint, ct, keyCheck: true);
                (result, evidence, doubt) = TeacherKeyCheck.Check(question, solved);
                if (result == TeacherKeyCheck.Confirmed && RestrictiveWording.PromptUnsupported(question.Prompt, evidence)) result = RestrictiveWording.UnsupportedPrompt;
            }
            // The reason only, never the question or an answer. The texts are written at Debug level, which is off unless someone switches it on.
            log.LogInformation("Teacher question round {Round} objective {Objective} ({Kind}, {How}, shows {Shows}, needs {Needs}): {Result}", run.Round, objective, question.Kind,
                verdict == NumericKeyResult.NotDecided && judged.Doubt is null ? "independent answer" : "calculated by ORBIT", shows, needs.Skill, result);
            log.LogDebug("Teacher question text: {Prompt} | options {Options} | key {Key} | independent answer {Answer}", question.Prompt, string.Join(" / ", question.Options),
                question.CorrectAnswer, solved?.Text.ReplaceLineEndings(" "));
            if (result != TeacherKeyCheck.Confirmed)
            {
                run.Refused.Add(question.Prompt);
                run.Checked.Add(text);
                if (doubt is not null) run.Doubtful.Add(ToTeacherQuestion(question, source, arabic) with { Objective = objective, Check = QuestionCheck.Review, CheckReason = doubt, Shows = shows.ToString() });
                continue;
            }
            var ready = ToTeacherQuestion(question, source, arabic) with { Check = QuestionCheck.Confirmed };
            // The source sentence explains the answer without a new claim.
            if (evidence is { Length: > 15 and <= 300 })
            {
                var explanation = (arabic ? "التفسير من المصدر: " : "Explanation from the source: ") + HeadingBefore().Replace(evidence, "");
                if (explanation.Length + 1 + (ready.Explanation?.Length ?? 0) <= TeacherAssessment.MaxExplanation) explanation += " " + ready.Explanation;
                ready = ready with { Explanation = explanation.Trim() };
            }
            if (judged.Working is { } working && working.Length + 2 + (ready.Explanation?.Length ?? 0) <= TeacherAssessment.MaxExplanation) ready = ready with { Explanation = (ready.Explanation is { Length: > 0 } before ? before.TrimEnd('.', ' ') + ". " : "") + working };
            confirmed.Add(ready with { Objective = objective, Shows = shows.ToString() });
        }
        LogMissing();
        return ("Ok", confirmed);
    }

    /// <summary>Whether another round makes sense: an objective is open, and the bounds on rounds and answers allow it.</summary>
    private static bool Continues(QuestionRun run, IReadOnlyList<string> objectives, TeacherAssessment assessment) =>
        run.Round < QuestionRounds && run.Asked + 2 <= QuestionAnswers &&
        (assessment.Usable.Count == 0 || Planning.PreparationFromLesson.ToAskFor(objectives, assessment.Usable).Count > 0);

    /// <summary>Why no more questions are generated for a lesson without a textbook. The teacher adds them.</summary>
    private const string GeneralQuestions = "GeneralQuestions";

    // A closed quota or an unavailable provider fails again; a refused or unreadable set may succeed the next time.
    private static bool StopsQuestions(string status) => status is "QuotaClosed" or GeneralQuestions or nameof(AnswerStatus.ProviderUnavailable);

    // A stored passage has its headings in front of the next sentence ("Ohm's law Ohm's law states ..."). Only a clear one is taken off: words that come
    // again right after it, or a capital article in the middle.
    [GeneratedRegex(@"^(?:(.{3,60}?)\s+(?=(?:\S+\s+){0,2}\1(?!\p{L}))|\p{Lu}[\p{L}'’]*(?:\s[\p{L}'’]+){0,4}\s(?=(?:An?|The|If|When|Only|Most|Some)\s\p{Ll}))")] private static partial Regex HeadingBefore();
    [GeneratedRegex(@"^\s*[(\[]\s*(?<number>[1-9١-٩])\s*[)\]]\s*[.:\-–]?\s*")] private static partial Regex ObjectiveNumber();

    /// <summary>
    /// The questions of a new lesson, written right after it was saved. Each round is saved, so confirmed questions stay, and the next one asks only
    /// for the objectives that are still open. They belong to the lesson the teacher already paid for, so nothing more is charged. A failure never
    /// loses the lesson: the lesson then says what its assessment is missing (<see cref="AssessmentProblem"/>) and the teacher can generate again.
    /// </summary>
    private async Task AddLessonQuestionsAsync(AiPrincipal who, Guid id, CancellationToken ct, QuestionProposals? proposals = null)
    {
        try
        {
            await WriteLessonQuestionsAsync(who, id, ct, proposals);
            ct.ThrowIfCancellationRequested();   // the engine may report a cancellation as a status instead of an exception
            // Written, or tried as often as allowed: an interrupted job has nothing left to do here.
            if (await GetAsync(who, id, ct) is { } page && TeacherAssessment.Read(page.Draft.AssessmentJson) is { QuestionsPending: true } set)
            {
                set.QuestionsPending = false;
                await SaveAssessmentAsync(page, set, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !DatabaseErrors.IsCancellation(ex, ct))
        {
            log.LogError(ex, "The questions of a new lesson could not be written. The lesson is saved.");
        }
    }

    private async Task WriteLessonQuestionsAsync(AiPrincipal who, Guid id, CancellationToken ct, QuestionProposals? proposals)
    {
        var run = new QuestionRun { Proposals = proposals is { Questions.Count: > 0 } ? proposals : null };
        while (await GetAsync(who, id, ct) is { } page)
        {
            var objectives = Planning.PreparationFromLesson.Objectives(page.Sections);
            var assessment = TeacherAssessment.Read(page.Draft.AssessmentJson);
            if (!Continues(run, objectives, assessment)) break;
            var (status, confirmed) = await WriteQuestionsAsync(who, page, objectives, assessment.Questions, run, ct);
            if (AddNew(assessment, confirmed) && (await SaveAssessmentAsync(page, assessment, ct, writeSection: true)).Status != "Ok") return;
            log.LogInformation("Lesson questions round {Round}: {Status}, {Confirmed} confirmed, {Total} in all, objectives without a question {Open}, engine questions {Asked}", run.Round, status,
                confirmed.Count, assessment.Usable.Count, Planning.PreparationFromLesson.WithoutQuestion(objectives, assessment).Count, run.Asked);
            if (StopsQuestions(status)) break;
        }
        if (run.Doubtful.Count == 0 || await GetAsync(who, id, ct) is not { } last) return;
        var set = TeacherAssessment.Read(last.Draft.AssessmentJson);
        if (KeepForReview(run, Planning.PreparationFromLesson.Objectives(last.Sections), set, all: set.General) is > 0 and var kept && (await SaveAssessmentAsync(last, set, ct)).Status == "Ok")
            log.LogInformation("Lesson questions kept for the teacher's review: {Kept}", kept);
    }

    /// <summary>Adds the questions the draft does not have yet. False when there was none.</summary>
    private static bool AddNew(TeacherAssessment assessment, IReadOnlyList<TeacherQuestion> questions)
    {
        var added = questions.Where(x => assessment.Questions.All(old => old.Prompt != x.Prompt)).DistinctBy(x => x.Prompt)
            .Take(TeacherAssessment.MaxQuestions - assessment.Questions.Count).ToList();
        assessment.Questions.AddRange(added);
        return added.Count > 0;
    }

    /// <summary>Null when a planned lesson has a confirmed question for every objective; otherwise AssessmentMissing or AssessmentIncomplete.</summary>
    public static string? AssessmentProblem(TeacherStudioPage page)
    {
        if (page.Draft.Workflow != "Create" || TeacherAssessment.Read(page.Draft.AssessmentJson) is not { Plan: not null } assessment) return null;
        // The teacher chose to leave the questions out of this document, so nothing is missing.
        if (page.LeftOut.Contains(Content.LessonParts.Questions)) return null;
        if (assessment.Usable.Count == 0) return "AssessmentMissing";
        return Planning.PreparationFromLesson.WithoutQuestion(Planning.PreparationFromLesson.Objectives(page.Sections), assessment).Count > 0 ? "AssessmentIncomplete" : null;
    }

    /// <summary>
    /// Generates questions and adds them to the draft's set, first for the objectives without one. The questions the draft has are never changed.
    /// Unconfirmed questions are left out; the status is AssessmentPartial when an objective still has none. Charged once, only when questions were added.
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
        if (assessment.General) return new(GeneralQuestions);
        assessment.QuestionsPending = false;   // the teacher asks for questions now, so an interrupted job does not write them again
        if (assessment.Questions.Count + 2 > TeacherAssessment.MaxQuestions) return new("Limit");
        var objectives = Planning.PreparationFromLesson.Objectives(page.Sections);
        var run = new QuestionRun();
        var added = 0;
        string status;
        do
        {
            (status, var confirmed) = await WriteQuestionsAsync(who, page, objectives, assessment.Questions, run, ct);
            var before = assessment.Questions.Count;
            if (AddNew(assessment, confirmed)) added += assessment.Questions.Count - before;
        }
        while (!StopsQuestions(status) && (added == 0 || Planning.PreparationFromLesson.ToAskFor(objectives, assessment.Usable).Count > 0) && run.Round < QuestionRounds &&
               run.Asked + 2 <= QuestionAnswers && assessment.Questions.Count + 2 <= TeacherAssessment.MaxQuestions);
        log.LogInformation("Teacher questions generated: {Added} confirmed of {Written} written, rounds {Rounds}, engine questions {Asked}", added, run.Written, run.Round, run.Asked);
        var kept = KeepForReview(run, objectives, assessment);
        if (added == 0)
        {
            // Nothing was confirmed, so nothing is charged. A question the teacher can correct or accept is still kept.
            if (kept == 0) return new(status == "Ok" ? "AssessmentUnconfirmed" : status);
            return await SaveAssessmentAsync(page, assessment, ct) is { Status: not "Ok" } failed ? failed : new("AssessmentReview", id);
        }
        if (assessment.Activities.Count == 0) assessment.Activities.AddRange(ActivitiesFromLesson(page));
        var saved = await SaveAssessmentAsync(page, assessment, ct, writeSection: true);
        if (saved.Status != "Ok") return saved;
        // Charged only now: after a set was written, its keys confirmed, and it was saved.
        await confirmation.ConfirmSuccessfulUseAsync(who, EducationalTask.TeacherLessonPlan, CancellationToken.None);
        return new(Planning.PreparationFromLesson.WithoutQuestion(objectives, assessment).Count > 0 ? "AssessmentPartial" : "AssessmentOk", id);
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
        // What the teacher read and saved is the teacher's own decision.
        clean = clean with { Check = QuestionCheck.Teacher, CheckReason = null, Shows = null };
        if (index >= 0) assessment.Questions[index] = clean with { Source = assessment.Questions[index].Source, Objective = assessment.Questions[index].Objective };
        else if (assessment.Questions.Count >= TeacherAssessment.MaxQuestions) return new("Limit");
        else
        {
            // A question the teacher writes is linked to the objective whose words it shares, so it counts for the lesson's assessment too.
            var objectives = Planning.PreparationFromLesson.Objectives(page.Page.Sections);
            assessment.Questions.Add(clean with { Source = null, Objective = Planning.PreparationFromLesson.ObjectiveOf(objectives, page.Page.Draft.Topic,
                clean.Prompt + " " + string.Join(' ', clean.Options) + " " + clean.Answer) });
        }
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
        var saved = await SaveAssessmentAsync(page.Page, assessment, ct, change: Model.LessonChange.Teacher);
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
    private async Task<TeacherStudioResult> SaveAssessmentAsync(TeacherStudioPage page, TeacherAssessment assessment, CancellationToken ct,
        bool writeSection = false, Model.LessonChange change = Model.LessonChange.Other)
    {
        var arabic = page.Draft.Language == "ar";
        if (!assessment.Valid() || assessment.StudentWorksheet(arabic).Length > TeacherAssessment.MaxText ||
            assessment.AnswerKey(arabic).Length > TeacherAssessment.MaxText) return new("Limit");
        assessment.Lesson = null;   // written again below
        var json = assessment.Write();
        if (json.Length > MaxAssessmentJson) return new("Limit");
        if (assessment.Plan is not null) WriteAssessmentSection(page, assessment, arabic, writeSection);
        page.Draft.AssessmentJson = assessment is { IsEmpty: true, Plan: null, Verification: null, General: false, Edited: false, Hidden: null, Approval: null } ? null : json;
        page.Draft.UpdatedAt = DateTimeOffset.UtcNow;
        RecordLesson(page.Draft, page.Lesson, change);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return new("Busy"); }
        return new("Ok", page.Draft.Id);
    }

    /// <summary>
    /// Keeps the lesson's Assessment section equal to its confirmed questions, so the lesson, the preparation and the slides show the same ones.
    /// Generated questions replace the section (<paramref name="always"/>); otherwise a section the teacher wrote is left as it is.
    /// </summary>
    private static void WriteAssessmentSection(TeacherStudioPage page, TeacherAssessment assessment, bool arabic, bool always)
    {
        const int max = TeacherStudioParser.MaxNumberedSectionLength;
        var sections = page.Sections.ToList();
        var at = sections.FindIndex(x => x.Key == "Assessment");
        var before = TeacherAssessment.Read(page.Draft.AssessmentJson).Confirmed().LessonSection(arabic, max);
        if (before.Length == 0) before = Planning.LessonTeachingText.NoQuestions(arabic);
        if (!always && (at < 0 || sections[at].Body.Replace("\r", "").Trim() != before)) return;
        var body = assessment.Confirmed().LessonSection(arabic, max);
        if (body.Length == 0) body = Planning.LessonTeachingText.NoQuestions(arabic);
        if (at >= 0) sections[at] = sections[at] with { Body = body };
        else sections.Insert(sections.FindIndex(x => x.Key == "Summary") is >= 0 and var summary ? summary : sections.Count,
            new TeacherStudioSection("Assessment", arabic ? "التقويم" : "Formative assessment", body));
        page.Draft.SectionsJson = System.Text.Json.JsonSerializer.Serialize(sections, Json);
    }

    /// <summary>One engine call for a teacher draft with a given task (quota per call, usage recorded, not charged here).</summary>
    private async Task<(string Status, AiAnswer? Answer)> AskTaskAsync(AiPrincipal who, TeacherAiDraft draft, EducationalTask task, string input,
        string retrievalQuery, PageHint hint, CancellationToken ct, bool keyCheck = false, int count = 4)
    {
        // Questions and their checks use the same kind of source as the lesson.
        var (plan, fromSchool, problem) = await materials.ForLessonAsync(who, draft.SubjectCode, draft.GradeCode,
            UsedSources(System.Text.Json.JsonSerializer.Deserialize<List<TeacherStudioSource>>(draft.SourcesJson, Json) ?? []), ct);
        if (problem is not null) return (problem, null);
        if (!await quota.TryConsumeAsync(who, task, ct)) return ("QuotaClosed", null);
        var sendable = fromSchool ? null : await general.SendableSourcesAsync(task, ct);
        var request = new AiRequest(who, task, input,
            Subject: draft.SubjectCode, GradeLevel: draft.GradeCode, SourceIds: sendable, ResponseLanguage: draft.Language, Count: count,
            CurriculumEditionId: draft.CurriculumEditionId.ToString(), RetrievalQuery: retrievalQuery, Pages: hint,
            MaxOutputTokens: AssessmentTokens, DropUnreadableLines: true, KeyCheckedByCaller: keyCheck);
        var answer = await engine.AskAsync(fromSchool ? plan.FromSchool(request) : request, ct);
        if (plan.Any) answer = Materials.SchoolMaterialSources.Labelled(answer, fromSchool, draft.Language == "ar");
        try
        {
            await usage.RecordAsync(new AiUsageEntry(who.UserId, who.SchoolId, who.Role, task, answer.Status, answer.Model, answer.Elapsed,
                answer.Citations.Count, DateTimeOffset.UtcNow), ct);
        }
        catch (Exception ex) { log.LogWarning(ex, "Teacher AI usage could not be recorded."); }
        if (answer.Status != AnswerStatus.Grounded) return (Refusal(answer, sendable), null);
        // A short answer to a key check may have no marker: the check itself looks for the source sentence that states it.
        if (!keyCheck && !answer.Citations.Any(c => c.Cited)) return ("NoSources", null);
        return ("Ok", answer);
    }
}
