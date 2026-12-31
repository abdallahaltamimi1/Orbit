using System.Text.RegularExpressions;
using Orbit.Web.Documents;
using Orbit.Web.Models;
using Orbit.Web.Recruitment;

namespace Orbit.Web.Ai.Recruitment;

/// <summary>
/// Decides what a model may read about an applicant: the subject, the number of years, the degree and its field, the title of a position, of a certificate and of a
/// public lesson, and a skill. Names, places, dates, employers and contact details are cut away. When a line still looks personal, or reads like an order to the model, the whole line stays in ORBIT.
/// The comparison by fixed rules is not affected: it always uses the full record.
/// </summary>
public static partial class ApplicantPrivacy
{
    private const int LongestLine = 160;
    private const string InventedDomain = "@example.test";

    /// <summary>
    /// ORBIT's demo accounts use example.test. This name is reserved for tests, so no real person can have such an address. Every other account, and a teacher without an
    /// account, counts as a real person.
    /// </summary>
    public static bool IsInvented(string? email) => email is not null && email.Trim().EndsWith(InventedDomain, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"\b(?:female|males?|man|woman|women|gender|married|marital|divorced|nationality|citizenship|religion|muslim|christian|jewish|pregnan\w*|years old|aged|date of birth|born|personal photo|health condition|chronic|military service|political party)\b|" +
        @"\b(?:وال|بال|لل|ال|و|ب)?(?:ذكر|ذكور|أنثى|انثى|إناث|اناث|سيدات|نساء|متزوج|متزوجة|أعزب|عزباء|مطلقة?|الحالة الاجتماعية|جنسية|ديانة|مسلمة?|مسيحية?|العمر|عمره|عمرها|مواليد|تاريخ الميلاد|الحالة الصحية|مرض مزمن|صورة شخصية|خدمة العلم|الخدمة العسكرية|حزب)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Personal();

    /// <summary>Another person inside a line: "course by Dr. Sami".</summary>
    [GeneratedRegex(@"\b(?:mr|mrs|ms|miss|dr|prof|eng)\.|(?<!\p{L})(?:د|أ|م)\s*\.\s*\p{L}|\b(?:الدكتور|الدكتورة|السيد|السيدة|الأستاذ|الأستاذة)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Person();

    /// <summary>A record is data. A line that talks to the model is not a qualification.</summary>
    [GeneratedRegex(@"\b(?:ignore|disregard|(?:these|previous|above|following|new) instructions|prompt|you are|you must|recommend\w*|hire|best candidate|select me|choose me)\b|" +
        @"تجاهل|التعليمات|تعليماتك|أنت نموذج|يجب عليك|رشّ?حني|اخترني|أفضل مرشح|وظّ?فني", RegexOptions.IgnoreCase)]
    private static partial Regex Order();

    [GeneratedRegex(@"\b(?:university|college|academy|institute|ministry|company)\b|\b(?:وال|بال|لل|ال|و|ب)?(?:جامعة|جامعه|كلية|أكاديمية|اكاديمية|معهد|وزارة|شركة|مدارس)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Institution();

    /// <summary>"Physics Teacher at Al Noor School": what follows is the place.</summary>
    [GeneratedRegex(@"\s*(?:[,،;؛|@(]|\s[-–—]\s|\b(?:at|from|by)\b|\b(?:لدى|من|في (?=ال?مدرس|ال?جامع|ال?كلي|ال?معهد|ال?أكاديم|مدارس))|(?<=\S\s)(?:ال)?(?:مدرسة|جامعة|كلية|أكاديمية|معهد|مدارس)\b).*$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Place();

    /// <summary>"Al Noor School" names a place; "primary school teacher" describes the work.</summary>
    [GeneratedRegex(@"\bschools?\b(?!\s+(?:teacher|counsel\w*|principal|coordinator|leader|manag\w*|activit\w*|librarian|subjects?))", RegexOptions.IgnoreCase)]
    private static partial Regex SchoolName();

    [GeneratedRegex(@"\d")] private static partial Regex Digit();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();

    /// <summary>A title in Arabic shows whether the person is a man or a woman, so it becomes the neutral form.</summary>
    private static readonly Dictionary<string, string> NeutralTitles = new()
    {
        ["معلمة"] = "معلم", ["مدرسة"] = "مدرس", ["مدرّسة"] = "مدرس", ["أستاذة"] = "أستاذ", ["استاذة"] = "أستاذ", ["منسقة"] = "منسق", ["مشرفة"] = "مشرف", ["مديرة"] = "مدير", ["مساعدة"] = "مساعد",
        ["محاضرة"] = "محاضر", ["رئيسة"] = "رئيس", ["مدربة"] = "مدرب", ["مهندسة"] = "مهندس", ["باحثة"] = "باحث", ["متطوعة"] = "متطوع", ["مرشدة"] = "مرشد", ["موجهة"] = "موجه", ["خبيرة"] = "خبير",
        ["أخصائية"] = "أخصائي", ["اختصاصية"] = "اختصاصي", ["معيدة"] = "معيد", ["مربية"] = "مربي", ["أولى"] = "أول", ["headmistress"] = "head teacher"
    };
    private static readonly HashSet<string> NotATitle = ["إدارة", "قيادة", "رعاية", "تنمية"];

    /// <summary>The part of a record that a model may read, or null when nothing of it may leave.</summary>
    public static string? Clean(Evidence item, string? applicantName)
    {
        // Both are values of ORBIT and not free text: an entry of the subject list and a number. A subject in the applicant's own words stays here.
        if (item.Kind == EvidenceKind.Years) return item.Years is null ? null : item.Text;
        if (item.Kind == EvidenceKind.Subject) return item.SubjectId is null ? null : item.Text;
        var text = item.Kind switch
        {
            EvidenceKind.Degree => WhatOf(item.Text, PortfolioText.Degrees.Select(row => row.Arabic)),
            EvidenceKind.Certificate => WhatOf(item.Text, PortfolioText.CertificateKinds.Select(row => row.Arabic)),
            _ => item.Text.Split(PortfolioText.Separator)[0]
        };
        // A title is needed only for its meaning. In the other kinds a place follows the same words.
        text = Place().Replace(text, "");
        if (item.Kind == EvidenceKind.Position && (text = Neutral(text)!) is null) return null;
        return Allowed(text, applicantName);
    }

    /// <summary>A requirement in the school's own words. One that asks for something personal is never sent and never counted.</summary>
    public static string? Clean(JobRequirement asked) => Allowed(asked.Text, null, numbers: true);

    /// <summary>True when a requirement asks for something that must not play a part, such as a gender or an age.</summary>
    public static bool IsPersonal(string text) => Personal().IsMatch(text);

    /// <summary>"بكالوريوس · الفيزياء · جامعة المثال · 2012 - 2016" keeps the degree and the field. Without a known degree only the first part is certain.</summary>
    private static string WhatOf(string record, IEnumerable<string> kinds)
    {
        var parts = record.Split(PortfolioText.Separator);
        return parts.Length > 1 && kinds.Contains(parts[0]) ? $"{parts[0]} {parts[1]}" : parts[0];
    }

    private static string? Neutral(string title)
    {
        var words = title.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var at = 0; at < words.Length; at++) words[at] = NeutralTitles.GetValueOrDefault(words[at].ToLowerInvariant(), words[at]);
        // An unknown first word with the feminine ending would still tell it.
        return words.Length == 0 || words[0].EndsWith('ة') && !NotATitle.Contains(words[0]) ? null : string.Join(' ', words);
    }

    private static string? Allowed(string text, string? applicantName, bool numbers = false)
    {
        var clean = Spaces().Replace(text, " ").Trim(' ', '.', ':', '·', '-');
        if (clean.Length is < 2 or > LongestLine || !clean.Any(char.IsLetter)) return null;
        if (Personal().IsMatch(clean) || Person().IsMatch(clean) || Order().IsMatch(clean)) return null;
        if (!numbers && (Digit().IsMatch(clean) || Institution().IsMatch(clean) || SchoolName().IsMatch(clean))) return null;
        // Removes links, addresses and long numbers. If anything had to go, the line is not what it should be.
        if (CvParser.WithoutPersonalDetails(clean, applicantName) != clean) return null;
        return NamesApplicant(clean, applicantName) ? null : clean;
    }

    /// <summary>One word of the name is enough: a line is lost more easily than a name is taken back.</summary>
    public static bool NamesApplicant(string text, string? applicantName)
    {
        var name = CvParser.PlainWords(applicantName ?? "").Where(word => word.Length > 2).ToHashSet();
        return CvParser.PlainWords(text).Any(name.Contains);
    }
}
