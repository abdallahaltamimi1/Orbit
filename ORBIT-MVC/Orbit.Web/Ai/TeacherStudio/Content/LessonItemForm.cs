using Orbit.Web.Ai.TeacherStudio.Model;
using Orbit.Web.Ai.TeacherStudio.Planning;

namespace Orbit.Web.Ai.TeacherStudio.Content;

/// <summary>What the edit dialog sends for one item of a lesson. Only the fields of the chosen kind are read. A field with several entries has one per line.</summary>
public sealed class LessonItemInput
{
    public string? Version { get; set; }
    public string? Part { get; set; }
    /// <summary>The item to replace. Empty adds a new one at the end of the part.</summary>
    public string? ItemId { get; set; }
    public string? Kind { get; set; }
    public string? Text { get; set; }
    public string? Name { get; set; }
    public string? Meaning { get; set; }
    public string? Wrong { get; set; }
    public string? Right { get; set; }
    public string? Symbols { get; set; }
    public string? Given { get; set; }
    public string? Asked { get; set; }
    public string? Steps { get; set; }
    public string? Answer { get; set; }
    public string? Prediction { get; set; }
    public string? Materials { get; set; }
    public string? Independent { get; set; }
    public string? Dependent { get; set; }
    public string? Controlled { get; set; }
    public string? Columns { get; set; }
    public string? Analysis { get; set; }
    public string? Conclusion { get; set; }
    public string? Outcome { get; set; }
}

/// <summary>Between an item of the lesson and the fields of its edit dialog. No model is called; the teacher's words are only trimmed.</summary>
public static class LessonItemForm
{
    public const string Line = "Line", Idea = "Idea", Term = "Term", Law = "Law", Formula = "Formula", Life = "Life", Mistake = "Mistake", Picture = "Picture",
        Example = "Example", Experiment = "Experiment";
    public const int MaxText = 1000;

    /// <summary>What can be added to a part. The first one is the usual choice.</summary>
    public static IReadOnlyList<string> KindsOf(string part) => part switch
    {
        LessonParts.Concepts => [Idea, Term, Law, Formula, Life, Mistake, Picture],
        LessonParts.Examples => [Example, Life, Mistake, Idea],
        LessonParts.Investigation => [Experiment],
        _ => [Line]
    };

    public static string KindOf(LessonItem item) => item switch
    {
        ScientificClaim { Kind: ScientificClaim.Law } => Law, ScientificClaim { Kind: ScientificClaim.Application } => Life, ScientificClaim { Kind: ScientificClaim.Statement } => Idea,
        Explanation => Idea, Definition => Term, Model.Formula => Formula, WorkedExample => Example, Misconception => Mistake, Diagram => Picture, PracticalActivity => Experiment, _ => Line
    };

    /// <summary>The fields of an item for the dialog, without source marks. The names are those of <see cref="LessonItemInput"/> in lower case.</summary>
    public static IReadOnlyDictionary<string, string> Fields(LessonItem item)
    {
        static string List(IEnumerable<string>? items) => string.Join('\n', (items ?? []).Select(Clean));
        (string, string)[] fields = item switch
        {
            LearningObjective x => [("text", x.Text)], ScientificClaim x => [("text", LessonParts.HomeworkText(x.Text))], Explanation x => [("text", x.Text)],
            Diagram x => [("text", x.Description)], TeachingNote x => [("text", x.Text)],
            Definition x => [("name", x.Term), ("meaning", x.Meaning)], Misconception x => [("wrong", x.Wrong), ("right", x.Right)],
            Model.Formula x => [("text", x.Expression), ("symbols", string.Join('\n', x.Symbols.Select(Written)))],
            WorkedExample x => [("given", x.Given), ("asked", x.Asked), ("steps", List(x.Steps)), ("answer", x.Answer)],
            PracticalActivity x => [("text", x.Question), ("prediction", x.Prediction), ("materials", List(x.Materials)), ("steps", List(x.Steps)),
                ("independent", List(x.Variables?.Independent)), ("dependent", List(x.Variables?.Dependent)), ("controlled", List(x.Variables?.Controlled)),
                ("columns", List(x.Results?.Columns.Select(Written))), ("analysis", List(x.Analysis)), ("conclusion", x.Conclusion), ("outcome", x.Outcome)],
            _ => []
        };
        return fields.ToDictionary(x => x.Item1, x => string.Join('\n', x.Item2.Split('\n').Select(Clean)));
    }

    public static string Clean(string text) => TeacherStudioService.WithoutMarkers(text);
    public static string Written(TeachingSymbol x) => $"{x.Symbol} {x.Quantity}" + (x.Unit.Length > 0 ? $" ({x.Unit})" : "");
    private static string Written(ResultsColumn x) => x.Unit is null ? x.Name : $"{x.Name} ({x.Unit})";

