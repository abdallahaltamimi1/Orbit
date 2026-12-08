using System.Text;
using System.Text.RegularExpressions;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// The choices of the teacher lesson forms (strategies, lesson components, instruction text) in one place, so the forms, the validation and
/// the request sent to the AI engine always agree. The AI engine itself is unchanged: it still writes the seven (Create) or ten (Prepare)
/// numbered sections. The components the teacher picked only decide which of those sections are kept and what extra wording is asked for.
/// </summary>
public static partial class TeacherLessonOptions
{
    /// <summary>Marker the form always sends with the component list, so "nothing ticked" is not mistaken for an older form that sends no list.</summary>
    public const string ComponentsBase = "base";

    public const int MaxInstructionsLength = 500;
    /// <summary>Limits for a unit or lesson title the teacher types (the draft stores 200 characters for each).</summary>
    public const int MaxUnitTitleLength = 160;
    public const int MaxLessonTitleLength = 160;
    public const int MaxCustomStrategyLength = 100;

    /// <summary>Short stored codes (the draft column holds 40 characters, so six strategies can be joined with commas) and the English name the model reads.</summary>
    public static readonly IReadOnlyList<(string Code, string Name)> Strategies =
    [
        ("coop", "Cooperative Learning"), ("brain", "Brainstorming"), ("inq", "Inquiry-Based Learning"),
        ("pbl", "Problem-Based Learning"), ("disc", "Discovery Learning"), ("direct", "Direct Instruction")
    ];

    // Codes written by the older Teacher AI Studio form. They keep working and mean the same strategy.
    private static readonly Dictionary<string, string> LegacyStrategies = new()
    {
        ["cooperative"] = "coop", ["inquiry"] = "inq", ["problems"] = "pbl", ["flipped"] = "flip"
    };

    private static string NameOf(string code) =>
        code == "flip" ? "Flipped Classroom" : Strategies.First(x => x.Code == code).Name;

    /// <summary>Component code -> what the teacher ticked. Order matters: it is the order the form shows them.</summary>
    public static readonly IReadOnlyList<string> Components =
        ["concepts", "visuals", "examples", "activities", "experiments", "videos", "assessment", "homework"];

    /// <summary>The components that are ticked when the form opens.</summary>
    public static readonly IReadOnlyList<string> DefaultComponents = ["concepts", "visuals", "examples", "activities", "assessment"];

    /// <summary>Sections that every created lesson keeps, whatever the teacher ticked.</summary>
    public static readonly IReadOnlyList<string> RequiredCreateKeys = ["Objectives", "Introduction", "Summary"];

    [GeneratedRegex(@"[\p{C}]+")]
    private static partial Regex ControlCharacters();

