namespace Orbit.Web.Data;

public sealed class SchoolStudent
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid StudentId { get; set; }
    public string StudentCode { get; set; } = "";
    public string NormalizedCode { get; set; } = "";
    public string Status { get; set; } = "Enrolled";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class StudentEnrollment
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid SchoolStudentId { get; set; }
    public Guid StudentId { get; set; }
    public string Status { get; set; } = "Enrolled";
    public DateTime EnrolledAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class EnrollmentPlacement
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid EnrollmentId { get; set; }
    public Guid SectionId { get; set; }
    public DateTime EffectiveFrom { get; set; }
    public DateTime? EffectiveTo { get; set; }
    public Guid? PreviousPlacementId { get; set; }
    public string GradeNameSnapshot { get; set; } = "";
    public string SectionNameSnapshot { get; set; } = "";
    public string? Reason { get; set; }
    public Guid ActorId { get; set; }
    public DateTime CreatedAt { get; set; }
}
