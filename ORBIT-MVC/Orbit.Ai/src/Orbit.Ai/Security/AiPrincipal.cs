namespace Orbit.Ai.Security;

public enum AiRole { Anonymous = 0, Student = 1, Teacher = 2, SchoolAdmin = 3, PlatformAdmin = 4 }

/// <summary>
/// Everything the AI layer needs to know about the caller. The host application builds it from the authenticated
/// identity; the AI layer never reads cookies, claims or databases itself.
/// </summary>
public sealed record AiPrincipal(
    string UserId,
    AiRole Role,
    string? SchoolId = null,
    IReadOnlyCollection<string>? GradeLevels = null)
{
    public static readonly AiPrincipal Anonymous = new("anonymous", AiRole.Anonymous);
}

/// <summary>
/// One class a person belongs to right now: a student's enrolment, or a teacher's active teaching assignment. The host reads it from its own records.
/// </summary>
/// <param name="SubjectId">The subject a teacher teaches in this class. Null for a student, who studies every subject of the class.</param>
public sealed record ClassMembership(string AcademicYearId, string GradeId, string SectionId, string? SubjectId = null);

/// <summary>
/// For whom a school's own learning material is: one subject and grade in one academic year, and only these classes when any are named.
/// A source with a place is a "school learning material"; every other school document has none.
/// </summary>
public sealed record MaterialPlace(string SubjectId, string GradeId, string AcademicYearId, IReadOnlyCollection<string> SectionIds);

/// <summary>Who may retrieve a source. Enforced inside the retrieval filter, never by the prompt.</summary>
public enum SourceScope
{
    /// <summary>Authorised national curriculum material, readable by every authenticated role.</summary>
    Curriculum = 0,
    /// <summary>Material owned by one school; readable only by that school's members.</summary>
    School = 1,
    /// <summary>A teacher's private upload; readable only by that teacher (and optionally shared to a school later).</summary>
    TeacherPrivate = 2,
    /// <summary>Teacher-only curriculum material (teacher guides, answer keys). Hidden from students.</summary>
    TeacherOnly = 3
}

/// <summary>The filter that retrieval applies *before* ranking so unauthorised text can never reach a prompt.</summary>
public sealed record RetrievalFilter(
    AiPrincipal Principal,
    string? Subject = null,
    string? GradeLevel = null,
    IReadOnlyCollection<string>? SourceIds = null,
    string? CurriculumEditionId = null,
    bool GlobalOnly = false);
