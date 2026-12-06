namespace Orbit.Web.Data;

public sealed class SchoolSubject
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid? CatalogSubjectId { get; set; }
    public string Name { get; set; } = "";
    public string? NameAr { get; set; }
    public string? NameEn { get; set; }
    public string? Description { get; set; }
    public string NormalizedName { get; set; } = "";
    public string Status { get; set; } = "Active";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class SchoolTeacher
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid TeacherId { get; set; }
    public string Status { get; set; } = "Active";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class TeachingAssignment
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid SectionId { get; set; }
    public Guid SubjectId { get; set; }
    public Guid SchoolTeacherId { get; set; }
    public string Status { get; set; } = "Active";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class TeachingAssignmentHistory
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid AssignmentId { get; set; }
    public Guid? ReplacesAssignmentId { get; set; }
    public string Action { get; set; } = "";
    public string? Reason { get; set; }
    public Guid ActorId { get; set; }
    public DateTime CreatedAt { get; set; }
}
