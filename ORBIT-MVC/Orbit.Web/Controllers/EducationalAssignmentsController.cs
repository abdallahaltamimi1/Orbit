using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Orbit.Web.Data;
using Orbit.Web.Models;
using Orbit.Web.Resources;

namespace Orbit.Web.Controllers;

[Authorize(Roles = "Teacher,Student")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("school-channels/{channelId:guid}/assignments")]
public sealed partial class EducationalAssignmentsController(OrbitIdentityContext db, SchoolChannelAccess access,
    UserManager<OrbitUser> users, NotificationWriter notifications,
    IStringLocalizer<TeacherPagesResource> text, SubscriptionEntitlements entitlements) : Controller
{
    private const string DeadlineZoneId = "Asia/Amman";
    private static readonly TimeZoneInfo DeadlineZone = TimeZoneInfo.FindSystemTimeZoneById(DeadlineZoneId);

    [HttpGet("")]
    public async Task<IActionResult> Index(Guid channelId, Guid? worksheetPlanId, Guid? worksheetDraftId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        var teacher = User.IsInRole("Teacher");
        var now = DateTime.UtcNow;
        var channel = await Context(channelId, actor, teacher, now, ct);
        if (channel is null) return NotFound();
        var items = await Visible(channelId, actor, teacher, now)
            .OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id).ToListAsync(ct);
        var targets = teacher && channel.Writable ? await Targets(channelId, ct) : [];
        LessonWorksheetAssignmentDraft? worksheet = null;
        if (worksheetPlanId.HasValue)
        {
            if (!teacher || !channel.Writable) return NotFound();
            var plan = await db.Set<LessonPlan>().AsNoTracking().SingleOrDefaultAsync(row =>
                row.Id == worksheetPlanId.Value && row.TeacherId == actor && row.DeletedAt == null, ct);
            if (plan is null) return NotFound();
            worksheet = LessonWorksheetAssignmentDraft.FromPlan(plan);
            if (worksheet is null) return NotFound();
        }
        else if (worksheetDraftId.HasValue)
        {
            // A Teacher AI draft's worksheet: only the teacher's own, active (not archived) draft; the answer key is never part of it.
            if (!teacher || !channel.Writable || !await Orbit.Web.Ai.TeacherStudio.TeacherStudioAccess.SchemaReadyAsync(db, ct)) return NotFound();
            var draft = await db.Set<TeacherAiDraft>().AsNoTracking().SingleOrDefaultAsync(row =>
                row.Id == worksheetDraftId.Value && row.TeacherUserId == actor && row.ArchivedAt == null, ct);
            if (draft is null) return NotFound();
            worksheet = LessonWorksheetAssignmentDraft.FromAiDraft(draft);
            if (worksheet is null) return NotFound();
        }
        return View(new AssignmentList(channel, items, targets, worksheet));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Details(Guid channelId, Guid id, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        var teacher = User.IsInRole("Teacher");
        var now = DateTime.UtcNow;
        var channel = await Context(channelId, actor, teacher, now, ct);
        if (channel is null) return NotFound();
        var assignment = await Visible(channelId, actor, teacher, now).SingleOrDefaultAsync(row => row.Id == id, ct);
        if (assignment is null) return NotFound();

        var targets = teacher ? await Targets(channelId, ct) : [];
        var selected = teacher
            ? await db.Set<AssignmentSection>().Where(row => row.AssignmentId == id).Select(row => row.SectionId).ToListAsync(ct)
            : [];
        var submittedLate = teacher ? null : await ReadableSubmissions(channelId, id, actor, false, now)
            .Select(row => (bool?)row.Late).SingleOrDefaultAsync(ct);
        return View(new AssignmentDetails(channel, assignment, targets, selected, submittedLate));
    }

    private IQueryable<EducationalChannel> AllowedChannels(Guid actor, bool teacher, DateTime now)
    {
        var ids = teacher ? access.TeacherChannels(actor) : access.StudentChannels(actor, now);
        return db.Set<EducationalChannel>().Where(row => row.Kind == "School" && ids.Contains(row.Id) &&
            (teacher || row.Status == "Active"));
    }

    private IQueryable<EducationalAssignment> Visible(Guid channelId, Guid actor, bool teacher, DateTime now)
    {
        var channels = AllowedChannels(actor, teacher, now);
        var assignments = db.Set<EducationalAssignment>().AsNoTracking()
            .Where(row => row.ChannelId == channelId && channels.Any(channel => channel.Id == row.ChannelId));
        if (teacher) return assignments;
        return TargetedToStudent(assignments, actor, now).Where(row => row.Status == "Published");
    }

    private IQueryable<EducationalAssignment> TargetedToStudent(IQueryable<EducationalAssignment> assignments, Guid actor, DateTime now)
    {
        var placement = access.StudentChannelSections(actor, now);
        return assignments.Where(row =>
            db.Set<AssignmentSection>().Any(target => target.AssignmentId == row.Id &&
                placement.Any(section => section.ChannelId == target.ChannelId && section.SectionId == target.SectionId)));
    }

    private Task<AssignmentContext?> Context(Guid channelId, Guid actor, bool teacher, DateTime now, CancellationToken ct) =>
        (from channel in AllowedChannels(actor, teacher, now)
         join year in db.Set<AcademicYear>() on channel.AcademicYearId equals (Guid?)year.Id
         join subject in db.Set<SchoolSubject>() on channel.SubjectId equals (Guid?)subject.Id
         where channel.Id == channelId
         select new AssignmentContext(channel.Id, year.Id, subject.Id, channel.NameAr ?? channel.NameEn, subject.Name,
             year.Name, year.Status == "Archived", teacher && channel.Status == "Active" && year.Status == "Active"))
        .SingleOrDefaultAsync(ct);

    private Task<List<TargetOption>> Targets(Guid channelId, CancellationToken ct) =>
        (from target in db.Set<ChannelSection>()
         join section in db.Set<Section>() on target.SectionId equals section.Id
         join grade in db.Set<Grade>() on section.GradeId equals grade.Id
         where target.ChannelId == channelId
         orderby grade.Name, section.Name, section.Id
         select new TargetOption(section.Id, grade.Name + " · " + section.Name)).ToListAsync(ct);

    private static bool TryDeadline(string? input, out DateTimeOffset result)
    {
        result = default;
        if (!DateTime.TryParseExact(input, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var time) || time.Year is < 1900 or > 9998 ||
            DeadlineZone.IsInvalidTime(time) || DeadlineZone.IsAmbiguousTime(time)) return false;
        result = new DateTimeOffset(time, DeadlineZone.GetUtcOffset(time)).ToUniversalTime();
        return true;
    }

    public static string LocalDeadline(DateTimeOffset due) =>
        TimeZoneInfo.ConvertTime(due, DeadlineZone).ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);

    public sealed class AssignmentInput
    {
        [StringLength(160)] public string? Title { get; set; }
        [StringLength(8000)] public string? Instructions { get; set; }
        [ModelBinder(BinderType = typeof(AssignmentDecimalBinder))]
        public decimal? MaximumScore { get; set; }
        public string? Deadline { get; set; }
        public string? Operation { get; set; }
        public string? Version { get; set; }
        public Guid[] SectionIds { get; set; } = [];
    }

    public sealed record AssignmentContext(Guid ChannelId, Guid YearId, Guid SubjectId, string Channel, string Subject,
        string Year, bool Archived, bool Writable);
    public sealed record TargetOption(Guid Id, string Name);
    public sealed record DraftFields(EducationalAssignment? Assignment, List<TargetOption> Targets,
        List<Guid> SelectedSections, LessonWorksheetAssignmentDraft? Worksheet = null);
    public sealed record AssignmentList(AssignmentContext Context, List<EducationalAssignment> Items,
        List<TargetOption> Targets, LessonWorksheetAssignmentDraft? Worksheet = null);
    public sealed record AssignmentDetails(AssignmentContext Context, EducationalAssignment Assignment, List<TargetOption> Targets,
        List<Guid> SelectedSections, bool? SubmittedLate);
}

