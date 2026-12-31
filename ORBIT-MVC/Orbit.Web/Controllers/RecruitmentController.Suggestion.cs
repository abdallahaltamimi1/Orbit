using System.Globalization;
using System.Threading.Channels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Recruitment;
using Orbit.Web.Data;
using Orbit.Web.Infrastructure;
using Orbit.Web.Recruitment;
using Orbit.Web.Resources;

namespace Orbit.Web.Controllers;

// "Compare applicants" on the job page: the comparison by fixed rules for every open application, then a reading by AI where that is switched on and allowed, at
// most one suggested applicant, and an explanation of this suggestion by AI. It only reads: no status changes, nothing is stored, and without AI the results of the fixed rules are shown without a suggestion.
public sealed partial class RecruitmentController
{
    /// <summary>The stages of a comparison, in the order in which the server really does them.</summary>
    public static readonly string[] SuggestionSteps = ["Requirements", "Evidence", "Compare", "Ai", "Decide", "Explain"];

    /// <summary>More applications than this are not compared at once: the page would be unreadable and the reading would take too long.</summary>
    public const int MostApplicants = 20;

    private static readonly string[] OpenStatuses = ["Pending", "Review", "Shortlisted"];

    /// <summary>One line of the answer: a stage, or what is known about one applicant at this moment. Cells are the states of the requirements in their order.</summary>
    public sealed record SuggestionLine(string? Step = null, string? State = null, string? Note = null, IReadOnlyList<string>? Needs = null, Guid? Person = null, string? Name = null,
        int? Records = null, IReadOnlyList<string>? Cells = null, string? Html = null, string? Message = null);

    public sealed record SuggestionView(RecruitmentOpportunity Job, IReadOnlyList<JobRequirement> Requirements, IReadOnlyList<Candidate> Candidates, SuggestionResult Result, ExplainResult Explained,
        IReadOnlyList<TeacherWorkspaceController.PublicChannel> Channels, IReadOnlyList<TeacherWorkspaceController.PublicContribution> Posts);

    /// <summary>One applicant while the work goes on.</summary>
    private sealed record Compared(RecruitmentApplication Application, ApplicantRecord Record, IReadOnlyList<Finding> Findings, Guid? Owner, bool Consented, bool Invented);

    [Authorize(Roles = "School")]
    [HttpPost(JobRoute + "/{id:guid}/suggestion")]
    [EnableRateLimiting(WorkRateLimits.ApplicantComparison)]
    public async Task<IActionResult> Suggest([FromRoute] Guid schoolId, [FromRoute] Guid id, [FromServices] ApplicantEvidenceReader evidence, [FromServices] ApplicantAi ai,
        [FromServices] ICompositeViewEngine views, [FromServices] IStringLocalizer<ApplicantAnalysisResource> text, [FromServices] ILogger<ApplicantComparison> log, CancellationToken ct)
    {
        // Everything about access is decided before the first line is sent, so a refusal keeps its own status code.
        if (await Manager(schoolId, ct) is null) return NotFound();
        var detail = await JobDetails(Opportunities.Where(job => job.SchoolId == schoolId), id, ct);
        if (detail is null) return NotFound();
        if (detail.Job.Status != "Published") return Conflict(new { message = text["NotAvailable"].Value });
        var applications = await Applications.AsNoTracking().Where(row => row.SchoolId == schoolId && row.OpportunityId == id && OpenStatuses.Contains(row.Status))
            .OrderBy(row => row.CreatedAt).ThenBy(row => row.Id).Take(MostApplicants + 1).ToListAsync(ct);
        if (applications.Count == 0) return Conflict(new { message = text["Suggest.NoneOpen"].Value });
        if (applications.Count > MostApplicants) return Conflict(new { message = text["Suggest.TooMany", MostApplicants].Value });

        Response.ContentType = "application/x-ndjson; charset=utf-8";
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(AnalysisLimit);
        try
        {
            var requirements = JobRequirements.Of(detail.Job, detail.Subject);
            var compared = await CompareAllAsync(applications, detail.Job, requirements, evidence, limit.Token);
            // The quota and the usage log need to know who asks. Without that, AI is not used.
            var who = ai.IsOn ? await ai.ManagerAsync(User, schoolId, limit.Token) : null;
            var candidates = await ReadAllAsync(compared, ai, who, text, ct);

            await SendAsync(new SuggestionLine("Decide", "now"), ct);
            var chosenByRule = CandidateSuggestion.Of(candidates);
            await SendAsync(new SuggestionLine("Decide", "done"), ct);
            var explained = await ExplainAsync(chosenByRule, candidates, [.. compared.Where(row => row.Invented).Select(row => row.Application.Id)], ai, who, text, ct);
            var result = CandidateSuggestion.Confirm(chosenByRule, explained);
            // The public lessons are shown with their links for the suggested applicant only. They are extra information and never decide the choice.
            var owner = result.Suggested is { } chosen ? compared.Single(row => row.Application.Id == chosen.Application).Owner : null;
            var posts = owner is null ? [] : await evidence.PublicLessonsAsync(owner.Value, detail.Job.SubjectId, ct);
            var channels = owner is null ? [] : (await TeacherWorkspaceController.PublicChannelsOf(db, owner.Value).ToListAsync(ct)).Where(channel => posts.Any(post => post.ChannelId == channel.Id)).ToList();
            var html = await RenderAsync(views, "_CandidateSuggestion", new SuggestionView(detail.Job, requirements, candidates, result, explained, channels, posts));
            await SendAsync(new SuggestionLine(Html: html), ct);
        }
        catch (Exception) when (ct.IsCancellationRequested) { }   // the manager stopped the work
        catch (Exception error)
        {
            // The answer has already begun, so the page learns of the end from the last line. The details stay in the log, without personal data.
            var late = limit.IsCancellationRequested && error is OperationCanceledException or Microsoft.Data.SqlClient.SqlException;
            log.LogError(error, "The comparison of the applicants of job {Job} ended early.", id);
            await SendAsync(new SuggestionLine(Message: text[late ? "TimedOut" : "Failed"].Value), ct);
        }
        return new EmptyResult();
    }

