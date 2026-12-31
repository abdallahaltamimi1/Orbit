namespace Orbit.Web.Models;

/// <summary>
/// What a page tells the ORBIT assistant about itself. The page renders the partial _AssistantContext, which draws nothing; the assistant is mounted once by the
/// layout, after the page, and reads it. Nothing in it grants access: the server checks the report and its filters again for every question.
/// </summary>
/// <param name="Page">A key of AssistantPages.</param>
/// <param name="Filters">What the page has selected, named as in ReportQuery, for example new { year, section }.</param>
/// <param name="Report">The report that is open, on a report page.</param>
/// <param name="Open">Open the assistant from the start, for old links that led to it.</param>
public sealed record AssistantContext(string Page, Guid? School = null, object? Filters = null, string? Report = null, bool Open = false)
{
    public static AssistantContext? Of(HttpContext http) => http.Items[typeof(AssistantContext)] as AssistantContext;
    public void Set(HttpContext http) => http.Items[typeof(AssistantContext)] = this;
}
