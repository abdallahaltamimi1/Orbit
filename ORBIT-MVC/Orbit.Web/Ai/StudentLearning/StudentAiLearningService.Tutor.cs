using System.Text.Json;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai.StudentLearning.Numeric;
using Orbit.Web.Ai.StudentLearning.Tutor;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.StudentLearning;

/// <summary>
/// The adaptive tutor inside a learning session. The server decides everything that matters (whose session it is, which step comes next, the
/// level, whether an answer counts, the estimate of understanding). The model writes one short verified piece at a time and helps to judge
/// answers in the student's own words. A step is saved only when it passed the checks; credits are used only after a saved step.
///   Charged as "Explain": the first explanation of a concept, "explain more simply", another example the model writes, and an answered question of the student.
///   Never charged: checking an answer, hints, the next question, the summary, and the new explanation after a wrong answer.
/// A guided lesson (see <see cref="TutorState.Guided"/>) goes through the ideas of the lesson one by one and ends with the summary.
/// </summary>
public sealed partial class StudentAiLearningService
{
    private const int MaxTutorSteps = 80, MaxTutorState = 54_000;

    /// <summary>Whether this student's tutor is written by a hosted model, so the student has to agree before anything is sent.</summary>
    public bool ExperimentalTutorAvailable(AiPrincipal who) => engine.ExperimentalTutorAvailable(who);

    /// <summary>The student's tutor sessions, newest first.</summary>
    public async Task<List<TutorSessionSummary>> TutorSessionsAsync(AiPrincipal who, CancellationToken ct)
    {
        var found = new List<TutorSessionSummary>();
        foreach (var session in await HistoryAsync(who, ct))
        {
            LearningState? state;
            try { state = JsonSerializer.Deserialize<LearningState>(session.StateJson, JsonOptions); }
            catch (JsonException) { continue; }
            if (state?.Tutor is not { } tutor) continue;
            var counted = tutor.Answers.Where(a => a.Counted).ToList();
            found.Add(new(session.Id, session.Topic, session.Language, TutorProgress.Phase(tutor), TutorProgress.Concepts(tutor, tutorOptions.Value),
                counted.Count, counted.Count(a => a.Result == "Correct"), tutor.StartedAt, session.LastActivityAt));
        }
        return found;
    }

    public async Task<(string Status, TutorView? View)> TutorAsync(AiPrincipal who, Guid id, CancellationToken ct) =>
        await GetAsync(who, id, ct) is { State.Tutor: not null } page ? ("Ok", View(page)) : ("NotFound", null);

    /// <summary>
    /// Opens a tutor session for a lesson and gives the first explanation, example and question. The same lesson started again within a few
    /// minutes continues the existing session (see CreateAsync). When the first step fails the session id is returned with the reason.
    /// </summary>
    public async Task<(string Status, Guid? SessionId, TutorView? View)> StartTutorAsync(AiPrincipal who, TutorStart start, CancellationToken ct)
    {
        var doubt = start.Doubt?.Trim() is { Length: > 0 } text ? text : null;
        if (doubt?.Length is < 2 or > 500) return ("Invalid", null, null);
        if (start.Experimental && !engine.ExperimentalTutorAvailable(who)) return ("ExperimentalNotAllowed", null, null);
        // Asked before a session is created. Without the agreement there is no tutor: the local model does not take its place.
        if (!start.Experimental && engine.ExperimentalTutorAvailable(who)) return ("ConsentNeeded", null, null);
        var created = await CreateAsync(who, start.NodeId, start.Topic, "Smart", start.Language ?? "ar", ct, start.Prior, start.Experimental);
        if (created is not { Status: "Ok", SessionId: { } id }) return (created.Status, null, null);
        var (status, view) = await OpenTutorAsync(who, id, doubt, start.Experimental, ct);
        return (status, id, view);
    }

    /// <summary>Starts the tutor in an existing session of the student (a lesson that was already opened, or a first step that failed).</summary>
    /// <param name="experimental">The student's explicit agreement that this session is sent to the hosted model. It is never assumed.</param>
    public async Task<(string Status, TutorView? View)> OpenTutorAsync(AiPrincipal who, Guid id, string? doubt, bool experimental, CancellationToken ct)
    {
        doubt = doubt?.Trim() is { Length: > 0 } text ? text : null;
        if (doubt?.Length is < 2 or > 500) return ("Invalid", null);
        if (await GetAsync(who, id, ct) is not { } page) return ("NotFound", null);
        // The agreement given in the setup dialog counts for the first step only. An open session keeps its own.
        experimental |= page.State is { Tutor: null, TutorAgreed: true } && engine.ExperimentalTutorAvailable(who);
        if (experimental && !engine.ExperimentalTutorAvailable(who)) return ("ExperimentalNotAllowed", null);
        if (!experimental && engine.ExperimentalTutorAvailable(who)) return ("ConsentNeeded", null);
        if (!page.ContentAvailable) return ("SourcesChanged", null);
        if (page.State.Tutor is { } existing)
        {
            // Already open: continue it. A new doubt becomes a new concept of the same session. Its approval can be given now, or withdrawn.
            if (existing.Experimental != experimental)
            {
                existing.Experimental = experimental;
                if (await SaveAsync(page, ct) is { Status: not "Ok" } failed) return (failed.Status, null);
            }
            if (doubt is null || existing.Concepts.Any(c => c.Doubt == doubt || c.Name == doubt)) return ("Ok", View(page));
            if (TutorProgress.MustReassess(existing, tutorOptions.Value)) return ("ReassessFirst", View(page));
            if (existing.Steps.Count >= MaxTutorSteps || page.Session.StateJson.Length > MaxTutorState) return ("Limit", View(page));
            return await FinishStepAsync(who, page, await FocusAsync(who, page, doubt, ct), ct);
        }
        if (doubt is not null && await QuestionProblemAsync(who, page, doubt, ct, always: true) is { } outside) return (outside, null);
        var tutor = page.State.Tutor = new TutorState { StartedAt = DateTimeOffset.UtcNow, Experimental = experimental };
        // A lesson that was already written has its ideas in order. Otherwise the first step names them.
        var ideas = page.State.Lesson is { IsStructured: true } lesson ? LessonIdeas(lesson) : [];
        tutor.Guided = page.State.Prior is not null || ideas.Count > 0;
        if (ideas.Count > 0) tutor.Upcoming = ideas.Skip(1).ToList();
        var concept = AddConcept(tutor, ideas.FirstOrDefault() ?? page.Session.Topic, doubt);
        if (ideas.Count > 0) concept.Lesson = page.Session.Topic;
        if (page.State.Prior == PriorKnowledge.Challenge) concept.Level = 2;
        return await FinishStepAsync(who, page, await TeachAsync(who, page, concept, retry: false, charge: true, ct), ct);
    }

