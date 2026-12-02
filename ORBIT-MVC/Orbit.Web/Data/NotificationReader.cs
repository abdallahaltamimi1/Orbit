using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class NotificationReader(OrbitIdentityContext db, SchoolAccess schools)
{
    public IQueryable<OrbitNotification> Owned(Guid recipient, bool manager)
    {
        var managed = schools.ManagedSchools(recipient);
        return db.Set<OrbitNotification>().AsNoTracking().Where(row => row.RecipientId == recipient &&
            (!manager || row.SchoolId == null || managed.Contains(row.SchoolId.Value)));
    }
}

