using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Classroom;
using Orbit.Web.Documents;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;

/// <summary>Reading a teacher's CV: the files, the rules, the privacy filter and the optional AI reading with a stand-in model. Every person is invented. No database and no network.</summary>
internal static partial class CvChecks
{
    private static readonly CvSubject[] Subjects = [.. new[] { ("Physics", "الفيزياء"), ("Math", "الرياضيات"), ("Science", "العلوم"), ("Computer Science", "الحاسوب"), ("English", "الإنجليزية") }
        .Select(name => new CvSubject(Guid.NewGuid(), name.Item1, name.Item2))];
    private static Guid SubjectId(string english) => Subjects.Single(subject => subject.English == english).Id;

    private static readonly string[] English =
    [
        "Lina Testman", "Physics Teacher", "Amman, Jordan | +962 79 555 0101 | lina.testman@example.test", "Professional Summary",
        "Physics teacher with 8 years of experience in inquiry-based learning.", "Work Experience", "Physics Teacher, Al Noor Example School", "Sep 2018 - Present",
        "Science Teacher, Horizon Example Academy", "09/2015 - 06/2018", "Education", "Master of Education in Curriculum and Instruction, University of Jordan, 2020",
        "Bachelor of Science in Physics, Yarmouk University, 2011 - 2015", "Certifications", "ICDL Certificate, 2014", "Classroom Management Course, British Council, 2019",
        "Skills", "Classroom Management, Lesson planning, Microsoft Excel", "References", "Omar Reference, Supervisor, 0795550199"
    ];
    private static readonly string[] Arabic =
    [
        "سمر تجريبية المثال", "إربد - الأردن", "هاتف: ٠٧٨٥٥٥٠١٠٢", "المؤهلات العلمية", "بكالوريوس في الرياضيات - جامعة اليرموك - 2017", "دبلوم عالي في تكنولوجيا التعليم، الجامعة الأردنية، ٢٠١٩",
        "الخبرات العملية", "معلمة رياضيات في مدرسة النور النموذجية (2019 - حتى الآن)", "معلمة رياضيات - مدرسة الأمل الأساسية - من 2017 إلى 2019", "الدورات التدريبية",
        "دورة إدارة الصف، وزارة التربية والتعليم، 2018", "المهارات", "إدارة الصف، إعداد أوراق العمل، برنامج جيوجبرا"
    ];

    public static async Task RunAsync()
    {
        Files();
        Rules();
        Privacy();
        await AssistantAsync();
    }

    private static void Files()
    {
        Verify.Section("CV: the same content from PDF and Word, in English and Arabic");
        foreach (var (name, file) in new[] { ("PDF", Pdf(English)), ("Word", Word(English)) })
        {
            var (text, problem) = CvFile.Read(file);
            var cv = CvParser.Parse(text, Subjects);
            Verify.That(problem == CvFileProblem.None && cv.Complete && cv.Contact == "+962 79 555 0101, lina.testman@example.test" && cv.Location == "Amman", $"English {name}: contact and location are read and nothing is left open");
            Verify.That(cv.Qualification == "ماجستير" && cv.ExperienceYears == 8 && cv.SubjectId == SubjectId("Physics"), $"English {name}: highest degree, stated years and subject");
            Verify.That(cv.Education.SequenceEqual([new("ماجستير", "Curriculum and Instruction", "University of Jordan", "2020", ""), new("بكالوريوس", "Physics", "Yarmouk University", "2015", "")]), $"English {name}: two degrees with field, university and year");
            Verify.That(cv.Positions.SequenceEqual([new("", "Physics Teacher", "Al Noor Example School", "2018", "حتى الآن"), new("", "Science Teacher", "Horizon Example Academy", "2015", "2018")]), $"English {name}: two jobs with place and period");
            Verify.That(cv.Certifications.SequenceEqual([new("شهادة", "ICDL Certificate", "", "2014", ""), new("دورة تدريبية", "Classroom Management Course", "British Council", "2019", "")]), $"English {name}: certificates");
            Verify.That(cv.Skills.Contains("إدارة الصف") && cv.Skills.Contains("تخطيط الدروس") && cv.Skills.Contains("Microsoft Excel"), $"English {name}: ORBIT's own skills are recognised, others keep their words");
        }
        foreach (var (name, file) in new[] { ("PDF", Pdf(Arabic)), ("Word", Word(Arabic)) })
        {
            var (text, problem) = CvFile.Read(file);
            var cv = CvParser.Parse(text, Subjects);
            Verify.That(problem == CvFileProblem.None && cv.Complete && cv.Contact == "0785550102" && cv.Location == "إربد" && cv.SubjectId == SubjectId("Math"), $"Arabic {name}: contact with Arabic digits, location and subject");
            Verify.That(cv.Qualification == "دبلوم عالٍ" && cv.Education.SequenceEqual([new("بكالوريوس", "الرياضيات", "جامعة اليرموك", "2017", ""), new("دبلوم عالٍ", "تكنولوجيا التعليم", "الجامعة الأردنية", "2019", "")]), $"Arabic {name}: education");
            Verify.That(cv.Positions.SequenceEqual([new("", "معلمة رياضيات", "مدرسة النور النموذجية", "2019", "حتى الآن"), new("", "معلمة رياضيات", "مدرسة الأمل الأساسية", "2017", "2019")]), $"Arabic {name}: jobs");
            Verify.That(cv.Certifications is [{ Kind: "دورة تدريبية", Name: "دورة إدارة الصف", Place: "وزارة التربية والتعليم", From: "2018" }] && cv.Skills.SequenceEqual(["إدارة الصف", "إعداد أوراق العمل", "برنامج جيوجبرا"]), $"Arabic {name}: course and skills");
        }
        Verify.That(CvFile.Read(Pdf([])).Problem == CvFileProblem.Scanned, "a PDF without text is reported as a scan");
        Verify.That(CvFile.Read([.. "%PDF-1.7 broken"u8]).Problem == CvFileProblem.Damaged && CvFile.Read([.. "PK\u0003\u0004broken"u8]).Problem == CvFileProblem.Damaged, "damaged files are reported and do not stop the page");
        Verify.That(CvFile.Read([.. "MZ program"u8]).Problem == CvFileProblem.NotSupported && CvFile.Read([]).Problem == CvFileProblem.NotSupported, "another type is refused by its content, not by its name");
        Verify.That(CvFile.Read(Pdf(English, pages: 16)).Problem == CvFileProblem.TooLong, "a file longer than a CV is refused");
    }