    /// <summary>One action of the student. A repeated turn id returns the current state; an outdated version is "Busy".</summary>
    public async Task<(string Status, TutorView? View)> TutorTurnAsync(AiPrincipal who, Guid id, TutorTurn turn, CancellationToken ct)
    {
        if (await GetAsync(who, id, ct) is not { State.Tutor: { } tutor } page) return ("NotFound", null);
        var turnId = turn.TurnId.ToString("N");
        if (tutor.Turns.Contains(turnId)) return ("Ok", View(page));
        if (!page.ContentAvailable) return ("SourcesChanged", View(page));
        if (turn.Action == "Focus" && TutorProgress.MustReassess(tutor, tutorOptions.Value)) return ("ReassessFirst", View(page));
        if (turn.TurnId == Guid.Empty || !TutorProgress.Allowed(tutor, tutorOptions.Value).Contains(turn.Action ?? "")) return ("Invalid", View(page));
        if (turn.Version != Convert.ToBase64String(page.Session.Version)) return ("Busy", View(page));
        // Checked before the model is asked, so no answer is generated that could not be saved.
        if (turn.Action != "Finish" && (tutor.Steps.Count >= MaxTutorSteps || page.Session.StateJson.Length > MaxTutorState)) return ("Limit", View(page));
        var text = (turn.Text ?? "").Trim();
        var step = turn.Action switch
        {
            "Answer" => await AnswerTutorAsync(who, page, turn.QuestionId, text, ct),
            "Hint" => Hint(page),
            "ExplainDifferently" => await TeachAsync(who, page, TutorProgress.Current(tutor), retry: true, charge: true, ct),
            "AnotherExample" => await AnotherExampleAsync(who, page, ct),
            "Ask" => await AskTutorAsync(who, page, text, ct),
            "Focus" => await FocusAsync(who, page, text, ct),
            "Finish" => Finish(page),
            "Practice" => await ContinueAsync(who, page, ct, practice: true),
            _ => await ContinueAsync(who, page, ct)
        };
        if (step.Status == "Ok") tutor.Turns = [.. tutor.Turns.TakeLast(19), turnId];
        return await FinishStepAsync(who, page, step, ct);
    }

    // ---- The steps. Each one changes page.State only when it succeeded; FinishStepAsync then saves and charges. ----

    private sealed record TutorStepResult(string Status, bool Charge = false);

    private async Task<(string Status, TutorView? View)> FinishStepAsync(AiPrincipal who, LearningPage page, TutorStepResult step, CancellationToken ct)
    {
        if (step.Status != "Ok") return (step.Status, null);
        (page.Session.CorrectCount, page.Session.AttemptCount) = TutorProgress.Counts(page.State);
        var saved = await SaveAsync(page, ct);
        if (saved.Status != "Ok") return (saved.Status, null);
        if (step.Charge) await confirmation.ConfirmSuccessfulUseAsync(who, EducationalTask.Tutor, ct);
        return ("Ok", View(page));
    }

    private TutorView View(LearningPage page)
    {
        var view = TutorProgress.View(page, tutorOptions.Value);
        // Which model wrote a step stays in the saved session. Students are not shown technical names.
        return view with { Steps = view.Steps.Select(step => step with { Model = null }).ToList() };
    }

    /// <summary>The ideas of a written lesson: the headings of its concept scenes, at most as many as one session teaches.</summary>
    private static List<string> LessonIdeas(PersonalLesson lesson) => lesson.Scenes.Where(s => s.Id?.StartsWith("concept-", StringComparison.Ordinal) == true)
        .Select(s => TutorText.Clean(PersonalLessonBuilder.Heading(s))).Where(x => x.Length is >= 2 and <= 90).Distinct().Take(5).ToList();

    private static TutorConcept AddConcept(TutorState tutor, string name, string? doubt)
    {
        var concept = new TutorConcept { Key = "c" + (tutor.Concepts.Count + 1), Name = Trim(name, 200), Doubt = doubt };
        tutor.Concepts.Add(concept);
        tutor.Current = concept.Key;
        tutor.ExplainAgain = false;
        tutor.WrongInRow = 0;
        return concept;
    }

    private static void AddStep(TutorState tutor, string kind, string text, List<LearningCitation>? citations = null, string? questionId = null, TutorFeedback? feedback = null, string? model = null)
    {
        // Only the sources whose marker is in this text belong to the step.
        var used = citations?.Where(c => text.Contains(c.Marker, StringComparison.Ordinal)).ToList() ?? [];
        tutor.Steps.Add(new(tutor.Steps.Count + 1, tutor.Current, kind, text, used, questionId, feedback, DateTimeOffset.UtcNow, model));
    }

    private static void AddQuestion(TutorState tutor, TutorQuestion question, string? model)
    {
        question.Id = "q" + (tutor.Questions.Count + 1);
        question.Concept = tutor.Current;
        tutor.Questions.Add(question);
        if (question.Reassesses is { } id) TutorProgress.Current(tutor).Misconceptions.FirstOrDefault(m => m.Id == id)?.QuestionIds.Add(question.Id);
        AddStep(tutor, "Question", question.Prompt, questionId: question.Id, model: question.Kind == "short" ? model : null);
    }

    /// <summary>Asks the engine for one tutor piece. "NotVerified": the model answered, but its text did not pass the checks.</summary>
    private async Task<(string Status, TutorPiece? Piece, AiAnswer? Answer)> PieceAsync(AiPrincipal who, LearningPage page, TutorConcept concept, string request,
        string? search, bool charge, CancellationToken ct, string withoutTextbookOnly = "")
    {
        // The lesson topic anchors the search; the concept and the student's own words add what is specific.
        var query = string.Join(' ', new[] { SearchTopic(page), concept.Name == page.Session.Topic ? null : concept.Name, search ?? concept.Doubt }.Where(x => x is not null));
        var (status, answer) = await AskAsync(who, page, EducationalTask.Tutor, withoutTextbook => withoutTextbook ? TutorText.WithoutSources(request) + withoutTextbookOnly : request, ct, retrievalQuery: Trim(query, 480),
            maxTokens: tutorOptions.Value.MaxOutputTokens * (page.State.Tutor!.Guided ? 2 : 1), confirm: false, quotaTask: charge ? EducationalTask.Tutor : EducationalTask.Hint,
            hostedApproved: page.State.Tutor!.Experimental);
        if (answer is null) return (status is "NoRelevantSources" or "NoSources" ? "NotCovered" : status, null, null);
        // A practice question of the ordinary lesson that is still open must not be answered here.
        if (RevealsOpenPracticeAnswer(page.State, answer.Text)) return ("NotVerified", null, null);
        return TutorText.Read(answer.Text, page.Session.Language == "ar", sourced: !page.State.General) is { } piece ? ("Ok", piece, answer) : ("NotVerified", null, null);
    }

