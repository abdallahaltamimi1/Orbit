using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Orbit.Web.Data;
using Orbit.Web.Documents;
using Orbit.Web.Infrastructure;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Controllers;

/// <summary>
/// What the report addresses of all roles share: list, data, Excel and PDF. Every action goes through <see cref="ReportService"/> with the
/// audience of the controller, and the service checks in the database what this person may see. Nothing here changes a record.
/// </summary>
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting(WorkRateLimits.ReportRead)]
public abstract class ReportFilesController(ReportAudience audience, ReportService reports, IPdfConverter renderer, UserManager<OrbitUser> users, ILogger log) : Controller
{
    protected Guid UserId => Guid.Parse(users.GetUserId(User)!);

    /// <param name="Key">The report named in the address, null when it names none. An unknown key is answered by the data address, so the page can explain it.</param>
    /// <param name="Start">The report that is open when the address names none, so nobody has to choose before seeing figures.</param>
    public sealed record ReportPage(string Root, string? Key, string AssistantPage, string Start);

    /// <summary>The reports of this role in one page. The page holds no figures: it reads them from the addresses below.</summary>
    [HttpGet("")]
    public IActionResult Index() => ReportView(null);

    /// <summary>One report.</summary>
    [HttpGet("{key}")]
    public IActionResult Show(string key) => ReportView(key);

    private ViewResult ReportView(string? key)
    {
        var (root, page) = audience switch
        {
            ReportAudience.Teacher => ("/teacher/reports", "teacher-reports"),
            ReportAudience.Admin => ("/admin/reports", "admin-reports"),
            _ => ("/reports", "school-reports")
        };
        return View("~/Views/Reports/Index.cshtml", new ReportPage(root, key, page, AssistantPages.Find(page, audience)!.Report));
    }

    [HttpGet("list")]
    public async Task<IActionResult> List(Guid? school, CancellationToken ct) =>
        await reports.ListAsync(UserId, school, ct, audience) is { } list ? Json(list) : Forbid();

    [HttpGet("{key}/data")]
    public async Task<IActionResult> Data(string key, [FromQuery] ReportQuery query, CancellationToken ct)
    {
        if (Invalid(query) is { } problem) return problem;
        var (report, failure) = await reports.RunAsync(UserId, key, query, ct, audience);
        return report is null ? Failed(failure) : Json(report.View);
    }

