using System.ComponentModel.DataAnnotations;
using Orbit.Web.Data;
using Orbit.Web.Controllers;

namespace 
Orbit.Web.Areas.School.Models.AcademicYears
;

    public sealed record RosterRow(Guid Id, byte[] Version, string FullName, string StudentCode, string Status,
        string? GradeNameSnapshot, string? SectionNameSnapshot);

    public sealed record RosterStudent(Guid Id, string FullName, string StudentCode);

    public sealed record PlacementTarget(Guid Id, Guid GradeId, string GradeName, string SectionName);

    public sealed record PlacementHistory(Guid EnrollmentId, string GradeNameSnapshot, string SectionNameSnapshot,
        DateTime EffectiveFrom, DateTime? EffectiveTo, string? Reason);

    public sealed record RosterSectionFilter(Guid Id, string Name);

    public sealed record RosterPage(string YearName, IReadOnlyList<RosterRow> Rows, IReadOnlyList<RosterStudent> Students,
        IReadOnlyList<PlacementTarget> Destinations, ILookup<Guid, PlacementHistory> History,
        IReadOnlyList<RosterSectionFilter> FilterSections, string? Search, string? Status, Guid? SectionId, int Page, bool HasNext);

    public sealed class EnrollmentInput
    {
        public Guid? SchoolStudentId { get; set; }
        public Guid? EnrollmentId { get; set; }
        public Guid GradeId { get; set; }
        public Guid SectionId { get; set; }
        public string? Version { get; set; }
        [StringLength(500)] public string? Reason { get; set; }
        public bool Confirmed { get; set; }
    }

    public sealed record YearRow(Guid Id, string Name, string NormalizedName, DateOnly StartDate, DateOnly EndDate, string Status, byte[] Version);

    public sealed class YearInput
    {
        public Guid? Id { get; set; }
        [Required, StringLength(100)] public string? Name { get; set; }
        [Required] public DateOnly? StartDate { get; set; }
        [Required] public DateOnly? EndDate { get; set; }
        public string? Version { get; set; }
        public bool Confirmed { get; set; }
    }

    public sealed record GradeStatus(Guid Id, string Status);


    public sealed class IssueStudentInput
    {
        [Required, StringLength(160)] public string Name { get; set; } = "";
        [Required, EmailAddress, StringLength(256)] public string Email { get; set; } = "";
        public Guid GradeId { get; set; }
        public Guid SectionId { get; set; }
        public bool Confirmed { get; set; }
    }

    public sealed record IssuedStudent(string Email, string Password, Guid SchoolId, Guid YearId, bool IsTeacher = false);

    public sealed record StudentYear(string Name, string Status, DateTime EnrolledAt);

    public sealed record StudentDetailsPage(string FullName, string StudentCode, IReadOnlyList<StudentYear> Years, Guid SchoolId, Guid YearId,
        Guid EnrollmentId = default, bool CanReissue = false);

    public sealed class IssueTeacherInput
    {
        [Required, StringLength(160)] public string Name { get; set; } = "";
        [Required, EmailAddress, StringLength(256)] public string Email { get; set; } = "";
        public bool Confirmed { get; set; }
    }

    public sealed record NamedOption(Guid Id, string Name);

    public sealed record SubjectRow(Guid Id, string Name, string Status, byte[] Version,
        Guid? CatalogSubjectId, string? NameAr, string? NameEn, string? Description);

    public sealed record CatalogSubjectRow(Guid Id, string NameAr, string NameEn, bool Adopted);

    public sealed record SubjectPage(IReadOnlyList<SubjectRow> Adopted, IReadOnlyList<CatalogSubjectRow> Catalog,
        bool CustomFieldsAvailable);

    public sealed class CustomSubjectInput
    {
        [Required, StringLength(160)] public string Name { get; set; } = "";
        [StringLength(160)] public string? TranslatedName { get; set; }
        [StringLength(250)] public string? Description { get; set; }
    }

    public sealed record TeacherRow(Guid Id, string Name, string Status, byte[] Version, bool PendingFirstLogin);

    public sealed record TeacherList(YearRow Year, IReadOnlyList<TeacherRow> Teachers, string? Search);

    public sealed record AssignmentRow(Guid Id, string Status, byte[] Version, Guid GradeId, Guid SectionId, Guid SubjectId,
        string SectionName, string GradeName, string SubjectName);

    public sealed record TeacherDetail(YearRow Year, TeacherRow Teacher, IReadOnlyList<AssignmentRow> Assignments,
        IReadOnlyList<NamedOption> Subjects, IReadOnlyList<PlacementTarget> Sections);

    public sealed class AssignmentInput
    {
        public Guid? AssignmentId { get; set; }
        public Guid GradeId { get; set; }
        public Guid SectionId { get; set; }
        public Guid SubjectId { get; set; }
        public string? Version { get; set; }
        [StringLength(500)] public string? Reason { get; set; }
        public bool Retire { get; set; }
        public bool Confirmed { get; set; }
    }

    public sealed record TimetableSection(Guid Id, string GradeName, string Name, bool Writable);

    public sealed record TimetableAssignment(Guid Id, Guid SubjectId, Guid SchoolTeacherId, string SubjectName, string TeacherName);

    public sealed record TimetablePage(List<YearRow> Years, YearRow Year, List<TimetableSection> Sections,
        TimetableSection? Selected, TimetableRevision? Draft, TimetableRevision? Published,
        List<TimetableCell> DraftCells, List<TimetableCell> PublishedCells, List<TimetableAssignment> Assignments,
        List<TimetableRevision> Sources);

    public sealed class TimetableInput
    {
        public string? Operation { get; set; }
        public Guid? DraftId { get; set; }
        public Guid? PublicationId { get; set; }
        public Guid? SourceId { get; set; }
        public bool Confirmed { get; set; }
        public Guid?[] Slots { get; set; } = [];
    }
