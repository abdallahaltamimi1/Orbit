using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Models;

namespace Orbit.Web.Controllers;

[Authorize(Roles = "Teacher,Student,School")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("school-channels")]
public sealed class SchoolChannelsController(OrbitIdentityContext db, SchoolChannelAccess channels,
    SchoolAccess schools, UserManager<OrbitUser> users) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(Guid? schoolId, Guid? yearId, string? search, CancellationToken ct)
    {
        var actor = await users.GetUserAsync(User);
        if (actor is null) return Challenge();
        if (!ModelState.IsValid || search?.Length > 160) return BadRequest();
        var manager = User.IsInRole("School");
        var teacher = User.IsInRole("Teacher");
        if (manager && (!schoolId.HasValue || !await schools.IsManagerAsync(schoolId.Value, actor.Id, ct))) return Forbid();
        // A teacher's channel lists live together on /teacher/channels (Educational Channels); this address and its filters keep working.
        if (teacher && !manager && !User.IsInRole("Student"))
            return LocalRedirect("/teacher/channels?tab=school" +
                (schoolId.HasValue ? $"&schoolId={schoolId}" : "") + (yearId.HasValue ? $"&yearId={yearId}" : "") +
                (string.IsNullOrWhiteSpace(search) ? "" : "&search=" + Uri.EscapeDataString(search.Trim())));

        // A student's school channels are on "My channels", together with the independent ones.
        if (!manager && !teacher) return LocalRedirect("/channel-workspace");

        var query = Cards(Visible(actor.Id, manager, teacher, schoolId));
        var scopes = await query.Select(row => new ChannelScope { SchoolId = row.SchoolId, YearId = row.YearId, School = row.School, Year = row.Year })
            .Distinct().OrderBy(row => row.School).ThenBy(row => row.Year).ToListAsync(ct);
        if (schoolId.HasValue) query = query.Where(row => row.SchoolId == schoolId);
        if (yearId.HasValue) query = query.Where(row => row.YearId == yearId);
        search = search?.Trim();
        if (!string.IsNullOrEmpty(search)) query = query.Where(row => row.Name.Contains(search) || row.Subject.Contains(search));
        var cards = await query.OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id).ToListAsync(ct);
        var assignments = teacher ? await channels.Assignments(actor.Id, ct) : [];
        return View(new ChannelList(cards, scopes, assignments, schoolId, yearId, search, manager, teacher));
    }

    /// <summary>
    /// The address of a school channel from before its page of posts was opened directly. Old links, bookmarks and notifications keep working:
    /// whoever may see the channel is sent to the posts, and everybody else gets the same answer as for a channel that does not exist.
    /// </summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var actor = await users.GetUserAsync(User);
        if (actor is null) return Challenge();
        return await Visible(actor.Id, User.IsInRole("School"), User.IsInRole("Teacher"), null).AnyAsync(row => row.Id == id, ct) ? Posts(id) : NotFound();
    }

    // The query holds the filters of the list the reader came from (list_...), so the back button of the posts page can restore them.
    private LocalRedirectResult Posts(Guid id) => LocalRedirect($"/channel-workspace/{id}{Request.QueryString}");

    /// <summary>
    /// The settings are a dialog on the channel itself. This older address opens the channel with the dialog when the reader may change something,
    /// and the posts alone when not.
    /// </summary>
    [HttpGet("{id:guid}/settings")]
    public async Task<IActionResult> Settings(Guid id, CancellationToken ct)
    {
        var actor = await users.GetUserAsync(User);
        if (actor is null) return Challenge();
        var channel = await Visible(actor.Id, User.IsInRole("School"), User.IsInRole("Teacher"), null).AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, ct);
        if (channel is null) return NotFound();
        var header = await ChannelHeader.ReadAsync(db, channels, channel, User, actor.Id, ct);
        return header.CanOpenSettings ? LocalRedirect($"/channel-workspace/{id}{Request.QueryString.Add("settings", "1")}") : Posts(id);
    }

    [Authorize(Roles = "Teacher,School")]
    [HttpPost("{id:guid}/manage")]
    public async Task<IActionResult> Manage(Guid id, ChannelInput input, CancellationToken ct)
    {
        var actor = await users.GetUserAsync(User);
        if (actor is null) return Challenge();
        var manager = User.IsInRole("School");
        var visible = Visible(actor.Id, manager, !manager, null);
        var schoolId = await visible.Where(row => row.Id == id).Select(row => row.SchoolId).SingleOrDefaultAsync(ct);
        if (schoolId is null) return NotFound();
        if (!ModelState.IsValid || input.Version is not { Length: 16 } || !input.Version.All(Uri.IsHexDigit))
            return BadRequest(Orbit.Web.ServerText.Say("أعد تحميل بيانات القناة.", "Reload the channel details."));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockSchool(schoolId.Value, ct)) return NotFound();
        var channel = await visible.SingleOrDefaultAsync(row => row.Id == id, ct);
        if (channel is null) return NotFound();
        if (channel.Status != "Active" || Convert.ToHexString(channel.Version) != input.Version ||
            !await db.Set<AcademicYear>().AnyAsync(row => row.SchoolId == schoolId && row.Id == channel.AcademicYearId &&
                row.Status == "Active", ct))
            return Conflict(Orbit.Web.ServerText.Say("القناة للقراءة فقط أو تغيّرت. أعد تحميلها.", "The channel is read-only or changed. Reload it."));

        var now = DateTime.UtcNow;
        if (manager)
        {
            var reason = Clean(input.Reason);
            if (input.Operation != "transfer" || !input.Confirmed || reason is null ||
                !(await TransferCandidates(id, ct)).Any(row => row.Id == input.NewOwnerId))
                return BadRequest(Orbit.Web.ServerText.Say("اختر معلمًا مؤهلًا لجميع الشعب وأكّد النقل مع ذكر السبب.", "Choose a teacher qualified for all the sections and confirm the transfer with a reason."));
            db.Add(new ChannelOwnershipChange
            {
                Id = Guid.NewGuid(), ChannelId = id, FromUserId = channel.OwnerUserId,
                ToUserId = input.NewOwnerId!.Value, ActorId = actor.Id, Reason = reason, CreatedAt = now
            });
            channel.OwnerUserId = input.NewOwnerId.Value;
        }
        else if (input.Operation == "edit" && Clean(input.Name) is { } name)
        {
            channel.NameEn = channel.NameAr = name;
            channel.DescriptionAr = Clean(input.Description);
        }
        else
        {
            return this.FieldError(nameof(input.Name), Orbit.Web.ServerText.Say("أدخل اسم القناة.", "Enter the channel name."));
        }
        channel.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        // Back to the tab the dialog was opened on. Only the two known tabs exist, so nothing from the browser is used as an address.
        if (input.Tab is "videos" or "members") return LocalRedirect($"/channel-workspace/{id}/{input.Tab}{Request.QueryString}");
        return input.Tab == "assignments" && !manager ? LocalRedirect($"/school-channels/{id}/assignments{Request.QueryString}") : Posts(id);
    }

    private IQueryable<EducationalChannel> Visible(Guid actor, bool manager, bool teacher, Guid? schoolId)
    {
        var query = db.Set<EducationalChannel>().Where(row => row.Kind == "School");
        if (manager)
        {
            return query.Where(row => (!schoolId.HasValue || row.SchoolId == schoolId) &&
                db.Set<SchoolMembership>().Any(member => member.SchoolId == row.SchoolId && member.UserId == actor &&
                    member.MembershipRole == "Manager" && member.Status == "Active" && member.EndedAt == null) &&
                db.Set<School>().Any(school => school.Id == row.SchoolId && school.Status == "Approved"));
        }

        if (teacher) return TeacherVisible(db, channels, actor);
        var allowed = channels.StudentChannels(actor, DateTime.UtcNow);
        return query.Where(row => allowed.Contains(row.Id) && row.Status == "Active");
    }

    // The school channels a teacher may see (SchoolChannelAccess.TeacherChannels), shared with the Educational Channels page.
    private static IQueryable<EducationalChannel> TeacherVisible(OrbitIdentityContext db, SchoolChannelAccess access, Guid actor)
    {
        var allowed = access.TeacherChannels(actor);
        return db.Set<EducationalChannel>().Where(row => row.Kind == "School" && allowed.Contains(row.Id));
    }

    /// <summary>The teacher's school channel cards with exactly the rule and projection this page uses.</summary>
    internal static IQueryable<ChannelCard> TeacherCards(OrbitIdentityContext db, SchoolChannelAccess access, Guid actor) =>
        Cards(db, TeacherVisible(db, access, actor));

    private IQueryable<ChannelCard> Cards(IQueryable<EducationalChannel> query) => Cards(db, query);

    private static IQueryable<ChannelCard> Cards(OrbitIdentityContext db, IQueryable<EducationalChannel> query) =>
        from row in query
        join school in db.Set<School>() on row.SchoolId equals (Guid?)school.Id
        join year in db.Set<AcademicYear>() on row.AcademicYearId equals (Guid?)year.Id
        join subject in db.Set<SchoolSubject>() on row.SubjectId equals (Guid?)subject.Id
        join teacher in db.Set<TeacherRecord>() on row.OwnerUserId equals teacher.UserId
        select new ChannelCard
        {
            Id = row.Id, SchoolId = school.Id, YearId = year.Id, School = school.Name, Year = year.Name,
            YearStatus = year.Status, Subject = subject.Name, Owner = teacher.FullName, Name = row.NameAr ?? row.NameEn,
            Description = row.DescriptionAr ?? row.DescriptionEn, Status = row.Status, CreatedAt = row.CreatedAt, Version = row.Version
        };

    // The eligibility query lives in SchoolChannelAccess so the channel page and this page apply the same rule.
    private async Task<List<TransferCandidate>> TransferCandidates(Guid id, CancellationToken ct) =>
        (await channels.TransferCandidates(id, ct)).Select(row => new TransferCandidate(row.Id, row.Name)).ToList();

    private Task<bool> LockSchool(Guid id, CancellationToken ct) =>
        db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK, HOLDLOCK) WHERE Id = {id}
            """).AnyAsync(ct);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public sealed class ChannelInput
    {
        [StringLength(160)] public string? Name { get; set; }
        [StringLength(4000)] public string? Description { get; set; }
        public string? Version { get; set; }
        public string? Operation { get; set; }
        public string? Tab { get; set; }
        public Guid? NewOwnerId { get; set; }
        [StringLength(500)] public string? Reason { get; set; }
        public bool Confirmed { get; set; }
    }

    public class ChannelScope
    {
        public Guid SchoolId { get; init; }
        public Guid YearId { get; init; }
        public string School { get; init; } = "";
        public string Year { get; init; } = "";
    }

    public sealed class ChannelCard : ChannelScope
    {
        public Guid Id { get; init; }
        public string YearStatus { get; init; } = "";
        public string Subject { get; init; } = "";
        public string Owner { get; init; } = "";
        public string Name { get; init; } = "";
        public string? Description { get; init; }
        public string Status { get; init; } = "";
        public DateTime CreatedAt { get; init; }
        public byte[] Version { get; init; } = [];
    }
    public sealed record TransferCandidate(Guid Id, string Name);
    public sealed record ChannelList(List<ChannelCard> Channels, List<ChannelScope> Scopes,
        List<SchoolChannelAccess.ChannelAssignment> Assignments, Guid? SchoolId, Guid? YearId,
        string? Search, bool Manager, bool Teacher);
}

