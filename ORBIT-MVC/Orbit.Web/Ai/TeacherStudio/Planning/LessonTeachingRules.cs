using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Lessons;
using Orbit.Ai.Rag;
using Orbit.Ai.Text;
using Orbit.Ai.Validation;

namespace Orbit.Web.Ai.TeacherStudio.Planning;

/// <summary>
/// What makes generated parts usable in a classroom, on top of the engine's source checks: no answer is given away, measurements have a table, and an
/// activity is about its own question. They know the plan of the lesson and nothing about its subject. The word comparisons are the ones that the text of
/// a lesson already gets (<see cref="LessonTeachingText"/>), so a typed and a written lesson are judged alike.
/// </summary>
public sealed class LessonTeachingRules(LessonTeachingPlan plan) : ILessonRules
{
    // "Measure the length", "record the reading": the students take values, so they need somewhere to write them.
    private static readonly Regex Measuring = new(@"(?<!\p{L})(?:[وف]?(?:قس|قيسوا|نقيس|يقيس\p{L}*|زن|سجل|سجلوا|يسجل\p{L}*|دون|دونوا)|measure|weigh|record|time)(?!\p{L})", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Values = new(@"(?<!\p{L})(?:ال|لل|بال)?(?:قراء\p{L}*|قيم\p{L}*|طول\p{L}*|كتل\p{L}*|حجم\p{L}*|زمن\p{L}*|درج\p{L}*|قياس\p{L}*|مسافه|سرعه|reading\w*|value\w*|length\w*|mass\w*|volume\w*|time\w*|temperature\w*|distance\w*|measurement\w*)(?!\p{L})", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static bool Measures(GeneratedActivity x) =>
        x.Measures || x.Independent.Count + x.Dependent.Count + x.ResultsColumns.Count > 0 || TakesValues(x.Steps);

    /// <summary>Whether a step tells the students to measure or to write down a value.</summary>
    internal static bool TakesValues(IEnumerable<string> steps) => steps.Select(ArabicText.Normalize).Any(y => Measuring.IsMatch(y) && (Values.IsMatch(y) || SchoolQuantities.Read(y).Any(z => z.Unit.Length > 0)));

    private static ClassInvestigation Work(GeneratedActivity x) => new(x.Question, x.Prediction, x.Materials, x.Steps, x.Independent, x.Dependent, x.Controlled,
        x.ResultsColumns.Select(y => y.Name).ToList(), x.Analysis, x.Conclusion, x.Outcome, true);

    private static ActivityMeasurements Table(GeneratedActivity x) => ActivityMeasurements.Of(x.Independent, x.Dependent, x.Controlled, x.ResultsColumns.Select(y => (y.Name, y.Unit.Length > 0 ? y.Unit : (string?)null)));

    // ---- What ORBIT completes itself -----------------------------------------------------------------------------------------------------------

    /// <summary>Nothing here adds a fact: an empty column for a variable the activity names, a question made from its variables, a clearer question form.</summary>
    public GeneratedLesson Complete(GeneratedLesson lesson, bool arabic) => lesson.Select(item => item switch
    {
        GeneratedActivity x => Aligned(x, arabic),
        GeneratedExample x when LessonTeachingText.Usable(x.Given.Text, x.Question, x.Steps.Select(y => y.Text).ToList(), x.Answer.Text, arabic) is { } usable =>
            usable.Find == x.Question && usable.Steps.Count == x.Steps.Count ? x : x with { Question = usable.Find, Steps = x.Steps.Where(y => usable.Steps.Contains(y.Text)).ToList() },
        // A question is only a proposal. One that holds its own answer is written again later, for the same objective.
        GeneratedQuestion x when LessonTeachingText.GivesAnswer(TeacherKeyCheck.WithoutQuoted(x.Prompt), x.Answer) => null,
        GeneratedStatement x when LessonTeachingText.SaysMissing(x.Text) => null,
        GeneratedDefinition x when LessonTeachingText.SaysMissing(x.Meaning) => null,
        GeneratedSupport x when LessonTeachingText.SaysMissing(x.Text) => null,
        GeneratedDiagram x when LessonTeachingText.SaysMissing(x.Description) => null,
        _ => item
    });

    private GeneratedActivity Aligned(GeneratedActivity work, bool arabic)
    {
        static List<string> Said(IEnumerable<string> texts) => texts.Select(x => x.TrimEnd('.', ' ')).Where(x => x.Any(char.IsLetterOrDigit) && !LessonTeachingText.SaysMissing(x)).ToList();
        work = work with
        {
            Materials = Said(work.Materials), Independent = Said(work.Independent), Dependent = Said(work.Dependent), Controlled = Said(work.Controlled),
            // A column that already holds a value would be an invented result.
            ResultsColumns = work.ResultsColumns.Where(x => LessonTeachingText.IsColumn(x.Name)).ToList(),
            Prediction = plan.Predicts ? work.Prediction : ""
        };
        // An activity that only observes has no variables, and nothing is added to it.
        if (work.Independent.Count + work.Dependent.Count > 0) work = work with { ResultsColumns = Table(work).Completed(6).Select(x => new GeneratedColumn(x.Name, x.Unit ?? "")).ToList() };
        if (work.Independent.Count == 0 || work.Dependent.Count == 0) return work;
        var (changed, measured) = (string.Join(arabic ? "، " : ", ", work.Independent), string.Join(arabic ? "، " : ", ", work.Dependent));
        return work with
        {
            Prediction = plan.Predicts && work.Prediction.Length == 0 ? LessonTeachingText.PredictionQuestion(changed, measured, arabic) : work.Prediction,
            Analysis = work.Analysis.Any(x => LessonTeachingText.Names(x, work.Independent) || LessonTeachingText.Names(x, work.Dependent)) ? work.Analysis
                : [.. work.Analysis, LessonTeachingText.RelationQuestion(changed, measured, arabic)]
        };
    }

    // ---- What has to be corrected ----------------------------------------------------------------------------------------------------------------

    public IReadOnlyList<ItemProblem> Check(GeneratedLesson lesson, bool arabic) =>
        [.. lesson.Examples.SelectMany(x => Example(x, arabic)), .. lesson.Activities.SelectMany(Activity), .. lesson.Phases.SelectMany(x => Phase(x, lesson))];

    private static IEnumerable<ItemProblem> Example(GeneratedExample x, bool arabic)
    {
        var steps = x.Steps.Select(y => y.Text).ToList();
        if (LessonTeachingText.GivesAnswer(x.Given.Text, x.Answer.Text) || AnswerLeak.InSituation(x.Given.Text, x.Question, steps, x.Answer.Text))
            yield return new(x.Id, LessonRule.AnswerLeak, "'given' already says the answer; leave the result out of 'given' and keep only what is known at the start. The example must use a rule or an idea of the lesson, not repeat a text", Text: x.Given.Text);
        else if (!WorkedAnswer.ShowsCalculation(x.Given.Text, x.Question, steps, x.Answer.Text))
            yield return new(x.Id, LessonRule.NoCalculation, "'answer' is a calculated number, but 'steps' do not calculate it; write the relation, then the values with their units, then the result that 'answer' gives", Text: x.Answer.Text);
        else if (LessonTeachingText.Usable(x.Given.Text, x.Question, steps, x.Answer.Text, arabic) is null)
            yield return new(x.Id, LessonRule.UnclearExample, "the example cannot be worked out as it is: 'question' must be one clear question, and 'steps' must use the values of 'given' and lead to 'answer'", Text: x.Question);
    }

    private static IEnumerable<ItemProblem> Activity(GeneratedActivity x)
    {
        if (x.Conclusion.Length > 0)
        {
            if (LessonTeachingText.GivesAnswer(x.Question, x.Conclusion))
                yield return new(x.Id, LessonRule.AnswerLeak, "'question' already says the conclusion; ask it so that the students find it out", Text: x.Question);
            if (x.Prediction.Length > 0 && LessonTeachingText.GivesAnswer(x.Prediction, x.Conclusion))
                yield return new(x.Id, LessonRule.AnswerLeak, "'prediction' already says the conclusion; ask what the students expect", "Prediction", Text: x.Prediction);
        }
        if (LessonTeachingText.Gaps(Work(x)).Contains("Procedure"))
            yield return new(x.Id, LessonRule.IncompleteActivity, "the students cannot do this activity: 'steps' needs at least two different instructions, never a copied example, a question or the conclusion", Blocks: false, Text: x.Question);
        if (Measures(x) && (x.Independent.Count == 0 || x.Dependent.Count == 0 || x.ResultsColumns.Count < 2))
            yield return new(x.Id, LessonRule.NoResultsTable, "the students measure, so 'measures' is true and 'independent', 'dependent' and at least two empty 'resultsColumns' are needed", Blocks: false, Text: x.Question);
        else if (Measures(x))
        {
            var table = Table(x);
            foreach (var missing in table.WithoutColumn)
                yield return new(x.Id, LessonRule.NoResultsTable, $"variable {missing.Id} '{missing.Name}' has no column in 'resultsColumns'; add an empty one for it, or name only variables that are recorded (at most 6 columns)", Blocks: false, Text: missing.Name);
            foreach (var measured in table.MeasuredWithoutColumn(x.Steps))
                yield return new(x.Id, LessonRule.NoResultsTable, $"a step measures '{measured}' and no column of 'resultsColumns' is for it", Blocks: false, Text: measured);
            foreach (var (column, quantity) in table.WrongUnits)
                yield return new(x.Id, LessonRule.ActivityMismatch, $"the column '{column.Name}' is in {column.Unit}, but variable {quantity.Id} '{quantity.Name}' is in {quantity.Unit}", Blocks: false, Text: column.Name);
            if (!LessonTeachingText.Names(string.Join(' ', [.. x.Steps, .. x.Analysis]), x.Dependent))
                yield return new(x.Id, LessonRule.ActivityMismatch, "no step or analysis question is about the dependent variable, so it is never measured", Blocks: false, Text: x.Question);
        }
        foreach (var part in LessonTeachingText.Mismatches(Work(x)).Where(y => y != "Conclusion"))
            yield return new(x.Id, LessonRule.ActivityMismatch, part switch
            {
                "Answer" => "the steps cannot answer 'question'; ask what these steps can answer",
                "Question" => "'question' names neither the independent nor the dependent variable",
                "Steps" => "no step changes the independent variable",
                _ => "a controlled variable is also the independent variable"
            }, Blocks: false, Text: x.Question);
    }

    /// <summary>In a lesson that investigates first, the phases before it may not say what the students are to find out.</summary>
    private IEnumerable<ItemProblem> Phase(GeneratedPhase x, GeneratedLesson lesson)
    {
        if (!plan.InvestigatesFirst || x.Phase is not [var letter] || letter - 'A' is var at && (at < 0 || at >= plan.Phases.Count || plan.Phases[at].Stage != LessonTeachingPlan.Stages[0])) yield break;
        var found = lesson.Rules.Select(y => y.Text).Concat(lesson.Definitions.Select(y => y.Meaning)).Concat(lesson.Activities.Select(y => y.Conclusion)).Where(y => y.Length > 0);
        if (found.FirstOrDefault(y => LessonTeachingText.GivesAnswer(x.Teacher + " " + x.Students, y)) is not null)
            yield return new(x.Id, LessonRule.AnswerLeak, "this phase comes before the investigation and already says the rule or the definition", Text: x.Teacher);
    }
}
