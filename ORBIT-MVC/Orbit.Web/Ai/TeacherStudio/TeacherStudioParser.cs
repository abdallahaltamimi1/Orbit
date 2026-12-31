using System.Text.RegularExpressions;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// The ONE content contract between ORBIT and the model for teacher lessons, and the reader of the model's answer.
///
/// Create Lesson (unchanged): seven NUMBERED sections ("1. Objectives" ... "7. Summary"), read in order.
/// Prepare Lesson (AI core integration step 2): ten KEYED fields - each line starts with the field's stable identifier ("Outcomes: ...")
/// followed by a separate "Evidence:" list - so the answer is a structured record, not positional headings. A preparation answered in the
/// earlier NUMBERED shape ("1. Outcomes" ... "10. Closing (learner action)") is still read, for backward compatibility.
///
/// Keys, order and names all come from here, so the request (<see cref="TeacherLessonOptions.BuildInstruction"/>), this parser and the
/// official Word template (<see cref="LessonPreparationTemplate"/>, one content control "orbit.&lt;Key&gt;" per key) can never disagree.
/// The model must return every requested section; partial, oversized or unreadable output is discarded.
/// </summary>
public static partial class TeacherStudioParser
{
    public static readonly string[] CreateKeys =
        ["Objectives", "Introduction", "Concepts", "Examples", "Activities", "Assessment", "Summary"];

    /// <summary>Sections ORBIT adds to a lesson that has a teaching plan. The model's seven sections above stay the same.</summary>
    public static readonly string[] PlannedCreateKeys = [Planning.LessonTeachingText.Investigation, "Resources", "Differentiation"];

    /// <summary>
    /// What the model writes for a preparation: outcomes and prior knowledge, then the four official lesson stages (Engagement,
    /// Explanation, Elaboration, Closing), each as a teacher-action and a learner-action field. The official template's own
    /// Explanation-stage label already carries its differentiation note in print ("مع مراعاة مستويات الطلبة (التعليم المتمايز)"), with no
    /// separate box for it - so, like teaching strategy, materials and assessment, differentiation is woven into the stage text.
    /// Each key is also the field's stable identifier in the keyed contract and the template's content-control tag.
    /// </summary>
    public static readonly string[] PrepareAiKeys =
    [
        "Outcomes", "PriorKnowledge",
        "EngagementTeacher", "EngagementLearner",
        "ExplanationTeacher", "ExplanationLearner",
        "ElaborationTeacher", "ElaborationLearner",
        "ClosingTeacher", "ClosingLearner"
    ];

    /// <summary>The readable English name of each <see cref="PrepareAiKeys"/> entry (same order), the heading of a keyed field.</summary>
    public static readonly string[] PrepareHeadings =
    [
        "Learning outcomes", "Prior learning",
        "Engagement: teacher action", "Engagement: learner action",
        "Explanation: teacher action", "Explanation: learner action",
        "Elaboration: teacher action", "Elaboration: learner action",
        "Closing: teacher action", "Closing: learner action"
    ];

    /// <summary>The Arabic names, in the wording of the approved Arabic template (same order).</summary>
    public static readonly string[] PrepareHeadingsArabic =
    [
        "النتاجات التعليمية", "التعلم القبلي",
        "التهيئة والاندماج: دور المعلم", "التهيئة والاندماج: دور المتعلم",
        "الشرح والتفصيل: دور المعلم", "الشرح والتفصيل: دور المتعلم",
        "التوسع ودعم التميز: دور المعلم", "التوسع ودعم التميز: دور المتعلم",
        "تأكيد التعلم (الغلق): دور المعلم", "تأكيد التعلم (الغلق): دور المتعلم"
    ];

    /// <summary>
    /// The longest text one KEYED preparation field may have. The request asks for far less (two short points, three for outcomes) so the ten
    /// fields fit one landscape page; this limit only refuses an answer that ignored the request badly. Nothing is ever cut to fit.
    /// </summary>
    public const int MaxPrepareFieldLength = 600;

