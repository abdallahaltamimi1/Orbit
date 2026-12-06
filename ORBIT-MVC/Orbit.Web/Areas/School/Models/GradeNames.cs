using System.Globalization;
using System.Text;

namespace Orbit.Web.Areas.School.Models.AcademicYears;

/// <summary>
/// The standard school grades 1-12 and the rules that decide whether a typed name means one of them.
/// Why this exists: a school may type "الصف الأول", "Grade 1", "first grade" or just "1". All of them are the SAME grade,
/// so the server must treat them as one name when it checks for duplicates (a grade's NumericLevel also drives promotion).
/// </summary>
public static class GradeNames
{
    public const int FirstLevel = 1;
    public const int LastLevel = 12;

    // Index 0 is level 1. Arabic names are written without the leading "الصف".
    private static readonly string[] ArabicOrdinals =
        ["الأول", "الثاني", "الثالث", "الرابع", "الخامس", "السادس", "السابع", "الثامن", "التاسع", "العاشر", "الحادي عشر", "الثاني عشر"];
    private static readonly string[] EnglishOrdinals =
        ["first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth", "eleventh", "twelfth"];
    private static readonly string[] EnglishCardinals =
        ["one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"];

    // Words that only say "this is a class/grade" and carry no level information.
    private static readonly HashSet<string> FillerWords = ["الصف", "صف", "grade", "class", "the", "level", "year"];

    // Every simplified spelling of a standard grade, mapped to its level. Built once.
    private static readonly Dictionary<string, byte> LevelBySpelling = BuildSpellings();

    /// <summary>The display name of a standard grade, for example "الصف الخامس" or "Grade 5".</summary>
    public static string StandardName(int level, bool arabic) =>
        arabic ? "الصف " + ArabicOrdinals[level - 1] : "Grade " + level.ToString(CultureInfo.InvariantCulture);

    /// <summary>Returns the level 1-12 when the text is a standard grade name in Arabic or English; otherwise null.</summary>
    public static byte? FindStandardLevel(string? name)
    {
        var words = Simplify(name).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => !FillerWords.Contains(word))
            .Select(RemoveArabicArticle)
            .ToArray();
        if (words.Length == 0) return null;
        return LevelBySpelling.TryGetValue(string.Join(' ', words), out var level) ? level : null;
    }

    /// <summary>
    /// The name to show to the user. A grade whose stored name is a standard name (even the old "5") is shown in the
    /// current language; a custom name such as "الروضة الأولى" is shown exactly as typed.
    /// </summary>
    public static string DisplayName(string storedName, bool arabic) =>
        FindStandardLevel(storedName) is byte level ? StandardName(level, arabic) : storedName;

    /// <summary>
    /// The value stored in Grades.NormalizedName (it is unique per school). Standard grades use their level digit,
    /// which is also what the existing section-creation flow stores, so every path produces the same key.
    /// </summary>
    public static string NormalizedKey(string name) =>
        FindStandardLevel(name) is byte level
            ? level.ToString(CultureInfo.InvariantCulture)
            : name.Trim().Normalize(NormalizationForm.FormKC).ToLowerInvariant();

    private static Dictionary<string, byte> BuildSpellings()
    {
        var spellings = new Dictionary<string, byte>();
        for (var level = FirstLevel; level <= LastLevel; level++)
        {
            var value = (byte)level;
            var digits = level.ToString(CultureInfo.InvariantCulture);
            var suffix = level switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
            spellings[digits] = value;
            spellings[digits + suffix] = value;
            spellings[EnglishOrdinals[level - 1]] = value;
            spellings[EnglishCardinals[level - 1]] = value;
            spellings[RemoveArabicArticle(Simplify(ArabicOrdinals[level - 1]))] = value;
        }
        return spellings;
    }

    // Lower-cases, turns Arabic-Indic digits into 0-9, unifies alef/yeh/teh-marbuta spellings, drops diacritics and punctuation.
    private static string Simplify(string? text)
    {
        var builder = new StringBuilder();
        foreach (var character in (text ?? "").Normalize(NormalizationForm.FormKD).ToLowerInvariant())
        {
            if (char.IsDigit(character)) builder.Append((int)char.GetNumericValue(character));
            else if (character is 'أ' or 'إ' or 'آ' or 'ٱ') builder.Append('ا');
            else if (character == 'ى') builder.Append('ي');
            else if (character == 'ة') builder.Append('ه');
            else if (character == 'ـ' || CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            else builder.Append(char.IsLetter(character) ? character : ' ');
        }
        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// The spelling of a name with case, diacritics, punctuation and Arabic alef/yeh/teh-marbuta variants removed, so
    /// "الروضة الأولى" and "الروضه الاولى" compare equal. Used to catch custom names that only differ by spelling.
    /// </summary>
    public static string SpellingKey(string? name) => Simplify(name);

    private static string RemoveArabicArticle(string word) =>
        word.Length > 3 && word.StartsWith("ال", StringComparison.Ordinal) ? word[2..] : word;
}
