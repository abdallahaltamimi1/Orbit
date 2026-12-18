using System.Text.RegularExpressions;

namespace Orbit.Web.Ai.TeacherStudio;

public enum FieldLanguageVerdict
{
    /// <summary>No words to judge: numbers, a duration, an equation, units.</summary>
    Neutral,
    /// <summary>Written in the preparation's language.</summary>
    Matches,
    /// <summary>Mostly in the preparation's language with a few terms in the other script (a proper name, "(Displacement)").</summary>
    MixedAllowed,
    /// <summary>Mostly or entirely in the other language.</summary>
    Mismatch
}

public sealed record FieldLanguageResult(string Field, FieldLanguageVerdict Verdict, int OwnWords, int OtherWords);

/// <summary>
/// Checks that preparation text is written in the preparation's language, without punishing science.
///
/// What is IGNORED before counting words: numbers, equations and symbols ("E = 2.5 × 10³ J", "Δt", "v = d/t"), SI units and
/// other short Latin tokens of up to three letters ("m/s", "kJ", "kg", "N"), and Greek letters. Arabic text routinely contains these.
/// What is COUNTED: Arabic words and Latin words of four or more letters.
///
/// Verdict for a field: more than 40% of the counted words in the other script = Mismatch; any other-script word below that = MixedAllowed.
///
/// How the result is used (policy, see the integration proposal):
///   * fresh AI output (Prepare generation or Prepare section regeneration): a Mismatch in an AI-written section rejects the answer inside
///     TeacherStudioService.AskAsync, BEFORE the credit confirmation and before anything is saved, so a wrong-language answer is never charged;
///   * a saved draft at export: every field is teacher-reviewed text, so nothing is blocked or changed; Mismatch fields are returned as
///     a review notice for the teacher. ORBIT never translates or rewrites the teacher's text.
/// </summary>
public static partial class PreparationContentLanguage
{
    /// <summary>Fields whose value is a number, a date or a count; they have no language.</summary>
    public static readonly IReadOnlySet<string> NeutralFields = new HashSet<string>
    {
        "DurationMinutes", "PeriodCount", "PeriodOrder", "DeliveryDate", "AttendanceSummary",
        "EngagementDuration", "ExplanationDuration", "ElaborationDuration", "ClosingDuration"
    };

    private const double MismatchShare = 0.4;

    // Arabic letters (base block, supplement, presentation forms).
    [GeneratedRegex(@"[\u0600-\u06FF\u0750-\u077F\uFB50-\uFDFF\uFE70-\uFEFF]+")]
    private static partial Regex ArabicWord();

    // A Latin word of four or more letters (shorter ones are treated as symbols or units: m, kg, kJ, m/s, N, Pa).
    [GeneratedRegex(@"(?<![A-Za-z])[A-Za-z][A-Za-z'\-]{3,}(?![A-Za-z])")]
    private static partial Regex LongLatinWord();

    public static FieldLanguageResult CheckField(string field, string text, string language)
    {
        if (NeutralFields.Contains(field) || string.IsNullOrWhiteSpace(text)) return new(field, FieldLanguageVerdict.Neutral, 0, 0);
        var arabic = ArabicWord().Matches(text).Count(match => match.Value.Any(char.IsLetter));
        var latin = LongLatinWord().Matches(text).Count;
        var own = language == PreparationLanguage.Arabic ? arabic : latin;
        var other = language == PreparationLanguage.Arabic ? latin : arabic;
        if (own + other == 0) return new(field, FieldLanguageVerdict.Neutral, 0, 0);
        if (other == 0) return new(field, FieldLanguageVerdict.Matches, own, 0);
        var share = (double)other / (own + other);
        return new(field, share > MismatchShare ? FieldLanguageVerdict.Mismatch : FieldLanguageVerdict.MixedAllowed, own, other);
    }

    public static IReadOnlyList<FieldLanguageResult> Check(IReadOnlyDictionary<string, string> values, string language) =>
        values.Select(pair => CheckField(pair.Key, pair.Value, language)).ToList();

    /// <summary>
    /// Used on FRESH AI output, before it is accepted or charged. A Prepare answer is parsed into its sections and every AI-written section is
    /// judged; if it cannot be parsed, the whole answer is judged as one text. True means: wrong language, reject without charging.
    /// </summary>
    public static bool PrepareAnswerIsWrongLanguage(string answerText, string language)
    {
        var sections = TeacherStudioParser.Parse(answerText, "Prepare");
        if (sections.Count > 0)
            return sections.Any(section => CheckField(section.Key, section.Body, language).Verdict == FieldLanguageVerdict.Mismatch);
        return CheckField("Answer", answerText, language).Verdict == FieldLanguageVerdict.Mismatch;
    }

    public static IReadOnlyList<string> MismatchedFields(IReadOnlyDictionary<string, string> values, string language) =>
        Check(values, language).Where(result => result.Verdict == FieldLanguageVerdict.Mismatch).Select(result => result.Field).ToList();
}
