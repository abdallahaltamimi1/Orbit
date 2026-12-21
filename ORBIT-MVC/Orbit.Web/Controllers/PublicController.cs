using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Commercial;
using Orbit.Web.Data;
using Orbit.Web.Models;

namespace Orbit.Web.Controllers;

public sealed class PublicController : Controller
{
    [HttpGet("/")]
    [HttpGet("/index.html")]
    [HttpGet("/home")]
    [HttpGet("/hompage/hompage.html")]
    public IActionResult Landing()
    {
        var role = WorkspaceShell.RoleOf(User, HttpContext);
        return role is null ? View() : LocalRedirect(WorkspaceNavigation.HomeForRole(role));
    }

    [HttpGet("/about")]
    [HttpGet("/about/about.html")]
    public IActionResult About() => View();

    [HttpGet("/contact")]
    [HttpGet("/contact/contact.html")]
    public IActionResult Contact() => View();

    /// <summary>The real, admin-configured commercial prices/packages, read live for an anonymous visitor - no
    /// price, limit or package shown here is hardcoded; every one is a real server read.</summary>
    [HttpGet("/pricing/pricing.html")]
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

    [HttpGet("/pricing")]
    public IActionResult PlansAlias() => LocalRedirect("/pricing/pricing.html" + Request.QueryString);

    [HttpGet("/lessons/lessons.html")]
    public async Task<IActionResult> Lessons([FromServices] AiFeatureService features, CancellationToken ct)
    {
        ViewData["StudentAiEnabled"] = User.IsInRole("Student") &&
            await features.IsEnabledAsync(AiFeature.StudentLearning, ct);
        return View();
    }

    [HttpGet("/lessons")]
    public IActionResult LessonsAlias() => LocalRedirect("/lessons/lessons.html" + Request.QueryString);

    [HttpGet("/lesson/lesson.html")]
    public IActionResult Lesson() => View();

    [HttpGet("/lesson")]
    public IActionResult LessonAlias() => LocalRedirect("/lesson/lesson.html" + Request.QueryString);

    [HttpGet("/lab/lab.html")]
    public IActionResult Labs() => View();

    [HttpGet("/lab")]
    public IActionResult LabsAlias() => LocalRedirect("/lab/lab.html" + Request.QueryString);

    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpGet("/lab/forces.html")]
    public IActionResult ForcesLab() => StudentLearningPage(nameof(ForcesLab));

    [HttpGet("/car-lab/car-lab.html")]
    public IActionResult CarLab() => View();

    [HttpGet("/car-lab")]
    public IActionResult CarLabAlias() => LocalRedirect("/car-lab/car-lab.html" + Request.QueryString);

    [HttpGet("/channels/channels.html")]
    public IActionResult Channels() => LocalRedirect("/channel-workspace");

    [HttpGet("/channels")]
    public IActionResult ChannelsAlias() => LocalRedirect("/channel-workspace");

    [HttpGet("/channel/channel.html")]
    public IActionResult Channel(Guid? id) => id.HasValue ? LocalRedirect($"/channel-workspace/{id}") :
        LocalRedirect("/channel-workspace");

    [HttpGet("/channel")]
    public IActionResult ChannelAlias(Guid? id) => Channel(id);

    [HttpGet("/jobs")]
    public IActionResult JobsAlias() => LocalRedirect("/jobs/jobs.html" + Request.QueryString);
    [Authorize(Roles = "Student")]
    [HttpGet("/school-tour/school-tour.html")]
    public IActionResult Tour() => View();
    

    [HttpGet("/shared/presentation-guide.html")]
    public IActionResult PresentationGuide() => View();

    [HttpGet("/palette-preview/index.html")]
    public IActionResult PalettePreview() => LocalRedirect("/design-system");

    [HttpGet("/class-details/class-details.html")]
    public IActionResult ClassDetails() => LocalRedirect("/lessons/lessons.html");

    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [Authorize(Roles = "Student")]
    [HttpGet("/practice/practice.html")]
    public IActionResult Practice() => StudentLearningPage(nameof(Practice));

    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [Authorize(Roles = "Student")]
    [HttpGet("/quiz/quiz.html")]
    public IActionResult Quiz([FromServices] IConfiguration settings) =>
        LegacyForcesQuiz.Enabled(settings) ? StudentLearningPage(nameof(Quiz)) : NotFound();

    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [Authorize(Roles = "Student")]
    [HttpGet("/result/result.html")]
    public IActionResult Result([FromServices] IConfiguration settings) =>
        LegacyForcesQuiz.Enabled(settings) ? StudentLearningPage(nameof(Result)) : NotFound();
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [Authorize(Roles = "Student")]
    [HttpGet("/achievements/achievements.html")]
    public IActionResult Achievements() => StudentLearningPage(nameof(Achievements));

    [Authorize(Roles = "Student,Teacher,School")]
    [Authorize, HttpGet("/settings/settings.html")]
    public IActionResult Settings() => View();

    private IActionResult StudentLearningPage(string view)
    {
        var userId = User.IsInRole("Student") && Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? id.ToString("N") : "";
        return View(view, userId);
    }
}
