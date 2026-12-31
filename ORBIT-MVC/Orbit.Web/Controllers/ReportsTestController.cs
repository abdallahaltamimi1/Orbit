using System.Net;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Orbit.Web.Data;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Controllers;

/// <summary>
/// A bare page for testing the reports backend by hand before the real pages exist. It is not part of the product: it works only in the
/// Development environment, no menu links to it, and it has no design on purpose. Remove it when Codex's /reports pages are accepted.
/// </summary>
[Authorize(Roles = "School")]
[Route("reports/test")]
[Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(Orbit.Web.Infrastructure.WorkRateLimits.ReportRead)]
public sealed class ReportsTestController(ReportService reports, ReportAnalysisService analysis, UserManager<OrbitUser> users, IWebHostEnvironment environment) : Controller
{
    [HttpGet("{key?}")]
    public async Task<IActionResult> Index(string? key, [FromQuery] ReportQuery query, string? question, CancellationToken ct)
    {
        if (!environment.IsDevelopment()) return NotFound();
        if (!ModelState.IsValid || query.From > query.To || question?.Length > 500) return BadRequest(Say("قيمة غير صالحة في الخيارات.", "A filter has an invalid value."));
        var user = Guid.Parse(users.GetUserId(User)!);
        if (await reports.ListAsync(user, query.School, ct) is not { } list) return Forbid();
        var page = Start(list, "");
        page.Append($"<form><input name=\"question\" size=\"60\" maxlength=\"500\" value=\"{H(question)}\" aria-label=\"question\"><button>{Say("اسأل عن التقارير", "Ask about the reports")}</button></form>");
        if (!string.IsNullOrWhiteSpace(question) && await analysis.AskAsync(user, new ReportQuestion { Question = question, School = query.School }, ct) is { } answer) Answer(page, answer);
        if (key is not null)
        {
            var (report, failure) = await reports.RunAsync(user, key, query, ct);
            if (failure == ReportFailure.InvalidFilter) return BadRequest(Say("أحد الخيارات لا يناسب البقية. ارجع واختر من جديد.", "One of the filters does not fit the others. Go back and choose again."));
            if (report is null) return failure == ReportFailure.NoAccess ? Forbid() : NotFound();
            Report(page, report.View, "", Request.QueryString.Value);
        }
        return Content(page.Append("</html>").ToString(), "text/html", Encoding.UTF8);
    }

    /// <summary>The head of the page and the links to the reports of this role.</summary>
    internal static StringBuilder Start(IReadOnlyList<ReportListItem> list, string root)
    {
        var page = new StringBuilder($"<!DOCTYPE html><html lang=\"{Say("ar", "en")}\" dir=\"{Say("rtl", "ltr")}\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>Reports test</title>" +
            "<style>body{font:15px/1.5 system-ui;margin:1rem}table{border-collapse:collapse;margin:.5rem 0}td,th{border:1px solid;padding:.25rem .5rem;text-align:start}form>*{margin:.2rem}</style>");
        page.Append($"<p>{Say("صفحة اختبار بلا تصميم، للتطوير فقط.", "Undesigned test page, Development only.")}</p><nav>");
        foreach (var item in list) page.Append($"<a href=\"{root}/reports/test/{item.Key}\">{H(item.Title)}</a> · ");
        return page.Append("</nav>");
    }