    [HttpGet("{key}/export.xlsx")]
    [EnableRateLimiting("report-export")]
    public async Task<IActionResult> Excel(string key, [FromQuery] ReportQuery query, CancellationToken ct)
    {
        if (Invalid(query) is { } problem) return problem;
        var (report, failure) = await reports.RunAsync(UserId, key, query, ct, audience);
        if (report is null) return Failed(failure);
        if (report.AllRows.Count > ReportExport.MaxExcelRows) return TooLarge(ReportExport.MaxExcelRows);
        Exported(report, "xlsx");
        return File(ReportExport.Excel(report), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", FileName(report, "xlsx"));
    }

    [HttpGet("{key}/export.pdf")]
    [EnableRateLimiting("report-export")]
    public async Task<IActionResult> Pdf(string key, [FromQuery] ReportQuery query, CancellationToken ct)
    {
        if (Invalid(query) is { } problem) return problem;
        var (report, failure) = await reports.RunAsync(UserId, key, query, ct, audience);
        if (report is null) return Failed(failure);
        if (report.AllRows.Count > ReportExport.MaxPdfRows) return TooLarge(ReportExport.MaxPdfRows);
        if (await renderer.ConvertToPdfAsync(ReportExport.Word(report), ct) is not { } pdf)
            return Problem(Say("تعذر إنشاء ملف PDF الآن. يمكنك تنزيل ملف Excel.", "The PDF could not be created now. You can download the Excel file."), statusCode: StatusCodes.Status503ServiceUnavailable);
        Exported(report, "pdf");
        return File(pdf, "application/pdf", FileName(report, "pdf"));
    }

    protected IActionResult? Invalid(ReportQuery query)
    {
        if (query.From > query.To) ModelState.AddModelError("from", Say("تاريخ البداية بعد تاريخ النهاية.", "The start date is after the end date."));
        return ModelState.IsValid ? null : ValidationProblem(ModelState);
    }

    protected IActionResult Failed(ReportFailure failure)
    {
        if (failure == ReportFailure.NoAccess) return Forbid();
        if (failure == ReportFailure.NotFound) return NotFound();
        // The same answer for a value of another school and for one that does not exist, so it tells nothing about other schools.
        ModelState.AddModelError("filters", Say("أحد الخيارات لا يناسب السنة أو الصف أو الشعبة أو المادة المختارة. اختر من جديد.", "One of the filters does not fit the chosen year, grade, class or subject. Choose again."));
        return ValidationProblem(statusCode: StatusCodes.Status400BadRequest, modelStateDictionary: ModelState);
    }

    private IActionResult TooLarge(int limit) => Problem(Say($"التقرير يتجاوز {limit} سجل. ضيّق الخيارات ثم أعد المحاولة.", $"The report has more than {limit} records. Narrow the filters and try again."),
        statusCode: StatusCodes.Status422UnprocessableEntity);

    private static string FileName(ReportResult report, string extension) => $"orbit-{report.View.Key}-{ReportContext.LocalDate(report.View.GeneratedAt):yyyyMMdd}.{extension}";

    /// <summary>Who exported which report. The rows and the search words are not logged.</summary>
    private void Exported(ReportResult report, string format) =>
        log.LogInformation("Report export {Report} {Format} school={School} user={User} rows={Rows}", report.View.Key, format, report.Context.OnlySchool, UserId, report.AllRows.Count);
}

/// <summary>School reports, with the analysis contract. The pages /reports and /reports/{key} are Codex's and use these addresses.</summary>
[Authorize(Roles = "School")]
[Route("reports")]
public sealed class ReportsController(ReportService reports, ReportAnalysisService analysis, IPdfConverter renderer, UserManager<OrbitUser> users, ILogger<ReportsController> log)
    : ReportFilesController(ReportAudience.School, reports, renderer, users, log)
{
    /// <summary>The calculated figures of one report and, once a model is approved, their written explanation.</summary>
    [HttpPost("{key}/analysis")]
    [EnableRateLimiting(WorkRateLimits.ReportAnalysis)]
    public async Task<IActionResult> Analysis(string key, [FromQuery] ReportQuery query, CancellationToken ct)
    {
        if (Invalid(query) is { } problem) return problem;
        var (view, failure) = await analysis.AnalyseAsync(UserId, key, query, lowestFirst: false, ct);
        return view is null ? Failed(failure) : Json(view);
    }

    [HttpPost("ask")]
    [EnableRateLimiting(WorkRateLimits.ReportAnalysis)]
    public async Task<IActionResult> Ask([FromBody] ReportQuestion question, CancellationToken ct)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        return await analysis.AskAsync(UserId, question, ct) is { } view ? Json(view) : Forbid();
    }
}

/// <summary>A teacher's reports about the own classes and subjects. It has no analysis: that is a later stage and needs its own review.</summary>
[Authorize(Roles = "Teacher")]
[Route("teacher/reports")]
public sealed class TeacherReportsController(ReportService reports, IPdfConverter renderer, UserManager<OrbitUser> users, ILogger<TeacherReportsController> log)
    : ReportFilesController(ReportAudience.Teacher, reports, renderer, users, log);

/// <summary>Reports about the whole platform for the platform admin. It has no analysis: natural-language questions belong to a later stage.</summary>
[Authorize(Roles = "Admin")]
[Route("admin/reports")]
public sealed class AdminReportsController(ReportService reports, IPdfConverter renderer, UserManager<OrbitUser> users, ILogger<AdminReportsController> log)
    : ReportFilesController(ReportAudience.Admin, reports, renderer, users, log);
