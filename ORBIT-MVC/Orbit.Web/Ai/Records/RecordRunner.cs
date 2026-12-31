using Microsoft.Extensions.Options;

namespace Orbit.Web.Ai.Records;

/// <summary>
/// The one way in which the chat runs a record tool: for a question, for a follow-up and for "show more". The registry gives a role only its own tools, and every run checks the
/// person again in the database, so a right that was taken away between two pages is gone on the second one.
/// </summary>
public sealed class RecordRunner(RecordToolRegistry registry, IOptions<RecordOptions> options)
{
    /// <returns>The answer, and the query as it was understood in the end.</returns>
    public async Task<(RecordOutcome Outcome, RecordQuery Query)?> RunAsync(RecordContext c, RecordQuery query, CancellationToken ct)
    {
        if (registry.Find(c.Who.Role, query.Tool) is not { } tool) return null;
        var outcome = await RecordRefine.RunAsync(tool, c, query.Arguments, options.Value.PageSize, query.Previous, ct);
        // "لأحمد" is hidden from the model as one word. If nothing has that name, the word without its first letter is tried once.
        if (outcome.Result is null or { IsEmpty: true } && WithoutPreposition(query.Arguments.Values) is { } shorter)
        {
            var second = query with { Arguments = query.Arguments with { Values = shorter } };
            if (await RecordRefine.RunAsync(tool, c, second.Arguments, options.Value.PageSize, query.Previous, ct) is { Result: { IsEmpty: false } } better) return (better, second);
        }
        return (outcome, query);
    }

    /// <summary>Whom or what the last list was about, for "which of them ...". Read again and not remembered, so it is only what this person may see now.</summary>
    public async Task<IReadOnlySet<string>?> PeopleOfAsync(RecordContext c, RecordQuery? last, CancellationToken ct)
    {
        if (last is null || await RunAsync(c, last with { Arguments = last.Arguments with { Page = 1, Everything = true } }, ct) is not { Outcome.Result: { Columns.Count: > 0 } result }) return null;
        var column = result.Columns.FirstOrDefault(x => x.Kind == RecordValueKind.Person) ?? result.Columns[0];
        return result.Rows.Select(r => RecordArgs.Key(r.GetValueOrDefault(column.Key, ""))).Where(x => x.Length > 0).ToHashSet();
    }

    private static Dictionary<string, string>? WithoutPreposition(IReadOnlyDictionary<string, string> values)
    {
        var changed = values.ToDictionary(v => v.Key, v => RecordRefine.Parameters.All(p => p.Name != v.Key) && v.Value.Length > 4 && v.Value[0] is 'ل' or 'ب' or 'و' or 'ف' or 'ك' ? v.Value[1..] : v.Value);
        return changed.Any(v => v.Value != values[v.Key]) ? changed : null;
    }
}
