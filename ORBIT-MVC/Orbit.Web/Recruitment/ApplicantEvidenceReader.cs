using Microsoft.EntityFrameworkCore;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Documents;
using Orbit.Web.Models;

namespace Orbit.Web.Recruitment;

/// <summary>
/// Collects what a school may see of one applicant: the application, then the portfolio and the CV, each only while the teacher shares it. The conditions are
/// the ones of the portfolio page and of the CV download, and they are read from the database for every analysis. Nothing is written or sent anywhere.
/// </summary>
public sealed class ApplicantEvidenceReader(OrbitIdentityContext db)
{
    public async Task<ApplicantRecord> FromApplicationAsync(RecruitmentApplication application, CancellationToken ct)
    {
        var subjects = await db.Set<SubjectCatalogEntry>().AsNoTracking().Select(row => new CvSubject(row.Id, row.NameEn, row.NameAr)).ToListAsync(ct);
        var record = new ApplicantRecord(subjects);
        record.AddSubject(null, application.SubjectName, EvidenceSource.Application);
        record.AddYears(application.ExperienceYears, EvidenceSource.Application);
        record.AddLines(EvidenceKind.Degree, application.Qualification, EvidenceSource.Application);
        return record;
    }

    /// <summary>The teacher when the portfolio is open to schools at this moment, otherwise null.</summary>
    public Task<TeacherRecord?> SharedTeacherAsync(Guid teacherId, CancellationToken ct) =>
        (from teacher in db.Set<TeacherRecord>().AsNoTracking()
         join account in db.Users on teacher.UserId equals account.Id
         where teacher.Id == teacherId && teacher.Available && teacher.ShareWithSchools && account.AccountStatus == "Active"
         select teacher).SingleOrDefaultAsync(ct);

    /// <summary>The e-mail address of each teacher's account. It only decides where AI may read the records, and is never shown or sent.</summary>
    public Task<Dictionary<Guid, string?>> AccountEmailsAsync(List<Guid> teachers, CancellationToken ct) =>
        (from teacher in db.Set<TeacherRecord>().AsNoTracking()
         join account in db.Users on teacher.UserId equals account.Id
         where teachers.Contains(teacher.Id)
         select new { teacher.Id, account.Email }).ToDictionaryAsync(row => row.Id, row => (string?)row.Email, ct);

    public static void AddPortfolio(ApplicantRecord record, RecruitmentApplication application, TeacherRecord teacher)
    {
        record.Portfolio = SourceState.Read;
        record.AddSubject(teacher.PrimarySubjectId, null, EvidenceSource.Portfolio);
        record.AddYears(teacher.ExperienceYears, EvidenceSource.Portfolio);
        record.AddLines(EvidenceKind.Degree, teacher.Qualification, EvidenceSource.Portfolio);
        record.AddLines(EvidenceKind.Degree, teacher.Education, EvidenceSource.Portfolio);
        record.AddLines(EvidenceKind.Position, teacher.Positions, EvidenceSource.Portfolio);
        record.AddLines(EvidenceKind.Certificate, teacher.Certifications, EvidenceSource.Portfolio);
        record.AddLines(EvidenceKind.Skill, teacher.Skills, EvidenceSource.Portfolio);

        // The application is a copy from the day of applying, and the portfolio may have changed since.
        AddDifference(record, EvidenceKind.Subject);
        AddDifference(record, EvidenceKind.Years);
        if (!string.IsNullOrWhiteSpace(teacher.Qualification) && CvParser.Key(teacher.Qualification) != CvParser.Key(application.Qualification))
            record.Differences.Add(new SourceDifference(EvidenceKind.Degree, application.Qualification, teacher.Qualification));
    }

    private static void AddDifference(ApplicantRecord record, EvidenceKind kind)
    {
        var before = record.Evidence.FirstOrDefault(item => item.Kind == kind && item.Sources.HasFlag(EvidenceSource.Application));
        var now = record.Evidence.FirstOrDefault(item => item.Kind == kind && item.Sources.HasFlag(EvidenceSource.Portfolio));
        if (before is not null && now is not null && before != now) record.Differences.Add(new SourceDifference(kind, before.Text, now.Text));
    }

    /// <summary>Reads the stored CV with ORBIT's own rules. Contact details, the address and the summary are never taken over.</summary>
    public async Task AddCvAsync(ApplicantRecord record, TeacherRecord teacher, CancellationToken ct)
    {
        if (!teacher.ShareCV) return;
        var file = await db.Set<TeacherCv>().AsNoTracking().Where(cv => cv.TeacherId == teacher.Id).Select(cv => cv.Content).SingleOrDefaultAsync(ct);
        if (file is null) return;
        // A damaged file can take very long. Reading cannot be interrupted, so the page stops waiting for it when the time is over.
        var (problem, cv) = await Task.Run(() => Read(file, record.Subjects), ct).WaitAsync(ct);
        if (cv is null || problem != CvFileProblem.None) { record.Cv = SourceState.Unreadable; return; }

        record.Cv = cv.Complete ? SourceState.Read : SourceState.PartlyRead;
        record.AddYears(cv.ExperienceYears, EvidenceSource.Cv);
        if (cv.Education.Count == 0) record.Add(EvidenceKind.Degree, cv.Qualification, EvidenceSource.Cv);
        foreach (var row in cv.Education) record.Add(EvidenceKind.Degree, Line(row), EvidenceSource.Cv);
        foreach (var row in cv.Positions) record.Add(EvidenceKind.Position, Line(row), EvidenceSource.Cv);
        foreach (var row in cv.Certifications) record.Add(EvidenceKind.Certificate, Line(row), EvidenceSource.Cv);
        foreach (var skill in cv.Skills) record.Add(EvidenceKind.Skill, skill, EvidenceSource.Cv);
    }

    /// <summary>
    /// The teacher's lessons among their latest public posts, by the same rule as their public profile. Only lessons count as professional work here. Announcements,
    /// likes and everything in a private or a school channel are left out, and so is a channel about another subject.
    /// </summary>
    public async Task<List<TeacherWorkspaceController.PublicContribution>> PublicLessonsAsync(Guid owner, Guid subject, CancellationToken ct)
    {
        var channels = await db.Set<EducationalChannel>().AsNoTracking().Where(row => row.OwnerUserId == owner && (row.StandaloneSubjectId == null || row.StandaloneSubjectId == subject))
            .Select(row => row.Id).ToListAsync(ct);
        var posts = await TeacherWorkspaceController.PublicPostsOf(db, owner).ToListAsync(ct);
        return [.. posts.Where(post => post.Kind == "Lesson" && channels.Contains(post.ChannelId))];
    }

    public async Task AddActivityAsync(ApplicantRecord record, Guid owner, Guid subject, CancellationToken ct)
    {
        foreach (var lesson in await PublicLessonsAsync(owner, subject, ct)) record.Activity.Add(new Evidence(EvidenceKind.Activity, lesson.Title, EvidenceSource.Orbit));
    }

    private static (CvFileProblem Problem, CvDetails? Cv) Read(byte[] file, IReadOnlyList<CvSubject> subjects)
    {
        var (text, problem) = CvFile.Read(file);
        return (problem, problem == CvFileProblem.None ? CvParser.Parse(text, subjects) : null);
    }

    /// <summary>The same form that the portfolio stores, so an equal record from both sources is recognised as one.</summary>
    private static string Line(CvRecord row)
    {
        var period = row.To.Length > 0 ? $"{row.From} - {row.To}" : row.From;
        return string.Join(PortfolioText.Separator, new[] { row.Kind, row.Name, row.Place, period }.Where(part => part.Length > 0));
    }
}
