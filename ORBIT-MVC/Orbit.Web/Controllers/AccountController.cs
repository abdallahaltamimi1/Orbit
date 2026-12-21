using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Orbit.Web.Data;
using Orbit.Web.Models;
using Orbit.Web.Resources;

namespace Orbit.Web.Controllers;

[AutoValidateAntiforgeryToken]
public sealed partial class AccountController(
    OrbitIdentityContext db,
    DbContextOptions<OrbitIdentityContext> databaseOptions,
    UserManager<OrbitUser> users,
    RoleManager<IdentityRole<Guid>> roles,
    SignInManager<OrbitUser> signIn, ISecurityMail securityMail, NotificationWriter notifications,
    IStringLocalizer<PublicPagesResource> publicText, IStringLocalizer<RegistrationResource> registrationText,
    SchoolLogoStorage schoolLogos, SubscriptionEntitlements entitlements) : Controller
{
    private bool HasDatabaseProvider => databaseOptions.Extensions.Any(extension => extension.Info.IsDatabaseProvider);

    private bool IsSchoolLogin => Request.Path.StartsWithSegments("/school-login");
    private string LoginViewName => IsSchoolLogin ? "SchoolLogin" : "Login";
    private static readonly string[] StudentOnlyPages =
        ["/practice/practice.html", "/quiz/quiz.html", "/result/result.html", "/achievements/achievements.html"];

    [AllowAnonymous]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpGet("/account/session")]
    public async Task<IActionResult> Session()
    {
        if (User.Identity?.IsAuthenticated != true)
            return Json(new { isAuthenticated = false, displayName = (string?)null, role = (string?)null });

        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();

        return Json(new
        {
            isAuthenticated = true,
            displayName = user.DisplayName,
            role = User.FindFirstValue(ClaimTypes.Role)
        });
    }

    [HttpGet("/login"), HttpGet("/login/login.html"), HttpGet("/school-login/school-login.html")]
    public IActionResult Login(string? returnUrl, string? next)
    {
        var target = LocalTarget(returnUrl ?? next, "");
        ViewData["ReturnUrl"] = target;
        // Guests sent here from a Student-only page get a clear explanation instead of a bare sign-in form.
        ViewData["StudentOnlyNotice"] = StudentOnlyPages.Contains(target.Split('?', '#')[0], StringComparer.OrdinalIgnoreCase);
        return View(LoginViewName, new LoginInput());
    }

    [HttpPost("/login"), HttpPost("/school-login/school-login.html")]
    public async Task<IActionResult> Login(LoginInput input, string? returnUrl)
    {
        ViewData["ReturnUrl"] = LocalTarget(returnUrl, "");
        if (!HasDatabaseProvider)
        {
            if (!IsSchoolLogin) return StatusCode(503);
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            ModelState.AddModelError("", publicText["Login.Unavailable"]);
            return View(LoginViewName, input);
        }
        if (!ModelState.IsValid)
        {
            ModelState.Clear();
            ModelState.AddModelError("", publicText["Login.InvalidInput"]);
            return View(LoginViewName, input);
        }
        var user = await users.FindByEmailAsync(input.Email.Trim());
        if (user is { AccountStatus: "Active" } && (!IsSchoolLogin || await users.IsInRoleAsync(user, "School")))
        {
            var result = await signIn.PasswordSignInAsync(user, input.Password, input.RememberMe, lockoutOnFailure: true);
            if (result.Succeeded)
            {
                var home = WorkspaceNavigation.HomeForRoles(await users.GetRolesAsync(user));
                var destination = LocalTarget(returnUrl, home);
                return user.MustChangePassword
                    ? RedirectToAction(nameof(ChangePassword), new { returnUrl = destination })
                    : LocalRedirect(destination);
            }
        }
        ModelState.AddModelError("", publicText["Login.InvalidCredentials"]);
        return View(LoginViewName, input);
    }

    [HttpGet("/register"), HttpGet("/registration/registration.html"), HttpGet("/school-registration/school-registration.html")]
    public async Task<IActionResult> Register(string? role)
    {
        if (!HasDatabaseProvider) return RegistrationUnavailable();
        return await RegistrationView(new RegisterInput
        {
            Role = Request.Path.StartsWithSegments("/school-registration") ? "School" :
                string.Equals(role, "teacher", StringComparison.OrdinalIgnoreCase) ? "Teacher" :
                string.Equals(role, "school", StringComparison.OrdinalIgnoreCase) ? "School" : "Student"
        });
    }

    private IActionResult RegistrationUnavailable()
    {
        Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        return View("RegistrationUnavailable");
    }

    [HttpPost("/register"), HttpPost("/registration/registration.html"), HttpPost("/school-registration/school-registration.html")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> Register(RegisterInput input, CancellationToken cancellationToken)
    {
        input.Role = input.Role switch
        {
            "student" => "Student",
            "teacher" => "Teacher",
            "school" => "School",
            _ => input.Role
        };
        if (Request.Path.StartsWithSegments("/school-registration")) input.Role = "School";
        if (!HasDatabaseProvider)
            return RegistrationUnavailable();
        LocalizeRegistrationModelErrors();
        var email = input.Email?.Trim();
        if (string.Equals(email, OrbitAuthentication.DevelopmentAdminEmail, StringComparison.OrdinalIgnoreCase))
            ModelState.AddModelError(nameof(input.Email), registrationText["Registration.EmailUnavailable"]);
        if (input.Role is not ("Student" or "Teacher" or "School")) ModelState.AddModelError(nameof(input.Role), registrationText["Registration.InvalidRole"]);
        if (string.IsNullOrWhiteSpace(input.Name)) ModelState.AddModelError(nameof(input.Name), registrationText["Registration.NameRequired"]);
        if (input.Role == "School")
        {
            if (string.IsNullOrWhiteSpace(input.Location)) ModelState.AddModelError(nameof(input.Location), registrationText["Registration.FieldRequired"]);
            if (string.IsNullOrWhiteSpace(input.Contact)) ModelState.AddModelError(nameof(input.Contact), registrationText["Registration.FieldRequired"]);
            if (input.SchoolType is not ("Private" or "Public" or "International"))
                ModelState.AddModelError(nameof(input.SchoolType), registrationText["Registration.SchoolTypeInvalid"]);
        }
        var levels = (input.Levels ?? "").Split([',', '،'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(level => level.Normalize(System.Text.NormalizationForm.FormKC).ToLowerInvariant()).Distinct().ToArray();
        if (input.Role == "School" && (levels.Length == 0 || levels.Length > 20 || levels.Any(level => level.Length > 40)))
            ModelState.AddModelError(nameof(input.Levels), registrationText["Registration.InvalidLevels"]);
        if (input.Role == "School" && !string.IsNullOrWhiteSpace(input.Website) &&
            (!Uri.TryCreate(input.Website, UriKind.Absolute, out var website) || website.Scheme != Uri.UriSchemeHttps))
            ModelState.AddModelError(nameof(input.Website), registrationText["Registration.WebsiteInvalid"]);
        SubmissionAttachment? logo = null;
        var invalidLogo = false;
        if (input.Logo is { Length: > 0 })
        {
            logo = input.Role == "School"
                ? await SubmissionUploads.Read(input.Logo, new SubmissionUploadLimits { FileBytes = 5 * 1024 * 1024 }, cancellationToken)
                : null;
            invalidLogo = logo is null || logo.ContentType is not ("image/png" or "image/jpeg" or "image/webp");
            if (invalidLogo) ModelState.AddModelError(nameof(input.Logo), registrationText["Registration.LogoInvalid"]);
        }
        if (!ModelState.IsValid)
            return await RegistrationView(input);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = new OrbitUser { Id = Guid.NewGuid(), Email = email, UserName = email, DisplayName = input.Name.Trim() };
        string? logoPath = null;
        var committed = false;
        try
        {
            if (input.Role == "Teacher" && input.SubjectId is Guid subjectId &&
                !await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] FROM dbo.SubjectCatalog WHERE Id = {subjectId} AND IsActive = 1").AnyAsync(cancellationToken))
            {
                ModelState.AddModelError(nameof(input.SubjectId), registrationText["Registration.SubjectUnavailable"]);
                return await RegistrationView(input);
            }
            if (!await roles.RoleExistsAsync(input.Role))
                Require(await roles.CreateAsync(new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = input.Role }));
            Require(await users.CreateAsync(user, input.Password));
            Require(await users.AddToRoleAsync(user, input.Role));
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO dbo.UserProfiles (UserId, Location) VALUES ({user.Id}, {(input.Role == "Teacher" ? Clean(input.TeacherLocation) : null)})
                """, cancellationToken);
            if (input.Role == "Student")
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO dbo.Students (UserId, FullName) VALUES ({user.Id}, {user.DisplayName})
                    """, cancellationToken);
            else if (input.Role == "Teacher")
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO dbo.Teachers (UserId, FullName, Qualification, ExperienceYears, PrimarySubjectId)
                    VALUES ({user.Id}, {user.DisplayName}, {Clean(input.Qualification)}, {input.ExperienceYears}, {input.SubjectId})
                    """, cancellationToken);
            else
            {
                var school = new School
                {
                    Id = Guid.NewGuid(),
                    Name = user.DisplayName,
                    NormalizedName = user.DisplayName.ToUpperInvariant(),
                    Type = input.SchoolType!,
                    Location = input.Location!.Trim(),
                    Contact = input.Contact!.Trim(),
                    Website = Clean(input.Website),
                    Description = Clean(input.Description)
                };
                db.Add(school);
                db.Add(new SchoolMembership { SchoolId = school.Id, UserId = user.Id, MembershipRole = "Manager" });
                db.Add(new SchoolRegistrationReview { SchoolId = school.Id, RequestedById = user.Id });
                db.AddRange(levels.Select(level => new SchoolLevel { SchoolId = school.Id, LevelCode = level }));
                await db.SaveChangesAsync(cancellationToken);
                if (logo is not null) logoPath = await schoolLogos.StoreAsync(school.Id, logo, cancellationToken);
            }
            await transaction.CommitAsync(cancellationToken);
            committed = true;
        }
        catch (IdentityRejectedException error)
        {
            if (error.Result.Errors.Any(item => item.Code is "DuplicateEmail" or "DuplicateUserName"))
                ModelState.AddModelError(nameof(input.Email), registrationText["Registration.EmailExists"]);
            else ModelState.AddModelError("", registrationText["Registration.CouldNotCreate"]);
            return await RegistrationView(input);
        }
        catch (Exception error) when (error is DbUpdateException or Microsoft.Data.SqlClient.SqlException or IOException or UnauthorizedAccessException)
        {
            ModelState.AddModelError("", registrationText["Registration.CouldNotCreate"]);
            return await RegistrationView(input);
        }
        finally
        {
            if (!committed && logoPath is not null) schoolLogos.RemoveFailedRegistration(logoPath);
        }
        return RedirectToAction(nameof(Login));
    }

    [Authorize, HttpPost("/logout")]
    public async Task<IActionResult> Logout()
    {
        await signIn.SignOutAsync();
        return Redirect("/");
    }

    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [Authorize, HttpGet("/account/change-password")]
    public IActionResult ChangePassword(string? returnUrl)
    {
        ViewData["ReturnUrl"] = LocalTarget(returnUrl, CurrentHome());
        return View(new PasswordInput());
    }

    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [Authorize, HttpPost("/account/change-password")]
    public async Task<IActionResult> ChangePassword(PasswordInput input, string? returnUrl, CancellationToken cancellationToken)
    {
        ViewData["ReturnUrl"] = LocalTarget(returnUrl, CurrentHome());
        if (!ModelState.IsValid) return View(input);
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var result = await users.ChangePasswordAsync(user, input.CurrentPassword, input.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors) ModelState.AddModelError("", error.Description);
            return View(input);
        }
        user.MustChangePassword = false;
        user.PasswordChangedAt = user.UpdatedAt = DateTime.UtcNow;
        var update = await users.UpdateAsync(user);
        if (!update.Succeeded)
        {
            foreach (var error in update.Errors) ModelState.AddModelError("", error.Description);
            return View(input);
        }
        await notifications.Security(user.Id, "تم تغيير كلمة مرور حسابك.", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await signIn.RefreshSignInAsync(user);
        // Preserve a safe deep link after the required password change.
        return LocalRedirect(LocalTarget(returnUrl, CurrentHome()));
    }

    [Authorize, HttpGet("/account"), HttpGet("/account-profile/account-profile.html")]
    public async Task<IActionResult> Profile(CancellationToken cancellationToken)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        if (user.MustChangePassword) return RedirectToAction(nameof(ChangePassword));
        var schools = User.IsInRole("School") ? await ReadManagedSchools(user.Id, cancellationToken) : [];
        return View(new AccountSummary(user.DisplayName, schools));
    }

    [Authorize(Roles = "School")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpGet("/school-dashboard/school-dashboard.html")]
    public async Task<IActionResult> SchoolDashboard(CancellationToken ct)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        var schools = await ReadManagedSchools(user.Id, ct);
        // Real counts per approved school: published openings, applications waiting for review, upcoming interviews, roster sizes.
        var stats = new Dictionary<Guid, SchoolStats>();
        foreach (var school in schools.Where(row => row.Status == "Approved" && row.MembershipStatus == "Active"))
        {
            var now = DateTimeOffset.UtcNow;
            stats[school.Id] = new SchoolStats(
                await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM dbo.Opportunities WHERE SchoolId = {school.Id} AND Status = 'Published'").SingleAsync(ct),
                await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM dbo.Applications WHERE SchoolId = {school.Id} AND Status = 'Pending'").SingleAsync(ct),
                await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM dbo.RecruitmentInterviews WHERE SchoolId = {school.Id} AND Status = 'Scheduled' AND StartAt >= {now}").SingleAsync(ct),
                await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM dbo.SchoolTeachers WHERE SchoolId = {school.Id} AND Status = 'Active'").SingleAsync(ct),
                await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM dbo.SchoolStudents WHERE SchoolId = {school.Id} AND Status = 'Enrolled'").SingleAsync(ct));
        }
        ViewData["SchoolStats"] = stats;
        return View(new AccountSummary(user.DisplayName, schools));
    }

    public sealed record SchoolStats(int Openings, int PendingApplications, int UpcomingInterviews, int Teachers, int Students);

    [Authorize(Roles = "School")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpGet("/school-management/school-management.html")]
    public async Task<IActionResult> SchoolManagement(Guid? schoolId, CancellationToken ct)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        var schools = (await ReadManagedSchools(user.Id, ct))
            .Where(school => school.Status == "Approved" && school.MembershipStatus == "Active").ToList();
        if (schoolId is not null && !schools.Any(school => school.Id == schoolId)) return Forbid();
        var current = schools.FirstOrDefault(school => school.Id == schoolId) ?? schools.FirstOrDefault();
        ViewData["Home"] = current is null ? null : await ReadSchoolHome(current, ct);
        return View(schools);
    }

    private Task<List<SchoolLink>> ReadManagedSchools(Guid userId, CancellationToken cancellationToken) =>
        db.Database.SqlQuery<SchoolLink>($"""
                SELECT school.Id, school.Name, school.Status, membership.Status AS MembershipStatus
                FROM dbo.SchoolMemberships AS membership
                INNER JOIN dbo.Schools AS school ON school.Id = membership.SchoolId
                WHERE membership.UserId = {userId} AND membership.MembershipRole = 'Manager' AND membership.EndedAt IS NULL
                ORDER BY school.Name
                """).ToListAsync(cancellationToken);

    [Authorize, HttpGet("/account/edit")]
    public async Task<IActionResult> EditProfile(CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var id)) return Challenge();
        var row = await db.Database.SqlQuery<ProfileRow>($"""
            SELECT Address, Contact, Location, Version FROM dbo.UserProfiles WHERE UserId = {id}
            """).SingleOrDefaultAsync(ct);
        return row is null ? NotFound() : View(new ProfileEdit
        {
            Address = row.Address, Contact = row.Contact, Location = row.Location, Version = Convert.ToHexString(row.Version)
        });
    }

    [Authorize, HttpPost("/account/edit")]
    public async Task<IActionResult> EditProfile(ProfileEdit input, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var id)) return Challenge();
        if (!ModelState.IsValid) return View(input);
        if (input.Version is not { Length: 16 } || !input.Version.All(Uri.IsHexDigit)) return BadRequest();
        var version = Convert.FromHexString(input.Version);
        var updated = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.UserProfiles SET Address = {Clean(input.Address)}, Contact = {Clean(input.Contact)},
                Location = {Clean(input.Location)}, UpdatedAt = SYSUTCDATETIME()
            WHERE UserId = {id} AND Version = {version} AND EXISTS
                (SELECT 1 FROM dbo.AspNetUsers WHERE Id={id} AND AccountStatus='Active' AND MustChangePassword=0)
            """, ct);
        return updated == 1 ? RedirectToAction(nameof(Profile)) : Conflict(Orbit.Web.ServerText.Say("تغيّر الملف الشخصي. أعد تحميل الصفحة.", "The profile changed. Reload the page."));
    }

    public sealed record ProfileRow(string? Address, string? Contact, string? Location, byte[] Version);

    public sealed class ProfileEdit
    {
        [StringLength(300)] public string? Address { get; set; }
        [StringLength(200)] public string? Contact { get; set; }
        [StringLength(200)] public string? Location { get; set; }
        [Required] public string? Version { get; set; }
    }

    [HttpGet("/access-denied")]
    public IActionResult AccessDenied() => StatusCode(403);

    private async Task<IActionResult> RegistrationView(RegisterInput input)
    {
        ViewData["Subjects"] = HasDatabaseProvider
            ? await db.Database.SqlQuery<SubjectOption>($"""
                SELECT Id, COALESCE(NameAr, NameEn) AS Name FROM dbo.SubjectCatalog WHERE IsActive = 1 ORDER BY NameEn
                """).ToListAsync()
            : new List<SubjectOption>();
        var view = Request.Path.StartsWithSegments("/school-registration") ? "SchoolRegistration" : "LegacyRegistration";
        return View(view, input);
    }

    public sealed record SubjectOption(Guid Id, string Name);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private void LocalizeRegistrationModelErrors()
    {
        foreach (var (field, state) in ModelState)
        {
            if (state.Errors.Count == 0) continue;
            var key = string.IsNullOrWhiteSpace(state.AttemptedValue) ? "Registration.FieldRequired" : field switch
            {
                nameof(RegisterInput.Email) => "Registration.EmailInvalid",
                nameof(RegisterInput.Password) => "Registration.PasswordInvalid",
                nameof(RegisterInput.ConfirmPassword) => "Registration.PasswordMismatch",
                nameof(RegisterInput.ExperienceYears) => "Registration.ExperienceInvalid",
                _ => "Registration.FieldInvalid"
            };
            state.Errors.Clear();
            ModelState.AddModelError(field, registrationText[key]);
        }
    }

    private string CurrentHome() => WorkspaceNavigation.HomeForRoles(User.FindAll(ClaimTypes.Role).Select(claim => claim.Value));

    private string LocalTarget(string? url, string fallback) => Url.IsLocalUrl(url) ? url! : fallback;

    private static void Require(IdentityResult result)
    {
        if (!result.Succeeded) throw new IdentityRejectedException(result);
    }

    private sealed class IdentityRejectedException(IdentityResult result) : Exception
    {
        public IdentityResult Result { get; } = result;
    }

    public sealed record SchoolLink(Guid Id, string Name, string Status, string MembershipStatus);
    public sealed record AccountSummary(string DisplayName, IReadOnlyList<SchoolLink> Schools);

    public sealed class LoginInput
    {
        [Required, EmailAddress, StringLength(256)] public string Email { get; set; } = "";
        [Required, StringLength(256)] public string Password { get; set; } = "";
        public bool RememberMe { get; set; }
    }

    public sealed class RegisterInput
    {
        [Required, StringLength(160)] public string Name { get; set; } = "";
        [Required, EmailAddress, StringLength(256)] public string Email { get; set; } = "";
        [Required, StringLength(256, MinimumLength = 10)] public string Password { get; set; } = "";
        [Required, Compare(nameof(Password))] public string ConfirmPassword { get; set; } = "";
        [Required] public string Role { get; set; } = "Student";
        [StringLength(200)] public string? Location { get; set; }
        [StringLength(200)] public string? Contact { get; set; }
        public string? SchoolType { get; set; }
        public Guid? SubjectId { get; set; }
        [StringLength(1000)] public string? Levels { get; set; }
        [StringLength(800)] public string? Qualification { get; set; }
        [Range(0, 60)] public byte? ExperienceYears { get; set; }
        [StringLength(200)] public string? TeacherLocation { get; set; }
        [StringLength(2000)] public string? Website { get; set; }
        [StringLength(4000)] public string? Description { get; set; }
        public IFormFile? Logo { get; set; }
    }

    public sealed class PasswordInput
    {
        [Required, StringLength(256)] public string CurrentPassword { get; set; } = "";
        [Required, StringLength(256, MinimumLength = 10)] public string NewPassword { get; set; } = "";
        [Required, Compare(nameof(NewPassword))] public string ConfirmPassword { get; set; } = "";
    }
}
