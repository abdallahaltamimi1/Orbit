namespace Orbit.Web.Ai.StudentLearning.Tutor;

/// <summary>Everything the tutor decides without a model: levels, the estimate of understanding, allowed actions and the view.</summary>
public static class TutorProgress
{
    public static readonly string[] Actions = ["Continue", "Practice", "Answer", "Hint", "ExplainDifferently", "AnotherExample", "Ask", "Focus", "Finish"];

    /// <summary>
    /// The estimate for one concept: the share of correct answers among the latest ones. A newer answer and a harder question weigh more,
    /// a partly correct answer counts half, and a correct answer after a hint counts <see cref="TutorOptions.HintCredit"/>.
    /// </summary>
    public static TutorMastery Estimate(IEnumerable<TutorAnswerRecord> answers, string concept, TutorOptions options)
    {
        var all = answers.Where(a => a.Concept == concept && a.Counted).ToList();
        var correct = all.Count(a => a.Result == "Correct");
        var latest = all.TakeLast(options.AnswerWindow).ToList();
        if (latest.Count < options.MinAnswers) return new("NotEnoughEvidence", null, all.Count, correct, false);
        double sum = 0, weights = 0;
        for (var i = 0; i < latest.Count; i++)
        {
            var weight = (0.6 + 0.4 * (i + 1) / latest.Count) * (1 + 0.25 * (latest[i].Level - 1));
            var value = latest[i].Result switch { "Correct" => 1.0, "Partly" => 0.5, _ => 0 } * (latest[i].Hinted ? options.HintCredit : 1);
            sum += weight * value;
            weights += weight;
        }
        var share = sum / weights;
        // Understanding is shown by the last two answers: both correct without a hint, one of them above the first level.
        var last = latest.TakeLast(2).ToList();
        var understood = share >= 0.65 && last.All(a => a is { Result: "Correct", Hinted: false }) && last.Any(a => a.Level >= 2);
        return new(share >= 0.85 ? "Strong" : share >= 0.65 ? "Good" : "Developing", (int)Math.Round(share * 100), all.Count, correct, understood);
    }

    public static TutorQuestion? Open(TutorState state) => state.Questions.LastOrDefault(q => !q.Closed);
    public static TutorConcept Current(TutorState state) => state.Concepts.First(c => c.Key == state.Current);

    /// <summary>The wrong idea of this concept that still has to be corrected, or null.</summary>
    public static TutorMisconception? Misconception(TutorConcept concept) => concept.Misconceptions.LastOrDefault(m => !m.Corrected);

    /// <summary>
    /// An idea that is not corrected yet comes before a new concept. After several wrong answers in a row the student may leave it: it stays
    /// recorded, and nobody is held at one question.
    /// </summary>
    public static bool MustReassess(TutorState state, TutorOptions options) =>
        state.WrongInRow < options.WrongBeforeLeaving && state.Concepts.FirstOrDefault(c => c.Key == state.Current) is { } concept && Misconception(concept) is not null;

    public static string Phase(TutorState state) => state.Completed ? "Completed" : Open(state) is not null ? "WaitingForAnswer"
        : state.Steps.LastOrDefault()?.Kind == "Feedback" ? "Feedback" : "Teaching";

    public static List<string> Allowed(TutorState state, TutorOptions options)
    {
        var allowed = new List<string>();
        var open = state.Completed ? null : Open(state);
        if (open is null) allowed.Add("Continue");
        else
        {
            allowed.Add("Answer");
            if (!open.Hinted && open.Scored) allowed.Add("Hint");
        }
        if (!state.Completed && state.Steps.Any(s => s.Concept == state.Current && s.Kind is "Explain" or "Reteach")) allowed.AddRange(["ExplainDifferently", "AnotherExample"]);
        if (!state.Completed) allowed.Add("Ask");
        if (ReadyForNext(state) && state.Upcoming is not { Count: > 0 }) allowed.Add("Practice");
        if (state.Concepts.Count < options.MaxConcepts && !MustReassess(state, options)) allowed.Add("Focus");
        if (!state.Completed) allowed.Add("Finish");
        return allowed;
    }

    /// <summary>One verified answer is enough to move on. Mastery and unresolved misconceptions are tracked separately.</summary>
    public static bool ReadyForNext(TutorState state)
    {
        if (state.Completed || state.ExplainAgain || Open(state) is not null || Misconception(Current(state)) is not null) return false;
        return state.Answers.LastOrDefault(a => a.Concept == state.Current) is { Result: "Correct", Counted: true };
    }

