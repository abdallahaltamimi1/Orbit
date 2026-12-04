using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Resources;

namespace Orbit.Web.Areas.Admin.Controllers;

/// <summary>
/// The shared rules of every Admin AI Management page (Phase 5.2.3):
///  1. [Authorize(Roles = "Admin")] keeps everyone else out at the door;
///  2. every action ALSO asks <see cref="ActiveAdminAsync"/>, which checks the database (the account is active, still has the
///     Admin role) and returns the admin's id. If it is null the action stops with 403;
///  3. forms are protected against cross-site requests (AutoValidateAntiforgeryToken);
///  4. pages are never cached.
/// These pages are not linked for any other role, and nothing here exposes AI to students, teachers or schools.
/// </summary>
[Area("Admin")]
[Authorize(Roles = "Admin")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public abstract class AdminAiControllerBase(AiAdminAccess access, IStringLocalizer<AiAdminResource> text) : Controller
{
    /// <summary>The signed-in admin's id, or null when the account is not an active admin (answer 403 then).</summary>
    protected Task<Guid?> ActiveAdminAsync(CancellationToken ct) => access.GetActiveAdminIdAsync(User, ct);

    /// <summary>
    /// A failed action as the modal dialogs expect it: HTTP 400 with a plain-text message in the user's language.
    /// The service gives a resource key (never text), so the message is always localized here.
    /// </summary>
    protected IActionResult Failure(AiAdminResult result) => BadRequest(text[result.ErrorKey ?? "Error.Generic"].Value);

    /// <summary>A successful action: send the browser to a page (always one of our own fixed paths, never user input).</summary>
    protected IActionResult Succeeded(string localPath) => LocalRedirect(localPath);

    /// <summary>Success or failure in one line, for the common "service returned a result" case.</summary>
    protected IActionResult Respond(AiAdminResult result, string successPath) => result.Ok ? Succeeded(successPath) : Failure(result);
}
