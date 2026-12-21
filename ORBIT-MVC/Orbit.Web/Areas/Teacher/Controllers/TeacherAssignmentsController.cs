using System.Data;
using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Localization;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Resources;
using static Orbit.Web.Controllers.EducationalAssignmentsController;

namespace Orbit.Web.Areas.Teacher.Controllers;

[Area("Teacher")]
[Authorize(Roles = "Teacher")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("school-channels/{channelId:guid}/assignments")]
public sealed class TeacherAssignmentsController(OrbitIdentityContext db, SchoolChannelAccess access,
    UserManager<OrbitUser> users, NotificationWriter notifications, SubscriptionEntitlements entitlements,
    PublicationClock publicationClock, IStringLocalizer<TeacherPagesResource> text) : Controller
{
    private const string DeadlineZoneId = "Asia/Amman";
    private static readonly TimeZoneInfo DeadlineZone = TimeZoneInfo.FindSystemTimeZoneById(DeadlineZoneId);
    [Authorize(Roles = "Teacher")]
    [HttpPost("")]
    [HttpPost("{id:guid}")]
    public async Task<IActionResult> Save([FromRoute] Guid channelId, [FromRoute] Guid? id, AssignmentInput input, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        if (!ModelState.IsValid || input.Operation is not ("draft" or "publish" or "close") ||
            (!id.HasValue && input.Operation != "draft"))
            return BadRequest(text["Assignment.Error.InvalidInput"].Value);

        var schoolId = await AllowedChannels(actor, true, DateTime.UtcNow).Where(row => row.Id == channelId)
            .Select(row => row.SchoolId).SingleOrDefaultAsync(ct);
        if (!schoolId.HasValue) return NotFound();

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        // Share the school lock with assignment retirement, ownership transfer and year activation.
        if (!await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK, HOLDLOCK) WHERE Id = {schoolId}
            """).AnyAsync(ct)) return NotFound();
        var channel = await Context(channelId, actor, true, DateTime.UtcNow, ct);
        if (channel is null) return NotFound();
        if (!channel.Writable) return Conflict(text["Assignment.Error.ReadOnly"].Value);

        var now = publicationClock.UtcNow;
        var assignment = new EducationalAssignment
        {
            Id = Guid.NewGuid(), ChannelId = channelId, SchoolId = schoolId.Value,
            AcademicYearId = channel.YearId, SubjectId = channel.SubjectId, CreatedById = actor, CreatedAt = now
        };
        if (id.HasValue)
        {
            var existing = await db.Set<EducationalAssignment>().SingleOrDefaultAsync(row => row.Id == id && row.ChannelId == channelId, ct);
            if (existing is null) return NotFound();
            if (Convert.ToHexString(existing.Version) != input.Version)
                return Conflict(text["Assignment.Error.Changed"].Value);
            assignment = existing;
        }

        switch (input.Operation)
        {
            case "draft":
                if (assignment.Status != "Draft") return Conflict(text["Assignment.Error.EditDraftOnly"].Value);
                var maximum = input.MaximumScore ?? assignment.MaximumScore;
                if (!ValidScore(maximum, 0.01m, 10000m)) return BadRequest(text["Assignment.Error.MaximumScore"].Value);
                var title = input.Title?.Trim();
                var instructions = input.Instructions?.Trim();
                if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(instructions) ||
                    !TryDeadline(input.Deadline, out var dueAt) ||
                    input.SectionIds.Length is < 1 or > 100 ||
                    input.SectionIds.Distinct().Count() != input.SectionIds.Length)
                    return BadRequest(text["Assignment.Error.RequiredFields"].Value);

                var allowed = await Targets(channelId, ct);
                if (input.SectionIds.Any(id => !allowed.Any(target => target.Id == id)))
                    return BadRequest(text["Assignment.Error.ChannelSections"].Value);
                assignment.MaximumScore = maximum;
                assignment.Title = title;
                assignment.Instructions = instructions;
                assignment.DueAt = dueAt;
                if (!id.HasValue) db.Add(assignment);
                var current = id.HasValue
                    ? await db.Set<AssignmentSection>().Where(row => row.AssignmentId == assignment.Id).ToListAsync(ct)
                    : [];
                db.RemoveRange(current.Where(row => !input.SectionIds.Contains(row.SectionId)));
                db.AddRange(input.SectionIds.Where(id => current.All(row => row.SectionId != id)).Select(id =>
                    new AssignmentSection { AssignmentId = assignment.Id, ChannelId = channelId, SectionId = id }));
                break;

            case "publish":
                if (assignment.Status != "Draft") return Conflict(text["Assignment.Error.PublishDraftOnly"].Value);
                if (!await entitlements.CanPublishAssignment(actor, schoolId.Value, now, ct))
                    return StatusCode(403, text["Assignment.Error.PublishPermission"].Value);
                if (assignment.DueAt <= now) return BadRequest(text["Assignment.Error.Deadline"].Value);
                if (!await db.Set<AssignmentSection>().AnyAsync(row => row.AssignmentId == assignment.Id, ct))
                    return BadRequest(text["Assignment.Error.SectionRequired"].Value);
                assignment.Status = "Published";
                assignment.PublishedAt = now;
                await entitlements.RecordPublication("School", schoolId.Value, actor,
                    SubscriptionResourceKind.Assignment, assignment.Id, now, ct);
                break;

            case "close":
                if (assignment.Status != "Published") return Conflict(text["Assignment.Error.ClosePublishedOnly"].Value);
                assignment.Status = "Closed";
                assignment.ClosedAt = now;
                break;
        }

        assignment.UpdatedAt = now;
        // Mark the parent modified even when only the section links changed.
        if (id.HasValue) db.Entry(assignment).Property(row => row.UpdatedAt).IsModified = true;
        try
        {
            await db.SaveChangesAsync(ct);
            if (input.Operation == "publish") await notifications.Assignment(assignment, ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(text["Assignment.Error.Changed"].Value);
        }
        return RedirectToAction(nameof(EducationalAssignmentsController.Details), "EducationalAssignments", new { area = "", channelId, id = assignment.Id });
    }

    [Authorize(Roles = "Teacher")]
    [HttpGet("{id:guid}/submissions")]
    public async Task<IActionResult> Submissions(Guid channelId, Guid id, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        var now = DateTime.UtcNow;
        var assignment = await SubmissionAssignments(channelId, actor, true, now).SingleOrDefaultAsync(row => row.Id == id, ct);
        if (assignment is null) return NotFound();
        var items = await (from submission in ReadableSubmissions(channelId, id, actor, true, now)
                           join student in db.Set<StudentRecord>() on submission.StudentId equals student.Id
                           join account in db.Users on student.UserId equals account.Id
                           join evaluationRow in db.Set<AssignmentEvaluation>() on submission.Id equals evaluationRow.SubmissionId into evaluations
                           from evaluation in evaluations.DefaultIfEmpty()
                           orderby submission.SubmittedAt descending, submission.Id
                           select new SubmissionSummary(submission.Id, account.DisplayName, submission.SubmittedAt, submission.Late,
                               db.Set<SubmissionAttachment>().Count(file => file.SubmissionId == submission.Id),
                               evaluation == null ? null : evaluation.Score, evaluation == null ? null : evaluation.State,
                               evaluation == null ? null : evaluation.ReleasedAt,
                               evaluation != null && db.Set<AssignmentEvaluationAudit>().Any(a => a.EvaluationId == evaluation.Id && a.Action == "Corrected")))
            .ToListAsync(ct);
        // Authorized audience: students whose current placement is in a section this assignment targets. This is the same rule that
        // decides which students can see the assignment (TargetedToStudent / SchoolChannelAccess.StudentChannelSections), so the
        // missing list never relies on channel membership. A draft is not addressed to anyone yet.
        if (assignment.Status == "Draft") return View(new SubmissionRoster(assignment, items));
        var targets = await db.Set<AssignmentSection>().AsNoTracking()
            .Where(target => target.AssignmentId == id && target.ChannelId == channelId).Select(target => target.SectionId).ToListAsync(ct);
        var audience = (await access.StudentChannelSections(null, now, channelId).ToListAsync(ct))
            .Where(row => targets.Contains(row.SectionId)).Select(row => row.UserId).Distinct().ToList();
        var submitted = await ReadableSubmissions(channelId, id, actor, true, now).Select(row => row.StudentId).Distinct().ToListAsync(ct);
        var missing = await (from student in db.Set<StudentRecord>().AsNoTracking()
                             join account in db.Users.AsNoTracking() on student.UserId equals account.Id
                             where audience.Contains(account.Id) && !submitted.Contains(student.Id)
                             orderby account.DisplayName
                             select account.DisplayName ?? student.FullName).ToListAsync(ct);
        return View(new SubmissionRoster(assignment, items, missing, audience.Count));
    }

    [Authorize(Roles = "Teacher")]
    [HttpGet("{id:guid}/submissions/{submissionId:guid}")]
    public async Task<IActionResult> SubmissionReview(Guid channelId, Guid id, Guid submissionId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        var now = DateTime.UtcNow;
        var review = await (from submission in ReadableSubmissions(channelId, id, actor, true, now)
                            join student in db.Set<StudentRecord>() on submission.StudentId equals student.Id
                            join account in db.Users on student.UserId equals account.Id
                            where submission.Id == submissionId
                            join assignment in db.Set<EducationalAssignment>() on submission.AssignmentId equals assignment.Id
                            join evaluationRow in db.Set<AssignmentEvaluation>() on submission.Id equals evaluationRow.SubmissionId into evaluations
                            from evaluation in evaluations.DefaultIfEmpty()
                            select new { Submission = submission, account.DisplayName, Assignment = assignment, Evaluation = evaluation })
            .AsNoTracking().SingleOrDefaultAsync(ct);
        if (review is null) return NotFound();
        var writable = review.Assignment.Status != "Draft" &&
            (await Context(channelId, actor, true, now, ct)) is { Writable: true };
        var history = review.Evaluation is null ? [] : await EvaluationHistory(review.Evaluation.Id, ct);
        return View(new SubmissionReviewPage(channelId, review.DisplayName, review.Submission,
            await Attachments(review.Submission, ct), review.Assignment.MaximumScore, review.Evaluation, history, writable));
    }

    [Authorize(Roles = "Teacher")]
    [HttpPost("{id:guid}/submissions/{submissionId:guid}/evaluation")]
    public async Task<IActionResult> SaveEvaluation([FromRoute] Guid channelId, [FromRoute] Guid id,
        [FromRoute] Guid submissionId, [FromForm] EvaluationInput input, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        var school = await ReadableSubmissions(channelId, id, actor, true, DateTime.UtcNow)
            .Where(row => row.Id == submissionId).Select(row => (Guid?)row.SchoolId).SingleOrDefaultAsync(ct);
        if (school is null) return NotFound();

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK, HOLDLOCK) WHERE Id = {school}
            """).AnyAsync(ct)) return NotFound();

        var now = DateTimeOffset.UtcNow;
        if (!await ReadableSubmissions(channelId, id, actor, true, now.UtcDateTime).AnyAsync(row => row.Id == submissionId, ct))
            return NotFound();
        var assignment = await SubmissionAssignments(channelId, actor, true, now.UtcDateTime)
            .SingleAsync(row => row.Id == id, ct);
        var context = await Context(channelId, actor, true, now.UtcDateTime, ct);
        if (context is not { Writable: true } || assignment.Status == "Draft")
            return EvaluationError(409, text["Assignment.Error.EvaluationReadOnly"].Value);

        var evaluation = await db.Set<AssignmentEvaluation>().SingleOrDefaultAsync(row => row.SubmissionId == submissionId, ct);
        var version = evaluation is null ? "" : Convert.ToHexString(evaluation.Version);
        if (version != (input.Version ?? "")) return EvaluationConflict();
        if (!ModelState.IsValid || input.Operation is not ("save" or "release"))
            return EvaluationError(400, text["Assignment.Error.EvaluationInput"].Value);

        var audit = new AssignmentEvaluationAudit
        {
            Id = Guid.NewGuid(), ActorId = actor, OccurredAt = now,
            OldScore = evaluation?.Score, OldFeedback = evaluation?.Feedback, OldState = evaluation?.State
        };
        if (input.Operation == "release")
        {
            if (evaluation is not { State: "Draft" }) return EvaluationConflict();
            if (!input.Confirmed) return EvaluationError(400, text["Assignment.Error.ConfirmRelease"].Value);
            audit.Action = evaluation.ReleasedAt.HasValue ? "Corrected" : "Published";
            evaluation.ReleasedAt = now;
            evaluation.State = "Published";
        }
        else
        {
            var feedback = input.Feedback?.Trim();
            if (input.Score is not decimal score || !ValidScore(score, 0m, assignment.MaximumScore) ||
                string.IsNullOrWhiteSpace(feedback) || feedback.Length > 4000)
                return EvaluationError(400, text["Assignment.Error.ScoreAndFeedback"].Value);
            audit.Action = evaluation is null ? "Created" : "Edited";
            if (evaluation is null)
            {
                evaluation = new AssignmentEvaluation { Id = Guid.NewGuid(), SubmissionId = submissionId, CreatedAt = now };
                db.Add(evaluation);
            }
            evaluation.Score = score;
            evaluation.Feedback = feedback;
            evaluation.State = "Draft";
        }

        evaluation.EvaluatorId = actor;
        evaluation.UpdatedAt = now;
        audit.EvaluationId = evaluation.Id;
        audit.Revision = 1 + (await db.Set<AssignmentEvaluationAudit>().Where(row => row.EvaluationId == evaluation.Id)
            .MaxAsync(row => (int?)row.Revision, ct) ?? 0);
        audit.NewScore = evaluation.Score;
        audit.NewFeedback = evaluation.Feedback;
        audit.NewState = evaluation.State;
        db.Add(audit);
        try
        {
            await db.SaveChangesAsync(ct);
            if (input.Operation == "release")
            {
                var submission = await db.Set<AssignmentSubmission>().AsNoTracking().SingleAsync(row => row.Id == submissionId, ct);
                await notifications.Evaluation(assignment, submission, audit, ct);
            }
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException) { return EvaluationConflict(); }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return EvaluationConflict();
        }
        TempData["EvaluationMessage"] = input.Operation == "release"
            ? text["Assignment.Success.EvaluationPublished"].Value : text["Assignment.Success.EvaluationSaved"].Value;
        return RedirectToAction(nameof(SubmissionReview), "TeacherAssignments", new { area = "Teacher", channelId, id, submissionId });
    }

    private IQueryable<EducationalChannel> AllowedChannels(Guid actor, bool teacher, DateTime now)
    {
        var ids = teacher ? access.TeacherChannels(actor) : access.StudentChannels(actor, now);
        return db.Set<EducationalChannel>().Where(row => row.Kind == "School" && ids.Contains(row.Id) &&
            (teacher || row.Status == "Active"));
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

    private IQueryable<Guid> Students(Guid actor) =>
        db.Set<StudentRecord>().Where(row => row.UserId == actor).Select(row => row.Id);

    private IQueryable<EducationalAssignment> SubmissionAssignments(Guid channelId, Guid actor, bool teacher, DateTime now)
    {
        var channels = AllowedChannels(actor, teacher, now);
        var assignments = db.Set<EducationalAssignment>().AsNoTracking()
            .Where(row => row.ChannelId == channelId && channels.Any(channel => channel.Id == row.ChannelId));
        return teacher ? assignments : TargetedToStudent(assignments, actor, now).Where(row => row.Status != "Draft");
    }

    private IQueryable<AssignmentSubmission> ReadableSubmissions(Guid channelId, Guid id, Guid actor, bool teacher, DateTime now)
    {
        var assignments = SubmissionAssignments(channelId, actor, teacher, now);
        var submissions = db.Set<AssignmentSubmission>().AsNoTracking().Where(row => row.AssignmentId == id &&
            assignments.Any(assignment => assignment.Id == row.AssignmentId));
        return teacher ? submissions : submissions.Where(row => Students(actor).Contains(row.StudentId));
    }

    private Task<List<AttachmentInfo>> Attachments(AssignmentSubmission? submission, CancellationToken ct) =>
        submission is null ? Task.FromResult(new List<AttachmentInfo>()) : db.Set<SubmissionAttachment>()
            .Where(file => file.SubmissionId == submission.Id && file.StudentId == submission.StudentId)
            .OrderBy(file => file.DisplayName).ThenBy(file => file.Id)
            .Select(file => new AttachmentInfo(file.Id, file.DisplayName, file.Size)).ToListAsync(ct);

    private Task<List<EvaluationRevision>> EvaluationHistory(Guid evaluationId, CancellationToken ct) =>
        (from audit in db.Set<AssignmentEvaluationAudit>()
         join account in db.Users on audit.ActorId equals account.Id
         where audit.EvaluationId == evaluationId
         orderby audit.Revision descending
         select new EvaluationRevision(audit, account.DisplayName)).AsNoTracking().ToListAsync(ct);

    private static bool ValidScore(decimal score, decimal minimum, decimal maximum) =>
        score >= minimum && score <= maximum && decimal.Round(score, 2) == score;

    private IActionResult EvaluationConflict() =>
        EvaluationError(409, Orbit.Web.ServerText.Say("تغيّر التقييم. أعد تحميل الصفحة قبل المحاولة مجددًا.", "The evaluation changed. Reload the page before trying again."));

    private IActionResult EvaluationError(int status, string message)
    {
        Response.StatusCode = status;
        return View("EvaluationError", message);
    }

}