    /// <summary>
    /// Explanation, example and (when no question is open) the next question. After a wrong answer all three stay with the recorded wrong idea:
    /// simpler words, a concrete example the student has not seen, and a new question about exactly the same point.
    /// </summary>
    private async Task<TutorStepResult> TeachAsync(AiPrincipal who, LearningPage page, TutorConcept concept, bool retry, bool charge, CancellationToken ct)
    {
        var tutor = page.State.Tutor!;
        var topic = page.Session.Topic;
        // A session from before misconceptions were recorded, waiting for its new explanation.
        if (tutor.ExplainAgain && TutorProgress.Misconception(concept) is null &&
            tutor.Answers.LastOrDefault(a => a.Concept == concept.Key && a.Counted) is { } last && tutor.Questions.FirstOrDefault(q => q.Id == last.QuestionId) is { } failed)
            TutorProgress.Remember(concept, failed, last.Given, last.Gap, null, last.At);
        var wrong = retry ? TutorProgress.Misconception(concept) : null;
        var earlier = tutor.Steps.Where(s => s.Concept == concept.Key && s.Kind is "Explain" or "Reteach").Select(s => s.Text).ToList();
        var shown = tutor.Steps.Where(s => s.Kind == "Example").Select(s => s.Text).ToList();
        var asked = Asked(tutor);
        var open = TutorProgress.Open(tutor);
        // For a known point ORBIT gives a concrete situation and asks about another one, so both are certainly about this point. Every second
        // new explanation, and always after a wrong calculation, the example has new numbers instead. The model writes what is still missing.
        var point = wrong is null ? null : TutorPoint.For(concept, wrong);
        var numbers = retry && (earlier.Count % 2 == 1 || wrong is { Idea: null, Relation: not null });
        var example = (numbers ? CalculatedExample(page, concept, wrong, open is null ? [] : [open]) : null) ?? PointExample(page, concept, point);
        var question = open is not null || wrong is null ? null : PointQuestion(page, concept, wrong, point) ?? (numbers ? CalculatedCheck(page, concept, wrong, example) : null);
        // An example must not answer a question that is still to come: the open one, the prepared one, or the original one when it is asked again.
        var original = wrong is null ? null : tutor.Questions.FirstOrDefault(q => q.Id == wrong.QuestionId);
        var waiting = new[] { open, question, original }.OfType<TutorQuestion>().ToList();

        // A reviewed point can correct this exact mistake locally. Require evidence from this lesson,
        // a different situation, and a new check before skipping the model.
        if (tutor.ExplainAgain && wrong is not null && point is not null && question is not null &&
            example is not null && PointSource(page, concept, point) is { } evidence &&
            !waiting.Any(q => TutorLeak.Reveals(q.Prompt, q.Expected, [example.Text])))
        {
            var simpler = point.Right.In(page.Session.Language == "ar");
            if (!TutorText.RepeatsExplanation(simpler, earlier) && !TutorText.RepeatsExample(example.Text, shown))
            {
                AddStep(tutor, "Reteach", Cited(simpler, evidence), evidence == NoTextbook ? null : [evidence]);
                AddStep(tutor, "Example", example.Text, example.Source == NoTextbook ? null : [example.Source]);
                wrong.ExampleSteps.Add(tutor.Steps.Count);
                tutor.ExplainAgain = false;
                AddQuestion(tutor, question, model: null);
                return new("Ok");
            }
        }

        var lesson = new TutorText.Lesson(earlier.Count, retry, wrong, asked, shown, Example: example is null, Question: open is null && question is null)
        {
            Prior = page.State.Prior, Guided = tutor.Guided, Plan = tutor is { Guided: true, Upcoming: null },
            Taught = tutor.Guided && !retry ? tutor.Concepts.Where(c => c.Key != concept.Key && tutor.Steps.Any(s => s.Concept == c.Key && s.Kind == "Explain")).Select(c => c.Name).ToList() : []
        };
        // The first question about an idea offers choices; from level 2 on, and after a wrong answer, the student answers in their own words.
        var extras = tutor.Guided && lesson.Question && !retry ? TutorText.Extras(choices: concept.Level == 1) : "";
        var (status, piece, answer) = await PieceAsync(who, page, concept, TutorText.Teach(concept, topic, lesson), wrong?.Question, charge, ct, extras);
        // An example is used when it is new and shows a real situation instead of the rule once more.
        bool Usable(TutorPiece p) => p.Example is { } text && !TutorText.RepeatsExample(text, shown) && !waiting.Any(q => TutorLeak.Reveals(q.Prompt, q.Expected, [text])) &&
            TutorText.IsConcrete(text, [.. earlier, p.Explanation ?? "", .. wrong is null ? [] : new[] { wrong.Expected, wrong.Understanding }]);
        bool Repeats(TutorPiece p) => TutorText.RepeatsExplanation(p.Explanation!, earlier) || point?.States(p.Explanation!) == false || (example is null && !Usable(p));
        if (retry && status == "Ok" && piece!.Explanation is not null && Repeats(piece))
        {
            // One more try for something really different. The first draft stays when the second one is not better.
            var (secondStatus, second, secondAnswer) = await PieceAsync(who, page, concept, TutorText.Teach(concept, topic, lesson with { Repeated = true }), wrong?.Question, charge, ct);
            if (secondStatus == "Ok" && second!.Explanation is not null && !Repeats(second)) (piece, answer) = (second, secondAnswer);
        }
        // One simpler request when the full step was refused or came back without an explanation.
        else if (status == "NotVerified" || (status == "Ok" && piece!.Explanation is null))
            (status, piece, answer) = await PieceAsync(who, page, concept, TutorText.PlainExplanation(concept, topic, wrong), wrong?.Question, charge, ct);
        // Without a textbook "not covered" means that the model did not recognize a school topic.
        if (status != "Ok") return new(status == "NotCovered" && general.Available(who) ? General.StudentGeneralWriter.TopicUnclear : status);
        if (piece!.Explanation is not { } explanation) return new("NotVerified");

        if (tutor is { Guided: true, Upcoming: null })
        {
            // The first title names what was just explained. Without a readable plan the lesson stays with its topic.
            if (piece.Plan.Count > 1) (concept.Lesson, concept.Name) = (topic, piece.Plan[0]);
            // A plan written without a textbook can leave the curriculum, so only ideas that the approved content teaches are kept.
            tutor.Upcoming = page.State.General ? await gate.TaughtAsync(who, PlaceOf(page.Session), piece.Plan.Skip(1).ToList(), ct) : piece.Plan.Skip(1).ToList();
        }
        var citations = LearningPracticeParser.Citations(answer!);
        AddSources(page.State, answer!);
        concept.Relations = concept.Relations.Union(RagService.PrintedRelations(explanation)).ToList();
        AddStep(tutor, retry ? "Reteach" : "Explain", explanation, citations, model: answer!.Model);
        // The same example is never shown twice in a session, and one that only repeats the rule is not shown at all.
        var before = tutor.Steps.Count;
        if (example is null && Usable(piece)) AddStep(tutor, "Example", piece.Example!, citations, model: answer!.Model);
        else if ((example ?? PointExample(page, concept, point) ?? CalculatedExample(page, concept, wrong, waiting) ??
            (wrong is null ? TutorPoint.OfLesson(concept.Name).Select(p => PointExample(page, concept, p)).FirstOrDefault(e => e is not null) : null)) is { } own && !waiting.Any(q => TutorLeak.Reveals(q.Prompt, q.Expected, [own.Text]))) AddStep(tutor, "Example", own.Text, own.Source == NoTextbook ? null : [own.Source]);
        if (wrong is not null && tutor.Steps.Count > before) wrong.ExampleSteps.Add(tutor.Steps.Count);
        tutor.ExplainAgain = false;
        if (open is not null) open.Hinted = true;      // the explanation may help with the open question, so its answer weighs less
        else if (wrong is not null) AddQuestion(tutor, question ?? PointQuestion(page, concept, wrong, point) ??
            await CheckAsync(who, page, piece, concept, wrong, asked, ct) ?? CalculatedCheck(page, concept, wrong) ?? ReviewInWords(page, concept, explanation), answer!.Model);
        else
        {
            var first = NewQuestion(tutor, piece, concept, asked) ?? Calculated(page, concept);
            if (first is null && tutor.Guided)
            {
                // The explanation passed its checks but no question did: ask for a question alone before falling back to "in your own words".
                var (asking, second, source) = await PieceAsync(who, page, concept, TutorText.NextQuestion(concept, topic, asked, null), null, false, ct, TutorText.Extras(choices: concept.Level == 1));
                if (asking == "Ok" && NewQuestion(tutor, second!, concept, asked) is { } separate)
                {
                    (first, piece) = (separate, second!);
                    AddSources(page.State, source!);
                }
            }
            AddQuestion(tutor, WithChoices(tutor, first ?? Reflection(page, concept, explanation), piece), answer!.Model);
        }
        return new("Ok", charge);
    }

