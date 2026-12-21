using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Localization;
using Orbit.Web.Data;
using Orbit.Web.Resources;

namespace Orbit.Web.Areas.School.Controllers;

public sealed partial class AcademicYearsController
{
    [HttpPost("{yearId:guid}/roster/import")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ImportStudents(Guid schoolId, Guid yearId, IFormFile? workbook, bool confirmed,
        [FromServices] RoleManager<IdentityRole<Guid>> roleManager,
        [FromServices] IStringLocalizer<SchoolPagesResource> text, [FromServices] IMemoryCache cache, CancellationToken ct)
    {
        // A refusal goes back to the roster page with a localized reason (a browser form post), or as plain text (script / async).
        IActionResult Fail(int status, string message)
        {
            if (Request.Headers.XRequestedWith == "XMLHttpRequest") return new ContentResult { StatusCode = status, Content = message, ContentType = "text/plain; charset=utf-8" };
            TempData["RosterImportError"] = message;
            return LocalRedirect($"/schools/{schoolId}/academic-years/{yearId}/roster");
        }
        if (!CredentialChannel.Allowed(HttpContext)) return Fail(400, text["School.Roster.ImportInsecure"].Value);
        if (!confirmed) return Fail(400, text["School.Roster.ImportInvalid"].Value);
        var read = await StudentExcelImport.ReadDetailed(workbook, ct);
        var rows = read.Rows;
        if (rows is null) return Fail(400, text["School.Roster.Import" + read.Error, read.RowNumber].Value);
        if (rows.Select(row => row.Email.ToUpperInvariant()).Distinct().Count() != rows.Count ||
            rows.Select(row => row.Name.ToUpperInvariant()).Distinct().Count() != rows.Count)
            return Fail(400, text["School.Roster.ImportDuplicate"].Value);
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Forbid();

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        if (year.Status == "Archived") return Fail(409, text["School.Roster.ImportClosed"].Value);
        var destinations = await (from section in db.Set<Section>().AsNoTracking()
            join grade in db.Set<Grade>().AsNoTracking() on section.GradeId equals grade.Id
            where section.SchoolId == schoolId && section.AcademicYearId == yearId && section.Status == "Active" &&
                grade.SchoolId == schoolId && grade.Status == "Active" && grade.NumericLevel != null
            select new ImportDestination(section.Id, grade.NumericLevel!.Value, section.NormalizedName,
                grade.Name, section.Name)).ToListAsync(ct);
        if (!await roleManager.RoleExistsAsync("Student") &&
            !(await roleManager.CreateAsync(new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = "Student" })).Succeeded)
            return Fail(409, text["School.Roster.ImportFailed"].Value);
        var issued = new List<(string Email, string Password)>();
        foreach (var row in rows)
        {
            var destination = destinations.SingleOrDefault(item => item.Grade == row.Grade && item.Section == row.Section);
            // Nothing is saved unless every row is accepted: the transaction is rolled back on the first refusal.
            if (destination is null)
                return Fail(409, text["School.Roster.ImportNoSection", row.Number, row.Grade, row.Section].Value);
            if (string.Equals(row.Email, OrbitAuthentication.DevelopmentAdminEmail, StringComparison.OrdinalIgnoreCase) ||
                await users.FindByEmailAsync(row.Email) is not null || await users.FindByNameAsync(row.Email) is not null)
                return Fail(409, text["School.Roster.ImportExisting", row.Number].Value);
            if (await (from schoolMember in db.Set<SchoolStudent>()
                       join record in db.Set<StudentRecord>() on schoolMember.StudentId equals record.Id
                       where schoolMember.SchoolId == schoolId && record.FullName == row.Name
                       select schoolMember.Id).AnyAsync(ct))
                return Fail(409, text["School.Roster.ImportNameExists", row.Number].Value);
            if (!await entitlements.CanAddStudent(schoolId, yearId, destination.Id, ct))
                return Fail(409, text["School.Roster.ImportCapacity", row.Number].Value);
            var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
            var account = new OrbitUser { Id = Guid.NewGuid(), UserName = row.Email, Email = row.Email,
                DisplayName = row.Name, MustChangePassword = true, ProvisionedById = actor,
                ProvisionedSchoolId = schoolId };
            if (!(await users.CreateAsync(account, password)).Succeeded ||
                !(await users.AddToRoleAsync(account, "Student")).Succeeded)
                return Fail(409, text["School.Roster.ImportRow", row.Number].Value);
            var student = new StudentRecord { Id = Guid.NewGuid(), UserId = account.Id, FullName = row.Name };
            var code = "ST-" + Guid.NewGuid().ToString("N");
            var member = new SchoolStudent { Id = Guid.NewGuid(), SchoolId = schoolId, StudentId = student.Id,
                StudentCode = code, NormalizedCode = code.ToUpperInvariant() };
            var now = DateTime.UtcNow;
            var enrollment = new StudentEnrollment { Id = Guid.NewGuid(), SchoolId = schoolId,
                AcademicYearId = yearId, SchoolStudentId = member.Id, StudentId = student.Id, EnrolledAt = now };
            db.AddRange(student, member, enrollment, new UserProfile { UserId = account.Id },
                new EnrollmentPlacement { SchoolId = schoolId, AcademicYearId = yearId,
                    EnrollmentId = enrollment.Id, SectionId = destination.Id, EffectiveFrom = now,
                    GradeNameSnapshot = destination.GradeName, SectionNameSnapshot = destination.SectionName,
                    ActorId = actor });
            await db.SaveChangesAsync(ct);
            issued.Add((row.Email, password));
        }
        await transaction.CommitAsync(ct);
        var csv = new StringBuilder("\uFEFFEmail,TemporaryPassword\r\n");
        foreach (var item in issued)
            csv.Append('"').Append(SafeCsv(item.Email).Replace("\"", "\"\""))
                .Append("\",\"").Append(item.Password).Append("\"\r\n");
        var bytes = Encoding.UTF8.GetBytes(csv.ToString());
        Response.Headers.CacheControl = "no-store";
        if (Request.Headers.XRequestedWith == "XMLHttpRequest")
            return File(bytes, "text/csv; charset=utf-8", "orbit-student-import-credentials.csv");
        // A browser upload returns to the roster, which then lists the new students (a file answer left the old page on screen).
        // The temporary passwords stay downloadable once, for this manager only, for 10 minutes.
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        cache.Set(CredentialsKey(token), new IssuedCredentials(actor, schoolId, yearId, bytes), TimeSpan.FromMinutes(10));
        TempData["RosterImportDone"] = issued.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + token;
        return LocalRedirect($"/schools/{schoolId}/academic-years/{yearId}/roster");
    }

