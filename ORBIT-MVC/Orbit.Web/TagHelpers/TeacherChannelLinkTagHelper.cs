using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.AspNetCore.WebUtilities;

namespace Orbit.Web.TagHelpers;

/// <summary>
/// Render the context of the channel list on the first paint, including links in closed menus, so the way back restores its filters.
/// Teachers have their list on /teacher/channels, with tabs. School managers and students have /school-channels.
/// </summary>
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
        var teacher = http.User.IsInRole("Teacher");
        var list = teacher ? "/teacher/channels" : "/school-channels";
        var onList = teacher ? http.Request.Path.StartsWithSegments(list) : http.Request.Path == list;
        var path = Href.Split('?', 2)[0];
        var back = !onList && path == list;
        if (!back && !path.StartsWith("/school-channels/", StringComparison.Ordinal)
                  && !path.StartsWith("/channel-workspace/", StringComparison.Ordinal)) return;

        var query = http.Request.Query;
        var prefix = onList ? "" : "list_";
        var tab = query[prefix + "tab"].FirstOrDefault();
        if (onList && string.IsNullOrEmpty(tab)) tab = "school";
        if (teacher && tab is not ("school" or "independent" or "joined")) return;
        if (!teacher) tab = null;

        var filters = new Dictionary<string, string?>();
        foreach (var key in Keys)
        {
            var value = key == "tab" ? tab : query[prefix + key].FirstOrDefault();
            if (!string.IsNullOrEmpty(value)) filters[back ? key : "list_" + key] = value;
        }
        if (filters.Count == 0) return;
        output.Attributes.SetAttribute("href", QueryHelpers.AddQueryString(back ? list : Href, filters));
    }
}