    /// <summary>
    /// Choices for a first question. In words: the expected answer and two reviewed wrong ones. For a calculation: the result, the result of the usual wrong operation
    /// and the result with a slipped decimal point. Without usable wrong answers the question stays open for a typed answer.
    /// </summary>
    private static TutorQuestion WithChoices(TutorState tutor, TutorQuestion question, TutorPiece piece)
    {
        if (!tutor.Guided || question.Kind == "reflect") return question;
        if (question.Kind == "short" && piece.Why is { } why) question.Why = why;
        if (question.Level > 1) return question;
        IReadOnlyList<string> wrong = question.Kind == "short" ? piece.Wrong
            : question.SlipValue is { } slip && question.Expected.Split(' ', 2) is [var number, var unit] && double.TryParse(number, System.Globalization.CultureInfo.InvariantCulture, out var value)
                ? [slip, (value * 10).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " " + unit] : [];
        if (wrong.Count < 2 || wrong.Append(question.Expected).DistinctBy(TutorText.Compact).Count() < 3) return question;
        var options = wrong.Append(question.Expected).ToArray();
        Random.Shared.Shuffle(options);
        question.Options = [.. options];
        return question;
    }

    /// <summary>One more situation for the current idea. ORBIT's own examples come first and are free.</summary>
    private async Task<TutorStepResult> AnotherExampleAsync(AiPrincipal who, LearningPage page, CancellationToken ct)
    {
        var tutor = page.State.Tutor!;
        var concept = TutorProgress.Current(tutor);
        var waiting = TutorProgress.Open(tutor) is { } open ? new[] { open } : [];
        var wrong = TutorProgress.Misconception(concept);
        if ((PointExample(page, concept, wrong is null ? null : TutorPoint.For(concept, wrong)) ?? CalculatedExample(page, concept, wrong, waiting)) is { } own &&
            !waiting.Any(q => TutorLeak.Reveals(q.Prompt, q.Expected, [own.Text])))
        {
            AddStep(tutor, "Example", own.Text, own.Source == NoTextbook ? null : [own.Source]);
            return new("Ok");
        }
        var shown = tutor.Steps.Where(s => s.Kind == "Example").Select(s => s.Text).ToList();
        var (status, piece, answer) = await PieceAsync(who, page, concept, TutorText.AnotherExample(concept, page.Session.Topic, shown), null, true, ct);
        if (status != "Ok") return new(status);
        if (piece!.Example is not { } text || TutorText.RepeatsExample(text, shown) || waiting.Any(q => TutorLeak.Reveals(q.Prompt, q.Expected, [text]))) return new("NotVerified");
        AddSources(page.State, answer!);
        AddStep(tutor, "Example", text, LearningPracticeParser.Citations(answer!), model: answer!.Model);
        return new("Ok", Charge: true);
    }

    /// <summary>The next idea of a guided lesson. An idea that the sources do not cover is left out; after the last one comes the summary.</summary>
    private async Task<TutorStepResult> NextIdeaAsync(AiPrincipal who, LearningPage page, CancellationToken ct)
    {
        var tutor = page.State.Tutor!;
        var level = TutorProgress.NextLevel(tutor);
        TutorProgress.Current(tutor).Passed = true;
        while (tutor.Upcoming is [var title, .. var rest])
        {
            tutor.Upcoming = [.. rest];
            var concept = AddConcept(tutor, title, null);
            (concept.Lesson, concept.Level) = (page.Session.Topic, level);
            var step = await TeachAsync(who, page, concept, retry: false, charge: true, ct);
            if (step.Status is not ("NotCovered" or General.StudentGeneralWriter.TopicUnclear)) return step;
            tutor.Concepts.Remove(concept);
            tutor.Current = tutor.Concepts[^1].Key;
        }
        return Finish(page);
    }

