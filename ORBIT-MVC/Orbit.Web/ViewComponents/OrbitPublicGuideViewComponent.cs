using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Orbit.Web.Resources;
using Orbit.Web.Routing;

namespace Orbit.Web.ViewComponents;

/// <summary>
/// An answer that the visitor can give. Target is an address ("/pricing/...") or a place on the same page ("#services").
/// Say is the sentence that the guide says when it has arrived at a place on the page.
/// </summary>
public sealed record GuideAction(string Text, string Target, string? Say, string? Focus);

/// <summary>A stop of the tour. At is the CSS selector of the place, Focus selects the parts of it that the guide points at, one after the other.</summary>
public sealed record GuideTip(string Text, string At, string? Focus);

public sealed record PublicGuideModel(string Page, string Greeting, IReadOnlyList<GuideAction> Actions, IReadOnlyList<GuideTip> Tips, IReadOnlyDictionary<string, string> Ui);

/// <summary>
/// The ORBIT character as a guide on the public pages. A page shows it with one line:
/// <c>@await Component.InvokeAsync("OrbitPublicGuide", new { page = "Home" })</c>.
/// Every sentence is prepared in the resource files: the guide asks no AI service and reads nothing from the database.
/// Signed-in people have the ORBIT assistant instead, so for them this component draws nothing.
/// </summary>
public sealed class OrbitPublicGuideViewComponent(IStringLocalizer<PublicGuideResource> text) : ViewComponent
{
    /// <summary>What a page offers: the name of a text, where it leads, and what the guide points at there.</summary>
    private sealed record Script((string Key, string Target, string? Focus)[] Actions, (string Key, string At, string? Focus)[] Tips);

    // To add a page: one entry here, and its texts in PublicGuideResource.resx and PublicGuideResource.en.resx.
    private static readonly Dictionary<string, Script> Scripts = new()
    {
        ["Home"] = new([("Plans", AppRoutes.Pricing, null)],
            [("Features", "#features", ".orbit-intro-features > div"), ("Services", "#services", ".m-service-card"), ("Video", "#discover-orbit", ".m-orbit-introduction__video"), ("Questions", "#faq", "#faqList")]),
        ["About"] = new([("Contact", AppRoutes.Contact, null)],
            [("Worlds", "#our-worlds", ".about-world"), ("Mission", ".about-purpose", ".about-purpose-cards article")]),
        ["Contact"] = new([("Write", "#contact-name", null), ("Questions", "/#faq", null)], []),
        ["Pricing"] = new([("Student", "#student-plan", ".orbit-plan-card"), ("Teacher", "#teacher-plans", ".orbit-plan-card"), ("School", "#school-plans", ".orbit-plan-card")], []),
        ["Jobs"] = new([("Search", "#job-search", null)], []),
        ["Lessons"] = new([("Search", "#lesson-search", null), ("Lab", AppRoutes.Simulations, null)], []),
        ["Lab"] = new([("Lessons", AppRoutes.Lessons, null)], [])
    };

    public IViewComponentResult Invoke(string page)
    {
        if (HttpContext.User.Identity?.IsAuthenticated == true || !Scripts.TryGetValue(page, out var script)) return Content("");

        var ui = text.GetAllStrings().Where(s => s.Name.StartsWith("Ui.")).ToDictionary(s => s.Name[3..], s => s.Value);
        return View(new PublicGuideModel(page, text[$"{page}.Greeting"],
            script.Actions.Select(a => new GuideAction(text[$"{page}.Action.{a.Key}"], a.Target, Optional($"{page}.Say.{a.Key}"), a.Focus is null ? null : $"{a.Target} {a.Focus}")).ToList(),
            script.Tips.Select(t => new GuideTip(text[$"{page}.Tip.{t.Key}"], t.At, t.Focus)).ToList(), ui));
    }

    /// <summary>Not every answer has its own sentence.</summary>
    private string? Optional(string key) => text[key] is { ResourceNotFound: false } found ? found.Value : null;
}