    private static void Rules()
    {
        Verify.Section("CV: what is not certain stays empty");
        CvDetails Parse(params string[] lines) => CvParser.Parse(string.Join('\n', lines), Subjects);
        var empty = Parse("I worked as a teacher in many places.", "I finished my studies some years ago.");
        Verify.That(empty is { Contact: null, Location: null, Qualification: null, ExperienceYears: null, SubjectId: null, Complete: false } && empty.Education.Count + empty.Positions.Count + empty.Skills.Count == 0, "a text without headings gives nothing");
        var open = Parse("Education", "Master of Education, expected 2027", "Yarmouk University", "Bachelor", "Experience", "Teacher", "Example School");
        Verify.That(open.Education.Count == 0 && open.Qualification == "بكالوريوس" && open.Positions.Count == 0 && open.Unclear == 3, "an unfinished degree, a degree without a field and a job without a period are counted, not guessed");
        foreach (var (language, story, count) in new[] { ("English", EnglishStory, 5), ("Arabic", ArabicStory, 5) })
        {
            var told = Parse(story);
            Verify.That(told.Education.Count + told.Positions.Count + told.Certifications.Count == 0 && told.Qualification is null && told.Unclear == count && told.Skills.Count > 0, $"{language}: nothing is cut out of sentences, they are counted as open");
        }
        var mixed = Parse("Education", "Bachelor of Science in Physics, Yarmouk University, 2015", "I hold a Master in Education from Mutah University.");
        Verify.That(mixed.Education.Count == 1 && mixed.Qualification is null && !mixed.Complete, "the highest degree stays empty when a sentence names a higher one");
        Verify.That(Parse("Education", "Bachelor of Science in Physics, Yarmouk University, 2015", "I am studying for a Master in Education.").Qualification == "بكالوريوس", "a degree that is still going on changes nothing");
        Verify.That(Parse("Experience", "Physics Teacher, School A, 2015 - 2018", "Math Teacher, School B, 2018 - 2020").SubjectId is null, "two subjects are a doubt, so none is chosen");
        Verify.That(Parse("Experience", "Computer Science Teacher, School A, 2015 - 2018").SubjectId == SubjectId("Computer Science"), "Computer Science is not taken for Science");
        Verify.That(Parse("Experience", "Chemistry Teacher, School A, 2015 - 2018", "Science Teacher, School B, 2018 - 2020").SubjectId is null && Parse("Experience", "Political Science Teacher, School A, 2015 - 2018").SubjectId is null, "a subject that ORBIT does not have is a doubt, not the nearest one");
        Verify.That(Parse("Experience", "Senior Physics Teacher, School A, 2015 - 2018").SubjectId == SubjectId("Physics") && Parse("الخبرات", "معلم أول لمادة الفيزياء، مدرسة الأمل، 2015 - 2018").SubjectId == SubjectId("Physics") && Parse("الخبرات", "معلم مادة الفيزياء، مدرسة الأمل، 2015 - 2018").SubjectId == SubjectId("Physics"), "ordinary words of a job title do not hide its subject");
        Verify.That(Parse("Summary", "I have 5 years of experience.", "Experience", "Total 7 years of experience").ExperienceYears is null, "two different numbers of years are a doubt");
        Verify.That(Parse("Experience", "Physics Teacher, School A, 2015 - 2018", "Physics Teacher, School A, 2015 - 2018").Positions.Count == 1, "the same job written twice is one record");
        Verify.That(Parse("التعليم", "2015", "بكالوريوس فيزياء", "جامعة مؤتة", "2022", "ماجستير فيزياء", "الجامعة الهاشمية").Education.Select(row => row.Name + row.From).SequenceEqual(["فيزياء2015", "فيزياء2022"]), "the year may stand before the degree");
    }