    // ---- What ORBIT writes itself. Only for a relation that a verified explanation of this concept states, and only with checked numbers. ----

    private sealed record OwnExample(string Text, LearningCitation Source);

    /// <summary>In a session without a textbook the reviewed explanation itself states the rule. This stands for "no source" and is never shown.</summary>
    private static readonly LearningCitation NoTextbook = new("", "", 0, 0, 0);
    private static string Cited(string text, LearningCitation source) => source == NoTextbook ? text : $"{text} [{source.Marker}]";

    /// <summary>A concrete situation for the point, with the approved source that states its rule. Null when all were shown or no source states it.</summary>
    private static OwnExample? PointExample(LearningPage page, TutorConcept concept, TutorPoint? point)
    {
        var tutor = page.State.Tutor!;
        if (point is null || PointSource(page, concept, point) is not { } source) return null;
        var arabic = page.Session.Language == "ar";
        var text = point.Cases.Select(c => c.Example.In(arabic)).FirstOrDefault(t => !tutor.Steps.Any(s => s.Kind == "Example" && s.Text.StartsWith(t, StringComparison.Ordinal)));
        return text is null ? null : new(Cited(text, source), source);
    }

    /// <summary>A question about exactly this point in a situation the student was not asked about yet.</summary>
    private static TutorQuestion? PointQuestion(LearningPage page, TutorConcept concept, TutorMisconception wrong, TutorPoint? point)
    {
        var tutor = page.State.Tutor!;
        if (point is null || PointSource(page, concept, point) is null) return null;
        var arabic = page.Session.Language == "ar";
        return point.Cases.FirstOrDefault(c => tutor.Questions.All(q => q.Prompt != c.Question.In(arabic))) is not { } next ? null : new TutorQuestion
        {
            Kind = "short", Prompt = next.Question.In(arabic), Expected = next.Expected.In(arabic), Hint = next.Hint.In(arabic), Level = concept.Level, Point = point.Id, Reassesses = wrong.Id
        };
    }

    /// <summary>The source of the sentence that states the rule of the point, taken from the verified explanations of this concept.</summary>
    private static LearningCitation? PointSource(LearningPage page, TutorConcept concept, TutorPoint point)
    {
        var tutor = page.State.Tutor!;
        if (point.Quantities is { } quantities && concept.Relations.Contains(quantities.Relation) &&
            RelationSource(page, concept, quantities.Relation) is { } printed) return printed;
        if (page.State.General)
            return tutor.Steps.Where(s => s.Concept == concept.Key && s.Kind is "Explain" or "Reteach" or "TutorAnswer").SelectMany(s => LessonClaimSupport.Sentences(s.Text)).Any(point.States) ? NoTextbook : null;
        foreach (var step in tutor.Steps.Where(s => s.Concept == concept.Key && s.Kind is "Explain" or "Reteach" or "TutorAnswer"))
        {
            var from = 0;
            foreach (System.Text.RegularExpressions.Match marker in System.Text.RegularExpressions.Regex.Matches(step.Text, @"\[S\d+\]"))
            {
                if (point.States(step.Text[from..marker.Index]) && step.Citations.FirstOrDefault(c => c.Marker == marker.Value.Trim('[', ']')) is { } cited) return cited;
                from = marker.Index + marker.Length;
            }
        }
        return null;
    }

    /// <summary>A calculated example with new numbers: a comparison about the wrong idea, or a solved example of the relation.</summary>
    private static OwnExample? CalculatedExample(LearningPage page, TutorConcept concept, TutorMisconception? wrong, IReadOnlyCollection<TutorQuestion> waiting)
    {
        var tutor = page.State.Tutor!;
        var arabic = page.Session.Language == "ar";
        // Without a readable idea there is no calculation that would certainly be about it.
        var relation = wrong is null ? concept.Relations.FirstOrDefault() : wrong.Idea?.Relation ?? wrong.Relation;
        if (relation is null || !concept.Relations.Contains(relation) || RelationSource(page, concept, relation) is not { } source) return null;
        var seen = Seen(tutor) with { Waiting = waiting };
        var text = wrong?.Idea is { } idea ? TutorCalculation.ComparisonExample(idea, arabic, seen, Random.Shared)
            : TutorCalculation.Example(relation, wrong?.Level ?? 1, arabic, seen, Random.Shared, wrong?.Unknown);
        return text is null ? null : new(Cited(text, source), source);
    }

    /// <summary>A calculated question about the recorded wrong idea, with numbers that are not in any example or question so far.</summary>
    private static TutorQuestion? CalculatedCheck(LearningPage page, TutorConcept concept, TutorMisconception wrong, OwnExample? example = null)
    {
        var relation = wrong.Idea?.Relation ?? wrong.Relation;
        var arabic = page.Session.Language == "ar";
        var seen = Seen(page.State.Tutor!);
        if (relation is null || !concept.Relations.Contains(relation))
        {
            // The explanation prints no relation: the calculation that went wrong is asked again with other numbers.
            var failed = page.State.Tutor!.Questions.FirstOrDefault(q => q.Id == wrong.QuestionId && q.Kind == "num");
            var again = failed is null ? null : TutorNumeric.Again(failed, Asked(page.State.Tutor!), seen, arabic);
            if (again is not null) again.Reassesses = wrong.Id;
            return again;
        }
        if (example is not null) seen = seen with { Examples = [.. seen.Examples, example.Text], Numbers = [.. seen.Numbers, example.Text] };
        var question = wrong.Idea is { } idea ? TutorCalculation.ComparisonQuestion(idea, concept.Level, arabic, seen, Random.Shared)
            : TutorCalculation.Create(relation, wrong.Level, arabic, seen, Random.Shared, wrong.Unknown);
        if (question is not null) question.Reassesses = wrong.Id;
        return question;
    }

