using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Orbit.Web.Reports.Analysis.Smart;

/// <summary>A student ('S') or teacher ('T') of the school. The code is the student number of the school.</summary>
public sealed record SmartPerson(char Kind, Guid Id, string Name, string? Code);

/// <summary>A report as it is written to the database.</summary>
public sealed record SmartSaved(string Title, string Request, string Specification, string Snapshot);

/// <summary>
/// Turns a finished report into text for the database and back, without the names of people:
/// <code>
/// "أحمد علي سلّم 5 من 9"  ->  "⟦S:3f2a...⟧ سلّم 5 من 9"  ->  (opened later, the name is read again)  ->  "أحمد علي سلّم 5 من 9"
/// </code>
/// So the history is not a second copy of the names of children, a corrected name appears corrected, and a person who was removed from the school's records is
/// no longer named by an old report. The figures are kept exactly as they were calculated.
/// </summary>
public static partial class SmartSnapshot
{
    /// <summary>A name that belongs to nobody in the school's lists, for example an applicant for a job. It is not kept at all.</summary>
    private const string Unknown = "⟦?⟧";

    // Arabic letters and the marks of a reference are written as they are. This text goes to the database only and never into a page.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new CellConverter() } };

    [GeneratedRegex(@"⟦(?:(?<kind>[STC]):(?<id>[0-9a-f]{32})|\?)⟧")]
    private static partial Regex Reference();
    /// <summary>Two teachers with the same name are shown as "Omar Saleh (1)" and "Omar Saleh (2)".</summary>
    [GeneratedRegex(@" \(\d+\)$")]
    private static partial Regex Numbered();

    // ---- To the database ---------------------------------------------------------------------------------------------------------------------------

    public static SmartSaved Write(SmartReport report, SmartSpec spec, IReadOnlyList<SmartPerson> people)
    {
        var (snapshot, specification) = (JsonSerializer.SerializeToNode(report, Json)!, JsonSerializer.SerializeToNode(spec, Json)!);
        // Every word of the report, to see quickly which of the school's names are in it.
        var words = new System.Text.StringBuilder();
        string Collect(string text) { words.Append(text).Append('\n'); return text; }
        Change(snapshot, Collect);
        Change(specification, Collect);
        var hide = Hider(report, people, words.ToString());
        Change(snapshot, hide);
        Change(specification, hide);
        // Read from the snapshot, so the list and the report always say the same.
        return new((string)snapshot["title"]!, (string)snapshot["request"]!, specification.ToJsonString(Json), snapshot.ToJsonString(Json));
    }

