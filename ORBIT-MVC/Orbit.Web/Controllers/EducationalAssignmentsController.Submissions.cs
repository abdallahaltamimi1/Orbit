using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

public sealed partial class EducationalAssignmentsController
{
    [Authorize(Roles = "Student")]
    [HttpGet("submissions/mine")]
    public async Task<IActionResult> MySubmissions(Guid channelId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        var now = DateTime.UtcNow;
        if (await Context(channelId, actor, false, now, ct) is null) return NotFound();
        var items = await (from assignment in SubmissionAssignments(channelId, actor, false, now)
                           join submission in db.Set<AssignmentSubmission>() on assignment.Id equals submission.AssignmentId
                           where Students(actor).Contains(submission.StudentId)
                           join evaluationRow in db.Set<AssignmentEvaluation>() on submission.Id equals evaluationRow.SubmissionId into evaluations
                           from evaluation in evaluations.DefaultIfEmpty()
                           orderby submission.SubmittedAt descending
                           select new MySubmission(assignment.Id, assignment.Title, submission.SubmittedAt, submission.Late))
            .ToListAsync(ct);
        ViewData["ChannelId"] = channelId;
        return View(items);
    }

    [Authorize(Roles = "Student")]
    [HttpGet("{id:guid}/submission")]
    public async Task<IActionResult> Submission(Guid channelId, Guid id, [FromServices] IOptions<SubmissionUploadLimits> options,
        CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        var now = DateTimeOffset.UtcNow;
        var assignment = await SubmissionAssignments(channelId, actor, false, now.UtcDateTime)
            .SingleOrDefaultAsync(row => row.Id == id, ct);
        if (assignment is null) return NotFound();
        var current = await ReadableSubmissions(channelId, id, actor, false, now.UtcDateTime).SingleOrDefaultAsync(ct);
        if (current is null && assignment.Status != "Published") return NotFound();
        var writable = assignment.Status == "Published" && (current is null || CanEditSubmission(now, assignment.DueAt)) &&
            await IsActive(assignment, ct);
        var result = current is null ? null : await ReleasedEvaluation(channelId, id, actor, now.UtcDateTime, ct);
        return View(new SubmissionPage(assignment, current, await Attachments(current, ct), writable, options.Value, result));
    }

