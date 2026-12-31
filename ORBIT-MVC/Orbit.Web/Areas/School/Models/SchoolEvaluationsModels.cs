using Orbit.Web.Controllers;
using Orbit.Web.Models;

namespace Orbit.Web.Areas.School.Models.SchoolEvaluations;

public sealed record FilterOption(Guid Id, string Label);

/// <summary>One submission with its evaluation. Without an evaluation there is no score, no feedback and no state.</summary>
/// <param name="Teacher">Who evaluated it, or who made the assignment while nobody has.</param>
/// <param name="EnrollmentId">The student's record of that year.</param>
public sealed record EvaluationRow(string Student, string Teacher, string Year, string Assignment, decimal? Score,
    decimal MaximumScore, string? Feedback, string? State, DateTimeOffset? ReleasedAt, DateTimeOffset? UpdatedAt, bool Corrected, EducationalAssignmentsController.ReleasedResult? PreviousRelease,
    DateTimeOffset SubmittedAt, Guid ChannelId, Guid? EnrollmentId);

public sealed record Overview(Guid SchoolId, EvaluationFilters Filters, List<FilterSelect> Selects, List<EvaluationRow> Items, bool HasNext);

public sealed class EvaluationFilters
{
    public Guid? YearId { get; set; }
    public Guid? GradeId { get; set; }
    public Guid? SectionId { get; set; }
    public Guid? SubjectId { get; set; }
    /// <summary>The teacher in the school's register, as in the other tabs.</summary>
    public Guid? TeacherId { get; set; }
    public Guid? StudentId { get; set; }
    public Guid? AssignmentId { get; set; }
    public bool Focus { get; set; }
    public string? State { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public int Page { get; set; } = 1;
}