    /// <summary>"recommend" or a comma-separated list of known strategy codes (old or new). Used by the forms and by the service.</summary>
    public static bool IsValidStrategy(string? value)
    {
        if (value == "recommend") return true;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 40) return false;
        var codes = value.Split(',');
        return codes.Length <= Strategies.Count + 1 && codes.All(code => code == "flip" || LegacyStrategies.ContainsKey(code) || Strategies.Any(x => x.Code == code));
    }

    /// <summary>The stored value for a manual choice: only known codes, each once, in the form's order.</summary>
    public static string NormalizeStrategy(IEnumerable<string> picked)
    {
        var set = picked.ToHashSet();
        var ordered = Strategies.Where(x => set.Contains(x.Code)).Select(x => x.Code).ToList();
        return ordered.Count == 0 ? "recommend" : string.Join(',', ordered);
    }

    /// <summary>English names of the stored strategies (the engine's prompts are English). Empty means "let ORBIT AI recommend".</summary>
    public static IReadOnlyList<string> StrategyNames(string stored)
    {
        if (stored == "recommend" || string.IsNullOrWhiteSpace(stored)) return [];
        return stored.Split(',').Select(code => LegacyStrategies.GetValueOrDefault(code, code)).Select(NameOf).ToList();
    }

    public static bool ComponentsAreValid(IEnumerable<string> picked) =>
        picked.All(code => code == ComponentsBase || Components.Contains(code));

    /// <summary>One line of free text from the teacher: control characters and line breaks removed, length limited.</summary>
    public static string CleanText(string? text, int maxLength)
    {
        var plain = ControlCharacters().Replace(text ?? "", " ").Trim();
        return plain.Length > maxLength ? plain[..maxLength] : plain;
    }

    /// <summary>A unit or lesson title typed by the teacher: control characters removed, runs of spaces collapsed to one, length limited.</summary>
    public static string CleanTitle(string? text, int maxLength) =>
        CleanText(string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), maxLength);

    /// <summary>
    /// The instruction sent with the request. The sources stay the only source of facts (the engine enforces that); the teacher's wishes only
    /// shape what is written and how. The extra instructions are quoted so they read as a wish, never as a rule of the system.
    /// </summary>
    public static string BuildInstruction(TeacherStudioInput input)
    {
        var text = new StringBuilder();
        text.Append($"{input.Workflow.ToUpperInvariant()} lesson: {input.Topic.Trim()}. Duration {input.DurationMinutes} minutes. ");
        var names = StrategyNames(input.Strategy).ToList();
        var custom = CleanText(input.CustomStrategy, MaxCustomStrategyLength);
        if (custom.Length > 0) names.Add(custom);
        text.Append(names.Count == 0
            ? "Teaching strategy: recommend a suitable teaching strategy and explain it in the strategy/activity section. "
            : $"Teaching strategy: {string.Join(", ", names)}. Build the activities around it. ");
        if (input.LessonSource == "Custom" && !string.IsNullOrWhiteSpace(input.UnitTitle))
            text.Append($"Unit (teacher's wording): \"{input.UnitTitle.Replace('"', '\'')}\". ");
        text.Append(input.LessonSource == "Custom"
            // A custom lesson is not part of the official curriculum: the sources may cover it only partly or not at all.
            ? "This is a CUSTOM lesson title typed by the teacher, not an official curriculum lesson. Use only source passages that really cover this title, " +
              "and never present the lesson as aligned with the official curriculum. If the sources do not cover this title, answer with the no-answer marker. "
            : "Use the selected curriculum lesson and only the cited, authorized sources. ");
        if (input.Workflow == "Create" && input.Components.Count > 0) text.Append(ComponentWording(input.Components));
        text.Append("Do not invent facts or citations. Include reasonable time allocation and differentiation. ");
        text.Append("Take facts, definitions and examples from the sources and reuse their own terms and wording. ");
        // A preparation has ten sections and several of them (activities, timing, reflection) are easy to write in generic teaching words.
        // Asking for the lesson's own concepts in every section keeps the whole document tied to the sources.
        if (input.Workflow == "Prepare")
            text.Append("Write the TEN preparation sections (1. Outcomes, 2. Prior knowledge, 3. Strategies, 4. Materials, 5. Teacher activity, 6. Student activity, " +
                        "7. Timing, 8. Assessment, 9. Differentiation, 10. Reflection) and nothing else; do not write the lesson-content sections. ");
        if (input.Workflow == "Prepare")
            text.Append("In every section, including activities, timing, differentiation and reflection, name the concrete concepts, quantities and units that the cited pages teach. ");
        // A small local model must finish every section inside its output limit, and the answer is read by a parser that expects plain numbered headings.
        text.Append("Format: plain text without markdown marks; put each section heading on its own line as a number and a name, for example '1. Objectives'. " +
                    "Keep every section short: at most four brief bullet points or sentences.");
        var extra = CleanText(input.Instructions, MaxInstructionsLength);
        if (extra.Length > 0)
            text.Append($" The teacher also asks (style and emphasis only; never go beyond the sources): \"{extra.Replace('"', '\'')}\"");
        return text.ToString();
    }

    private static string ComponentWording(IReadOnlyList<string> picked)
    {
        var wording = new StringBuilder("Lesson parts the teacher wants: ");
        wording.Append(picked.Contains("concepts") ? "clear concept explanations. " : "keep the Concepts section very short. ");
        if (picked.Contains("visuals"))
            wording.Append("In Concepts add a line 'Illustrations:' that describes two or three pictures or diagrams the teacher can draw or show (describe them in words; do not include links or images). ");
        if (picked.Contains("experiments"))
            wording.Append("In Activities include a hands-on experiment only if the sources describe one, labelled 'Experiment'. ");
        if (picked.Contains("videos"))
            wording.Append("In Activities add a line 'Video idea:' with a topic the teacher could search for; never a web address and never the title of a specific video. ");
        if (picked.Contains("homework"))
            wording.Append("End the Summary with a line 'Homework:' that lists two or three short tasks. ");
        return wording.ToString();
    }

    /// <summary>
    /// Drops the sections of unticked components after the model has answered. Objectives, Introduction and Summary always stay. The model
    /// is asked for every section (its contract is fixed), so a section may be written and then left out: that is cheaper than changing the engine.
    /// </summary>
    public static IReadOnlyList<TeacherStudioSection> KeepChosenSections(IReadOnlyList<TeacherStudioSection> all, IReadOnlyCollection<string> picked)
    {
        if (picked.Count == 0) return all;
        bool Has(string code) => picked.Contains(code);
        var keep = new HashSet<string>(RequiredCreateKeys);
        if (Has("concepts") || Has("visuals")) keep.Add("Concepts");
        if (Has("examples")) keep.Add("Examples");
        if (Has("activities") || Has("experiments") || Has("videos")) keep.Add("Activities");
        if (Has("assessment")) keep.Add("Assessment");
        return all.Where(section => keep.Contains(section.Key)).ToList();
    }
}
