using Orbit.Ai.Security;

namespace Orbit.Web.Ai.Chat;

/// <summary>
/// Recognises a short, clear question about the person's own timetable ("شو جدولي اليوم؟", "What is my schedule tomorrow?") by its words.
/// Why: it is asked every day, it has one meaning, and the hosted model can be slow or unavailable.
/// It only names the record tool. The tool checks the person and reads their own timetable. "ادخل جدولي" never comes here: it is a move (PageRequest).
/// </summary>
public static class OwnTimetable
{
    private const int MaxWords = 7, MaxFollowUpWords = 3;
    private static readonly string[] Mine = ["جدولي", "حصصي", "عندي حصص", "حصص عندي", "my schedule", "my timetable", "my class schedule"];
    private static readonly string[] Asks = ["شو ", "ايش ", "ما ", "ماذا", "اعرض", "ورجيني", "فرجيني", "وريني", "احكيلي", "what", "whats", "show me", "tell me"];
    private static readonly string[] Days = ["اليوم", "بكرا", "بكره", "غدا ", "أحد ", "اثنين", "اتنين", "ثلاثاء", "أربعاء", "خميس", "جمعة", "سبت",
        "today", "tomorrow", "sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"];
    // A question that only mentions the timetable: about a problem, a change, a comparison or a figure of it.
    private static readonly string[] SomethingElse = ["غلط", "مشكلة", "أغير", "تغيير", "تعديل", "ليش", "لماذا", "كيف", "كم ", "وين", "wrong", "problem", "change", "why ", "how ", "where", "واجب", "امتحان", "assignment", "exam"];

    /// <param name="last">What the question before was about, so that "وبكرا؟" after "شو جدولي اليوم؟" is about the timetable too.</param>
    public static ReadIntent? Read(AiRole role, ChatWords words, ReadIntent? last)
    {
        var tool = role switch { AiRole.Student => "student.schedule", AiRole.Teacher => "teacher.schedule", _ => null };
        if (tool is null || words.Count > MaxWords || words.Has(SomethingElse)) return null;
        var day = words.Has(Days);
        var followUp = last?.Id == tool && day && words.Count <= MaxFollowUpWords;
        if (!followUp && !(words.Has(Mine) && (day || words.StartsWith(Asks)))) return null;
        // The tool finds the day in the words itself.
        return new(tool, day ? new Dictionary<string, string> { ["day"] = words.Text } : new Dictionary<string, string>());
    }
}
