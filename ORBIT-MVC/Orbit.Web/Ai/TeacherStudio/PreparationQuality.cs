using System.Text.RegularExpressions;
using Orbit.Ai.Rag;
using Orbit.Ai.Text;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// Deterministic educational checks of a freshly generated preparation (recovered from Educational AI Phase 1, step 2 of the AI core
/// integration). They run inside TeacherStudioService.AskAsync after the engine's grounding and claim checks and BEFORE the credit
/// confirmation: a preparation that fails is retried once internally and is never charged or saved.
///   - Learning outcomes: two or three meaningful outcomes (each with at least three content words, not a bare phrase).
///   - Differentiation: the Explanation teacher action contains a support step ("دعم" / "Support") and an extension step
///     ("توسع" / "إثراء" / "Extension").
///   - Learner activity (Step 4): a learner field made only of listening points ("يستمع الطالب…", "Students listen…") is refused.
///   - Complementary actions: each learner action shares at least one content word with its teacher action (the same activity seen from
///     the student side) and is not a copy of it.
/// Language is NOT judged here: the approved Phase 2C rule (<see cref="PreparationContentLanguage"/>) already refuses a wrong-language
/// answer and, unlike Phase 1's plain Arabic-letter ratio, does not punish equations, SI units and Latin symbols inside Arabic text.
/// Content limits (no invented facts, numbers, formulas or examples) are enforced by the engine's verifier, which sees the sources.
/// </summary>
public static partial class PreparationQuality
{
    // Items end at a list mark, at the end of a sentence, or (Step 4) at a comma/semicolon that starts a NEW outcome clause: an Arabic
    // future-tense verb ("، سيقيس الطلاب", "، وسيفهمون"), an Arabic present-tense verb with the learner as subject ("، يحدد الطالب"), or
    // "Students will" in English. Real gemma3:4b answers (Step 3, Work lesson) wrote three outcomes in one comma-joined sentence and were
    // counted as one. Each item still needs 3 content words to count, so a short comma clause is never an outcome on its own.
    [GeneratedRegex(@"(?m)^\s*[-*•–]\s*|(?<=[.!؟?])\s+|[،,؛;]\s*(?=(?:و\s*)?س[يت]\p{L}{2,}|(?:و\s*)?[يت]\p{L}{2,}\s+(?:الطالب|الطلاب|الطلبة|المتعلم|المتعلمون)\b|(?:and\s+)?[Ss]tudents\s+will\b)",
        RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ItemBreak();

    // A learner point that only listens (Step 4): "يستمع الطالب لشرح المعلم", "Students listen to the explanation". A learner field made
    // ONLY of such points is passive and is not a learner action; one listening point next to an active one is fine.
    [GeneratedRegex(@"^\W*(?:(?:the\s+)?(?:students?|learners?)\s+)?(?:listens?|listening)\b|^\W*(?:و\s*)?(?:يستمع|تستمع|يستمعون|يستمعوا|ينصت|ينصتون|يصغي|يصغون)(?:\s|$)",
        RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ListeningOnly();

    private static readonly string[] SupportWords = ["دعم", "support"];
    private static readonly string[] ExtensionWords = ["توسع", "اثراء", "extension", "extend", "challenge"];

    /// <summary>Returns the first problem (a short English reason for the log), or null when the preparation meets every rule.</summary>
    public static string? Problem(IReadOnlyList<TeacherStudioSection> sections, string language)
    {
        string Body(string key) => sections.FirstOrDefault(x => x.Key == key)?.Body ?? "";

        var outcomes = ItemBreak().Split(Body("Outcomes")).Count(item => SourceSupport.ContentTerms(item).Count >= 3);
        if (outcomes is < 2 or > 3) return $"outcomes: {outcomes} meaningful outcome(s), 2 or 3 required";

        var explanation = ArabicText.Normalize(Body("ExplanationTeacher")).ToLowerInvariant();
        if (!SupportWords.Any(explanation.Contains)) return "differentiation: no support step for struggling students";
        if (!ExtensionWords.Any(explanation.Contains)) return "differentiation: no extension step for advanced students";

        foreach (var stage in new[] { "Engagement", "Explanation", "Elaboration", "Closing" })
        {
            var teacher = Body(stage + "Teacher");
            var learner = Body(stage + "Learner");
            if (ArabicText.Normalize(teacher).Trim() == ArabicText.Normalize(learner).Trim()) return $"actions: {stage} learner action copies the teacher action";
            var learnerPoints = ItemBreak().Split(learner).Where(item => SourceSupport.ContentTerms(item).Count > 0).ToList();
            if (learnerPoints.Count > 0 && learnerPoints.All(point => ListeningOnly().IsMatch(point.Trim())))
                return $"actions: {stage} learner action is only listening";
            var teacherTerms = SourceSupport.ContentTerms(teacher);
            // P4: same word family (ActionTermMatching) as well as the engine's stem match.
            if (!SourceSupport.ContentTerms(learner).Any(term => teacherTerms.Any(t => SourceSupport.StemsMatch(t, term) || ActionTermMatching.SameWord(t, term))))
                return $"actions: {stage} learner action does not respond to the teacher action";
        }
        return null;
    }
}
