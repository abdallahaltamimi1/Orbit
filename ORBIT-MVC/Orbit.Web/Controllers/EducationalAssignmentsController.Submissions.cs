using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Orbit.Web.Data;
using Orbit.Web.Models;

namespace Orbit.Web.Controllers;

public sealed partial class EducationalAssignmentsController
{
    [Authorize(Roles = "Student")]
    [HttpGet("submissions/mine")]
    public async Task<IActionResult> MySubmissions(Guid channelId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Challenge();
        // The list of the assignments shows the own submissions and results too, so old links lead there.
        return await Context(channelId, actor, false, DateTime.UtcNow, ct) is null ? NotFound() : RedirectToAction(nameof(Index), new { channelId });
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
        var attachments = await Attachments(current, ct);
        return View(new SubmissionPage(assignment, current, attachments, writable, options.Value, result, await WorkOf(assignment, current, attachments.Count > 0, ct)));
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
        // The setting says how this assignment is answered. Without one it is a text with files.
        var setting = await SettingOf(id, ct);
        var questions = AssignmentQuestions.Read(setting?.QuestionsJson);
        var answers = AssignmentQuestions.AcceptAnswers(questions, input.Answers);
        if (setting is { AcceptsText: false }) text = null;
        if (answers is null)
            ModelState.AddModelError(nameof(input.Answers), ServerText.Say("تحقق من إجابات الأسئلة.", "Check your answers to the assignment questions."));
        if (setting is null && string.IsNullOrWhiteSpace(text))
            ModelState.AddModelError(nameof(input.Text), ServerText.Say("اكتب إجابتك.", "Enter your answer."));
        if (text?.Length > 8000) ModelState.AddModelError(nameof(input.Text), FormValidation.Length(8000));
        if (setting is { AcceptsFiles: false } && input.Files.Count > 0)
            ModelState.AddModelError(nameof(input.Files), ServerText.Say("لا يقبل هذا الواجب مرفقات.", "This assignment does not accept files."));
        if (input.Files.Count > limits.FileCount || input.Files.Sum(file => file.Length) > limits.TotalBytes)
            ModelState.AddModelError(nameof(input.Files), ServerText.Say("تجاوزت المرفقات العدد أو الحجم المسموح.", "The files exceed the count or total size limit."));
        if (input.Remove.Length > 10 || input.Remove.Distinct().Count() != input.Remove.Length)
            ModelState.AddModelError(nameof(input.Remove), ServerText.Say("تحقق من المرفقات المحددة للحذف.", "Check the files selected for removal."));
        if (!ModelState.IsValid || answers is null)
            return SubmissionError(400, Orbit.Web.ServerText.Say("تحقق من نص التسليم وحدود المرفقات.", "Check the submission text and the attachment limits."));
        var uploads = new List<SubmissionAttachment>();
        foreach (var file in input.Files)
        {
            var upload = await SubmissionUploads.Read(file, limits, ct);
            if (upload is null)
            {
                var reason = ServerText.Say("صيغة المرفق أو حجمه غير مسموح به.", "The attachment format or size is not allowed.");
                ModelState.AddModelError(nameof(input.Files), reason);
                return SubmissionError(400, reason);
            }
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

        if (setting is not null)
        {
            text = AssignmentQuestions.SubmissionText(text, questions, answers, retained.Count + uploads.Count > 0, OrbitCulture.Code == "ar");
            if (text.Length == 0) return SubmissionError(400, Orbit.Web.ServerText.Say("أجب عن سؤال واحد على الأقل، أو اكتب إجابتك، أو أرفق ملفًا.", "Answer at least one question, write your answer, or attach a file."));
        }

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
        if (questions.Count > 0)
        {
            var stored = await db.Set<SubmissionAnswerSet>().SingleOrDefaultAsync(row => row.SubmissionId == current.Id, ct);
            if (stored is null) db.Add(stored = new SubmissionAnswerSet { SubmissionId = current.Id });
            var written = AssignmentQuestions.WriteAnswers(answers);
            changed |= stored.AnswersJson != written;
            stored.AnswersJson = written;
        }
        current.Text = text!;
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
        // The page sends the form in the background and shows the reason beside it. Without scripts it is a page of its own.
        return Request.Headers.XRequestedWith == "XMLHttpRequest" ? Content(message, "text/plain; charset=utf-8") : View("SubmissionError", message);
    }

    public sealed class SubmissionInput
    {
        public string? Text { get; set; }
        public string? Version { get; set; }
        public List<IFormFile> Files { get; set; } = [];
        public Guid[] Remove { get; set; } = [];
        /// <summary>The answers to the questions, by the id of the question.</summary>
        public Dictionary<string, string?> Answers { get; set; } = [];
    }

    public sealed record AttachmentInfo(Guid Id, string DisplayName, int Size);
    public sealed record SubmissionPage(EducationalAssignment Assignment, AssignmentSubmission? Submission,
        List<AttachmentInfo> Attachments, bool Writable, SubmissionUploadLimits Limits, ReleasedResult? Result, AssignmentWork? Work = null)
    {
        /// <summary>A teacher looks at the page of a student. Nothing can be sent from it.</summary>
        public bool Preview { get; init; }
    }
    public sealed record SubmissionSummary(Guid Id, string Name, DateTimeOffset SubmittedAt, bool Late, int AttachmentCount, decimal? Score, string? State, DateTimeOffset? ReleasedAt, bool Corrected);
    /// <param name="NotSubmitted">Authorized students (placed in a section the assignment targets) with no submission; null for a draft.</param>
    /// <param name="Expected">How many students the assignment is addressed to; null for a draft.</param>
    public sealed record SubmissionRoster(EducationalAssignment Assignment, List<SubmissionSummary> Items, List<string>? NotSubmitted = null, int? Expected = null);
    public sealed record SubmissionReviewPage(Guid ChannelId, string Name, AssignmentSubmission Submission, List<AttachmentInfo> Attachments,
        decimal MaximumScore, AssignmentEvaluation? Evaluation, List<EvaluationRevision> History, bool CanEvaluate)
    {
        public string Title { get; init; } = "";
        /// <summary>The next submission nobody has marked yet.</summary>
        public Guid? Next { get; init; }
        public string? Rubric { get; init; }
        /// <summary>The questions with the key and the student's answers. Null for an assignment without questions.</summary>
        public IReadOnlyList<MarkedAnswer>? Answers { get; init; }
        /// <summary>The student's own words beside the answers.</summary>
        public string? OwnText { get; init; }
    }
}

