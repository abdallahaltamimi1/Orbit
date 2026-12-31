using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

using Orbit.Web.Areas.School.Models.AcademicYears;

namespace Orbit.Web.Areas.School.Controllers;

public sealed partial class AcademicYearsController
{
    [HttpPost("{yearId:guid}/roster/issue")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> IssueStudent(Guid schoolId, Guid yearId, IssueStudentInput input,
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
            return BadRequest(Orbit.Web.ServerText.Say("راجع بيانات الطالب وأكّد إصدار الحساب.", "Check the student details and confirm issuing the account."));

        var email = SchoolLogin(input.Email);
        var name = input.Name.Trim();
        if (string.Equals(email, OrbitAuthentication.DevelopmentAdminEmail, StringComparison.OrdinalIgnoreCase))
            return Conflict(Orbit.Web.ServerText.Say("البريد الإلكتروني غير متاح لإصدار حساب جديد.", "This e-mail cannot be used for a new account."));
        var target = await ReadPlacementTarget(schoolId, yearId, input.GradeId, input.SectionId, ct);
        if (target is null) return this.FieldError(nameof(input.SectionId), Orbit.Web.ServerText.Say("الصف والشعبة غير متاحين في هذه السنة الدراسية.", "The grade and section are not available in this academic year."));
        if (!await entitlements.CanAddStudent(schoolId, yearId, input.SectionId, ct))
            return Conflict(Orbit.Web.ServerText.Say("المدرسة أو الشعبة غير متاحة لإضافة الطالب.", "The school or section is not available for adding the student."));
        if (await users.FindByEmailAsync(email) is not null || await users.FindByNameAsync(email) is not null)
            return Conflict(Orbit.Web.ServerText.Say("البريد الإلكتروني غير متاح لإصدار حساب جديد.", "This e-mail cannot be used for a new account."));
        if (await (from member in db.Set<SchoolStudent>()
                   join record in db.Set<StudentRecord>() on member.StudentId equals record.Id
                   where member.SchoolId == schoolId && record.FullName == name
                   select member.Id).AnyAsync(ct))
            return Conflict(Orbit.Web.ServerText.Say("يوجد سجل بهذا الاسم في المدرسة. راجع هوية الطالب قبل إصدار حساب آخر.", "A record with this name already exists in the school. Check the student's identity before issuing another account."));

        var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        var user = new OrbitUser
        {
            Id = Guid.NewGuid(), UserName = email, Email = email, DisplayName = name,
            MustChangePassword = true, ProvisionedById = actor, ProvisionedSchoolId = schoolId
        };
        var student = new StudentRecord { Id = Guid.NewGuid(), UserId = user.Id, FullName = name };
        var code = "ST-" + Guid.NewGuid().ToString("N");
        var memberRecord = new SchoolStudent
        {
            Id = Guid.NewGuid(), SchoolId = schoolId, StudentId = student.Id,
            StudentCode = code, NormalizedCode = code.ToUpperInvariant()
        };
        var enrollment = new StudentEnrollment
        {
            Id = Guid.NewGuid(), SchoolId = schoolId, AcademicYearId = yearId,
            SchoolStudentId = memberRecord.Id, StudentId = student.Id
        };

        try
        {
            if (!await roleManager.RoleExistsAsync("Student") &&
                !(await roleManager.CreateAsync(new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = "Student" })).Succeeded)
                return Conflict(Orbit.Web.ServerText.Say("تعذر تجهيز دور الطالب. أعد المحاولة.", "The student role could not be prepared. Try again."));
            var created = await users.CreateAsync(user, password);
            if (!created.Succeeded) return Conflict(Orbit.Web.ServerText.Say("تعذر إصدار الحساب. راجع بيانات الطالب.", "The account could not be issued. Check the student details."));
            if (!(await users.AddToRoleAsync(user, "Student")).Succeeded)
                return Conflict(Orbit.Web.ServerText.Say("تعذر تعيين دور الطالب.", "The student role could not be assigned."));

            var now = await db.Database.SqlQuery<DateTime>($"SELECT CAST(SYSUTCDATETIME() AS datetime2(3)) AS [Value]").SingleAsync(ct);
            enrollment.EnrolledAt = now;
            db.AddRange(student, memberRecord, enrollment, new UserProfile { UserId = user.Id },
                new EnrollmentPlacement
                {
                    SchoolId = schoolId, AcademicYearId = yearId, EnrollmentId = enrollment.Id, SectionId = target.Id,
                    EffectiveFrom = now, GradeNameSnapshot = target.GradeName, SectionNameSnapshot = target.SectionName, ActorId = actor
                });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException error) when (error.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 or 1205 })
        {
            return Conflict(Orbit.Web.ServerText.Say("تغيّرت بيانات التسجيل أثناء الحفظ. أعد تحميل الصفحة.", "The enrollment changed while saving. Reload the page."));
        }
        catch (Microsoft.Data.SqlClient.SqlException error) when (error.Number == 1205)
        {
            return Conflict(Orbit.Web.ServerText.Say("تغيّرت بيانات التسجيل أثناء الحفظ. أعد تحميل الصفحة.", "The enrollment changed while saving. Reload the page."));
        }
        var mailStatus = await mail.SchoolSetup(user, users);
        return View("IssuedStudent", new IssuedStudent(email, password, schoolId, yearId, false, name, mailStatus));
    }

    [HttpGet("{yearId:guid}/roster/{enrollmentId:guid}")]
    public async Task<IActionResult> StudentDetails(Guid schoolId, Guid yearId, Guid enrollmentId, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        var student = await (
            from enrollment in db.Set<StudentEnrollment>().AsNoTracking()
            join record in db.Set<StudentRecord>().AsNoTracking() on enrollment.StudentId equals record.Id
            join member in db.Set<SchoolStudent>().AsNoTracking() on enrollment.SchoolStudentId equals member.Id
            where enrollment.SchoolId == schoolId && enrollment.AcademicYearId == yearId && enrollment.Id == enrollmentId
            select new { enrollment.StudentId, record.FullName, member.StudentCode, record.UserId, member.Status })
            .SingleOrDefaultAsync(ct);
        if (student is null) return NotFound();
        var account = student.UserId is Guid accountId ? await users.FindByIdAsync(accountId.ToString()) : null;

        var years = await (
            from enrollment in db.Set<StudentEnrollment>().AsNoTracking()
            join year in db.Set<AcademicYear>().AsNoTracking() on enrollment.AcademicYearId equals year.Id
            where enrollment.SchoolId == schoolId && enrollment.StudentId == student.StudentId
            orderby year.StartDate descending, enrollment.Id descending
            select new StudentYear(year.Name, enrollment.Status, enrollment.EnrolledAt))
            .ToListAsync(ct);
        return View(new StudentDetailsPage(student.FullName, student.StudentCode, years, schoolId, yearId, enrollmentId,
            CanReissue(account, schoolId, student.Status)));
    }

    /// <summary>
    /// A temporary password can be issued again only for an account this school created, for a student enrolled here, who has not
    /// yet chosen their own password (MustChangePassword). A manager can never take over an account the student already uses.
    /// </summary>
    private static bool CanReissue(OrbitUser? account, Guid schoolId, string memberStatus) =>
        account is { AccountStatus: "Active", MustChangePassword: true } && account.ProvisionedSchoolId == schoolId && memberStatus == "Enrolled";

    [HttpPost("{yearId:guid}/roster/{enrollmentId:guid}/reissue")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ReissueTemporaryPassword(Guid schoolId, Guid yearId, Guid enrollmentId, bool confirmed,
        [FromServices] Microsoft.Extensions.Caching.Memory.IMemoryCache cache, CancellationToken ct)
    {
        if (!CredentialChannel.Allowed(HttpContext)) return BadRequest(Say("استخدم اتصالًا آمنًا لإصدار كلمة مرور مؤقتة.", "Use a secure connection to issue a temporary password."));
        if (!confirmed || !Guid.TryParse(users.GetUserId(User), out var actor) || !await Allowed(schoolId, ct)) return Forbid();
        var student = await (
            from enrollment in db.Set<StudentEnrollment>().AsNoTracking()
            join record in db.Set<StudentRecord>().AsNoTracking() on enrollment.StudentId equals record.Id
            join member in db.Set<SchoolStudent>().AsNoTracking() on enrollment.SchoolStudentId equals member.Id
            where enrollment.SchoolId == schoolId && enrollment.AcademicYearId == yearId && enrollment.Id == enrollmentId
            select new { record.FullName, record.UserId, member.Status }).SingleOrDefaultAsync(ct);
        if (student?.UserId is not Guid accountId) return NotFound();
        var account = await users.FindByIdAsync(accountId.ToString());
        if (!CanReissue(account, schoolId, student.Status))
            return Conflict(Say("لا يمكن إصدار كلمة مرور مؤقتة لهذا الحساب: اختار الطالب كلمة مروره أو لم تُنشئه المدرسة.",
                "A temporary password cannot be issued for this account: the student has chosen their own password or the account was not created by this school."));
        var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        // The reset token path also renews the security stamp, which signs out any session started with the old temporary password.
        var reset = await users.ResetPasswordAsync(account!, await users.GeneratePasswordResetTokenAsync(account!), password);
        if (!reset.Succeeded) return Conflict(Say("تعذّر إصدار كلمة المرور المؤقتة.", "The temporary password could not be issued."));
        var csv = "\uFEFFEmail,TemporaryPassword\r\n\"" + SafeCsv(account!.Email ?? "").Replace("\"", "\"\"") + "\",\"" + password + "\"\r\n";
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        cache.Set(CredentialsKey(token), new IssuedCredentials(actor, schoolId, yearId, Encoding.UTF8.GetBytes(csv)), TimeSpan.FromMinutes(10));
        TempData["RosterReissued"] = student.FullName + "|" + token;
        return LocalRedirect($"/schools/{schoolId}/academic-years/{yearId}/roster/{enrollmentId}");
    }






}
