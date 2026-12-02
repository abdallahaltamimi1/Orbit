using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

using Orbit.Web.Areas.Teacher.Models.TeacherDashboard;

namespace Orbit.Web.Areas.Teacher.Controllers;

[Area("Teacher")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TeacherDashboardController(OrbitIdentityContext db, UserManager<OrbitUser> users) : Controller
{
    [Authorize(Roles = "Teacher")]
    [HttpGet("/teacher-index.html")]
    public IActionResult Index() => LocalRedirect("/teacher-dashboard/teacher-dashboard.html");

    [Authorize(Roles = "Teacher")]
    [HttpGet("/teacher-dashboard/teacher-dashboard.html")]
    public async Task<IActionResult> Dashboard(CancellationToken ct)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();

        var assignments = await db.Database.SqlQuery<Assignment>($"""
            SELECT school.Name AS School, year.Name AS AcademicYear, grade.Name AS Grade,
                   section.Name AS Section, subject.Name AS Subject
            FROM dbo.Teachers teacher
            JOIN dbo.SchoolTeachers roster ON roster.TeacherId = teacher.Id
            JOIN dbo.TeachingAssignments assignment ON assignment.SchoolId = roster.SchoolId AND assignment.SchoolTeacherId = roster.Id
            JOIN dbo.Schools school ON school.Id = assignment.SchoolId
            JOIN dbo.AcademicYears year ON year.SchoolId = assignment.SchoolId AND year.Id = assignment.AcademicYearId
            JOIN dbo.Sections section ON section.SchoolId = assignment.SchoolId AND section.AcademicYearId = year.Id AND section.Id = assignment.SectionId
            JOIN dbo.Grades grade ON grade.SchoolId = section.SchoolId AND grade.Id = section.GradeId
            JOIN dbo.SchoolSubjects subject ON subject.SchoolId = assignment.SchoolId AND subject.Id = assignment.SubjectId
            WHERE teacher.UserId = {user.Id} AND roster.Status = 'Active' AND assignment.Status = 'Active'
                AND school.Status = 'Approved' AND year.Status = 'Active'
                AND section.Status = 'Active' AND grade.Status = 'Active' AND subject.Status = 'Active'
            ORDER BY school.Name, grade.NumericLevel, section.Name, subject.Name, assignment.Id
            """).ToListAsync(ct);
        return View(new DashboardModel(user.DisplayName, assignments));
    }



}
