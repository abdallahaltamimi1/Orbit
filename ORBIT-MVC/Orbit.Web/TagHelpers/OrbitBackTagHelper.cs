using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.AspNetCore.WebUtilities;
using Orbit.Web.Models;

namespace Orbit.Web.TagHelpers;

/// <summary>
/// The one back button of ORBIT: <c>&lt;a orbit-back href="/list"&gt;Label&lt;/a&gt;</c>, placed right above the page heading.
/// It gets the secondary button style and an arrow that points to the start of the line in both directions (.o-back in orbit-components.css).
/// When the reader came from the same page it goes back to, the filters of that visit are kept.
/// </summary>
[HtmlTargetElement("a", Attributes = "orbit-back")]
[HtmlTargetElement("button", Attributes = "orbit-back")]
public sealed class OrbitBackTagHelper : TagHelper
{
    /// <summary>After <see cref="TeacherChannelLinkTagHelper"/>, whose address is used when both are on one link.</summary>
    public override int Order => 10;

    [ViewContext, HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    [HtmlAttributeName("href")]
    public string? Href { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.Attributes.RemoveAll("orbit-back");
        output.Attributes.SetAttribute("class", $"o-btn secondary o-back {output.Attributes["class"]?.Value}".TrimEnd());
        output.PreContent.AppendHtml(OrbitIcons.Svg("arrow", "sm"));
        if ((output.Attributes["href"]?.Value as string ?? Href) is { } href)
            output.Attributes.SetAttribute("href", WithFilters(href, ViewContext.HttpContext.Request));
    }

    /// <summary>
    /// The same address with the query it had when the reader left it. The Referer header is only used when it names the very same page of this site
    /// and agrees with everything the link asks for, so it can never lead anywhere else.
    /// </summary>
    public static string WithFilters(string href, HttpRequest request)
    {
        if (!href.StartsWith('/') || !Uri.TryCreate(request.Headers.Referer, UriKind.Absolute, out var from) || from.Authority != request.Host.Value) return href;
        var parts = href.Split('?', 2);
        if (!string.Equals(from.AbsolutePath, parts[0], StringComparison.OrdinalIgnoreCase)) return href;
        var before = QueryHelpers.ParseQuery(from.Query);
        var asked = QueryHelpers.ParseQuery(parts.Length > 1 ? parts[1] : "");
        return asked.All(pair => before.TryGetValue(pair.Key, out var value) && value == pair.Value) ? parts[0] + from.Query : href;
    }
}
