using System.Globalization;
using System.Reflection;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Documents;
using Orbit.Web.Recruitment;

/// <summary>The comparison of one applicant with a job (phase 1, fixed rules). Every person is invented. No database, no network and no model.</summary>
internal static class ApplicantAnalysisChecks
{
    private static readonly CvSubject Physics = new(Guid.NewGuid(), "Physics", "الفيزياء"), Math = new(Guid.NewGuid(), "Math", "الرياضيات"),
        Science = new(Guid.NewGuid(), "Science", "العلوم"), Computer = new(Guid.NewGuid(), "Computer Science", "الحاسوب");
    private static readonly CvSubject[] Subjects = [Physics, Math, Science, Computer];

    public static void Run()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("en");
        Requirements();
        SubjectAndYears();
        Degrees();
        Texts();
        Sources();
        Limits();
    }

    private static RecruitmentOpportunity Job(int years = 0, string qualifications = "", string skills = "", string grades = "") =>
        new() { SubjectId = Physics.Id, Experience = years, Qualifications = qualifications, Skills = skills, Grades = grades, Status = "Published" };

    private static ApplicantRecord Person(params (EvidenceKind Kind, string Text)[] lines)
    {
        var record = new ApplicantRecord(Subjects);
        foreach (var (kind, text) in lines) record.Add(kind, text, EvidenceSource.Portfolio);
        return record;
    }

    private static Finding One(ApplicantRecord person, RecruitmentOpportunity job, RequirementKind kind) =>
        new ApplicantComparison(person, job.SubjectId).Compare(JobRequirements.Of(job, "Physics")).First(row => row.Requirement.Kind == kind);

    private static void Expect(Finding finding, FindingStatus status, string reason, string what) =>
        Verify.That(finding.Status == status && finding.Reason == reason, $"{what} (got {finding.Status}, {finding.Reason})");

    private static void Requirements()
    {
        Verify.Section("Applicant analysis: requirements");
        var list = JobRequirements.Of(Job(2, "Bachelor's degree in Physics\r\nTeaching licence", "Lesson planning، Excel; Excel", "5-6"), "Physics");
        Verify.That(list.Select(row => row.Kind).SequenceEqual([RequirementKind.Subject, RequirementKind.Experience, RequirementKind.Qualification, RequirementKind.Qualification, RequirementKind.Skill, RequirementKind.Skill, RequirementKind.Grades]),
            "every field of the job gives its own requirements, and a repeated skill appears once");
        Verify.That(list.Select(row => row.Number).SequenceEqual(Enumerable.Range(1, 7)), "the requirements are numbered in order");
        Verify.That(JobRequirements.Of(Job(), "Physics").Count == 1, "a job without texts asks only for its subject; zero years is no requirement");
    }

    private static void SubjectAndYears()
    {
        Verify.Section("Applicant analysis: subject and years");
        var job = Job(3);
        var stated = new ApplicantRecord(Subjects);
        stated.AddSubject(null, "الفيزياء", EvidenceSource.Application);
        Expect(One(stated, job, RequirementKind.Subject), FindingStatus.Met, "SubjectFound", "the Arabic name in the application is the English subject of the job");
        Expect(One(Person((EvidenceKind.Degree, "بكالوريوس · فيزياء · جامعة · 2018")), job, RequirementKind.Subject), FindingStatus.Met, "SubjectFound", "a finished degree in the subject counts");
        Expect(One(Person((EvidenceKind.Position, "Physics Teacher · Example School · 2015 - 2020")), job, RequirementKind.Subject), FindingStatus.Partial, "SubjectInPositions", "a position alone documents the subject only partly");
        var other = new ApplicantRecord(Subjects);
        other.AddSubject(Math.Id, null, EvidenceSource.Portfolio);
        Expect(One(other, job, RequirementKind.Subject), FindingStatus.Manual, "SubjectOther", "another subject asks for a person");
        Expect(One(Person(), job, RequirementKind.Subject), FindingStatus.NotDocumented, "SubjectNone", "no subject is missing information");
        Expect(One(Person((EvidenceKind.Degree, "ماجستير فيزياء قيد الدراسة")), job, RequirementKind.Subject), FindingStatus.NotDocumented, "SubjectNone", "an unfinished degree does not document the subject");

        Finding Years(params int?[] values)
        {
            var person = new ApplicantRecord(Subjects);
            foreach (var (value, at) in values.Select((value, at) => (value, at))) person.AddYears(value, (EvidenceSource)(1 << at));
            return One(person, job, RequirementKind.Experience);
        }
        Expect(Years(3), FindingStatus.Met, "YearsReached", "exactly the minimum is enough");
        Expect(Years(2), FindingStatus.Manual, "YearsFewer", "fewer stated years ask for a person and are never a refusal");
        Expect(Years(2, 5), FindingStatus.Manual, "YearsDiffer", "sources that disagree ask for a person");
        Expect(Years(null, 4), FindingStatus.Met, "YearsReached", "the portfolio answers when the application is silent");
        Expect(Years(), FindingStatus.NotDocumented, "YearsNone", "no years are missing information");
        Expect(One(Person((EvidenceKind.Position, "Teacher · Example School · 2015 - 2024")), job, RequirementKind.Experience), FindingStatus.Partial, "YearsInPositions", "periods are not added up to years");
    }

    private static void Degrees()
    {
        Verify.Section("Applicant analysis: degrees");
        Finding Degree(string asked, params string[] recorded) => One(Person([.. recorded.Select(text => (EvidenceKind.Degree, text))]), Job(qualifications: asked), RequirementKind.Qualification);
        Expect(Degree("Bachelor's degree in Physics", "بكالوريوس · فيزياء · جامعة اليرموك · 2018"), FindingStatus.Met, "DegreeFound", "an English requirement and an Arabic record");
        Expect(Degree("بكالوريوس في الفيزياء", "Bachelor of Science in Physics"), FindingStatus.Met, "DegreeFound", "an Arabic requirement and an English record");
        Expect(Degree("Bachelor of Science in Physics", "بكالوريوس · Physics · 2015"), FindingStatus.Met, "DegreeFound", "the name of the faculty is not a second field");
        Expect(Degree("Bachelor's degree or higher", "ماجستير · إدارة"), FindingStatus.Met, "DegreeFound", "a higher degree reaches the level");
        Expect(Degree("Bachelor's degree in Physics", "بكالوريوس · تاريخ"), FindingStatus.Partial, "DegreeLevelOnly", "the level without the field is partly documented");
        Expect(Degree("Bachelor's degree in Physics", "بكالوريوس · تاريخ", "دبلوم · فيزياء"), FindingStatus.Partial, "DegreeLevelOnly", "level and field from two different records are not one qualification");
        Expect(Degree("Bachelor's degree in a relevant field", "بكالوريوس · تاريخ"), FindingStatus.Partial, "DegreeLevelOnly", "a relevant field is not decided by rules");
        Expect(Degree("Master's degree", "بكالوريوس · فيزياء"), FindingStatus.Manual, "DegreeOther", "a different level asks for a person");
        Expect(Degree("Master's degree", "Master's degree in Physics, in progress"), FindingStatus.Manual, "DegreeUnread", "a degree that is not finished is not counted");
        Expect(Degree("دبلوم عالي في التربية", "دبلوم · تربية"), FindingStatus.Manual, "DegreeOther", "a diploma is not a higher diploma");
        Expect(Degree("Bachelor's degree"), FindingStatus.NotDocumented, "DegreeNone", "no recorded degree is missing information");
    }

    private static void Texts()
    {
        Verify.Section("Applicant analysis: skills and other texts");
        Finding Skill(string asked, params (EvidenceKind, string)[] recorded) => One(Person(recorded), Job(skills: asked), RequirementKind.Skill);
        Finding Text(string asked, params (EvidenceKind, string)[] recorded) => One(Person(recorded), Job(qualifications: asked), RequirementKind.Qualification);
        Expect(Skill("Classroom management", (EvidenceKind.Skill, "إدارة الصف")), FindingStatus.Met, "TextFound", "ORBIT's own skills match in both languages");
        Expect(Skill("Communication", (EvidenceKind.Skill, "التواصل الفعّال")), FindingStatus.Met, "TextFound", "a word of a known skill matches across languages");
        Expect(Skill("Microsoft Excel", (EvidenceKind.Skill, "Microsoft Word")), FindingStatus.Partial, "TextPartly", "half of the words is a related record");
        Expect(Skill("Robotics", (EvidenceKind.Skill, "إدارة الصف")), FindingStatus.NotDocumented, "TextNone", "a skill without a record is not documented");
        Expect(Skill("Teaching", (EvidenceKind.Position, "Physics Teacher")), FindingStatus.Manual, "TextUnclear", "a word that says nothing is not counted as met");
        Expect(Skill("Art", (EvidenceKind.Skill, "Writing articles")), FindingStatus.NotDocumented, "TextNone", "a short word does not match the beginning of another");
        Expect(Text("ICDL certificate", (EvidenceKind.Certificate, "شهادة · ICDL · 2014")), FindingStatus.Met, "TextFound", "a certificate is found by its name");
        Expect(Text("First aid certificate"), FindingStatus.NotDocumented, "TextNone", "a certificate without a record is not documented");
        Expect(Text("Lesson planning and classroom management", (EvidenceKind.Skill, "إدارة الصف"), (EvidenceKind.Skill, "تخطيط الدروس")), FindingStatus.Met, "TextFound", "two known skills may stand in two records");
        Expect(Text("Can fly and is faster than a car"), FindingStatus.Manual, "TextUnclear", "a requirement that nobody can check asks for a person");
        Expect(Text("3 years in an international school", (EvidenceKind.Position, "Teacher · International school")), FindingStatus.Manual, "TextUnclear", "a number in a text is not judged");
        Expect(One(Person((EvidenceKind.Position, "Physics Teacher")), Job(grades: "7-9"), RequirementKind.Grades), FindingStatus.Manual, "Grades", "grades are never guessed");
    }

    private static void Sources()
    {
        Verify.Section("Applicant analysis: sources");
        var application = new RecruitmentApplication { Qualification = "بكالوريوس", ExperienceYears = 2, SubjectName = "الفيزياء" };
        var teacher = new TeacherRecord { Qualification = "ماجستير", ExperienceYears = 4, PrimarySubjectId = Physics.Id, Skills = "إدارة الصف\nExcel", Bio = "Private story", UserId = Guid.NewGuid() };
        var person = new ApplicantRecord(Subjects);
        person.AddSubject(null, application.SubjectName, EvidenceSource.Application);
        person.AddYears(application.ExperienceYears, EvidenceSource.Application);
        person.AddLines(EvidenceKind.Degree, application.Qualification, EvidenceSource.Application);
        ApplicantEvidenceReader.AddPortfolio(person, application, teacher);
        Verify.That(person.Evidence.Single(item => item.Kind == EvidenceKind.Subject).Sources == (EvidenceSource.Application | EvidenceSource.Portfolio), "the same subject from two sources is one record with both sources");
        Verify.That(person.Differences.Select(change => change.Kind).SequenceEqual([EvidenceKind.Years, EvidenceKind.Degree]), "changed years and a changed qualification are reported, an equal subject is not");
        Verify.That(person.Evidence.All(item => !item.Text.Contains("Private story")), "the biography is not used");
        Verify.That(person.Cv == SourceState.NotShared && person.Portfolio == SourceState.Read, "without a CV the state says only that none is shared");
    }

    private static void Limits()
    {
        Verify.Section("Applicant analysis: what it may never do");
        Verify.That(!RecruitmentController.CanAnalyse("Closed", "Pending") && !RecruitmentController.CanAnalyse("Published", "Accepted") && !RecruitmentController.CanAnalyse("Published", "Rejected") && !RecruitmentController.CanAnalyse("Draft", "Pending"),
            "closed jobs and decided applications are not compared");
        Verify.That(new[] { "Pending", "Review", "Shortlisted" }.All(status => RecruitmentController.CanAnalyse("Published", status)), "open applications of a published job are compared");
        var types = typeof(ApplicantComparison).Assembly.GetTypes().Where(type => type.Namespace == "Orbit.Web.Recruitment" && !type.Name.Contains('<')).ToList();
        var members = types.SelectMany(type => type.GetMembers()).Select(member => member.Name).ToList();
        Verify.That(!members.Any(name => new[] { "Score", "Rank", "Percent", "Recommend", "Best" }.Any(word => name.Contains(word))), "the comparison by fixed rules carries no score, no rank and no recommendation; the one suggestion of phase 2 stands in its own part (CandidateSuggestionChecks)");
        var used = types.SelectMany(type => type.GetConstructors()).SelectMany(made => made.GetParameters())
            .Concat(typeof(RecruitmentController).GetMethod("Analyse")!.GetParameters()).Select(part => part.ParameterType.Namespace ?? "");
        Verify.That(!used.Any(name => name.StartsWith("Orbit.Ai") || name.StartsWith("Orbit.Web.Ai")), "no AI service is used");
        Verify.That(Enum.GetNames<FindingStatus>().SequenceEqual(["Met", "Partial", "NotDocumented", "Manual"]), "there are exactly four statuses, and none says that the applicant lacks something");
        Verify.That(typeof(RecruitmentController).GetMethod("Analyse")!.GetCustomAttributes<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Single().Roles == "School", "only the School role may ask");
    }
}