    private static Func<string, string> Hider(SmartReport report, IReadOnlyList<SmartPerson> people, string words)
    {
        var codes = people.Where(p => p.Code is { Length: > 0 }).GroupBy(p => p.Code!).ToDictionary(g => g.Key, g => $"⟦C:{g.First().Id:N}⟧");
        var names = new Dictionary<string, string>();
        foreach (var person in people.Where(p => p.Name.Trim().Length > 1)) names.TryAdd(person.Name, $"⟦{person.Kind}:{person.Id:N}⟧");
        foreach (var name in PeopleCells(report)) names.TryAdd(name, Unknown);

        // The longest name first, so "Omar Saleh" is not taken apart by "Omar". A single word must stand alone: "Ali" is not part of "Alignment".
        var present = names.Keys.Where(name => words.Contains(name, StringComparison.Ordinal)).OrderByDescending(name => name.Length)
            .Select(name => name.Contains(' ') ? Regex.Escape(name) : $@"(?<![\p{{L}}\p{{M}}\p{{N}}]){Regex.Escape(name)}(?![\p{{L}}\p{{M}}\p{{N}}])").ToList();
        var pattern = present.Count == 0 ? null : new Regex(string.Join("|", present), RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));
        return text =>
        {
            // Nobody can write a reference into a request and have a name filled in later.
            text = text.Replace('⟦', '[').Replace('⟧', ']');
            if (codes.TryGetValue(text, out var code)) return code;
            return pattern is null ? text : pattern.Replace(text, match => names[match.Value]);
        };
    }

    /// <summary>Everything a column of people shows.</summary>
    private static IEnumerable<string> PeopleCells(SmartReport report) =>
        from table in report.Tables
        from column in table.Columns
        where column.Kind == ReportValueKind.Person
        from row in table.Rows
        let name = row.Values.GetValueOrDefault(column.Key) as string
        where name is not null && name.Any(char.IsLetter)
        select Numbered().Replace(name, "");

    // ---- From the database ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>The people a kept text refers to, so that only their names are read.</summary>
    public static IReadOnlyList<(char Kind, Guid Id)> People(params IEnumerable<string> texts) =>
        texts.SelectMany(text => Reference().Matches(text)).Where(m => m.Groups["id"].Success).Select(m => (m.Groups["kind"].Value[0] == 'T' ? 'T' : 'S', Guid.ParseExact(m.Groups["id"].Value, "N"))).Distinct().ToList();

    /// <summary>Only for whom a kept report is, for the list. A report from before there were several roles is one of a school manager.</summary>
    public static (ReportAudience Audience, IReadOnlyList<string> Taught) For(string specification)
    {
        using var json = JsonDocument.Parse(specification);
        var audience = json.RootElement.TryGetProperty("audience", out var role) && Enum.TryParse<ReportAudience>(role.GetString(), out var known) ? known : ReportAudience.School;
        return (audience, json.RootElement.TryGetProperty("taught", out var taught) ? taught.EnumerateArray().Select(t => t.GetString() ?? "").ToList() : []);
    }

    public static (SmartReport Report, SmartSpec Spec) Read(SmartSaved saved, IReadOnlyList<SmartPerson> people, bool arabic)
    {
        var (snapshot, specification) = (JsonNode.Parse(saved.Snapshot)!, JsonNode.Parse(saved.Specification)!);
        string Show(string text) => Named(text, people, arabic);
        Change(snapshot, Show);
        Change(specification, Show);
        return (snapshot.Deserialize<SmartReport>(Json)!, specification.Deserialize<SmartSpec>(Json)!);
    }

    /// <summary>A kept text with the names of today.</summary>
    public static string Named(string text, IReadOnlyList<SmartPerson> people, bool arabic) => Reference().Replace(text, match =>
    {
        var gone = arabic ? "(اسم غير محفوظ)" : "(name not kept)";
        if (!match.Groups["id"].Success) return gone;
        var (kind, id) = (match.Groups["kind"].Value[0], Guid.ParseExact(match.Groups["id"].Value, "N"));
        var person = people.FirstOrDefault(p => p.Id == id && p.Kind == (kind == 'T' ? 'T' : 'S'));
        return (kind == 'C' ? person?.Code : person?.Name) ?? gone;
    });

    // ---- Both ------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Words of the program itself, such as the key of a column. They are never the name of a person, also when somebody is called "rate".</summary>
    private static readonly HashSet<string> Structure = ["id", "key", "kind", "type", "measure", "countColumn", "totalColumn", "url", "generatedAt", "writing", "group", "metrics", "order", "only", "library", "audience", "taught", "by", "how", "of", "column", "is"];

    /// <summary>Changes every text inside a JSON tree, wherever it stands: cells, charts, sentences, filters and notes.</summary>
    /// <param name="cells">Inside the cells of a row the keys are columns, so nothing there is a word of the program.</param>
    private static void Change(JsonNode node, Func<string, string> change, bool cells = false)
    {
        switch (node)
        {
            case JsonObject all:
                foreach (var (key, value) in all.ToList())
                {
                    if (value is null || !cells && Structure.Contains(key)) continue;
                    if (Text(value) is { } text) all[key] = change(text);
                    else Change(value, change, key == "values");
                }
                break;
            case JsonArray list:
                for (var i = 0; i < list.Count; i++)
                    if (Text(list[i]) is { } text) list[i] = change(text);
                    else if (list[i] is { } value) Change(value, change);
                break;
        }
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    /// <summary>
    /// The cells of a report are numbers, days and words. JSON has no days, and without this a day would come back as a word and Excel could no longer sort it.
    /// </summary>
    private sealed class CellConverter : JsonConverter<object>
    {
        public override object? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.String: return reader.GetString();
                case JsonTokenType.Number: return reader.GetDecimal();
                case JsonTokenType.True: return true;
                case JsonTokenType.False: return false;
                case JsonTokenType.StartObject:
                    using (var day = JsonDocument.ParseValue(ref reader)) return DateOnly.ParseExact(day.RootElement.GetProperty("day").GetString()!, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                default: throw new JsonException("Unknown kind of cell.");
            }
        }

        public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        {
            if (value is DateOnly day)
            {
                writer.WriteStartObject();
                writer.WriteString("day", day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
                writer.WriteEndObject();
            }
            else JsonSerializer.Serialize(writer, value, value.GetType(), options);
        }
    }
}