    /// <summary>
    /// The item the dialog describes, or the status that says what is missing. A field the teacher did not change keeps its source marks; a changed one is the
    /// teacher's own text and has none.
    /// </summary>
    public static (LessonItem? Item, string Problem) Read(LessonItemInput input, LessonItem? old, string part, bool arabic, bool planned)
    {
        var kind = KindsOf(part).Contains(input.Kind) ? input.Kind! : old is not null ? KindOf(old) : KindsOf(part)[0];
        // The marks stay with a text only while that text is unchanged.
        var known = old is null ? [] : old.Lines().Select(x => x.Text).Concat(Raw(old)).Where(x => x.Length > 0).GroupBy(Clean).ToDictionary(x => x.Key, x => x.First());
        string One(string? text) => LessonParts.Plain(string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))) is var one && known.TryGetValue(one, out var kept) ? kept : one;
        // ORBIT separates the entries of a list with semicolons, so one cannot contain them.
        List<string> Many(string? text, bool list = false) => (text ?? "").Split('\n').Select(x => One(list ? x.Replace(';', ',').Replace('؛', '،').Replace('|', '/') : x)).Where(x => x.Length > 0).ToList();
        List<string> List(string? text) => Many(text, list: true);

        var (main, steps, answer) = (One(input.Text), Many(input.Steps), One(input.Answer));
        LessonItem? item;
        switch (kind)
        {
            case Term:
                var (name, meaning) = (One(input.Name).Replace(':', ' ').Trim(), One(input.Meaning));
                item = name.Length > 1 && meaning.Length > 2 && name.Length < 80 ? new Definition(name, meaning) : null;
                break;
            case Mistake:
                var (wrong, right) = (One(input.Wrong), One(input.Right));
                item = wrong.Length > 0 && right.Length > 0 ? new Misconception(wrong, right) : null;
                break;
            case Formula:
                var symbols = List(input.Symbols).Select(LessonTeachingText.Symbol).ToList();
                if (symbols.Contains(null)) return (null, "SymbolInvalid");
                item = main.Length > 0 ? new Model.Formula(main, symbols.OfType<TeachingSymbol>().ToList()) : null;
                break;
            case Example:
                var (given, asked) = (One(input.Given), One(input.Asked));
                item = given.Length > 0 && asked.Length > 0 && steps.Count > 0 && answer.Length > 0 ? new WorkedExample(given, asked, steps, answer) : null;
                break;
            case Experiment:
                var (independent, dependent, controlled, columns) = (List(input.Independent), List(input.Dependent), List(input.Controlled), List(input.Columns));
                // The table is filled in by the students, so a column with a value in it is refused.
                if (columns.Any(x => !LessonTeachingText.IsColumn(x))) return (null, "ColumnInvalid");
                item = main.Length == 0 || steps.Count < 2 ? null : new PracticalActivity(main, One(input.Prediction), List(input.Materials), steps,
                    independent.Count + dependent.Count + controlled.Count > 0 ? new(independent, dependent, controlled) : null,
                    columns.Count > 0 ? new(columns.Select(x => new ResultsColumn(x)).ToList()) : null, Many(input.Analysis), One(input.Conclusion), One(input.Outcome),
                    (old as PracticalActivity)?.Origin is { Length: > 0 } origin ? origin : LessonTeachingText.SuggestedOrigin(arabic));
                break;
            default:
                item = main.Length < 2 ? null : kind switch
                {
                    Law => new ScientificClaim(ScientificClaim.Law, main), Life => new ScientificClaim(ScientificClaim.Application, main),
                    Picture => new Diagram(main) { Saved = arabic ? "- الرسوم التوضيحية: " + main : null },
                    Idea => new Explanation(main, planned), _ => new TeachingNote(TeachingNote.Other, main)
                };
                break;
        }
        if (item is null) return (null, "ItemIncomplete");
        return item.Lines().Any(x => x.Text.Length > MaxText) ? (null, "ItemTooLong") : (item, "Ok");
    }

    /// <summary>The single texts of an item, where one line of the lesson holds several of them.</summary>
    private static IEnumerable<string> Raw(LessonItem item) => item switch
    {
        ScientificClaim x => [LessonParts.HomeworkText(x.Text)], Definition x => [x.Term, x.Meaning], Diagram x => [x.Description],
        PracticalActivity x => [.. x.Materials, .. x.Variables?.Independent ?? [], .. x.Variables?.Dependent ?? [], .. x.Variables?.Controlled ?? []],
        _ => []
    };
}
