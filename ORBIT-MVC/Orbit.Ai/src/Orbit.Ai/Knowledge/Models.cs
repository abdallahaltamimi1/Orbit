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
    /// <summary>Only for School-scope sources. A School source WITHOUT a kind is treated as staff-only (fail closed).</summary>
    public SchoolSourceKind? SchoolKind { get; set; }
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
    public float[]? Embedding { get; set; }
}

/// <summary>A chunk together with the metadata needed to cite it and to enforce permissions.</summary>
public sealed record RetrievedChunk(Chunk Chunk, KnowledgeSource Source, double Score, double LexicalScore, double VectorScore);