    [HttpGet("{yearId:guid}/roster/import/credentials/{token}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ImportCredentials(Guid schoolId, Guid yearId, string token, [FromServices] IMemoryCache cache, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct) || !Guid.TryParse(users.GetUserId(User), out var actor)) return Forbid();
        if (token.Length != 32 || !cache.TryGetValue(CredentialsKey(token), out IssuedCredentials? issued) || issued is null ||
            issued.ActorId != actor || issued.SchoolId != schoolId || issued.YearId != yearId) return NotFound();
        cache.Remove(CredentialsKey(token));
        Response.Headers.CacheControl = "no-store";
        return File(issued.Csv, "text/csv; charset=utf-8", "orbit-student-import-credentials.csv");
    }

    private static string CredentialsKey(string token) => "roster-import-credentials:" + token.ToUpperInvariant();
    private sealed record IssuedCredentials(Guid ActorId, Guid SchoolId, Guid YearId, byte[] Csv);

    /// <summary>
    /// Temporary passwords are only sent over HTTPS. The one exception is the local Development (or isolated AreaMigrationTest) app reached from this same machine
    /// (loopback, e.g. http://localhost:5153), where the traffic never leaves the computer. Production is unchanged.
    /// </summary>
    internal static class CredentialChannel
    {
        public static bool Allowed(HttpContext context) => context.Request.IsHttps ||
            (context.RequestServices.GetRequiredService<IWebHostEnvironment>() is var env && (env.IsDevelopment() || env.IsEnvironment("AreaMigrationTest")) &&
             context.Connection.RemoteIpAddress is { } remote && System.Net.IPAddress.IsLoopback(remote));
    }

    private sealed record ImportDestination(Guid Id, byte Grade, string Section,
        string GradeName, string SectionName);

    private static string SafeCsv(string value) => value.Length > 0 && value[0] is '=' or '+' or '-' or '@'
        ? "'" + value : value;
}
