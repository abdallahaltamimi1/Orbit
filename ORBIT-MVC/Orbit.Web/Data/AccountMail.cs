using Microsoft.EntityFrameworkCore;
using Orbit.Web.Routing;

namespace Orbit.Web.Data;

/// <summary>
/// The wording of every account e-mail, in Arabic and English. Call it only AFTER the data is saved: a mail problem is logged here and
/// never reaches the caller. The e-mail says that there is news and where to read it; review notes, reasons and temporary passwords
/// are never e-mailed.
/// </summary>
public sealed class AccountMail(OrbitIdentityContext db, ISecurityMail mail, ILogger<AccountMail> logger)
{
    public Task ApplicationSubmitted(Guid applicant) => ToUserAsync(applicant, "استلمنا طلب مدرستك · School application received",
        "استلمنا طلب مدرستك وهو الآن قيد المراجعة. سنخبرك عند صدور القرار. يمكنك متابعة الطلب بعد تسجيل الدخول.",
        "We received your school application and it is now under review. We will tell you when there is a decision. Sign in to follow it.", "/school-application");

    public Task InformationRequested(Guid applicant) => ToUserAsync(applicant, "معلومات إضافية مطلوبة · More information needed",
        "نحتاج معلومات إضافية لإكمال مراجعة طلب مدرستك. سجّل الدخول لقراءة الملاحظات وإعادة الإرسال.",
        "We need more information to finish reviewing your school application. Sign in to read the note and resubmit.", "/school-application");

    public Task ApplicationApproved(Guid applicant) => ToUserAsync(applicant, "تمت الموافقة على مدرستك · School approved",
        "تمت الموافقة على طلب مدرستك. سجّل الدخول لبدء إدارتها.",
        "Your school application was approved. Sign in to start managing it.", AppRoutes.SchoolDashboard);

    public Task ApplicationRejected(Guid applicant) => ToUserAsync(applicant, "قرار طلب المدرسة · School application decision",
        "لم تتم الموافقة على طلب مدرستك. سجّل الدخول لقراءة السبب.",
        "Your school application was not approved. Sign in to read the reason.", "/school-application");

    /// <summary>A teacher with an ORBIT account was invited to join a school. Student invitations no longer exist.</summary>
    public Task TeacherInvitation(Guid user) => ToUserAsync(user, "دعوة من مدرسة · School invitation",
        "دعتك مدرسة للانضمام إليها على ORBIT. سجّل الدخول لمراجعة الدعوة وقبولها أو رفضها.",
        "A school invited you to join it on ORBIT. Sign in to review the invitation and accept or decline it.",
        "/account/teacher-invitations");

    internal const string SetupPurpose = "Orbit.School.InitialPassword";

    // Use a separate Identity purpose so a setup link cannot be used for ordinary recovery.
    public async Task<string> SchoolSetup(OrbitUser account, Microsoft.AspNetCore.Identity.UserManager<OrbitUser> users)
    {
        if (account.Email is not string email || email.EndsWith("@accounts.orbit.invalid", StringComparison.OrdinalIgnoreCase))
            return "NoMail";
        if (!mail.Available) return "Offline";
        try
        {
            var token = await users.GenerateUserTokenAsync(account, users.Options.Tokens.PasswordResetTokenProvider, SetupPurpose);
            var code = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(System.Text.Encoding.UTF8.GetBytes(token));
            await SendAsync(email, "تعيين كلمة مرور أوربت · Set your ORBIT password",
                "أنشأت مدرستك حسابًا لك. استخدم الرابط لتعيين كلمة مرورك أو سجّل الدخول بكلمة المرور المؤقتة من المدرسة. لا تشارك الرابط مع أحد.",
                "Your school created an account for you. Use this private link to set a password or sign in with the temporary password from your school.",
                mail.Link("/account/set-password", account.Id, code), linkIsComplete: true);
            return "Sent";
        }
        catch (Exception error)
        {
            logger.LogError("School setup mail failed: {Error}.", error.GetType().Name);
            return "Offline";
        }
    }


    /// <summary>The link carries the reset token, so it is the only link in the message.</summary>
    public Task PasswordReset(string email, Guid user, string code) => mail.Available
        ? SendAsync(email, "استعادة كلمة المرور · Password reset",
            "طلبت استعادة كلمة مرور حسابك على ORBIT. افتح الرابط خلال 30 دقيقة. إذا لم تطلب ذلك فتجاهل هذه الرسالة.",
            "You asked to reset your ORBIT password. Open the link within 30 minutes. If you did not ask for this, ignore this message.",
            mail.Link("/account/reset-password", user, code), linkIsComplete: true)
        : Task.CompletedTask;

    private async Task ToUserAsync(Guid user, string subject, string arabic, string english, string path)
    {
        if (!mail.Available) return;
        try
        {
            var email = await db.Users.Where(x => x.Id == user).Select(x => x.Email).SingleOrDefaultAsync(CancellationToken.None);
            if (email is not null) await SendAsync(email, subject, arabic, english, path);
        }
        catch (Exception error)
        {
            logger.LogError("An account e-mail could not be prepared: {Error}.", error.GetType().Name);
        }
    }

    // No request token here: the data is already saved, so a closed browser must not cancel the message.
    private Task SendAsync(string email, string subject, string arabic, string english, string target, bool linkIsComplete = false) =>
        mail.Available
            ? mail.SendAsync(email, subject, $"{arabic}\n\n{english}\n\n{(linkIsComplete ? target : mail.Page(target))}\n\nORBIT", CancellationToken.None)
            : Task.CompletedTask;
}
