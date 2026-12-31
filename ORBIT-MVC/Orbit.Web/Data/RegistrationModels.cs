namespace Orbit.Web.Data;

public sealed class SubjectCatalogEntry
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public string NormalizedCode { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string? NameAr { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class UserProfile
{
    public Guid UserId { get; set; }
    public string? Address { get; set; }
    public string? Contact { get; set; }
    public string? Location { get; set; }
    /// <summary>The person's own professional title ("Mathematics teacher", "Principal"), shown with their name. Optional.</summary>
    public string? ProfessionalTitle { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class StudentRecord
{
    public Guid Id { get; set; }
    public Guid? UserId { get; set; }
    public string FullName { get; set; } = "";
    public string? EducationLevel { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class TeacherRecord
{
    public Guid Id { get; set; }
    public Guid? UserId { get; set; }
    public string FullName { get; set; } = "";
    public Guid? PrimarySubjectId { get; set; }
    public string? Qualification { get; set; }
    public byte? ExperienceYears { get; set; }
    public string? Bio { get; set; }
    public string? Positions { get; set; }
    public string? Education { get; set; }
    public string? Certifications { get; set; }
    public string? Skills { get; set; }
    public bool Available { get; set; }
    public bool ShareWithSchools { get; set; }
    public bool ShareCV { get; set; }
    public bool NotifyInterest { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}