    /// <summary>The longest section of a NUMBERED answer (Create, and the legacy numbered preparation): unchanged from before.</summary>
    public const int MaxNumberedSectionLength = 4000;

    /// <summary>The Activities of a planned lesson hold up to ten phases with both roles, so they may be longer.</summary>
    public const int MaxActivitiesLength = 12000;

    /// <summary>The label of the separate evidence list that follows the ten keyed fields (see TeacherLessonOptions).</summary>
    public const string EvidenceLabel = "Evidence";

    /// <summary>
    /// The four stage durations (minutes) are never written by the model: they are a teacher-edited default (see
    /// <see cref="TeacherLessonOptions.DefaultStageMinutes"/>) appended after a successful <see cref="Parse"/>.
    /// </summary>
    public static readonly string[] PrepareDurationKeys =
        ["EngagementDuration", "ExplanationDuration", "ElaborationDuration", "ClosingDuration"];

    /// <summary>
    /// Fields only the teacher writes. They start EMPTY in every new preparation, the model is never asked for them, and a "regenerate" of
    /// them is refused: self-reflection describes a lesson that has actually been taught.
    /// </summary>
    public static readonly string[] PrepareTeacherKeys = ["Reflection"];

    /// <summary>The full shape a saved Prepare draft's sections must have: what the model writes, the four durations and the teacher-only fields.</summary>
    public static readonly string[] PrepareKeys = [.. PrepareAiKeys, .. PrepareDurationKeys, .. PrepareTeacherKeys];

    /// <summary>
    /// The shape every Prepare draft had before the four-stage template redesign. Kept only so a draft saved under the old code still
    /// loads and can still be saved/exported: <see cref="Valid"/> accepts either shape, but <see cref="Parse"/> (new generations) and the
    /// official-template export only ever produce or expect the current <see cref="PrepareKeys"/> shape.
    /// </summary>
    public static readonly string[] PrepareKeysLegacy =
        ["Outcomes", "PriorKnowledge", "Strategies", "Materials", "TeacherActivity", "StudentActivity", "Timing", "Assessment", "Differentiation", "Reflection"];

    /// <summary>
    /// Reads the model's answer: numbered sections for Create; keyed fields for Prepare, or the legacy numbered preparation shape when the
    /// answer has no complete set of keyed fields. <paramref name="language"/> picks the headings of keyed fields. Never throws.
    /// </summary>
    public static IReadOnlyList<TeacherStudioSection> Parse(string text, string workflow, string? language = null)
    {
        try
        {
            if (string.IsNullOrEmpty(text) || text.Length > 24000) return [];
            if (workflow != "Prepare") return ParseNumbered(text, CreateKeys, CreateWords);
            var keyed = ParseFields(text, language);
            return keyed.Count > 0 ? keyed : ParseNumbered(text, PrepareAiKeys, PrepareWords);
        }
        catch (Exception ex) when (ex is RegexMatchTimeoutException or FormatException or OverflowException or ArgumentException)
        {
            return [];
        }
    }

    /// <summary>Which shape a Prepare answer was read in (for logs and checks): "keyed", "numbered" or "none".</summary>
    public static string PrepareShape(string text, string? language = null) =>
        ParseFieldsSafe(text, language).Count > 0 ? "keyed" : Parse(text, "Prepare", language).Count > 0 ? "numbered" : "none";

    private static IReadOnlyList<TeacherStudioSection> ParseFieldsSafe(string text, string? language)
    {
        try { return string.IsNullOrEmpty(text) || text.Length > 24000 ? [] : ParseFields(text, language); }
        catch (Exception ex) when (ex is RegexMatchTimeoutException or ArgumentException) { return []; }
    }

    // ---- Prepare: ten keyed fields -----------------------------------------------------------------------------------