    /// <summary>
    /// The model's question, only when it checks exactly the same wrong idea and was not asked before. ORBIT decides this itself for the points
    /// it knows. For another idea the model is asked, and only a clear yes counts. The student's own words are not sent for this.
    /// </summary>
    private async Task<TutorQuestion?> CheckAsync(AiPrincipal who, LearningPage page, TutorPiece piece, TutorConcept concept, TutorMisconception wrong, List<string> asked, CancellationToken ct)
    {
        if (NewQuestion(page.State.Tutor!, piece, concept, asked) is not { } question) return null;
        // A wrong calculation is checked again by another calculation with the same relation.
        var same = question.Kind == "num" && wrong.Relation is { } relation ? question.Relation == relation : TutorText.Targets(question.Prompt, question.Expected, concept, wrong);
        if (same is null && (wrong.Statement ?? wrong.Gap) is { } claim && await quota.TryConsumeAsync(who, EducationalTask.Hint, ct))
        {
            var (plan, fromSchool, problem) = await SourcesOfAsync(who, page, ct);
            if (problem is not null) return null;
            var judged = await engine.SameIdeaAsync(new AiRequest(who, EducationalTask.Tutor, question.Prompt, ResponseLanguage: page.Session.Language, KeepLocal: fromSchool && plan.KeepLocal, HostedSessionApproved: page.State.Tutor!.Experimental, WithoutTextbook: page.State.General),
                new TutorIdeaCheck(claim, wrong.Question, wrong.Expected, question.Prompt, question.Expected), page.State.Sources.Select(s => s.SourceId).Distinct().ToList(), ct);
            await RecordTutorUseAsync(who, judged, ct);
            same = judged.Result == "Same";
        }
        if (same != true) return null;
        question.Reassesses = wrong.Id;
        return question;
    }

    // No distinct check survived verification. A reflection is unscored and cannot clear the misconception.
    private static TutorQuestion ReviewInWords(LearningPage page, TutorConcept concept, string explanation)
    {
        var question = Reflection(page, concept, explanation);
        question.Prompt = page.Session.Language == "ar"
            ? "ما الفكرة التي تغيّرت لديك بعد هذا الشرح؟"
            : "How would you explain the idea now, in your own words?";
        return question;
    }

    /// <summary>What the student read so far. The numbers of earlier questions are not used again either.</summary>
    private static TutorSeen Seen(TutorState tutor)
    {
        var read = tutor.Steps.Where(s => s.Kind is "Example" or "Explain" or "Reteach" or "TutorAnswer").ToList();
        return new([.. read.Select(s => s.Text)],
            [.. read.Where(s => s.Kind == "Example").Select(s => s.Text), .. tutor.Questions.Where(q => q.Kind == "num").Select(q => q.Prompt + " " + q.Expected)], []);
    }

    /// <summary>The approved source of the relation, as cited by the verified explanation that states it.</summary>
    private static LearningCitation? RelationSource(LearningPage page, TutorConcept concept, string relation)
    {
        var tutor = page.State.Tutor!;
        if (page.State.General)
            return tutor.Steps.Any(s => s.Concept == concept.Key && s.Kind is "Explain" or "Reteach" && RagService.PrintedRelations(s.Text).Contains(relation)) ? NoTextbook : null;
        var step = tutor.Steps.FirstOrDefault(s => s.Concept == concept.Key && s.Kind is "Explain" or "Reteach" && s.Citations.Count > 0 && RagService.PrintedRelations(s.Text).Contains(relation));
        if (step is null) return null;
        // The first marker after the relation belongs to its sentence.
        foreach (System.Text.RegularExpressions.Match marker in System.Text.RegularExpressions.Regex.Matches(step.Text, @"\[S\d+\]"))
            if (RagService.PrintedRelations(step.Text[..marker.Index]).Contains(relation) && step.Citations.FirstOrDefault(c => c.Marker == marker.Value.Trim('[', ']')) is { } cited) return cited;
        return null;
    }

    private static List<string> Asked(TutorState tutor) => tutor.Questions.Where(q => q.Kind != "reflect").Select(q => q.Prompt).ToList();

    /// <summary>
    /// The model's question when it is new and no example on the page answers it. The explanation may state the idea that is asked about; that is teaching.
    /// </summary>
    private static TutorQuestion? NewQuestion(TutorState tutor, TutorPiece piece, TutorConcept concept, List<string> asked) =>
        Written(piece, concept) is { } written && TutorNumeric.Verified(written, Orbit.Ai.Text.ArabicText.ContainsArabic(written.Prompt)) is { } question && !TutorText.RepeatsQuestion(question.Prompt, asked) &&
        !TutorLeak.Reveals(question.Prompt, question.Expected, tutor.Steps.Where(s => s.Kind == "Example").Select(s => s.Text)) ? question : null;

    private static string? LastExplanation(TutorState tutor, TutorConcept concept) =>
        tutor.Steps.LastOrDefault(s => s.Concept == concept.Key && s.Kind is "Explain" or "Reteach")?.Text;

    private static TutorQuestion? Written(TutorPiece piece, TutorConcept concept) => piece is { Question: { } question, Expected: { } expected }
        ? new TutorQuestion { Kind = "short", Prompt = question, Level = concept.Level, Expected = TutorText.Clean(expected), Hint = piece.Hint } : null;

    private static TutorQuestion? Calculated(LearningPage page, TutorConcept concept)
    {
        if (concept.Relations.Count == 0) return null;
        var tutor = page.State.Tutor!;
        return TutorCalculation.Create(concept.Relations[tutor.Questions.Count(q => q.Kind == "num") % concept.Relations.Count], concept.Level, page.Session.Language == "ar", Seen(tutor), Random.Shared);
    }

    /// <summary>When no question could be verified: the student retells the idea. It gets feedback but no score.</summary>
    private static TutorQuestion Reflection(LearningPage page, TutorConcept concept, string explanation) => new()
    {
        Kind = "reflect", Level = concept.Level, Expected = TutorText.Clean(explanation),
        Prompt = page.Session.Language == "ar" ? "اشرح هذه الفكرة بكلماتك في جملة أو جملتين." : "Explain this idea in your own words in one or two sentences."
    };

    private async Task<TutorStepResult> ContinueAsync(AiPrincipal who, LearningPage page, CancellationToken ct, bool practice = false)
    {
        var tutor = page.State.Tutor!;
        var concept = TutorProgress.Current(tutor);
        if (tutor.ExplainAgain) return await TeachAsync(who, page, concept, retry: true, charge: false, ct);
        if (!practice && TutorProgress.ReadyForNext(tutor)) return await NextIdeaAsync(who, page, ct);
        // An idea that is not corrected yet is checked again first. Otherwise the next question follows the level.
        // Calculations and questions in words take turns, so understanding is not only substitution into a formula.
        var wrong = TutorProgress.Misconception(concept);
        TutorQuestion? Own() => wrong is null ? Calculated(page, concept) : CalculatedCheck(page, concept, wrong);
        string? model = null;
        // A recorded wrong idea is checked in words and in a new situation. Numbers come first only when the mistake was a calculation.
        var question = wrong is null ? null : PointQuestion(page, concept, wrong, TutorPoint.For(concept, wrong));
        var numbers = tutor.Questions.LastOrDefault(q => q.Concept == concept.Key)?.Kind != "num" && wrong is not { RightChecks: > 0 };
        question ??= numbers || wrong is { Idea: null, Relation: not null } ? Own() : null;
        if (question is null)
        {
            var asked = Asked(tutor);
            var (status, piece, answer) = await PieceAsync(who, page, concept, TutorText.NextQuestion(concept, page.Session.Topic, asked, wrong), wrong?.Question, false, ct);
            question = piece is null ? null : wrong is null ? NewQuestion(tutor, piece, concept, asked) : await CheckAsync(who, page, piece, concept, wrong, asked, ct);
            model = answer?.Model;
            if (question is not null) AddSources(page.State, answer!);
            else if (status is not ("Ok" or "NotVerified" or "NotCovered")) return new(status);
            // A written question that repeats an example is replaced, so the student is never left without a next step.
            else question = wrong is null ? Own() ?? (piece?.Question is not null && LastExplanation(tutor, concept) is { } read ? Reflection(page, concept, read) : null) : (wrong.RightChecks > 0 ? null : Own());
            if (question is null) return new("NotVerified");
        }
        tutor.Completed = false;       // "continue" after "finish" takes the session up again
        AddQuestion(tutor, question, model);
        return new("Ok");
    }

