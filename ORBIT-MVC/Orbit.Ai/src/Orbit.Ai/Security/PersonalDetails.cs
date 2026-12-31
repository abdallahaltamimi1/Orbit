using System.Text.RegularExpressions;

namespace Orbit.Ai.Security;

/// <summary>
/// Finds contact details, identity numbers and stated names in text a person typed, before it may leave ORBIT. It is deliberately narrow, so that the
/// numbers of a science lesson are not mistaken for a phone number. It cannot recognise a name inside an ordinary sentence.
/// </summary>
public static partial class PersonalDetails
{
    [GeneratedRegex(@"[\w.+-]+@[\w-]+\.[\w.-]+")] private static partial Regex Email();
    // An international number, or a Jordanian mobile number.
    [GeneratedRegex(@"(?<![\d.,])(?:(?:\+|00)[1-9]\d{9,13}|(?:\+|00)962[ -]?7[789](?:[ -]?\d){7}|07[789][ -]?\d{3}[ -]?\d{4})(?!\d)")] private static partial Regex Phone();
    [GeneratedRegex(@"(?:الرقم الوطني|رقم الهوية|رقم جواز|national (?:id|number)|passport (?:no|number))\D{0,20}\d{6,}", RegexOptions.IgnoreCase)] private static partial Regex Identity();
    [GeneratedRegex(@"\bmy name is\b|\bstudent(?:'s)? name\s*(?:is\b|:)|(?:أنا|انا) اسمي\b|\bاسم الطالبة?\s*(?:هو\b|هي\b|[:：])", RegexOptions.IgnoreCase)] private static partial Regex Name();

    public static bool Found(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        // Arabic-Indic digits are read as ordinary ones.
        var plain = string.Concat(text.Select(c => char.IsDigit(c) ? (char)('0' + (int)char.GetNumericValue(c)) : c));
        return Email().IsMatch(plain) || Phone().IsMatch(plain) || Identity().IsMatch(plain) || Name().IsMatch(plain);
    }
}
