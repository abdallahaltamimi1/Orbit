using System.ComponentModel.DataAnnotations;
using Orbit.Web.Data;
using Orbit.Web.Controllers;

namespace 
Orbit.Web.Areas.School.Models.SchoolEvaluations
;

    public sealed record FilterOption(Guid Id, string Label);

    public sealed record EvaluationRow(string Student, string Teacher, string Year, string Assignment, decimal Score,
        decimal MaximumScore, string Feedback, string State, DateTimeOffset? ReleasedAt, DateTimeOffset UpdatedAt, bool Corrected, EducationalAssignmentsController.ReleasedResult? PreviousRelease);

    public sealed record Overview(Guid SchoolId, EvaluationFilters Filters, List<FilterOption> Years, List<FilterOption> Sections,
        List<FilterOption> Teachers, List<FilterOption> Assignments, List<EvaluationRow> Items);

    public sealed class EvaluationFilters
    {
        public Guid? YearId { get; set; }
        public Guid? SectionId { get; set; }
        public Guid? TeacherId { get; set; }
        public Guid? AssignmentId { get; set; }
        public string? State { get; set; }
    }
