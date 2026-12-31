using Microsoft.Extensions.Localization;
using Orbit.Web.Ai.StudentLearning.Validation;

namespace Orbit.Web.Ai.StudentLearning;

/// <summary>
/// What a student reads when a lesson cannot start: what happened, in one heading, and what to do next. The page script and the page without JavaScript show the same
/// object, so both say the same.
/// </summary>
/// <param name="Problem">True only when something failed in ORBIT. It is shown in red; everything the student can put right is amber.</param>
/// <param name="Icon">A name of OrbitIcons.</param>
/// <param name="Label">The line before the topics, or null when there are none.</param>
public sealed record TopicFeedback(string Kind, string Title, string Text, bool Problem, string Icon, string? Label, IReadOnlyList<string> Topics)
{
    /// <summary>The icons that can appear, so that the page can prepare them.</summary>
    public static readonly string[] Icons = ["edit", "book", "grad", "school", "info", "shield", "alert"];

    /// <param name="topic">What the student wrote. It is only text here; the views encode it.</param>
    /// <param name="place">The chosen subject and grade. Null when none was chosen.</param>
    public static TopicFeedback For(string? status, string? topic, StudentCurriculumChoice? place, TopicGuidance? guidance, bool arabic, IStringLocalizer text)
    {
        var topics = guidance?.Topics ?? [];
        // The codes of the engine and the gate become the few situations a student can tell apart. A code nobody planned for is a failure, never the student's mistake.
        var (kind, icon) = status switch
        {
            CurriculumGate.Unclear => ("Unclear", "edit"),
            CurriculumGate.Misspelled when topics.Count > 0 => ("Misspelled", "edit"),
            CurriculumGate.Unrelated when place is not null => ("Unrelated", "book"),
            CurriculumGate.NotCovered when place is not null => (guidance?.Grade is null ? "NotCovered" : "OtherGrade", "grad"),
            "SchoolMaterialsOnly" => ("School", "school"),
            "QuotaClosed" or "ExternalNotAllowed" => ("Account", "info"),
            "SchoolMaterialPrivate" => ("Private", "school"),
            "PersonalDetails" => ("Personal", "shield"),
            "SourcesUnavailable" => ("NoBook", "book"),
            "Invalid" => ("Invalid", "edit"),
            "Limit" => ("Limit", "info"),
            _ => ("Service", "alert")
        };
        var short_ = topic?.Trim() is { Length: > 60 } longText ? longText[..60].TrimEnd() + "…" : topic?.Trim() ?? "";
        object[] words = [short_, Subject(place?.Subject(arabic) ?? "", arabic), place?.Grade(arabic) ?? "", guidance?.Grade ?? "", topics.FirstOrDefault() ?? ""];
        return new(kind, text[$"Feedback.{kind}.Title", words].Value, text[$"Feedback.{kind}.Text", words].Value, kind == "Service", icon,
            topics.Count == 0 ? null : text[kind == "Misspelled" ? "Feedback.Choose" : "Feedback.Near"].Value, topics);
    }

    /// <summary>The curriculum stores "فيزياء"; in a sentence it is "الفيزياء".</summary>
    private static string Subject(string name, bool arabic) => arabic && name.Length > 0 && !name.Contains(' ') && !name.StartsWith("ال", StringComparison.Ordinal) ? "ال" + name : name;
}
