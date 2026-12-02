using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class SchoolAccess(OrbitIdentityContext db)
{
    public Task<bool> IsManagerAsync(Guid schoolId, Guid userId, CancellationToken cancellationToken) =>
        ManagedSchools(userId).ContainsAsync(schoolId, cancellationToken);

    public IQueryable<Guid> ManagedSchools(Guid userId) =>
        db.Database.SqlQuery<Guid>($"""
            SELECT school.Id AS [Value]
            FROM dbo.SchoolMemberships AS membership
            INNER JOIN dbo.Schools AS school ON school.Id = membership.SchoolId
            WHERE school.Status = 'Approved'
              AND membership.UserId = {userId} AND membership.MembershipRole = 'Manager'
              AND membership.Status = 'Active' AND membership.EndedAt IS NULL
            """);
    public IQueryable<Guid> Managers(Guid schoolId) => db.Database.SqlQuery<Guid>($"""
        SELECT membership.UserId AS [Value]
        FROM dbo.SchoolMemberships membership
        JOIN dbo.Schools school ON school.Id=membership.SchoolId AND school.Status='Approved'
        WHERE membership.SchoolId={schoolId} AND membership.MembershipRole='Manager'
            AND membership.Status='Active' AND membership.EndedAt IS NULL
        """);
}
