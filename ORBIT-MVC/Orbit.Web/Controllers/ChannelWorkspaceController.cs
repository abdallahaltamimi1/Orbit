using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Web.Data;
using Orbit.Web.Models;

namespace Orbit.Web.Controllers;

[Authorize(Roles = "Teacher,Student,School")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("channel-workspace")]
public sealed partial class ChannelWorkspaceController(OrbitIdentityContext db, UserManager<OrbitUser> users,
    SchoolChannelAccess schoolChannels, SchoolAccess schools, IOptions<SubmissionUploadLimits> uploadOptions,
    SubscriptionEntitlements entitlements, PublicationClock publicationClock, NotificationWriter notifications,
    ChannelVideos channelVideos, VideoFiles films, IOptions<VideoUploadLimits> videoLimits) : Controller
{
    private async Task<OrbitUser?> Actor() =>
        (await users.GetUserAsync(User)) is { AccountStatus: "Active", MustChangePassword: false } user ? user : null;

    private async Task<bool> Ready(CancellationToken ct) => await db.Database.SqlQueryRaw<int>(
        "SELECT CASE WHEN OBJECT_ID(N'dbo.ChannelPosts', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.ChannelPostFiles', N'U') IS NOT NULL THEN 1 ELSE 0 END AS [Value]")
        .SingleAsync(ct) == 1;

    private async Task<ChannelGrant?> Grant(Guid channelId, OrbitUser actor, CancellationToken ct)
    {
        var channel = await db.Set<EducationalChannel>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == channelId, ct);
        if (channel is null) return null;
        if (channel.Kind == "School")
        {
            if (channel.SchoolId is not Guid schoolId || channel.AcademicYearId is not Guid yearId ||
                !await db.Set<School>().AnyAsync(x => x.Id == schoolId && x.Status == "Approved", ct)) return null;
            var year = await db.Set<AcademicYear>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == yearId &&
                x.SchoolId == schoolId, ct);
            if (year is null || year.Status is not ("Active" or "Archived")) return null;
            var manager = User.IsInRole("School") && await schools.IsManagerAsync(schoolId, actor.Id, ct);
            var teacher = User.IsInRole("Teacher") && await schoolChannels.TeacherChannels(actor.Id).ContainsAsync(channelId, ct);
            var student = User.IsInRole("Student") && channel.Status == "Active" && year.Status == "Active" &&
                await schoolChannels.StudentChannels(actor.Id, DateTime.UtcNow).ContainsAsync(channelId, ct);
            if (!manager && !teacher && !student) return null;
            return ChannelGrant.ForSchool(channel, actor.Id, manager, teacher, student, year.Status == "Active");
        }
        if (channel.Kind != "Independent" || channel.Status != "Active") return null;
        // A school can only read a public independent channel. A second role must
        // not turn a recruiter into a participant, author or moderator here.
        if (User.IsInRole("School"))
            return channel.IsPrivate ? null : new(channel, true, false, false, false, false);
        var owner = User.IsInRole("Teacher") && channel.OwnerUserId == actor.Id;
        var member = User.IsInRole("Student") && await db.Set<ChannelMembership>().AnyAsync(x =>
            x.ChannelId == channelId && x.UserId == actor.Id && x.Status == "Active" && x.LeftAt == null, ct);
        if (!owner && !member && channel.IsPrivate) return null;
        return new(channel, true, owner, false, member, true);
    }

    private async Task<bool> Lock(Guid channelId, CancellationToken ct) => await db.Database.SqlQuery<int>($"""
        SELECT 1 AS [Value] FROM dbo.Channels WITH (UPDLOCK,HOLDLOCK) WHERE Id={channelId}
        """).AnyAsync(ct);

    private static string HashCode(string code) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(code)));
    private static string NewCode() => "ORB" + Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
    private static bool CodeMatches(string supplied, string stored)
    {
        var normalized = supplied.Trim().ToUpperInvariant();
        if (normalized.Length != 19 || !normalized.StartsWith("ORB", StringComparison.Ordinal) ||
            !normalized.AsSpan(3).ToString().All(Uri.IsHexDigit)) return false;
        return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(HashCode(normalized)),
            Convert.FromHexString(stored));
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        var isTeacher = User.IsInRole("Teacher");
        if (User.IsInRole("Student") && !isTeacher && !User.IsInRole("School")) return View(new ChannelList(await StudentCards(actor.Id, ct), [], await ClassroomReady(ct)));
        // A teacher's channel lists live together on /teacher/channels (Educational Channels); this address keeps working.
        if (isTeacher && !User.IsInRole("Student") && !User.IsInRole("School"))
            return LocalRedirect("/teacher/channels?tab=independent" + (Request.Query["create"] == "true" ? "&create=true" : ""));
        // Same visibility rule as before: public channels, plus private ones the user owns or belongs to.
        var visible = db.Set<EducationalChannel>().AsNoTracking().Where(x => x.Kind == "Independent" &&
            x.Status == "Active" && (!x.IsPrivate || x.OwnerUserId == actor.Id ||
                db.Set<ChannelMembership>().Any(m => m.ChannelId == x.Id && m.UserId == actor.Id &&
                    m.Status == "Active" && m.LeftAt == null)));
        // "My channels" for a teacher means the channels the teacher owns (the page offers Manage on each card).
        if (isTeacher) visible = visible.Where(x => x.OwnerUserId == actor.Id);
        var independent = await visible.OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
        var cards = await BuildChannelCards(db, independent, actor.Id, ct);
        var subjects = isTeacher ? await db.Set<SubjectCatalogEntry>().AsNoTracking()
            .Where(x => x.IsActive).OrderBy(x => x.NameEn).ToListAsync(ct) : [];
        return View(new ChannelList(cards, subjects));
    }

    /// <summary>
    /// "My channels" of a student: the school channels of the student's class, the independent channels the student joined, and the public
    /// channels that can be joined. Which school channels belong to the student is decided by SchoolChannelAccess, as on the channel itself.
    /// </summary>
    private async Task<IReadOnlyList<ChannelCard>> StudentCards(Guid studentId, CancellationToken ct)
    {
        var ofSchool = schoolChannels.StudentChannels(studentId, DateTime.UtcNow);
        var joined = await db.Set<ChannelMembership>().Where(x => x.UserId == studentId && x.Status == "Active" && x.LeftAt == null)
            .Select(x => x.ChannelId).ToListAsync(ct);
        var channels = await db.Set<EducationalChannel>().AsNoTracking().Where(x => x.Status == "Active" &&
            (x.Kind == "Independent" && (!x.IsPrivate || joined.Contains(x.Id)) ||
             x.Kind == "School" && ofSchool.Contains(x.Id) &&
                 db.Set<AcademicYear>().Any(year => year.Id == x.AcademicYearId && year.Status == "Active")))
            .OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
        var cards = (await BuildChannelCards(db, channels, studentId, ct)).ToDictionary(card => card.Id);

        var ownerIds = channels.Select(x => x.OwnerUserId).Distinct().ToList();
        var owners = await db.Users.AsNoTracking().Where(x => ownerIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.DisplayName, ct);
        var schoolIds = channels.Where(x => x.Kind == "School").Select(x => x.SchoolId).Distinct().ToList();
        var schoolNames = await db.Set<School>().AsNoTracking().Where(x => schoolIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var subjectIds = channels.Where(x => x.Kind == "School").Select(x => x.SubjectId).Distinct().ToList();
        var subjects = await db.Set<SchoolSubject>().AsNoTracking().Where(x => subjectIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var useArabic = OrbitCulture.Code == "ar";
        var result = new List<ChannelCard>();
        foreach (var channel in channels)
        {
            var card = cards[channel.Id] with { Owner = owners.GetValueOrDefault(channel.OwnerUserId), IsJoined = joined.Contains(channel.Id) };
            if (channel.Kind == "School")
            {
                var subject = channel.SubjectId is Guid id ? subjects.GetValueOrDefault(id) : null;
                card = card with
                {
                    School = channel.SchoolId is Guid school ? schoolNames.GetValueOrDefault(school) : null, IsJoined = true,
                    SubjectName = subject is null ? null : useArabic ? subject.NameAr ?? subject.Name : subject.NameEn ?? subject.Name,
                    StudentCount = await schoolChannels.StudentChannelSections(null, DateTime.UtcNow, channel.Id).Select(x => x.UserId).Distinct().CountAsync(ct)
                };
            }
            result.Add(card);
        }
        return result;
    }

    /// <summary>
    /// Turns channels into the small read-only cards the list page shows. Student and post counts come from
    /// two grouped queries (one round trip each) instead of one query per card, and use the same rules as the details page.
    /// Also used by the teacher's Educational Channels page, so both pages show the same card facts.
    /// </summary>
    internal static async Task<IReadOnlyList<ChannelCard>> BuildChannelCards(OrbitIdentityContext db,
        List<EducationalChannel> channels, Guid actorId, CancellationToken ct)
    {
        var channelIds = channels.Select(x => x.Id).ToList();
        var subjectIds = channels.Where(x => x.StandaloneSubjectId != null).Select(x => x.StandaloneSubjectId!.Value).Distinct().ToList();

        var subjectsById = await db.Set<SubjectCatalogEntry>().AsNoTracking()
            .Where(x => subjectIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var studentCounts = await db.Set<ChannelMembership>().AsNoTracking()
            .Where(x => channelIds.Contains(x.ChannelId) && x.Status == "Active" && x.LeftAt == null)
            .GroupBy(x => x.ChannelId).Select(group => new { ChannelId = group.Key, Total = group.Count() })
            .ToDictionaryAsync(x => x.ChannelId, x => x.Total, ct);
        var postCounts = await db.Set<ChannelPost>().AsNoTracking()
            .Where(x => channelIds.Contains(x.ChannelId) && x.DeletedAt == null && !x.IsHidden)
            .GroupBy(x => x.ChannelId).Select(group => new { ChannelId = group.Key, Total = group.Count() })
            .ToDictionaryAsync(x => x.ChannelId, x => x.Total, ct);

        var useArabic = OrbitCulture.Code == "ar";
        var cards = new List<ChannelCard>();
        foreach (var channel in channels)
        {
            SubjectCatalogEntry? subject = null;
            if (channel.StandaloneSubjectId is Guid subjectId) subjectsById.TryGetValue(subjectId, out subject);
            var isOwner = channel.OwnerUserId == actorId;
            cards.Add(new ChannelCard(
                channel.Id,
                useArabic ? channel.NameAr ?? channel.NameEn : channel.NameEn,
                useArabic ? channel.DescriptionAr : channel.DescriptionEn ?? channel.DescriptionAr,
                subject is null ? null : useArabic ? subject.NameAr ?? subject.NameEn : subject.NameEn,
                subject?.Code,
                channel.IsPrivate,
                isOwner,
                studentCounts.GetValueOrDefault(channel.Id),
                postCounts.GetValueOrDefault(channel.Id),
                // The version is needed to change the invitation code safely (the server compares it), so only owners get it.
                isOwner && channel.IsPrivate ? Convert.ToHexString(channel.Version) : ""));
        }
        return cards;
    }

    [HttpPost("independent")]
    public async Task<IActionResult> CreateIndependent(string name, string? description, Guid subjectId,
        bool privateChannel, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null || !User.IsInRole("Teacher")) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        var validName = FormValidation.CheckText(ModelState, nameof(name), name, 160);
        if (description?.Length > 4000) ModelState.AddModelError(nameof(description), FormValidation.Length(4000));
        var activeSubject = await db.Set<SubjectCatalogEntry>().AnyAsync(x => x.Id == subjectId && x.IsActive, ct);
        if (!activeSubject) ModelState.AddModelError(nameof(subjectId), FormValidation.Select);
        if (!validName || description?.Length > 4000 || !activeSubject) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] FROM dbo.AspNetUsers WITH (UPDLOCK,HOLDLOCK) WHERE Id={actor.Id}").AnyAsync(ct))
            return Forbid();
        var personal = await entitlements.PersonalTeacher(actor.Id, DateTimeOffset.UtcNow, ct);
        if (personal is null || !personal.Allows(SubscriptionFeature.Publishing) ||
            privateChannel && !await entitlements.CanCreatePrivateChannel(actor.Id, ct))
            return StatusCode(403, Orbit.Web.ServerText.Say("لا تسمح الباقة بإنشاء هذه القناة.", "Your plan does not allow creating this channel."));
        var code = privateChannel ? NewCode() : null;
        var channel = new EducationalChannel { Id = Guid.NewGuid(), OwnerUserId = actor.Id, Kind = "Independent",
            StandaloneSubjectId = subjectId, NameEn = name.Trim(), NameAr = name.Trim(), DescriptionAr = description?.Trim(),
            IsPrivate = privateChannel, JoinCodeHash = code is null ? null : HashCode(code),
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
        db.Add(channel);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return code is null ? RedirectToAction(nameof(Details), new { id = channel.Id }) :
            View("JoinCode", new JoinCodePage(channel.Id, code));
    }

    [HttpPost("{id:guid}/code")]
    public async Task<IActionResult> RotateCode(Guid id, string version, bool confirmed, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null || !User.IsInRole("Teacher")) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (!confirmed) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(id, ct)) return NotFound();
        var channel = await db.Set<EducationalChannel>().SingleOrDefaultAsync(x => x.Id == id &&
            x.Kind == "Independent" && x.OwnerUserId == actor.Id && x.Status == "Active" && x.IsPrivate, ct);
        if (channel is null) return NotFound();
        if (Convert.ToHexString(channel.Version) != version) return Conflict();
        var code = NewCode();
        channel.JoinCodeHash = HashCode(code); channel.JoinCodeExpiresAt = null; channel.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return View("JoinCode", new JoinCodePage(id, code));
    }

    [HttpPost("{id:guid}/join")]
    public async Task<IActionResult> Join(Guid id, string? code, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null || !User.IsInRole("Student")) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(id, ct)) return NotFound();
        var channel = await db.Set<EducationalChannel>().SingleOrDefaultAsync(x => x.Id == id && x.Status == "Active", ct);
        if (channel is null) return NotFound();
        if (channel.Kind == "School") return BadRequest(Orbit.Web.ServerText.Say("عضوية قنوات المدرسة تتبع التسجيل المدرسي.", "School channel membership follows school enrollment."));
        if (channel.Kind != "Independent") return NotFound();
        var membership = await db.Set<ChannelMembership>().SingleOrDefaultAsync(x => x.ChannelId == id && x.UserId == actor.Id, ct);
        if (membership is { Status: "Active", LeftAt: null }) return RedirectToAction(nameof(Details), new { id });
        if (channel.IsPrivate && (code is null || channel.JoinCodeHash is null ||
            channel.JoinCodeExpiresAt <= DateTimeOffset.UtcNow ||
            !CodeMatches(code, channel.JoinCodeHash))) return BadRequest(Orbit.Web.ServerText.Say("كود الدعوة غير صالح أو منتهي.", "The invitation code is not valid or has expired."));
        if (channel.IsPrivate && !await entitlements.CanJoinPrivateChannel(channel.OwnerUserId, ct))
            return Conflict(Orbit.Web.ServerText.Say("لا تسمح باقة المعلم بالانضمام إلى هذه القناة الخاصة.", "The teacher's plan does not allow joining this private channel."));
        if (membership is null) db.Add(new ChannelMembership { ChannelId = id, UserId = actor.Id,
            JoinedAt = DateTime.UtcNow });
        else { membership.Status = "Active"; membership.LeftAt = null; membership.JoinedAt = DateTime.UtcNow; }
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:guid}/leave")]
    public async Task<IActionResult> Leave(Guid id, bool confirmed, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null || !User.IsInRole("Student")) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (!confirmed) return BadRequest();
        var channel = await db.Set<EducationalChannel>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (channel is null) return NotFound();
        if (channel.Kind == "School") return BadRequest(Orbit.Web.ServerText.Say("عضوية قنوات المدرسة تتبع التسجيل المدرسي.", "School channel membership follows school enrollment."));
        var membership = await db.Set<ChannelMembership>().SingleOrDefaultAsync(x => x.ChannelId == id &&
            x.UserId == actor.Id && x.Status == "Active" && x.LeftAt == null, ct);
        if (membership is null) return NotFound();
        membership.Status = "Left"; membership.LeftAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return RedirectToAction(nameof(Index));
    }

    public sealed record ChannelGrant(EducationalChannel Channel, bool CanRead, bool CanPost,
        bool CanModerate, bool CanInteract, bool Writable)
    {
        // Membership and the teacher's current assignment are verified in Grant, including for native AI actions.
        internal static ChannelGrant ForSchool(EducationalChannel channel, Guid actorId, bool manager,
            bool assignedTeacher, bool student, bool activeYear) =>
            new(channel, true, !manager && assignedTeacher && channel.OwnerUserId == actorId,
                manager, student || manager, activeYear && channel.Status == "Active");

        public bool CanAuthor => Writable && CanPost;
        public bool CanEdit(Guid authorId, Guid actorId) => CanAuthor && authorId == actorId;
        public bool CanRemove(Guid authorId, Guid actorId) => CanEdit(authorId, actorId) || (Writable && CanModerate);
    }
    public sealed record ChannelCard(Guid Id, string Name, string? Description, string? SubjectName, string? SubjectCode,
        bool IsPrivate, bool IsOwner, int StudentCount, int PostCount, string Version)
    {
        /// <summary>The next three are filled for a student's list only.</summary>
        public string? Owner { get; init; }
        public string? School { get; init; }
        public bool IsJoined { get; init; }
    }
    public sealed record ChannelList(IReadOnlyList<ChannelCard> Channels, IReadOnlyList<SubjectCatalogEntry> Subjects, bool HasVideos = false);
    public sealed record JoinCodePage(Guid ChannelId, string Code);
}
