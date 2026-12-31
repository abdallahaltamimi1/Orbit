using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Contracts;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Classroom;
using Orbit.Web.Documents;

/// <summary>
/// The optional AI reading with the real model. It is run by hand only: <c>--cv-live "folder" --send</c>. Two requests at most, one for each invented CV, and no database.
/// Both CVs are written in sentences, which the rules leave open, and both name a degree that is not finished. What left ORBIT is kept in the folder.
/// </summary>
internal static partial class CvChecks
{
    private static readonly string[] EnglishStory =
    [
        "Omar Samplefield", "Computer Science Teacher", "Zarqa, Jordan | 0795550177 | omar.samplefield@example.test",
        "Experience", "I have been working as a Computer Science Teacher at Cedar Example School since 2019.", "Before that, between 2016 and 2019, I worked as an IT Trainer for Demo Skills Centre.",
        "Education", "My first degree is a Bachelor in Computer Science, which I completed at Hashemite University in 2015.", "I am studying for a Master in Education and hope to finish it in 2027.",
        "Training", "In 2021 I took a course called Teaching with Technology that was given by the British Council.", "Skills", "Python, Scratch, Classroom management",
        "References", "Huda Referee, Principal, 0795550178"
    ];
    private static readonly string[] ArabicStory =
    [
        "هبة مثال الافتراضية", "معلمة علوم", "السلط - الأردن | 0785550188 | hiba@example.test",
        "الخبرات العملية", "أعمل معلمة علوم في مدرسة الأرز النموذجية منذ عام 2018 وما زلت على رأس عملي.", "وقبل ذلك عملت من عام 2014 حتى عام 2018 معلمة مساعدة لدى روضة الندى التجريبية.",
        "المؤهلات العلمية", "تخرجت عام 2013 من جامعة مؤتة بعد أن أنهيت بكالوريوس في الأحياء.", "وأدرس الآن ماجستير في المناهج وأتوقع أن أنهيه عام 2027.",
        "الدورات التدريبية", "التحقت عام 2019 بدورة عنوانها التعلم النشط قدمتها وزارة التربية والتعليم.", "المهارات", "إدارة الصف، إعداد الوسائل التعليمية"
    ];

