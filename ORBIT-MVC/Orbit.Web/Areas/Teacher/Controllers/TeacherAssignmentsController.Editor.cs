using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Web.Data;
using Orbit.Web.Models;
using static Orbit.Web.Controllers.EducationalAssignmentsController;

namespace Orbit.Web.Areas.Teacher.Controllers;

/// <summary>The dialog of an assignment: what it shows, the lessons it can import from, and what the classroom adds when it is saved.</summary>
public sealed partial class TeacherAssignmentsController
{
    /// <summary>The inside of the dialog, for a new assignment or a draft. The worksheet values come from a lesson page.</summary>
    [HttpGet("editor")]
    public async Task<IActionResult> Editor(Guid channelId, Guid? id, Guid? worksheetPlanId, Guid? worksheetDraftId, string? parts, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        if (await Context(channelId, actor, true, DateTime.UtcNow, ct) is not { Writable: true } context) return NotFound();
        var assignment = id is null ? null : await db.Set<EducationalAssignment>().AsNoTracking().SingleOrDefaultAsync(row => row.Id == id && row.ChannelId == channelId && row.Status == "Draft", ct);
        if (id is not null && assignment is null) return NotFound();
        var ready = await ClassroomAvailability.IsReadyAsync(db, ct);
        AssignmentSeed? seed = null;
        if (assignment is null && (worksheetPlanId ?? worksheetDraftId) is not null)
        {
            (seed, _) = await AssignmentLessons.SeedAsync(db, actor, worksheetPlanId, worksheetDraftId, parts, ready, ct);
            if (seed is null) return NotFound();
        }
        var selected = assignment is null ? [] : await db.Set<AssignmentSection>().Where(row => row.AssignmentId == assignment.Id).Select(row => row.SectionId).ToListAsync(ct);
        var targets = await Targets(channelId, ct);
        if (!ready) return PartialView("_Editor", new AssignmentEditor(context, assignment, null, targets, selected, null, [], [], [], seed));

        var channel = await db.Set<EducationalChannel>().AsNoTracking().SingleAsync(row => row.Id == channelId, ct);
        var setting = assignment is null ? null : await db.Set<AssignmentSetting>().AsNoTracking().SingleOrDefaultAsync(row => row.AssignmentId == assignment.Id, ct);
        return PartialView("_Editor", new AssignmentEditor(context, assignment, setting, targets, selected, await ChannelOutline.ReadAsync(db, channelId, true, ct),
            await LinkedLessons(channelId).OrderByDescending(post => post.CreatedAt).Take(100).Select(post => new AssignmentLink(post.Id, post.Title)).ToListAsync(ct),
            await LinkedVideos(channelId, actor).OrderByDescending(video => video.PublishedAt).Take(100).Select(video => new AssignmentLink(video.Id, video.Title)).ToListAsync(ct),
            await AssignmentLessons.ListAsync(db, actor, channel, ct), seed));
    }

    /// <summary>The questions and activities of one of the teacher's own lessons.</summary>
    [HttpGet("lessons/{kind}/{lessonId:guid}")]
    public async Task<IActionResult> Lesson(Guid channelId, string kind, Guid lessonId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        return await access.TeacherChannels(actor).ContainsAsync(channelId, ct) && await AssignmentLessons.ReadAsync(db, actor, kind, lessonId, ct) is { } lesson ? Json(lesson) : NotFound();
    }

    /// <summary>
    /// Shows what the dialog holds as a student would see it. It only reads: nothing is stored, and the questions go to the page without their answers,
    /// with the same fields as the page of a student.
    /// </summary>
    [HttpPost("preview")]
    public async Task<IActionResult> Preview([FromRoute] Guid channelId, AssignmentInput input, [FromServices] IOptions<SubmissionUploadLimits> limits, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        if (await Context(channelId, actor, true, DateTime.UtcNow, ct) is not { Writable: true }) return NotFound();
        if (!ModelState.IsValid) return BadRequest(text["Assignment.Error.InvalidInput"].Value);

        AssignmentWork? work = null;
        if (await ClassroomAvailability.IsReadyAsync(db, ct))
        {
            var (setting, problem) = await ReadSettingAsync(channelId, actor, input, ct);
            if (setting is null) return SettingError(problem!);
            var lesson = await LinkedLessons(channelId).Where(row => row.Id == setting.LessonPostId).Select(row => new AssignmentLink(row.Id, row.Title)).SingleOrDefaultAsync(ct);
            var video = await LinkedVideos(channelId, actor).Where(row => row.Id == setting.VideoId).Select(row => new AssignmentLink(row.Id, row.Title)).SingleOrDefaultAsync(ct);
            work = new AssignmentWork(AssignmentQuestions.ForStudents(AssignmentQuestions.Read(setting.QuestionsJson)), new Dictionary<string, string>(),
                setting.AcceptsText, setting.AcceptsFiles, null, video, lesson);
        }
        var instructions = input.Instructions?.Trim();
        if (string.IsNullOrEmpty(instructions) && work is { Questions.Count: > 0 }) instructions = text["Assignment.AnswerQuestions"].Value;
        AmmanTime.TryRead(input.Deadline, out var dueAt);
        // This assignment is never added to the database.
        var assignment = new EducationalAssignment
        {
            ChannelId = channelId, Title = input.Title?.Trim() ?? "", Instructions = instructions ?? "", DueAt = dueAt, MaximumScore = input.MaximumScore ?? 0
        };
        return PartialView("_Preview", new SubmissionPage(assignment, null, [], true, limits.Value, null, work) { Preview = true });
    }

