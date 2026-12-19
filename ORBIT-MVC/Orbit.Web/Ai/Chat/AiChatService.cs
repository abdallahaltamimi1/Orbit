using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using Orbit.Ai.Contracts;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Resources;

namespace Orbit.Web.Ai.Chat;

/// <summary>
/// The floating chatbot's brain on the server. It adds only the "conversation" part around the one shared AI engine:
///
///   message -> bounds check -> conversation (owned by this person) -> one-at-a-time guard -> quota -> RagService
///           -> citations + verified page links -> stored in the conversation -> reply
///
/// What it does NOT do: it never reads identity from the browser (the caller passes the server-resolved
/// <see cref="AiPrincipal"/>), never changes any ORBIT data (the chat is read-only), and never decides permissions - the
/// engine's AccessPolicy filters the sources before anything is ranked. The platform admin's chat reads global sources only.
/// </summary>
public sealed class AiChatService(RagService engine, IKnowledgeStore knowledge, ChatConversationStore conversations, ChatNavigator navigator, ChatCapacity capacity,
    IAiQuotaPolicy quota, IAiUsageConfirmation confirmation, IAiUsageLog usage, IOptions<ChatOptions> options, IStringLocalizer<ChatResource> text, ILogger<AiChatService> log,
    Records.RecordAssistant records)
{
    public async Task<ChatReply> SendAsync(AiPrincipal who, string? conversationId, string message, CancellationToken ct)
    {
        var question = (message ?? "").Trim();
        if (who.Role == AiRole.Anonymous || question.Length == 0 || question.Length > options.Value.MaxMessageChars)
            return Plain(conversationId ?? "", ChatStatus.Rejected, text["Status.Rejected", options.Value.MaxMessageChars].Value);

        // A conversation the person does not own (or that expired) is simply replaced by a new one: the reply carries the new id.
        // The same happens when who-may-read-what changed since the conversation began (see ChatConversation.KnowledgeRevision):
        // old answers and their citations are never reused after an audience change, a revocation or a new approval.
        var revision = await knowledge.GetRevisionAsync(ct);
        var conversation = conversations.Find(conversationId, who);
        if (conversation is not null && conversation.KnowledgeRevision != revision)
        {
            conversations.Remove(conversation.Id, who);
            conversation = null;
        }
        conversation ??= conversations.Start(who, revision);

        if (!conversations.TryBeginTurn(conversation))
            return Plain(conversation.Id, ChatStatus.Busy, text["Status.Busy"].Value);
        if (!capacity.TryEnter())
        {
            conversations.EndTurn(conversation);
            return Plain(conversation.Id, ChatStatus.Busy, text["Status.Busy"].Value);
        }

        try
        {
            var links = navigator.Match(who, question);
            var reply = await AnswerAsync(who, conversation, question, links, ct);
            // A cancelled request leaves no trace; everything else is kept so the transcript matches what the person saw.
            if (reply.Status != ChatStatus.Cancelled)
                conversations.Add(conversation, new ChatTurn(true, question, ChatStatus.Answered, [], []),
                    new ChatTurn(false, reply.Text, reply.Status, reply.Citations, reply.Links, reply.Kind, reply.Records));
            return reply;
        }
        catch (OperationCanceledException)
        {
            return Plain(conversation.Id, ChatStatus.Cancelled, text["Status.Cancelled"].Value);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "A chat message failed unexpectedly.");
            return Plain(conversation.Id, ChatStatus.Error, text["Status.Error"].Value);
        }
        finally
        {
            capacity.Leave();
            conversations.EndTurn(conversation);
        }
    }

    private async Task<ChatReply> AnswerAsync(AiPrincipal who, ChatConversation conversation, string question, IReadOnlyList<ChatLink> links, CancellationToken ct)
    {
        // The existing quota policy decides. It is closed (refuses everything) until the quota step, so by default
        // the chatbot answers "not available for your account yet" and never reaches the model.
        if (!await quota.TryConsumeAsync(who, EducationalTask.Chat, ct))
            return new ChatReply(conversation.Id, ChatStatus.QuotaClosed, text["Status.QuotaClosed"].Value, [], links);

        // Role-Based AI: a question about the person's own records is answered from those records (read-only tools, re-checked scope);
        // everything else continues to the knowledge path below, unchanged.
        if (records.Available(who.Role) && RecordContextFor(who, question) is { } context)
        {
            var query = await records.RouteAsync(context, question, ct);
            if (query is not null)
            {
                var recordAnswer = await records.AnswerAsync(context, query, question, ct);
                conversation.LastRecordQuery = recordAnswer.View.HasMore ? recordAnswer.Query : null;
                await usage.RecordAsync(new AiUsageEntry(who.UserId, who.SchoolId, who.Role, EducationalTask.Chat, AnswerStatus.Grounded, null, TimeSpan.Zero, 0, DateTimeOffset.UtcNow), ct);
                await confirmation.ConfirmSuccessfulUseAsync(who, EducationalTask.Chat, ct);
                var recordLinks = recordAnswer.View.Links.Concat(links.Where(l => recordAnswer.View.Links.All(x => x.Href != l.Href))).Take(6).ToList();
                return new ChatReply(conversation.Id, ChatStatus.Answered, recordAnswer.Text, [], recordLinks, ChatKinds.Records, recordAnswer.View);
            }
        }

        var request = new AiRequest(who, EducationalTask.Chat, question,
            History: conversations.HistoryForModel(conversation),
            GlobalOnly: who.Role == AiRole.PlatformAdmin,   // the ORBIT admin's chat never shows a school's private material
            SingleEdition: true);                           // two curriculum editions never mix inside one answer
        var answer = await engine.AskAsync(request, ct);
        await RecordUsageAsync(who, answer);
        // Charged only now - after a real, independently-verified result - never on the earlier pre-flight check.
        if (answer.Status == AnswerStatus.Grounded) await confirmation.ConfirmSuccessfulUseAsync(who, EducationalTask.Chat, ct);

        return answer.Status switch
        {
            AnswerStatus.Grounded => new ChatReply(conversation.Id, ChatStatus.Answered, answer.Text, answer.Citations.Select(ToChatCitation).ToList(), links),
            AnswerStatus.NoRelevantSources => new ChatReply(conversation.Id, ChatStatus.NoSources,
                text[links.Count > 0 ? "Status.NoSourcesLinks" : "Status.NoSources"].Value, [], links),
            AnswerStatus.Cancelled => Plain(conversation.Id, ChatStatus.Cancelled, text["Status.Cancelled"].Value),
            AnswerStatus.Timeout => new ChatReply(conversation.Id, ChatStatus.Timeout, text["Status.Timeout"].Value, [], links),
            AnswerStatus.Rejected => new ChatReply(conversation.Id, ChatStatus.Rejected, text["Status.Rejected", options.Value.MaxMessageChars].Value, [], links),
            // Unavailable, missing model, bad response: the person only sees a friendly sentence, never the provider's message.
            _ => new ChatReply(conversation.Id, ChatStatus.Unavailable, text["Status.Unavailable"].Value, [], links)
        };
    }

    /// <summary>
    /// "Show more": the next page of the conversation's last records answer. No model is involved (the page is shown as it is), and the tool
    /// re-checks the person's scope, so a permission that changed since the first page applies at once.
    /// </summary>
    public async Task<ChatReply> MoreAsync(AiPrincipal who, string conversationId, CancellationToken ct)
    {
        var conversation = conversations.Find(conversationId, who);
        if (conversation?.LastRecordQuery is not { } last || !records.Available(who.Role) || RecordContextFor(who, "") is not { } context)
            return Plain(conversationId, ChatStatus.Rejected, text["Status.NoMore"].Value);
        if (!conversations.TryBeginTurn(conversation)) return Plain(conversation.Id, ChatStatus.Busy, text["Status.Busy"].Value);
        try
        {
            var next = last with { Arguments = last.Arguments with { Page = last.Arguments.Page + 1 } };
            var answer = await records.AnswerAsync(context with { Language = last.Language }, next, null, ct);
            conversation.LastRecordQuery = answer.View.HasMore ? answer.Query : null;
            var reply = new ChatReply(conversation.Id, ChatStatus.Answered, answer.Text, [], [], ChatKinds.Records, answer.View);
            conversations.Add(conversation, new ChatTurn(true, text["Records.ShowMore"].Value, ChatStatus.Answered, [], []),
                new ChatTurn(false, reply.Text, reply.Status, [], [], reply.Kind, reply.Records));
            return reply;
        }
        finally { conversations.EndTurn(conversation); }
    }

    /// <summary>The server-resolved caller of a record tool. The answer language follows the question (Arabic letters) or the interface.</summary>
    private static Records.RecordContext? RecordContextFor(AiPrincipal who, string question)
    {
        if (!Guid.TryParse(who.UserId, out var userId)) return null;
        var letters = question.Count(char.IsLetter);
        var arabic = letters > 0 ? question.Count(ch => ch is >= '؀' and <= 'ۿ') * 2 >= letters
            : System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
        return new Records.RecordContext(who, userId, Guid.TryParse(who.SchoolId, out var school) ? school : null, arabic ? "ar" : "en", DateTime.UtcNow);
    }

    /// <summary>One usage row (who, when, what kind, how long). The question and the answer are never stored.</summary>
    private async Task RecordUsageAsync(AiPrincipal who, AiAnswer answer)
    {
        try
        {
            await usage.RecordAsync(new AiUsageEntry(who.UserId, who.SchoolId, who.Role, EducationalTask.Chat, answer.Status,
                answer.Model, answer.Elapsed, answer.Citations.Count, DateTimeOffset.UtcNow));
        }
        catch (Exception ex) { log.LogWarning(ex, "The chat usage row could not be saved."); }   // logging must never break an answer
    }

    private static ChatCitation ToChatCitation(Citation c) => new(c.Marker, c.SourceTitle, c.Version, c.PageStart, c.PageEnd, c.Excerpt, c.Cited);

    private static ChatReply Plain(string conversationId, ChatStatus status, string message) => new(conversationId, status, message, [], []);
}
