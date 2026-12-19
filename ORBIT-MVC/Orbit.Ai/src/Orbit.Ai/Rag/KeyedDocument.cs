using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Orbit.Ai.Abstractions;

namespace Orbit.Ai.Rag;

/// <summary>
/// Structured output for a keyed teacher document (Step 5), for example the ten Prepare Lesson fields plus the evidence list.
///
/// The provider is asked for JSON matching <see cref="Schema"/>; the JSON is then converted by <see cref="ToText"/> into EXACTLY the keyed text
/// format a text-only provider writes ("Outcomes: - …", "Evidence:", "- [S2] fact"). So the same parser, verifier, quality rules and citation
/// handling run on both - structured output removes format failures, it never bypasses a check. JSON that cannot be read, a missing field,
/// an empty field or an evidence item without a valid source number gives null, and the caller treats the answer as unreadable.
/// </summary>
public static class KeyedDocument
{
    public const string EvidenceProperty = "evidence";
    private const int MaxPointsPerField = 3, MaxEvidence = 4, MaxSourceNumber = 50;

    /// <summary>The JSON schema: every field an array of 1-3 strings; "evidence" an array of {source, fact}; nothing else allowed.</summary>
    public static ResponseSchema Schema(IReadOnlyList<string> fields)
    {
        var properties = new Dictionary<string, object>();
        foreach (var field in fields)
            properties[field] = new { type = "array", minItems = 1, maxItems = MaxPointsPerField, items = new { type = "string" } };
        properties[EvidenceProperty] = new
        {
            type = "array", minItems = 1, maxItems = MaxEvidence,
            items = new
            {
                type = "object", additionalProperties = false, required = new[] { "source", "fact" },
                properties = new Dictionary<string, object>
                {
                    ["source"] = new { type = "integer", minimum = 1, maximum = MaxSourceNumber, description = "The number n of the source [Sn] the fact is copied from." },
                    ["fact"] = new { type = "string", description = "The fact copied word for word from that source, in the source's language." }
                }
            }
        };
        var schema = new { type = "object", additionalProperties = false, required = fields.Append(EvidenceProperty).ToArray(), properties };
        return new ResponseSchema("keyed_document", JsonSerializer.Serialize(schema));
    }

    /// <summary>
    /// The answer-format note for a structured request. The request's own instruction describes the TEXT format (labelled lines, an
    /// "Evidence:" line, "- [S#] fact" lines); with a schema that contradicts the JSON the provider must return, and Groq (gpt-oss-120b,
    /// 2026-12-19) refused 3 of 5 structured preparations with json_validate_failed while the accepted answers still carried the text
    /// format's "- " bullets inside their JSON strings. The note says which format wins; the content rules of the instruction are unchanged.
    /// </summary>
    public static string FormatNote(string language) => language == "ar"
        ? "صيغة الإجابة: أجب بكائن JSON الذي يحدده مخطط الاستجابة فقط، لا بأسطر معنونة. كل حقل مصفوفة من نقطة واحدة إلى 3 نقاط قصيرة، كل نقطة نص بلا '- ' وبلا علامات [S#]. " +
          "و\"evidence\" مصفوفة من 2 إلى 4 عناصر، كل عنصر {\"source\": رقم المصدر n, \"fact\": الحقيقة منقولة حرفيًا من المصدر [Sn] بلغة المصدر}. قواعد المحتوى أعلاه كلها باقية."
        : "Answer format: reply only with the JSON object the response schema defines, not with labelled lines. Each field is an array of 1 to 3 short points, each a string without '- ' and without [S#] markers. " +
          "\"evidence\" is an array of 2 to 4 items, each {\"source\": the source number n, \"fact\": the fact copied word for word from source [Sn], in the source's language}. All content rules above still apply.";

    /// <summary>The keyed text for a JSON answer, or null when the JSON does not match the expected shape.</summary>
    public static string? ToText(string json, IReadOnlyList<string> fields)
    {
        JsonDocument document;
        try { document = JsonDocument.Parse(json.Trim()); }
        catch (JsonException) { return null; }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var text = new StringBuilder();
            foreach (var field in fields)
            {
                if (!root.TryGetProperty(field, out var value)) return null;
                var points = Points(value, fields);
                if (points is null || points.Count == 0) return null;
                text.Append(field).Append(": ").Append(string.Join("\n", points.Select(point => "- " + point))).Append('\n');
            }
            if (!root.TryGetProperty(EvidenceProperty, out var evidence) || evidence.ValueKind != JsonValueKind.Array) return null;
            text.Append("Evidence:\n");
            var count = 0;
            foreach (var item in evidence.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("source", out var source) || !item.TryGetProperty("fact", out var fact)) return null;
                if (source.ValueKind != JsonValueKind.Number || !source.TryGetInt32(out var n) || n < 1 || n > MaxSourceNumber) return null;
                // Markers inside the fact are dropped: a fact cites exactly the one source its "source" number names.
                if (fact.ValueKind != JsonValueKind.String || OneLine(fact.GetString()) is not { } line ||
                    Regex.Replace(line, @"\s*\[S\d+\]", "").Trim() is not { Length: > 0 } factText) return null;
                text.Append("- [S").Append(n).Append("] ").Append(factText).Append('\n');
                count++;
            }
            return count == 0 ? null : text.ToString().TrimEnd();
        }
    }

    private static List<string>? Points(JsonElement value, IReadOnlyList<string> fields)
    {
        IEnumerable<JsonElement> items = value.ValueKind switch
        {
            JsonValueKind.Array => value.EnumerateArray(),
            JsonValueKind.String => [value],
            _ => []
        };
        var points = new List<string>();
        foreach (var item in items)
        {
            if (item.ValueKind != JsonValueKind.String) return null;
            // A point is one line; a leading list mark the model added is not part of the text.
            if (OneLine(item.GetString())?.TrimStart('-', '*', '•', ' ') is not { Length: > 0 } point) continue;
            // A point that begins with a field label ("Evidence: …", "Outcomes: …") would be read as a new field by the keyed parser: refused.
            if (fields.Append("Evidence").Any(label => Regex.IsMatch(point, $@"^\**\s*{label}\s*\**\s*[:：]", RegexOptions.IgnoreCase))) return null;
            points.Add(point);
        }
        return points.Count > MaxPointsPerField ? null : points;
    }

    private static string? OneLine(string? text) =>
        text is null ? null : string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(part => part.Trim())).Trim();
}
