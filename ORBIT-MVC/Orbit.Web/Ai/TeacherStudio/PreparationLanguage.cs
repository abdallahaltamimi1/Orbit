namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// The language a lesson preparation is written in and exported in. ORBIT is fully localized: an Arabic preparation uses only Arabic
/// system labels and a right-to-left layout; an English one uses only English labels and a left-to-right layout.
///
/// Where the language comes from (in this order):
///   1. the language the teacher explicitly chose for this preparation on the Prepare page;
///   2. otherwise the current interface language, as the default.
/// The chosen value is saved on the draft (TeacherAiDraft.Language). Every later step (regenerating a section, exporting) reads the
/// SAVED value, so switching the interface language later never changes an existing preparation.
/// </summary>
public static class PreparationLanguage
{
    public const string Arabic = "ar";
    public const string English = "en";

    public static readonly IReadOnlyList<string> All = [Arabic, English];

    public static bool IsSupported(string? code) => code == Arabic || code == English;

    /// <summary>Example: Choose("en", "ar") = "en" (the teacher chose); Choose(null, "ar") = "ar" (interface default).</summary>
    public static string Choose(string? teacherChoice, string interfaceLanguage)
    {
        if (IsSupported(teacherChoice)) return teacherChoice!;
        return interfaceLanguage == Arabic ? Arabic : English;
    }

    public static bool IsRightToLeft(string language) => language == Arabic;
}
