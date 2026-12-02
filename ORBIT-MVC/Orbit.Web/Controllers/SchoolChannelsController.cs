using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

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

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var actor = await users.GetUserAsync(User);
        if (actor is null) return Challenge();
        var manager = User.IsInRole("School");
        var teacher = User.IsInRole("Teacher");
        var card = await Cards(Visible(actor.Id, manager, teacher, null)).SingleOrDefaultAsync(row => row.Id == id, ct);
        if (card is null) return NotFound();
        var targets = new List<string>();
        if (manager || teacher)
        {
            targets = await (from target in db.Set<ChannelSection>()
                join section in db.Set<Section>() on target.SectionId equals section.Id
                join grade in db.Set<Grade>() on section.GradeId equals grade.Id
                where target.ChannelId == id
                orderby grade.Name, section.Name
                select grade.Name + " · " + section.Name).ToListAsync(ct);
        }
        var canEdit = teacher && card.YearStatus == "Active" && card.Status == "Active";
        var canTransfer = manager && card.YearStatus == "Active" && card.Status == "Active";
        var candidates = canTransfer ? await TransferCandidates(id, ct) : [];
        return View(new ChannelDetails(card, targets, canEdit, canTransfer, manager, candidates));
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
            return BadRequest("أعد تحميل بيانات القناة.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockSchool(schoolId.Value, ct)) return NotFound();
        var channel = await visible.SingleOrDefaultAsync(row => row.Id == id, ct);
        if (channel is null) return NotFound();
        if (channel.Status != "Active" || Convert.ToHexString(channel.Version) != input.Version ||
            !await db.Set<AcademicYear>().AnyAsync(row => row.SchoolId == schoolId && row.Id == channel.AcademicYearId &&
                row.Status == "Active", ct))
            return Conflict("القناة للقراءة فقط أو تغيّرت. أعد تحميلها.");

        var now = DateTime.UtcNow;
        if (manager)
        {
            var reason = Clean(input.Reason);
            if (input.Operation != "transfer" || !input.Confirmed || reason is null ||
                !(await TransferCandidates(id, ct)).Any(row => row.Id == input.NewOwnerId))
                return BadRequest("اختر معلمًا مؤهلًا لجميع الشعب وأكّد النقل مع ذكر السبب.");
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
            return BadRequest("أدخل اسم القناة.");
        }
        channel.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Details), new { id });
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

        var allowed = teacher ? channels.TeacherChannels(actor) : channels.StudentChannels(actor, DateTime.UtcNow);
        return query.Where(row => allowed.Contains(row.Id) && (teacher || row.Status == "Active"));
    }

    private IQueryable<ChannelCard> Cards(IQueryable<EducationalChannel> query) =>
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

    private Task<List<TransferCandidate>> TransferCandidates(Guid id, CancellationToken ct) =>
        db.Database.SqlQuery<TransferCandidate>($"""
            SELECT teacher.UserId AS Id, teacher.FullName AS Name
            FROM dbo.Channels c
            JOIN dbo.SchoolTeachers roster ON roster.SchoolId = c.SchoolId AND roster.Status = 'Active'
            JOIN dbo.Teachers teacher ON teacher.Id = roster.TeacherId
            JOIN dbo.AspNetUsers account ON account.Id = teacher.UserId AND account.AccountStatus = 'Active'
                AND account.MustChangePassword = 0
            JOIN dbo.SchoolSubjects subject ON subject.SchoolId = c.SchoolId AND subject.Id = c.SubjectId AND subject.Status = 'Active'
            WHERE c.Id = {id} AND teacher.UserId <> c.OwnerUserId
                AND EXISTS (SELECT 1 FROM dbo.ChannelSections target WHERE target.ChannelId = c.Id)
                AND NOT EXISTS (
                    SELECT 1 FROM dbo.ChannelSections target
                    JOIN dbo.Sections section ON section.Id = target.SectionId
                    JOIN dbo.Grades grade ON grade.Id = section.GradeId
                    WHERE target.ChannelId = c.Id AND (
                        section.Status <> 'Active' OR grade.Status <> 'Active' OR NOT EXISTS (
                            SELECT 1 FROM dbo.TeachingAssignments a WHERE a.SchoolId = target.SchoolId
                                AND a.AcademicYearId = target.AcademicYearId AND a.SectionId = target.SectionId
                                AND a.SubjectId = target.SubjectId AND a.SchoolTeacherId = roster.Id AND a.Status = 'Active'
                        )
                    )
                )
            ORDER BY teacher.FullName, teacher.UserId
            """).ToListAsync(ct);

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
    public sealed record ChannelDetails(ChannelCard Channel, List<string> Targets, bool CanEdit, bool CanTransfer,
        bool Manager, List<TransferCandidate> Candidates);
}

