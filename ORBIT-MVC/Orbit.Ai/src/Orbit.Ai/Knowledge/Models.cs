using Orbit.Ai.Security;

namespace Orbit.Ai.Knowledge;

public enum AuthorizationStatus
{
    /// <summary>Not yet confirmed by ORBIT's content owner. Allowed only in harness/pilot stores, never served to users.</summary>
    Unverified = 0,
    /// <summary>Publisher or ministry permission recorded in <see cref="KnowledgeSource.LicenseNote"/>.</summary>
    Authorized = 1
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
