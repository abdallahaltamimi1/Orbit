using System.Text.RegularExpressions;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>The model must return every requested section; partial or oversized output is discarded.</summary>
public static partial class TeacherStudioParser
{
    public static readonly string[] CreateKeys =
        ["Objectives", "Introduction", "Concepts", "Examples", "Activities", "Assessment", "Summary"];
    public static readonly string[] PrepareKeys =
        ["Outcomes", "PriorKnowledge", "Strategies", "Materials", "TeacherActivity", "StudentActivity", "Timing", "Assessment", "Differentiation", "Reflection"];

    [GeneratedRegex(@"(?m)^\s*(?<number>\d{1,2})[).]\s*(?<heading>[^\r\n]{2,100})\s*$")]
    private static partial Regex SectionHeading();

    public static IReadOnlyList<TeacherStudioSection> Parse(string text, string workflow)
    {
        var keys = workflow == "Prepare" ? PrepareKeys : CreateKeys;
        if (text.Length is < 100 or > 24000) return [];
        var matches = SectionHeading().Matches(text);
        if (matches.Count != keys.Length) return [];
        var sections = new List<TeacherStudioSection>();
        for (var i = 0; i < matches.Count; i++)
        {
            if (matches[i].Groups["number"].Value != (i + 1).ToString()) return [];
            var start = matches[i].Index + matches[i].Length;
            var end = i + 1 < matches.Count ? matches[i + 1].Index : text.Length;
            var body = text[start..end].Trim();
            if (body.Length is < 10 or > 4000) return [];
            sections.Add(new TeacherStudioSection(keys[i], matches[i].Groups["heading"].Value.Trim(), body));
        }
        return sections;
    }

    public static bool Valid(IReadOnlyList<TeacherStudioSection> sections, string workflow)
    {
        var keys = workflow == "Prepare" ? PrepareKeys : CreateKeys;
        return sections.Count == keys.Length && sections.Select(x => x.Key).OrderBy(x => x)
            .SequenceEqual(keys.OrderBy(x => x)) &&
            sections.All(x => x.Heading.Length is >= 2 and <= 100 && x.Body.Length is >= 1 and <= 4000);
    }
}
