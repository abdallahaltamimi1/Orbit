namespace Orbit.Web.Data;

public sealed class School
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string NormalizedName { get; set; } = "";
    public string Type { get; set; } = "";
    public string Location { get; set; } = "";
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string Contact { get; set; } = "";
    public string? Website { get; set; }
    public string? Description { get; set; }
    public string Status { get; set; } = "Pending";
    public string TimeZoneId { get; set; } = "Asia/Amman";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class SchoolLevel
{
    public Guid SchoolId { get; set; }
    public string LevelCode { get; set; } = "";
}

public sealed class SchoolMembership
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid UserId { get; set; }
    public string MembershipRole { get; set; } = "";
    public string Status { get; set; } = "Pending";
    public DateTime? JoinedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class SchoolRegistrationReview
{
    public Guid Id { get; set; }
    public Guid SchoolId { get; set; }
    public Guid RequestedById { get; set; }
    public string Status { get; set; } = "Pending";
    public string? Reason { get; set; }
    public Guid? DecidedById { get; set; }
    public DateTime? DecidedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}
