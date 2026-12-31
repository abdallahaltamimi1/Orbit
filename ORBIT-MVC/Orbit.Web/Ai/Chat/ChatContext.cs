using Orbit.Ai.Security;

namespace Orbit.Web.Ai.Chat;

/// <summary>
/// What "it", "there" and "no, I meant ..." can refer to: the kind of ORBIT's last reply and the page it was about.
/// The TEXT of a reply is never part of it, because it can hold names and figures. A model gets a line such as "opened or offered the page Nav.Lessons" and nothing more.
/// </summary>
/// <param name="Reply">The last reply in a few fixed English words. Null at the beginning of a conversation.</param>
/// <param name="PageKey">The page that the last replies pointed to, when it was exactly one.</param>
/// <param name="Subject">What the conversation is about, for a message that leaves it out ("no, I meant add a new one").</param>
public sealed record ChatContext(string? Reply, string? PageKey, ChatSubject? Subject = null)
{
    /// <summary>How many replies back "the page" may point. Older ones are most likely forgotten by the person too.</summary>
    private const int Replies = 2;
    /// <summary>How many of the person's own messages may still say what "a new one" means.</summary>
    private const int Questions = 3;

    /// <param name="card">The card of the conversation, if there is one. Only its action and its state are told, never its details.</param>
    public static ChatContext Read(AiPrincipal who, IReadOnlyList<ChatTurn> turns, Actions.ActionCard? card, NavigationRegistry navigation)
    {
        var replies = turns.Where(t => !t.FromUser).TakeLast(Replies).Reverse().ToList();
        if (replies.Count == 0) return new(null, null);
        List<string> Keys(ChatTurn turn) => turn.Links.Select(link => navigation.KeyOf(who, link.Href)).OfType<string>().Distinct().ToList();

        var last = replies[0];
        var pages = Keys(last);
        var kind = last switch
        {
            { Status: not ChatStatus.Answered } => "could not answer",
            { Kind: ChatKinds.Navigation } => "opened or offered a page",
            { Kind: ChatKinds.Records } => "showed records",
            { Kind: ChatKinds.Report or ChatKinds.ReportWritten } => "showed figures of a report",
            { Kind: ChatKinds.Action } => "prepared an action",
            { Kind: ChatKinds.Knowledge } => "answered from learning sources or school documents",
            _ => "gave information, steps or a question back"
        };
        if (last.Kind == ChatKinds.Action && card is not null) kind += $", state {card.State}";
        // The person's own words come first. A page or a card only tells what the conversation is about when they named nothing.
        var subject = turns.Where(t => t.FromUser).TakeLast(Questions).Reverse().Select(t => ChatSubjects.Talked(new ChatWords(t.Text))).FirstOrDefault(s => s is not null)
            ?? replies.SelectMany(Keys).Select(ChatSubjects.OfPage).FirstOrDefault(s => s is not null);
        return new(kind + (pages.Count > 0 ? "; pages in it: " + string.Join(", ", pages) : "") + (subject is null ? "" : "\nSubject of the conversation: " + subject.Key),
            replies.Select(Keys).FirstOrDefault(keys => keys.Count > 0) is [var only] ? only : null, subject);
    }
}
