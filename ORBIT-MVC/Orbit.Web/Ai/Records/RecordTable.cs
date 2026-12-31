using Orbit.Web.Ai.Chat;

namespace Orbit.Web.Ai.Records;

/// <summary>Builds the result of a tool that shows one table, so that every such tool pages, counts and names its columns in the same way.</summary>
internal static class RecordTable
{
    /// <param name="cells">The texts of one row, in the order of <paramref name="columns"/>.</param>
    public static RecordOutcome Of<T>(IRecordTool tool, RecordContext c, RecordArguments a, int pageSize, (string Ar, string En) title, IReadOnlyList<RecordColumn> columns,
        IReadOnlyList<T> rows, Func<T, string[]> cells, IReadOnlyList<RecordFact> facts, IReadOnlyList<ChatLink> links, (string? Ar, string? En) scope = default)
    {
        var (page, total, number) = RecordArgs.Page(rows, a, pageSize);
        var shown = page.Select(row =>
        {
            var texts = cells(row);
            return (IReadOnlyDictionary<string, string>)columns.Select((column, i) => (column.Key, Text: texts[i])).ToDictionary(x => x.Key, x => x.Text);
        }).ToList();
        return RecordOutcome.Ok(new RecordResult(tool.Name, title.Ar, title.En, columns, shown, facts, total, number, pageSize, links, scope.Ar, scope.En));
    }

    /// <summary>The scope line of an answer that is limited to a period; nothing when none was named.</summary>
    public static (string? Ar, string? En) Scope(RecordPeriod? period) => period is null ? default : ("الفترة " + period.Text, "Period " + period.Text);

    /// <summary>A code for the person's words, or the question to ask. Used for states such as "scheduled" or "accepted".</summary>
    public static bool Contains(string text, string words) => SubjectNames.Holds(text, words);
}
