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
using Orbit.Web.Areas.School.Models.AcademicYears;

namespace Orbit.Web.Areas.School.Controllers;

public sealed partial class AcademicYearsController
{
    private bool TeacherImport => string.Equals(RouteData.Values["directory"] as string, "teachers", StringComparison.OrdinalIgnoreCase);
    private string ImportDirectory => TeacherImport ? "teachers" : "roster";
    private string ImportState => TeacherImport ? "TeacherImport" : "RosterImport";

    // Identity signs in by email. Accounts without a mailbox get a unique login on a reserved domain.
    private static string SchoolLogin(string? email) => string.IsNullOrWhiteSpace(email)
        ? $"orbit-{Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant()}@accounts.orbit.invalid"
        : email.Trim();

    /// <summary>The ready-to-fill workbook, with this year's own grades and sections as lists.</summary>
    [HttpGet("{yearId:guid}/{directory:regex(^(teachers|roster)$)}/import/template")]
    public async Task<IActionResult> ImportTemplate(Guid schoolId, Guid yearId, [FromServices] IStringLocalizer<SchoolPagesResource> text, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        if (year.Status == "Archived") return ImportFail(schoolId, yearId, text["School.Roster.ImportClosed"].Value);
        if (TeacherImport)
            return File(StudentImportTemplate.Accounts(true), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "teachers.xlsx");
        var destinations = await ReadImportDestinations(schoolId, yearId, ct);
        if (destinations.Count == 0) return ImportFail(schoolId, yearId, text["School.Roster.ImportNoPlaces"].Value);
        var file = StudentImportTemplate.Create([.. destinations.Select(item => new StudentImportTemplate.Placement(item.Grade, item.SectionName))],
            System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar");
        return File(file, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"orbit-students-{year.StartDate.Year}-{year.EndDate.Year}.xlsx");
    }

    /// <summary>Step 1: reads the workbook and opens the preview. No account is created here.</summary>
    [HttpPost("{yearId:guid}/{directory:regex(^(teachers|roster)$)}/import")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ImportStudents(Guid schoolId, Guid yearId, IFormFile? workbook,
        [FromServices] IStringLocalizer<SchoolPagesResource> text, [FromServices] IMemoryCache cache, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct) || !Guid.TryParse(users.GetUserId(User), out var actor)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        if (year.Status == "Archived") return ImportFail(schoolId, yearId, text["School.Roster.ImportClosed"].Value);
        if (!CredentialChannel.Allowed(HttpContext)) return ImportFail(schoolId, yearId, text["School.Directory.Insecure"].Value);
        var read = await StudentExcelImport.Read(workbook, ct, TeacherImport);
        if (read.Rows is null)
        {
            var prefix = TeacherImport && read.Error is ("Header" or "Empty" or "TooMany") ? "School.Directory." : "School.Roster.Import";
            return ImportFail(schoolId, yearId, text[prefix + read.Error, read.RowNumber].Value);
        }
        // The rows wait on the server for this manager only. The browser gets a random key, so the reviewed rows cannot be changed on the way.
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        cache.Set(ImportKey(token), new PendingImport(actor, schoolId, yearId, read.Rows), TimeSpan.FromMinutes(20));
        return LocalRedirect($"/schools/{schoolId}/academic-years/{yearId}/{ImportDirectory}/import/preview/{token}");
    }

    /// <summary>Step 2: every row with its problems, checked against the school as it is now.</summary>
    [HttpGet("{yearId:guid}/{directory:regex(^(teachers|roster)$)}/import/preview/{token}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ImportPreview(Guid schoolId, Guid yearId, string token,
        [FromServices] IStringLocalizer<SchoolPagesResource> text, [FromServices] IMemoryCache cache, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct) || !Guid.TryParse(users.GetUserId(User), out var actor)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        if (FindImport(cache, token, actor, schoolId, yearId) is not { } pending) return ImportFail(schoolId, yearId, text["School.Roster.ImportExpired"].Value);
        var rows = await CheckImport(schoolId, yearId, pending.Rows, text, ct);
        return View(new ImportPreviewPage(schoolId, year, token, [.. rows.Select(row =>
            new ImportPreviewRow(row.Source.Number, row.Source.Name, row.Source.Email, row.Source.Grade, row.Source.Section, row.Problems))], TeacherImport));
    }

    /// <summary>Step 3: the manager confirmed the preview. Every row is checked again, then all accounts are created together or none is.</summary>
    [HttpPost("{yearId:guid}/{directory:regex(^(teachers|roster)$)}/import/confirm")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ConfirmImport(Guid schoolId, Guid yearId, string? token, bool confirmed,
        [FromServices] RoleManager<IdentityRole<Guid>> roleManager,
        [FromServices] IStringLocalizer<SchoolPagesResource> text, [FromServices] IMemoryCache cache, CancellationToken ct)
    {
        IActionResult Fail(string message) => ImportFail(schoolId, yearId, message);
        if (!CredentialChannel.Allowed(HttpContext)) return Fail(text["School.Directory.Insecure"].Value);
        if (!confirmed) return Fail(text["School.Roster.ImportInvalid"].Value);
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Forbid();

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        if (year.Status == "Archived") return Fail(text["School.Roster.ImportClosed"].Value);
        if (FindImport(cache, token, actor, schoolId, yearId) is not { } pending) return Fail(text["School.Roster.ImportExpired"].Value);
        var rows = await CheckImport(schoolId, yearId, pending.Rows, text, ct);
        // Something changed since the preview (or it already had problems): show it again with the reasons.
        if (rows.Any(row => row.Problems.Count > 0))
            return LocalRedirect($"/schools/{schoolId}/academic-years/{yearId}/{ImportDirectory}/import/preview/{token}");
        var role = TeacherImport ? "Teacher" : "Student";
        if (!await roleManager.RoleExistsAsync(role) &&
            !(await roleManager.CreateAsync(new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = role })).Succeeded)
            return Fail(text["School.Directory.Failed"].Value);

        var issued = new List<(OrbitUser Account, string Password)>();
        foreach (var (row, destination, _) in rows)
        {
            var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
            var email = SchoolLogin(row.Email);
            var account = new OrbitUser
            {
                Id = Guid.NewGuid(), UserName = email, Email = email, DisplayName = row.Name,
                MustChangePassword = true, ProvisionedById = actor, ProvisionedSchoolId = schoolId
            };
            if (!(await users.CreateAsync(account, password)).Succeeded ||
                !(await users.AddToRoleAsync(account, role)).Succeeded)
                return Fail(text["School.Roster.ImportRow", row.Number].Value);
            if (TeacherImport)
            {
                var teacher = new TeacherRecord { Id = Guid.NewGuid(), UserId = account.Id, FullName = row.Name };
                db.AddRange(teacher, new UserProfile { UserId = account.Id },
                    new SchoolTeacher { SchoolId = schoolId, TeacherId = teacher.Id });
            }
            else
            {
                var student = new StudentRecord { Id = Guid.NewGuid(), UserId = account.Id, FullName = row.Name };
                var code = "ST-" + Guid.NewGuid().ToString("N");
                var member = new SchoolStudent { Id = Guid.NewGuid(), SchoolId = schoolId, StudentId = student.Id,
                    StudentCode = code, NormalizedCode = code.ToUpperInvariant() };
                var now = DateTime.UtcNow;
                var enrollment = new StudentEnrollment { Id = Guid.NewGuid(), SchoolId = schoolId,
                    AcademicYearId = yearId, SchoolStudentId = member.Id, StudentId = student.Id, EnrolledAt = now };
                db.AddRange(student, member, enrollment, new UserProfile { UserId = account.Id },
                    new EnrollmentPlacement { SchoolId = schoolId, AcademicYearId = yearId,
                        EnrollmentId = enrollment.Id, SectionId = destination!.Id, EffectiveFrom = now,
                        GradeNameSnapshot = destination.GradeName, SectionNameSnapshot = destination.SectionName,
                        ActorId = actor });
            }
            await db.SaveChangesAsync(ct);
            issued.Add((account, password));
        }

        // Build both the results workbook and the original CSV before committing any accounts.
        var workbook = StudentImportTemplate.Accounts(TeacherImport,
            issued.Select(item => (item.Account.DisplayName!, item.Account.Email!, item.Password)));
        var csv = new StringBuilder("\uFEFFEmail,TemporaryPassword\r\n");
        foreach (var item in issued)
            csv.Append('"').Append(SafeCsv(item.Account.Email!).Replace("\"", "\"\""))
                .Append("\",\"").Append(item.Password).Append("\"\r\n");
        var credentials = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var files = new IssuedCredentials(actor, schoolId, yearId, Encoding.UTF8.GetBytes(csv.ToString()), workbook, TeacherImport);
        await transaction.CommitAsync(ct);
        cache.Remove(ImportKey(token!));
        cache.Set(CredentialsKey(credentials), files, TimeSpan.FromMinutes(10));
        TempData[ImportState + "Done"] = issued.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + credentials;

        var delivery = "NoMail";
        foreach (var item in issued)
        {
            var status = await mail.SchoolSetup(item.Account, users);
            if (status == "Offline") delivery = "BatchOffline";
            if (status == "Sent" && delivery == "NoMail") delivery = "BatchSent";
        }
        TempData[ImportState + "Mail"] = delivery;
        return LocalRedirect($"/schools/{schoolId}/academic-years/{yearId}/{ImportDirectory}");
    }


    [HttpGet("{yearId:guid}/{directory:regex(^(teachers|roster)$)}/import/credentials/{token}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ImportCredentials(Guid schoolId, Guid yearId, string token, [FromServices] IMemoryCache cache, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct) || !Guid.TryParse(users.GetUserId(User), out var actor)) return Forbid();
        if (!CredentialChannel.Allowed(HttpContext)) return Forbid();
        if (token.Length != 32 || !cache.TryGetValue(CredentialsKey(token), out IssuedCredentials? issued) || issued is null ||
            issued.ActorId != actor || issued.SchoolId != schoolId || issued.YearId != yearId || issued.Teacher != TeacherImport)
            return NotFound();
        // Two simultaneous download requests can observe the same cache entry. Only one may consume it.
        if (!issued.TryClaim()) return NotFound();
        cache.Remove(CredentialsKey(token));
        Response.Headers.CacheControl = "no-store";
        if (issued.Workbook is not null && Request.Query["format"] == "xlsx")
            return File(issued.Workbook, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                TeacherImport ? "teachers-results.xlsx" : "students-results.xlsx");
        return File(issued.Csv, "text/csv; charset=utf-8",
            TeacherImport ? "teachers-results.csv" : "orbit-student-import-credentials.csv");
    }

    private static string CredentialsKey(string token) => "roster-import-credentials:" + token.ToUpperInvariant();
    private sealed record IssuedCredentials(Guid ActorId, Guid SchoolId, Guid YearId, byte[] Csv,
        byte[]? Workbook = null, bool Teacher = false)
    {
        private int claimed;
        public bool TryClaim() => Interlocked.Exchange(ref claimed, 1) == 0;
    }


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

    private IActionResult ImportFail(Guid schoolId, Guid yearId, string message)
    {
        TempData[ImportState + "Error"] = message;
        return LocalRedirect($"/schools/{schoolId}/academic-years/{yearId}/{ImportDirectory}");
    }

    private string ImportKey(string token) => ImportDirectory + "-import-rows:" + token.ToUpperInvariant();
    private sealed record PendingImport(Guid ActorId, Guid SchoolId, Guid YearId, IReadOnlyList<StudentExcelImport.Row> Rows);

    /// <summary>The uploaded rows, only for the manager who uploaded them and only for the same school and year.</summary>
    private PendingImport? FindImport(IMemoryCache cache, string? token, Guid actor, Guid schoolId, Guid yearId) =>
        token is { Length: 32 } && cache.TryGetValue(ImportKey(token), out PendingImport? pending) && pending is not null &&
        pending.ActorId == actor && pending.SchoolId == schoolId && pending.YearId == yearId ? pending : null;

    private Task<List<ImportDestination>> ReadImportDestinations(Guid schoolId, Guid yearId, CancellationToken ct) =>
        (from section in db.Set<Section>().AsNoTracking()
         join grade in db.Set<Grade>().AsNoTracking() on section.GradeId equals grade.Id
         where section.SchoolId == schoolId && section.AcademicYearId == yearId && section.Status == "Active" &&
             grade.SchoolId == schoolId && grade.Status == "Active" && grade.NumericLevel != null
         select new ImportDestination(section.Id, grade.NumericLevel!.Value, section.NormalizedName,
             grade.Name, section.Name)).ToListAsync(ct);

    private sealed record CheckedRow(StudentExcelImport.Row Source, ImportDestination? Destination, IReadOnlyList<string> Problems);

    /// <summary>
    /// The one place that decides whether a row can be imported. The preview shows its reasons and the confirmation runs it again,
    /// so what the manager saw and what is enforced are the same rules.
    /// </summary>
    private async Task<List<CheckedRow>> CheckImport(Guid schoolId, Guid yearId, IReadOnlyList<StudentExcelImport.Row> rows,
        IStringLocalizer<SchoolPagesResource> text, CancellationToken ct)
    {
        var destinations = TeacherImport ? new List<ImportDestination>() : await ReadImportDestinations(schoolId, yearId, ct);
        var canTeach = TeacherImport && await entitlements.CanAddTeacher(schoolId, ct);
        HashSet<string> Repeated(Func<StudentExcelImport.Row, string> value) => rows.Select(value).Where(x => x.Length > 0)
            .GroupBy(x => x, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (repeatedNames, repeatedEmails) = (Repeated(row => row.Name), Repeated(row => row.Email));
        var result = new List<CheckedRow>();
        foreach (var row in rows)
        {
            var problems = new List<string>();
            void Problem(string key, params object[] values) => problems.Add(text["School.Import." + key, values].Value);

            if (row.Name.Length == 0) Problem("NameMissing");
            else if (row.Name.Length is < 2 or > 160) Problem("NameInvalid");
            else if (repeatedNames.Contains(row.Name)) Problem("NameRepeated");
            else if (TeacherImport)
            {
                if (!canTeach) problems.Add(text["School.Directory.Closed"].Value);
                if (await (from member in db.Set<SchoolTeacher>()
                           join teacher in db.Set<TeacherRecord>() on member.TeacherId equals teacher.Id
                           where member.SchoolId == schoolId && teacher.FullName == row.Name
                           select member.Id).AnyAsync(ct))
                    problems.Add(text["School.Directory.NameExists"].Value);
            }
            else if (await (from schoolMember in db.Set<SchoolStudent>()
                            join record in db.Set<StudentRecord>() on schoolMember.StudentId equals record.Id
                            where schoolMember.SchoolId == schoolId && record.FullName == row.Name
                            select schoolMember.Id).AnyAsync(ct)) Problem("NameExists");

            if (row.Email.Length > 0 && (!row.HasEmail || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(row.Email)))
                Problem("EmailInvalid");
            else if (repeatedEmails.Contains(row.Email)) Problem("EmailRepeated");
            else if (row.Email.Length > 0 && (string.Equals(row.Email, OrbitAuthentication.DevelopmentAdminEmail, StringComparison.OrdinalIgnoreCase) ||
                await users.FindByEmailAsync(row.Email) is not null || await users.FindByNameAsync(row.Email) is not null)) Problem("EmailExists");

            if (TeacherImport)
            {
                result.Add(new CheckedRow(row, null, problems));
                continue;
            }
            if (row.Grade.Length == 0) Problem("GradeMissing");
            else if (row.Level is null) Problem("GradeInvalid");
            if (row.Section.Length == 0) Problem("SectionMissing");
            ImportDestination? destination = null;
            if (row.Level is byte level && row.Section.Length > 0)
            {
                destination = destinations.FirstOrDefault(item => item.Grade == level && NormalizeSectionName(item.Section) == NormalizeSectionName(row.Section));
                if (destination is null) Problem("SectionUnknown", level, row.Section);
                else if (!await entitlements.CanAddStudent(schoolId, yearId, destination.Id, ct)) Problem("Closed");
            }
            result.Add(new CheckedRow(row, destination, problems));
        }
        return result;
    }

    private sealed record ImportDestination(Guid Id, byte Grade, string Section,
        string GradeName, string SectionName);

    private static string SafeCsv(string value) => value.Length > 0 && value[0] is '=' or '+' or '-' or '@'
        ? "'" + value : value;
}
