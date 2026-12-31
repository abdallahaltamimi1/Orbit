using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

using Orbit.Web.Areas.School.Models.AcademicYears;

namespace Orbit.Web.Areas.School.Controllers;

public sealed partial class AcademicYearsController
{
    [HttpPost("{yearId:guid}/teachers/issue")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> IssueTeacher(Guid schoolId, Guid yearId, IssueTeacherInput input,
        [FromServices] RoleManager<IdentityRole<Guid>> roleManager, CancellationToken ct)
    {
        if (!CredentialChannel.Allowed(HttpContext)) return BadRequest(Orbit.Web.ServerText.Say("استخدم اتصالًا آمنًا لإصدار الحساب.", "Use a secure connection to issue the account."));
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Forbid();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        if (year.Status == "Archived") return Conflict(Orbit.Web.ServerText.Say("السنة المؤرشفة للقراءة فقط.", "Archived years are read-only."));
        if (!input.Confirmed) ModelState.AddModelError(nameof(input.Confirmed), ServerText.Say("أكّد إصدار الحساب.", "Confirm account creation."));
        if (string.IsNullOrWhiteSpace(input.Name)) ModelState.AddModelError(nameof(input.Name), FormValidation.Required);
        if (!ModelState.IsValid || input.Name is null)
            return BadRequest(Orbit.Web.ServerText.Say("راجع بيانات المعلم وأكّد إصدار الحساب.", "Check the teacher details and confirm issuing the account."));
        if (!await entitlements.CanAddTeacher(schoolId, ct))
            return Conflict(Orbit.Web.ServerText.Say("المدرسة غير متاحة لإضافة المعلم.", "The school is not available for adding the teacher."));

        var email = SchoolLogin(input.Email);
        var name = input.Name.Trim();
        if (string.Equals(email, OrbitAuthentication.DevelopmentAdminEmail, StringComparison.OrdinalIgnoreCase) ||
            await users.FindByEmailAsync(email) is not null || await users.FindByNameAsync(email) is not null)
            return Conflict(Orbit.Web.ServerText.Say("لا يمكن إصدار حساب جديد بهذا البريد الإلكتروني.", "A new account cannot be issued with this e-mail."));
        if (await (from roster in db.Set<SchoolTeacher>()
                   join teacher in db.Set<TeacherRecord>() on roster.TeacherId equals teacher.Id
                   where roster.SchoolId == schoolId && teacher.FullName == name
                   select roster.Id).AnyAsync(ct))
            return Conflict(Orbit.Web.ServerText.Say("يوجد سجل بهذا الاسم في المدرسة. راجع هوية المعلم قبل إصدار حساب آخر.", "A record with this name already exists in the school. Check the teacher's identity before issuing another account."));

        var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        var user = new OrbitUser
        {
            Id = Guid.NewGuid(), UserName = email, Email = email, DisplayName = name,
            MustChangePassword = true, ProvisionedById = actor, ProvisionedSchoolId = schoolId
        };
        var teacherRecord = new TeacherRecord { Id = Guid.NewGuid(), UserId = user.Id, FullName = name };
        try
        {
            if (!await roleManager.RoleExistsAsync("Teacher") &&
                !(await roleManager.CreateAsync(new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = "Teacher" })).Succeeded)
                return Conflict(Orbit.Web.ServerText.Say("تعذر تجهيز دور المعلم. أعد المحاولة.", "The teacher role could not be prepared. Try again."));
            if (!(await users.CreateAsync(user, password)).Succeeded ||
                !(await users.AddToRoleAsync(user, "Teacher")).Succeeded)
                return Conflict(Orbit.Web.ServerText.Say("تعذر إصدار الحساب. راجع بيانات المعلم.", "The account could not be issued. Check the teacher details."));

            db.AddRange(teacherRecord, new UserProfile { UserId = user.Id },
                new SchoolTeacher { SchoolId = schoolId, TeacherId = teacherRecord.Id });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException error) when (error.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 or 1205 })
        {
            return Conflict(Orbit.Web.ServerText.Say("تغيّرت بيانات المعلم أثناء الحفظ. أعد تحميل الصفحة.", "The teacher details changed while saving. Reload the page."));
        }
        catch (Microsoft.Data.SqlClient.SqlException error) when (error.Number == 1205)
        {
            return Conflict(Orbit.Web.ServerText.Say("تغيّرت بيانات المعلم أثناء الحفظ. أعد تحميل الصفحة.", "The teacher details changed while saving. Reload the page."));
        }
        var mailStatus = await mail.SchoolSetup(user, users);
        return View("IssuedStudent", new IssuedStudent(email, password, schoolId, yearId, true, name, mailStatus));
    }

    [HttpPost("{yearId:guid}/teachers/{teacherId:guid}/remove")]
    public async Task<IActionResult> RemoveTeacher(Guid schoolId, Guid yearId, Guid teacherId,
        string? version, bool confirmed, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        if (year.Status == "Archived") return Conflict(Orbit.Web.ServerText.Say("السنة المؤرشفة للقراءة فقط.", "Archived years are read-only."));
        if (!ModelState.IsValid || !confirmed || !ValidVersion(version))
            return BadRequest(Orbit.Web.ServerText.Say("أكّد إزالة المعلم وأعد تحميل البيانات.", "Confirm removing the teacher and reload the details."));

        var teacher = await db.Set<SchoolTeacher>().SingleOrDefaultAsync(row => row.Id == teacherId && row.SchoolId == schoolId, ct);
        if (teacher is null) return NotFound();
        if (teacher.Status != "Active" || Convert.ToHexString(teacher.Version) != version)
            return Conflict(Orbit.Web.ServerText.Say("تغيّر سجل المعلم.", "The teacher record changed."));
        if (await (from assignment in db.Set<TeachingAssignment>()
                   join assignedYear in db.Set<AcademicYear>() on assignment.AcademicYearId equals assignedYear.Id
                   where assignment.SchoolId == schoolId && assignment.SchoolTeacherId == teacherId
                       && assignment.Status == "Active" && assignedYear.Status != "Archived"
                   select assignment.Id).AnyAsync(ct))
            return Conflict(Orbit.Web.ServerText.Say("أنهِ التكليفات النشطة قبل إزالة المعلم.", "End the active assignments before removing the teacher."));

        teacher.Status = "Inactive";
        teacher.UpdatedAt = DateTime.UtcNow;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(Orbit.Web.ServerText.Say("تغيّر سجل المعلم.", "The teacher record changed.")); }
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Teachers), new { schoolId, yearId });
    }


}
