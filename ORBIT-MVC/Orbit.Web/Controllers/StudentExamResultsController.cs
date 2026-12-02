using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

[Authorize(Roles = "Student")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class StudentExamResultsController(OrbitIdentityContext db, UserManager<OrbitUser> users,
    ExamGradeQueries grades) : Controller
{
    [HttpGet("/student/exam-results")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var student = await users.GetUserAsync(User);
        if (student is not { AccountStatus: "Active", MustChangePassword: false }) return Forbid();
        if (!await grades.Ready(ct)) return StatusCode(503);
        var results = await (from mark in db.Set<ExamMark>().AsNoTracking()
                             join exam in db.Set<ExamAssessment>().AsNoTracking() on mark.AssessmentId equals exam.Id
                             join enrollment in db.Set<StudentEnrollment>().AsNoTracking() on mark.EnrollmentId equals enrollment.Id
                             join profile in db.Set<StudentRecord>().AsNoTracking() on enrollment.StudentId equals profile.Id
                             join year in db.Set<AcademicYear>().AsNoTracking() on exam.AcademicYearId equals year.Id
                             join subject in db.Set<SchoolSubject>().AsNoTracking() on exam.SubjectId equals subject.Id
                             where profile.UserId == student.Id && exam.State == "Published" &&
                                 enrollment.SchoolId == exam.SchoolId && enrollment.AcademicYearId == exam.AcademicYearId &&
                                 year.SchoolId == exam.SchoolId && year.Status != "Upcoming" &&
                                 subject.SchoolId == exam.SchoolId
                             orderby exam.ScheduledAt descending
                             select new Result(year.Name, exam.SemesterNumber, subject.Name, exam.Title,
                                 exam.MaximumScore, mark.State, mark.Score)).ToListAsync(ct);
        var cards = await (from card in db.Set<SemesterReportCard>().AsNoTracking()
                           join enrollment in db.Set<StudentEnrollment>().AsNoTracking() on card.EnrollmentId equals enrollment.Id
                           join profile in db.Set<StudentRecord>().AsNoTracking() on enrollment.StudentId equals profile.Id
                           join year in db.Set<AcademicYear>().AsNoTracking() on card.AcademicYearId equals year.Id
                           where profile.UserId == student.Id && card.SchoolId == enrollment.SchoolId &&
                               card.AcademicYearId == enrollment.AcademicYearId && year.SchoolId == card.SchoolId &&
                               !db.Set<SemesterReportCard>().Any(later => later.SchoolId == card.SchoolId &&
                                   later.AcademicYearId == card.AcademicYearId && later.SemesterNumber == card.SemesterNumber &&
                                   later.EnrollmentId == card.EnrollmentId && later.VersionNumber > card.VersionNumber)
                           orderby year.StartDate descending, card.SemesterNumber
                           select new Card(card.Id, year.Name, card.SemesterNumber, card.VersionNumber))
            .ToListAsync(ct);
        var ids = cards.Select(card => card.Id).ToArray();
        var subjects = await db.Set<SemesterReportSubject>().AsNoTracking()
            .Where(row => ids.Contains(row.ReportCardId)).OrderBy(row => row.SubjectName)
            .Select(row => new CardSubject(row.ReportCardId, row.SubjectName, row.Percentage)).ToListAsync(ct);
        var annualCards = new List<AnnualCard>();
        var annualSubjects = new List<AnnualSubject>();
        if (await grades.AnnualReady(ct))
        {
            annualCards = await (from card in db.Set<AnnualReportCard>().AsNoTracking()
                join enrollment in db.Set<StudentEnrollment>().AsNoTracking() on card.EnrollmentId equals enrollment.Id
                join profile in db.Set<StudentRecord>().AsNoTracking() on enrollment.StudentId equals profile.Id
                join year in db.Set<AcademicYear>().AsNoTracking() on card.AcademicYearId equals year.Id
                where profile.UserId == student.Id && card.SchoolId == enrollment.SchoolId &&
                    card.AcademicYearId == enrollment.AcademicYearId && year.SchoolId == card.SchoolId &&
                    !db.Set<AnnualReportCard>().Any(later => later.SchoolId == card.SchoolId &&
                        later.AcademicYearId == card.AcademicYearId && later.EnrollmentId == card.EnrollmentId &&
                        later.VersionNumber > card.VersionNumber)
                orderby year.StartDate descending
                select new AnnualCard(card.Id, year.Name, card.VersionNumber, card.Semester1CardId, card.Semester2CardId))
                .ToListAsync(ct);
            var annualIds = annualCards.Select(x => x.Id).ToArray();
            annualSubjects = await db.Set<AnnualReportSubject>().AsNoTracking()
                .Where(x => annualIds.Contains(x.ReportCardId)).OrderBy(x => x.SubjectName)
                .Select(x => new AnnualSubject(x.ReportCardId, x.SubjectName,
                    x.Semester1Percentage, x.Semester2Percentage, x.AnnualPercentage)).ToListAsync(ct);
        }
        return View(new ResultsPage(results, cards, subjects, annualCards, annualSubjects));
    }

    public sealed record Result(string Year, byte Semester, string Subject, string Title,
        decimal Maximum, string State, decimal? Score);
    public sealed record Card(Guid Id, string Year, byte Semester, int Version);
    public sealed record CardSubject(Guid CardId, string Subject, decimal Percentage);
    public sealed record AnnualCard(Guid Id, string Year, int Version, Guid Semester1Id, Guid Semester2Id);
    public sealed record AnnualSubject(Guid CardId, string Subject, decimal Semester1, decimal Semester2, decimal Annual);
    public sealed record ResultsPage(IReadOnlyList<Result> Results, IReadOnlyList<Card> Cards,
        IReadOnlyList<CardSubject> Subjects, IReadOnlyList<AnnualCard> AnnualCards,
        IReadOnlyList<AnnualSubject> AnnualSubjects);
}
