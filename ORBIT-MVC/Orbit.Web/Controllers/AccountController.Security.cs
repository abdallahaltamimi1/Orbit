using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Routing;

namespace Orbit.Web.Controllers;

public sealed partial class AccountController
{
    private const string RecoveryPolicy = "account-recovery";
    private const string GenericMail = "إذا كان الطلب صالحًا وكانت خدمة البريد متاحة، فستصلك تعليمات المتابعة.";
    private const string InvalidLink = "الرابط غير صالح أو منتهي الصلاحية. اطلب رابطًا جديدًا.";

    [AllowAnonymous, HttpGet("/account/forgot-password")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult ForgotPassword() => View(new EmailInput());

    [AllowAnonymous, HttpPost("/account/forgot-password"), EnableRateLimiting(RecoveryPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ForgotPassword(EmailInput input, [FromServices] ILogger<AccountController> logger, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View(input);
        if (!HasDatabaseProvider || !securityMail.Available)
        {
            logger.LogWarning("Password recovery delivery is unavailable.");
            return MailResult(GenericMail);
        }
        var user = await users.FindByEmailAsync(input.Email.Trim());
        if (user is { AccountStatus: "Active", MustChangePassword: false })
        {
            var now = DateTimeOffset.UtcNow;
            var threshold = now.AddMinutes(-2);
            var claimed = await db.Users.Where(row => row.Id == user.Id && row.AccountStatus == "Active" && !row.MustChangePassword &&
                row.NormalizedEmail == user.NormalizedEmail && (row.LastRecoveryMailAt == null || row.LastRecoveryMailAt < threshold))
                .ExecuteUpdateAsync(update => update.SetProperty(row => row.LastRecoveryMailAt, now), ct);
            if (claimed == 1)
            {
                var code = Encode(await users.GeneratePasswordResetTokenAsync(user));
                await accountMail.PasswordReset(user.Email!, user.Id, code);
            }
        }
        return MailResult(GenericMail);
    }

    [AllowAnonymous, HttpGet("/account/set-password")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult SetSchoolPassword()
    {
        ViewData["SchoolSetup"] = true;
        return View("ResetPassword", new ResetInput());
    }

    [AllowAnonymous, HttpPost("/account/set-password"), EnableRateLimiting(RecoveryPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> SetSchoolPassword(ResetInput input, CancellationToken ct)
    {
        ViewData["SchoolSetup"] = true;
        if (!HasDatabaseProvider || !ModelState.IsValid) return View("ResetPassword", input);
        if (Decode(input.Token) is not string token) return InvalidReset(input);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAccount(input.Id, ct)) return InvalidReset(input);
        var account = await users.FindByIdAsync(input.Id.ToString());
        if (account is null) return InvalidReset(input);
        await db.Entry(account).ReloadAsync(ct);
        if (account is not { AccountStatus: "Active", MustChangePassword: true, ProvisionedSchoolId: not null } ||
            !await users.VerifyUserTokenAsync(account, users.Options.Tokens.PasswordResetTokenProvider, AccountMail.SetupPurpose, token))
            return InvalidReset(input);

        // Identity rotates the security stamp on success, retiring both the link and temporary password.
        if (await users.CheckPasswordAsync(account, input.NewPassword))
        {
            ModelState.AddModelError(nameof(input.NewPassword), ServerText.Say("اختر كلمة مرور مختلفة عن المؤقتة.", "Choose a password different from the temporary one."));
            return View("ResetPassword", input);
        }
        account.MustChangePassword = false;
        account.PasswordChangedAt = account.UpdatedAt = DateTime.UtcNow;
        var result = await users.ResetPasswordAsync(account, await users.GeneratePasswordResetTokenAsync(account), input.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                var field = error.Code == "PasswordMismatch" ? "CurrentPassword" :
                    error.Code.StartsWith("Password", StringComparison.Ordinal) ? "NewPassword" : "";
                ModelState.AddModelError(field, error.Description);
            }
            return View("ResetPassword", input);
        }
        await notifications.Security(account.Id, "تم تعيين كلمة مرور حسابك.", ct);
        await transaction.CommitAsync(ct);
        await signIn.SignOutAsync();
        return Redirect(AppRoutes.Login);
    }


    [AllowAnonymous, HttpGet("/account/reset-password")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult ResetPassword() => View(new ResetInput());

    [AllowAnonymous, HttpPost("/account/reset-password"), EnableRateLimiting(RecoveryPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ResetPassword(ResetInput input, CancellationToken ct)
    {
        if (!HasDatabaseProvider || !ModelState.IsValid) return View(input);
        if (Decode(input.Token) is not string token) return InvalidReset(input);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAccount(input.Id, ct)) return InvalidReset(input);
        var user = await users.FindByIdAsync(input.Id.ToString());
        if (user is not { AccountStatus: "Active", MustChangePassword: false }) return InvalidReset(input);
        await db.Entry(user).ReloadAsync(ct);
        if (user.AccountStatus != "Active" || user.MustChangePassword) return InvalidReset(input);
        user.PasswordChangedAt = user.UpdatedAt = DateTime.UtcNow;
        var result = await users.ResetPasswordAsync(user, token, input.NewPassword);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(error => error.Code == "InvalidToken")) return InvalidReset(input);
            foreach (var error in result.Errors)
            {
                var field = error.Code == "PasswordMismatch" ? "CurrentPassword" :
                    error.Code.StartsWith("Password", StringComparison.Ordinal) ? "NewPassword" : "";
                ModelState.AddModelError(field, error.Description);
            }
            return View(input);
        }
        await notifications.Security(user.Id, "تمت إعادة تعيين كلمة مرور حسابك.", ct);
        await transaction.CommitAsync(ct);
        await signIn.SignOutAsync();
        return Redirect(AppRoutes.Login);
    }

    [Authorize, HttpGet("/account/change-email")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ChangeEmail()
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        ViewData["CurrentEmail"] = user.Email;
        return View(new ChangeEmailInput());
    }

    [Authorize, HttpPost("/account/change-email"), EnableRateLimiting(RecoveryPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ChangeEmail(ChangeEmailInput input, [FromServices] ILogger<AccountController> logger, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var id)) return Challenge();
        var email = input.Email?.Trim() ?? "";
        if (email.Length > 0 && !SchoolApplicationRules.IsEmail(email) &&
            ModelState[nameof(input.Email)]?.Errors.Count is not > 0) ModelState.AddModelError(nameof(input.Email), registrationText["Registration.EmailInvalid"]);
        if (!ModelState.IsValid)
        {
            ViewData["CurrentEmail"] = (await users.GetUserAsync(User))?.Email;
            return View(input);
        }
        if (!securityMail.Available)
        {
            logger.LogWarning("Email confirmation delivery is unavailable.");
            ModelState.AddModelError("", ServerText.Say("خدمة التحقق من البريد غير متاحة حاليًا. حاول لاحقًا.",
                "Email verification is currently unavailable. Please try again later."));
            ViewData["CurrentEmail"] = (await users.GetUserAsync(User))?.Email;
            return View(input);
        }
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAccount(id, ct)) return Challenge();
        var user = await users.FindByIdAsync(id.ToString());
        if (user is null) return Challenge();
        await db.Entry(user).ReloadAsync(ct);
        ViewData["CurrentEmail"] = user.Email;
        if (user.AccountStatus != "Active" || user.MustChangePassword) return Forbid();
        if (!await users.CheckPasswordAsync(user, input.CurrentPassword))
            return ErrorEmail(input, nameof(input.CurrentPassword), ServerText.Say("كلمة المرور الحالية غير صحيحة.", "The current password is incorrect."));
        if (await EmailTaken(email, ct))
            return ErrorEmail(input, nameof(input.Email), ServerText.Say("هذا البريد غير متاح. أدخل عنوانًا آخر.",
                "This email address is unavailable. Enter another address."));
        var request = await db.Set<PendingEmailChange>().SingleOrDefaultAsync(row => row.UserId == id, ct);
        var now = DateTimeOffset.UtcNow;
        if (request is not null && users.NormalizeEmail(request.NewEmail) == users.NormalizeEmail(email) && request.RequestedAt > now.AddMinutes(-2))
            return MailResult(GenericMail);
        if (request is null)
        {
            request = new PendingEmailChange { UserId = id };
            db.Add(request);
        }
        request.RequestId = Guid.NewGuid();
        request.NewEmail = email;
        request.RequestedAt = now;
        var token = await users.GenerateChangeEmailTokenAsync(user, email);
        request.TokenDigest = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        var code = Encode(token);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await securityMail.SendAsync(email, "ORBIT · تأكيد البريد الإلكتروني",
            securityMail.Link("/account/confirm-email-change", request.RequestId, code), ct);
        return MailResult(GenericMail);
    }

    [Authorize, HttpGet("/account/confirm-email-change")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult ConfirmEmailChange() => View();

    [Authorize, HttpPost("/account/confirm-email-change"), EnableRateLimiting(RecoveryPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ConfirmEmailChange(LinkInput input, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var id)) return Challenge();
        if (!ModelState.IsValid || Decode(input.Token) is not string token) return MailResult(InvalidLink);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAccount(id, ct)) return Challenge();
        var user = await users.FindByIdAsync(id.ToString());
        if (user is null) return Challenge();
        await db.Entry(user).ReloadAsync(ct);
        var request = await db.Set<PendingEmailChange>().SingleOrDefaultAsync(row => row.UserId == id && row.RequestId == input.Id, ct);
        if (user.AccountStatus != "Active" || user.MustChangePassword || request is null ||
            request.RequestedAt <= DateTimeOffset.UtcNow.AddMinutes(-30) ||
            !CryptographicOperations.FixedTimeEquals(request.TokenDigest, SHA256.HashData(Encoding.UTF8.GetBytes(token))) ||
            await EmailTaken(request.NewEmail, ct))
            return MailResult(InvalidLink);
        var old = user.Email;
        try
        {
            var changed = await users.ChangeEmailAsync(user, request.NewEmail, token);
            if (!changed.Succeeded || !(await users.SetUserNameAsync(user, request.NewEmail)).Succeeded)
                return MailResult(InvalidLink);
            db.Remove(request);
            await notifications.Security(id, "تم تغيير البريد الإلكتروني لحسابك.", ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 or 1205 })
        {
            return MailResult(InvalidLink);
        }
        await signIn.RefreshSignInAsync(user);
        if (securityMail.Available && !string.IsNullOrWhiteSpace(old))
            await securityMail.SendAsync(old, "ORBIT · تغيير البريد الإلكتروني", "تم تغيير البريد الإلكتروني لحسابك.", ct);
        return MailResult("تم تأكيد البريد الإلكتروني الجديد.");
    }

    private Task<bool> LockAccount(Guid id, CancellationToken ct) => db.Database.SqlQuery<int>($"""
        SELECT 1 AS [Value] FROM dbo.AspNetUsers WITH (UPDLOCK,HOLDLOCK) WHERE Id={id}
        """).AnyAsync(ct);

    private Task<bool> EmailTaken(string email, CancellationToken ct)
    {
        var normalized = users.NormalizeEmail(email);
        var login = users.NormalizeName(email);
        return db.Users.AnyAsync(row => row.NormalizedEmail == normalized || row.NormalizedUserName == login, ct);
    }

    private IActionResult InvalidReset(ResetInput input)
    {
        ModelState.AddModelError("", InvalidLink);
        return View("ResetPassword", input);
    }

    private IActionResult ErrorEmail(ChangeEmailInput input, string field, string message)
    {
        ModelState.AddModelError(field, message);
        return View("ChangeEmail", input);
    }

    private IActionResult MailResult(string message) => View("SecurityMessage", message);
    private static string Encode(string token) => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
    private static string? Decode(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 4096) return null;
        try { return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token)); }
        catch (FormatException) { return null; }
    }

    public class EmailInput
    {
        [Required, EmailAddress, StringLength(256)] public string Email { get; set; } = "";
    }

    public sealed class ChangeEmailInput : EmailInput
    {
        [Required, StringLength(256)] public string CurrentPassword { get; set; } = "";
    }

    public class LinkInput
    {
        public Guid Id { get; set; }
        [Required, StringLength(4096)] public string? Token { get; set; }
    }

    public sealed class ResetInput : LinkInput
    {
        [Required, StringLength(256, MinimumLength = 10)] public string NewPassword { get; set; } = "";
        [Compare(nameof(NewPassword))] public string ConfirmPassword { get; set; } = "";
    }
}

