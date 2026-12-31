using System.Text.RegularExpressions;
using Orbit.Web.Ai.TeacherStudio.Planning;

namespace Orbit.Web.Ai.TeacherStudio.Model;

/// <summary>
/// Between the typed lesson and its text sections, in both directions. This is the only place where the model meets labelled lines: older lessons and
/// today's generation arrive as text, and the current pages and documents still read text. Nothing is ever lost: a line that fits no type is kept as
/// it is, and writing a lesson that was read gives the same text back.
/// </summary>
public static class LessonTextAdapter
{
    private static readonly Regex ListMark = new(@"^\s*(?:[-*•–]|\d{1,2}[.)])\s+", RegexOptions.Compiled);
    private static readonly Regex Illustration = new(@"^(?:Illustrations?|الرسوم(?:ات)?(?:\s+التوضيحية)?)\s*[:：]\s*(?<text>.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Unit = new(@"^(?<name>.+?)\s*\((?<unit>[^()]{1,20})\)$", RegexOptions.Compiled);

    internal static string Body(string text) => text.Replace("\r", "").Trim();

    // ---- Text to model -------------------------------------------------------------------------------------------------------------------

    /// <summary>The items of a lesson's text. Their ids are temporary and nothing is said about their checks yet; <see cref="LessonRevision"/> gives both.</summary>
    internal static EducationalLesson Read(IReadOnlyList<TeacherStudioSection> sections, TeacherAssessment assessment, LessonTeachingPlan? plan, bool arabic)
    {
        var items = new List<LessonItem>();
        var outline = new List<LessonSectionOutline>();
        foreach (var section in sections)
        {
            var body = Body(section.Body);
            var from = plan is not null && section.Key == LessonPlanText.Activities && body == LessonPlanText.Write(plan, arabic) ? LessonSectionOutline.FromPlan
                : plan is not null && section.Key == "Assessment" && body == QuestionText(assessment, arabic) ? LessonSectionOutline.FromQuestions : LessonSectionOutline.FromItems;
            var ids = new List<string>();
            if (from == LessonSectionOutline.FromItems)
                foreach (var (item, lines) in ReadSection(section with { Body = body }, arabic))
                {
                    if (item is null) { ids.Add(""); continue; }
                    var saved = string.Join('\n', lines);
                    var placed = item with { Id = "new-" + items.Count, Saved = Standard(item, arabic) == saved ? null : saved };
                    items.Add(placed);
                    ids.Add(placed.Id);
                }
            var part = new LessonSectionOutline(section.Key, section.Heading, ids, from);
            outline.Add(from == LessonSectionOutline.FromItems && Join(part, items.ToDictionary(x => x.Id), arabic) != body ? part with { Saved = body } : part);
        }
        List<T> All<T>() where T : LessonItem => items.OfType<T>().ToList();
        return new EducationalLesson
        {
            Objectives = All<LearningObjective>(), Claims = All<ScientificClaim>(), Explanations = All<Explanation>(), Definitions = All<Definition>(), Formulas = All<Formula>(),
            Examples = All<WorkedExample>(), Misconceptions = All<Misconception>(), Diagrams = All<Diagram>(), Experiments = All<PracticalActivity>(), Notes = All<TeachingNote>(),
            Outline = outline, Plan = plan
        };
    }

    private static IEnumerable<(LessonItem? Item, string[] Lines)> ReadSection(TeacherStudioSection section, bool arabic)
    {
        if (LessonTeachingText.IsTeacherNote(section)) return [(new TeachingNote(TeachingNote.OrbitNote, section.Body), [section.Body])];
        if (section.Key == LessonTeachingText.Investigation && Experiment(section.Body) is { } experiment) return [(experiment, [section.Body])];
        var lines = section.Body.Split('\n');
        return section.Key is "Concepts" or "Examples" ? Teaching(lines) : lines.Select(line => ((LessonItem?)Line(section, line), new[] { line }));
    }

    private static string Text(string line) => ListMark.Replace(line, "").Trim();

    private static LessonItem? Line(TeacherStudioSection section, string line)
    {
        var text = Text(line);
        if (text.Length == 0) return null;
        return section.Key switch
        {
            // The same rule as the numbers of the objectives, so the first objective here is objective 1 everywhere.
            "Objectives" when PreparationFromLesson.Objectives([section with { Body = line }]).Count == 1 => new LearningObjective(text),
            "Introduction" => new ScientificClaim(ScientificClaim.PriorKnowledge, text),
            "Summary" => new ScientificClaim(ScientificClaim.Summary, text),
            LessonPlanText.Activities or LessonTeachingText.Investigation => new TeachingNote(TeachingNote.Activity, text),
            LessonPlanText.Resources => new TeachingNote(TeachingNote.Resource, text),
            LessonPlanText.Differentiation => new TeachingNote(TeachingNote.Support, text),
            "Assessment" => new TeachingNote(TeachingNote.AssessmentText, text),
            _ => new TeachingNote(TeachingNote.Other, text)
        };
    }

    /// <summary>The teaching text: one item per line, except where lines belong together (a relation and its symbols, a mistake and its correction, a worked example).</summary>
    private static IEnumerable<(LessonItem? Item, string[] Lines)> Teaching(string[] lines)
    {
        var read = lines.Select(LessonTeachingText.Labelled).ToList();
        for (var i = 0; i < lines.Length;)
        {
            var (start, value) = (i, read[i].Value);
            bool Next(string key) => i < lines.Length && read[i].Key == key && read[i].Value.Length > 0;
            LessonItem? item;
            i++;
            switch (value.Length == 0 ? null : read[start].Key)
            {
                case "Idea": item = new Explanation(value, true); break;
                case "Law": item = new ScientificClaim(ScientificClaim.Law, value); break;
                case "Life": item = new ScientificClaim(ScientificClaim.Application, value); break;
                case "Correction": item = new ScientificClaim(ScientificClaim.Statement, value); break;
                case "Term": item = LessonTeachingText.Term(value) is { } term ? new Definition(term.Name, term.Meaning) : new Explanation(value, false); break;
                case "Symbols": item = new Formula("", Symbols(value)); break;
                case "Formula":
                    item = new Formula(value, Next("Symbols") ? Symbols(read[i++].Value) : []);
                    break;
                case "Mistake":
                    item = new Misconception(value, Next("Correction") ? read[i++].Value : "");
                    break;
                case "Given":
                    while (Next("Given") || Next("Find") || Next("Step") || Next("Answer"))
                    {
                        if (read[i].Key == "Given" && read[i - 1].Key != "Given") break;
                        i++;
                    }
                    var part = read[start..i];
                    string Joined(string key) => string.Join(' ', part.Where(x => x.Key == key).Select(x => x.Value));
                    item = new WorkedExample(Joined("Given"), Joined("Find"), part.Where(x => x.Key == "Step").Select(x => x.Value).ToList(), Joined("Answer"));
                    break;
                default:
                    var text = Text(lines[start]);
                    item = text.Length == 0 ? null : Illustration.Match(text) is { Success: true } picture ? new Diagram(picture.Groups["text"].Value) : new Explanation(text, false);
                    break;
            }
            yield return (item, lines[start..i]);
        }
    }

    private static List<TeachingSymbol> Symbols(string text) => LessonTeachingText.Items(text).Select(LessonTeachingText.Symbol).OfType<TeachingSymbol>().ToList();

    /// <summary>The practical activity, or null when it has no question or no steps. Its lines then stay plain lines.</summary>
    private static PracticalActivity? Experiment(string body)
    {
        var lines = LessonTeachingText.Read(body);
        List<string> All(string key) => lines.Where(x => x.Key == key).Select(x => x.Text.Trim()).ToList();
        List<string> List(string key) => All(key).SelectMany(LessonTeachingText.Items).ToList();
        string One(string key) => string.Join(' ', All(key));
        if (One("Question").Length == 0 || All("Step").Count == 0) return null;
        var variables = new ActivityVariables(List("Independent"), List("Dependent"), List("Controlled"));
        var columns = List("Table").Where(LessonTeachingText.IsColumn).Select(x => Unit.Match(x) is { Success: true } named ? new ResultsColumn(named.Groups["name"].Value, named.Groups["unit"].Value) : new ResultsColumn(x)).ToList();
        return new(One("Question"), One("Prediction"), List("Materials"), All("Step"),
            variables.Independent.Count + variables.Dependent.Count + variables.Controlled.Count > 0 ? variables : null, columns.Count > 0 ? new(columns) : null,
            All("Analysis"), One("Conclusion"), One("Outcome"), One("Origin"));
    }

    // ---- Model to text -------------------------------------------------------------------------------------------------------------------

    /// <summary>The lesson's sections, written from its items, its plan and its questions.</summary>
    public static IReadOnlyList<TeacherStudioSection> Write(EducationalLesson lesson)
    {
        var arabic = lesson.Profile.Language == "ar";
        var items = lesson.Items().ToDictionary(x => x.Id);
        var questions = new TeacherAssessment { Questions = lesson.Assessment.Select(x => x.Question).OfType<TeacherQuestion>().ToList() };
        return lesson.Outline.Select(x => new TeacherStudioSection(x.Key, x.Heading, x.From switch
        {
            LessonSectionOutline.FromPlan when lesson.Plan is not null => LessonPlanText.Write(lesson.Plan, arabic),
            LessonSectionOutline.FromQuestions => QuestionText(questions, arabic),
            _ => Join(x, items, arabic)
        })).ToList();
    }

    /// <summary>One item as it stands in the lesson's text.</summary>
    public static string Write(LessonItem item, bool arabic) => item.Saved ?? Standard(item, arabic);

    private static string Standard(LessonItem item, bool arabic) =>
        string.Join('\n', item.Lines().Select(x => x.Label is null ? "- " + x.Text : LessonTeachingText.Line(x.Label, x.Text, arabic)));

    private static string Join(LessonSectionOutline section, IReadOnlyDictionary<string, LessonItem> items, bool arabic) =>
        section.Saved ?? string.Join('\n', section.Items.Select(id => id.Length == 0 ? "" : Write(items[id], arabic)));

    /// <summary>The Assessment section of a planned lesson: its confirmed questions, or the note that there are none yet.</summary>
    internal static string QuestionText(TeacherAssessment assessment, bool arabic) =>
        assessment.Confirmed().LessonSection(arabic, TeacherStudioParser.MaxNumberedSectionLength) is { Length: > 0 } text ? text : LessonTeachingText.NoQuestions(arabic);
}
