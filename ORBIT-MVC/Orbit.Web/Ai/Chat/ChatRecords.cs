using Orbit.Ai.Security;
using Orbit.Web.Ai.Records;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Ai.Chat;

/// <summary>
/// Turns the result of a record tool into an answer of the chat. A question, a follow-up, "show more" and the rules by words all come through here, so the same question has the same
/// figures whichever way it was understood.
/// </summary>
public sealed class ChatRecords(RecordRunner runner, ILogger<ChatRecords> log)
{
    private const int MostLinks = 4;

    public static RecordQuery Query(ReadIntent intent) => new(intent.Id, new RecordArguments(intent.Values), Say("ar", "en"));

    /// <param name="list">The list before this question, for "which of them ...".</param>
    /// <param name="unproven">Limits that came from a hidden word. Nobody knows whether it is a name, so an empty list must not look like a fact about it.</param>
    /// <returns>Null when this role has no such tool.</returns>
    public async Task<PlatformAnswer?> AnswerAsync(AiPrincipal who, RecordQuery query, RecordQuery? list, CancellationToken ct, IReadOnlySet<string>? unproven = null)
    {
        if (!Guid.TryParse(who.UserId, out var userId)) return null;
        var context = new RecordContext(who, userId, Guid.TryParse(who.SchoolId, out var school) ? school : null, query.Language, DateTime.UtcNow);
        if (query.Arguments[RecordRefine.Among] is not null && query.Previous is null) query = query with { Previous = await runner.PeopleOfAsync(context, list, ct) };
        if (await runner.RunAsync(context, query, ct) is not { } ran) return null;
        log.LogInformation("Assistant: {Tool} for {Role} gave {Rows} records.", query.Tool, who.Role, ran.Outcome.Result?.TotalRows);
        if (ran.Outcome.Result is not { } result)
            return new(context.T(ran.Outcome.ClarificationAr ?? "", ran.Outcome.ClarificationEn ?? ""), [], ChatKinds.Records, RecordView.Clarify(query.Language, ran.Outcome.Options ?? []));
        if (result.IsEmpty && unproven is { Count: > 0 } && await UnknownAsync(context, query, unproven, ct) is { } word)
            return new(context.T($"لم أجد «{word}» في «{result.Title(query.Language)}» المتاحة لك، لذلك لا أعرض نتيجة. تأكد من الاسم، أو اكتب السؤال بدونه.",
                $"I could not find \"{word}\" in \"{result.Title(query.Language)}\" as you may see it, so I show no result. Check the name, or ask without it."), [], ChatKinds.Records, RecordView.Clarify(query.Language, []));
        return new(RecordText.Deterministic(result, query.Language), result.Links.Take(MostLinks).ToList(), ChatKinds.Records, RecordView.From(result, query.Language))
        {
            Query = ran.Query with { Arguments = ran.Query.Arguments with { Page = result.Page } }
        };
    }

    /// <summary>Whether this person has a class or grade of that name.</summary>
    public async Task<bool> IsClassAsync(AiPrincipal who, string name, CancellationToken ct) => who.Role switch
    {
        AiRole.SchoolAdmin => await AnswerAsync(who, new("school.classes", new(new Dictionary<string, string> { ["section"] = name }), "en"), null, ct) is { Records.Rows.Count: > 0 },
        AiRole.Teacher => await AnswerAsync(who, new("teacher.classes", new(new Dictionary<string, string> { [RecordRefine.Where] = "class = " + name.Replace(';', ' ') }), "en"), null, ct) is { Records.Rows.Count: > 0 },
        _ => false
    };

    /// <summary>
    /// The hidden word that no record has, or null when the list is empty for another reason: the word finds records without the other limits, or there are no records at all.
    /// "Ahmad has nothing this week" and "nobody here is called Ahmad" are two different answers.
    /// </summary>
    private async Task<string?> UnknownAsync(RecordContext context, RecordQuery query, IReadOnlySet<string> unproven, CancellationToken ct)
    {
        async Task<bool> FindsAsync(Func<string, bool> keeps) => await runner.RunAsync(context, query with { Arguments = new RecordArguments(query.Arguments.Values.Where(v => keeps(v.Key)).ToDictionary()) }, ct)
            is { Outcome.Result: { IsEmpty: false } };
        if (await FindsAsync(unproven.Contains) || !await FindsAsync(name => !unproven.Contains(name))) return null;
        return string.Join("، ", unproven.Select(name => query.Arguments[name]).OfType<string>().Distinct());
    }
}
