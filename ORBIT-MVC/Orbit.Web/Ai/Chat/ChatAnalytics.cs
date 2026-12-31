using Orbit.Ai.Security;
using Orbit.Web.Ai.Records;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis;
using Orbit.Web.Reports.Analysis.Smart;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Ai.Chat;

/// <summary>What the next question may refer to: the analysis before it, or a question back that is still open.</summary>
public sealed record AnalysisMemory(SmartStored? Report, string? Asked = null, SmartClarification? Open = null);

/// <summary>
/// Answers an analytical question in the chat with the engine of the AI Reports (<see cref="SmartReports"/>): the same rights, queries and definitions, so both give the same figure.
/// The sentences are ORBIT's own (SmartStory). No model writes a figure or a conclusion here.
/// </summary>
public sealed class ChatAnalytics(SmartReports? engine = null)
{
    private const int MostFacts = 8, MostParts = 3, MostRows = 25, MostFindings = 3;

    /// <summary>The words "Submission rate" after "which measure do you mean?" are the answer to that question and not a new one.</summary>
    public static SmartOption? Chosen(AnalysisMemory? memory, string question)
    {
        var words = ChatWords.Clean(question);
        return memory?.Open?.Options.FirstOrDefault(o => ChatWords.Clean(o.Label) == words);
    }

    /// <param name="mayAsk">False while no model answers: then only a question whose every word the rules know gets figures.</param>
    /// <returns>Null when this person has no reports of this kind.</returns>
    public async Task<(PlatformAnswer Answer, AnalysisMemory? Memory)?> AnswerAsync(AiPrincipal who, string question, bool changes, AnalysisMemory? memory, bool mayAsk, ChatLink? link, CancellationToken ct)
    {
        if (engine is null || ReportAssistant.AudienceOf(who.Role) is not { } audience || audience == ReportAudience.Student) return null;
        Dictionary<string, string>? answers = null;
        if (Chosen(memory, question) is { } chosen) (answers, question, changes) = (new() { [memory!.Open!.Key] = chosen.Value }, memory.Asked ?? question, memory.Report is not null);
        var done = await engine.AnswerAsync(who, question, changes ? memory?.Report : null, answers, mayAsk, audience, ct);
        IReadOnlyList<ChatLink> links = link is null ? [] : [link];
        if (done.Clarification is { } back)
            return (new(back.Question, [], ChatKinds.Records, RecordView.Clarify(Say("ar", "en"), back.Options.Select(o => o.Label).ToList())), new(changes ? memory?.Report : null, question, back));
        if (done.Report is { } report) return (new(Text(report), links, ChatKinds.Records, View(report, links)), new(done.Stored));
        return (new(done.Message ?? Say("لم أستطع حساب هذه الإجابة.", "I could not calculate this answer."), links), null);
    }

    private static string Text(SmartReport report) => string.Join('\n', report.Narrative.Findings.Select(f => f.Text).Take(MostFindings).Prepend(report.Narrative.Summary).Where(x => x.Length > 0).Distinct());

    private static RecordView View(SmartReport report, IReadOnlyList<ChatLink> links)
    {
        var facts = report.Facts.Where(f => f.Value is not null).Take(MostFacts).Select(f => new RecordViewFact(f.Label, ReportExport.Text(f.Value, f.Kind) + (f.Note is null ? "" : $" ({f.Note})"))).ToList();
        var scope = string.Join(" · ", report.Filters.Select(f => $"{f.Label}: {f.Value}").Prepend(report.Period));
        var tables = report.Tables.Select(Table).ToList();
        // What was left out comes before the general remarks: it changes how the figures are read.
        var notes = report.Missing.Concat(report.Limitations).Distinct().ToList();
        return tables.Count == 0 ? new RecordView(report.Title, [], [], facts, null, false, scope, [], links) { Notes = notes }
            : tables[0] with { Facts = facts, Scope = scope, Links = links, Notes = [.. notes, .. tables[0].Notes], Parts = tables.Skip(1).Take(MostParts).ToList() };
    }

    private static RecordView Table(SmartTable table)
    {
        var rows = table.Rows.Take(MostRows).Select(r => (IReadOnlyList<string>)table.Columns.Select(c => ReportExport.Text(r.Values.GetValueOrDefault(c.Key), c.Kind)).ToList()).ToList();
        var notice = table.Total > rows.Count ? Say($"يعرض أول {rows.Count} من {table.Total}. الأرقام محسوبة من كل السجلات.", $"Showing the first {rows.Count} of {table.Total}. The figures count all of them.") : null;
        return new RecordView(table.Title, table.Columns.Select(c => c.Label).ToList(), rows, [], notice, false, null, [], [])
        {
            Kinds = table.Columns.Select(c => c.Kind == ReportValueKind.Percent ? "Number" : c.Kind.ToString()).ToList(), Notes = table.Notes
        };
    }
}
