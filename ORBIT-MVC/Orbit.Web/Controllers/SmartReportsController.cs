using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Orbit.Web.Ai;
using Orbit.Web.Documents;
using Orbit.Web.Infrastructure;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis.Smart;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Controllers;

/// <summary>"AI Reports" of a school manager, the second tab of the school's reports.</summary>
[Authorize(Roles = "School")]
[Route("reports/ai")]
public sealed class SmartReportsController(SmartReports reports, IAiPrincipalResolver principals, IPdfConverter renderer, IWebHostEnvironment host, IOptions<JsonOptions> json, ILogger<SmartReportsController> log)
    : SmartReportsBase(reports, principals, renderer, host, json, log)
{
    protected override ReportAudience Audience => ReportAudience.School;
    protected override SmartReportPage Page(bool mayWrite) => new(mayWrite, "school-reports");
}

/// <summary>The same for a teacher, about the own classes and subjects only.</summary>
[Authorize(Roles = "Teacher")]
[Route("teacher/reports/ai")]
public sealed class TeacherSmartReportsController(SmartReports reports, IAiPrincipalResolver principals, IPdfConverter renderer, IWebHostEnvironment host, IOptions<JsonOptions> json, ILogger<TeacherSmartReportsController> log)
    : SmartReportsBase(reports, principals, renderer, host, json, log)
{
    protected override ReportAudience Audience => ReportAudience.Teacher;
    protected override SmartReportPage Page(bool mayWrite) => new(mayWrite, "teacher-reports") { Root = "/teacher/reports", Role = "Teacher" };
}

/// <summary>The same for the platform admin, about the whole platform.</summary>
[Authorize(Roles = "Admin")]
[Route("admin/reports/ai")]
public sealed class AdminSmartReportsController(SmartReports reports, IAiPrincipalResolver principals, IPdfConverter renderer, IWebHostEnvironment host, IOptions<JsonOptions> json, ILogger<AdminSmartReportsController> log)
    : SmartReportsBase(reports, principals, renderer, host, json, log)
{
    protected override ReportAudience Audience => ReportAudience.Admin;
    protected override SmartReportPage Page(bool mayWrite) => new(mayWrite, "admin-reports") { Root = "/admin/reports", Role = "Admin" };
}

/// <summary>
/// What the "AI Reports" of every role have in common. The person and the role come from the sign-in and never from the request; what may be read is decided by
/// <see cref="SmartReports"/>, which gets the role this page is for. Nothing here changes a record.
/// </summary>
/// <remarks>Each class above names its one role; this one has no address of its own.</remarks>
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting(WorkRateLimits.ReportRead)]
public abstract class SmartReportsBase(SmartReports reports, IAiPrincipalResolver principals, IPdfConverter renderer, IWebHostEnvironment host, IOptions<JsonOptions> json, ILogger log) : Controller
{
    /// <summary>The role this page is for. The signed-in person must have it, also inside <see cref="SmartReports"/>.</summary>
    protected abstract ReportAudience Audience { get; }
    protected abstract SmartReportPage Page(bool mayWrite);

    /// <param name="MayWrite">Whether a model may write the text for this account now. Without it the figures are the same and the text is automatic.</param>
    /// <param name="AssistantPage">The page as the ORBIT assistant knows it: the same as the other reports of the role.</param>
    public sealed record SmartReportPage(bool MayWrite, string AssistantPage)
    {
        /// <summary>The address of the reports page. The AI reports are its second tab.</summary>
        public string Root { get; init; } = "/reports";
        /// <summary>Whose words and suggestions the page shows: empty for a school manager, Teacher or Admin. It decides nothing about access.</summary>
        public string Role { get; init; } = "";
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) => View("~/Views/Reports/Smart.cshtml", Page(reports.MayWrite(await principals.ResolveAsync(User, ct), Audience)));

