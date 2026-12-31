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
using Orbit.Web.Routing;

namespace Orbit.Web.Controllers;

[AutoValidateAntiforgeryToken]
public sealed partial class AccountController(
    OrbitIdentityContext db,
    DbContextOptions<OrbitIdentityContext> databaseOptions,
    UserManager<OrbitUser> users,
    RoleManager<IdentityRole<Guid>> roles,
    SignInManager<OrbitUser> signIn, ISecurityMail securityMail, AccountMail accountMail, NotificationWriter notifications,
    IStringLocalizer<PublicPagesResource> publicText, IStringLocalizer<RegistrationResource> registrationText,
    SchoolLogoStorage schoolLogos, SubscriptionEntitlements entitlements, SchoolApplicationService applications) : Controller
{
    private bool HasDatabaseProvider => databaseOptions.Extensions.Any(extension => extension.Info.IsDatabaseProvider);

    private bool IsSchoolRegistration => Request.Path.StartsWithSegments(AppRoutes.SchoolRegister);
    private bool IsSchoolLogin => Request.Path.StartsWithSegments(AppRoutes.SchoolLogin);
    private string LoginViewName => IsSchoolLogin ? "SchoolLogin" : "Login";
    private static readonly string[] StudentOnlyPages =
        [AppRoutes.Practice, AppRoutes.Achievements, AppRoutes.StudentQuest];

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

    [HttpGet(AppRoutes.Login, Name = "Login"), HttpGet(AppRoutes.SchoolLogin, Name = "SchoolLogin", Order = 1)]
    public IActionResult Login(string? returnUrl, string? next)
    {
        var target = LocalTarget(returnUrl ?? next, "");
        ViewData["ReturnUrl"] = target;
        // Guests sent here from a Student-only page get a clear explanation instead of a bare sign-in form.
        ViewData["StudentOnlyNotice"] = StudentOnlyPages.Contains(target.Split('?', '#')[0], StringComparer.OrdinalIgnoreCase);
        return View(LoginViewName, new LoginInput());
    }

    [HttpPost(AppRoutes.Login), HttpPost(AppRoutes.SchoolLogin, Order = 1)]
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
            // Keep the field keys. Authentication failures below remain deliberately non-specific.
            foreach (var (key, entry) in ModelState)
            {
                if (entry.Errors.Count == 0) continue;
                entry.Errors.Clear();
                var message = key == nameof(input.Email)
                    ? publicText[string.IsNullOrWhiteSpace(input.Email) ? "Login.EmailRequired" : "Login.EmailInvalid"].Value
                    : key == nameof(input.Password) && string.IsNullOrWhiteSpace(input.Password)
                        ? publicText["Login.PasswordRequired"].Value : FormValidation.Invalid;
                ModelState.AddModelError(key, message);
            }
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

    [HttpGet(AppRoutes.Register, Name = "Register"), HttpGet(AppRoutes.SchoolRegister, Name = "SchoolRegister", Order = 1)]
    public async Task<IActionResult> Register(string? role)
    {
        if (!HasDatabaseProvider) return RegistrationUnavailable();
        return await RegistrationView(new RegisterInput
        {
            Role = IsSchoolRegistration || string.Equals(role, "school", StringComparison.OrdinalIgnoreCase) ? "School" :
                string.Equals(role, "teacher", StringComparison.OrdinalIgnoreCase) ? "Teacher" : "Student"
        });
    }

    private IActionResult RegistrationUnavailable()
    {
        Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        return View("RegistrationUnavailable");
    }

    [HttpPost(AppRoutes.Register), HttpPost(AppRoutes.SchoolRegister, Order = 1)]
    [RequestSizeLimit(32 * 1024 * 1024)]   // three files of up to 5 MB each; the extra room lets a larger file get a message instead of an error page
    public async Task<IActionResult> Register(RegisterInput input, CancellationToken cancellationToken)
    {
        input.Role = input.Role switch
        {
            "student" => "Student",
            "teacher" => "Teacher",
            "school" => "School",
            _ => input.Role
        };
        if (IsSchoolRegistration) input.Role = "School";
        if (!HasDatabaseProvider)
            return RegistrationUnavailable();
        LocalizeRegistrationModelErrors();
        var email = input.Email?.Trim();
        if (input.Role is not ("Student" or "Teacher" or "School")) ModelState.AddModelError(nameof(input.Role), registrationText["Registration.InvalidRole"]);
        if (input.Role != "School")
        {
            input.Name = input.Name?.Trim() ?? "";
            if (!SchoolApplicationRules.IsPersonName(input.Name))
                ModelState.AddModelError(nameof(input.Name), registrationText["Registration.PersonNameInvalid"]);
        }
        if (input.Role == "School")
        {
            input.OfficialEmail = email;   // the official school email is also the sign-in address
            SchoolApplicationRules.Normalize(input);
            SchoolApplicationRules.AddErrors(ModelState, input, registrationText, nameof(input.Email));
            if (input.ApplicantJobTitle is not ("Owner" or "Principal" or "Representative"))
                ModelState.AddModelError(nameof(input.ApplicantJobTitle), registrationText["SchoolApplication.RoleRequired"]);
        }
        else if (input.Role == "Teacher")
        {
            // Reuse the school's Jordanian phone normalization, then require a mobile for teachers.
            SchoolApplicationRules.Normalize(input);
            if (!SchoolApplicationRules.IsJordanMobilePhone(input.Phone))
                ModelState.AddModelError(nameof(input.Phone), registrationText["Registration.TeacherPhoneInvalid"]);
            if (input.SubjectId is null)
                ModelState.AddModelError(nameof(input.SubjectId), registrationText["Registration.SubjectUnavailable"]);
        }
        if (input.Role != "School" && email is not null && ModelState[nameof(input.Email)] is not { Errors.Count: > 0 } && !SchoolApplicationRules.IsEmail(email))
            ModelState.AddModelError(nameof(input.Email), registrationText["Registration.EmailInvalid"]);
        // After the rules above, which rewrite this field's errors.
        if (string.Equals(email, OrbitAuthentication.DevelopmentAdminEmail, StringComparison.OrdinalIgnoreCase))
            ModelState.AddModelError(nameof(input.Email), registrationText["Registration.EmailUnavailable"]);
        SubmissionAttachment? evidence = null, letter = null;
        if (input.Role == "School")
        {
            string? evidenceError = "SchoolApplication.EvidenceRequired", letterError = null;
            if (input.Evidence is not null) (evidence, evidenceError) = await SchoolApplicationService.ReadDocumentAsync(input.Evidence, cancellationToken);
            if (input.AuthorizationLetter is not null) (letter, letterError) = await SchoolApplicationService.ReadDocumentAsync(input.AuthorizationLetter, cancellationToken);
            if (evidenceError is not null) ModelState.AddModelError(nameof(input.Evidence), registrationText[evidenceError]);
            if (letterError is not null) ModelState.AddModelError(nameof(input.AuthorizationLetter), registrationText[letterError]);
            if (input.ApplicantJobTitle == "Representative" && letter is null && letterError is null)
                ModelState.AddModelError(nameof(input.AuthorizationLetter), registrationText["SchoolApplication.RepresentativeLetterRequired"]);
        }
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

        if (input.Role == "School" && (await users.FindByEmailAsync(email!) is not null ||
            await db.Set<SchoolApplication>().AnyAsync(x => x.IsActive && x.OfficialEmail == email, cancellationToken) ||
            await db.Set<School>().AnyAsync(x => x.Status != "Rejected" && x.Status != "Archived" && x.Contact == email, cancellationToken)))
        {
            ModelState.AddModelError(nameof(input.Email), registrationText["Registration.EmailUnavailable"]);
            return await RegistrationView(input);
        }
        if (input.Role == "School" && await applications.IsDuplicateAsync(input, null, cancellationToken))
        {
            ModelState.AddModelError("", registrationText["SchoolApplication.Duplicate"]);
            return await RegistrationView(input);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = new OrbitUser { Id = Guid.NewGuid(), Email = email, UserName = email,
            DisplayName = input.Role == "School" ? input.ApplicantName! : input.Name.Trim() };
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
                INSERT INTO dbo.UserProfiles (UserId, Contact, Location) VALUES ({user.Id}, {(input.Role == "Teacher" ? input.Phone : null)}, {(input.Role == "Teacher" ? Clean(input.TeacherLocation) : null)})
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
                var school = new School { Id = Guid.NewGuid() };
                db.Add(school);
                db.Add(new SchoolMembership { SchoolId = school.Id, UserId = user.Id, MembershipRole = "Manager" });
                db.Add(new SchoolRegistrationReview { SchoolId = school.Id, RequestedById = user.Id });
                await applications.SaveAsync(school, input, evidence, letter, cancellationToken);
                if (logo is not null) logoPath = await schoolLogos.StoreAsync(school.Id, logo, cancellationToken);
            }
            await transaction.CommitAsync(cancellationToken);
            committed = true;
        }
        catch (IdentityRejectedException error)
        {
            if (error.Result.Errors.Any(item => item.Code is "DuplicateEmail" or "DuplicateUserName"))
                ModelState.AddModelError(nameof(input.Email), registrationText["Registration.EmailExists"]);
            else if (error.Result.Errors.All(item => item.Code.StartsWith("Password", StringComparison.Ordinal)))
                ModelState.AddModelError(nameof(input.Password), registrationText["Registration.PasswordRules"]);
            else ModelState.AddModelError("", registrationText["Registration.CouldNotCreate"]);
            return await RegistrationView(input);
        }
        catch (Exception error) when (error is DbUpdateException or Microsoft.Data.SqlClient.SqlException or IOException or UnauthorizedAccessException)
        {
            ModelState.AddModelError("", registrationText[SchoolApplicationService.IsDuplicateError(error) ? "SchoolApplication.Duplicate" : "Registration.CouldNotCreate"]);
            return await RegistrationView(input);
        }
        finally
        {
            if (!committed && logoPath is not null) schoolLogos.RemoveFailedRegistration(logoPath);
        }
        if (input.Role == "School") await accountMail.ApplicationSubmitted(user.Id);
        TempData["RegistrationComplete"] = input.Role;
        return RedirectToAction(nameof(RegistrationComplete));
    }

    [AllowAnonymous, HttpGet(AppRoutes.RegistrationComplete)]
    public IActionResult RegistrationComplete()
    {
        if (TempData["RegistrationComplete"] is not string role || role is not ("Student" or "Teacher" or "School"))
            return LocalRedirect(AppRoutes.Register);
        return View(model: role);
    }

    [Authorize, HttpPost(AppRoutes.Logout)]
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
        if (user.MustChangePassword && input.CurrentPassword == input.NewPassword)
        {
            ModelState.AddModelError(nameof(input.NewPassword), ServerText.Say("اختر كلمة مرور مختلفة عن المؤقتة.", "Choose a password different from the temporary one."));
            return View(input);
        }
        var result = await users.ChangePasswordAsync(user, input.CurrentPassword, input.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                var field = error.Code == "PasswordMismatch" ? "CurrentPassword" :
                    error.Code.StartsWith("Password", StringComparison.Ordinal) ? "NewPassword" : "";
                ModelState.AddModelError(field, error.Description);
            }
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

    [Authorize, HttpGet(AppRoutes.Profile)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Profile(CancellationToken cancellationToken)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        if (user.MustChangePassword) return RedirectToAction(nameof(ChangePassword));
        ViewData["AccountEmail"] = user.Email;
        var schools = User.IsInRole("School") ? await ReadManagedSchools(user.Id, cancellationToken) : [];
        return View(new AccountSummary(user.DisplayName, schools));
    }

    [Authorize(Roles = "School")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpGet(AppRoutes.SchoolDashboard)]
    public async Task<IActionResult> SchoolDashboard(CancellationToken ct)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        var schools = await ReadManagedSchools(user.Id, ct);
        // This page only follows a registration that is not approved yet. A manager with a school to manage works in the dashboard.
        if (schools.Any(IsOpen)) return RedirectToAction(nameof(SchoolManagement));
        ViewData["InformationRequested"] = await (from request in db.Set<SchoolInformationRequest>()
            join review in db.Set<SchoolRegistrationReview>() on request.ReviewId equals review.Id
            where review.RequestedById == user.Id && review.Status == "Pending" && request.AnsweredAt == null
            select review.SchoolId).ToListAsync(ct);
        return View(new AccountSummary(user.DisplayName, schools));
    }

    private static bool IsOpen(SchoolLink school) => school.Status == "Approved" && school.MembershipStatus == "Active";

    [Authorize(Roles = "School")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpGet(AppRoutes.SchoolManagement)]
    public async Task<IActionResult> SchoolManagement(Guid? schoolId, CancellationToken ct)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        var managed = await ReadManagedSchools(user.Id, ct);
        var schools = managed.Where(IsOpen).ToList();
        if (schoolId is not null && !schools.Any(school => school.Id == schoolId)) return Forbid();
        // Nothing to manage yet: show how far the registration is. That page never sends such a manager back here.
        if (schools.Count == 0) return RedirectToAction(nameof(SchoolDashboard));
        ViewData["WaitingSchool"] = managed.FirstOrDefault(school => school.Status == "Pending")?.Name;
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

    private const string PersonalRoles = "Student,Teacher,School";

    // The authenticated subject is the only lookup key. Administrators retain their audited self-editor.
    private async Task<OrbitUser?> PersonalOwner(CancellationToken ct)
    {
        if (User.Identity?.IsAuthenticated != true || User.IsInRole("Admin") ||
            !Guid.TryParse(users.GetUserId(User), out var id)) return null;

        var owner = await db.Users.SingleOrDefaultAsync(u => u.Id == id && u.AccountStatus == "Active" &&
            !u.MustChangePassword, ct);
        if (owner is null) return null;
        var memberships = await users.GetRolesAsync(owner);
        if (memberships.Contains("Admin") || !memberships.Any(role =>
            (role is "Student" or "Teacher" or "School") && User.IsInRole(role))) return null;
        return owner;
    }

    [Authorize(Roles = PersonalRoles), HttpGet("/account/edit")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> EditProfile(CancellationToken ct)
    {
        var owner = await PersonalOwner(ct);
        if (owner is null) return Forbid();
        var row = await db.Set<UserProfile>().AsNoTracking().SingleOrDefaultAsync(p => p.UserId == owner.Id, ct);
        return row is null ? NotFound() : View(new ProfileEdit
        {
            FullName = owner.DisplayName, Address = row.Address, Contact = row.Contact, Location = row.Location,
            Version = Convert.ToHexString(row.Version), AccountVersion = Convert.ToHexString(owner.Version)
        });
    }

    [Authorize(Roles = PersonalRoles), HttpPost("/account/edit")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> EditProfile([FromForm] ProfileEdit input, CancellationToken ct)
    {
        var owner = await PersonalOwner(ct);
        if (owner is null) return Forbid();
        var profile = await db.Set<UserProfile>().SingleOrDefaultAsync(p => p.UserId == owner.Id, ct);
        if (profile is null) return NotFound();

        var name = Clean(input.FullName);
        if (name is not null && name != owner.DisplayName && !SchoolApplicationRules.IsPersonName(name))
            ModelState.AddModelError(nameof(input.FullName), registrationText["Registration.PersonNameInvalid"]);

        // Teacher registration stores a mobile in Contact. Leave older free-text contacts untouched
        // when editing other fields. Never turn a personal number into an Identity recovery factor.
        var phone = Clean(input.Contact);
        if (phone != profile.Contact)
        {
            phone = SchoolApplicationRules.CanonicalPhone(phone);
            if (User.IsInRole("Teacher") && !SchoolApplicationRules.IsJordanMobilePhone(phone))
                ModelState.AddModelError(nameof(input.Contact), registrationText["Registration.TeacherPhoneInvalid"]);
            else if (phone is not null && (!new PhoneAttribute().IsValid(phone) ||
                phone.Count(char.IsDigit) is < 7 or > 15))
                ModelState.AddModelError(nameof(input.Contact), ServerText.Say("أدخل رقم هاتف صحيحًا.", "Enter a valid phone number."));
        }
        if (input.Version != Convert.ToHexString(profile.Version) || input.AccountVersion != Convert.ToHexString(owner.Version))
            return ProfileConflict(input);
        if (!ModelState.IsValid) return View(input);

        // One EF save checks both row versions and commits the account, profile and live roster together.
        // School registration records and historical application snapshots are deliberately separate.
        var now = DateTime.UtcNow;
        if (owner.DisplayName != name)
        {
            owner.DisplayName = name!;
            var student = await db.Set<StudentRecord>().SingleOrDefaultAsync(s => s.UserId == owner.Id, ct);
            var teacher = await db.Set<TeacherRecord>().SingleOrDefaultAsync(t => t.UserId == owner.Id, ct);
            if (student is not null) { student.FullName = owner.DisplayName; student.UpdatedAt = now; }
            if (teacher is not null) { teacher.FullName = owner.DisplayName; teacher.UpdatedAt = now; }
        }
        owner.UpdatedAt = profile.UpdatedAt = now;
        profile.Address = Clean(input.Address);
        profile.Contact = phone;
        profile.Location = Clean(input.Location);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return ProfileConflict(input); }
        return RedirectToAction(nameof(Profile));
    }

    private ViewResult ProfileConflict(ProfileEdit input)
    {
        ModelState.AddModelError("", ServerText.Say("تغيّر الملف الشخصي. أعد تحميل الصفحة قبل الحفظ.",
            "Your profile changed. Reload the page before saving."));
        return View("EditProfile", input);
    }

    // No target ID, role, status, login email or school registration fields are bindable.
    public sealed class ProfileEdit
    {
        [Required, StringLength(160)] public string FullName { get; set; } = "";
        [StringLength(300)] public string? Address { get; set; }
        [StringLength(200)] public string? Contact { get; set; }
        [StringLength(200)] public string? Location { get; set; }
        [Required] public string? Version { get; set; }
        [Required] public string? AccountVersion { get; set; }
    }

    [HttpGet(AppRoutes.AccessDenied)]
    public IActionResult AccessDenied() => StatusCode(403);

    private async Task<IActionResult> RegistrationView(RegisterInput input)
    {
        var english = OrbitCulture.Code == "en";
        ViewData["Subjects"] = HasDatabaseProvider
            ? await db.Set<SubjectCatalogEntry>().AsNoTracking().Where(row => row.IsActive)
                .OrderBy(row => row.NameEn)
                .Select(row => new SubjectOption(row.Id, english ? row.NameEn : row.NameAr ?? row.NameEn, row.Code)).ToListAsync()
            : new List<SubjectOption>();
        return View("UnifiedRegistration", input);
    }

    // Code lets the page choose a fitting picture for a subject. Names can be edited, codes stay.
    public sealed record SubjectOption(Guid Id, string Name, string Code);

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

    // Sign out only accepts a post, so it is never a place to return to: opening it after sign-in would show "not found".
    private string LocalTarget(string? url, string fallback) =>
        Url.IsLocalUrl(url) && !url!.EndsWith("/logout", StringComparison.OrdinalIgnoreCase) ? url : fallback;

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

    /// <summary>One form for every role. For a school, Name is the school name and ApplicantName is the person.</summary>
    public sealed class RegisterInput : SchoolApplicationInput
    {
        [Required, EmailAddress, StringLength(256)] public string Email { get; set; } = "";
        [Required, StringLength(256, MinimumLength = 10)] public string Password { get; set; } = "";
        [Required, Compare(nameof(Password))] public string ConfirmPassword { get; set; } = "";
        [Required] public string Role { get; set; } = "Student";
        public Guid? SubjectId { get; set; }
        [StringLength(800)] public string? Qualification { get; set; }
        [Range(0, 60)] public byte? ExperienceYears { get; set; }
        [StringLength(200)] public string? TeacherLocation { get; set; }
        public IFormFile? Logo { get; set; }
    }

    public sealed class PasswordInput
    {
        [Required, StringLength(256)] public string CurrentPassword { get; set; } = "";
        [Required, StringLength(256, MinimumLength = 10)] public string NewPassword { get; set; } = "";
        [Required, Compare(nameof(NewPassword))] public string ConfirmPassword { get; set; } = "";
    }
}
