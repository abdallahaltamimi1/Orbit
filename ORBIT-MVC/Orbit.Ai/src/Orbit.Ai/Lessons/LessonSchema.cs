using System.Text.Json.Nodes;
using Orbit.Ai.Abstractions;

namespace Orbit.Ai.Lessons;

/// <summary>
/// The JSON schema of <see cref="GeneratedLesson"/>. It only uses what strict modes share: objects whose properties are all required and that allow no
/// others, arrays, strings, integers, booleans and enums. An optional part is an empty array or an empty text. Limits on counts and lengths are not in
/// the schema, because providers drop or refuse them; <see cref="GeneratedLessonReader"/> checks them.
/// </summary>
public static class LessonSchema
{
    public const string IdProperty = "id";

    private static JsonObject Text() => new() { ["type"] = "string" };
    private static JsonObject Whole() => new() { ["type"] = "integer" };
    private static JsonObject Flag() => new() { ["type"] = "boolean" };
    private static JsonObject OneOf(IEnumerable<string> values) => new() { ["type"] = "string", ["enum"] = new JsonArray([.. values.Select(x => (JsonNode)x)]) };
    private static JsonObject List(JsonObject item) => new() { ["type"] = "array", ["items"] = item };
    private static JsonObject Object(params (string Name, JsonObject Type)[] properties) => new()
    {
        ["type"] = "object", ["additionalProperties"] = false, ["required"] = new JsonArray([.. properties.Select(x => (JsonNode)x.Name)]),
        ["properties"] = new JsonObject(properties.Select(x => KeyValuePair.Create(x.Name, (JsonNode?)x.Type)))
    };

    private static JsonObject Quote() => Object(("source", Whole()), ("quote", Text()));
    private static JsonObject Cited() => Object(("text", Text()), ("source", Whole()));
    private static (string, JsonObject)[] Statement() => [("text", Text()), ("objectives", List(Text())), ("source", Quote())];

    /// <summary>The fields of each kind of part, by the name of its list. The names are those of <see cref="GeneratedLesson"/> in camel case.</summary>
    private static (string Name, (string, JsonObject)[] Fields)[] Lists(LessonDesign design) =>
    [
        ("objectives", [("key", Text()), ("text", Text())]),
        ("priorKnowledge", Statement()), ("explanations", Statement()),
        ("definitions", [("term", Text()), ("meaning", Text()), ("source", Quote())]),
        ("rules", Statement()),
        ("formulas", [("expression", Text()), ("symbols", List(Object(("symbol", Text()), ("quantity", Text()), ("unit", Text())))), ("source", Quote())]),
        ("examples", [("given", Cited()), ("question", Text()), ("steps", List(Cited())), ("answer", Cited()), ("objectives", List(Text())), ("source", Quote())]),
        ("misconceptions", [("wrong", Text()), ("right", Text()), ("source", Quote())]),
        ("applications", Statement()),
        ("diagrams", [("description", Text())]),
        ("activities", [("question", Text()), ("prediction", Text()), ("materials", List(Text())), ("steps", List(Text())), ("measures", Flag()), ("independent", List(Text())), ("dependent", List(Text())),
            ("controlled", List(Text())), ("resultsColumns", List(Object(("name", Text()), ("unit", Text())))), ("analysis", List(Text())), ("conclusion", Text()), ("outcome", Text()), ("source", Quote())]),
        ("phases", [("phase", OneOf(design.Phases.Select((_, i) => LessonDesign.Letter(i)))), ("teacher", Text()), ("students", Text())]),
        ("support", [("kind", OneOf(GeneratedSupport.Kinds)), ("text", Text())]),
        ("summary", Statement()),
        ("questions", [("kind", OneOf([GeneratedQuestion.Choice, GeneratedQuestion.Short])), ("objective", Text()), ("prompt", Text()), ("options", List(Text())), ("answer", Text()), ("hint", Text()), ("source", Quote())])
    ];

    /// <summary>The schema of a whole lesson.</summary>
    public static ResponseSchema Lesson(LessonDesign design) =>
        new("orbit_lesson", Object([("sourcesCoverTopic", Flag()), .. Lists(design).Select(x => (x.Name, List(Object(x.Fields))))]).ToJsonString());

    /// <summary>
    /// The schema of a correction: only the lists that have a failed part, and every part names the id it replaces. The allowed ids are part of the schema,
    /// so a provider that enforces it cannot return another part of the lesson.
    /// </summary>
    public static ResponseSchema Correction(LessonDesign design, IReadOnlyDictionary<string, IReadOnlyList<string>> failed) =>
        new("orbit_lesson_correction", Object([.. Lists(design).Where(x => failed.ContainsKey(x.Name))
            .Select(x => (x.Name, List(Object([(IdProperty, OneOf(failed[x.Name])), .. x.Fields]))))]).ToJsonString());
}
