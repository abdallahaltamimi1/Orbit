using Microsoft.EntityFrameworkCore;
using Orbit.Web.Models;

namespace Orbit.Web.Data;

public sealed class NotificationReader(OrbitIdentityContext db, SchoolAccess schools)
{
    public IQueryable<OrbitNotification> Owned(Guid recipient, bool manager)
    {
        var managed = schools.ManagedSchools(recipient);
        return db.Set<OrbitNotification>().AsNoTracking().Where(row => row.RecipientId == recipient &&
            (!manager || row.SchoolId == null || managed.Contains(row.SchoolId.Value)));
    }

    /// <summary>The count and the newest rows for the bell, from the same rows as the notifications page.</summary>
    public async Task<NotificationMenu> MenuAsync(Guid recipient, bool manager, CancellationToken ct)
    {
        const int size = 8;
        var newest = Owned(recipient, manager).OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id);
        var unread = await newest.CountAsync(row => row.ReadAt == null, ct);
        var recent = await newest.Take(size).ToListAsync(ct);
        var recentUnread = recent.Where(row => row.ReadAt is null).ToList();
        // Older unread rows can sit behind newer read ones. Only then a second query is needed.
        if (recentUnread.Count < Math.Min(unread, size))
            recentUnread = await newest.Where(row => row.ReadAt == null).Take(size).ToListAsync(ct);
        return new(unread, recent, recentUnread);
    }
}