    public static async Task<int> LiveAsync(string[] args)
    {
        var folder = Directory.CreateDirectory(args[Array.IndexOf(args, "--cv-live") + 1]).FullName;
        (string Name, string[] Lines, byte[] File, string Teacher, string[] Secrets)[] cvs =
        [
            ("english.docx", EnglishStory, Word(EnglishStory), "Omar Samplefield", ["Omar", "Samplefield", "0177", "0178", "example.test", "Zarqa", "Huda"]),
            ("arabic.pdf", ArabicStory, Pdf(ArabicStory), "هبة مثال الافتراضية", ["هبة", "الافتراضية", "0188", "example.test", "السلط"])
        ];
        var texts = new List<string>();
        Verify.Section("CV, before the model: what the rules leave open and what may leave");
        foreach (var cv in cvs)
        {
            await File.WriteAllBytesAsync(Path.Combine(folder, cv.Name), cv.File);   // the same files serve for the test in the browser
            var (text, _) = CvFile.Read(cv.File);
            var (found, shared) = (CvParser.Parse(text, Subjects), CvParser.Shared(text, cv.Teacher));
            texts.Add(shared);
            Console.WriteLine($"[{cv.Name}] by the rules: {Show(found)}\n--- text for the model\n{shared}\n---");
            Verify.That(!found.Complete, $"{cv.Name}: the rules leave something open, so the AI reading is offered");
            Verify.That(!cv.Secrets.Any(shared.Contains) && !PersonalDetails.Found(shared), $"{cv.Name}: no name, contact detail or referee is in the text");
        }
        if (!args.Contains("--send") || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ORBIT_NVIDIA_API_KEY"))) { Console.WriteLine("Nothing was sent: --send and a key are needed."); return Verify.Failures.Count == 0 ? 2 : 1; }

        const string Provider = "nvidia-super", Entry = "Orbit:Ai:Providers:Hosted:" + Provider;
        var settings = new ConfigurationBuilder().AddJsonFile(Path.Combine(HostedLessonEvaluation.Repository(), "Orbit.Web", "appsettings.Development.json")).Build().GetSection(Entry)
            .GetChildren().ToDictionary(x => $"{Entry}:{x.Key}", x => x.Value);
        settings[Entry + ":MaxRetries"] = "0";
        settings["Orbit:Ai:Providers:HostedAllowed"] = "true";
        settings["Orbit:Ai:Providers:Routes:AnswerQuestion"] = Provider;
        settings["Orbit:Ai:Providers:HostedAccess:Teacher:0"] = "AnswerQuestion";
        var quota = new Quota();
        using var network = new HostedLessonEvaluation.CountingNetwork(folder, cvs.Length, null);
        await using var services = TestWorld.BuildServices(true, settings, s =>
        {
            s.AddScoped<IAiQuotaPolicy>(_ => quota);   // no database here
            s.AddScoped<IAiUsageLog>(_ => quota);
            s.AddHttpClient("orbit-ai-hosted-" + Provider).AddHttpMessageHandler(() => new HostedLessonEvaluation.NetworkStep(network));
        });
        Verify.Section("CV, live: read by the hosted model");
        var answers = new List<CvDetails?>();
        foreach (var text in texts)
        {
            await using var scope = services.CreateAsyncScope();
            var (status, found) = await scope.ServiceProvider.GetRequiredService<ClassroomWriter>().CvAsync(new AiPrincipal(Guid.NewGuid().ToString(), AiRole.Teacher, null), text, Subjects, default);
            Console.WriteLine($"{status}: {(found is null ? "nothing" : Show(found))}");
            answers.Add(found);
        }
        var (english, arabic) = (answers[0], answers[1]);
        Verify.That(english is { Qualification: "بكالوريوس" } && english.Education.SequenceEqual([new("بكالوريوس", "Computer Science", "Hashemite University", "2015", "")]), "English: the finished degree, and not the master that is still open");
        Verify.That(english is not null && english.Positions.SequenceEqual([new("", "Computer Science Teacher", "Cedar Example School", "2019", "حتى الآن"), new("", "IT Trainer", "Demo Skills Centre", "2016", "2019")]), "English: both jobs");
        Verify.That(english?.Certifications is [{ Name: "Teaching with Technology", Place: "British Council", From: "2021" }] && english.SubjectId == SubjectId("Computer Science") && english.ExperienceYears is null, "English: the course and the subject, and no number of years, because the CV states none");
        Verify.That(arabic is { Qualification: "بكالوريوس" } && arabic.Education.SequenceEqual([new("بكالوريوس", "الأحياء", "جامعة مؤتة", "2013", "")]), "Arabic: the finished degree, and not the master that is still open");
        Verify.That(arabic is not null && arabic.Positions.SequenceEqual([new("", "معلمة علوم", "مدرسة الأرز النموذجية", "2018", "حتى الآن"), new("", "معلمة مساعدة", "روضة الندى التجريبية", "2014", "2018")]), "Arabic: both jobs");
        Verify.That(arabic?.Certifications is [{ Name: "التعلم النشط", Place: "وزارة التربية والتعليم", From: "2019" }] && arabic.SubjectId == SubjectId("Science") && arabic.ExperienceYears is null, "Arabic: the course and the subject, and no number of years");
        for (var i = 0; i < cvs.Length; i++)
        {
            var (source, cv) = ($" {CvParser.Key(texts[i])} ", answers[i]);
            var invented = cv is null ? [] : cv.Education.Concat(cv.Positions).Concat(cv.Certifications).SelectMany(row => new[] { row.Name, row.Place, row.From, row.To }).Where(value => value.Length > 0 && value != "حتى الآن" && !source.Contains($" {CvParser.Key(value)} ")).ToList();
            Verify.That(cv is not null && invented.Count == 0, $"{cvs[i].Name}: every name and year stands in the CV" + (invented.Count > 0 ? ": " + string.Join(", ", invented) : ""));
        }
        var sent = Directory.GetFiles(folder, "*-request.json").Select(file => System.Text.RegularExpressions.Regex.Unescape(File.ReadAllText(file))).ToList();
        Verify.That(network.Requests.Count == cvs.Length && !sent.Any(body => cvs.SelectMany(cv => cv.Secrets).Any(body.Contains)), "one request for each CV, and no personal detail in what was really sent");
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }

    private static string Show(CvDetails cv)
    {
        static string Rows(IEnumerable<CvRecord> rows) => string.Join(" / ", rows.Select(row => string.Join(", ", new[] { row.Kind, row.Name, row.Place, row.From, row.To }.Where(part => part.Length > 0))));
        return $"degree={cv.Qualification} years={cv.ExperienceYears} subject={Subjects.FirstOrDefault(s => s.Id == cv.SubjectId)?.English} education=[{Rows(cv.Education)}] jobs=[{Rows(cv.Positions)}] certificates=[{Rows(cv.Certifications)}] skills=[{string.Join(", ", cv.Skills)}] open={cv.Unclear}";
    }
}
