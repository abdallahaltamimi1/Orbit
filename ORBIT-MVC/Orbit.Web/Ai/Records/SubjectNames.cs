namespace Orbit.Web.Ai.Records;

/// <summary>
/// The names of the common school subjects in both languages. A school may write "Physics" while a student asks about "الفيزياء". Only the comparison uses this: what is shown is always
/// the name the school gave the subject.
/// </summary>
public static class SubjectNames
{
    // The first word of a row is found in the longer ones too: "math" in "mathematics" and "انجليزي" in "الإنجليزية".
    private static readonly string[][] Same =
    [
        ["physics", "فيزياء"], ["chemistry", "كيمياء"], ["biology", "أحياء"], ["math", "رياضيات"], ["science", "علوم"], ["english", "إنجليزي"], ["arabic", "عربي"], ["history", "تاريخ"],
        ["geography", "جغرافيا"], ["computer", "حاسوب"], ["islamic", "إسلامي"], ["french", "فرنسي"], ["social", "اجتماعي"], ["national", "وطني"], ["sport", "رياضية"], ["physical education", "رياضية"], ["music", "موسيقى"], ["financial", "مالية"]
    ];
    private static readonly string[][] Keys = Same.Select(row => row.Select(RecordArgs.Key).ToArray()).ToArray();

    /// <summary>The same subject in the other language, as comparison keys. Empty when the words name no known subject.</summary>
    public static IEnumerable<string> Others(string words)
    {
        var key = RecordArgs.Key(words);
        // "computer science" and "علوم الحاسوب" name one subject, and "science" alone another.
        return Keys.Where(row => row.Any(name => key.Contains(name, StringComparison.Ordinal))).SelectMany(row => row).Where(name => !key.Contains(name, StringComparison.Ordinal));
    }

    /// <summary>Whether the text holds the words, in either language when they name a subject.</summary>
    public static bool Holds(string text, string words)
    {
        var key = RecordArgs.Key(text);
        return key.Contains(RecordArgs.Key(words), StringComparison.Ordinal) || Others(words).Any(name => key.Contains(name, StringComparison.Ordinal));
    }
}
