using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.AspNetCore.WebUtilities;

namespace Orbit.Web.TagHelpers;

/// <summary>Render the teacher's list context on the first paint, including links in closed menus.</summary>
[HtmlTargetElement("a", Attributes = "orbit-channel-link")]
public sealed class TeacherChannelLinkTagHelper : TagHelper
{
    private static readonly string[] Keys = ["tab", "schoolId", "yearId", "visibility", "search", "page"];

    [ViewContext, HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    [HtmlAttributeName("href")]
    public string Href { get; set; } = "";

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.Attributes.RemoveAll("orbit-channel-link");
        output.Attributes.SetAttribute("href", Href);
        var http = ViewContext.HttpContext;
        if (!http.User.IsInRole("Teacher")) return;

        const string list = "/teacher/channels";
        var onList = http.Request.Path.StartsWithSegments(list);
        var path = Href.Split('?', 2)[0];
        var back = !onList && path == list;
        if (!back && !path.StartsWith("/school-channels/", StringComparison.Ordinal)
                  && !path.StartsWith("/channel-workspace/", StringComparison.Ordinal)) return;

        var query = http.Request.Query;
        var prefix = onList ? "" : "list_";
        var tab = query[prefix + "tab"].FirstOrDefault();
        if (onList && string.IsNullOrEmpty(tab)) tab = "school";
        if (tab is not ("school" or "independent" or "joined")) return;

        var filters = new Dictionary<string, string?>();
        foreach (var key in Keys)
        {
            var value = key == "tab" ? tab : query[prefix + key].FirstOrDefault();
            if (!string.IsNullOrEmpty(value)) filters[back ? key : "list_" + key] = value;
        }
        output.Attributes.SetAttribute("href", QueryHelpers.AddQueryString(back ? list : Href, filters));
    }
}
