using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using static Orbit.Web.Controllers.SchoolChannelsController;

namespace Orbit.Web.Areas.Teacher.Controllers;

[Area("Teacher")]
[Authorize(Roles = "Teacher")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("school-channels")]
public sealed class TeacherChannelsController(OrbitIdentityContext db, SchoolChannelAccess channels,
    UserManager<OrbitUser> users) : Controller
{
    [Authorize(Roles = "Teacher")]
    [HttpPost("create")]
    public async Task<IActionResult> Create(ChannelInput input, Guid[] assignmentIds, CancellationToken ct)
    {
        var actor = await users.GetUserAsync(User);
        if (actor is null) return Challenge();
        var name = input.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name)) ModelState.AddModelError(nameof(input.Name), FormValidation.Required);
        if (assignmentIds.Length is < 1 or > 100 || assignmentIds.Distinct().Count() != assignmentIds.Length)
            ModelState.AddModelError(nameof(assignmentIds), ServerText.Say("اختر شعبًا مختلفة لمادة واحدة.", "Select distinct sections for one subject."));
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(name) || assignmentIds.Length is < 1 or > 100 ||
            assignmentIds.Distinct().Count() != assignmentIds.Length)
            return BadRequest(Orbit.Web.ServerText.Say("أدخل اسم القناة واختر تكليفات شعب مختلفة لمادة واحدة.", "Enter a channel name and choose assignments of different sections for one subject."));

        var first = (await channels.Assignments(actor.Id, ct)).SingleOrDefault(row => row.Id == assignmentIds[0]);
        if (first is null) return NotFound();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockSchool(first.SchoolId, ct)) return NotFound();
        var eligible = (await channels.Assignments(actor.Id, ct)).Where(row => assignmentIds.Contains(row.Id)).ToList();
        if (eligible.Count != assignmentIds.Length || eligible.Any(row => row.SchoolId != first.SchoolId ||
            row.AcademicYearId != first.AcademicYearId || row.SubjectId != first.SubjectId))
            return this.FieldError(nameof(assignmentIds), Orbit.Web.ServerText.Say("اختر شعبًا تدرّسها لنفس المادة والمدرسة والسنة النشطة.", "Choose sections you teach for the same subject, school and active year."));
        var targetIds = eligible.Select(row => row.SectionId).Distinct().Order().ToArray();
        var targetKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(",", targetIds))));
        if (await db.Set<EducationalChannel>().AnyAsync(row => row.Kind == "School" && row.Status == "Active" &&
            row.SchoolId == first.SchoolId && row.AcademicYearId == first.AcademicYearId && row.SubjectId == first.SubjectId &&
            row.SchoolTargetKey == targetKey, ct))
            return Conflict(Orbit.Web.ServerText.Say("توجد قناة نشطة لهذه المادة ومجموعة الشعب.", "An active channel already exists for this subject and set of sections."));

        var now = DateTime.UtcNow;
        var channel = new EducationalChannel
        {
            Id = Guid.NewGuid(), SchoolId = first.SchoolId, AcademicYearId = first.AcademicYearId,
            SubjectId = first.SubjectId, OwnerUserId = actor.Id, SchoolTargetKey = targetKey,
            NameEn = name, NameAr = name, DescriptionAr = Clean(input.Description), CreatedAt = now, UpdatedAt = now
        };
        db.Add(channel);
        await db.SaveChangesAsync(ct);
        db.AddRange(targetIds.Select(sectionId => new ChannelSection
        {
            ChannelId = channel.Id, SchoolId = first.SchoolId, AcademicYearId = first.AcademicYearId,
            SectionId = sectionId, SubjectId = first.SubjectId
        }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(SchoolChannelsController.Details), "SchoolChannels", new { area = "", id = channel.Id });
    }

    private Task<bool> LockSchool(Guid id, CancellationToken ct) =>
        db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK, HOLDLOCK) WHERE Id = {id}
            """).AnyAsync(ct);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

}
