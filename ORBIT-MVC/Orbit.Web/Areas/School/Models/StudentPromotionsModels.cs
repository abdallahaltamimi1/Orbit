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
        /// <summary>Where the manager was: the section shown and the page of the list. Only used to come back to the same place.</summary>
        public Guid? SectionId { get; set; }
        public int Page { get; set; } = 1;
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
        List<BatchSummary> History, int HistoryPage, bool HasMoreHistory)
    {
        public List<SourceSection> SourceSections { get; init; } = [];
        public Guid? SectionId { get; init; }
        public Dictionary<Guid, StudentPromotionPlan.Suggestion> Suggestions { get; init; } = [];
        public List<Gap> Gaps { get; init; } = [];
        /// <summary>The choices the manager made before opening the preview, by enrollment.</summary>
        public Dictionary<Guid, DecisionInput> Previous { get; init; } = [];
        public string? Problem { get; init; }
    }

    public sealed record SourceSection(Guid Id, string Name);

    /// <summary>Why the students of one grade have no destination. Kind: "Level" (the grade has no level), "Grade" (no single next grade) or "Section" (the next grade has no section in the target year).</summary>
    public sealed record Gap(string Kind, string Grade, string? NextGrade);

    public sealed record PreviewPage(Guid SchoolId, StudentPromotionPlan.Plan Plan, string? Token, Selection Selection);

    public sealed record BatchSummary(Guid Id, string Source, string Target, DateTimeOffset ExecutedAt);

    public sealed record DecisionSummary(Guid Id, string Student, string SourceGrade, string SourceSection, string? TargetGrade,
        string? TargetSection, string Outcome, string? CorrectionReason, DateTimeOffset? CorrectedAt, string? CorrectedBy);

    public sealed record BatchPage(Guid SchoolId, Guid Id, string Source, string Target, DateTimeOffset ExecutedAt,
        string Executor, bool CorrectionWindow, List<DecisionSummary> Decisions);
