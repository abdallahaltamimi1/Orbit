using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Security;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// Draft management: archive, restore and delete a teacher's own AI drafts. Every operation re-reads the draft through
/// <see cref="GetAsync"/> (owner, school, curriculum identity), and checks the row version the teacher saw. Content already shared with
/// students is a separate copy (a channel post, a lesson plan, an assignment), so archiving or deleting a draft never removes it.
/// </summary>
public sealed partial class TeacherStudioService
{
    /// <summary>Active (not archived) drafts per teacher. Archived drafts do not count; they have their own, larger limit.</summary>
    public const int MaxActiveDrafts = 100;
    public const int MaxArchivedDrafts = 300;

    private Task<int> ActiveCountAsync(Guid owner, CancellationToken ct) =>
        db.Set<TeacherAiDraft>().CountAsync(x => x.TeacherUserId == owner && x.ArchivedAt == null, ct);

    public Task<List<TeacherAiDraft>> ListArchivedAsync(AiPrincipal who, CancellationToken ct)
    {
        if (!Guid.TryParse(who.UserId, out var owner)) return Task.FromResult(new List<TeacherAiDraft>());
        Guid? schoolId = Guid.TryParse(who.SchoolId, out var school) ? school : null;
        return db.Set<TeacherAiDraft>().AsNoTracking().Where(x => x.TeacherUserId == owner && x.SchoolId == schoolId && x.ArchivedAt != null)
            .OrderByDescending(x => x.ArchivedAt).Take(MaxArchivedDrafts).ToListAsync(ct);
    }

    public async Task<TeacherStudioResult> ArchiveAsync(AiPrincipal who, Guid id, string version, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (Convert.ToHexString(page.Draft.Version) != version) return new("Busy");
        if (page.Draft.ArchivedAt is not null) return new("Archived", id);
        if (await db.Set<TeacherAiDraft>().CountAsync(x => x.TeacherUserId == page.Draft.TeacherUserId && x.ArchivedAt != null, ct) >= MaxArchivedDrafts)
            return new("ArchiveLimit");
        page.Draft.ArchivedAt = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return new("Busy"); }
        return new("ArchivedOk", id);
    }

    public async Task<TeacherStudioResult> RestoreAsync(AiPrincipal who, Guid id, string version, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (Convert.ToHexString(page.Draft.Version) != version) return new("Busy");
        if (page.Draft.ArchivedAt is null) return new("RestoredOk", id);
        // Restoring makes the draft active again, so it needs room under the active-draft limit.
        if (await ActiveCountAsync(page.Draft.TeacherUserId, ct) >= MaxActiveDrafts) return new("Limit");
        page.Draft.ArchivedAt = null;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return new("Busy"); }
        return new("RestoredOk", id);
    }

    /// <summary>
    /// Permanently removes the teacher's own draft. Only the private draft row goes: a lesson plan made from it (the draft points to the
    /// plan, not the other way round), lessons shared to class channels and assignments made from its worksheet all stay.
    /// </summary>
    public async Task<TeacherStudioResult> DeleteAsync(AiPrincipal who, Guid id, string version, CancellationToken ct)
    {
        if (who.Role != AiRole.Teacher || !Guid.TryParse(who.UserId, out var owner)) return new("NotFound");
        // Read directly (not through GetAsync): a draft whose curriculum or sources changed can no longer be opened, but its owner may still delete it.
        var draft = await db.Set<TeacherAiDraft>().SingleOrDefaultAsync(x => x.Id == id && x.TeacherUserId == owner, ct);
        if (draft is null || draft.SchoolId?.ToString() != who.SchoolId) return new("NotFound");
        if (Convert.ToHexString(draft.Version) != version) return new("Busy");
        db.Remove(draft);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return new("Busy"); }
        return new("DeletedOk");
    }
}