    [Authorize(Roles = "Student")]
    [HttpPost("{id:guid}/submission")]
    [ServiceFilter(typeof(SubmissionRequestLimit), Order = 900)]
    public async Task<IActionResult> SaveSubmission([FromRoute] Guid channelId, [FromRoute] Guid id,
        [FromForm] SubmissionInput input, [FromServices] IOptions<SubmissionUploadLimits> options, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        var schoolId = await SubmissionAssignments(channelId, actor, false, DateTime.UtcNow)
            .Where(row => row.Id == id).Select(row => (Guid?)row.SchoolId).SingleOrDefaultAsync(ct);
        if (schoolId is null) return NotFound();

        var text = input.Text?.Trim();
        var limits = options.Value;
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(text) || text.Length > 8000 ||
            input.Files.Count > limits.FileCount || input.Files.Sum(file => file.Length) > limits.TotalBytes ||
            input.Remove.Length > 10 || input.Remove.Distinct().Count() != input.Remove.Length)
            return SubmissionError(400, Orbit.Web.ServerText.Say("تحقق من نص التسليم وحدود المرفقات.", "Check the submission text and the attachment limits."));
        var uploads = new List<SubmissionAttachment>();
        foreach (var file in input.Files)
        {
            var upload = await SubmissionUploads.Read(file, limits, ct);
            if (upload is null) return SubmissionError(400, Orbit.Web.ServerText.Say("صيغة المرفق أو حجمه غير مسموح به.", "The attachment format or size is not allowed."));
            uploads.Add(upload);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK, HOLDLOCK) WHERE Id = {schoolId}
            """).AnyAsync(ct)) return NotFound();

        var assignment = await SubmissionAssignments(channelId, actor, false, DateTime.UtcNow)
            .SingleOrDefaultAsync(row => row.Id == id, ct);
        if (assignment is null) return NotFound();
        if (assignment.Status != "Published" || !await IsActive(assignment, ct))
            return SubmissionError(409, Orbit.Web.ServerText.Say("التسليم غير متاح لهذا الواجب.", "Submission is not available for this assignment."));
        var student = await Students(actor).SingleAsync(ct);
        var current = await db.Set<AssignmentSubmission>().SingleOrDefaultAsync(
            row => row.AssignmentId == id && row.StudentId == student, ct);
        var version = current is null ? "" : Convert.ToHexString(current.Version);
        if (version != (input.Version ?? "")) return StaleSubmission();

        var attachments = await Attachments(current, ct);
        if (input.Remove.Any(key => attachments.All(file => file.Id != key)))
            return SubmissionError(400, Orbit.Web.ServerText.Say("أحد المرفقات المحددة غير صالح.", "One of the selected attachments is not valid."));
        var retained = attachments.Where(file => !input.Remove.Contains(file.Id)).ToList();
        if (retained.Count + uploads.Count > limits.FileCount ||
            retained.Sum(file => file.Size) + uploads.Sum(file => file.Size) > limits.TotalBytes)
            return SubmissionError(400, Orbit.Web.ServerText.Say("تجاوزت المرفقات العدد أو الحجم الإجمالي المسموح به.", "The attachments exceed the allowed number or total size."));

        var storageDelta = uploads.Sum(file => (long)file.Size) -
            attachments.Where(file => input.Remove.Contains(file.Id)).Sum(file => (long)file.Size);
        if (!await entitlements.CanUploadFile("Student", actor, storageDelta, DateTimeOffset.UtcNow, ct))
            return SubmissionError(400, Orbit.Web.ServerText.Say("تجاوزت مساحة التخزين المتاحة لحسابك.", "You have exceeded the storage available to your account."));

        var now = DateTimeOffset.UtcNow;
        if (current is null)
        {
            current = new AssignmentSubmission
            {
                Id = Guid.NewGuid(), AssignmentId = id, StudentId = student, SchoolId = assignment.SchoolId,
                AcademicYearId = assignment.AcademicYearId, SubmittedAt = now, Late = now > assignment.DueAt
            };
            db.Add(current);
        }
        else
        {
            if (!CanEditSubmission(now, assignment.DueAt))
                return SubmissionError(409, Orbit.Web.ServerText.Say("انتهى الموعد المسموح لتعديل التسليم.", "The time allowed for editing the submission has ended."));
            db.Entry(current).Property(row => row.UpdatedAt).IsModified = true;
        }
        var changed = current.Text != text || uploads.Count > 0 || input.Remove.Length > 0;
        current.Text = text;
        current.UpdatedAt = now;
        foreach (var file in attachments.Where(file => input.Remove.Contains(file.Id)))
            db.Remove(new SubmissionAttachment { Id = file.Id, SubmissionId = current.Id, StudentId = student });
        foreach (var file in uploads)
        {
            file.SubmissionId = current.Id;
            file.StudentId = student;
            db.Add(file);
        }
        try
        {
            await db.SaveChangesAsync(ct);
            if (changed) await notifications.Submission(assignment, current, ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException) { return StaleSubmission(); }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return StaleSubmission();
        }
        return RedirectToAction(nameof(Submission), new { channelId, id });
    }

    [HttpGet("{id:guid}/submissions/{submissionId:guid}/attachments/{fileId:guid}")]
    public async Task<IActionResult> Download(Guid channelId, Guid id, Guid submissionId, Guid fileId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        var files = from submission in ReadableSubmissions(channelId, id, actor, User.IsInRole("Teacher"), DateTime.UtcNow)
                    join attachment in db.Set<SubmissionAttachment>() on submission.Id equals attachment.SubmissionId
                    where submission.Id == submissionId && attachment.Id == fileId &&
                        submission.StudentId == attachment.StudentId
                    select new { attachment.DisplayName, attachment.Size, attachment.Content };
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = files.CreateDbCommand();
            await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess | CommandBehavior.SingleRow, ct);
            if (!await reader.ReadAsync(ct)) return NotFound();
            var disposition = new ContentDispositionHeaderValue("attachment");
            disposition.SetHttpFileName(reader.GetString(0));
            Response.Headers.ContentDisposition = disposition.ToString();
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
            Response.Headers.CacheControl = "no-store";
            Response.ContentType = "application/octet-stream";
            Response.ContentLength = reader.GetInt32(1);
            await using var content = reader.GetStream(2);
            await content.CopyToAsync(Response.Body, ct);
            return new EmptyResult();
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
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

    private Task<bool> IsActive(EducationalAssignment assignment, CancellationToken ct) =>
        db.Set<AcademicYear>().AnyAsync(year => year.Id == assignment.AcademicYearId &&
            year.SchoolId == assignment.SchoolId && year.Status == "Active", ct);

    private Task<List<AttachmentInfo>> Attachments(AssignmentSubmission? submission, CancellationToken ct) =>
        submission is null ? Task.FromResult(new List<AttachmentInfo>()) : db.Set<SubmissionAttachment>()
            .Where(file => file.SubmissionId == submission.Id && file.StudentId == submission.StudentId)
            .OrderBy(file => file.DisplayName).ThenBy(file => file.Id)
            .Select(file => new AttachmentInfo(file.Id, file.DisplayName, file.Size)).ToListAsync(ct);

    private static bool CanEditSubmission(DateTimeOffset now, DateTimeOffset deadline) => now < deadline;

    private IActionResult StaleSubmission() => SubmissionError(409, Orbit.Web.ServerText.Say("تغيّر التسليم. أعد تحميل الصفحة وحاول مجددًا.", "The submission changed. Reload the page and try again."));
    private IActionResult SubmissionError(int status, string message)
    {
        Response.StatusCode = status;
        return View("SubmissionError", message);
    }

    public sealed class SubmissionInput
    {
        public string? Text { get; set; }
        public string? Version { get; set; }
        public List<IFormFile> Files { get; set; } = [];
        public Guid[] Remove { get; set; } = [];
    }

    public sealed record AttachmentInfo(Guid Id, string DisplayName, int Size);
    public sealed record SubmissionPage(EducationalAssignment Assignment, AssignmentSubmission? Submission,
        List<AttachmentInfo> Attachments, bool Writable, SubmissionUploadLimits Limits, ReleasedResult? Result);
    public sealed record MySubmission(Guid AssignmentId, string Title, DateTimeOffset SubmittedAt, bool Late);
    public sealed record SubmissionSummary(Guid Id, string Name, DateTimeOffset SubmittedAt, bool Late, int AttachmentCount, decimal? Score, string? State, DateTimeOffset? ReleasedAt, bool Corrected);
    /// <param name="NotSubmitted">Authorized students (placed in a section the assignment targets) with no submission; null for a draft.</param>
    /// <param name="Expected">How many students the assignment is addressed to; null for a draft.</param>
    public sealed record SubmissionRoster(EducationalAssignment Assignment, List<SubmissionSummary> Items, List<string>? NotSubmitted = null, int? Expected = null);
    public sealed record SubmissionReviewPage(Guid ChannelId, string Name, AssignmentSubmission Submission, List<AttachmentInfo> Attachments,
        decimal MaximumScore, AssignmentEvaluation? Evaluation, List<EvaluationRevision> History, bool CanEvaluate);
}