    /// <param name="root">"" for school managers or "/teacher": the start of the addresses of this role.</param>
    internal static void Report(StringBuilder page, ReportView view, string root, string? queryString)
    {
        var query = H(queryString);
        page.Append($"<h1>{H(view.Title)}</h1><p>{H(view.Description)}<br>{H(view.Scope)} · {view.Availability}</p><form>");
        foreach (var filter in view.Filters)
        {
            var options = string.Concat(filter.Options.Select(o => $"<option value=\"{H(o.Value)}\"{(o.Value.Equals(filter.Value, StringComparison.OrdinalIgnoreCase) ? " selected" : "")}>{H(o.Label)}</option>"));
            page.Append(filter.Type switch
            {
                ReportFilterType.Search => $"<label>{filter.Name} <input name=\"{filter.Name}\" value=\"{H(filter.Value)}\"></label>",
                ReportFilterType.DateRange => $"<label>{filter.Name} <input type=\"date\" name=\"{filter.Name}\" value=\"{H(filter.Value)}\"></label>",
                ReportFilterType.Year or ReportFilterType.School => $"<label>{filter.Name} <select name=\"{filter.Name}\">{options}</select></label>",
                _ => $"<label>{filter.Name} <select name=\"{filter.Name}\"><option value=\"\">-</option>{options}</select></label>"
            });
        }
        page.Append($"<label>sort <select name=\"sort\"><option value=\"\">-</option>{string.Concat(view.Columns.Where(c => c.Sortable).Select(c => $"<option value=\"{c.Key}\"{(c.Key == view.Sort ? " selected" : "")}>{H(c.Label)}</option>"))}</select></label>" +
            $"<select name=\"direction\" aria-label=\"direction\"><option{(view.Direction == "asc" ? " selected" : "")}>asc</option><option{(view.Direction == "desc" ? " selected" : "")}>desc</option></select>" +
            $"<label>page <input type=\"number\" name=\"page\" min=\"1\" value=\"{view.Page}\"></label><label>pageSize <input type=\"number\" name=\"pageSize\" min=\"1\" max=\"100\" value=\"{view.PageSize}\"></label><button>OK</button></form>" +
            $"<p><a href=\"{root}/reports/{view.Key}/data{query}\">JSON</a> · <a href=\"{root}/reports/{view.Key}/export.xlsx{query}\">Excel</a> · <a href=\"{root}/reports/{view.Key}/export.pdf{query}\">PDF</a></p>");
        page.Append(Table(view.Facts.Select(f => H(f.Label)), [view.Facts.Select(f => H(ReportExport.Text(f.Value, f.Kind) + (f.Note is null ? "" : $" ({f.Note})")))]));
        page.Append($"<p>{view.TotalRows} · {view.Page}/{Math.Max(1, (view.TotalRows + view.PageSize - 1) / view.PageSize)}</p>");
        page.Append(Table(view.Columns.Select(c => H(c.Label)), view.Rows.Select(row => view.Columns.Select((c, i) => i == 0 && row.Url is not null
            ? $"<a href=\"{H(row.Url.Replace("/teacher/reports/", "/teacher/reports/test/"))}\">{H(ReportExport.Text(row.Values[c.Key], c.Kind))}</a>" : H(ReportExport.Text(row.Values[c.Key], c.Kind))))));
        foreach (var chart in view.Charts)
            page.Append($"<h2>{H(chart.Title)} ({chart.Type})</h2>" + Table(chart.Series.Select(s => H(s.Name)).Prepend(H(chart.XLabel)),
                chart.Categories.Select((category, i) => chart.Series.Select(s => H(ReportExport.Text(s.Values[i], ReportValueKind.Number))).Prepend(H(category)))));
        foreach (var note in view.Notes) page.Append($"<p>{H(note)}</p>");
    }

    private static void Answer(StringBuilder page, ReportAnalysisView answer)
    {
        page.Append($"<h2>{answer.Status}</h2><p>{H(answer.Message)}</p>");
        if (answer.ReportUrl is { } url) page.Append($"<p><a href=\"{H(url.Replace("/reports/", "/reports/test/"))}\">{H(answer.ReportKey)}</a> · {H(answer.Period)}</p>");
        page.Append(Table(["Evidence", ""], answer.Evidence.Select(e => new[] { H(e.Label), H(e.Value) })));
        foreach (var text in answer.Limitations) page.Append($"<p>{H(text)}</p>");
    }

    private static string Table(IEnumerable<string> headings, IEnumerable<IEnumerable<string>> rows) =>
        $"<table><tr>{string.Concat(headings.Select(h => $"<th>{h}</th>"))}</tr>{string.Concat(rows.Select(row => $"<tr>{string.Concat(row.Select(cell => $"<td>{cell}</td>"))}</tr>"))}</table>";

    private static string H(string? text) => WebUtility.HtmlEncode(text ?? "");
}

/// <summary>The same bare page for the teacher reports. Development only, approved by the owner, and removed together with the other one.</summary>
[Authorize(Roles = "Teacher")]
[Route("teacher/reports/test")]
[Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(Orbit.Web.Infrastructure.WorkRateLimits.ReportRead)]
public sealed class TeacherReportsTestController(ReportService reports, UserManager<OrbitUser> users, IWebHostEnvironment environment) : Controller
{
    [HttpGet("{key?}")]
    public async Task<IActionResult> Index(string? key, [FromQuery] ReportQuery query, CancellationToken ct)
    {
        if (!environment.IsDevelopment()) return NotFound();
        if (!ModelState.IsValid || query.From > query.To) return BadRequest(Say("قيمة غير صالحة في الخيارات.", "A filter has an invalid value."));
        var user = Guid.Parse(users.GetUserId(User)!);
        if (await reports.ListAsync(user, query.School, ct, ReportAudience.Teacher) is not { } list) return Forbid();
        var page = ReportsTestController.Start(list, "/teacher");
        if (key is not null)
        {
            var (report, failure) = await reports.RunAsync(user, key, query, ct, ReportAudience.Teacher);
            if (failure == ReportFailure.InvalidFilter) return BadRequest(Say("أحد الخيارات لا يناسب البقية. ارجع واختر من جديد.", "One of the filters does not fit the others. Go back and choose again."));
            if (report is null) return failure == ReportFailure.NoAccess ? Forbid() : NotFound();
            ReportsTestController.Report(page, report.View, "/teacher", Request.QueryString.Value);
        }
        return Content(page.Append("</html>").ToString(), "text/html", Encoding.UTF8);
    }
}