    /// <summary>The first half: every shared source is read and compared by fixed rules. One applicant after the other, because one database connection is used.</summary>
    private async Task<List<Compared>> CompareAllAsync(List<RecruitmentApplication> applications, RecruitmentOpportunity job, List<JobRequirement> requirements, ApplicantEvidenceReader evidence, CancellationToken ct)
    {
        await SendAsync(new SuggestionLine("Requirements", "done", Needs: [.. requirements.Select(row => row.Text)]), ct);
        await SendAsync(new SuggestionLine("Evidence", "now"), ct);
        foreach (var row in applications) await SendAsync(new SuggestionLine(Person: row.Id, Name: row.TeacherName, State: "waiting"), ct);

        // A teacher whom the school invited never ticked the consent of an application. Their record stays out of the reading by AI.
        var ids = applications.Select(row => row.Id).ToList();
        var invited = await db.Set<RecruitmentAudit>().AsNoTracking().Where(row => row.ApplicationId != null && ids.Contains(row.ApplicationId.Value) && row.Action == "InterviewInvited")
            .Select(row => row.ApplicationId!.Value).ToListAsync(ct);

        // Real people and invented demo accounts are treated alike, except for the place where AI reads their records.
        var emails = await evidence.AccountEmailsAsync([.. applications.Select(row => row.TeacherId)], ct);

        var records = new List<(RecruitmentApplication Application, ApplicantRecord Record, Guid? Owner)>();
        foreach (var application in applications)
        {
            await SendAsync(new SuggestionLine(Person: application.Id, State: "reading"), ct);
            var record = await evidence.FromApplicationAsync(application, ct);
            var teacher = await evidence.SharedTeacherAsync(application.TeacherId, ct);
            if (teacher is not null)
            {
                ApplicantEvidenceReader.AddPortfolio(record, application, teacher);
                await evidence.AddCvAsync(record, teacher, ct);
                if (teacher.UserId is { } account) await evidence.AddActivityAsync(record, account, job.SubjectId, ct);
            }
            records.Add((application, record, teacher?.UserId));
            await SendAsync(new SuggestionLine(Person: application.Id, State: "found", Records: record.Evidence.Count), ct);
        }
        await SendAsync(new SuggestionLine("Evidence", "done"), ct);

        await SendAsync(new SuggestionLine("Compare", "now"), ct);
        var compared = new List<Compared>();
        foreach (var (application, record, owner) in records)
        {
            var findings = new ApplicantComparison(record, job.SubjectId).Compare(requirements);
            compared.Add(new(application, record, findings, owner, !invited.Contains(application.Id), ApplicantPrivacy.IsInvented(emails.GetValueOrDefault(application.TeacherId))));
            await SendAsync(new SuggestionLine(Person: application.Id, State: "compared", Cells: Cells(findings, new(ReadState.Off))), ct);
        }
        await SendAsync(new SuggestionLine("Compare", "done"), ct);
        return compared;
    }

