using System.Text.RegularExpressions;
using Orbit.Ai.Text;
using Orbit.Web.Models;

namespace Orbit.Web.Documents;

/// <summary>One line of education, experience or certificates, in the parts that the dialogs of the portfolio use. From and To are years.</summary>
public sealed record CvRecord(string Kind, string Name, string Place, string From, string To);

/// <summary>What was found in a CV. An empty value means "not found" or "not certain": the teacher fills it in.</summary>
public sealed record CvDetails
{
    public string? Contact { get; init; }
    public string? Location { get; init; }
    public string? Bio { get; init; }
    public string? Qualification { get; init; }
    public int? ExperienceYears { get; init; }
    public Guid? SubjectId { get; init; }
    public IReadOnlyList<CvRecord> Education { get; init; } = [];
    public IReadOnlyList<CvRecord> Positions { get; init; } = [];
    public IReadOnlyList<CvRecord> Certifications { get; init; } = [];
    public IReadOnlyList<string> Skills { get; init; } = [];
    /// <summary>Lines of education, experience or certificates that the rules could not read with certainty. They are counted, never guessed.</summary>
    public int Unclear { get; init; }
    /// <summary>True when the rules read the main parts and left nothing open. Otherwise the page may offer the other way of reading.</summary>
    public bool Complete => Unclear == 0 && Education.Count > 0 && Positions.Count > 0 && Skills.Count > 0;
}

/// <summary>A subject of the ORBIT catalogue with its two names.</summary>
public sealed record CvSubject(Guid Id, string English, string? Arabic);

/// <summary>
/// Reads a CV with plain rules: first the headings, then the lines below each heading. It works on text only, so it needs no database and no model, and
/// every rule can be tested. The rule for doubt is always the same: leave the value out.
/// </summary>
public static partial class CvParser
{
    private enum Section { Header, Personal, Summary, Education, Experience, Certificates, Skills, Other, References }
    private sealed record Line(string Text, bool Bullet);
    private sealed record Period(string From, string To);

    /* ---------- Words that the rules look for ---------- */

    private static readonly Dictionary<string, Section> Headings = new (Section Section, string Names)[]
    {
        (Section.Personal, "contact|contact information|contact details|contact info|personal information|personal details|personal data|المعلومات الشخصية|البيانات الشخصية|معلومات شخصية|بيانات شخصية|معلومات التواصل|بيانات التواصل|معلومات الاتصال|بيانات الاتصال|التواصل|للتواصل"),
        (Section.Summary, "summary|professional summary|career summary|profile|professional profile|personal profile|about|about me|personal statement|نبذة|نبذة عني|نبذة شخصية|نبذة مهنية|نبذة مختصرة|الملخص|الملخص المهني|الملخص الشخصي|ملخص مهني|من أنا"),
        (Section.Education, "education|academic background|educational background|academic qualifications|qualifications|academic history|education and qualifications|academic education|التعليم|المؤهلات العلمية|المؤهل العلمي|المؤهلات الأكاديمية|المؤهلات|المؤهلات الدراسية|التحصيل العلمي|الدراسة|الشهادات العلمية|الشهادات الأكاديمية|الدرجات العلمية|التعليم والمؤهلات|المسيرة الأكاديمية"),
        (Section.Experience, "experience|work experience|professional experience|teaching experience|employment|employment history|work history|career history|relevant experience|الخبرة|الخبرات|الخبرة العملية|الخبرات العملية|الخبرة المهنية|الخبرات المهنية|الخبرات الوظيفية|الخبرة الوظيفية|الخبرات التدريسية|الخبرة التدريسية|الخبرات السابقة|التاريخ الوظيفي|السجل الوظيفي|خبرات العمل"),
        (Section.Certificates, "certificates|certifications|certificates and training|training and certificates|training and certifications|licenses and certifications|training|training courses|courses|courses and certificates|professional development|workshops|courses and workshops|الدورات|الدورات التدريبية|الشهادات|الشهادات المهنية|الشهادات والدورات|الدورات والشهادات|التدريب|الدورات وورش العمل|ورش العمل|دورات تدريبية|الشهادات والدورات التدريبية|التطوير المهني"),
        (Section.Skills, "skills|key skills|core skills|technical skills|computer skills|soft skills|professional skills|teaching skills|personal skills|competencies|core competencies|areas of expertise|skills and competencies|المهارات|مهارات|المهارات الشخصية|المهارات التقنية|المهارات المهنية|المهارات التدريسية|المهارات الحاسوبية|مهارات الحاسوب|المهارات والقدرات|المهارات والكفايات|الكفايات"),
        (Section.Other, "languages|language|language skills|hobbies|interests|hobbies and interests|objective|career objective|awards|honors|achievements|awards and honors|projects|publications|research|volunteer work|volunteering|volunteer experience|activities|memberships|declaration|اللغات|المهارات اللغوية|الهوايات|الاهتمامات|الهدف الوظيفي|الهدف|الجوائز|الإنجازات|المشاريع|الأبحاث|المنشورات|العمل التطوعي|الأعمال التطوعية|التطوع|الأنشطة|العضويات"),
        (Section.References, "references|referees|reference|المراجع|المعرفون|المعرفين|الأشخاص المعرفون")
    }.SelectMany(row => row.Names.Split('|').Select(name => (Key: Joined(name), row.Section))).DistinctBy(row => row.Key).ToDictionary(row => row.Key, row => row.Section);

