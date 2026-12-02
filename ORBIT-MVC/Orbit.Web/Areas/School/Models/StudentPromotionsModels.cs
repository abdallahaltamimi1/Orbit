using System.ComponentModel.DataAnnotations;
using Orbit.Web.Data;
using Orbit.Web.Controllers;

namespace 
Orbit.Web.Areas.School.Models.StudentPromotions
;

    public sealed class Selection
    {
        public Guid SourceYearId { get; set; }
        public Guid TargetYearId { get; set; }
        public List<DecisionInput> Choices { get; set; } = [];
    }

    public sealed class DecisionInput
    {
        public Guid EnrollmentId { get; set; }
        public bool Selected { get; set; }
        public string? Outcome { get; set; }
        public Guid? SectionId { get; set; }
    }

    public sealed record Overview(Guid SchoolId, AcademicYear? Source, AcademicYear? Target, List<AcademicYear> Destinations,
        List<StudentPromotionPlan.SourceStudent> Students, List<StudentPromotionPlan.Destination> Sections, int Page, bool HasNext,
        List<BatchSummary> History, int HistoryPage, bool HasMoreHistory);

    public sealed record PreviewPage(Guid SchoolId, StudentPromotionPlan.Plan Plan, string? Token);

    public sealed record BatchSummary(Guid Id, string Source, string Target, DateTimeOffset ExecutedAt);

    public sealed record DecisionSummary(Guid Id, string Student, string SourceGrade, string SourceSection, string? TargetGrade,
        string? TargetSection, string Outcome, string? CorrectionReason, DateTimeOffset? CorrectedAt, string? CorrectedBy);

    public sealed record BatchPage(Guid SchoolId, Guid Id, string Source, string Target, DateTimeOffset ExecutedAt,
        string Executor, bool CorrectionWindow, List<DecisionSummary> Decisions);