    /// <summary>What "Continue" does now, so the page can name its button.</summary>
    public static string? Next(TutorState state) => !state.Completed && Open(state) is not null ? null : state.ExplainAgain ? "Reteach"
        : !ReadyForNext(state) ? "Question" : state.Upcoming is { Count: > 0 } ? "Idea" : "Summary";

    /// <summary>The next idea starts one level higher when every answer about this one was right at the first try and without help.</summary>
    public static int NextLevel(TutorState state)
    {
        var level = Current(state).Level;
        return state.Answers.Where(a => a.Concept == state.Current && a.Counted).All(a => a is { Result: "Correct", Hinted: false }) ? Math.Min(3, level + 1) : level;
    }

    /// <summary>Records one judged answer and moves the difficulty. Returns whether the question is now closed.</summary>
    public static bool Record(TutorState state, TutorQuestion question, string given, string result, string? gap, DateTimeOffset now, TutorOptions options, string? reasoning = null)
    {
        // Partly correct or unclear: the student may try once more before it counts.
        var retry = result is "Partly" or "NotAssessed" && question.Tries == 0 && question.Scored;
        question.Tries++;
        question.Closed = !retry;
        var counted = !retry && question.Scored && result != "NotAssessed";
        state.Answers.Add(new(question.Id, question.Concept, question.Level, given, result, question.Hinted, counted, gap, now));
        if (retry) { if (result == "Partly") question.Hinted = true; return false; }
        var concept = state.Concepts.First(c => c.Key == question.Concept);
        if (result == "Correct")
        {
            state.WrongInRow = 0;
            // Only an answer without help shows that the idea is corrected; after a hint one more question about it follows.
            if (!question.Hinted && question.Reassesses is { } id && concept.Misconceptions.FirstOrDefault(m => m.Id == id) is { } wrong)
            {
                wrong.RightChecks++;
                // Understanding is shown in words, in a situation that is new to the student. A wrong calculation is corrected by a calculation.
                var words = question is { Kind: "short", Options.Count: 0 } && (!question.Repeated || wrong.RightChecks >= 2);
                wrong.Corrected = words || wrong.Relation is not null;
            }
            var latest = state.Answers.Where(a => a.Concept == concept.Key && a.Counted).TakeLast(options.AnswersToRaiseLevel).ToList();
            if (Misconception(concept) is null && latest.Count == options.AnswersToRaiseLevel &&
                latest.All(a => a is { Result: "Correct", Hinted: false } && a.Level >= concept.Level) && ShowsUnderstanding(state, latest)) concept.Level = Math.Min(3, concept.Level + 1);
        }
        else if (counted)
        {
            state.WrongInRow++;
            Remember(concept, question, given, gap, reasoning, now);
            concept.Level = Math.Max(1, concept.Level - 1);
        }
        state.ExplainAgain = counted && result != "Correct";
        return true;
    }

    /// <summary>Whether at least one answer was in the student's own words, to a question whose answer was not shown before.</summary>
    private static bool ShowsUnderstanding(TutorState state, IEnumerable<TutorAnswerRecord> answers) =>
        answers.Any(a => state.Questions.FirstOrDefault(q => q.Id == a.QuestionId) is { Kind: "short", Repeated: false, Options.Count: 0 });

    /// <summary>
    /// Keeps what a wrong answer showed: which exact point, the wrong claim, the student's words and what should be understood instead.
    /// A wrong answer to a new check belongs to the idea that is already recorded, unless the student's words clearly show another one.
    /// </summary>
    public static void Remember(TutorConcept concept, TutorQuestion question, string given, string? gap, string? reasoning, DateTimeOffset now)
    {
        var arabic = Orbit.Ai.Text.ArabicText.ContainsArabic(question.Prompt);
        // The student's own words come first: one question can touch several points. Then what the question asks about.
        var said = question.Kind == "num" ? null : TutorPoint.OfAnswer(concept.Subject, question.Prompt, given);
        if (question.Reassesses is { } id && concept.Misconceptions.FirstOrDefault(m => m.Id == id && !m.Corrected) is { } known)
        {
            known.WrongAnswers++;
            known.RightChecks = 0;
            var other = said is not null && known.Point is not null && said.Id != known.Point;
            if (!other)
            {
                known.Gap = gap ?? known.Gap;
                known.StudentAnswer = given;
                known.Reasoning = reasoning ?? known.Reasoning;
            }
            if (!other || concept.Misconceptions.Any(m => !m.Corrected && m.Point == said!.Id)) return;
        }
        // The question decides which two quantities it was. The model's words are used only when the question alone cannot be read.
        var idea = question.Idea ?? (question.Kind == "num" ? null : TutorIdea.Detect(question.Prompt, question.Expected) ?? (gap is null ? null : TutorIdea.Detect(gap, null)));
        var point = said ?? TutorPoint.Find(question.Point) ?? (question.Kind == "num" ? null : TutorPoint.OfQuestion(concept.Subject, question.Prompt, question.Expected).FirstOrDefault() ?? TutorPoint.For(idea));
        // An idea about two quantities is kept only when it is the same idea as the point.
        if (point is not null && TutorPoint.For(idea) != point) idea = null;
        concept.Misconceptions.Add(new TutorMisconception
        {
            Id = "m" + (concept.Misconceptions.Count + 1), ConceptId = concept.Key, QuestionId = question.Id, QuestionIds = [question.Id], Question = question.Prompt, Expected = question.Expected, Gap = gap,
            // The known claim is used only when the student really said something like it.
            Point = point?.Id, Statement = said?.Wrong.In(arabic) ?? gap, StudentAnswer = given, Reasoning = reasoning,
            Understanding = point?.Right.In(arabic) ?? question.Expected, Idea = idea,
            Relation = question.Relation, Unknown = question.Unknown, Level = question.Level, FoundAt = now
        });
    }

