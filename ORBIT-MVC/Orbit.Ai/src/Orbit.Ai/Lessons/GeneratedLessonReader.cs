using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Orbit.Ai.Text;

namespace Orbit.Ai.Lessons;

/// <summary>What was read from an answer.</summary>
/// <param name="Lesson">Null when the answer cannot be used at all; <paramref name="Failure"/> then says why.</param>
/// <param name="Problems">Parts with a wrong structure. They are still in the lesson, so they can be corrected under their id, unless they could not be read.</param>
public sealed record LessonReading(GeneratedLesson? Lesson, IReadOnlyList<ItemProblem> Problems, string? Failure = null)
{
    public const string NotJson = "NotJson", WrongShape = "WrongShape", Incomplete = "Incomplete", TopicNotCovered = "TopicNotCovered";
}

/// <summary>
/// Turns a model's JSON into typed parts and checks its structure. It trusts nothing, also from a provider that enforces the schema: types, required
/// fields, counts, lengths, objective keys, source numbers and answer keys are all checked again here. Ids are given here and never read from the model.
/// A field ORBIT did not ask for ("verified": true) has no place to go and is dropped. JSON is never repaired: what cannot be read is not used.
/// </summary>
public static partial class GeneratedLessonReader
{
    private const int MaxStatement = 700, MaxTask = 500, MaxShort = 300, MaxQuote = 600, MaxJson = 60000;

    /// <summary>One list of the lesson: its JSON name, the start of its ids, how many parts a lesson can hold, and how one part is read.</summary>
    private sealed record ListRule(string Name, string Prefix, int Max, Func<JsonElement, GeneratedItem?> Read);
    private static ListRule List<T>(string name, string prefix, int max, Func<T, T>? then = null) where T : GeneratedItem =>
        new(name, prefix, max, json => json.Deserialize<T>(Json) is { } item ? then?.Invoke(item) ?? item : null);
    private static ListRule Statements(string name, string prefix, int max, string kind) => List<GeneratedStatement>(name, prefix, max, x => x with { Kind = kind });