    // A field label at the start of a line: the key, optionally decorated by a model ("**Outcomes:**", "- Outcomes:", "3. Outcomes:").
    [GeneratedRegex(@"(?m)^[ \t>*#_\-•]*(?:\d{1,2}[ \t]*[.)][ \t]*)?\**[ \t]*(?<key>[A-Z][A-Za-z]{3,30})[ \t]*\**[ \t]*[:：][ \t]*\**",
        RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex FieldLabel();

    // Labels that end a field and are never stored as one: the evidence list (provenance, read by the engine and kept apart), and fields a
    // model sometimes adds although the request excludes them (administrative fields, the teacher's reflection, the old sections).
    private static readonly HashSet<string> NotModelFields = new(
        [.. PrepareTeacherKeys, .. PrepareDurationKeys, EvidenceLabel, "SelfReflection", "Strategies", "Strategy", "Materials", "Timing", "Assessment",
         "Differentiation", "Date", "Attendance", "Teacher", "School", "Notes"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The ten fields of a preparation. Every key must appear (in any order; a repeated key is merged), with text of a sensible size. Text
    /// before the first label is ignored. A field the model was told NOT to write (for example "Reflection:") ends the field before it and is
    /// dropped; any other "Word:" line (such as "Example: ...") is ordinary text inside its field.
    /// </summary>
    private static IReadOnlyList<TeacherStudioSection> ParseFields(string text, string? language)
    {
        var labels = FieldLabel().Matches(text)
            .Where(m => PrepareAiKeys.Contains(m.Groups["key"].Value) || NotModelFields.Contains(m.Groups["key"].Value)).ToList();
        var known = labels.Where(m => PrepareAiKeys.Contains(m.Groups["key"].Value)).ToList();
        // Every field must be present. A field the model wrote twice (seen with gemma3:4b: two "ExplanationTeacher" blocks) is merged into
        // its one box rather than refused; the length limit below still applies to the merged text.
        if (known.Select(m => m.Groups["key"].Value).Distinct().Count() != PrepareAiKeys.Length) return [];
        var headings = language == "ar" ? PrepareHeadingsArabic : PrepareHeadings;
        var bodies = new Dictionary<string, string>();
        foreach (var label in known)
        {
            var start = label.Index + label.Length;
            var next = labels.FirstOrDefault(m => m.Index > label.Index);
            var body = text[start..(next?.Index ?? text.Length)].Trim();
            var key = label.Groups["key"].Value;
            bodies[key] = bodies.TryGetValue(key, out var earlier) ? earlier + "\n" + body : body;
        }
        if (bodies.Values.Any(body => body.Length is < 10 or > MaxPrepareFieldLength)) return [];
        return PrepareAiKeys.Select((key, i) => new TeacherStudioSection(key, headings[i], bodies[key])).ToList();
    }

    // ---- Numbered sections (Create; legacy numbered Prepare) ----------------------------------------------------------

    // A heading line: the section number, a separator, then the heading. Models often decorate it with markdown ("**1. Objectives:**" or
    // "## 1. Objectives"); the optional <mark> group records that decoration so it can be told apart from a plain numbered list item.
    // \d also matches Arabic-Indic (٠-٩) and Eastern Arabic-Indic (۰-۹) digits; HeadingNumber converts them safely.
    [GeneratedRegex(@"(?m)^[ \t]*(?<mark>#{1,6}[ \t]*(?:\*{1,2})?|\*{1,2}|_{1,2})?[ \t]*(?<number>\d{1,2})[ \t]*[).:\-–][ \t]*(?<heading>[^\r\n]{2,160})$",
        RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex SectionHeading();
    [GeneratedRegex(@"\[S\d+\]|[*_#]+")]
    private static partial Regex HeadingDecoration();

    // Words a heading must contain, in English, when the model wrote it in Latin letters. It stops an answer written for the OTHER workflow
    // (seven Create sections given to a ten-section Prepare request) from being filed under the wrong keys just because the numbers fit.
    private static readonly string[][] CreateWords = [["objective", "outcome"], ["introduction", "prior"], ["concept"], ["example"], ["activit"], ["assess"], ["summary"]];

    /// <summary>The Arabic names of the <see cref="CreateKeys"/> sections (same order).</summary>
    public static readonly string[] CreateHeadingsArabic = ["الأهداف", "التمهيد والتعلم القبلي", "المفاهيم", "الأمثلة", "الأنشطة", "التقويم", "الخلاصة"];

    /// <summary>
    /// An Arabic Create lesson keeps the heading the model wrote, and the model often writes the standard section names in English
    /// ("Objectives", "Introduction and Prior Knowledge"). Such a heading - Latin letters only and one of that section's standard English
    /// names - is shown with the section's Arabic name. A heading a teacher wrote in Arabic, or any other wording, is kept as it is.
    /// </summary>
    public static IReadOnlyList<TeacherStudioSection> LocalizeHeadings(IReadOnlyList<TeacherStudioSection> sections, string workflow, string? language)
    {
        if (workflow == "Prepare" || language != "ar") return sections;
        return sections.Select(section =>
        {
            var index = Array.IndexOf(CreateKeys, section.Key);
            if (index < 0 || section.Heading.Any(c => c is >= '\u0600' and <= '\u06FF')) return section;
            var heading = section.Heading.ToLowerInvariant();
            return heading.Length > 0 && CreateWords[index].Any(heading.Contains) ? section with { Heading = CreateHeadingsArabic[index] } : section;
        }).ToList();
    }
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
    /// The section number of a heading match as a plain int. Arabic-Indic ("١٢") and Eastern Arabic-Indic ("۱۲") digits are read like "12":
    /// int.Parse only understands ASCII digits and threw on them (an HTTP 500 for a readable answer).
    /// </summary>
    internal static int HeadingNumber(Match match)
    {
        var number = 0;
        foreach (var digit in match.Groups["number"].Value)
        {
            var value = (int)char.GetNumericValue(digit);
            if (value is < 0 or > 9) return -1;
            number = number * 10 + value;
        }
        return number;
    }

    /// <summary>
    /// Reads numbered sections. The rules are unchanged (every expected section, in order, with a body of a sensible size), markdown
    /// decoration is tolerated and a numbered LIST inside a section is not mistaken for a heading: the expected numbers are looked for in
    /// order, and when the answer decorates its headings only the decorated lines count.
    /// </summary>
    private static IReadOnlyList<TeacherStudioSection> ParseNumbered(string text, string[] keys, string[][] words)
    {
        if (text.Length < 100) return [];
        var candidates = SectionHeading().Matches(text).Where(match => CleanHeading(match.Groups["heading"].Value).Length is >= 2 and <= 100).ToList();
        var decorated = candidates.Where(match => match.Groups["mark"].Success).ToList();
        if (decorated.Count >= keys.Length) candidates = decorated;

        var headings = new List<Match>();
        var from = 0;
        for (var number = 1; number <= keys.Length; number++)
        {
            var next = candidates.FirstOrDefault(match => match.Index >= from && HeadingNumber(match) == number);
            if (next is null) return [];
            if (!HeadingFits(CleanHeading(next.Groups["heading"].Value), words[number - 1])) return [];
            headings.Add(next);
            from = next.Index + next.Length;
        }

        // A model sometimes adds sections of its own after the last requested one ("10. Differentiation"); they are not part of this lesson.
        var surplus = candidates.FirstOrDefault(match => match.Index >= from && HeadingNumber(match) > keys.Length);
        var sections = new List<TeacherStudioSection>();
        for (var i = 0; i < headings.Count; i++)
        {
            var start = headings[i].Index + headings[i].Length;
            var end = i + 1 < headings.Count ? headings[i + 1].Index : surplus?.Index ?? text.Length;
            var body = text[start..end].Trim();
            if (body.Length is < 10 or > MaxNumberedSectionLength) return [];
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
            : sections.Select(x => x.Key).Distinct().Count() == sections.Count && sections.All(x => CreateKeys.Contains(x.Key) || PlannedCreateKeys.Contains(x.Key)) &&
              TeacherLessonOptions.RequiredCreateKeys.All(required => sections.Any(x => x.Key == required));
        return shapeOk && sections.All(x => x.Heading.Length is >= 2 and <= 100 &&
            x.Body.Length <= (x.Key == "Activities" && workflow == "Create" ? MaxActivitiesLength : MaxNumberedSectionLength) && (x.Key == "Reflection" || x.Body.Length >= 1));
    }
}
