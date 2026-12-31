using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Orbit.Web.Reports.Analysis;

// The contract for "explain this report" (Codex document, section 5). The server calculates every number. A model may only word what the
// numbers show, and it stays off until the owner has validated a model.

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReportAnalysisStatus { Ready, NotEnoughData, NoMatchingReport, Unavailable, Refused }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReportFindingKind { Pattern, Change, Difficulty, Engagement }

public sealed class ReportAnalysisOptions
{
    public const string SectionName = "Orbit:Reports:Analysis";
    /// <summary>Off by default. Turning it on is not enough by itself: a validated <see cref="IReportExplainer"/> must also be registered.</summary>
    public bool Enabled { get; set; }
    /// <summary>
    /// Says that every school in this database is invented. A model outside ORBIT's own servers is used only when this is true and the person is also
    /// one of the test accounts (Orbit:Ai:Providers:HostedTestUserIds). Never true for a database with real schools. Off by default.
    /// </summary>
    public bool SyntheticDataOnly { get; set; }
    /// <summary>
    /// AI Reports for every teacher, school manager and admin, without a list of accounts. Only <see cref="Orbit.Web.Ai.HostedTrialSettings"/> sets it: in Development, for the
    /// one database the owner declared invented. It gives nobody a right to see more data.
    /// </summary>
    public bool AllReportAccounts { get; set; }
    /// <summary>How long one model may take to read a request for AI Reports, and to write its text. A model on a slow computer needs more.</summary>
    [Range(5, 1800)] public int ReadingSeconds { get; set; } = 20;
    [Range(5, 1800)] public int WritingSeconds { get; set; } = 60;
    public FollowUpOptions FollowUp { get; set; } = new();
}

/// <summary>
/// "Orbit:Reports:Analysis:FollowUp": when a student is listed for academic follow-up. A sign that somebody should look at the submissions. It is not a
/// diagnosis: it says nothing about ability, learning difficulties or causes.
/// </summary>
public sealed class FollowUpOptions
{
    /// <summary>With fewer assignments due (or, for lateness, fewer submissions) nothing is said about a student.</summary>
    [Range(1, 50)] public int MinimumAssignments { get; set; } = 3;
    /// <summary>Listed when the submission rate is below this percentage.</summary>
    [Range(1, 100)] public int SubmissionRateBelow { get; set; } = 50;
    /// <summary>Listed when at least this percentage of the submissions was late.</summary>
    [Range(1, 100)] public int LateRateFrom { get; set; } = 50;
}

public sealed class ReportQuestion
{
    [StringLength(500)] public string? Question { get; set; }
    public Guid? School { get; set; }
}

public sealed record ReportEvidence(string Label, string Value);
public sealed record ReportFinding(string Text, IReadOnlyList<ReportEvidence> Evidence, ReportFindingKind Kind);

/// <param name="Evidence">The figures the server calculated for this question. Present even while the written analysis is off.</param>
public sealed record ReportAnalysisView(ReportAnalysisStatus Status, string Message, string? ReportKey, string? ReportUrl, string? Summary, IReadOnlyList<ReportFinding> Findings,
    IReadOnlyList<string> Suggestions, IReadOnlyList<ReportEvidence> Evidence, string? Period, IReadOnlyList<string> Definitions, IReadOnlyList<string> Limitations);

/// <summary>What a model wrote, before it is checked. Its sentences point at figures as {{E1}} and never contain a number themselves.</summary>
public sealed record ReportExplanation(string Summary, IReadOnlyList<ReportExplanationFinding> Findings, IReadOnlyList<string> Suggestions);
public sealed record ReportExplanationFinding(string Text, IReadOnlyList<string> Evidence, string Kind);

/// <summary>
/// The single place a model will be connected after it is validated. The person's typed question is deliberately not part of it (it can contain
/// a name), and an implementation must check privacy (<c>ProviderLocality</c>) and credits before it calls a model.
/// </summary>
public interface IReportExplainer
{
    /// <summary>Null means: not available now.</summary>
    Task<ReportExplanation?> ExplainAsync(string prompt, string responseSchema, CancellationToken ct);
}

/// <summary>The current state: no model is connected, so nothing can be sent or charged.</summary>
public sealed class InactiveReportExplainer : IReportExplainer
{
    public Task<ReportExplanation?> ExplainAsync(string prompt, string responseSchema, CancellationToken ct) => Task.FromResult<ReportExplanation?>(null);
}
