using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class SchoolAccess(OrbitIdentityContext db)
{
    public Task<bool> IsManagerAsync(Guid schoolId, Guid userId, CancellationToken cancellationToken) =>
        ManagedSchools(userId).ContainsAsync(schoolId, cancellationToken);

    public IQueryable<Guid> ManagedSchools(Guid userId) =>
        from membership in db.Set<SchoolMembership>().AsNoTracking()
        join school in db.Set<School>().AsNoTracking() on membership.SchoolId equals school.Id
        where school.Status == "Approved" && membership.UserId == userId &&
            membership.MembershipRole == "Manager" && membership.Status == "Active" && membership.EndedAt == null
        select school.Id;

    public IQueryable<Guid> Managers(Guid schoolId) => db.Database.SqlQuery<Guid>($"""
        SELECT membership.UserId AS [Value]
        FROM dbo.SchoolMemberships membership
        JOIN dbo.Schools school ON school.Id=membership.SchoolId AND school.Status='Approved'
        WHERE membership.SchoolId={schoolId} AND membership.MembershipRole='Manager'
            AND membership.Status='Active' AND membership.EndedAt IS NULL
        """);
}
