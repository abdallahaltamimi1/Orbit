using Microsoft.AspNetCore.Authorization;
using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

[Authorize(Roles = "Teacher,Student")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class LessonResourcesController(OrbitIdentityContext db, DbContextOptions<OrbitIdentityContext> options,
    UserManager<OrbitUser> users, SchoolChannelAccess channelAccess,
    IOptions<SubmissionUploadLimits> uploadOptions) : Controller
{
    private async Task<bool> Ready(CancellationToken ct) =>
        await LessonPlannerAvailability.IsReady(db, options, ct) &&
        await LessonPlannerPhaseTwoAvailability.IsReady(db, ct);

    [Authorize(Roles = "Teacher")]
    [HttpPost("/lesson-planner/{planId:guid}/resources")]
    [ServiceFilter(typeof(SubmissionRequestLimit), Order = 900)]
    public async Task<IActionResult> Upload(Guid planId, List<IFormFile> files, CancellationToken ct)
    {
        if (!await Ready(ct)) return StatusCode(503);
        var teacher = await users.GetUserAsync(User);
        if (teacher is not { AccountStatus: "Active" }) return Forbid();
        if (!await OwnPlan(planId, teacher.Id).AnyAsync(ct)) return NotFound();
        var limits = uploadOptions.Value;
        if (files.Count is 0 || files.Count > limits.FileCount || files.Sum(file => file.Length) > limits.TotalBytes)
            return BadRequest(Orbit.Web.ServerText.Say("تحقق من عدد المرفقات وحجمها.", "Check the number and size of the attachments."));
        var added = new List<LessonPlanResource>();
        foreach (var file in files)
        {
            var upload = await SubmissionUploads.Read(file, limits, ct);
            if (upload is null) return BadRequest(Orbit.Web.ServerText.Say("صيغة المرفق أو حجمه غير مسموح به.", "The attachment format or size is not allowed."));
            added.Add(new LessonPlanResource
            {
                Id = Guid.NewGuid(), LessonPlanId = planId, DisplayName = upload.DisplayName,
                ContentType = upload.ContentType, Size = upload.Size, Content = upload.Content,
                UploadedAt = DateTimeOffset.UtcNow
            });
        }
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.LessonPlans WITH (UPDLOCK, HOLDLOCK)
            WHERE Id={planId} AND TeacherId={teacher.Id} AND DeletedAt IS NULL
            """).AnyAsync(ct)) return NotFound();
        var current = await db.Set<LessonPlanResource>().Where(row => row.LessonPlanId == planId)
            .Select(row => row.Size).ToListAsync(ct);
        if (current.Count + added.Count > limits.FileCount || current.Sum() + added.Sum(file => file.Size) > limits.TotalBytes)
            return BadRequest(Orbit.Web.ServerText.Say("تجاوزت حدود موارد التحضير.", "The lesson resource limits were exceeded."));
        db.AddRange(added);
        try { await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); }
        catch (DbUpdateException) { return Conflict(Orbit.Web.ServerText.Say("تعذّر حفظ الموارد. أعد المحاولة.", "The resources could not be saved. Try again.")); }
        return Redirect($"/lesson-planner/{planId}");
    }

    [Authorize(Roles = "Teacher")]
    [HttpPost("/lesson-planner/{planId:guid}/resources/{resourceId:guid}/delete")]
    public async Task<IActionResult> Delete(Guid planId, Guid resourceId, bool confirmed, CancellationToken ct)
    {
        if (!await Ready(ct)) return StatusCode(503);
        var teacher = await users.GetUserAsync(User);
        if (teacher is not { AccountStatus: "Active" }) return Forbid();
        if (!confirmed) return BadRequest(Orbit.Web.ServerText.Say("أكّد حذف المورد.", "Confirm deleting the resource."));
        if (!await OwnPlan(planId, teacher.Id).AnyAsync(ct)) return NotFound();
        var row = await db.Set<LessonPlanResource>()
            .SingleOrDefaultAsync(file => file.Id == resourceId && file.LessonPlanId == planId, ct);
        if (row is null) return NotFound();
        db.Remove(row);
        await db.SaveChangesAsync(ct);
        return Redirect($"/lesson-planner/{planId}");
    }

    [Authorize(Roles = "Teacher")]
    [HttpGet("/lesson-planner/{planId:guid}/resources/{resourceId:guid}")]
    public async Task<IActionResult> TeacherFile(Guid planId, Guid resourceId, bool inline, CancellationToken ct)
    {
        if (!await Ready(ct)) return StatusCode(503);
        var teacher = await users.GetUserAsync(User);
        if (teacher is not { AccountStatus: "Active" }) return Forbid();
        var file = await (from plan in OwnPlan(planId, teacher.Id).AsNoTracking()
                          join resource in db.Set<LessonPlanResource>().AsNoTracking() on plan.Id equals resource.LessonPlanId
                          where resource.Id == resourceId
                          select resource).SingleOrDefaultAsync(ct);
        return file is null ? NotFound() : Send(file, inline);
    }

    [Authorize(Roles = "Student")]
    [HttpGet("/lesson-planner/shared/{shareId:guid}/resources/{resourceId:guid}")]
    public async Task<IActionResult> StudentFile(Guid shareId, Guid resourceId, bool inline, CancellationToken ct)
    {
        if (!await Ready(ct)) return StatusCode(503);
        var student = await users.GetUserAsync(User);
        if (student is not { AccountStatus: "Active" }) return Forbid();
        var eligible = channelAccess.StudentChannels(student.Id, DateTime.UtcNow);
        var file = await (from share in db.Set<LessonPlanShare>().AsNoTracking()
                          join plan in db.Set<LessonPlan>().AsNoTracking() on share.LessonPlanId equals plan.Id
                          join channel in db.Set<EducationalChannel>().AsNoTracking() on share.ChannelId equals channel.Id
                          join resource in db.Set<LessonPlanResource>().AsNoTracking() on plan.Id equals resource.LessonPlanId
                          where share.Id == shareId && resource.Id == resourceId && share.RevokedAt == null &&
                              plan.Status == "Ready" && plan.DeletedAt == null && channel.Kind == "School" &&
                              channel.Status == "Active" && channel.AcademicYearId != null &&
                              db.Set<AcademicYear>().Any(year => year.Id == channel.AcademicYearId &&
                                  year.SchoolId == channel.SchoolId && year.Status == "Active") &&
                              eligible.Contains(channel.Id)
                          select resource).SingleOrDefaultAsync(ct);
        return file is null ? NotFound() : Send(file, inline);
    }

    private IQueryable<LessonPlan> OwnPlan(Guid id, Guid teacherId) => db.Set<LessonPlan>()
        .Where(row => row.Id == id && row.TeacherId == teacherId && row.DeletedAt == null);

    private IActionResult Send(LessonPlanResource file, bool inline)
    {
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        Response.Headers.CacheControl = "no-store";
        return inline ? File(file.Content, file.ContentType) :
            File(file.Content, "application/octet-stream", file.DisplayName);
    }

    public sealed record ResourceItem(Guid Id, string DisplayName, int Size);
}
