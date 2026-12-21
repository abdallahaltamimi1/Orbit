using System.Data;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Areas.Teacher.Models.TeacherLearning;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.Teacher.Controllers;

[Area("Teacher")]
[Authorize(Roles = "Teacher")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("lesson-planner")]
public sealed class LessonPlansController(OrbitIdentityContext db, DbContextOptions<OrbitIdentityContext> options,
    UserManager<OrbitUser> users, SchoolChannelAccess channelAccess, SubscriptionEntitlements entitlements) : Controller
{
    private Task<bool> SchemaReady(CancellationToken ct) => LessonPlannerAvailability.IsReady(db, options, ct);

    private IActionResult Unavailable()
    {
        Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        return View("Unavailable");
    }

    private async Task<OrbitUser?> CurrentTeacher() =>
        (await users.GetUserAsync(User)) is { AccountStatus: "Active" } teacher ? teacher : null;

    [HttpGet("")]
    [HttpGet("lesson-planner.html")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (!await SchemaReady(ct)) return Unavailable();
        var teacher = await CurrentTeacher();
        if (teacher is null) return Forbid();
        var plans = await db.Set<LessonPlan>().AsNoTracking()
            .Where(row => row.TeacherId == teacher.Id && row.DeletedAt == null)
            .OrderByDescending(row => row.UpdatedAt).ThenByDescending(row => row.Id).ToListAsync(ct);
        return View(plans.Select(row => new LessonPlanListItem(row.Id, row.Title, row.Subject,
            row.Topic, row.Status, row.UpdatedAt, Convert.ToHexString(row.Version))).ToList());
    }

    [HttpGet("new")]
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        if (!await SchemaReady(ct)) return Unavailable();
        var teacher = await CurrentTeacher();
        if (teacher is null) return Forbid();
        return View("Editor", new LessonPlanEditor(null,
            LessonPlannerManualMapping.New(new LessonPlanInput()), await AssignmentOptions(teacher.Id, ct)));
    }

    [HttpGet("{id:guid}/edit")]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        if (!await SchemaReady(ct)) return Unavailable();
        var teacher = await CurrentTeacher();
        if (teacher is null) return Forbid();
        var plan = await OwnPlan(id, teacher.Id).AsNoTracking().SingleOrDefaultAsync(ct);
        if (plan is null) return NotFound();
        var input = new LessonPlanInput
        {
            Title = plan.Title, Subject = plan.Subject, Topic = plan.Topic, GradeLevel = plan.GradeLevel,
            DurationMinutes = plan.DurationMinutes, Objectives = plan.Objectives, Strategies = plan.Strategies,
            Activities = plan.Activities, Materials = plan.Materials, Assessment = plan.Assessment,
            Worksheet = plan.Worksheet, AnswerKey = plan.AnswerKey, VideoLinks = plan.VideoLinks,
            TeachingAssignmentId = plan.TeachingAssignmentId, Status = plan.Status,
            Version = Convert.ToHexString(plan.Version)
        };
        return View("Editor", new LessonPlanEditor(id,
            LessonPlannerManualMapping.Read(plan, input), await AssignmentOptions(teacher.Id, ct)));
    }

    [HttpPost("save")]
    [HttpPost("{id:guid}/save")]
    public async Task<IActionResult> Save(Guid? id, LessonPlanInput input, CancellationToken ct)
    {
        if (!await SchemaReady(ct)) return Unavailable();
        var teacher = await CurrentTeacher();
        if (teacher is null) return Forbid();
        if (!ModelState.IsValid || input.Status is not ("Draft" or "Ready"))
            return BadRequest(Say("راجع حقول التحضير.", "Check the lesson plan fields (required fields, and stage minutes that add up to each session)."));

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await entitlements.GetOrCreateForUpdate("Teacher", teacher.Id, ct);
        var personal = await entitlements.PersonalTeacher(teacher.Id, DateTimeOffset.UtcNow, ct);
        if (personal is null || !personal.Allows(SubscriptionFeature.Planning)) return Forbid();
        LessonPlan plan;
        if (id.HasValue)
        {
            plan = await OwnPlan(id.Value, teacher.Id).SingleOrDefaultAsync(ct) ?? null!;
            if (plan is null) return NotFound();
            if (!ValidVersion(input.Version, plan.Version)) return Conflict(Say("تغيّر التحضير. أعد تحميل الصفحة.", "The lesson plan changed. Reload the page."));
        }
        else
        {
            plan = new LessonPlan { Id = Guid.NewGuid(), TeacherId = teacher.Id,
                CreatedAt = DateTimeOffset.UtcNow };
            db.Add(plan);
        }

        // An expired assignment remains an optional historical reference on an existing draft.
        if (input.TeachingAssignmentId != plan.TeachingAssignmentId && input.TeachingAssignmentId.HasValue &&
            !(await channelAccess.Assignments(teacher.Id, ct)).Any(row => row.Id == input.TeachingAssignmentId.Value))
            return BadRequest(Say("التكليف التدريسي غير متاح لك حاليًا.", "This teaching assignment is not available to you now."));

        if (input.TeachingAssignmentId.HasValue)
        {
            var schoolId = (await channelAccess.Assignments(teacher.Id, ct))
                .Where(row => row.Id == input.TeachingAssignmentId.Value)
                .Select(row => (Guid?)row.SchoolId).SingleOrDefault();
            if (!schoolId.HasValue) return Forbid();
            await entitlements.GetOrCreateForUpdate("School", schoolId.Value, ct);
            var schoolPlan = await entitlements.SchoolTeacher(teacher.Id, schoolId.Value,
                DateTimeOffset.UtcNow, ct);
            if (schoolPlan is null || !schoolPlan.Allows(SubscriptionFeature.Planning)) return Forbid();
        }

        var revokeShares = plan.Status == "Ready" && input.Status == "Draft";
        var now = DateTimeOffset.UtcNow;
        plan.TeachingAssignmentId = input.TeachingAssignmentId;
        plan.Title = input.Title.Trim();
        plan.Subject = input.Subject.Trim();
        plan.Topic = input.Topic.Trim();
        plan.GradeLevel = input.GradeLevel.Trim();
        plan.DurationMinutes = input.DurationMinutes;
        plan.Objectives = input.Objectives.Trim();
        plan.Strategies = input.Strategies.Trim();
        plan.Activities = input.Activities.Trim();
        plan.Materials = Clean(input.Materials);
        plan.Assessment = Clean(input.Assessment);
        plan.Worksheet = Clean(input.Worksheet);
        plan.AnswerKey = Clean(input.AnswerKey);
        plan.VideoLinks = Clean(input.VideoLinks);
        LessonPlannerManualMapping.Write(input, plan);
        plan.Status = input.Status;
        plan.UpdatedAt = now;
        if (revokeShares)
        {
            var activeShares = await db.Set<LessonPlanShare>()
                .Where(row => row.LessonPlanId == plan.Id && row.RevokedAt == null).ToListAsync(ct);
            foreach (var share in activeShares) share.RevokedAt = now;
        }
        try { await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(Say("تغيّر التحضير. أعد تحميل الصفحة.", "The lesson plan changed. Reload the page.")); }
        catch (DbUpdateException) { return Conflict(Say("تعذّر حفظ التحضير. أعد تحميل الصفحة.", "The lesson plan could not be saved. Reload the page.")); }
        return RedirectToAction(nameof(Preview), new { id = plan.Id });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Preview(Guid id, CancellationToken ct)
    {
        if (!await SchemaReady(ct)) return Unavailable();
        var teacher = await CurrentTeacher();
        if (teacher is null) return Forbid();
        var plan = await OwnPlan(id, teacher.Id).AsNoTracking().SingleOrDefaultAsync(ct);
        if (plan is null) return NotFound();
        var shares = await db.Set<LessonPlanShare>().AsNoTracking()
            .Where(row => row.LessonPlanId == id && row.RevokedAt == null)
            .Join(db.Set<EducationalChannel>(), share => share.ChannelId, channel => channel.Id,
                (share, channel) => new { share, channel })
            .OrderBy(row => row.channel.NameAr ?? row.channel.NameEn).ToListAsync(ct);
        var eligible = await EligibleChannels(teacher.Id).AsNoTracking().ToListAsync(ct);
        var resources = await LessonPlannerPhaseTwoAvailability.IsReady(db, ct)
            ? await db.Set<LessonPlanResource>().AsNoTracking().Where(row => row.LessonPlanId == id)
                .OrderBy(row => row.UploadedAt)
                .Select(row => new Orbit.Web.Controllers.LessonResourcesController.ResourceItem(row.Id, row.DisplayName, row.Size))
                .ToListAsync(ct)
            : [];
        return View(new LessonPlanPreview(plan.Id, plan.Title, plan.Subject, plan.Topic,
            plan.GradeLevel, plan.DurationMinutes, plan.Objectives, plan.Strategies,
            plan.Activities, plan.Materials, plan.Assessment, plan.Status,
            Convert.ToHexString(plan.Version),
            eligible.Select(row => new LessonPlanChannelOption(row.Id, row.NameAr ?? row.NameEn)).ToList(),
            shares.Select(row => new LessonPlanShareItem(row.share.Id, row.channel.Id,
                row.channel.NameAr ?? row.channel.NameEn, Convert.ToHexString(row.share.Version))).ToList(), true,
            resources, null, plan.Worksheet, plan.AnswerKey, plan.VideoLinks,
            LessonPlannerManualMapping.Preview(plan, true)));
    }

    [HttpPost("{id:guid}/duplicate")]
    public async Task<IActionResult> Duplicate(Guid id, string version, CancellationToken ct)
    {
        if (!await SchemaReady(ct)) return Unavailable();
        var teacher = await CurrentTeacher();
        if (teacher is null) return Forbid();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await entitlements.GetOrCreateForUpdate("Teacher", teacher.Id, ct);
        var personal = await entitlements.PersonalTeacher(teacher.Id, DateTimeOffset.UtcNow, ct);
        if (personal is null || !personal.Allows(SubscriptionFeature.Productivity)) return Forbid();
        var source = await OwnPlan(id, teacher.Id).AsNoTracking().SingleOrDefaultAsync(ct);
        if (source is null) return NotFound();
        if (!ValidVersion(version, source.Version)) return Conflict(Say("تغيّر التحضير. أعد تحميل الصفحة.", "The lesson plan changed. Reload the page."));
        if (source.TeachingAssignmentId is Guid assignmentId)
        {
            var schoolId = (await channelAccess.Assignments(teacher.Id, ct))
                .Where(row => row.Id == assignmentId).Select(row => (Guid?)row.SchoolId).SingleOrDefault();
            if (!schoolId.HasValue) return Forbid();
            await entitlements.GetOrCreateForUpdate("School", schoolId.Value, ct);
            var school = await entitlements.SchoolTeacher(teacher.Id, schoolId.Value, DateTimeOffset.UtcNow, ct);
            if (school is null || !school.Allows(SubscriptionFeature.Productivity)) return Forbid();
        }
        var now = DateTimeOffset.UtcNow;
        var copy = new LessonPlan
        {
            Id = Guid.NewGuid(), TeacherId = teacher.Id, TeachingAssignmentId = source.TeachingAssignmentId,
            Title = source.Title[..Math.Min(source.Title.Length, 150)] + " · نسخة",
            Subject = source.Subject, Topic = source.Topic, GradeLevel = source.GradeLevel,
            DurationMinutes = source.DurationMinutes, Objectives = source.Objectives,
            Strategies = source.Strategies, Activities = source.Activities, Materials = source.Materials,
            Assessment = source.Assessment, Worksheet = source.Worksheet, AnswerKey = source.AnswerKey,
            VideoLinks = source.VideoLinks, Status = "Draft", CreatedAt = now, UpdatedAt = now
        };
        LessonPlannerManualMapping.Copy(source, copy);
        db.Add(copy);
        if (await LessonPlannerPhaseTwoAvailability.IsReady(db, ct))
        {
            var resources = await db.Set<LessonPlanResource>().AsNoTracking()
                .Where(row => row.LessonPlanId == id).ToListAsync(ct);
            db.AddRange(resources.Select(row => new LessonPlanResource
            {
                Id = Guid.NewGuid(), LessonPlanId = copy.Id, DisplayName = row.DisplayName,
                ContentType = row.ContentType, Size = row.Size, Content = row.Content, UploadedAt = now
            }));
        }
        try { await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); }
        catch (DbUpdateException) { return Conflict(Say("تعذّر نسخ التحضير. أعد تحميل الصفحة.", "The lesson plan could not be copied. Reload the page.")); }
        return RedirectToAction(nameof(Preview), new { id = copy.Id });
    }

    /// <summary>
    /// The manual plan in the official Ministry lesson-preparation form (no AI): Word, or PDF when the document renderer is configured.
    /// The form's language follows the interface language. Owner-only, like every other planner action.
    /// </summary>
    [HttpGet("{id:guid}/export/template")]
    public async Task<IActionResult> ExportTemplate(Guid id, string? format, [FromServices] Orbit.Web.Ai.TeacherStudio.LocalizedPreparationTemplates templates,
        [FromServices] Orbit.Web.Ai.TeacherStudio.LessonPreparationPagination renderer, CancellationToken ct)
    {
        if (!await SchemaReady(ct)) return Unavailable();
        if (format is not (null or "docx" or "pdf")) return BadRequest();
        var teacher = await CurrentTeacher();
        if (teacher is null) return Forbid();
        var plan = await OwnPlan(id, teacher.Id).AsNoTracking().SingleOrDefaultAsync(ct);
        if (plan is null) return NotFound();
        var input = LessonPlannerManualMapping.Read(plan, new LessonPlanInput
        {
            Title = plan.Title, Subject = plan.Subject, Topic = plan.Topic, GradeLevel = plan.GradeLevel, DurationMinutes = plan.DurationMinutes,
            Objectives = plan.Objectives, Strategies = plan.Strategies, Activities = plan.Activities, Materials = plan.Materials,
            Assessment = plan.Assessment, Status = plan.Status
        });
        var arabic = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
        var docx = templates.Fill(Orbit.Web.Areas.Teacher.Models.TeacherLearning.ManualPlanTemplate.Values(plan, input, teacher.DisplayName, arabic), arabic ? "ar" : "en");
        if (docx is null) return NotFound(Say("نموذج التحضير الرسمي غير متاح حاليًا.", "The official preparation template is not available right now."));
        Response.Headers.CacheControl = "no-store";
        if (format == "pdf")
        {
            var pdf = await renderer.ConvertToPdfAsync(docx, ct);
            return pdf is null
                ? StatusCode(503, Say("تصدير PDF يتطلب محوّل المستندات (LibreOffice) على الخادم، وهو غير مُعدّ. نزّل ملف Word بدلًا من ذلك.",
                    "PDF export needs the document renderer (LibreOffice) on the server, which is not configured. Download the Word file instead."))
                : File(pdf, "application/pdf", $"orbit-lesson-plan-{id:N}.pdf");
        }
        return File(docx, "application/vnd.openxmlformats-officedocument.wordprocessingml.document", $"orbit-lesson-plan-{id:N}.docx");
    }

    [HttpGet("{id:guid}/export.json")]
    public async Task<IActionResult> Export(Guid id, CancellationToken ct)
    {
        if (!await SchemaReady(ct)) return Unavailable();
        var teacher = await CurrentTeacher();
        if (teacher is null) return Forbid();
        var plan = await OwnPlan(id, teacher.Id).AsNoTracking().SingleOrDefaultAsync(ct);
        if (plan is null) return NotFound();
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        var content = JsonSerializer.SerializeToUtf8Bytes(new
        {
            plan.Title, plan.Subject, plan.Topic, plan.GradeLevel, plan.DurationMinutes,
            plan.Objectives, plan.Strategies, plan.Activities, plan.Materials, plan.Assessment,
            plan.Worksheet, plan.AnswerKey, plan.VideoLinks, plan.Status,
            Manual = LessonPlannerManualMapping.Preview(plan, true),
            plan.CreatedAt, plan.UpdatedAt
        });
        return File(content, "application/json", $"lesson-plan-{id:N}.json");
    }

    [HttpPost("{id:guid}/delete")]
    public async Task<IActionResult> Delete(Guid id, string version, bool confirmed, CancellationToken ct)
    {
        if (!await SchemaReady(ct)) return Unavailable();
        var teacher = await CurrentTeacher();
        if (teacher is null) return Forbid();
        if (!confirmed) return BadRequest(Say("أكّد حذف التحضير.", "Confirm deleting the lesson plan."));
        var plan = await OwnPlan(id, teacher.Id).SingleOrDefaultAsync(ct);
        if (plan is null) return NotFound();
        if (!ValidVersion(version, plan.Version)) return Conflict(Say("تغيّر التحضير. أعد تحميل الصفحة.", "The lesson plan changed. Reload the page."));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var now = DateTimeOffset.UtcNow;
        plan.DeletedAt = now;
        plan.UpdatedAt = now;
        var shares = await db.Set<LessonPlanShare>()
            .Where(row => row.LessonPlanId == id && row.RevokedAt == null).ToListAsync(ct);
        foreach (var share in shares) share.RevokedAt = now;
        try { await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(Say("تغيّر التحضير. أعد تحميل الصفحة.", "The lesson plan changed. Reload the page.")); }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("{id:guid}/shares")]
    public async Task<IActionResult> Share(Guid id, Guid channelId, string version, bool confirmed, CancellationToken ct)
    {
        if (!await SchemaReady(ct)) return Unavailable();
        var teacher = await CurrentTeacher();
        if (teacher is null) return Forbid();
        if (!confirmed || channelId == Guid.Empty) return BadRequest(Say("اختر قناة وأكّد المشاركة.", "Choose a channel and confirm sharing."));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var channel = await EligibleChannels(teacher.Id).SingleOrDefaultAsync(row => row.Id == channelId, ct);
        if (channel is null || !channel.SchoolId.HasValue) return NotFound();
        if (!await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK, HOLDLOCK)
            WHERE Id = {channel.SchoolId.Value}
            """).AnyAsync(ct)) return NotFound();
        // Channel ownership and the active teaching assignment can change while a request waits for the lock.
        if (!await EligibleChannels(teacher.Id).AnyAsync(row => row.Id == channelId, ct)) return NotFound();
        await entitlements.GetOrCreateForUpdate("School", channel.SchoolId.Value, ct);
        var schoolPlan = await entitlements.SchoolTeacher(teacher.Id, channel.SchoolId.Value,
            DateTimeOffset.UtcNow, ct);
        if (schoolPlan is null || !schoolPlan.Allows(SubscriptionFeature.Planning)) return Forbid();
        var plan = await OwnPlan(id, teacher.Id).SingleOrDefaultAsync(ct);
        if (plan is null) return NotFound();
        if (!ValidVersion(version, plan.Version)) return Conflict(Say("تغيّر التحضير. أعد تحميل الصفحة.", "The lesson plan changed. Reload the page."));
        if (plan.Status != "Ready") return Conflict(Say("اجعل التحضير جاهزًا قبل المشاركة.", "Mark the lesson plan as Ready before sharing it."));
        if (await db.Set<LessonPlanShare>().AnyAsync(row => row.LessonPlanId == id &&
            row.ChannelId == channelId && row.RevokedAt == null, ct))
            return Conflict(Say("التحضير مشارك مع هذه القناة بالفعل.", "The lesson plan is already shared with this channel."));
        db.Add(new LessonPlanShare { Id = Guid.NewGuid(), LessonPlanId = id,
            ChannelId = channelId, SharedById = teacher.Id, SharedAt = DateTimeOffset.UtcNow });
        try { await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(Say("تغيّرت المشاركة. أعد تحميل الصفحة.", "The share changed. Reload the page.")); }
        catch (DbUpdateException) { return Conflict(Say("تعذّر إنشاء المشاركة. أعد تحميل الصفحة.", "The share could not be created. Reload the page.")); }
        return RedirectToAction(nameof(Preview), new { id });
    }

    [HttpPost("{id:guid}/shares/{shareId:guid}/revoke")]
    public async Task<IActionResult> Revoke(Guid id, Guid shareId, string version, bool confirmed, CancellationToken ct)
    {
        if (!await SchemaReady(ct)) return Unavailable();
        var teacher = await CurrentTeacher();
        if (teacher is null) return Forbid();
        if (!confirmed) return BadRequest(Say("أكّد إلغاء المشاركة.", "Confirm removing the share."));
        if (!await OwnPlan(id, teacher.Id).AnyAsync(ct)) return NotFound();
        var share = await db.Set<LessonPlanShare>()
            .SingleOrDefaultAsync(row => row.Id == shareId && row.LessonPlanId == id && row.RevokedAt == null, ct);
        if (share is null) return NotFound();
        if (!ValidVersion(version, share.Version)) return Conflict(Say("تغيّرت المشاركة. أعد تحميل الصفحة.", "The share changed. Reload the page."));
        share.RevokedAt = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(Say("تغيّرت المشاركة. أعد تحميل الصفحة.", "The share changed. Reload the page.")); }
        return RedirectToAction(nameof(Preview), new { id });
    }

    private IQueryable<LessonPlan> OwnPlan(Guid id, Guid teacherId) => db.Set<LessonPlan>()
        .Where(row => row.Id == id && row.TeacherId == teacherId && row.DeletedAt == null);

    private IQueryable<EducationalChannel> EligibleChannels(Guid teacherId) => db.Set<EducationalChannel>()
        .Where(row => row.OwnerUserId == teacherId && row.Kind == "School" && row.Status == "Active" &&
            row.SchoolId != null && row.AcademicYearId != null &&
            db.Set<AcademicYear>().Any(year => year.Id == row.AcademicYearId &&
                year.SchoolId == row.SchoolId && year.Status == "Active") &&
            channelAccess.TeacherChannels(teacherId).Contains(row.Id));

    private async Task<IReadOnlyList<LessonPlanAssignmentOption>> AssignmentOptions(Guid teacherId, CancellationToken ct) =>
        (await channelAccess.Assignments(teacherId, ct))
        .Select(row => new LessonPlanAssignmentOption(row.Id,
            $"{row.School} · {row.AcademicYear} · {row.Subject} · {row.Grade}/{row.Section}"))
        .ToList();

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static bool ValidVersion(string? value, byte[] actual) =>
        value is { Length: 16 } && value.All(Uri.IsHexDigit) &&
        string.Equals(value, Convert.ToHexString(actual), StringComparison.OrdinalIgnoreCase);

    /// <summary>Picks the Arabic or English text for a server message (same helper as the academic-year controllers).</summary>
    private static string Say(string arabic, string english) =>
        System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" ? arabic : english;
}
