using Orbit.Ai.Knowledge;

namespace Orbit.Ai.Security;

/// <summary>Central, side-effect-free permission rules. Every store and service uses this single definition.</summary>
public static class AccessPolicy
{
    /// <param name="requireAuthorized">When true (production default) unverified sources are never readable.</param>
    public static bool CanRead(AiPrincipal p, KnowledgeSource s, bool requireAuthorized = true)
    {
        if (p.Role == AiRole.Anonymous) return false;
        if (requireAuthorized && s.Authorization != AuthorizationStatus.Authorized) return false;
        return s.Scope switch
        {
            SourceScope.Curriculum => true,
            SourceScope.TeacherOnly => p.Role is AiRole.Teacher or AiRole.SchoolAdmin or AiRole.PlatformAdmin,
            SourceScope.School => CanReadSchoolSource(p, s),
            SourceScope.TeacherPrivate => s.OwnerUserId is not null && p.UserId == s.OwnerUserId && p.Role is AiRole.Teacher or AiRole.SchoolAdmin,
            _ => false
        };
    }

    /// <summary>
    /// School sources never cross a school boundary: the caller must belong to the owning school (platform admins excepted).
    /// Inside the school the source kind decides: staff documents (policies, instructions) are hidden from students, and a
    /// source without a kind is treated as a staff document because an unknown audience must never widen access.
    /// </summary>
    private static bool CanReadSchoolSource(AiPrincipal p, KnowledgeSource s)
    {
        if (s.OwnerSchoolId is null) return false;
        if (p.Role == AiRole.PlatformAdmin) return true;
        if (p.SchoolId != s.OwnerSchoolId) return false;
        return p.Role != AiRole.Student || IsStudentVisible(s.SchoolKind);
    }

    /// <summary>True for the kinds meant for learners. Anything else (including "no kind") is staff-only.</summary>
    public static bool IsStudentVisible(SchoolSourceKind? kind) =>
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