    private static void Privacy()
    {
        Verify.Section("CV: what may leave ORBIT");
        string[] secrets = ["Lina", "Testman", "0101", "example.test", "Amman", "Omar", "0199"];
        var shared = CvParser.Shared(string.Join('\n', English), "Lina Testman");
        Verify.That(!secrets.Any(shared.Contains) && !PersonalDetails.Found(shared), "name, telephone, e-mail, address line and referees are left out");
        Verify.That(shared.Contains("Yarmouk University") && shared.Contains("Sep 2018 - Present") && shared.Contains("2011 - 2015"), "education, work and their periods stay");
        var typed = CvParser.WithoutPersonalDetails("I, Lina Testman, teach.\nالرقم الوطني: 9901234567\nالعنوان: شارع المثال\nCall 079 555 0103 or a.b@example.test\nwww.example.test/me\nTeacher 2015 - 2020", "Lina Testman");
        Verify.That(!new[] { "Testman", "9901234567", "المثال", "0103", "@", "www" }.Any(typed.Contains) && typed.Contains("Teacher 2015 - 2020"), "the server cleans the text again when it comes back from the page");
        Verify.That(!CvParser.Shared("Noor Unknown\n0795550100\nnoor@example.test\nPhysics Teacher at Example School", "Another Name").Contains("Noor"), "without headings the first lines with name and contact are left out");
    }

    private static async Task AssistantAsync()
    {
        Verify.Section("CV: the optional AI reading, with a stand-in model");
        var who = new AiPrincipal(Guid.NewGuid().ToString(), AiRole.Teacher, null);
        const string text = "[Education]\nI hold a Bachelor in Physics that Yarmouk University gave me in 2015.\n[Experience]\nAt Al Noor Example School I was a Physics Teacher between 2016 and 2020.\nI like GeoGebra.";
        const string answer = """
            {"experienceYears":12,"subject":"Physics","education":[{"degree":"bachelor","major":"Physics","university":"Yarmouk University","year":"2015"},{"degree":"doctorate","major":"Astronomy","university":"Oxford","year":"2019"}],
            "positions":[{"title":"Physics Teacher","workplace":"Al Noor Example School","from":"2016","to":"2020"},{"title":"School Principal","workplace":"Al Noor Example School","from":"2020","to":"present"}],
            "certificates":[{"kind":"course","name":"First aid","issuer":"","year":"2018"}],"skills":["GeoGebra","Leadership"]}
            """;
        var model = new StandIn(answer);
        var quota = new Quota();
        ClassroomWriter Writer(bool allowed = true) => new(model, quota, quota, Options.Create(Settings(allowed)), NullLogger<ClassroomWriter>.Instance);
        var (status, found) = await Writer().CvAsync(who, text, Subjects, default);
        Verify.That(status == "Ok" && found!.Education is [{ Name: "Physics", Place: "Yarmouk University", From: "2015" }] && found.Qualification == "بكالوريوس" && found.Positions is [{ Name: "Physics Teacher", From: "2016", To: "2020" }], "what the text says is taken over");
        Verify.That(found!.Certifications.Count == 0 && found.Skills.SequenceEqual(["GeoGebra"]) && found.ExperienceYears is null && found.SubjectId == SubjectId("Physics"), "a doctorate, a job, a course, a skill and a number that the text does not contain are left out");
        Verify.That(CvParser.StillOpen("I am studying for a Master in Education.", 3, "Education") && !CvParser.StillOpen(text, 1, "Physics"), "a degree that the text calls unfinished is refused from the model too");
        Verify.That(CvParser.CompletedIn(string.Join('\n', EnglishStory), 1, "Computer Science") == "2015" && CvParser.CompletedIn(string.Join('\n', ArabicStory), 1, "الأحياء") == "2013" &&
            CvParser.CompletedIn("I started my Bachelor in Physics in 2011.", 1, "Physics") == "" && CvParser.CompletedIn("I started my Bachelor in Physics in 2011 and completed it in 2015.", 1, "Physics") == "" &&
            CvParser.CompletedIn(string.Join('\n', EnglishStory), 3, "Education") == "", "a year that the model left out is read only from a line that states it without doubt");
        // What the real model answered for the invented Arabic CV on 2026-12-26: the year of the degree was missing.
        model.Answer = """{"experienceYears":null,"education":[{"degree":"bachelor","major":"الأحياء","university":"جامعة مؤتة","year":""}],"positions":[{"title":"معلمة علوم","workplace":"مدرسة الأرز النموذجية","from":"2018","to":"present"}],"certificates":[],"skills":["إدارة الصف"]}""";
        var (_, real) = await new ClassroomWriter(model, new Quota(), new Quota(), Options.Create(Settings(true)), NullLogger<ClassroomWriter>.Instance).CvAsync(who, CvParser.Shared(string.Join('\n', ArabicStory), "هبة مثال الافتراضية"), Subjects, default);
        Verify.That(real?.Education is [{ Name: "الأحياء", From: "2013" }] && real.SubjectId == SubjectId("Science") && real.Positions.Count == 1, "a recorded answer of the real model is completed from the CV itself");
        Verify.That(model.Calls == 2 && quota.Used == 1 && quota.Logged == 1, "one request, counted once");

        (status, found) = await Writer().CvAsync(who, text + "\nMail me: someone@example.test", Subjects, default);
        Verify.That(status == "PersonalDetails" && found is null && model.Calls == 2 && quota.Used == 1, "a text that still holds an address is never sent and costs nothing");
        (status, _) = await Writer(allowed: false).CvAsync(who, text, Subjects, default);
        Verify.That(status == "ExternalNotAllowed" && model.Calls == 2, "an account without this permission sends nothing");
        quota.Open = false;
        (status, _) = await Writer().CvAsync(who, text, Subjects, default);
        Verify.That(status == "QuotaClosed" && model.Calls == 2, "a used up plan sends nothing");
        quota.Open = true;
        model.Answer = "sorry";
        (status, found) = await Writer().CvAsync(who, text, Subjects, default);
        Verify.That(status == ClassroomWriter.Unreadable && found is null, "an unusable answer gives no suggestions");
    }

