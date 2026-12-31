using Orbit.Web.Documents;
using Orbit.Web.Models;

namespace Orbit.Web.Recruitment;

/// <summary>
/// Turns a text into words that can be compared, also between Arabic and English. ORBIT knows the names of the school subjects and of the common teaching
/// skills in both languages, so "Physics" and "الفيزياء" both become the sign "subject:…". Every other word is compared as it is written.
/// </summary>
public sealed class RequirementWords
{
    private sealed record KnownName(string Sign, IReadOnlyList<string> Words);

    /// <summary>Words that carry no requirement of their own, such as "good", "experience in" or "teacher".</summary>
    private static readonly HashSet<string> Empty = [.. CvParser.PlainWords("""
        a an and or the of in on at for to with by as is are be able ability must should has have having required requirement requirements preferred minimum least good strong excellent very
        knowledge experience experienced skill skills using use degree certificate teacher teachers teaching teach instructor language school schools higher above field major specialization specialisation holder
        و او في من على الى مع عن ب ان يكون تكون لديه لديها لدى قادر القدرة قدرة يجب مطلوب مطلوبة يفضل يشترط حد ادنى الأقل اقل جيد جيدة ممتاز ممتازة قوي قوية معرفة خبرة خبرات مهارة مهارات استخدام
        درجة شهادة معلم معلمة مدرس مدرسة معلمين تدريس تعليم لغة مدارس أعلى فأعلى تخصص بتخصص مجال حاصل حاصلة
        """)];

    private readonly List<KnownName> names;

    public RequirementWords(IReadOnlyList<CvSubject> subjects)
    {
        var all = subjects.SelectMany(subject => new[] { (Sign: SubjectSign(subject.Id), Name: subject.English), (Sign: SubjectSign(subject.Id), Name: subject.Arabic ?? "") })
            .Concat(PortfolioText.Skills.SelectMany((skill, at) => new[] { (Sign: "skill:" + at, Name: skill.Arabic), (Sign: "skill:" + at, Name: skill.English) }));
        // The longest name comes first: "Computer Science" must be found before "Science".
        names = [.. all.Select(item => new KnownName(item.Sign, CvParser.PlainWords(item.Name))).Where(item => item.Words.Count > 0).OrderByDescending(item => item.Words.Count)];
    }

    public static string SubjectSign(Guid id) => "subject:" + id;
    public static bool IsKnown(string word) => word.Contains(':');

    /// <summary>What a requirement asks for: known names as signs, and the other words that carry a meaning.</summary>
    public HashSet<string> Asked(string text)
    {
        var (signs, others) = Read(text);
        return [.. signs, .. others.Where(word => !Empty.Contains(word))];
    }

    /// <summary>What a piece of evidence shows: its signs, its words, and the words of the known names in both languages.</summary>
    public HashSet<string> Shown(string text)
    {
        var (signs, _) = Read(text);
        return [.. signs, .. CvParser.PlainWords(text), .. names.Where(name => signs.Contains(name.Sign)).SelectMany(name => name.Words)];
    }

    private (HashSet<string> Signs, List<string> Others) Read(string text)
    {
        var signs = new HashSet<string>();
        var words = CvParser.PlainWords(text).ToList();
        foreach (var name in names)
        {
            if (!name.Words.All(part => words.Any(word => Same(word, part)))) continue;
            signs.Add(name.Sign);
            words.RemoveAll(word => name.Words.Any(part => Same(word, part)));
        }
        return (signs, words);
    }

    /// <summary>"Mathematics" is "Math". Short words must be equal, because "art" also begins "article".</summary>
    private static bool Same(string word, string part) => word == part || part.Length >= 4 && word.StartsWith(part, StringComparison.Ordinal);
}
