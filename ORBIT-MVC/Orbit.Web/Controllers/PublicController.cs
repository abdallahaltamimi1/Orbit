using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Commercial;
using Orbit.Web.Data;
using Orbit.Web.Models;
using Orbit.Web.Routing;

namespace Orbit.Web.Controllers;

public sealed class PublicController : Controller
{
    [HttpGet(AppRoutes.Home)]
    public IActionResult Landing()
    {
        var role = WorkspaceShell.RoleOf(User, HttpContext);
        return role is null ? View() : LocalRedirect(WorkspaceNavigation.HomeForRole(role));
    }

    [HttpGet(AppRoutes.Features)]
    public IActionResult Features() => View();

    [HttpGet(AppRoutes.About)]
    public IActionResult About() => View();

    [HttpGet(AppRoutes.Contact)]
    public IActionResult Contact() => View();

    /// <summary>The real, admin-configured commercial prices/packages, read live for an anonymous visitor - no
    /// price, limit or package shown here is hardcoded; every one is a real server read.</summary>
    [HttpGet(AppRoutes.Pricing)]
    public async Task<IActionResult> Plans([FromServices] CommercialAdminConfigService adminConfig,
        [FromServices] AiCreditLedgerService credits, CancellationToken ct)
    {
        var planPrices = (await adminConfig.PlanPricesAsync(ct)).ToDictionary(x => x.PlanId);
        var packages = (await adminConfig.ExtensionPackagesAsync(ct)).Where(x => x.IsActive && x.Kind == "Storage" &&
            x.MonthlyPriceCents > 0 && x.AnnualPriceCents > 0 &&
            (long)x.MonthlyPriceCents * 10 == x.AnnualPriceCents).ToList();
        var creditPackages = CommercialAiCreditPurchasePolicy.Enabled
            ? await adminConfig.CreditPackagesAsync(ct) : [];
        var purchasableServices = await credits.PurchasableServicesAsync(ct);
        return View(new PublicPricingViewModel(planPrices, packages,
            creditPackages.Where(x => x.IsActive).ToList(), purchasableServices));
    }

    [HttpGet(AppRoutes.Lessons)]
    public async Task<IActionResult> Lessons([FromServices] AiFeatureService features, CancellationToken ct)
    {
        ViewData["StudentAiEnabled"] = User.IsInRole("Student") &&
            await features.IsEnabledAsync(AiFeature.StudentLearning, ct);
        return View();
    }

    [HttpGet(AppRoutes.Lesson)]
    public IActionResult Lesson() => View();

    // The first simulations. The laboratory itself is LabController.
    [HttpGet(AppRoutes.Simulations)]
    public IActionResult Labs() => View();

    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpGet(AppRoutes.ForcesLab)]
    public IActionResult ForcesLab() => StudentLearningPage(nameof(ForcesLab));

    [HttpGet(AppRoutes.CarLab)]
    public IActionResult CarLab() => View();

    [Authorize(Roles = "Student")]
    [HttpGet(AppRoutes.SchoolTour)]
    public IActionResult Tour() => View();
    

    [HttpGet(AppRoutes.PresentationGuide)]
    public IActionResult PresentationGuide() => View();

    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [Authorize(Roles = "Student")]
    [HttpGet(AppRoutes.Practice)]
    public IActionResult Practice() => StudentLearningPage(nameof(Practice));

    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [Authorize(Roles = "Student")]
    [HttpGet(AppRoutes.Quiz)]
    public IActionResult Quiz([FromServices] IConfiguration settings) =>
        LegacyForcesQuiz.Enabled(settings) ? StudentLearningPage(nameof(Quiz)) : NotFound();

    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [Authorize(Roles = "Student")]
    [HttpGet(AppRoutes.QuizResult)]
    public IActionResult Result([FromServices] IConfiguration settings) =>
        LegacyForcesQuiz.Enabled(settings) ? StudentLearningPage(nameof(Result)) : NotFound();
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [Authorize(Roles = "Student")]
    [HttpGet(AppRoutes.Achievements)]
    public async Task<IActionResult> Achievements([FromServices] StudentProgressReader progress, CancellationToken ct) =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? View(await progress.ReadAsync(id, DateTimeOffset.UtcNow, ct)) : Challenge();

    /// <summary>One settings page for all four roles. It only reads: every change goes to the existing account endpoints.</summary>
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [Authorize(Roles = "Admin,Student,Teacher,School"), HttpGet(AppRoutes.Settings)]
    public async Task<IActionResult> Settings([FromServices] OrbitIdentityContext db, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return Challenge();
        var account = await db.Users.AsNoTracking().Where(user => user.Id == id).Select(user => new { user.DisplayName, user.Email }).SingleOrDefaultAsync(ct);
        return account is null ? Challenge() : View(new SettingsPage(id, string.IsNullOrWhiteSpace(account.DisplayName) ? account.Email : account.DisplayName,
            account.Email, await ActivityController.PreferenceInput.ReadAsync(db, id, ct)));
    }

    public sealed record SettingsPage(Guid UserId, string? Name, string? Email, ActivityController.PreferenceInput Notifications);

    private IActionResult StudentLearningPage(string view)
    {
        var userId = User.IsInRole("Student") && Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? id.ToString("N") : "";
        return View(view, userId);
    }
}