    /// <summary>The reason a setting was refused, beside the field it is about when there is one.</summary>
    private IActionResult SettingError(string problem) => problem == "Assignment.Error.NoAnswerWay"
        ? this.FieldError(nameof(AssignmentInput.AcceptsText), text[problem].Value) : BadRequest(text[problem].Value);

    // An assignment points only to content its students can open: a visible lesson of this channel, or a published video of this channel or the platform.
    private IQueryable<ChannelPost> LinkedLessons(Guid channelId) => db.Set<ChannelPost>().AsNoTracking()
        .Where(post => post.ChannelId == channelId && post.Kind == "Lesson" && post.DeletedAt == null && !post.IsHidden);
    private IQueryable<EducationalVideo> LinkedVideos(Guid channelId, Guid teacher) => db.Set<EducationalVideo>().AsNoTracking()
        .Where(video => video.Status == "Published" && (db.Set<EducationalVideoChannel>().Any(link => link.VideoId == video.Id && link.ChannelId == channelId) ||
            video.OwnerUserId == teacher && video.Visibility == "Platform"));

    /// <summary>Checks what the dialog sent for the classroom. Returns the values to store, or the reason they were refused.</summary>
    private async Task<(AssignmentSetting? Setting, string? Error)> ReadSettingAsync(Guid channelId, Guid actor, AssignmentInput input, CancellationToken ct)
    {
        if (AssignmentQuestions.FromForm(input.QuestionsJson) is not { } questions) return (null, "Assignment.Error.Questions");
        if (questions.Count == 0 && !input.AcceptsText && !input.AcceptsFiles) return (null, "Assignment.Error.NoAnswerWay");
        if (input.Rubric?.Trim().Length > 4000 ||
            input.TopicId is { } topic && !await db.Set<ChannelTopic>().AnyAsync(row => row.Id == topic && row.ChannelId == channelId, ct) ||
            input.LessonPostId is { } lesson && !await LinkedLessons(channelId).AnyAsync(row => row.Id == lesson, ct) ||
            input.VideoId is { } video && !await LinkedVideos(channelId, actor).AnyAsync(row => row.Id == video, ct)) return (null, "Assignment.Error.InvalidInput");
        return (new AssignmentSetting
        {
            TopicId = input.TopicId, AcceptsText = input.AcceptsText, AcceptsFiles = input.AcceptsFiles, QuestionsJson = AssignmentQuestions.Write(questions),
            Rubric = string.IsNullOrWhiteSpace(input.Rubric) ? null : input.Rubric.Trim(), VideoId = input.VideoId, LessonPostId = input.LessonPostId
        }, null);
    }

    private async Task StoreSettingAsync(Guid assignmentId, AssignmentSetting sent, CancellationToken ct)
    {
        var stored = await db.Set<AssignmentSetting>().SingleOrDefaultAsync(row => row.AssignmentId == assignmentId, ct);
        if (stored is null) db.Add(stored = new AssignmentSetting { AssignmentId = assignmentId });
        (stored.TopicId, stored.AcceptsText, stored.AcceptsFiles, stored.QuestionsJson, stored.Rubric, stored.VideoId, stored.LessonPostId, stored.PublishAt) =
            (sent.TopicId, sent.AcceptsText, sent.AcceptsFiles, sent.QuestionsJson, sent.Rubric, sent.VideoId, sent.LessonPostId, sent.PublishAt);
    }
}
