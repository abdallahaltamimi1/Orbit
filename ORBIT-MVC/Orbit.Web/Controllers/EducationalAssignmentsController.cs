using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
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
    [HttpGet("")]
    public async Task<IActionResult> Index(Guid channelId, Guid? worksheetPlanId, Guid? worksheetDraftId, string? parts, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        var teacher = User.IsInRole("Teacher");
        var now = DateTime.UtcNow;
        var channel = await Context(channelId, actor, teacher, now, ct);
        if (channel is null) return NotFound();
        var ready = await ClassroomAvailability.IsReadyAsync(db, ct);
        // A lesson page can open the dialog with its questions. What cannot be sent to students is refused here, where the teacher can still be told why.
        string? editor = null;
        if ((worksheetPlanId ?? worksheetDraftId) is not null)
        {
            if (!teacher || !channel.Writable) return NotFound();
            var (seed, problem) = await AssignmentLessons.SeedAsync(db, actor, worksheetPlanId, worksheetDraftId, parts, ready, ct);
            if (seed is null)
            {
                if (problem == AssignmentLessons.NotFound) return NotFound();
                TempData["TeacherStudioStatus"] = problem;
                return Redirect($"/teacher/ai-studio/{worksheetDraftId}");
            }
            editor = $"/school-channels/{channelId}/assignments/editor{Request.QueryString}";
        }
        // A student also keeps the closed assignments they handed in, with their result.
        var visible = teacher ? Visible(channelId, actor, true, now) : SubmissionAssignments(channelId, actor, false, now).Where(row => row.Status == "Published" ||
            db.Set<AssignmentSubmission>().Any(submission => submission.AssignmentId == row.Id && Students(actor).Contains(submission.StudentId)));
        var items = await visible.OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id).ToListAsync(ct);
        var facts = teacher ? await TeacherFacts(channelId, items, ready, now, ct) : await StudentFacts(items, actor, ready, ct);
        var targets = teacher && channel.Writable ? await Targets(channelId, ct) : [];
        var record = await db.Set<EducationalChannel>().AsNoTracking().SingleAsync(row => row.Id == channelId, ct);
        var header = await ChannelHeader.ReadAsync(db, access, record, User, actor, ct);
        return View(new AssignmentList(channel, items, targets, header, facts, ready ? await ChannelOutline.ReadAsync(db, channelId, false, ct) : null, editor));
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
        // A student reads, answers and sees the result on one page.
        if (!teacher) return RedirectToAction(nameof(Submission), new { channelId, id });

        var targets = await Targets(channelId, ct);
        var selected = await db.Set<AssignmentSection>().Where(row => row.AssignmentId == id).Select(row => row.SectionId).ToListAsync(ct);
        var setting = await SettingOf(id, ct);
        var (video, lesson) = await LinksOf(setting, ct);
        var topic = setting?.TopicId is null ? null : (await ChannelOutline.ReadAsync(db, channelId, false, ct)).Path(setting.TopicId);
        var facts = (await TeacherFacts(channelId, [assignment], false, now, ct))[id];
        return View(new AssignmentDetails(channel, assignment, targets, selected, setting, topic, video, lesson, facts.Submitted, facts.Expected));
    }

    /// <summary>
    /// Shows a teacher the page of a student. It uses the same view and the same data as <see cref="Submission"/>, so the key is never read into the page,
    /// and it only reads: nothing is stored, and the form cannot be sent (sending one is for students only).
    /// </summary>
    [Authorize(Roles = "Teacher")]
    [HttpGet("{id:guid}/preview")]
    public async Task<IActionResult> Preview(Guid channelId, Guid id, [FromServices] IOptions<SubmissionUploadLimits> options, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        var assignment = await Visible(channelId, actor, true, DateTime.UtcNow).SingleOrDefaultAsync(row => row.Id == id, ct);
        if (assignment is null) return NotFound();
        var work = await WorkOf(assignment, null, false, ct);
        return View(nameof(Submission), new SubmissionPage(assignment, null, [], true, options.Value, null, work) { Preview = true });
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

    public static string LocalDeadline(DateTimeOffset due) => AmmanTime.Field(due);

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

        /// <summary>Sent by the dialog: the form holds the whole assignment, so publishing also saves it, and the values below count.</summary>
        public bool Complete { get; set; }
        public string? PublishAt { get; set; }
        public Guid? TopicId { get; set; }
        public Guid? LessonPostId { get; set; }
        public Guid? VideoId { get; set; }
        public bool AcceptsText { get; set; }
        public bool AcceptsFiles { get; set; }
        public string? QuestionsJson { get; set; }
        public string? Rubric { get; set; }
    }

    public sealed record AssignmentContext(Guid ChannelId, Guid YearId, Guid SubjectId, string Channel, string Subject,
        string Year, bool Archived, bool Writable);
    public sealed record TargetOption(Guid Id, string Name);
    public sealed record AssignmentList(AssignmentContext Context, List<EducationalAssignment> Items,
        List<TargetOption> Targets, ChannelHeader Header, IReadOnlyDictionary<Guid, AssignmentFacts> Facts, ChannelOutline? Outline = null, string? OpenEditor = null);
    public sealed record AssignmentDetails(AssignmentContext Context, EducationalAssignment Assignment, List<TargetOption> Targets,
        List<Guid> SelectedSections, AssignmentSetting? Setting, string? Topic, AssignmentLink? Video, AssignmentLink? Lesson, int Submitted, int Expected);
}

