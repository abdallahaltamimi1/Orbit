using System.ComponentModel.DataAnnotations;
using Orbit.Web.Data;
using Orbit.Web.Controllers;

namespace 
Orbit.Web.Areas.Teacher.Models.TeacherDashboard
;

    public sealed record Assignment(string School, string AcademicYear, string Grade, string Section, string Subject);

    public sealed record DashboardModel(string DisplayName, IReadOnlyList<Assignment> Assignments);
