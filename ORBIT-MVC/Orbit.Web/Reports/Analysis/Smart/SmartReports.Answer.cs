using Orbit.Ai.Security;
using Orbit.Web.Data;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Reports.Analysis.Smart;

/// <summary>How the words of a question in the chat may be read.</summary>
internal enum SmartAnswerMode { MayAsk, RulesOnly }

/// <summary>
/// The same engine for one question in the chat: the same access check, the same reading of the words, the same queries and the same figures as an AI report. No model writes a text here,
/// nothing is put into the history, and a report that is being prepared on the page is not in the way.
/// </summary>
public sealed partial class SmartReports
{
    /// <summary>A question should not take as long as a report.</summary>
    private static readonly TimeSpan AnswerLimit = TimeSpan.FromSeconds(45);

    /// <param name="earlier">The answer the question changes ("only Grade 7"). The rights to it are checked again.</param>
    /// <param name="mayAsk">False when no model answers at present: then only a question whose every word the rules know gets figures.</param>
    public async Task<SmartEvent> AnswerAsync(AiPrincipal who, string question, SmartStored? earlier, IReadOnlyDictionary<string, string>? answers, bool mayAsk, ReportAudience audience, CancellationToken ct)
    {
        if (User(who, audience) is not { } user) return Denied;
        if (earlier is not null && (earlier.UserId != user || earlier.Spec.Audience != audience || await OpenedAsync(user, earlier.SchoolId, audience, ct) is not { } context || !StillTaught(earlier.Spec.Taught, context))) earlier = null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(AnswerLimit);
        var request = new SmartReportRequest { Text = question, School = audience == ReportAudience.Admin ? null : Guid.TryParse(who.SchoolId, out var school) ? school : null, Answers = answers?.ToDictionary(x => x.Key, x => x.Value) };
        // A manager or teacher of several schools must not get the figures of the first one.
        if (audience != ReportAudience.Admin && request.School is null) return Denied;
        try { return await MakeAsync(who, user, request, earlier, _ => Task.CompletedTask, audience, mayAsk ? SmartAnswerMode.MayAsk : SmartAnswerMode.RulesOnly, limit.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Failed(Say("استغرق حساب الإجابة وقتًا طويلًا. اختر فترة أو نطاقًا أصغر.", "Calculating the answer took too long. Choose a shorter period or a smaller scope."));
        }
    }
}
