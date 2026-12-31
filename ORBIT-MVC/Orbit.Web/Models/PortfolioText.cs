namespace Orbit.Web.Models;

/// <summary>
/// The choices of the professional portfolio and how its stored text is shown. The database keeps plain text: one skill per line, and one record per line
/// with its parts separated by " · ". A choice is stored in Arabic and shown in the reader's language. Text that a teacher typed is shown as it is, so
/// everything written before these choices existed stays readable.
/// </summary>
public static class PortfolioText
{
    public const string Separator = " · ";
    public const int MaxYears = 40;

    public static readonly (string Arabic, string English)[] Degrees =
        [("دبلوم", "Diploma"), ("بكالوريوس", "Bachelor's degree"), ("دبلوم عالٍ", "Higher diploma"), ("ماجستير", "Master's degree"), ("دكتوراه", "Doctorate")];
    public static readonly (string Arabic, string English)[] CertificateKinds = [("شهادة", "Certificate"), ("دورة تدريبية", "Training course")];
    public static readonly (string Arabic, string English) Present = ("حتى الآن", "Present");
    public static readonly (string Arabic, string English)[] Skills =
    [
        ("إدارة الصف", "Classroom management"), ("التدريس التفاعلي", "Interactive teaching"), ("التعلم التعاوني", "Cooperative learning"),
        ("التعلم القائم على المشاريع", "Project-based learning"), ("التعلم بالاستقصاء", "Inquiry-based learning"), ("التعليم المتمايز", "Differentiated instruction"),
        ("التعلم المدمج", "Blended learning"), ("التعليم عن بُعد", "Online teaching"), ("تخطيط الدروس", "Lesson planning"), ("تصميم المناهج", "Curriculum design"),
        ("التقويم وبناء الاختبارات", "Assessment and test design"), ("تحليل نتائج الطلبة", "Analysing student results"), ("إعداد أوراق العمل", "Preparing worksheets"),
        ("تصميم العروض التعليمية", "Designing teaching presentations"), ("استخدام التكنولوجيا في التعليم", "Educational technology"), ("التجارب والمختبرات", "Experiments and laboratories"),
        ("دعم صعوبات التعلم", "Supporting learning difficulties"), ("رعاية الموهوبين", "Teaching gifted students"), ("الإرشاد الطلابي", "Student guidance"),
        ("التواصل مع أولياء الأمور", "Communicating with parents"), ("التواصل الفعّال", "Effective communication"), ("العمل الجماعي", "Teamwork"),
        ("الأنشطة المدرسية", "School activities"), ("تدريب المعلمين", "Teacher training"), ("إدارة الوقت", "Time management")
    ];

    /// <summary>Every stored choice with its wording in the reader's language. The script of the editor uses the same list.</summary>
    public static IReadOnlyDictionary<string, string> Words() =>
        Degrees.Concat(CertificateKinds).Concat(Skills).Append(Present).ToDictionary(x => x.Arabic, x => ServerText.Say(x.Arabic, x.English));

    /// <summary>A choice in the reader's language, or the teacher's own words unchanged.</summary>
    public static string? Show(string? value)
    {
        foreach (var (arabic, english) in Degrees.Concat(CertificateKinds).Concat(Skills))
            if (arabic == value) return ServerText.Say(arabic, english);
        return value;
    }

    /// <summary>One record, for example "بكالوريوس · فيزياء · جامعة اليرموك · 2018".</summary>
    public static string Record(string line) => string.Join(Separator, line.Split(Separator).Select(part =>
        part.EndsWith("- " + Present.Arabic, StringComparison.Ordinal) ? part.Replace(Present.Arabic, ServerText.Say(Present.Arabic, Present.English)) : Show(part)));

    public static string Years(int count) => ServerText.Say(
        count switch { 0 => "أقل من سنة", 1 => "سنة واحدة", 2 => "سنتان", <= 10 => $"{count} سنوات", _ => $"{count} سنة" },
        count switch { 0 => "Less than a year", 1 => "1 year", _ => $"{count} years" });
}