    private const string Month = @"(?:jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sept?(?:ember)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)\.?|" +
        "يناير|فبراير|مارس|[أا]بريل|مايو|يونيو|يوليو|[أا]غسطس|سبتمبر|[أا]كتوبر|نوفمبر|ديسمبر|كانون (?:ال)?(?:ثاني|[أا]ول)|شباط|[آا]ذار|نيسان|[أا]يار|حزيران|تموز|[آا]ب|[أا]يلول|تشرين (?:ال)?(?:ثاني|[أا]ول)";
    private const string Year = @"(?<!\d)(?:19[6-9]\d|20[0-4]\d)(?!\d)";
    private const string Point = @"(?:(?:" + Month + @")[ ,/-]*|(?:\d{1,2}[/.-]){1,2})?(?<y>" + Year + @")(?:[/.-]\d{1,2}(?!\d))?";
    private const string Now = @"(?<now>\b(?:present|now|current(?:ly)?|today|to date|ongoing)\b|(?:ال[آا]ن|الحاضر|الوقت الحالي|تاريخه|حالي[اً]*|اليوم)(?!\p{L}))";
    private const string To = @"\s*(?:[-–—~]|\b(?:to|until|till)\b|(?<!\p{L})(?:[إا]لى|و?حتى|و?لغاية)(?!\p{L}))[\s-–—]*(?:(?<!\p{L})(?:[إا]لى|حتى|لغاية)(?!\p{L})\s*)?";
    private const string UniversityWord = @"(?<!\p{L})(?:ال)?(?:جامعة|كلية|معهد|[أا]كاديمية)(?!\p{L})";
    private const string ArabicPlace = @"(?<!\p{L})(?:ال)?(?:مدرسة|مدارس|[أا]كاديمية|جامعة|كلية|معهد|مركز|شركة|وزارة|مؤسسة|روضة|جمعية|وكالة|منظمة|مديرية)(?!\p{L})";

