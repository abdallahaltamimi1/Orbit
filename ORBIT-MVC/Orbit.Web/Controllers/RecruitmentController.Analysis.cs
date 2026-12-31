using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Orbit.Web.Data;
using Orbit.Web.Infrastructure;
using Orbit.Web.Recruitment;
using Orbit.Web.Resources;

namespace Orbit.Web.Controllers;

// "Analyse" on the job page: compares the documented information of one applicant with the requirements, with fixed rules and without AI.
// It only reads. No score, no decision, and nothing about the result is stored.
public sealed partial class RecruitmentController
{
    /// <summary>The steps of an analysis, in the order in which the server really does them.</summary>
    public static readonly string[] AnalysisSteps = ["Requirements", "Application", "Portfolio", "Cv", "Compare", "Prepare"];

    /// <summary>One line of the answer: a step that begins ("now") or ends ("done", "skipped"), then the finished page part, or a message when it failed.</summary>
    public sealed record AnalysisLine(string? Step = null, string? State = null, string? Note = null, string? Html = null, string? Message = null);

    /// <summary>The longest time for reading and comparing with fixed rules. Usually it takes less than a second.</summary>
    public static readonly TimeSpan AnalysisLimit = TimeSpan.FromSeconds(30);

    public sealed record AnalysisView(RecruitmentApplication Application, RecruitmentOpportunity Job, IReadOnlyList<JobRequirement> Requirements, ApplicantRecord Record,
        IReadOnlyList<Finding> Findings, IReadOnlyList<TeacherWorkspaceController.PublicChannel> Channels, IReadOnlyList<TeacherWorkspaceController.PublicContribution> Posts);

    /// <summary>An application that is already decided, or a job that is closed, is not compared any more.</summary>
    public static bool CanAnalyse(string jobStatus, string applicationStatus) => jobStatus == "Published" && !Terminal(applicationStatus);

    [Authorize(Roles = "School")]
    [HttpPost("/applications/{id:guid}/analysis")]
    [EnableRateLimiting(WorkRateLimits.ApplicantAnalysis)]
    public async Task<IActionResult> Analyse([FromRoute] Guid id, [FromServices] ApplicantEvidenceReader evidence, [FromServices] ICompositeViewEngine views,
        [FromServices] IStringLocalizer<ApplicantAnalysisResource> text, [FromServices] ILogger<ApplicantComparison> log, CancellationToken ct)
    {
        // Everything about access is decided before the first line is sent, so a refusal keeps its own status code.
        if (await ManagedApplicationSchool(id, ct) is not Guid school) return NotFound();
        var application = await Applications.AsNoTracking().SingleAsync(row => row.Id == id && row.SchoolId == school, ct);
        var detail = await JobDetails(Opportunities.Where(job => job.SchoolId == school), application.OpportunityId, ct);
        if (detail is null) return NotFound();
        if (!CanAnalyse(detail.Job.Status, application.Status)) return Conflict(new { message = text["NotAvailable"].Value });

        Response.ContentType = "application/x-ndjson; charset=utf-8";
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(AnalysisLimit);
        try
        {
            var page = await AnalyseAsync(application, detail, evidence, text, limit.Token);
            var html = await RenderAsync(views, "_ApplicantAnalysis", page);
            await SendAsync(new AnalysisLine("Prepare", "done"), ct);
            await SendAsync(new AnalysisLine(Html: html), ct);
        }
        catch (Exception) when (ct.IsCancellationRequested) { }   // the manager closed the dialog
        catch (Exception) when (limit.IsCancellationRequested)
        {
            log.LogWarning("The comparison of application {Application} took longer than {Seconds} seconds.", id, AnalysisLimit.TotalSeconds);
            await SendAsync(new AnalysisLine(Message: text["TimedOut"].Value), ct);
        }
        catch (Exception error)
        {
            // The answer has already begun, so the page learns of the failure from the last line. The details stay in the log, without personal data.
            log.LogError(error, "The comparison of application {Application} failed.", id);
            await SendAsync(new AnalysisLine(Message: text["Failed"].Value), ct);
        }
        return new EmptyResult();
    }

    private async Task<AnalysisView> AnalyseAsync(RecruitmentApplication application, JobDetail detail, ApplicantEvidenceReader evidence,
        IStringLocalizer<ApplicantAnalysisResource> text, CancellationToken ct)
    {
        Task Begin(string step) => SendAsync(new AnalysisLine(step, "now"), ct);
        Task End(string step, string note = "", bool skipped = false) => SendAsync(new AnalysisLine(step, skipped ? "skipped" : "done", note), ct);

        await Begin("Requirements");
        var requirements = JobRequirements.Of(detail.Job, detail.Subject);
        await End("Requirements");

        await Begin("Application");
        var record = await evidence.FromApplicationAsync(application, ct);
        await End("Application");

        await Begin("Portfolio");
        var teacher = await evidence.SharedTeacherAsync(application.TeacherId, ct);
        if (teacher is not null) ApplicantEvidenceReader.AddPortfolio(record, application, teacher);
        await End("Portfolio", text["Portfolio." + record.Portfolio], skipped: teacher is null);

        await Begin("Cv");
        if (teacher is not null) await evidence.AddCvAsync(record, teacher, ct);
        await End("Cv", text["Cv." + record.Cv], skipped: record.Cv == SourceState.NotShared);

        await Begin("Compare");
        var findings = new ApplicantComparison(record, detail.Job.SubjectId).Compare(requirements);
        await End("Compare");

        await Begin("Prepare");
        // Public contributions are extra information. They are read after the comparison and can never change it.
        var owner = teacher?.UserId;
        var channels = owner is null ? [] : await TeacherWorkspaceController.PublicChannelsOf(db, owner.Value).ToListAsync(ct);
        var posts = owner is null ? [] : await TeacherWorkspaceController.PublicPostsOf(db, owner.Value).ToListAsync(ct);
        return new AnalysisView(application, detail.Job, requirements, record, findings, channels, posts);
    }

    private async Task SendAsync(object line, CancellationToken ct)
    {
        await Response.WriteAsync(JsonSerializer.Serialize(line, JsonSerializerOptions.Web) + "\n", ct);
        await Response.Body.FlushAsync(ct);
    }

    /// <summary>Writes a partial view into a text, because the finished part travels as the last line of the answer.</summary>
    private async Task<string> RenderAsync(ICompositeViewEngine views, string name, object model)
    {
        var view = views.FindView(ControllerContext, name, isMainPage: false).View ?? throw new InvalidOperationException($"The view {name} was not found.");
        await using var writer = new StringWriter();
        ViewData.Model = model;
        await view.RenderAsync(new ViewContext(ControllerContext, view, ViewData, TempData, writer, new HtmlHelperOptions()));
        return writer.ToString();
    }
}
