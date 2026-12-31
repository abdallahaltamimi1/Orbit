using System.Globalization;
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
/// The one ORBIT assistant on the server. It adds the "conversation" part around the services that already have the answers:
///
///   message -> bounds check -> conversation (owned by this person) -> one-at-a-time guard
///           -> ActionAssistant (an order: prepares the card of an action, free, no quota)
///           -> AssistantRouter (guidance, account facts, records, report figures: free, no quota)
///           -> quota -> the person's records -> RagService (approved sources) -> citations + verified page links
///           -> stored in the conversation -> reply
///
/// What it does NOT do: it never reads identity from the browser (the caller passes the server-resolved
/// <see cref="AiPrincipal"/>), never changes ORBIT data because of a message (only the confirm button of a card does, see
/// <see cref="Actions.ActionAssistant"/>), and never decides permissions - the engine's AccessPolicy filters the sources before anything is ranked. Documents of a school are
/// for its own students, teachers and managers: the chat of the platform admin reads global sources only.
/// </summary>
public sealed class AiChatService(RagService engine, IKnowledgeStore knowledge, ChatConversationStore conversations, ChatNavigator navigator, ChatCapacity capacity,
    IAiQuotaPolicy quota, IAiUsageConfirmation confirmation, IAiUsageLog usage, IOptions<ChatOptions> options, IStringLocalizer<ChatResource> text, ILogger<AiChatService> log,
    Records.RecordAssistant records, ChatRecords chatRecords, AssistantRouter router, Actions.ActionAssistant actions, NavigationRegistry navigation, SchoolDocumentAnswer schoolAnswer)
{
    /// <param name="page">Where the person is, as the browser says. It only helps to understand the question.</param>
    public async Task<ChatReply> SendAsync(AiPrincipal who, string? conversationId, string message, CancellationToken ct, ChatPage? page = null)
    {
        var question = (message ?? "").Trim();
        // The answer has the language of the question. The change ends with this method.
        if (ChatWords.IsArabic(question) is { } arabic) CultureInfo.CurrentUICulture = new CultureInfo(arabic ? "ar" : "en");
        if (who.Role == AiRole.Anonymous || question.Length == 0 || question.Length > options.Value.MaxMessageChars)
            return Plain(conversationId ?? "", ChatStatus.Rejected, text["Status.Rejected", options.Value.MaxMessageChars].Value);

        // A conversation the person does not own (or that expired) is simply replaced by a new one: the reply carries the new id.
        // The same happens when who-may-read-what changed since the conversation began (see ChatConversation.KnowledgeRevision):
        // old answers and their citations are never reused after an audience change, a revocation or a new approval.
        var conversation = await ConversationAsync(who, conversationId, ct);

        if (!conversations.TryBeginTurn(conversation))
            return Plain(conversation.Id, ChatStatus.Busy, text["Status.Busy"].Value);
        var entered = false;
        // Nobody waits forever: understanding the question and answering it share one limit, so whatever a model, a search or a queue does,
        // the turn ends with a friendly sentence before the browser gives up. The button of a card is not part of this.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(options.Value.AnswerTimeoutSeconds));
        try
        {
            // Resolve navigation before a message can be treated as a card field or sent to a model.
            var turns = conversations.Snapshot(conversation);
            var context = ChatContext.Read(who, turns, actions.Current(who, conversation.Id), navigation);
            var move = await navigation.ResolveAsync(who, conversation.Id, question, limit.Token, context.PageKey, router.CanAsk);
            // A tentative reply waits: a model is asked first, and it is used only when that does not know either.
            if (move is { Tentative: false })
            {
                // The person went somewhere else. The limits of the question before it must not come back with the next one.
                conversation.LastIntent = null;
                conversations.Add(conversation, new ChatTurn(true, question, ChatStatus.Answered, [], []),
                    new ChatTurn(false, move.Text, move.Status, [], move.Links, move.Kind));
                return move;
            }

            ChatReply reply;
            var earlier = turns.Where(t => t.FromUser).Select(t => t.Text).TakeLast(3).ToList();
            var action = await actions.ReadAsync(who, conversation.Id, question, page?.Path, earlier, false, limit.Token, context);
            var outcome = action is null ? await router.AnswerAsync(who, question, page, new(earlier, conversation.LastIntent, conversation.LastList, conversation.LastAnalysis, context), limit.Token) : AssistantOutcome.Learning;
            // Only a model could tell that this was an order.
            if (outcome.Intent?.Id == AssistantIntents.Change) action = await actions.ReadAsync(who, conversation.Id, question, page?.Path, earlier, true, limit.Token, context, outcome.Intent.Operation);
            // "Forget it" also closes the card that is open.
            if (outcome.Intent?.Id == AssistantIntents.TakeBack) action = await actions.CancelOpenAsync(who, conversation.Id, limit.Token);
            // Only a greeting or a question back leaves what was talked about as it is.
            conversation.LastIntent = action is not null || outcome.Answer is null ? null : outcome.Intent ?? (outcome.Answer.Kind == ChatKinds.Platform ? conversation.LastIntent : null);
            Remember(conversation, outcome.Answer);
            var schoolDocuments = action is null && outcome.SearchSchool ? await SchoolDocumentsAsync(who, limit.Token) : [];
            // The records assistant of the isolated environment may still know a question that nobody understood here. The educational model may only try it with
            // the documents of the person's own school. Without such documents nothing is searched and the ready answer is used.
            if (action is not null) reply = Reply(conversation.Id, action);
            else if (move is not null && !Knows(outcome)) reply = move with { Tentative = false };
            // The model found the page. It opens only because the person asked to go there, and only a page that this account has.
            else if (outcome.Intent is { Operation: Operations.Navigate, Also.Count: 0 } target && target.Id.StartsWith(AssistantIntents.Page, StringComparison.Ordinal) && outcome.Answer is { } found
                && NavigationRegistry.Understood(conversation.Id, question, found.Links) is { } opened) reply = opened;
            else if (schoolDocuments.Count == 0 && outcome.Answer is { } known && (outcome.Understood || !records.Available(who.Role)))
            {
                reply = Ready(conversation.Id, known, outcome.Status) with { Choices = Offered(who, known) };
                // The page answers one reading of the message and the actions the other, so the text says why both are there.
                if (reply.Choices is not null && !known.Offer)
                    reply = reply with { Text = reply.Text + "\n" + ServerText.Say("وإن كنت تريد شيئًا جديدًا، فاختر الإجراء وسأجهّزه معك.", "If you want something new, choose the action and I will prepare it with you.") };
            }
            // Only the parts that need a model take one of the few places. The report assistant takes its own.
            else if (!(entered = capacity.TryEnter())) return Plain(conversation.Id, ChatStatus.Busy, text["Status.Busy"].Value);
            else
            {
                var links = navigator.Match(who, question);
                try { reply = await AnswerAsync(who, conversation, question, links, schoolDocuments, limit.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { reply = TimedOut(conversation.Id, links); }
                // The engine reports a cancelled model call as "cancelled"; when the person did not cancel, it was the time limit.
                if (reply.Status == ChatStatus.Cancelled && !ct.IsCancellationRequested) reply = TimedOut(conversation.Id, links);
                // The documents do not have it: the ready answer. A question that nobody understood keeps that answer without credits too, as it needs none.
                var useReady = reply.Status == ChatStatus.NoSources || reply.Status == ChatStatus.QuotaClosed && outcome.Status == ChatStatus.Answered;
                if (schoolDocuments.Count > 0 && useReady && outcome.Answer is { } ready) reply = Ready(conversation.Id, ready, outcome.Status);
                // It was searched as a lesson only because nobody could read it. Then "no approved sources" would name the wrong reason.
                if (reply.Status is ChatStatus.NoSources or ChatStatus.QuotaClosed && outcome.Otherwise is { } unread) reply = Ready(conversation.Id, unread, ChatStatus.Unavailable);
            }
            // A cancelled request leaves no trace; everything else is kept so the transcript matches what the person saw.
            if (reply.Status != ChatStatus.Cancelled)
                conversations.Add(conversation, new ChatTurn(true, question, ChatStatus.Answered, [], []),
                    new ChatTurn(false, reply.Text, reply.Status, reply.Citations, reply.Links, reply.Kind, reply.Records, reply.School));
            return reply;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // The limit was reached while the question was still being understood. It is kept, so that "try again" continues the same conversation.
            var late = TimedOut(conversation.Id, navigator.Match(who, question));
            conversations.Add(conversation, new ChatTurn(true, question, ChatStatus.Answered, [], []), new ChatTurn(false, late.Text, late.Status, [], late.Links, late.Kind));
            return late;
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
            if (entered) capacity.Leave();
            conversations.EndTurn(conversation);
        }
    }

    /// <summary>The actions to choose from under an answer: those for the things it is about, or all of the role when the request could not be served and nothing fits.</summary>
    private IReadOnlyList<Actions.ActionChoice>? Offered(AiPrincipal who, PlatformAnswer answer)
    {
        var fitting = actions.Choices(who.Role, answer.OfferFor);
        // The page alone is the answer when it is known what the request is about and no action makes such a thing.
        if (fitting.Count == 0 && answer.Offer && (answer.OfferFor.Count == 0 || answer.Links.Count == 0)) fitting = actions.Choices(who.Role);
        return fitting.Count > 0 ? fitting : null;
    }

    /// <summary>Whether the question was understood. A page that the words could not find is then no longer needed.</summary>
    private static bool Knows(AssistantOutcome outcome) => outcome.Answer is null ? outcome.Otherwise is null : outcome.Status != ChatStatus.Unavailable && outcome.Intent is { Id: not AssistantIntents.Unclear };

    /// <summary>
    /// The approved documents of this person's own school that they may read, or none. Who they are and which school they belong to comes from the server's own
    /// records. The store applies AccessPolicy (approved, same school, in the audience) here and again when the text is read; this list can only narrow it.
    /// </summary>
    private async Task<IReadOnlyCollection<string>> SchoolDocumentsAsync(AiPrincipal who, CancellationToken ct)
    {
        if (!AssistantIntents.MayAskAboutSchool(who)) return [];
        var readable = await knowledge.GetReadableSourcesAsync(new RetrievalFilter(who), ct);
        return readable.Where(source => source.Scope == SourceScope.School && source.OwnerSchoolId == who.SchoolId).Select(source => source.Id).ToList();
    }

    /// <summary>What the next question may refer to. An answer without a list ends "show more", but "which of them" may still mean the list before it.</summary>
    private static void Remember(ChatConversation conversation, PlatformAnswer? answer)
    {
        conversation.LastRecordQuery = answer?.Records?.HasMore == true ? answer.Query : null;
        if (answer?.Query is { } query) conversation.LastList = query;
        if (answer?.Analysis is { } analysis) conversation.LastAnalysis = analysis;
    }

    private static ChatReply Ready(string conversationId, PlatformAnswer answer, ChatStatus status) => new(conversationId, status, answer.Text, [], answer.Links, answer.Kind, answer.Records);

    /// <summary>The conversation of this person, or a new one when it is unknown, over, or older than the last change of who may read what.</summary>
    private async Task<ChatConversation> ConversationAsync(AiPrincipal who, string? conversationId, CancellationToken ct)
    {
        var revision = await knowledge.GetRevisionAsync(ct);
        var conversation = conversations.Find(conversationId, who);
        if (conversation is not null && conversation.KnowledgeRevision != revision)
        {
            conversations.Remove(conversation.Id, who);
            conversation = null;
        }
        return conversation ?? conversations.Start(who, revision);
    }

    // ---- Actions: the buttons and fields of the card. Every rule about them is in ActionAssistant. ----------------------------------------------------

    /// <summary>The card of an action, for a button instead of a sentence. Null when this person has no such action.</summary>
    public async Task<ChatReply?> OpenActionAsync(AiPrincipal who, string? conversationId, string actionId, string? path, CancellationToken ct)
    {
        if (actions.Choices(who.Role).FirstOrDefault(a => a.Id == actionId) is not { } chosen) return null;
        var conversation = await ConversationAsync(who, conversationId, ct);
        return await actions.OpenAsync(who, conversation.Id, actionId, path, ct) is { } opened ? Store(who, conversation, chosen.Title, Reply(conversation.Id, opened)) : null;
    }

    /// <summary>A file for an action. The conversation remembers that there was one, not its name.</summary>
    public async Task<ChatReply?> AttachAsync(AiPrincipal who, string? conversationId, string? planId, string? path, IFormFile file, CancellationToken ct)
    {
        if (!actions.Choices(who.Role).Any(a => a.File)) return null;
        var conversation = await ConversationAsync(who, conversationId, ct);
        return await actions.AttachAsync(who, conversation.Id, planId, path, file, ct) is { } attached ? Store(who, conversation, text["Action.FileAttached"].Value, Reply(conversation.Id, attached)) : null;
    }

    public Task<ChatReply?> ViewActionAsync(AiPrincipal who, string planId, CancellationToken ct) => CardAsync(who, planId, () => actions.ViewAsync(who, planId, ct));
    public Task<ChatReply?> UpdateActionAsync(AiPrincipal who, string planId, IReadOnlyDictionary<string, string?> values, CancellationToken ct) => CardAsync(who, planId, () => actions.UpdateAsync(who, planId, values, ct));
    public Task<ChatReply?> ConfirmActionAsync(AiPrincipal who, string planId, int revision, int step, CancellationToken ct) => CardAsync(who, planId, () => actions.ConfirmAsync(who, planId, revision, step, ct));
    public Task<ChatReply?> CancelActionAsync(AiPrincipal who, string planId, CancellationToken ct) => CardAsync(who, planId, () => actions.CancelAsync(who, planId, ct));
    public Actions.ActionCard? CurrentCard(AiPrincipal who, string conversationId) => actions.Current(who, conversationId);

    private async Task<ChatReply?> CardAsync(AiPrincipal who, string planId, Func<Task<Actions.ActionReply?>> work)
    {
        if (actions.ConversationOf(who, planId) is not { } conversationId || await work() is not { } done) return null;
        // The end of an action stays in the conversation as one sentence, with its links and without anything that is shown only once.
        if (done.Finished is { } sentence && conversations.Find(conversationId, who) is { } conversation)
            conversations.Add(conversation, new ChatTurn(false, sentence, ChatStatus.Answered, [], done.Card?.Steps.LastOrDefault(s => s.Message == sentence)?.Links ?? [], ChatKinds.Action));
        return Reply(conversationId, done);
    }

    private ChatReply Store(AiPrincipal who, ChatConversation conversation, string said, ChatReply reply)
    {
        conversation.LastIntent = null;
        conversations.Add(conversation, new ChatTurn(true, said, ChatStatus.Answered, [], []), new ChatTurn(false, reply.Text, reply.Status, [], reply.Links, reply.Kind));
        return reply;
    }

    private static ChatReply Reply(string conversationId, Actions.ActionReply action) =>
        new(conversationId, ChatStatus.Answered, action.Text, [], action.Links, ChatKinds.Action) { Card = action.Card, Choices = action.Choices };

    /// <param name="onlySources">The only sources that may be searched. Empty: every source this person may read.</param>
    private async Task<ChatReply> AnswerAsync(AiPrincipal who, ChatConversation conversation, string question, IReadOnlyList<ChatLink> links, IReadOnlyCollection<string> onlySources, CancellationToken ct)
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

        if (onlySources.Count > 0) return await SchoolAnswerAsync(who, conversation, question, links, onlySources, ct);

        var request = new AiRequest(who, EducationalTask.Chat, question,
            History: conversations.HistoryForModel(conversation),
            SourceIds: onlySources.Count > 0 ? onlySources : null,
            GlobalOnly: !AssistantIntents.HasSchoolRole(who),                 // a school's private material is only for the people of that school
            SingleEdition: true);                                             // two curriculum editions never mix inside one answer
        return await AskEngineAsync(who, conversation.Id, request, links, ct);
    }

    private async Task<ChatReply> AskEngineAsync(AiPrincipal who, string conversationId, AiRequest request, IReadOnlyList<ChatLink> links, CancellationToken ct)
    {
        var answer = await engine.AskAsync(request, ct);
        await RecordUsageAsync(who, answer);
        // Charged only now - after a real, independently-verified result - never on the earlier pre-flight check.
        if (answer.Status == AnswerStatus.Grounded) await confirmation.ConfirmSuccessfulUseAsync(who, EducationalTask.Chat, ct);

        return answer.Status switch
        {
            AnswerStatus.Grounded => new ChatReply(conversationId, ChatStatus.Answered, answer.Text, answer.Citations.Select(ToChatCitation).ToList(), links),
            AnswerStatus.NoRelevantSources => new ChatReply(conversationId, ChatStatus.NoSources,
                text[links.Count > 0 ? "Status.NoSourcesLinks" : "Status.NoSources"].Value, [], links),
            AnswerStatus.Cancelled => Plain(conversationId, ChatStatus.Cancelled, text["Status.Cancelled"].Value),
            AnswerStatus.Timeout => new ChatReply(conversationId, ChatStatus.Timeout, text["Status.Timeout"].Value, [], links),
            AnswerStatus.Rejected => new ChatReply(conversationId, ChatStatus.Rejected, text["Status.Rejected", options.Value.MaxMessageChars].Value, [], links),
            // Unavailable, missing model, bad response: the person only sees a friendly sentence, never the provider's message.
            _ => new ChatReply(conversationId, ChatStatus.Unavailable, text["Status.Unavailable"].Value, [], links)
        };
    }

    /// <summary>
    /// A question for the school's own documents. The model may word the answer when the server has one that is fast enough; otherwise, and
    /// whenever it is late or unavailable, the matching passages of the documents are quoted (see <see cref="SchoolDocumentAnswer"/>).
    /// </summary>
    private async Task<ChatReply> SchoolAnswerAsync(AiPrincipal who, ChatConversation conversation, string question, IReadOnlyList<ChatLink> links,
        IReadOnlyCollection<string> sourceIds, CancellationToken ct)
    {
        ChatReply? model = null;
        if (options.Value.SchoolModelSeconds > 0)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(options.Value.SchoolModelSeconds));
            var request = new AiRequest(who, EducationalTask.Chat, question,
                History: conversations.HistoryForModel(conversation), SourceIds: sourceIds, SingleEdition: true);
            try { model = await AskEngineAsync(who, conversation.Id, request, links, limit.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { model = TimedOut(conversation.Id, links); }
            var late = model.Status is ChatStatus.Timeout or ChatStatus.Unavailable || model.Status == ChatStatus.Cancelled && !ct.IsCancellationRequested;
            if (!late) return model;
        }

        var quoted = await schoolAnswer.QuoteAsync(who, conversation.Id, question, sourceIds, ct);
        if (quoted.Status == ChatStatus.NoSources)
            return quoted with { Text = text[links.Count > 0 ? "Status.NoSourcesLinks" : "Status.NoSources"].Value, Links = links };
        // Quoting costs no AI: it is listed in the usage log but never charged.
        try { await usage.RecordAsync(new AiUsageEntry(who.UserId, who.SchoolId, who.Role, EducationalTask.Chat, AnswerStatus.Grounded, null, TimeSpan.Zero, quoted.Citations.Count, DateTimeOffset.UtcNow), ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "The chat usage row could not be saved."); }
        return quoted with { Links = links };
    }

    private ChatReply TimedOut(string conversationId, IReadOnlyList<ChatLink> links) => new(conversationId, ChatStatus.Timeout, text["Status.Timeout"].Value, [], links);

    /// <summary>
    /// "Show more": the next page of the conversation's last records answer. No model is involved (the page is shown as it is), and the tool
    /// re-checks the person's scope, so a permission that changed since the first page applies at once.
    /// </summary>
    public async Task<ChatReply> MoreAsync(AiPrincipal who, string conversationId, CancellationToken ct)
    {
        var conversation = conversations.Find(conversationId, who);
        if (conversation?.LastRecordQuery is not { } last || RecordContextFor(who, "") is not { } context)
            return Plain(conversationId, ChatStatus.Rejected, text["Status.NoMore"].Value);
        if (!conversations.TryBeginTurn(conversation)) return Plain(conversation.Id, ChatStatus.Busy, text["Status.Busy"].Value);
        CultureInfo.CurrentUICulture = new CultureInfo(last.Language);   // the next page has the language of the first one
        try
        {
            var next = last with { Arguments = last.Arguments with { Page = last.Arguments.Page + 1 } };
            // A right that was taken away since the first page leaves no tool, and then there is no next page.
            if (await chatRecords.AnswerAsync(who, next, null, ct) is not { } answer) return Plain(conversationId, ChatStatus.Rejected, text["Status.NoMore"].Value);
            conversation.LastRecordQuery = answer.Records?.HasMore == true ? answer.Query : null;
            var reply = Ready(conversation.Id, answer, ChatStatus.Answered);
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
        var arabic = ChatWords.IsArabic(question) ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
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