    /// <summary>Practice answers and tutor answers together: what the lesson list and the school reports count.</summary>
    public static (int Correct, int Attempts) Counts(LearningState state)
    {
        var tutor = state.Tutor?.Answers.Where(a => a.Counted).ToList() ?? [];
        return (state.PracticeHistory.Sum(x => x.Correct) + state.Attempts.Where(x => x.Correct).Select(x => x.Number).Distinct().Count() + tutor.Count(a => a.Result == "Correct"),
            state.PracticeHistory.Sum(x => x.Attempts) + state.Attempts.Count + tutor.Count);
    }

    /// <summary>The estimate, but never "understood" while a wrong idea still waits for its new check, or from calculations alone.</summary>
    private static TutorMastery Mastery(TutorState state, TutorConcept concept, TutorOptions options)
    {
        var mastery = Estimate(state.Answers, concept.Key, options);
        var last = state.Answers.Where(a => a.Concept == concept.Key && a.Counted).TakeLast(2);
        return Misconception(concept) is null && ShowsUnderstanding(state, last) ? mastery : mastery with { Understood = false };
    }

    public static List<TutorConceptView> Concepts(TutorState state, TutorOptions options) => state.Concepts.Select(concept =>
    {
        var mastery = Mastery(state, concept, options);
        return new TutorConceptView(concept.Key, concept.Name, mastery.Understood || concept.Passed ? "Done" : concept.Key == state.Current ? "Current" : "Started", concept.Level, mastery,
            concept.Misconceptions.Select(m => new TutorMisconceptionView(m.Id, m.Statement ?? m.Gap, m.Status)).ToList(), concept.Relations);
    }).ToList();

    /// <summary>The page's data. An expected answer appears only inside the feedback of a closed question.</summary>
    public static TutorView View(LearningPage page, TutorOptions options)
    {
        var session = page.Session;
        var state = page.State.Tutor!;
        var arabic = session.Language == "ar";
        var note = arabic ? "تقدير لفهمك من إجاباتك هنا فقط، وليس علامة مدرسية." : "An estimate from your answers here only. It is not a school grade.";
        if (page.State.General) note = (arabic ? "شرح عام غير مأخوذ من كتاب مدرسي. " : "A general lesson, not based on a textbook. ") + note;
        var version = Convert.ToBase64String(session.Version);
        if (!page.ContentAvailable)
            return new(session.Id, session.Topic, session.Language, version, "SourcesChanged", state.Current, Concepts(state, options), [], [], null, note, state.Experimental, TutorLabels.For(arabic));
        var steps = state.Steps.Select(step => new TutorStepView(step.Number, step.Concept, step.Kind, step.Text, step.Citations,
            state.Questions.FirstOrDefault(q => q.Id == step.QuestionId) is { } q && step.Kind == "Question"
                ? new TutorQuestionView(q.Id, q.Kind, q.Prompt, q.Level, q.Scored, !q.Closed && !state.Completed, q.Hinted ? q.Hint : null, q.Options.Count > 0 ? q.Options : null) : null,
            step.Feedback, step.At, step.Model)).ToList();
        var current = Mastery(state, Current(state), options);
        var suggestion = state.Completed ? null : state.WrongInRow >= options.WrongBeforeLeaving ? "BreakOrSimplerConcept" : current.Understood ? "UnderstandingShown" : null;
        return new(session.Id, session.Topic, session.Language, version, Phase(state), state.Current, Concepts(state, options), steps, Allowed(state, options), suggestion, note, state.Experimental, TutorLabels.For(arabic), state.Upcoming, Next(state), page.State.General);
    }
}
