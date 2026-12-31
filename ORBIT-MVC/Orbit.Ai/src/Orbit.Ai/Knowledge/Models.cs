using Orbit.Ai.Security;

namespace Orbit.Ai.Knowledge;

public enum AuthorizationStatus
{
    /// <summary>Not yet confirmed by ORBIT's content owner. Allowed only in harness/pilot stores, never served to users.</summary>
    Unverified = 0,
    /// <summary>Publisher or ministry permission recorded in <see cref="KnowledgeSource.LicenseNote"/>.</summary>
    Authorized = 1
}

/// <summary>
/// What a school-owned source is for (Phase 5.2.4). The kind decides WHO inside the school may read it:
/// policies and instructions are staff documents, while curriculum resources and educational materials are for learning,
/// so students of the same school may read them too. Only School-scope sources carry a kind.
/// </summary>
public enum SchoolSourceKind
{
    /// <summary>Rules and policies of the school (behaviour, attendance...). Staff only.</summary>
    Policy = 0,
    /// <summary>Internal instructions and procedures for the school's staff. Staff only.</summary>
    Instruction = 1,
    /// <summary>A school's own copy of curriculum material (a book chapter, a scheme of work). Students may read it.</summary>
    CurriculumResource = 2,
    /// <summary>Other learning material the school wants its students to use. Students may read it.</summary>
    EducationalMaterial = 3
}

/// <summary>
/// WHO inside the owning school may use a school source (Phase: audience-based knowledge access). This is a different idea from
/// <see cref="SchoolSourceKind"/>: the kind says WHAT the document is, the audience says WHO may use it. The school manager chooses
/// the audience source by source; the kind only suggests a default. "None" is never valid for a school source and reads nothing.
/// </summary>
[Flags]
public enum SourceAudience
{
    None = 0,
    /// <summary>The school's managers (the school administrators).</summary>
    Management = 1,
    /// <summary>The school's active teachers.</summary>
    Teachers = 2,
    /// <summary>The school's enrolled students.</summary>
    Students = 4
}

public static class SourceAudienceDefaults
{
    public const SourceAudience All = SourceAudience.Management | SourceAudience.Teachers | SourceAudience.Students;

    /// <summary>The conservative starting choice for a new source. The manager may change it. Policies and instructions stay away from students.</summary>
    public static SourceAudience For(SchoolSourceKind? kind) => kind switch
    {
        SchoolSourceKind.CurriculumResource or SchoolSourceKind.EducationalMaterial => All,
        _ => SourceAudience.Management | SourceAudience.Teachers
    };

    /// <summary>
    /// Turns the names sent by a form ("Management", "Teachers", "Students") into an audience. Only the exact names are accepted
    /// (Enum.TryParse would also accept numbers such as "7"); an unknown name, or no name at all, gives false.
    /// </summary>
    public static bool TryParse(IEnumerable<string>? names, out SourceAudience audience)
    {
        audience = SourceAudience.None;
        foreach (var name in names ?? [])
        {
            if (name == nameof(SourceAudience.Management)) audience |= SourceAudience.Management;
            else if (name == nameof(SourceAudience.Teachers)) audience |= SourceAudience.Teachers;
            else if (name == nameof(SourceAudience.Students)) audience |= SourceAudience.Students;
            else { audience = SourceAudience.None; return false; }
        }
        return IsValid(audience);
    }

    /// <summary>True when the value uses only the three known audiences and at least one of them.</summary>
    public static bool IsValid(SourceAudience audience) => audience != SourceAudience.None && (audience & ~All) == 0;
}

/// <summary>A logical document (for example one textbook). Versions of its content are tracked separately.</summary>
public sealed class KnowledgeSource
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public string Subject { get; set; } = "";
    public string GradeLevel { get; set; } = "";
    /// <summary>Primary content language, "ar" or "en".</summary>
    public string Language { get; set; } = "ar";
    public string? Publisher { get; set; }
    public string? Edition { get; set; }
    /// <summary>Stable id of the curriculum edition. Null for legacy sources without a curriculum assignment.</summary>
    public string? CurriculumEditionId { get; set; }
    public SourceScope Scope { get; set; } = SourceScope.Curriculum;
    public string? OwnerSchoolId { get; set; }
    public string? OwnerUserId { get; set; }
    /// <summary>Only for School-scope sources: what the document IS (classification). It does not decide who may read it.</summary>
    public SchoolSourceKind? SchoolKind { get; set; }
    /// <summary>Only for School-scope sources: who in the owning school may use it. Left at "None" it reads nothing (fail closed).</summary>
    public SourceAudience Audience { get; set; } = SourceAudience.None;
    /// <summary>Only for a school's own learning material: the subject, grade, year and classes it is for. Null for every other source.</summary>
    public MaterialPlace? Place { get; set; }
    public AuthorizationStatus Authorization { get; set; } = AuthorizationStatus.Unverified;
    public string? LicenseNote { get; set; }
}

public sealed class SourceVersion
{
    public int Number { get; set; }
    public string ContentHash { get; set; } = "";
    public DateTimeOffset IngestedAt { get; set; } = DateTimeOffset.UtcNow;
    public bool IsActive { get; set; }
    public int PageCount { get; set; }
    public string? EmbeddingModel { get; set; }
    public string? Notes { get; set; }
}

public sealed class Chunk
{
    public string Id { get; set; } = "";
    public string SourceId { get; set; } = "";
    public int Version { get; set; }
    public int Ordinal { get; set; }
    public int PageStart { get; set; }
    public int PageEnd { get; set; }
    public string? Heading { get; set; }
    public string Text { get; set; } = "";
    /// <summary>JSON references to source page regions; null for chunks created before provenance was added.</summary>
    public string? RegionMetadata { get; set; }
    public float[]? Embedding { get; set; }
}

/// <summary>A chunk together with the metadata needed to cite it and to enforce permissions.</summary>
public sealed record RetrievedChunk(Chunk Chunk, KnowledgeSource Source, double Score, double LexicalScore, double VectorScore);
