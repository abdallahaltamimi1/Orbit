using System.Text.RegularExpressions;

namespace Orbit.Web.Documents;

/// <summary>
/// The part of a CV that may leave ORBIT when the teacher agrees to it: education, experience, certificates, skills and the summary, without personal details.
/// It cannot recognise every name inside a sentence, so the teacher also sees the exact text, and can change it, before it is sent.
/// </summary>
public static partial class CvParser
{
    public const int MaxShared = 9000;

    [GeneratedRegex(@"(?:https?://|www\.)\S+|\b(?:linkedin|facebook|github|instagram)\.com\S*", RegexOptions.IgnoreCase)] private static partial Regex Link();
    // Seven digits or more are a telephone or identity number. A period such as "2015 - 2020" is not.
    [GeneratedRegex(@"(?<![\d])(?!(?:19|20)\d\d\s*[-–—/]\s*(?:19|20)\d\d(?!\d))\+?\d(?:[ ().-]?\d){6,}(?!\d)")] private static partial Regex LongNumber();
    [GeneratedRegex(@"^(?:(?:full )?name|address|residence|date of birth|birth ?date|dob|born|place of birth|nationality|marital status|gender|sex|religion|national (?:id|number|no)|id (?:number|no)|passport(?: number| no)?|phone|telephone|tel|mobile|cell|whatsapp|e-?mail|linkedin|age|" +
        @"الاسم(?: الكامل| الرباعي)?|العنوان|مكان السكن|السكن|الإقامة|مكان الإقامة|تاريخ الميلاد|تاريخ ومكان الميلاد|مكان الولادة|مكان الميلاد|الجنسية|الحالة الاجتماعية|الحالة العائلية|الجنس|الديانة|العمر|الرقم الوطني|رقم الهوية|رقم جواز السفر|الهاتف|رقم الهاتف|الجوال|رقم الجوال|الموبايل|هاتف|جوال|البريد الإلكتروني|البريد|الإيميل)\s*[:：|-]", RegexOptions.IgnoreCase)] private static partial Regex PersonalLabel();

    /// <summary>The text for the AI reading. The part above the first heading, the contact details and the referees are left out completely.</summary>
    public static string Shared(string text, string? teacherName)
    {
        var parts = Split(text);
        var headed = parts.Count > 1;
        var lines = parts.Where(part => part.Section is not (Section.Personal or Section.References) && (part.Section != Section.Header || !headed)).SelectMany(part =>
            // Without any heading, the first lines are the name and the contact details, unless they already speak about work or study.
            part.Section == Section.Header ? part.Lines.Select(line => line.Text).SkipWhile((line, at) => at < 3 && line.Split(' ').Length <= 6 && !Role().IsMatch(line) && Degree(line) is null)
                : part.Lines.Select(line => (line.Bullet ? "- " : "") + line.Text).Prepend($"[{part.Section}]"));
        return WithoutPersonalDetails(string.Join('\n', lines), teacherName);
    }

    /// <summary>Removes addresses, numbers, labelled personal details and the teacher's name. The server repeats this on the text that comes back from the page.</summary>
    public static string WithoutPersonalDetails(string text, string? teacherName)
    {
        var names = Key(teacherName).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(word => word.Length > 1).ToHashSet();
        var lines = text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0 && !PersonalLabel().IsMatch(line.TrimStart('-', '•', ' ')))
            .Select(line => WithoutName(LongNumber().Replace(Link().Replace(Email().Replace(line, ""), ""), ""), names)).Where(line => line.Any(char.IsLetterOrDigit));
        var clean = string.Join('\n', lines);
        return clean.Length > MaxShared ? clean[..clean.LastIndexOf('\n', MaxShared)] : clean;
    }

    /// <summary>Two words of the name next to each other are the teacher. One alone may be the name of a school or a city, so it stays.</summary>
    private static string WithoutName(string line, HashSet<string> names)
    {
        var words = line.Split(' ').ToList();
        for (var from = 0; from < words.Count; from++)
        {
            var to = from;
            while (to < words.Count && names.Contains(Key(words[to]))) to++;
            if (to - from > 1) words.RemoveRange(from, to - from);
        }
        return string.Join(' ', words);
    }
}
