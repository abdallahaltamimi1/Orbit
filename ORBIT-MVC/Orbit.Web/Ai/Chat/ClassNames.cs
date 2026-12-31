using System.Text.RegularExpressions;
using Orbit.Web.Areas.School.Models.AcademicYears;

namespace Orbit.Web.Ai.Chat;

/// <summary>
/// The classes that a text names, in both ways people write them: "9 A", "9أ", and "التاسع أ". Schools store "Grade 9 A" or "الصف التاسع أ", so a class is compared by its grade and its letter
/// and not by how it is spelled.
/// </summary>
public static partial class ClassNames
{
    /// <param name="At">Where it stands in the text.</param>
    /// <param name="Words">As it stands there, without "and" or "in" joined to it.</param>
    public sealed record Named(int Level, char Letter, int At, string Words);

    // "و" is left out: in "9 و 10" it is the word for "and".
    private const string Latin = "abcdefgh", Arabic = "ابجدهوزح";
    [GeneratedRegex(@"(?<=(?<![\p{L}\d])[وبلف]?)(?<level>1[0-2]|[1-9]) ?(?<letter>[a-hا-هي])(?![\p{L}\d])|(?<![\p{L}\d])([وبلف](?=ال)|لل|[وف]?ب(?=ال))?(?<name>\p{IsArabic}{3,}( عشر)?) (?<letter>[ا-هي])(?![\p{L}\d])")] private static partial Regex Class();

    /// <param name="text">Cleaned words (<see cref="ChatWords.Clean"/>).</param>
    public static IEnumerable<Named> In(string text)
    {
        foreach (Match m in Class().Matches(text))
        {
            var name = m.Groups["name"];
            var level = m.Groups["level"].Success ? int.Parse(m.Groups["level"].Value) : Level(name.Value) ?? (Joined(name.Value) ? Level(name.Value[1..]) : null) ?? 0;
            if (level > 0) yield return new(level, One(m.Groups["letter"].Value[0]), m.Index, name.Success ? text[(m.Value.StartsWith("لل", StringComparison.Ordinal) ? m.Index : name.Index + (Level(name.Value) is null ? 1 : 0))..(m.Index + m.Length)] : m.Value);
        }
    }

    private static int? Level(string name) => GradeNames.FindStandardLevel(name) ?? GradeNames.FindStandardLevel("ال" + name);
    /// <summary>"وتاسع" is "and ninth".</summary>
    private static bool Joined(string name) => name.Length > 3 && name[0] is 'و' or 'ب' or 'ل' or 'ف';

    /// <summary>Whether a stored class is the one that somebody wrote. Any further word makes it another one: "School B grade 9 A" is no class of this school.</summary>
    public static bool Same(string stored, string written) => Alone(ChatWords.Clean(written)) && In(ChatWords.Clean(written)).Take(2).ToList() is [var wanted] && In(ChatWords.Clean(stored)).Take(2).ToList() is [var own] && (own.Level, own.Letter) == (wanted.Level, wanted.Letter);

    private static readonly HashSet<string> Filling = ChatWords.Clean("grade class section the صف الصف شعبة الشعبة").Split(' ').ToHashSet();
    private static bool Alone(string text) => In(text).Take(2).ToList() is [var one] && text.Remove(one.At, Math.Min(text.Length - one.At, text.IndexOf(one.Words, one.At, StringComparison.Ordinal) - one.At + one.Words.Length)).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(Filling.Contains);

    // Schools count their sections أ ب ج د or A B C D.
    private static char One(char letter) => Arabic.IndexOf(letter) is >= 0 and var at ? Latin[at] : letter;
}