    /// <summary>The second half: AI reads a few applicants at the same time, and each result is reported when it really arrives. Every failure leaves the fixed rules in place.</summary>
    private async Task<List<Candidate>> ReadAllAsync(List<Compared> compared, ApplicantAi ai, AiPrincipal? who, IStringLocalizer<ApplicantAnalysisResource> text, CancellationToken ct)
    {
        var results = compared.ToDictionary(row => row.Application.Id, row => new ReadResult(row.Consented ? ReadState.Off : ReadState.NoConsent));
        var readable = compared.Where(row => who is not null && results[row.Application.Id].State == ReadState.Off).ToList();
        if (who is null) await SendAsync(new SuggestionLine("Ai", "skipped", text["Read.Off"].Value), ct);
        // Teachers whom the school invited gave no consent of an application, so there may be nobody to ask about.
        else if (readable.Count == 0) await SendAsync(new SuggestionLine("Ai", "skipped", text["Suggest.NoneReadable"].Value), ct);
        else
        {
            await SendAsync(new SuggestionLine("Ai", "now", readable.Any(row => ai.ReadsLocally(row.Invented)) ? text["Suggest.ReadsLocally"].Value : null), ct);
            // The hosted model reads a few applicants at once. The local one reads one after the other and has its own, longer time.
            using var hostedLimit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            using var localLimit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            hostedLimit.CancelAfter(ai.Options.Total);
            localLimit.CancelAfter(ai.Options.LocalTotal);
            var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            // Only this method writes to the answer. The readings that run side by side hand over their news here.
            var news = Channel.CreateUnbounded<(Guid Person, ReadResult? Result)>();
            using var hostedPlaces = new SemaphoreSlim(ai.Options.AtOnce);
            using var localPlace = new SemaphoreSlim(1);
            async Task ReadAsync(Compared one)
            {
                var (limit, places) = ai.ReadsLocally(one.Invented) ? (localLimit, localPlace) : (hostedLimit, hostedPlaces);
                // Waiting for a place ends with the time limit too. ReadAsync then answers "timed out" for this applicant without asking anybody.
                try { await places.WaitAsync(limit.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { news.Writer.TryWrite((one.Application.Id, new(ReadState.TimedOut))); return; }
                try
                {
                    news.Writer.TryWrite((one.Application.Id, null));
                    news.Writer.TryWrite((one.Application.Id, await ai.ReadAsync(who, one.Invented, one.Record, one.Findings, one.Application.TeacherName, language, limit.Token, ct)));
                }
                finally { places.Release(); }
            }
            var work = Task.WhenAll(readable.Select(ReadAsync));
            _ = work.ContinueWith(done => news.Writer.TryComplete(done.Exception?.InnerException), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            try
            {
                await foreach (var (person, result) in news.Reader.ReadAllAsync(ct))
                {
                    if (result is null) { await SendAsync(new SuggestionLine(Person: person, State: "ai"), ct); continue; }
                    results[person] = result;
                    var findings = compared.Single(row => row.Application.Id == person).Findings;
                    await SendAsync(new SuggestionLine(Person: person, State: result.State == ReadState.Read ? "read" : "rules", Note: text["Read." + result.State], Cells: Cells(findings, result)), ct);
                }
            }
            finally { await work.ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default); }   // the readings use the places and the limits above
            var complete = results.Values.All(result => result.State is ReadState.Read or ReadState.NothingToRead or ReadState.NoConsent);
            await SendAsync(new SuggestionLine("Ai", complete ? "done" : "skipped", complete ? "" : text["Suggest.Partly"].Value), ct);
        }
        return [.. compared.Select(row => new Candidate(row.Application.Id, row.Application.TeacherName, row.Application.Status, row.Record, row.Findings, results[row.Application.Id]))];
    }

    /// <summary>Only when the rule found somebody. The model compares the applications that have sufficient evidence and were read before, without names.</summary>
    private async Task<ExplainResult> ExplainAsync(SuggestionResult result, List<Candidate> candidates, HashSet<Guid> invented, ApplicantAi ai, AiPrincipal? who, IStringLocalizer<ApplicantAnalysisResource> text, CancellationToken ct)
    {
        if (result.Suggested is null || who is null)
        {
            await SendAsync(new SuggestionLine("Explain", "skipped", text["Suggest.NothingToExplain"].Value), ct);
            return new(ReadState.Off);
        }
        List<Candidate> asked = [.. candidates.Where(one => one.HasEnough && one.Read.State == ReadState.Read)];
        // One request holds the records of all of them. A single real person is enough to keep it inside ORBIT.
        var allInvented = asked.All(one => invented.Contains(one.Application));
        await SendAsync(new SuggestionLine("Explain", "now", ai.ReadsLocally(allInvented) ? text["Suggest.ReadsLocally"].Value : null), ct);
        var explained = await ai.ExplainAsync(who, allInvented, asked, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, ct);
        await SendAsync(new SuggestionLine("Explain", explained.State == ReadState.Read ? "done" : "skipped", explained.State == ReadState.Read ? "" : text["Suggest.NotExplained"].Value), ct);
        return explained;
    }

    private static List<string> Cells(IReadOnlyList<Finding> findings, ReadResult read) =>
        [.. new Candidate(Guid.Empty, "", "", new ApplicantRecord([]), findings, read).Requirements.Select(row => row.Support.ToString())];
}
