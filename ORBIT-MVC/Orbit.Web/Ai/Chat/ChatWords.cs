using System.Text.RegularExpressions;
using Orbit.Ai.Text;

namespace Orbit.Web.Ai.Chat;

/// <summary>
/// The words of one question, ready to compare. A cue matches at the start of a word, so "assignment" also finds "assignments", and an Arabic word is found
/// behind "ال", "و", "ب" and "ل" too. A cue that ends with a space must be the whole word: "new " does not find "Newton".
/// </summary>
public sealed partial class ChatWords
{
    private static readonly string[] Prefixes = ["", "ال", "و", "ف", "ب", "ل", "لل", "وال", "بال", "فال"];
    private readonly string _text;

    public ChatWords(string question) => _text = " " + Clean(question) + " ";

    public string Text => _text.Trim();
    public int Count => _text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    public bool Has(IEnumerable<string> cues) => cues.Any(cue =>
    {
        var wanted = Clean(cue) + (cue.EndsWith(' ') ? " " : "");
        return wanted[0] is >= '؀' and <= 'ۿ' ? Prefixes.Any(p => _text.Contains(" " + p + wanted, StringComparison.Ordinal)) : _text.Contains(" " + wanted, StringComparison.Ordinal);
    });

    /// <summary>Every group has a word in the question.</summary>
    public bool HasAll(string[][] groups) => groups.All(Has);
    public bool StartsWith(IEnumerable<string> cues) => cues.Any(cue => _text.StartsWith(" " + Clean(cue) + (cue.EndsWith(' ') ? " " : ""), StringComparison.Ordinal));
    /// <summary>The same question without its first words.</summary>
    public ChatWords Skip(int words) => new(string.Join(' ', _text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(words)));
    public ChatWords Take(int words) => new(string.Join(' ', _text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(words)));

    /// <summary>One spelling for each letter, no diacritics, and a space for everything that is not a letter or a digit.</summary>
    public static string Clean(string text) => Spaces().Replace(new string(ArabicText.Normalize(text).Replace("'", "").Replace("’", "")
        .Select(ch => char.IsLetterOrDigit(ch) ? ch : ' ').ToArray()), " ").Trim();

    /// <summary>True for Arabic, false for English, null when there are no letters to tell by.</summary>
    public static bool? IsArabic(string text)
    {
        var letters = text.Count(char.IsLetter);
        return letters == 0 ? null : text.Count(ch => ch is >= '؀' and <= 'ۿ') * 2 >= letters;
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}
