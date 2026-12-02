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
        if (!Request.IsHttps) return BadRequest("استخدم اتصالًا آمنًا لإصدار الحساب.");
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Forbid();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        if (year.Status == "Archived") return Conflict("السنة المؤرشفة للقراءة فقط.");
        if (!ModelState.IsValid || !input.Confirmed || string.IsNullOrWhiteSpace(input.Name))
            return BadRequest("راجع بيانات المعلم وأكّد إصدار الحساب.");
        if (!await entitlements.CanAddTeacher(schoolId, ct))
            return Conflict("بلغت المدرسة حد المعلمين في باقتها.");

        var email = input.Email.Trim();
        var name = input.Name.Trim();
        if (string.Equals(email, OrbitAuthentication.DevelopmentAdminEmail, StringComparison.OrdinalIgnoreCase) ||
            await users.FindByEmailAsync(email) is not null || await users.FindByNameAsync(email) is not null)
            return Conflict("لا يمكن إصدار حساب جديد بهذا البريد الإلكتروني.");
        if (await (from roster in db.Set<SchoolTeacher>()
                   join teacher in db.Set<TeacherRecord>() on roster.TeacherId equals teacher.Id
                   where roster.SchoolId == schoolId && teacher.FullName == name
                   select roster.Id).AnyAsync(ct))
            return Conflict("يوجد سجل بهذا الاسم في المدرسة. راجع هوية المعلم قبل إصدار حساب آخر.");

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
                return Conflict("تعذر تجهيز دور المعلم. أعد المحاولة.");
            if (!(await users.CreateAsync(user, password)).Succeeded ||
                !(await users.AddToRoleAsync(user, "Teacher")).Succeeded)
                return Conflict("تعذر إصدار الحساب. راجع بيانات المعلم.");

            db.AddRange(teacherRecord, new UserProfile { UserId = user.Id },
                new SchoolTeacher { SchoolId = schoolId, TeacherId = teacherRecord.Id });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException error) when (error.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 or 1205 })
        {
            return Conflict("تغيّرت بيانات المعلم أثناء الحفظ. أعد تحميل الصفحة.");
        }
        catch (Microsoft.Data.SqlClient.SqlException error) when (error.Number == 1205)
        {
            return Conflict("تغيّرت بيانات المعلم أثناء الحفظ. أعد تحميل الصفحة.");
        }
        return View("IssuedStudent", new IssuedStudent(email, password, schoolId, yearId, IsTeacher: true));
    }

    [HttpPost("{yearId:guid}/teachers/{teacherId:guid}/remove")]
    public async Task<IActionResult> RemoveTeacher(Guid schoolId, Guid yearId, Guid teacherId,
        string? version, bool confirmed, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        if (year.Status == "Archived") return Conflict("السنة المؤرشفة للقراءة فقط.");
        if (!ModelState.IsValid || !confirmed || !ValidVersion(version))
            return BadRequest("أكّد إزالة المعلم وأعد تحميل البيانات.");

        var teacher = await db.Set<SchoolTeacher>().SingleOrDefaultAsync(row => row.Id == teacherId && row.SchoolId == schoolId, ct);
        if (teacher is null) return NotFound();
        if (teacher.Status != "Active" || Convert.ToHexString(teacher.Version) != version)
            return Conflict("تغيّر سجل المعلم.");
        if (await (from assignment in db.Set<TeachingAssignment>()
                   join assignedYear in db.Set<AcademicYear>() on assignment.AcademicYearId equals assignedYear.Id
                   where assignment.SchoolId == schoolId && assignment.SchoolTeacherId == teacherId
                       && assignment.Status == "Active" && assignedYear.Status != "Archived"
                   select assignment.Id).AnyAsync(ct))
            return Conflict("أنهِ التكليفات النشطة قبل إزالة المعلم.");

        teacher.Status = "Inactive";
        teacher.UpdatedAt = DateTime.UtcNow;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict("تغيّر سجل المعلم."); }
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Teachers), new { schoolId, yearId });
    }


}
