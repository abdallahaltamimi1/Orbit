using System.Text.RegularExpressions;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>The model must return every requested section; partial or oversized output is discarded.</summary>
public static partial class TeacherStudioParser
{
    public static readonly string[] CreateKeys =
        ["Objectives", "Introduction", "Concepts", "Examples", "Activities", "Assessment", "Summary"];
    public static readonly string[] PrepareKeys =
        ["Outcomes", "PriorKnowledge", "Strategies", "Materials", "TeacherActivity", "StudentActivity", "Timing", "Assessment", "Differentiation", "Reflection"];

    // A heading line: the section number, a separator, then the heading. Models often decorate it with markdown ("**1. Objectives:**" or
    // "## 1. Objectives"); the optional <mark> group records that decoration so it can be told apart from a plain numbered list item.
    [GeneratedRegex(@"(?m)^[ \t]*(?<mark>#{1,6}[ \t]*(?:\*{1,2})?|\*{1,2}|_{1,2})?[ \t]*(?<number>\d{1,2})[ \t]*[).:\-–][ \t]*(?<heading>[^\r\n]{2,160})$")]
    private static partial Regex SectionHeading();
    [GeneratedRegex(@"\[S\d+\]|[*_#]+")]
    private static partial Regex HeadingDecoration();

    // Words a heading must contain, in English, when the model wrote it in Latin letters. It stops an answer written for the OTHER workflow
    // (seven Create sections given to a ten-section Prepare request) from being filed under the wrong keys just because the numbers fit.
    private static readonly string[][] CreateWords = [["objective", "outcome"], ["introduction", "prior"], ["concept"], ["example"], ["activit"], ["assess"], ["summary"]];
    private static readonly string[][] PrepareWords = [["outcome", "objective"], ["prior"], ["strateg"], ["material"], ["teacher"], ["student"], ["timing", "time"], ["assess"], ["differentiat"], ["reflect"]];

    private static bool HeadingFits(string heading, string[] expectedWords)
    {
        var hasLatin = heading.Any(ch => ch is >= 'a' and <= 'z' or >= 'A' and <= 'Z');
        // A heading written only in Arabic cannot be checked against the English names, so only the order decides.
        return !hasLatin || expectedWords.Any(word => heading.Contains(word, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The heading text without markdown marks, citation markers or a trailing colon.</summary>
    private static string CleanHeading(string raw) => HeadingDecoration().Replace(raw, "").Trim().TrimEnd(':', '：').Trim();

    /// <summary>
    /// Reads the numbered sections of the model's answer. The rules are the same as before (every expected section, in order, with a body of
    /// a sensible size), but markdown decoration is tolerated and a numbered LIST inside a section is not mistaken for a heading: the
    /// expected numbers are looked for in order, and when the answer decorates its headings only the decorated lines count.
    /// </summary>
    public static IReadOnlyList<TeacherStudioSection> Parse(string text, string workflow)
    {
        var keys = workflow == "Prepare" ? PrepareKeys : CreateKeys;
        if (text.Length is < 100 or > 24000) return [];
        var candidates = SectionHeading().Matches(text).Where(match => CleanHeading(match.Groups["heading"].Value).Length is >= 2 and <= 100).ToList();
        var decorated = candidates.Where(match => match.Groups["mark"].Success).ToList();
        if (decorated.Count >= keys.Length) candidates = decorated;

        var headings = new List<Match>();
        var from = 0;
        for (var number = 1; number <= keys.Length; number++)
        {
            var next = candidates.FirstOrDefault(match => match.Index >= from && match.Groups["number"].Value == number.ToString());
            if (next is null) return [];
            var expectedWords = (workflow == "Prepare" ? PrepareWords : CreateWords)[number - 1];
            if (!HeadingFits(CleanHeading(next.Groups["heading"].Value), expectedWords)) return [];
            headings.Add(next);
            from = next.Index + next.Length;
        }

        // A model sometimes adds sections of its own after the last requested one ("10. Differentiation"); they are not part of this lesson.
        var surplus = candidates.FirstOrDefault(match => match.Index >= from && int.Parse(match.Groups["number"].Value) > keys.Length);
        var sections = new List<TeacherStudioSection>();
        for (var i = 0; i < headings.Count; i++)
        {
            var start = headings[i].Index + headings[i].Length;
            var end = i + 1 < headings.Count ? headings[i + 1].Index : surplus?.Index ?? text.Length;
            var body = text[start..end].Trim();
            if (body.Length is < 10 or > 4000) return [];
            sections.Add(new TeacherStudioSection(keys[i], CleanHeading(headings[i].Groups["heading"].Value), body));
        }
        return sections;
    }

    public static bool Valid(IReadOnlyList<TeacherStudioSection> sections, string workflow)
    {
        var keys = workflow == "Prepare" ? PrepareKeys : CreateKeys;
        var shapeOk = workflow == "Prepare"
            ? sections.Count == keys.Length && sections.Select(x => x.Key).OrderBy(x => x).SequenceEqual(keys.OrderBy(x => x))
            // A created lesson may leave out the parts the teacher did not tick, but never the required ones, and no key twice.
            : sections.Select(x => x.Key).Distinct().Count() == sections.Count && sections.All(x => keys.Contains(x.Key)) &&
              TeacherLessonOptions.RequiredCreateKeys.All(required => sections.Any(x => x.Key == required));
        return shapeOk && sections.All(x => x.Heading.Length is >= 2 and <= 100 && x.Body.Length is >= 1 and <= 4000);
    }
}
