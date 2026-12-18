using System.Text.RegularExpressions;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>The model must return every requested section; partial or oversized output is discarded.</summary>
public static partial class TeacherStudioParser
{
    public static readonly string[] CreateKeys =
        ["Objectives", "Introduction", "Concepts", "Examples", "Activities", "Assessment", "Summary"];

    /// <summary>
    /// What the model writes for a preparation: outcomes and prior knowledge, then the four official lesson stages
    /// (Engagement, Explanation, Elaboration, Closing), each as a teacher-action and a learner-action section, and
    /// Reflection is teacher-owned and is appended blank after generation. The official template's own Explanation-stage label already carries its differentiation note
    /// in print ("مع مراعاة مستويات الطلبة (التعليم المتمايز)"), with no separate box for it - so, like teaching
    /// strategy, materials and assessment, differentiation is not its own section either: the prompt (see
    /// <see cref="TeacherLessonOptions.BuildInstruction"/>) asks the model to weave all four into the stage text
    /// instead, matching the owner-approved official template exactly.
    /// </summary>
    public static readonly string[] PrepareAiKeys =
    [
        "Outcomes", "PriorKnowledge",
        "EngagementTeacher", "EngagementLearner",
        "ExplanationTeacher", "ExplanationLearner",
        "ElaborationTeacher", "ElaborationLearner",
        "ClosingTeacher", "ClosingLearner"
    ];

    /// <summary>
    /// The four stage durations (minutes) are never written by the model: they are a teacher-edited default (see
    /// <see cref="TeacherLessonOptions.DefaultStageMinutes"/>) appended after a successful <see cref="Parse"/>, so the
    /// teacher reviews and adjusts them like any other field. They still live in the same <c>SectionsJson</c> array as
    /// the AI sections, and so still go through the same save/validate/export path as everything else.
    /// </summary>
    public static readonly string[] PrepareDurationKeys =
        ["EngagementDuration", "ExplanationDuration", "ElaborationDuration", "ClosingDuration"];

    /// <summary>The full shape a saved Prepare draft's sections must have: everything the model writes plus the four durations.</summary>
    public static readonly string[] PrepareKeys = [.. PrepareAiKeys, .. PrepareDurationKeys, "Reflection"];

    /// <summary>
    /// The shape every Prepare draft had before the four-stage template redesign. Kept only so a draft saved under the old code still
    /// loads and can still be saved/exported: <see cref="Valid"/> accepts either shape, but <see cref="Parse"/> (new generations) and the
    /// official-template export only ever produce or expect the current <see cref="PrepareKeys"/> shape.
    /// </summary>
    public static readonly string[] PrepareKeysLegacy =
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
    // One entry per model-generated preparation section; reflection and durations are excluded.
    private static readonly string[][] PrepareWords =
    [
        ["outcome", "objective"], ["prior"],
        ["engag"], ["engag"],
        ["explan"], ["explan"],
        ["elaborat"], ["elaborat"],
        ["clos"], ["clos"]
    ];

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
        // The model writes only the ten educational sections; durations and reflection are appended afterward.
        var keys = workflow == "Prepare" ? PrepareAiKeys : CreateKeys;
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
        bool ShapeMatches(IReadOnlyList<string> keys) =>
            sections.Count == keys.Count && sections.Select(x => x.Key).OrderBy(x => x).SequenceEqual(keys.OrderBy(x => x));
        var shapeOk = workflow == "Prepare"
            // A draft saved before the four-stage template redesign still has the old ten-key shape; both are accepted so it keeps loading.
            ? ShapeMatches(PrepareKeys) || ShapeMatches(PrepareKeysLegacy)
            // A created lesson may leave out the parts the teacher did not tick, but never the required ones, and no key twice.
            : sections.Select(x => x.Key).Distinct().Count() == sections.Count && sections.All(x => CreateKeys.Contains(x.Key)) &&
              TeacherLessonOptions.RequiredCreateKeys.All(required => sections.Any(x => x.Key == required));
        return shapeOk && sections.All(x => x.Heading.Length is >= 2 and <= 100 &&
            x.Body.Length <= 4000 && (x.Key == "Reflection" || x.Body.Length >= 1));
    }
}
