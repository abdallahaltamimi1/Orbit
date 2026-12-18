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
///   - Complementary actions: each learner action shares at least one content word with its teacher action (the same activity seen from
///     the student side) and is not a copy of it.
/// Language is NOT judged here: the approved Phase 2C rule (<see cref="PreparationContentLanguage"/>) already refuses a wrong-language
/// answer and, unlike Phase 1's plain Arabic-letter ratio, does not punish equations, SI units and Latin symbols inside Arabic text.
/// Content limits (no invented facts, numbers, formulas or examples) are enforced by the engine's verifier, which sees the sources.
/// </summary>
public static partial class PreparationQuality
{
    [GeneratedRegex(@"(?m)^\s*[-*•–]\s*|(?<=[.!؟?])\s+")] private static partial Regex ItemBreak();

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
            var teacherTerms = SourceSupport.ContentTerms(teacher);
            if (!SourceSupport.ContentTerms(learner).Any(term => teacherTerms.Any(t => SourceSupport.StemsMatch(t, term))))
                return $"actions: {stage} learner action does not respond to the teacher action";
        }
        return null;
    }
}
