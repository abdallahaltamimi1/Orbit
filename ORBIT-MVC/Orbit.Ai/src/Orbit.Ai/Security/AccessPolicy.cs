using Orbit.Ai.Knowledge;

namespace Orbit.Ai.Security;

/// <summary>Central, side-effect-free permission rules. Every store and service uses this single definition.</summary>
public static class AccessPolicy
{
    /// <param name="requireAuthorized">When true (production default) unverified sources are never readable.</param>
    /// <param name="classes">The classes the caller belongs to now. Needed only for a school's learning material: without them it stays closed to students and teachers.</param>
    public static bool CanRead(AiPrincipal p, KnowledgeSource s, bool requireAuthorized = true, IReadOnlyCollection<ClassMembership>? classes = null)
    {
        if (p.Role == AiRole.Anonymous) return false;
        if (requireAuthorized && s.Authorization != AuthorizationStatus.Authorized) return false;
        return s.Scope switch
        {
            SourceScope.Curriculum => true,
            SourceScope.TeacherOnly => p.Role is AiRole.Teacher or AiRole.SchoolAdmin or AiRole.PlatformAdmin,
            SourceScope.School => CanReadSchoolSource(p, s, classes),
            SourceScope.TeacherPrivate => s.OwnerUserId is not null && p.UserId == s.OwnerUserId && p.Role is AiRole.Teacher or AiRole.SchoolAdmin,
            _ => false
        };
    }

    /// <summary>
    /// School sources never cross a school boundary: the caller must belong to the owning school (platform admins excepted).
    /// Inside the school the source's own audience decides (School management / Teachers / Students, chosen by the school
    /// manager). A source with no audience reads nothing, because an unknown audience must never widen access.
    /// </summary>
    private static bool CanReadSchoolSource(AiPrincipal p, KnowledgeSource s, IReadOnlyCollection<ClassMembership>? classes)
    {
        if (s.OwnerSchoolId is null) return false;
        // Learning material is for the people of the school only, so the exception for platform admins does not cover it.
        if (p.Role == AiRole.PlatformAdmin) return s.Place is null;
        if (p.SchoolId != s.OwnerSchoolId) return false;
        return IsInAudience(p.Role, s.Audience) && (s.Place is null || IsInClass(p.Role, s.Place, classes));
    }

    /// <summary>
    /// Whether one of the caller's classes is a class the material is for. A manager looks after every class of the school. A teacher must also teach the
    /// material's subject there. Without a matching class the answer is no.
    /// </summary>
    public static bool IsInClass(AiRole role, MaterialPlace place, IReadOnlyCollection<ClassMembership>? classes) =>
        role == AiRole.SchoolAdmin || (role is AiRole.Student or AiRole.Teacher && (classes ?? []).Any(x =>
            x.AcademicYearId == place.AcademicYearId && x.GradeId == place.GradeId &&
            (place.SectionIds.Count == 0 || place.SectionIds.Contains(x.SectionId)) &&
            (role == AiRole.Student || x.SubjectId == place.SubjectId)));

    /// <summary>Which of the three audiences a role belongs to. Any other role (anonymous, platform admin) belongs to none of them.</summary>
    public static bool IsInAudience(AiRole role, SourceAudience audience) => role switch
    {
        AiRole.SchoolAdmin => audience.HasFlag(SourceAudience.Management),
        AiRole.Teacher => audience.HasFlag(SourceAudience.Teachers),
        AiRole.Student => audience.HasFlag(SourceAudience.Students),
        _ => false
    };

    /// <summary>
    /// Learning material belongs somewhere in the curriculum; school rules and instructions belong nowhere in it. This is a
    /// property of the CLASSIFICATION only and has nothing to do with who may read the source.
    /// </summary>
    public static bool BelongsToCurriculum(SchoolSourceKind? kind) =>
        kind is SchoolSourceKind.CurriculumResource or SchoolSourceKind.EducationalMaterial;

    /// <summary>Roles allowed to ingest, retire or version a source of the given scope.</summary>
    public static bool CanManage(AiPrincipal p, KnowledgeSource s) => s.Scope switch
    {
        SourceScope.Curriculum or SourceScope.TeacherOnly => p.Role == AiRole.PlatformAdmin,
        SourceScope.School => p.Role == AiRole.PlatformAdmin || (p.Role == AiRole.SchoolAdmin && p.SchoolId == s.OwnerSchoolId),
        SourceScope.TeacherPrivate => p.Role == AiRole.Teacher && p.UserId == s.OwnerUserId,
        _ => false
    };
}
