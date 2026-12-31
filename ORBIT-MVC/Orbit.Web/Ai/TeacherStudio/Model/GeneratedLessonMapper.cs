using Orbit.Ai.Lessons;
using Orbit.Web.Ai.TeacherStudio.Planning;

namespace Orbit.Web.Ai.TeacherStudio.Model;

/// <summary>A new lesson made from typed parts: the canonical lesson, and the sections that every page and document reads.</summary>
/// <param name="Questions">The model's own proposals, as question lines of the lesson's objectives. None is confirmed.</param>
public sealed record MappedLesson(EducationalLesson Lesson, IReadOnlyList<TeacherStudioSection> Sections, IReadOnlyList<(int Objective, GeneratedQuestion Question)> Questions);

/// <summary>
/// From the engine's checked parts to ORBIT's canonical lesson, field by field. The text sections are written from the canonical lesson, never read back
/// into it. What an item may claim comes from the engine's verdicts only (<see cref="ItemVerdict"/>); a generated part has no field that could claim it.
/// </summary>
public static class GeneratedLessonMapper
{
    /// <param name="numbers">The engine's source numbers and the lesson's own (<see cref="LessonCitations.Merge"/>).</param>
    /// <param name="plan">Gets the tasks of its phases and its check; its names, order and minutes stay as they are.</param>
    public static MappedLesson Map(CheckedLesson from, IReadOnlyDictionary<int, int> numbers, LessonTeachingPlan plan, bool arabic)
    {
        var lesson = from.Lesson;
        var keys = lesson.Objectives.ToDictionary(x => x.Key, x => x.Id);
        string Cited(string text, int source) => numbers.TryGetValue(source, out var number) ? $"{text} [S{number}]" : text;
        string Say(string ar, string en) => arabic ? ar : en;

        // The parts of an item that every type has: its id in this answer, what ORBIT found out about it, and the objectives it serves.
        T Item<T>(GeneratedItem part, T item, IReadOnlyList<string>? objectives = null) where T : LessonItem
        {
            var verdict = from.Verdicts[part.Id];
            var evidence = verdict.Evidence is { } x && numbers.TryGetValue(x.Source, out var number) ? new ItemEvidence($"S{number}", x.Sentence) : null;
            return (T)((LessonItem)item with
            {
                Id = part.Id, Check = verdict.Verified ? new(ItemStatus.Verified, ItemCheck.BySource) { Evidence = evidence } : new(ItemStatus.NotProven),
                Serves = objectives is { Count: > 0 } ? objectives.Select(key => keys[key]).ToList() : null
            });
        }
        ScientificClaim Claim(GeneratedStatement x, string kind) => Item(x, new ScientificClaim(kind, Cited(x.Text, x.Source.Source)), x.Objectives);

        var objectives = lesson.Objectives.Select(x => Item(x, new LearningObjective(x.Text))).ToList();
        var prior = lesson.PriorKnowledge.Select(x => Claim(x, ScientificClaim.PriorKnowledge)).ToList();
        var explanations = lesson.Explanations.Select(x => Item(x, new Explanation(Cited(x.Text, x.Source.Source), true), x.Objectives)).ToList();
        var definitions = lesson.Definitions.Select(x => Item(x, new Definition(x.Term, Cited(x.Meaning, x.Source.Source)))).ToList();
        var laws = lesson.Rules.Select(x => Claim(x, ScientificClaim.Law)).ToList();
        var formulas = lesson.Formulas.Select(x => Item(x, new Formula(Cited(x.Expression, x.Source.Source), x.Symbols.Select(y => new TeachingSymbol(y.Symbol, y.Quantity, y.Unit)).ToList()))).ToList();
        var mistakes = lesson.Misconceptions.Select(x => Item(x, new Misconception(x.Wrong, Cited(x.Right, x.Source.Source)))).ToList();
        var diagrams = lesson.Diagrams.Select(x => Item(x, new Diagram(x.Description))).ToList();
        var examples = lesson.Examples.Select(x => Item(x, new WorkedExample(Cited(x.Given.Text, x.Given.Source), x.Question, x.Steps.Select(y => Cited(y.Text, y.Source)).ToList(), Cited(x.Answer.Text, x.Answer.Source)), x.Objectives)).ToList();
        var daily = lesson.Applications.Select(x => Claim(x, ScientificClaim.Application)).ToList();
        var experiments = lesson.Activities.Select(x => Item(x, Activity(x, Cited(x.Conclusion, x.Source.Source), arabic))).ToList();
        var summary = lesson.Summary.Select(x => Claim(x, ScientificClaim.Summary)).ToList();
        // Every lesson has an introduction and a summary. When none of their statements could be kept, nothing new is claimed: the introduction becomes a task,
        // and the summary repeats explanations that stand in the lesson with the same check.
        if (prior.Count == 0) prior.Add(new(ScientificClaim.PriorKnowledge, Say("راجع مع الطلبة ما يعرفونه عن موضوع الدرس.", "Review with the students what they already know about this topic.")) { Id = "prior-task", Check = new(ItemStatus.NotProven) });
        if (summary.Count == 0) summary.AddRange(explanations.Take(2).Select(x => new ScientificClaim(ScientificClaim.Summary, x.Text) { Id = "sum-" + x.Id, Check = x.Check, Serves = x.Serves }));
        // The slides find the homework by this label in the summary, where a written lesson has it too.
        summary.AddRange(lesson.Support.Where(x => x.Kind == GeneratedSupport.Homework).Take(1).Select(x => Item(x, new ScientificClaim(ScientificClaim.Summary, Say("الواجب المنزلي: ", "Homework: ") + x.Text))));

        // The plan: only the tasks. A phase the model left out, or that was left out, keeps the general wording of its strategy.
        string? One(string kind) => lesson.Support.FirstOrDefault(x => x.Kind == kind)?.Text;
        Dictionary<int, string> Tasks(Func<GeneratedPhase, string> role) => lesson.Phases.Where(x => role(x).Length is >= 8 and <= LessonTeachingPlan.MaxAction).ToDictionary(x => x.Phase[0] - 'A', role);
        var check = One(GeneratedSupport.Check);
        LessonPlanText.Fill(plan, "", new(Tasks(x => x.Teacher), Tasks(x => x.Students), null, null, null, check?.Length <= LessonTeachingPlan.MaxCheck ? check : null),
            lesson.PriorKnowledge.Concat(lesson.Explanations).Concat(lesson.Rules).Select(x => x.Text).ToList());

        // The order of the sections, the resources and the levels are ORBIT's own texts around the plan.
        string Heading(string key) => arabic ? TeacherStudioParser.CreateHeadingsArabic[Array.IndexOf(TeacherStudioParser.CreateKeys, key)] : key == "Assessment" ? "Formative assessment" : key;
        string Body(IEnumerable<LessonItem> items) => string.Join('\n', items.Select(x => LessonTextAdapter.Write(x, arabic)));
        var parts = new Dictionary<string, List<LessonItem>>
        {
            ["Objectives"] = [.. objectives], ["Introduction"] = [.. prior], ["Concepts"] = [.. explanations, .. definitions, .. laws, .. formulas, .. mistakes, .. diagrams],
            ["Examples"] = [.. examples, .. daily], ["Summary"] = [.. summary], [LessonTeachingText.Investigation] = [.. experiments]
        };
        var notes = new List<TeachingNote>();
        TeachingNote Note(string kind, string text) { notes.Add(new(kind, text) { Id = "note-" + notes.Count, Check = new(ItemStatus.NotRequired) }); return notes[^1]; }
        if (parts["Examples"].Count == 0) parts["Examples"].Add(Note(TeachingNote.OrbitNote, LessonTeachingText.NoExample(arabic)) with { Saved = LessonTeachingText.NoExample(arabic) });
        if (notes.Count > 0) notes[0] = (TeachingNote)parts["Examples"][0];
        var written = TeacherStudioParser.CreateKeys.Where(x => x != LessonPlanText.Activities)
            .Select(x => new TeacherStudioSection(x, Heading(x), x == "Assessment" ? LessonTeachingText.NoQuestions(arabic) : Body(parts[x]))).Append(new(LessonPlanText.Activities, Heading(LessonPlanText.Activities), "")).ToList();
        // A model writes the materials as one list with commas.
        var resources = One(GeneratedSupport.Resources) is { } list ? string.Join("; ", list.Split([',', '،'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) : null;
        var sections = LessonPlanText.WithPlan(written, plan, arabic, resources, One(GeneratedSupport.ForSupport), One(GeneratedSupport.Extension), Body(experiments));
        var outline = sections.Select(section => section.Key switch
        {
            LessonPlanText.Activities => new LessonSectionOutline(section.Key, section.Heading, [], LessonSectionOutline.FromPlan),
            "Assessment" => new(section.Key, section.Heading, [], LessonSectionOutline.FromQuestions),
            LessonPlanText.Resources or LessonPlanText.Differentiation => new(section.Key, section.Heading, section.Body.Split('\n').Select(line =>
                Note(section.Key == LessonPlanText.Resources ? TeachingNote.Resource : TeachingNote.Support, line.StartsWith("- ", StringComparison.Ordinal) ? line[2..] : line).Id).ToList()),
            _ => new(section.Key, section.Heading, parts[section.Key].Select(x => x.Id).ToList())
        }).ToList();
        var keyList = lesson.Objectives.Select(x => x.Key).ToList();
        return new(new EducationalLesson
        {
            Objectives = objectives, Claims = [.. prior, .. laws, .. daily, .. summary], Explanations = explanations, Definitions = definitions, Formulas = formulas, Examples = examples,
            Misconceptions = mistakes, Diagrams = diagrams, Experiments = experiments, Notes = notes, Outline = outline, Plan = plan
        }, sections, lesson.Questions.Select(x => (keyList.IndexOf(x.Objective) + 1, x)).ToList());
    }

    private static PracticalActivity Activity(GeneratedActivity x, string conclusion, bool arabic) => new(x.Question, x.Prediction, x.Materials, x.Steps,
        x.Independent.Count + x.Dependent.Count + x.Controlled.Count > 0 ? new(x.Independent, x.Dependent, x.Controlled) : null,
        x.ResultsColumns.Count > 0 ? new(x.ResultsColumns.Select(y => new ResultsColumn(y.Name, y.Unit.Length > 0 ? y.Unit : null)).ToList()) : null,
        x.Analysis, x.Conclusion.Length > 0 ? conclusion : "", x.Outcome, LessonTeachingText.SuggestedOrigin(arabic));
}