    private static AiOptions Settings(bool allowed)
    {
        var options = new AiOptions();
        if (allowed) options.Providers.HostedAccess["Teacher"] = ["AnswerQuestion"];
        return options;
    }

    private sealed class StandIn(string answer) : IChatModelProvider
    {
        public string Answer { get; set; } = answer;
        public int Calls { get; private set; }
        public string Name => "stand-in";
        public bool IsLocal => false;
        public Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(new ChatResponse(Answer, "stand-in", Name, TimeSpan.Zero, 1, 1, false));
        }
        public IAsyncEnumerable<string> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Quota : IAiQuotaPolicy, IAiUsageLog
    {
        public bool Open { get; set; } = true;
        public int Used { get; private set; }
        public int Logged { get; private set; }
        public Task<bool> TryConsumeAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default) { if (Open) Used++; return Task.FromResult(Open); }
        public Task RecordAsync(AiUsageEntry entry, CancellationToken ct = default) { Logged++; return Task.CompletedTask; }
    }

    /// <summary>A PDF as programs write it: every line at its place, and an Arabic line in the order in which it is seen.</summary>
    private static byte[] Pdf(string[] lines, int pages = 1)
    {
        var pdf = new PdfDocumentBuilder();
        var font = pdf.AddTrueTypeFont(File.ReadAllBytes(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf")));
        for (var number = 0; number < pages; number++)
        {
            var (page, y) = (pdf.AddPage(595, 842), 800.0);
            foreach (var line in lines)
            {
                var arabic = Orbit.Ai.Text.ArabicText.ContainsArabic(line);
                var seen = arabic ? string.Join(' ', line.Split(' ').Reverse().Select(Seen)) : line;
                var width = page.MeasureText(seen, 11, new PdfPoint(0, 0), font).Max(letter => letter.EndBaseLine.X);
                page.AddText(seen, 11, new PdfPoint(arabic ? 545 - width : 50, y), font);
                y -= 22;
            }
        }
        return pdf.Build();

        static string Turned(string text) => string.Concat(text.Reverse());
        static string Seen(string word) => System.Text.RegularExpressions.Regex.Replace(Turned(word), @"\d+", number => Turned(number.Value));   // numbers keep their order
    }

    private static byte[] Word(string[] lines)
    {
        using var stream = new MemoryStream();
        using (var word = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
            word.AddMainDocumentPart().Document = new Document(new Body(lines.Select(line => new Paragraph(new Run(new Text(line) { Space = SpaceProcessingModeValues.Preserve })))));
        return stream.ToArray();
    }
}
