using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Orbit.Web.Models;

namespace Orbit.Web.Controllers;

/// <summary>
/// The only place that writes the culture cookie (LOCALIZATION-CONTRACT.md). GET /culture?culture=ar|en&amp;returnUrl=/local/path
/// redirects to a local return URL only; any other culture value is ignored.
/// </summary>
public sealed class CultureController : Controller
{
    [HttpGet("/culture")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult Set(string? culture, string? returnUrl)
    {
        if (culture is not null && OrbitCulture.Supported.Contains(culture, StringComparer.Ordinal))
            Response.Cookies.Append(CookieRequestCultureProvider.DefaultCookieName,
                CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
                new CookieOptions
                {
                    Path = "/", Expires = DateTimeOffset.UtcNow.AddYears(1), HttpOnly = true, IsEssential = true,
                    SameSite = SameSiteMode.Lax, Secure = Request.IsHttps
                });
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : "/");
    }
}