    [GeneratedRegex("(?:" + Point + To + "(?:" + Point + "|" + Now + "))|(?:" + Now + @"\s*[-–—]\s*" + Point + @")|(?:\bsince\b|(?<!\p{L})منذ(?!\p{L}))\s*(?:عام|سنة)?\s*" + Point, RegexOptions.IgnoreCase)] private static partial Regex PeriodText();
    [GeneratedRegex("(?:(?:" + Month + @")[ ,/-]*|(?:\d{1,2}[/.-]){1,2})?(?<y>" + Year + @")(?:[/.-]\d{1,2}(?!\d)){0,2}(?:\s*م(?!\p{L}))?", RegexOptions.IgnoreCase)] private static partial Regex YearText();
    [GeneratedRegex(@"(?<!\p{L})(?:" + Month + @")(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex MonthText();

    // The order is the order of PortfolioText.Degrees, from the lowest to the highest. A longer name comes first where it contains a shorter one.
    [GeneratedRegex(@"\bhigh(?:er)? diploma\b|\bpostgraduate diploma\b|(?:ال)?دبلوم (?:ال)?عال[يٍ]?(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex HigherDiploma();
    [GeneratedRegex(@"\bdiploma\b|(?:ال)?دبلوم(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Diploma();
    [GeneratedRegex(@"\bbachelor(?:['’]?s)?(?: degree)?\b|\bb\.? ?sc\b\.?|\bb\.? ?ed\b\.?|\bb\.? ?eng\b\.?|(?-i:\bB\.?A\b\.?)|(?:ال)?بكالور[ي]?وس(?!\p{L})|(?:ال)?ليسانس(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Bachelor();
    [GeneratedRegex(@"\bmaster(?:['’]?s)?(?: degree)?\b|\bm\.? ?sc\b\.?|\bm\.? ?ed\b\.?|\bmba\b|(?-i:\bM\.?A\b\.?)|(?:ال)?ماجستير(?!\p{L})|(?:ال)?ماستر(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Master();
    [GeneratedRegex(@"\bph\.? ?d\b\.?|\bdoctorate\b|\bdoctor(?= of\b)|(?:ال)?دكتورا[هة](?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Doctorate();
    [GeneratedRegex(@"high school|secondary school (?:certificate|diploma)|\btawjihi\b|الثانوية العامة|توجيهي", RegexOptions.IgnoreCase)] private static partial Regex SchoolLeaving();
    [GeneratedRegex(@"\b(?:expect(?:s|ed|ing)?|in progress|candidate|ongoing|hop(?:e|ing) to|pursuing|studying|enrolled)\b|قيد (?:الدراسة|الإنجاز)|على مقاعد الدراسة|طالبة? (?:ماجستير|دكتوراه)|(?<!\p{L})(?:و?[أا]توقع|(?:ال)?متوقع|و?[أا]درس|حالي[اًّ]*|سوف|س[أا]نهي)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Unfinished();
    // "I worked as ..." tells a story. The rules read entries, and would cut names out of the middle of a sentence.
    [GeneratedRegex(@"(?:^|[.,;:\d] |\b(?:that|which|when|where|and|then) )I [a-z]|\bI['’](?:m|ve)\b|\b(?:my|our) \p{L}|^(?:worked|served) (?:as|at|in|for)\b|" +
        @"(?<!\p{L})[وف]?(?:[أا]نا|[أا]عمل|عملت|اشتغلت|[أا]درس|در[ّ]?ست|تخرجت|حصلت|نلت|[أا]حمل|التحقت|شاركت|حضرت|اجتزت|[أا]نهيت|[أا]كملت|قمت|توليت|[أا]توقع|لدي)(?!\p{L})", RegexOptions.Multiline)] private static partial Regex Story();
    [GeneratedRegex(@"\b(?:university|college|institute|academy|faculty)\b|" + UniversityWord, RegexOptions.IgnoreCase)] private static partial Regex University();
    [GeneratedRegex(@"\b(?:gpa|grade|average|with|honou?rs|rating)\b.*$|(?<!\p{L})(?:بتقدير|تقدير|بمعدل|معدل|المعدل|التقدير)(?!\p{L}).*$", RegexOptions.IgnoreCase)] private static partial Regex Mark();

    [GeneratedRegex(@"\b(?:teacher|instructor|lecturer|tutor|coordinator|supervisor|principal|trainer|counsell?or|professor|educator|assistant|specialist|manager|director|officer|engineer|developer|accountant|librarian|head of|head teacher|trainee|intern)\b|" +
        @"(?<!\p{L})(?:ال)?(?:معلمة?|مدرس|مدر[ّ]سة(?= (?:مادة|لغة|اللغة|رياضيات|الرياضيات|علوم|العلوم|فيزياء|الفيزياء|كيمياء|الكيمياء|أحياء|الأحياء|حاسوب|الحاسوب))|محاضرة?|مشرفة?|منسقة?|مديرة?|مساعدة?|مدربة?|مرشدة?|[أا]ستاذة?|رئيسة?|مهندسة?|موظفة?|[أا]خصائية?|متدربة?|محاسبة?)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Role();
    [GeneratedRegex(@"\b(?:schools?|academy|university|college|institute|cent(?:er|re)|company|ministry|kindergarten|foundation|unrwa|association|organi[sz]ation)\b|" + ArabicPlace, RegexOptions.IgnoreCase)] private static partial Regex Workplace();

    [GeneratedRegex(@"\b(?:course|training|workshop|bootcamp|program(?:me)?)\b|(?<!\p{L})(?:ال)?(?:دورة|ورشة|تدريب|برنامج)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex CourseWord();
    [GeneratedRegex(@"\b(?:certificate|certified|certification|licen[sc]e|icdl|ielts|toefl)\b|(?<!\p{L})(?:ال)?(?:شهادة|رخصة|اجتياز)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex CertificateWord();

    /* ---------- Splitting a line ---------- */

    [GeneratedRegex(@"^\s*(?:[•●▪■◦○►➢✓✔❖*·\uE000-\uF8FF]|[-–—](?=\s)|o(?=\s+\p{L}))\s*")] private static partial Regex BulletMark();
    [GeneratedRegex(@"^\s*\d{1,2}\s*[.)-]\s+(?=\p{L})")] private static partial Regex Number();
    [GeneratedRegex(@"[\u200B-\u200F\u202A-\u202E\u2066-\u2069\uFEFF]")] private static partial Regex Invisible();
    [GeneratedRegex(@"\s*(?:[|،,;؛()\[\]]|\s[-–—·•]\s|\s{3,})\s*")] private static partial Regex Separator();
    [GeneratedRegex(@"\s+(?:from|at)\s+", RegexOptions.IgnoreCase)] private static partial Regex EnglishAt();
    [GeneratedRegex(@"\s+(?:في|لدى|من|مع)\s+(?=" + ArabicPlace + ")")] private static partial Regex ArabicAt();
    [GeneratedRegex(@"^(?:from|at|in|of|and|the|في|من|لدى|و)\s+|\s+(?:from|at|in|of|and|في|من|لدى)$", RegexOptions.IgnoreCase)] private static partial Regex Loose();
    [GeneratedRegex(@"[\w.+-]+@[\w-]+\.[\w.-]*\w")] private static partial Regex Email();
    [GeneratedRegex(@"(?<!\d)(?:\+|00|0)\d(?:[ ().-]?\d){7,13}(?!\d)")] private static partial Regex Phone();
    [GeneratedRegex(@"[^\p{L}\p{Nd}]+")] private static partial Regex NotWord();

    /* ---------- The whole CV ---------- */

    public static CvDetails Parse(string text, IReadOnlyList<CvSubject> subjects)
    {
        var parts = Split(text);
        List<Line> Of(Section section) => parts.Where(part => part.Section == section).SelectMany(part => part.Lines).ToList();
        var (education, qualification, openEducation) = Education(Of(Section.Education));
        var (positions, openPositions) = Positions(Of(Section.Experience));
        var (certificates, openCertificates) = Certificates(Of(Section.Certificates));
        var bio = string.Join(' ', Of(Section.Summary).Select(line => line.Text));
        var known = parts.Where(part => part.Section != Section.References).SelectMany(part => part.Lines).ToList();
        return new CvDetails
        {
            Contact = Contact(known), Location = Location([.. Of(Section.Header), .. Of(Section.Personal)]),
            Bio = bio.Length is >= 30 and <= 3000 ? bio : null, Qualification = qualification, ExperienceYears = StatedYears(known),
            SubjectId = Subject(positions.Select(row => row.Name), subjects) ?? Subject(education.Select(row => row.Name), subjects),
            Education = education, Positions = positions, Certifications = certificates, Skills = Skills(Of(Section.Skills), Of(Section.Summary)),
            Unclear = openEducation + openPositions + openCertificates
        };
    }

    /// <summary>Lower case, one form for the variants of an Arabic letter, and nothing but words. Two spellings of the same name become equal.</summary>
    public static string Key(string? text) => NotWord().Replace(ArabicText.Normalize((text ?? "").Replace("&", " and ")), " ").Trim();

    /// <summary>Without spaces, because some designs write a heading with a space between the letters: "S K I L L S".</summary>
    private static string Joined(string text) => Key(text).Replace(" ", "");

    /// <summary>The lines without marks, with ordinary digits, and each under the heading it belongs to.</summary>
    private static List<(Section Section, List<Line> Lines)> Split(string text)
    {
        var parts = new List<(Section Section, List<Line> Lines)> { (Section.Header, []) };
        foreach (var raw in text.Split('\n'))
        {
            var plain = string.Concat(Invisible().Replace(raw, "").Replace('\u00A0', ' ').Select(c => char.IsDigit(c) ? (char)('0' + (int)char.GetNumericValue(c)) : c)).Trim();
            var bullet = BulletMark().Match(plain);
            plain = plain[bullet.Length..].Trim();
            if (plain.Length == 0) continue;
            var (heading, rest) = Heading(plain);
            if (heading is { } section) { parts.Add((section, [])); plain = rest; }
            if (plain.Length > 0) parts[^1].Lines.Add(new Line(plain, bullet.Length > 0));
        }
        return parts;
    }

    /// <summary>A heading stands alone ("Education"), or before its content ("Skills: Word, Excel" and the first column of a table).</summary>
    private static (Section? Section, string Content) Heading(string line)
    {
        line = Number().Replace(line, "");
        if (Headings.TryGetValue(Joined(line), out var alone)) return (alone, "");
        var end = line.IndexOfAny([':', '：', '|']);
        return end > 0 && Headings.TryGetValue(Joined(line[..end]), out var before) ? (before, line[(end + 1)..].Trim()) : (null, line);
    }

    /* ---------- Contact ---------- */

    private static string? Contact(IReadOnlyList<Line> lines)
    {
        var phone = lines.Select(line => Phone().Match(line.Text)).FirstOrDefault(match => match.Success)?.Value.Trim();
        var email = lines.Select(line => Email().Match(line.Text)).FirstOrDefault(match => match.Success)?.Value;
        var contact = string.Join(", ", new[] { phone, email }.Where(value => value is not null));
        return contact.Length is > 0 and <= 200 ? contact : null;
    }

    /// <summary>Only a governorate that is written in the personal part, in the words of the CV. A street is never copied.</summary>
    private static string? Location(IReadOnlyList<Line> lines) =>
        (from line in lines
         from governorate in Governorates
         let match = governorate.Match(line.Text)
         where match.Success
         select match.Value).FirstOrDefault();

    private static readonly Regex[] Governorates = new[]
    {
        "Amman|عم[ّ]?ان", "Irbid|[إا]ربد", "Zarqa|الزرقاء?", "Balqa|Al-?Salt|Salt|البلقاء?|السلط", "Mafraq|المفرق", "Karak|الكرك", "Madaba|م[اأ]دبا", "Jerash|جرش", "Ajloun|عجلون", "Aqaba|العقبة", "Ma['’]?an|معان", "Tafilah?|الطفيلة"
    }.Select(names => new Regex($@"(?<!\p{{L}})(?<!سلطنة )(?:{names})(?!\p{{L}})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)).ToArray();

    [GeneratedRegex(@"(?<!\d)(\d{1,2})\s*\+?\s*(?:years?|yrs)\b[^.|\d]{0,25}\bexperience\b|(?<!\p{L})(?:ب?خبرة|الخبرة|خبرات)(?!\p{L})[^.|\d]{0,30}(\d{1,2})\s*(?:سنوات|سنة|سنين|عام|أعوام)|(?<!\d)(\d{1,2})\s*(?:سنوات|سنة|سنين|عام[اً]*|أعوام)[^.|\d]{0,12}(?:خبرة|الخبرة)", RegexOptions.IgnoreCase)] private static partial Regex YearsText();

    /// <summary>Only a number that the CV states itself. Adding up periods would be a guess, because a year is not a full year.</summary>
    private static int? StatedYears(IReadOnlyList<Line> lines)
    {
        var numbers = lines.SelectMany(line => YearsText().Matches(line.Text)).Select(match => int.Parse(match.Groups.Values.Skip(1).First(group => group.Success).Value)).Distinct().ToList();
        return numbers is [<= PortfolioText.MaxYears] ? numbers[0] : null;
    }

    /// <summary>The entries, and apart from them the sentences that hold a year or a degree: nothing is read from those, but they are counted as open.</summary>
    private static (List<Line> Entries, List<string> Stories) Apart(List<Line> lines) => (lines.Where(line => !Story().IsMatch(line.Text)).ToList(),
        lines.Where(line => Story().IsMatch(line.Text) && (YearText().IsMatch(line.Text) || Degree(line.Text) is not null)).Select(line => line.Text).ToList());

    private static bool InFuture(string year) => int.TryParse(year, out var number) && number > DateTime.UtcNow.Year;

    /* ---------- Education ---------- */

    [GeneratedRegex(@"\b(?:completed|finished|graduated|obtained|received|earned|awarded)\b|(?<!\p{L})[وف]?(?:تخرجت|[أا]نهيت|[أا]كملت|حصلت|نلت)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Completed();

    /// <summary>True when the text names this degree only in lines that say it is still going on.</summary>
    public static bool StillOpen(string text, int rank, string major)
    {
        var lines = LinesOf(text, rank, major);
        return lines.Count > 0 && lines.All(line => Unfinished().IsMatch(line) || YearsIn(line).Any(InFuture));
    }

    /// <summary>The year in "a degree that I completed in 2015". Only when one line names the degree, says that it was completed and holds no other year; otherwise empty.</summary>
    public static string CompletedIn(string text, int rank, string major) =>
        LinesOf(text, rank, major) is [var line] && Completed().IsMatch(line) && !Unfinished().IsMatch(line) && YearsIn(line) is [var year] && !InFuture(year) ? year : "";

    private static List<string> LinesOf(string text, int rank, string major) => text.Split('\n').Where(line => Degree(line)?.Rank == rank && $" {Key(line)} ".Contains($" {Key(major)} ")).ToList();
    private static List<string> YearsIn(string line) => YearText().Matches(line).Select(match => match.Groups["y"].Value).Distinct().ToList();

    private static (List<CvRecord> Records, string? Highest, int Unclear) Education(List<Line> all)
    {
        var (lines, stories) = Apart(all);
        var (records, highest, unclear) = (new List<CvRecord>(), -1, stories.Count);
        foreach (var entry in Entries(lines, line => (Degree(line) is not null || SchoolLeaving().IsMatch(line), University().IsMatch(line), YearText().IsMatch(line))))
        {
            if (entry.Any(line => SchoolLeaving().IsMatch(line))) continue;   // the portfolio starts with the first qualification after school
            var degreeLine = entry.Find(line => Degree(line) is not null);
            if (degreeLine is null || Degree(degreeLine) is not { } degree) { unclear++; continue; }
            // A degree that is not finished yet is not a qualification.
            if (entry.Any(line => Unfinished().IsMatch(line) || PeriodIn(line)?.To == PortfolioText.Present.Arabic)) { unclear++; continue; }
            var years = entry.SelectMany(line => YearText().Matches(line)).Select(match => match.Groups["y"].Value).ToList();
            if (years.Any(InFuture)) { unclear++; continue; }
            highest = Math.Max(highest, degree.Rank);
            if (Major(entry, degreeLine, degree.Match) is not { } major) { unclear++; continue; }
            var universities = entry.SelectMany(Pieces).Select(piece => PlaceIn(piece, University())).OfType<string>().ToList();
            var place = universities.Find(name => Key(name).Contains("جامعه") || name.Contains("universit", StringComparison.OrdinalIgnoreCase)) ?? universities.FirstOrDefault() ?? "";
            records.Add(new CvRecord(PortfolioText.Degrees[degree.Rank].Arabic, major, place, years.Count == 0 ? "" : years.Max()!, ""));
        }
        // A sentence may name a higher degree than the entries do. Then the highest one is not certain.
        if (stories.Any(story => !Unfinished().IsMatch(story) && Degree(story)?.Rank > highest)) highest = -1;
        return ([.. records.Distinct()], highest < 0 ? null : PortfolioText.Degrees[highest].Arabic, unclear);
    }

    private static (int Rank, Match Match)? Degree(string line)
    {
        foreach (var (rank, regex) in new[] { (4, Doctorate()), (3, Master()), (2, HigherDiploma()), (1, Bachelor()), (0, Diploma()) })
            if (regex.Match(line) is { Success: true } match) return (rank, match);
        return null;
    }

    [GeneratedRegex(@"^(?:major|specialization|specialisation|field of study|التخصص|تخصص)\s*[:：-]\s*(?<v>.+)$", RegexOptions.IgnoreCase)] private static partial Regex MajorLabel();
    [GeneratedRegex(@"^(?:\s*(?:degree|درجة|شهادة))?\s*(?:(?:(?:of|in|في|تخصص|بتخصص)(?!\p{L})|[:/])\s*)+", RegexOptions.IgnoreCase)] private static partial Regex MajorLead();

    /// <summary>The field of study: after a label, or right behind the degree, or before it ("Physics (BSc)").</summary>
    private static string? Major(List<string> entry, string degreeLine, Match degree)
    {
        foreach (var line in entry) if (MajorLabel().Match(line) is { Success: true } label) return Subject(label.Groups["v"].Value);
        var pieces = Pieces(degreeLine[(degree.Index + degree.Length)..]).ToList();
        var first = pieces.FirstOrDefault() ?? "";
        var behind = degreeLine[(degree.Index + degree.Length)..].TrimStart();
        // "Bachelor of Science in Physics" and "بكالوريوس علوم في الفيزياء": the part after the last "in" is the field.
        var inside = Regex.Match(first, @"^(?:of )?(?:science|arts|education|العلوم|علوم|الآداب|آداب|التربية|تربية) (?:in|في) (?<v>.+)$", RegexOptions.IgnoreCase);
        var name = inside.Success ? inside.Groups["v"].Value : MajorLead().Replace(first, "");
        // "Bachelor of Science, Physics": science or arts alone is the faculty and not the field.
        var general = Key(name) is "science" or "arts" or "sciences" or "degree";
        if (Subject(name) is { } found && !general) return found;
        if ((general || behind.StartsWith(',') || behind.StartsWith('،') || behind.StartsWith('|') || behind.StartsWith('-') || behind.StartsWith('–')) && pieces.Skip(general ? 1 : 0).FirstOrDefault() is { } next && Subject(next) is { } second) return second;
        return Pieces(degreeLine[..degree.Index]).LastOrDefault() is { } before && !Regex.IsMatch(before, @"^(?:درجة|شهادة|degree|a|an)$", RegexOptions.IgnoreCase) ? Subject(before) : null;
    }

    /// <summary>The text of a field of study without its mark, or null when it is something else.</summary>
    private static string? Subject(string text)
    {
        text = Mark().Replace(text, "");
        if (University().Match(text) is { Success: true } place) text = ArabicText.ContainsArabic(text) ? text[..place.Index] : "";
        text = Tidy(Loose().Replace(YearText().Replace(text, ""), ""));
        return text.Length is >= 3 and <= 80 && !text.Any(char.IsDigit) && text.Split(' ').Length <= 8 ? text : null;
    }

    /* ---------- Experience ---------- */

    [GeneratedRegex(@"^(?:position|job title|title|role|المسمى الوظيفي|الوظيفة|المنصب|school|employer|company|المدرسة|جهة العمل|مكان العمل|period|الفترة)\s*[:：]\s*", RegexOptions.IgnoreCase)] private static partial Regex WorkLabel();

    private static (List<CvRecord> Records, int Unclear) Positions(List<Line> all)
    {
        var (lines, stories) = Apart(all);
        var (records, unclear) = (new List<CvRecord>(), stories.Count);
        foreach (var entry in Entries(lines, line => (Role().IsMatch(line), Workplace().IsMatch(line), PeriodIn(line) is not null || YearText().IsMatch(line))))
        {
            var pieces = entry.Select(line => WorkLabel().Replace(line, "")).SelectMany(Pieces).ToList();
            var title = pieces.Find(piece => Role().IsMatch(piece) && Before(piece).Length is >= 4 and <= 80) is { } found ? Before(found) : null;
            var place = pieces.Where(piece => title is null || Before(piece) != title || PlaceIn(piece, Workplace()) != piece).Select(piece => PlaceIn(piece, Workplace())).OfType<string>().FirstOrDefault(name => name != title);
            var period = entry.Select(PeriodIn).OfType<Period>().FirstOrDefault() ??
                (entry.SelectMany(line => YearText().Matches(line)).Select(match => match.Groups["y"].Value).Distinct().ToList() is [var only] ? new Period(only, "") : null);
            // A job needs its title and its time. The place may be missing, because a private tutor has none.
            if (title is null || period is null || InFuture(period.From)) { unclear++; continue; }
            records.Add(new CvRecord("", title, place ?? "", period.From, period.To));
        }
        return ([.. records.Distinct()], unclear);

        // "معلم فيزياء مدرسة اليرموك": the title ends where the place begins.
        static string Before(string piece) => ArabicText.ContainsArabic(piece) && Role().Match(piece) is { Success: true } role && Workplace().Match(piece, role.Index + role.Length) is { Success: true } place
            ? Tidy(Loose().Replace(piece[..place.Index].Trim(), "")) : piece;
    }

    private static Period? PeriodIn(string line)
    {
        if (PeriodText().Match(line) is not { Success: true } match) return null;
        var years = match.Groups["y"].Captures.Select(capture => capture.Value).Order().ToList();
        if (match.Groups["now"].Success || years.Count == 1) return new Period(years[0], PortfolioText.Present.Arabic);
        return new Period(years[0], years[1] == years[0] ? "" : years[1]);
    }

    /* ---------- Certificates ---------- */

    private static (List<CvRecord> Records, int Unclear) Certificates(List<Line> all)
    {
        var (lines, stories) = Apart(all);
        var (records, unclear, bullets) = (new List<CvRecord>(), stories.Count, lines.Any(line => line.Bullet));
        foreach (var line in lines)
        {
            var kind = CourseWord().IsMatch(line.Text) ? 1 : CertificateWord().IsMatch(line.Text) ? 0 : -1;
            var year = YearText().Matches(line.Text).Select(match => match.Groups["y"].Value).LastOrDefault() ?? "";
            var pieces = Pieces(line.Text).ToList();
            // Without a bullet, a year or a word such as "course", the line may be the rest of the line above.
            if (pieces.Count == 0 || pieces[0].Length > 200 || InFuture(year) || !line.Bullet && (bullets || kind < 0 && year.Length == 0))
            {
                if (year.Length > 0 && pieces.Count == 0 && records.Count > 0 && records[^1].From.Length == 0) records[^1] = records[^1] with { From = year };
                else unclear++;
                continue;
            }
            records.Add(new CvRecord(kind < 0 ? "" : PortfolioText.CertificateKinds[kind].Arabic, pieces[0], pieces.Count > 1 ? pieces[1] : "", year, ""));
        }
        return (records, unclear);
    }

    /* ---------- Skills and subject ---------- */

    private static List<string> Skills(List<Line> own, List<Line> summary)
    {
        var skills = new List<string>();
        void Add(string skill) { if (skills.All(other => Key(other) != Key(skill))) skills.Add(skill); }
        var text = $" {Key(string.Join(" | ", own.Concat(summary).Select(line => line.Text)))} ";
        foreach (var (arabic, english) in PortfolioText.Skills)
            if (text.Contains($" {Key(arabic)} ") || text.Contains($" {Key(english)} ")) Add(arabic);
        foreach (var line in own)
        {
            // "Computer: Word, Excel": the word before the colon is a group and not a skill.
            var list = line.Text[(line.Text.IndexOf(':') + 1)..];
            foreach (var piece in Regex.Split(list, @"[|،,;؛•/]|\s[-–]\s").Select(Tidy))
                if (piece.Length is >= 2 and <= 50 && piece.Split(' ').Length <= 5 && piece.Any(char.IsLetter) && !Email().IsMatch(piece)) Add(KnownSkill(piece) ?? piece);
        }
        return [.. skills.Take(25)];
    }

    /// <summary>The stored form of a skill from ORBIT's own list, written in either language.</summary>
    public static string? KnownSkill(string skill) => PortfolioText.Skills.Where(known => Key(known.Arabic) == Key(skill) || Key(known.English) == Key(skill)).Select(known => known.Arabic).FirstOrDefault();

    /// <summary>Words that say nothing about the subject: "Senior Physics Teacher" names Physics, but "Political Science Teacher" does not name Science.</summary>
    private static readonly HashSet<string> TitleWords = [.. Words("""
        senior junior head lead assistant private substitute part time full high middle primary secondary elementary school schools grade grades class classes department education teaching language studies general of and in for the a
        اول مساعد مساعدة خصوصي خصوصية بديل بديلة رئيس رئيسة قسم مادة لمادة مبحث علم لغة تعليم تدريس اساليب صف صفوف للصفوف مرحلة للمرحلة اساسي اساسية ثانوي ثانوية مدرسة عام عامة في و
        """)];
    private static readonly string[] TeacherWords = [.. Words("teacher instructor tutor lecturer معلم معلمة مدرس مدرسة استاذ محاضر")];

    private static string[] Words(string? text) => [.. Key(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(word => word.Length > 4 && word.StartsWith("ال") ? word[2..] : word)];

    /// <summary>The one subject of the catalogue that these texts name. Two different subjects are a doubt, and so is a teacher of something the catalogue does not know: then there is none.</summary>
    public static Guid? Subject(IEnumerable<string> texts, IReadOnlyList<CvSubject> subjects)
    {
        var found = new HashSet<Guid>();
        foreach (var words in texts.Select(Words))
        {
            var named = subjects.SelectMany(subject => new[] { subject.English, subject.Arabic }.Select(name => (subject.Id, Name: Words(name))))
                .Where(row => row.Name.Length > 0 && row.Name.All(part => words.Any(word => word == part || part.Length >= 4 && word.StartsWith(part)))).ToList();
            // "Computer Science" also contains "Science": the longest name counts.
            var longest = named.Where(row => row.Name.Length == named.Max(other => other.Name.Length)).ToList();
            var others = words.Where(word => !TitleWords.Contains(word) && !TeacherWords.Contains(word) && !word.All(char.IsDigit)
                && !longest.Any(row => row.Name.Any(part => word == part || part.Length >= 4 && word.StartsWith(part))));
            if ((longest.Count > 0 || words.Any(TeacherWords.Contains)) && others.Any()) return null;
            found.UnionWith(longest.Select(row => row.Id));
        }
        return found.Count == 1 ? found.First() : null;
    }

    /* ---------- Helpers for the lines ---------- */

    /// <summary>
    /// Groups the lines of a section into entries. CVs use a different order (degree, place, year, or the year first), but one CV keeps to its order. So the
    /// first line decides which mark opens an entry, and every line with that mark opens the next one. Lines with a bullet describe the work, unless the CV
    /// writes the entries themselves as bullets.
    /// </summary>
    private static List<List<string>> Entries(List<Line> lines, Func<string, (bool Name, bool Place, bool Time)> marks)
    {
        var plain = lines.Any(line => !line.Bullet && marks(line.Text) is var mark && (mark.Name || mark.Place) && line.Text.Length <= 160);
        var used = lines.Where(line => (!plain || !line.Bullet) && line.Text.Length <= 200).Select(line => line.Text).ToList();
        var first = used.Select(marks).FirstOrDefault(mark => mark.Name || mark.Place || mark.Time);
        bool Opens(string line) => marks(line) is var mark && (first.Name ? mark.Name : first.Time ? mark.Time : mark.Place);
        var entries = new List<List<string>>();
        foreach (var line in used)
        {
            if (Opens(line)) entries.Add([]);
            if (entries.Count > 0) entries[^1].Add(line);
        }
        return entries;
    }

    /// <summary>The parts of a line without its dates: "Physics Teacher at ABC School, 2015 - 2020" gives "Physics Teacher" and "ABC School".</summary>
    private static IEnumerable<string> Pieces(string line)
    {
        line = YearText().Replace(PeriodText().Replace(line, " | "), " | ");
        line = ArabicAt().Replace(EnglishAt().Replace(line, " | "), " | ");
        return Separator().Split(line).Select(Tidy).Where(piece => piece.Count(char.IsLetter) >= 2 && !MonthText().Replace(piece, "").All(c => !char.IsLetter(c)));
    }

    /// <summary>The name of a place in a part of a line. In Arabic it begins with its kind ("جامعة اليرموك"), so words before that are left out.</summary>
    private static string? PlaceIn(string piece, Regex kind)
    {
        if (kind.Match(piece) is not { Success: true } match) return null;
        var name = Tidy(Mark().Replace(ArabicText.ContainsArabic(match.Value) ? piece[match.Index..] : piece, ""));
        return name.Length is >= 5 and <= 120 ? name : null;
    }

    private static string Tidy(string text) => Regex.Replace(text, @"\s+", " ").Trim(' ', '.', ':', '-', '–', '—', '·', '•', '|', '،', ',', '/', '"', '“', '”');
}
