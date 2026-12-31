using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Ai.Records;
using Orbit.Web.Infrastructure;

namespace Orbit.Web.Controllers;

/// <summary>What the browser sends: the text, (after the first message) the opaque conversation id and which page is open. Never a role or a user.</summary>
public sealed record ChatMessageInput(string? ConversationId, string? Message, ChatPage? Page = null);

/// <summary>What a card sends. The values are words for the fields of the card; which record they mean, and whether this person may use it, is decided on the server.</summary>
public sealed record AssistantActionInput(string? ConversationId, string? Action, ChatPage? Page = null);
public sealed record AssistantValuesInput(Dictionary<string, string?>? Values);
public sealed record AssistantConfirmInput(int Revision, int Step);

/// <summary>
/// The JSON endpoints behind the floating chatbot (Phase 5.2.5). Thin on purpose: it checks the two gates, asks
/// <see cref="AiChatService"/> and returns the result.
///
/// Every action starts with <see cref="EnterAsync"/>:
///  1. the chatbot feature must be on (deployment master switch AND the admin's "Chatbot" switch), otherwise 404, as if the
///     endpoint did not exist;
///  2. the signed-in person must resolve to exactly one AI role (student, teacher, school admin or platform admin) through
///     <see cref="IAiPrincipalResolver"/> - the role and school are read from the server's records, never from the request.
/// Requests are anti-forgery protected (header token), size limited and rate limited per person.
/// </summary>
[Authorize]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting("ai-chat")]
[Route("ai/chat")]
public sealed class AiChatController(IAiPrincipalResolver principals, AiFeatureService features, AiChatService chat, ChatConversationStore conversations,
    IKnowledgeStore knowledge) : Controller
{
    private const int MaxRequestBytes = 16 * 1024, MaxValuesBytes = 64 * 1024, MaxValues = 40, MaxFileRequestBytes = MaxFileBytes + MaxRequestBytes;
    public const int MaxFileBytes = 5 * 1024 * 1024;

    /// <summary>Sends one message. 409 means "an earlier message of this conversation is still being answered" (a duplicate submission).</summary>
    [HttpPost("messages")]
    [MaxRequestBody(MaxRequestBytes)]
    public async Task<IActionResult> Send([FromBody] ChatMessageInput? input, CancellationToken ct)
    {
        var entry = await EnterAsync(ct);
        if (entry.Who is not { } who) return entry.Denied!;
        if (input is null) return BadRequest();

        // RequestAborted: when the person presses Stop (the browser aborts the request), the model call is cancelled too.
        var reply = await chat.SendAsync(who, input.ConversationId, input.Message ?? "", ct, input.Page);
        var body = Body(reply);
        return reply.Status == ChatStatus.Busy ? StatusCode(StatusCodes.Status409Conflict, body) : Ok(body);
    }

    /// <summary>The next page of the conversation's last records answer (re-checked like the first page).</summary>
    [HttpPost("conversations/{id}/more")]
    public async Task<IActionResult> More(string id, CancellationToken ct)
    {
        var entry = await EnterAsync(ct);
        if (entry.Who is not { } who) return entry.Denied!;
        var reply = await chat.MoreAsync(who, id, ct);
        return reply.Status == ChatStatus.Busy ? StatusCode(StatusCodes.Status409Conflict, Body(reply)) : Ok(Body(reply));
    }

    private static object Body(ChatReply reply) => new
    {
        conversationId = reply.ConversationId, status = reply.Status.ToString(), text = reply.Text, citations = reply.Citations, links = reply.Links,
        openPage = reply.OpenPage, kind = reply.Kind, records = Full(reply.Records), school = reply.School, action = reply.Card, choices = reply.Choices
    };

    // ---- Actions ------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Opens the card of an action. Nothing is carried out.</summary>
    [HttpPost("actions"), MaxRequestBody(MaxRequestBytes), EnableRateLimiting(WorkRateLimits.AssistantActions)]
    public Task<IActionResult> OpenAction([FromBody] AssistantActionInput? input, CancellationToken ct) =>
        ActionAsync(who => string.IsNullOrEmpty(input?.Action) ? Task.FromResult<ChatReply?>(null) : chat.OpenActionAsync(who, input.ConversationId, input.Action, input.Page?.Path, ct), ct);

    /// <summary>The card as it is now, for example while a lesson is being created.</summary>
    [HttpGet("actions/{id}"), EnableRateLimiting(WorkRateLimits.AssistantActions)]
    public Task<IActionResult> ViewAction(string id, CancellationToken ct) => ActionAsync(who => chat.ViewActionAsync(who, id, ct), ct);

    [HttpPost("actions/{id}"), MaxRequestBody(MaxValuesBytes), EnableRateLimiting(WorkRateLimits.AssistantActions)]
    public Task<IActionResult> UpdateAction(string id, [FromBody] AssistantValuesInput? input, CancellationToken ct) =>
        ActionAsync(who => input?.Values is not { Count: <= MaxValues } values ? Task.FromResult<ChatReply?>(null) : chat.UpdateActionAsync(who, id, values, ct), ct);

    /// <summary>The only request that carries something out. It names the card exactly as the person saw it.</summary>
    [HttpPost("actions/{id}/confirm"), MaxRequestBody(MaxRequestBytes), EnableRateLimiting(WorkRateLimits.AssistantActions)]
    public Task<IActionResult> ConfirmAction(string id, [FromBody] AssistantConfirmInput? input, CancellationToken ct) =>
        ActionAsync(who => input is null ? Task.FromResult<ChatReply?>(null) : chat.ConfirmActionAsync(who, id, input.Revision, input.Step, ct), ct);

    [HttpPost("actions/{id}/cancel"), EnableRateLimiting(WorkRateLimits.AssistantActions)]
    public Task<IActionResult> CancelAction(string id, CancellationToken ct) => ActionAsync(who => chat.CancelActionAsync(who, id, ct), ct);

    /// <summary>An Excel file for the open card, or for a new import. It is read on this server only.</summary>
    [HttpPost("files"), RequestSizeLimit(MaxFileRequestBytes), RequestFormLimits(MultipartBodyLengthLimit = MaxFileRequestBytes), EnableRateLimiting(WorkRateLimits.AssistantActions)]
    public Task<IActionResult> AttachFile([FromForm] IFormFile? file, [FromForm] string? conversationId, [FromForm] string? plan, [FromForm] string? path, CancellationToken ct) =>
        ActionAsync(who => file is null ? Task.FromResult<ChatReply?>(null) : chat.AttachAsync(who, conversationId, plan, path, file, ct), ct);

    /// <summary>404 for a card that is over, belongs to somebody else or is not offered to this person: the three look the same.</summary>
    private async Task<IActionResult> ActionAsync(Func<AiPrincipal, Task<ChatReply?>> work, CancellationToken ct)
    {
        var entry = await EnterAsync(ct);
        if (entry.Who is not { } who) return entry.Denied!;
        return await work(who) is { } reply ? Ok(Body(reply)) : NotFound();
    }

    /// <summary>
    /// A records answer for the panel, complete: every column with its heading, every row of this page, every figure, and what they cover. The page size of the tools keeps it small, and
    /// "hasMore" offers the next page. The links are not repeated here, they belong to the answer.
    /// </summary>
    private static object? Full(RecordView? view) => view is null ? null : new
    {
        view.Title, view.Columns, view.Kinds, view.Rows, view.Facts, view.Scope, view.Notice, view.Notes, view.HasMore, view.Options, Parts = view.Parts.Select(Full)
    };

    /// <summary>The caller's saved conversation history (owner-only): id, title (first question), dates and message count.</summary>
    [HttpGet("conversations")]
    public async Task<IActionResult> History(CancellationToken ct)
    {
        var entry = await EnterAsync(ct);
        if (entry.Who is not { } who) return entry.Denied!;
        return Ok(new { conversations = conversations.History(who).Select(c => new { id = c.Id, title = c.Title, createdAt = c.CreatedAt, lastUsedAt = c.LastUsedAt, messages = c.Messages }) });
    }

    /// <summary>The caller's most recent conversation (for a new tab with no conversation id); 404 when there is none.</summary>
    [HttpGet("conversations/latest")]
    public async Task<IActionResult> Latest(CancellationToken ct)
    {
        var entry = await EnterAsync(ct);
        if (entry.Who is not { } who) return entry.Denied!;
        var conversation = conversations.Latest(who);
        if (conversation is null) return NotFound();
        return await Transcript(conversation.Id, ct);
    }

    /// <summary>The messages of the person's own conversation, so the widget can show it again after a page change.</summary>
    [HttpGet("conversations/{id}")]
    public async Task<IActionResult> Transcript(string id, CancellationToken ct)
    {
        var entry = await EnterAsync(ct);
        if (entry.Who is not { } who) return entry.Denied!;
        // Someone else's conversation looks exactly like one that does not exist.
        var conversation = conversations.Find(id, who);
        if (conversation is null) return NotFound();
        // If who-may-read-what changed since the conversation began, its old answers are forgotten (never shown again).
        if (conversation.KnowledgeRevision != await knowledge.GetRevisionAsync(ct))
        {
            conversations.Remove(id, who);
            return NotFound();
        }
        var turns = conversations.Snapshot(conversation).Select(t => new { fromUser = t.FromUser, status = t.Status.ToString(), text = t.Text, citations = t.Citations, links = t.Links, kind = t.Kind, records = Full(t.Records), school = t.School });
        return Ok(new { conversationId = conversation.Id, turns, action = chat.CurrentCard(who, id) });
    }

    /// <summary>Explicit deletion by the owner of one saved conversation. (POST, not DELETE, so the normal anti-forgery form rules apply.)</summary>
    [HttpPost("conversations/{id}/delete")]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        var entry = await EnterAsync(ct);
        if (entry.Who is not { } who) return entry.Denied!;
        conversations.Remove(id, who);
        return NoContent();
    }

    private sealed record Entry(AiPrincipal? Who, IActionResult? Denied);

    private async Task<Entry> EnterAsync(CancellationToken ct)
    {
        if (!await features.IsEnabledAsync(AiFeature.Chatbot, ct)) return new Entry(null, NotFound());
        var who = await principals.ResolveAsync(User, ct);
        return who.Role == AiRole.Anonymous ? new Entry(null, Forbid()) : new Entry(who, null);
    }
}