    /// <summary>The optional filters. Each list offers only what fits the choices above it.</summary>
    [HttpGet("filters")]
    public async Task<IActionResult> Filters([FromQuery] ReportQuery chosen, CancellationToken ct)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        return await reports.FiltersAsync(await principals.ResolveAsync(User, ct), chosen, ct, Audience) is { } filters ? Json(filters) : Forbid();
    }

    [HttpGet("history")]
    public async Task<IActionResult> History(CancellationToken ct) => Json(await reports.HistoryAsync(await principals.ResolveAsync(User, ct), ct, Audience));

    /// <summary>
    /// Makes a report. The answer is one JSON object per line: a line when each step really begins, then exactly one ending (the report, a question, or why there
    /// is none). Closing the page or pressing Cancel ends the work on the server too.
    /// </summary>
    [HttpPost("create")]
    [MaxRequestBody(16 * 1024)]
    [EnableRateLimiting(WorkRateLimits.ReportAnalysis)]
    public async Task<IActionResult> Create([FromBody] SmartReportRequest request, CancellationToken ct)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        var who = await principals.ResolveAsync(User, ct);
        return await StreamAsync(stage => reports.CreateAsync(who, request, stage, ct, Audience), ct);
    }

    /// <summary>The same request with the data of now. The earlier report stays as it was.</summary>
    [HttpPost("{id:guid}/again")]
    [EnableRateLimiting(WorkRateLimits.ReportAnalysis)]
    public async Task<IActionResult> Again(Guid id, CancellationToken ct)
    {
        var who = await principals.ResolveAsync(User, ct);
        return await StreamAsync(stage => reports.AgainAsync(who, id, stage, ct, Audience), ct);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Show(Guid id, CancellationToken ct) => await FindAsync(id, ct) is { } report ? Json(report) : NotFound();

    [HttpPost("{id:guid}/delete")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) => await reports.RemoveAsync(await principals.ResolveAsync(User, ct), id, ct, Audience) ? Json(new { deleted = true }) : NotFound();

    [HttpGet("{id:guid}/export.xlsx")]
    [EnableRateLimiting("report-export")]
    public async Task<IActionResult> Excel(Guid id, CancellationToken ct)
    {
        if (await FindAsync(id, ct) is not { } report) return NotFound();
        Exported(report, "xlsx");
        return File(ReportExport.Excel(report), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", FileName(report, "xlsx"));
    }

    [HttpGet("{id:guid}/export.pdf")]
    [EnableRateLimiting("report-export")]
    public async Task<IActionResult> Pdf(Guid id, CancellationToken ct)
    {
        if (await FindAsync(id, ct) is not { } report) return NotFound();
        if (report.Tables.Sum(t => t.Rows.Count) > ReportExport.MaxPdfRows)
            return Problem(Say($"التقرير يتجاوز {ReportExport.MaxPdfRows} سجل. نزّل ملف Excel أو ضيّق الطلب.", $"The report has more than {ReportExport.MaxPdfRows} records. Download the Excel file or narrow the request."), statusCode: StatusCodes.Status422UnprocessableEntity);
        var logo = host.WebRootFileProvider.GetFileInfo("brand/png/orbit-logo-458.png");
        if (await renderer.ConvertToPdfAsync(ReportExport.Word(report, logo.PhysicalPath is { } path && logo.Exists ? await System.IO.File.ReadAllBytesAsync(path, ct) : null), ct) is not { } pdf)
            return Problem(Say("تعذر إنشاء ملف PDF الآن. يمكنك تنزيل ملف Excel.", "The PDF could not be created now. You can download the Excel file."), statusCode: StatusCodes.Status503ServiceUnavailable);
        Exported(report, "pdf");
        return File(pdf, "application/pdf", FileName(report, "pdf"));
    }

    private async Task<SmartReport?> FindAsync(Guid id, CancellationToken ct) => await reports.FindAsync(await principals.ResolveAsync(User, ct), id, ct, Audience);
    private static string FileName(SmartReport report, string extension) => $"orbit-ai-report-{ReportContext.LocalDate(report.GeneratedAt):yyyyMMdd}.{extension}";
    private void Exported(SmartReport report, string format) => log.LogInformation("AI report export {Report} {Format} user={User}", report.Id, format, User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value);

    private async Task<IActionResult> StreamAsync(Func<Func<SmartStep, Task>, Task<SmartEvent>> work, CancellationToken ct)
    {
        Response.ContentType = "application/x-ndjson; charset=utf-8";
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        async Task Send(SmartEvent line)
        {
            await Response.WriteAsync(JsonSerializer.Serialize(line, json.Value.JsonSerializerOptions) + "\n", ct);
            await Response.Body.FlushAsync(ct);
        }
        try { await Send(await work(stage => Send(new(SmartEventKind.Stage) { Stage = stage.Stage, Found = stage.Found }))); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }   // the person cancelled or left the page
        catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // The answer has already begun, so the page learns of the failure from the last line. The details stay in the log.
            log.LogError(error, "An AI report could not be made.");
            if (!ct.IsCancellationRequested) await Send(new(SmartEventKind.Failed) { Message = Say("تعذر إعداد التقرير بسبب خطأ في الخادم. لم تُعرض أي أرقام غير مؤكدة. حاول مرة أخرى.", "The report could not be made because of a server error. No unconfirmed figures are shown. Try again.") });
        }
        return new EmptyResult();
    }
}