    private async Task<TutorStepResult> AnswerTutorAsync(AiPrincipal who, LearningPage page, string? questionId, string given, CancellationToken ct)
    {
        var tutor = page.State.Tutor!;
        var question = TutorProgress.Open(tutor)!;
        if (question.Id != questionId || given.Length is < 1 or > 500) return new("Invalid");
        var arabic = page.Session.Language == "ar";
        // A session saved before calculations were verified can still have one open as a question in words.
        var unverified = TutorNumeric.Verified(question, arabic) is null;
        string result;
        string? reason = null, gap = null, model = null, reasoning = null;
        if (question.Options.Count > 0)
        {
            // A choice is marked by ORBIT alone. A wrong choice is itself the idea to correct.
            if (question.Options.FirstOrDefault(x => x == given) is null) return new("Invalid");
            result = given == question.Expected ? "Correct" : "Incorrect";
            if (result == "Incorrect") gap = question.Kind == "num" ? given == question.SlipValue ? question.SlipText : null : given;
            else if (question.Kind == "short") reason = question.Why;
        }
        else if (question.Kind == "num")
        {
            // A calculation is marked by ORBIT alone.
            var mark = NumericAnswer.Judge(given, question.Expected);
            result = mark switch { NumericMark.Correct => "Correct", NumericMark.Unreadable => "NotAssessed", _ => "Incorrect" };
            if (result == "Incorrect")
            {
                gap = mark == NumericMark.WrongUnit ? arabic ? "العدد صحيح، لكن الوحدة ليست وحدة هذه الكمية." : "The number is right, but this is not the unit of this quantity."
                    : question.SlipValue is { } slip && NumericAnswer.Same(given, slip) ? question.SlipText : null;
            }
        }
        else if (TutorText.Compact(given) == TutorText.Compact(question.Expected) || NumericAnswer.Judge(given, question.Expected) == NumericMark.Correct) (result, reason) = ("Correct", question.Why);
        // A calculation without a verified result: a number is never compared with a sentence, and nobody is marked wrong for it.
        else if (unverified && given.Any(char.IsDigit)) result = "NotAssessed";
        else
        {
            if (!await quota.TryConsumeAsync(who, EducationalTask.Hint, ct)) return new("QuotaClosed");
            var (plan, fromSchool, problem) = await SourcesOfAsync(who, page, ct);
            if (problem is not null) return new(problem);
            var judged = await engine.JudgeAnswerAsync(new AiRequest(who, EducationalTask.Tutor, question.Prompt, ResponseLanguage: page.Session.Language, KeepLocal: fromSchool && plan.KeepLocal,
                    HostedSessionApproved: tutor.Experimental, WithoutTextbook: page.State.General),
                new TutorAnswer(question.Prompt, question.Expected, given), page.State.Sources.Select(s => s.SourceId).Distinct().ToList(), ct);
            await RecordTutorUseAsync(who, judged, ct);
            if (judged.Status != AnswerStatus.Grounded) return new(judged.Code);
            (result, reason, gap, model, reasoning) = (judged.Result, judged.Reason, judged.Gap, judged.Model, judged.Reasoning);
            // The model may not accept an answer that says the opposite of the verified one.
            if (result == "Correct" && TutorText.Opposite(given, question.Expected)) (result, reason, gap) = ("NotAssessed", null, null);
        }
        var closed = TutorProgress.Record(tutor, question, given, result, gap, DateTimeOffset.UtcNow, tutorOptions.Value, reasoning);
        // When the judge named no idea but the student's own words show a known one, the feedback names that.
        if (gap is null && closed && result == "Incorrect" && TutorProgress.Current(tutor).Misconceptions.LastOrDefault(m => !m.Corrected && m.QuestionIds.Contains(question.Id)) is { Statement: { } claim } found && found.StudentAnswer == given) gap = claim;
        var explanation = question.Kind == "num" && closed && question.Working is { } working ? working : reason ?? DefaultReason(result, closed, arabic);
        // The correct answer appears only when the question is closed, and never for a question without one fixed answer.
        AddStep(tutor, "Feedback", explanation, questionId: question.Id,
            feedback: new(result, explanation, gap, closed && question.Scored && !unverified && result != "Correct" ? question.Expected : null, given), model: model);
        return new("Ok");
    }

    private static string DefaultReason(string result, bool closed, bool arabic) => (result, closed) switch
    {
        ("Correct", _) => arabic ? "أحسنت، إجابتك صحيحة." : "Well done, your answer is correct.",
        ("Partly", false) => arabic ? "في إجابتك جزء صحيح. أكملها وحاول مرة أخرى." : "Part of your answer is right. Complete it and try once more.",
        ("Partly", _) => arabic ? "في إجابتك جزء صحيح، وينقصها شيء. قارنها بالإجابة الكاملة." : "Part of your answer is right, but something is missing. Compare it with the full answer.",
        ("Incorrect", _) => arabic ? "ليست هذه هي الإجابة، والخطأ جزء من التعلم. سنراجع الفكرة بطريقة أبسط." : "Not quite, and that is part of learning. We will look at the idea in a simpler way.",
        (_, false) => arabic ? "لم أستطع الحكم على إجابتك. اكتبها بوضوح أكبر وحاول مرة أخرى. لم تُحتسب." : "I could not judge this answer. Write it more clearly and try once more. It was not counted.",
        _ => arabic ? "لم أستطع الحكم على إجابتك، فلم تُحتسب." : "I could not judge this answer, so it was not counted."
    };

