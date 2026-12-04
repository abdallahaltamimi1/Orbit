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
            SourceScope.School => s.OwnerSchoolId is not null && (p.SchoolId == s.OwnerSchoolId || p.Role == AiRole.PlatformAdmin) && p.Role != AiRole.Anonymous,
            SourceScope.TeacherPrivate => s.OwnerUserId is not null && p.UserId == s.OwnerUserId && p.Role is AiRole.Teacher or AiRole.SchoolAdmin,
            _ => false
        };
    }

    /// <summary>Roles allowed to ingest, retire or version a source of the given scope.</summary>
    public static bool CanManage(AiPrincipal p, KnowledgeSource s) => s.Scope switch
    {
        SourceScope.Curriculum or SourceScope.TeacherOnly => p.Role == AiRole.PlatformAdmin,
        SourceScope.School => p.Role == AiRole.PlatformAdmin || (p.Role == AiRole.SchoolAdmin && p.SchoolId == s.OwnerSchoolId),
        SourceScope.TeacherPrivate => p.Role == AiRole.Teacher && p.UserId == s.OwnerUserId,
        _ => false
    };
}