    private static readonly ListRule[] Lists =
    [
        List<GeneratedObjective>("objectives", "obj", 5), Statements("priorKnowledge", "prior", 4, "Prior"), Statements("explanations", "exp", 8, "Idea"),
        List<GeneratedDefinition>("definitions", "def", 8), Statements("rules", "rule", 4, "Law"), List<GeneratedFormula>("formulas", "formula", 4), List<GeneratedExample>("examples", "example", 3),
        List<GeneratedMisconception>("misconceptions", "mistake", 3), Statements("applications", "app", 3, "Life"), List<GeneratedDiagram>("diagrams", "diagram", 3),
        List<GeneratedActivity>("activities", "experiment", 1), List<GeneratedPhase>("phases", "phase", 10), List<GeneratedSupport>("support", "support", 6), Statements("summary", "sum", 5, "Summary"),
        List<GeneratedQuestion>("questions", "q", 8)
    ];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        // A missing or null field is an error of that part, not an empty value that slips through.
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true, NumberHandling = JsonNumberHandling.Strict, Converters = { new CleanText() }
    };

    /// <summary>The name of the list a part belongs to, from its id.</summary>
    public static string ListOf(string id) => Lists.First(x => id.StartsWith(x.Prefix + "-", StringComparison.Ordinal)).Name;

    /// <summary>One line of plain text. Source markers a model wrote into a text are removed: only the source number counts.</summary>
    private sealed partial class CleanText : JsonConverter<string>
    {
        [GeneratedRegex(@"\s*\[S\d+(?:\s*[,،;]\s*S?\d+)*\]|\*\*")] private static partial Regex Marks();
        [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
        // A list mark, or a separator that was left in front of the text.
        [GeneratedRegex(@"^(?:(?:[-*•–]|\d{1,2}[.)])\s+|[:：،؛,;]\s*|\.\s*(?=\p{L}))+")] private static partial Regex LooseStart();
        public override string? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.TokenType == JsonTokenType.String
            ? LooseStart().Replace(Spaces().Replace(Marks().Replace(reader.GetString()!, ""), " ").Trim(), "") : throw new JsonException("text expected");
        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
    }

    [GeneratedRegex(@"^```(?:json)?\s*|\s*```$")] private static partial Regex Fence();

    /// <summary>The answer as a JSON object, or null. Only a code fence around the whole answer is taken off.</summary>
    private static JsonDocument? Parse(string text)
    {
        if (text.Length > MaxJson) return null;
        try
        {
            var document = JsonDocument.Parse(Fence().Replace(text.Trim(), ""));
            if (document.RootElement.ValueKind == JsonValueKind.Object) return document;
            document.Dispose();
        }
        catch (JsonException) { }
        return null;
    }

    /// <summary>Reads a whole lesson.</summary>
    /// <param name="sources">How many sources the model was given.</param>
    public static LessonReading Read(string text, int sources)
    {
        using var document = Parse(text);
        if (document is null) return new(null, [], LessonReading.NotJson);
        var root = document.RootElement;
        if (!root.TryGetProperty("sourcesCoverTopic", out var covers) || covers.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return new(null, [], LessonReading.WrongShape);
        if (covers.ValueKind == JsonValueKind.False) return new(null, [], LessonReading.TopicNotCovered);

        var problems = new List<ItemProblem>();
        var items = new List<GeneratedItem>();
        foreach (var list in Lists)
        {
            if (!root.TryGetProperty(list.Name, out var array) || array.ValueKind != JsonValueKind.Array) return new(null, [], LessonReading.WrongShape);
            var number = 0;
            foreach (var json in array.EnumerateArray())
            {
                var id = $"{list.Prefix}-{++number}";
                // What a lesson cannot hold is not used, and the caller is told.
                if (number > list.Max) { problems.Add(new(id, LessonRule.TooLong, $"a lesson holds at most {list.Max} {list.Name}; this one was not used")); continue; }
                if (One(list, json) is { } item) items.Add(item with { Id = id });
                else problems.Add(new(id, LessonRule.Malformed, $"a part of {list.Name} has a missing field or a wrong type"));
            }
        }
        var lesson = Collect(items);
        (lesson, var links) = Link(lesson);
        problems.AddRange(links);
        problems.AddRange(lesson.Items().SelectMany(x => Structure(x, sources, lesson)));
        return lesson.Objectives.Count == 0 || lesson.Explanations.Count == 0 ? new(null, problems, LessonReading.Incomplete) : new(lesson, problems);
    }

    /// <summary>
    /// The corrected parts of a correction answer, by id. Only a part that was asked for, in its own list and with a sound structure, is returned; everything
    /// else in the answer is ignored, so a correction can never change a part that was already accepted.
    /// </summary>
    public static IReadOnlyDictionary<string, GeneratedItem> ReadCorrection(string text, GeneratedLesson lesson, IReadOnlySet<string> asked, int sources)
    {
        var corrected = new Dictionary<string, GeneratedItem>();
        using var document = Parse(text);
        if (document is null) return corrected;
        foreach (var list in Lists)
        {
            if (!document.RootElement.TryGetProperty(list.Name, out var array) || array.ValueKind != JsonValueKind.Array) continue;
            foreach (var json in array.EnumerateArray())
            {
                if (json.ValueKind != JsonValueKind.Object || !json.TryGetProperty(LessonSchema.IdProperty, out var name) || name.ValueKind != JsonValueKind.String) continue;
                var id = name.GetString()!;
                if (!asked.Contains(id) || corrected.ContainsKey(id) || !id.StartsWith(list.Prefix + "-", StringComparison.Ordinal) || One(list, json) is not { } item) continue;
                item = item with { Id = id };
                // An objective keeps its key, and a phase its place: other parts refer to them.
                item = (item, lesson.Items().FirstOrDefault(x => x.Id == id)) switch
                {
                    (GeneratedObjective now, GeneratedObjective before) => now with { Key = before.Key },
                    (GeneratedPhase now, GeneratedPhase before) => now with { Phase = before.Phase },
                    _ => item
                };
                if (!Structure(item, sources, lesson).Any()) corrected[id] = item;
            }
        }
        return corrected;
    }

    private static GeneratedItem? One(ListRule list, JsonElement json)
    {
        try { return json.ValueKind == JsonValueKind.Object ? Clean(list.Read(json)) : null; }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException) { return null; }
    }

    /// <summary>
    /// A model that writes a list of texts like the list of objects next to it leaves pieces of JSON in it: "source", "}, {", ".text". They are the form of
    /// the answer and never content.
    /// </summary>
    private static readonly HashSet<string> FieldNames = new(StringComparer.OrdinalIgnoreCase) { "text", "source", "quote", "step", "steps", "name", "unit" };
    private static List<string> Texts(IReadOnlyList<string> list) => list.Where(x => x.Any(char.IsLetterOrDigit) && !FieldNames.Contains(x.Trim('.', ',', ':', '{', '}', '[', ']', '"', '\'', ' '))).ToList();
    private static GeneratedItem? Clean(GeneratedItem? item) => item is GeneratedActivity x
        ? x with { Steps = Texts(x.Steps), Materials = Texts(x.Materials), Analysis = Texts(x.Analysis), Independent = Texts(x.Independent), Dependent = Texts(x.Dependent), Controlled = Texts(x.Controlled) } : item;

    private static GeneratedLesson Collect(List<GeneratedItem> items)
    {
        List<T> All<T>() where T : GeneratedItem => items.OfType<T>().ToList();
        List<GeneratedStatement> Of(string kind) => items.OfType<GeneratedStatement>().Where(x => x.Kind == kind).ToList();
        return new()
        {
            Objectives = All<GeneratedObjective>(), PriorKnowledge = Of("Prior"), Explanations = Of("Idea"), Definitions = All<GeneratedDefinition>(), Rules = Of("Law"), Formulas = All<GeneratedFormula>(),
            Examples = All<GeneratedExample>(), Misconceptions = All<GeneratedMisconception>(), Applications = Of("Life"), Diagrams = All<GeneratedDiagram>(), Activities = All<GeneratedActivity>(),
            Phases = All<GeneratedPhase>(), Support = All<GeneratedSupport>(), Summary = Of("Summary"), Questions = All<GeneratedQuestion>()
        };
    }

    internal static string Letters(string text) => new(ArabicText.Normalize(text).Where(char.IsLetterOrDigit).ToArray());

    /// <summary>
    /// The relations between the parts. Two objectives with one key would make every reference to it a guess, so the second one gets no references. A part
    /// that is there twice is kept once. A statement's link to an objective that does not exist is dropped; a question without its objective is a problem.
    /// </summary>
    private static (GeneratedLesson, List<ItemProblem>) Link(GeneratedLesson lesson)
    {
        var problems = new List<ItemProblem>();
        var keys = new HashSet<string>();
        var said = new HashSet<string>();
        IReadOnlyList<string> Known(IReadOnlyList<string> named) => named.Where(keys.Contains).Distinct().ToList();
        foreach (var objective in lesson.Objectives)
            if (!keys.Add(objective.Key)) problems.Add(new(objective.Id, LessonRule.Duplicate, "two objectives have the same key"));
        var phases = new HashSet<string>();
        return (lesson.Select(item => item switch
        {
            GeneratedStatement x => said.Add(x.Kind + Letters(x.Text)) || x.Text.Length == 0 ? x with { Objectives = Known(x.Objectives) } : null,
            GeneratedExample x => x with { Objectives = Known(x.Objectives) },
            GeneratedPhase x => phases.Add(x.Phase) ? x : null,
            // A hint that says the answer is no hint.
            GeneratedQuestion x => x with
            {
                // The key in the words of its option, so a full stop more or less does not matter later.
                Answer = x.Kind == GeneratedQuestion.Choice && x.Options.Where(y => Letters(y) == Letters(x.Answer)).ToList() is [var option] ? option : x.Answer,
                Hint = Letters(x.Answer) is { Length: > 0 } key && Letters(x.Hint).Contains(key, StringComparison.Ordinal) ? "" : x.Hint
            },
            _ => item
        }), problems);
    }

    /// <summary>What is wrong with the structure of one part.</summary>
    private static IEnumerable<ItemProblem> Structure(GeneratedItem item, int sources, GeneratedLesson lesson)
    {
        ItemProblem Problem(string rule, string detail) => new(item.Id, rule, detail);
        (string Name, string Text, int Max)[] texts = item switch
        {
            GeneratedObjective x => [("key", x.Key, 20), ("text", x.Text, MaxShort)],
            GeneratedStatement x => [("text", x.Text, MaxStatement)],
            GeneratedDefinition x => [("term", x.Term, 70), ("meaning", x.Meaning, MaxStatement)],
            GeneratedFormula x => [("expression", x.Expression, 120), .. x.Symbols.Select(y => ("symbol", y.Symbol, 12)), .. x.Symbols.Select(y => ("quantity", y.Quantity, 60))],
            GeneratedExample x => [("given", x.Given.Text, MaxStatement), ("question", x.Question, MaxShort), .. x.Steps.Select(y => ("step", y.Text, MaxTask)), ("answer", x.Answer.Text, MaxTask)],
            GeneratedMisconception x => [("wrong", x.Wrong, MaxTask), ("right", x.Right, MaxTask)],
            GeneratedDiagram x => [("description", x.Description, MaxTask)],
            GeneratedActivity x => [("question", x.Question, MaxShort), .. x.Steps.Select(y => ("step", y, MaxTask)), .. x.Materials.Select(y => ("material", y, 120)), .. x.Analysis.Select(y => ("analysis", y, MaxShort)),
                .. x.ResultsColumns.Select(y => ("column name", y.Name, 60)), .. x.Independent.Concat(x.Dependent).Concat(x.Controlled).Select(y => ("variable", y, 80))],
            GeneratedPhase x => [("teacher", x.Teacher, MaxTask), ("students", x.Students, MaxTask)],
            GeneratedSupport x => [("text", x.Text, 400)],
            GeneratedQuestion x => [("prompt", x.Prompt, MaxShort), ("answer", x.Answer, 200), .. x.Kind == GeneratedQuestion.Choice ? x.Options.Select(y => ("option", y, 200)) : []],
            _ => []
        };
        foreach (var (name, text, max) in texts)
            if (!text.Any(char.IsLetterOrDigit)) { yield return Problem(LessonRule.Empty, $"the field '{name}' is empty"); yield break; }
            else if (text.Length > max) { yield return Problem(LessonRule.TooLong, $"the field '{name}' is longer than {max} characters"); yield break; }

        int[] cited = item switch { GeneratedExample x => [x.Source.Source, x.Given.Source, x.Answer.Source, .. x.Steps.Select(y => y.Source)], _ => item.Evidence is { } quote ? [quote.Source] : [] };
        if (cited.Any(x => x < 0 || x > sources)) yield return Problem(LessonRule.UnknownSource, $"the source number must be 1 to {sources}, or 0 when no source says it");
        if (item.Evidence?.Quote.Length > MaxQuote) yield return Problem(LessonRule.TooLong, "the quote must be one sentence");
        switch (item)
        {
            case GeneratedExample { Steps.Count: 0 }: yield return Problem(LessonRule.Empty, "a worked example needs its steps"); break;
            case GeneratedActivity { Steps.Count: < 2 }: yield return Problem(LessonRule.Empty, "a practical activity needs all its steps, each as one plain text in the list"); break;
            case GeneratedQuestion q:
                if (lesson.Objectives.All(x => x.Key != q.Objective)) yield return Problem(LessonRule.UnknownObjective, "'objective' must be the key of one objective: " + string.Join(", ", lesson.Objectives.Select(x => x.Key)));
                if (q.Kind is not (GeneratedQuestion.Choice or GeneratedQuestion.Short)) yield return Problem(LessonRule.BadKey, "'kind' must be MC or SHORT");
                else if (q.Kind == GeneratedQuestion.Choice && (q.Options.Count != 3 || q.Options.Select(Letters).Distinct().Count() != 3 || q.Options.Count(x => Letters(x) == Letters(q.Answer)) != 1))
                    yield return Problem(LessonRule.BadKey, "an MC question needs three different options, and 'answer' must be exactly one of them");
                break;
        }
    }
}