    private static TutorStepResult Hint(LearningPage page)
    {
        var question = TutorProgress.Open(page.State.Tutor!)!;
        question.Hint ??= page.Session.Language == "ar" ? "ارجع إلى الشرح والمثال أعلاه، وابحث عن الجملة التي تتحدث عن المطلوب في السؤال."
            : "Go back to the explanation and the example above and look for the sentence about what the question asks.";
        question.Hinted = true;
        return new("Ok");
    }

    private async Task<TutorStepResult> AskTutorAsync(AiPrincipal who, LearningPage page, string text, CancellationToken ct)
    {
        if (text.Length is < 2 or > 500) return new("Invalid");
        var tutor = page.State.Tutor!;
        var outside = await QuestionProblemAsync(who, page, text, ct);
        if (outside is not (null or Validation.CurriculumGate.Unrelated or Validation.CurriculumGate.NotCovered)) return new(outside);
        (string Status, TutorPiece? Piece, AiAnswer? Answer) written = outside is not null ? ("NotCovered", null, null)
            : await PieceAsync(who, page, TutorProgress.Current(tutor), TutorText.Reply(TutorProgress.Current(tutor), page.Session.Topic, text), text, true, ct);
        var (status, piece, answer) = written;
        if (status == "Ok" && piece!.Expected is null) status = "NotVerified";
        if (status is not ("Ok" or "NotCovered")) return new(status);
        AddStep(tutor, "StudentQuestion", text);
        if (status == "NotCovered")
        {
            AddStep(tutor, "NotCovered", page.State.General ? page.Session.Language == "ar" ? "هذا السؤال خارج موضوع الدرس. يمكنك أن تسأل معلمك." : "This question is outside the lesson. You can ask your teacher."
                : page.Session.Language == "ar" ? "لم أجد جوابًا عن هذا السؤال في مصادر الدرس المعتمدة. يمكنك أن تسأل معلمك."
                : "I found no answer to this question in the lesson's approved sources. You can ask your teacher.");
            return new("Ok");      // recorded for the student, and free
        }
        AddSources(page.State, answer!);
        AddStep(tutor, "TutorAnswer", piece!.Expected!, LearningPracticeParser.Citations(answer!), model: answer!.Model);
        if (TutorProgress.Open(tutor) is { } open) open.Hinted = true;
        return new("Ok", Charge: true);
    }

    /// <summary>Moves to another concept the student names. An open question is closed without counting.</summary>
    private async Task<TutorStepResult> FocusAsync(AiPrincipal who, LearningPage page, string text, CancellationToken ct)
    {
        var tutor = page.State.Tutor!;
        if (text.Length is < 2 or > 500 || tutor.Concepts.Count >= tutorOptions.Value.MaxConcepts) return new("Invalid");
        // Another idea is a new topic, so it passes the same check as a title. The open question stays open when it is refused.
        if (!await quota.TryConsumeAsync(who, EducationalTask.Tutor, ct)) return new("QuotaClosed");
        var idea = await CheckedAsync(who, await gate.TopicAsync(who, PlaceOf(page.Session), text, page.Session.Language, ct), ct);
        if (idea.Status != "Ok") return new(idea.Status);
        if (TutorProgress.Open(tutor) is { } open) open.Closed = true;
        tutor.Completed = false;
        return await TeachAsync(who, page, AddConcept(tutor, text, null), retry: false, charge: true, ct);
    }

    /// <summary>Ends the session with a summary that ORBIT writes from the recorded answers. The student can continue it later.</summary>
    private TutorStepResult Finish(LearningPage page)
    {
        var tutor = page.State.Tutor!;
        var arabic = page.Session.Language == "ar";
        if (TutorProgress.Open(tutor) is { } open) open.Closed = true;
        if (tutor.Guided)
        {
            // The key sentence of every idea, from the verified explanation the student read, and what is worth another look.
            if (TutorProgress.Misconception(TutorProgress.Current(tutor)) is null && tutor.Answers.Any(a => a.Concept == tutor.Current && a.Result == "Correct")) TutorProgress.Current(tutor).Passed = true;
            var ideas = new List<string>();
            var used = new HashSet<string>();
            foreach (var idea in tutor.Concepts)
            {
                if (tutor.Steps.FirstOrDefault(s => s.Concept == idea.Key && s.Kind == "Explain") is not { } explained) continue;
                var sentences = LessonClaimSupport.Sentences(TutorText.Clean(explained.Text)).Select(s => s.Trim()).Where(s => s.Length > 10).ToList();
                // Two ideas never show the same sentence.
                var key = sentences.FirstOrDefault(s => !used.Contains(TutorText.Compact(s))) ?? sentences.FirstOrDefault() ?? TutorText.Clean(explained.Text);
                used.Add(TutorText.Compact(key));
                ideas.Add(idea.Name + ": " + key);
            }
            var review = tutor.Concepts.Where(c => TutorProgress.Misconception(c) is not null).Select(c => (arabic ? "للمراجعة: " : "To review: ") + c.Name);
            AddStep(tutor, "Summary", string.Join('\n', ideas.Concat(review)));
            tutor.Completed = true;
            return new("Ok");
        }
        var lines = TutorProgress.Concepts(tutor, tutorOptions.Value).Select(c => $"{c.Name}: " + (c.Mastery.Percent is { } percent
            ? arabic ? $"تقدير الفهم {percent}%، بناءً على {c.Mastery.Answers} إجابات، منها {c.Mastery.Correct} صحيحة." : $"estimated understanding {percent}%, from {c.Mastery.Answers} answers, {c.Mastery.Correct} of them correct."
            : arabic ? $"لا توجد إجابات كافية للتقدير بعد (عددها {c.Mastery.Answers})." : $"not enough answers for an estimate yet ({c.Mastery.Answers})."))
            .Concat(tutor.Concepts.Select(TutorProgress.Misconception).OfType<TutorMisconception>().Select(m => (arabic ? "فكرة تحتاج إلى مراجعة: " : "An idea to review: ") + (m.Understanding.Length > 0 && m.Point is not null ? m.Understanding : m.Question)));
        AddStep(tutor, "Summary", string.Join('\n', lines));
        tutor.Completed = true;
        return new("Ok");
    }

    private async Task RecordTutorUseAsync(AiPrincipal who, TutorJudgement judged, CancellationToken ct)
    {
        try { await usage.RecordAsync(new AiUsageEntry(who.UserId, who.SchoolId, who.Role, EducationalTask.Tutor, judged.Status, judged.Model, judged.Elapsed, 0, DateTimeOffset.UtcNow), ct); }
        catch (Exception ex) { log.LogWarning(ex, "Tutor usage could not be recorded."); }
    }
}
