using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using SchoolCard = Orbit.Web.Controllers.SchoolChannelsController.ChannelCard;
using SchoolScope = Orbit.Web.Controllers.SchoolChannelsController.ChannelScope;
using IndependentCard = Orbit.Web.Controllers.ChannelWorkspaceController.ChannelCard;

namespace Orbit.Web.Controllers;

/// <summary>
/// The teacher's "Educational Channels" page: school channels, independent channels and joined channels on one page.
/// It only reads, with the same rules the existing pages use (SchoolChannelAccess for school channels, ownership and active
/// membership for independent ones, SubscriptionEntitlements for what the plan allows). Every change still goes to the
/// existing endpoints (/school-channels/create, /channel-workspace/independent, /channel-workspace/{id}/code), which keep
/// their own checks. Nothing about ownership, membership or codes changes here.
/// </summary>
[Authorize(Roles = "Teacher")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("teacher/channels")]
public sealed class EducationalChannelsController(OrbitIdentityContext db, UserManager<OrbitUser> users,
    SchoolChannelAccess access, SubscriptionEntitlements entitlements) : Controller
{
    public const int PageSize = 12;

    [HttpGet("")]
    public async Task<IActionResult> Index(string? tab, Guid? schoolId, Guid? yearId, string? visibility, string? search,
        int page = 1, CancellationToken ct = default)
    {
        if (await users.GetUserAsync(User) is not { AccountStatus: "Active", MustChangePassword: false } actor) return Forbid();
        if (!ModelState.IsValid || search?.Length > 160) return BadRequest();
        search = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        visibility = visibility is "public" or "private" ? visibility : null;

        // ---------- School channels (same rule and projection as /school-channels) ----------
        var schoolQuery = SchoolChannelsController.TeacherCards(db, access, actor.Id);
        var scopes = await schoolQuery.Select(row => new SchoolScope { SchoolId = row.SchoolId, YearId = row.YearId, School = row.School, Year = row.Year })
            .Distinct().OrderBy(row => row.School).ThenBy(row => row.Year).ToListAsync(ct);
        var schoolTotal = await schoolQuery.CountAsync(ct);
        var assignments = await access.Assignments(actor.Id, ct);

        // ---------- Independent channels: owned, and joined through an active membership (same rules as /channel-workspace) ----------
        var ready = await db.Database.SqlQueryRaw<int>(
            "SELECT CASE WHEN OBJECT_ID(N'dbo.ChannelPosts', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.ChannelPostFiles', N'U') IS NOT NULL THEN 1 ELSE 0 END AS [Value]")
            .SingleAsync(ct) == 1;
        IReadOnlyList<IndependentCard> owned = [], joined = [];
        if (ready)
        {
            var ownedRows = await db.Set<EducationalChannel>().AsNoTracking()
                .Where(x => x.Kind == "Independent" && x.Status == "Active" && x.OwnerUserId == actor.Id)
                .OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
            var joinedRows = await db.Set<EducationalChannel>().AsNoTracking()
                .Where(x => x.Kind == "Independent" && x.Status == "Active" && x.OwnerUserId != actor.Id &&
                    db.Set<ChannelMembership>().Any(m => m.ChannelId == x.Id && m.UserId == actor.Id && m.Status == "Active" && m.LeftAt == null))
                .OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
            owned = await ChannelWorkspaceController.BuildChannelCards(db, ownedRows, actor.Id, ct);
            joined = await ChannelWorkspaceController.BuildChannelCards(db, joinedRows, actor.Id, ct);
        }

        // ---------- Which tabs and actions this teacher has (existing permissions only) ----------
        // School tab: the teacher teaches in a school (has assignments) or owns school channels.
        var showSchool = schoolTotal > 0 || assignments.Count > 0;
        // Joining by code is a student action today (POST /channel-workspace/{id}/join); a teacher account sees joined
        // channels only if it has active memberships, and never gets a join action it could not complete.
        var canJoin = ready && User.IsInRole("Student");
        var showJoined = ready && (joined.Count > 0 || canJoin);
        var showIndependent = ready;
        var active = tab switch
        {
            "school" when showSchool => "school",
            "independent" when showIndependent => "independent",
            "joined" when showJoined => "joined",
            _ => showSchool ? "school" : showIndependent ? "independent" : "school"
        };

        var personal = await entitlements.PersonalTeacher(actor.Id, DateTimeOffset.UtcNow, ct);
        var canCreateIndependent = ready && personal?.Allows(SubscriptionFeature.Publishing) == true;
        var canCreatePrivate = canCreateIndependent && await entitlements.CanCreatePrivateChannel(actor.Id, ct);
        var subjects = active == "independent" && canCreateIndependent
            ? await db.Set<SubjectCatalogEntry>().AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.NameEn).ToListAsync(ct)
            : [];

        // ---------- Filters and paging for the active tab only ----------
        List<SchoolCard> schoolPage = [];
        IReadOnlyList<IndependentCard> independentPage = [];
        int matches;
        if (active == "school")
        {
            var filtered = schoolQuery;
            if (schoolId.HasValue) filtered = filtered.Where(row => row.SchoolId == schoolId);
            if (yearId.HasValue) filtered = filtered.Where(row => row.YearId == yearId);
            if (search is not null) filtered = filtered.Where(row => row.Name.Contains(search) || row.Subject.Contains(search));
            matches = await filtered.CountAsync(ct);
            page = Math.Clamp(page, 1, Math.Max(1, (matches + PageSize - 1) / PageSize));
            schoolPage = await filtered.OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id)
                .Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(ct);
        }
        else
        {
            IEnumerable<IndependentCard> list = active == "independent" ? owned : joined;
            if (active == "independent" && visibility is not null) list = list.Where(card => card.IsPrivate == (visibility == "private"));
            if (search is not null) list = list.Where(card => card.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                (card.SubjectName?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false));
            var all = list.ToList();
            matches = all.Count;
            page = Math.Clamp(page, 1, Math.Max(1, (matches + PageSize - 1) / PageSize));
            independentPage = all.Skip((page - 1) * PageSize).Take(PageSize).ToList();
        }

        return View(new EducationalChannelsPage(active, showSchool, showIndependent, showJoined,
            schoolTotal, owned.Count, joined.Count, owned.Count(card => !card.IsPrivate), owned.Count(card => card.IsPrivate),
            schoolPage, scopes, assignments, independentPage, matches, page, Math.Max(1, (matches + PageSize - 1) / PageSize),
            schoolId, yearId, visibility, search, canCreateIndependent, canCreatePrivate, personal?.Plan.Name,
            personal?.Plan.Limits.Classes, subjects, canJoin, Request.Query["create"] == "true", await ClassroomAvailability.IsReadyAsync(db, ct)));
    }

    public sealed record EducationalChannelsPage(string Tab, bool ShowSchool, bool ShowIndependent, bool ShowJoined,
        int SchoolCount, int IndependentCount, int JoinedCount, int PublicCount, int PrivateCount,
        List<SchoolCard> SchoolChannels, List<SchoolScope> Scopes, List<SchoolChannelAccess.ChannelAssignment> Assignments,
        IReadOnlyList<IndependentCard> IndependentChannels, int Matches, int Page, int PageCount,
        Guid? SchoolId, Guid? YearId, string? Visibility, string? Search,
        bool CanCreateIndependent, bool CanCreatePrivate, string? PlanName, int? PrivateLimit,
        IReadOnlyList<SubjectCatalogEntry> Subjects, bool CanJoin, bool OpenCreate, bool HasVideos)
    {
        public bool Filtered => YearId.HasValue || SchoolId.HasValue || Visibility is not null || Search is not null;
        public bool CanCreateSchool => Assignments.Count > 0;
        public int TabCount => Tab switch { "school" => SchoolCount, "independent" => IndependentCount, _ => JoinedCount };
    }
}
