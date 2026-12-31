using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Orbit.Web.Infrastructure;

/// <summary>
/// Limits per signed-in person for work that costs the server more than opening a page. By cost: reading a report is a few database queries,
/// so changing filters quickly stays possible. An analysis calculates more, and a model may be connected to it later. A lesson file (Word,
/// PowerPoint, PDF) is built anew each time. Recommendations compare a lesson with published content on the local model. The card of the assistant is
/// checked again with every change of a field. Reading a CV opens a whole PDF or Word file. Analysing an applicant does that too, and
/// a manager goes through many applicants, so it no longer shares the count of the teachers' CV reading. A comparison of all applicants does it for each. A scheduling instruction can be sent to a model. Each policy has its own count, so one never uses up another.
/// </summary>
public static class WorkRateLimits
{
    public const string ReportRead = "report-read", ReportAnalysis = "report-analysis", LessonFiles = "lesson-files", Recommendations = "recommendations", AssistantActions = "assistant-actions", CvReading = "cv-reading",
        ApplicantAnalysis = "applicant-analysis", ApplicantComparison = "applicant-comparison", SchedulingInstructions = "scheduling-instructions";
    public static readonly IReadOnlyDictionary<string, int> PerMinute = new Dictionary<string, int> { [ReportRead] = 120, [ReportAnalysis] = 20, [LessonFiles] = 30, [Recommendations] = 20, [CvReading] = 10, [AssistantActions] = 60, [ApplicantAnalysis] = 30, [ApplicantComparison] = 4, [SchedulingInstructions] = 20 };

    public static void AddWorkLimits(this RateLimiterOptions options)
    {
        foreach (var (policy, limit) in PerMinute)
            options.AddPolicy(policy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = TimeSpan.FromMinutes(1) }));
    }
}
