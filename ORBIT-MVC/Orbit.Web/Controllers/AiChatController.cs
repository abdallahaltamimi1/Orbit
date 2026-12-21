using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Chat;

namespace Orbit.Web.Controllers;

/// <summary>What the browser sends. Only the text and (after the first message) the opaque conversation id: never a role, school or user.</summary>
public sealed record ChatMessageInput(string? ConversationId, string? Message);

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
    private const int MaxRequestBytes = 16 * 1024;

    /// <summary>Sends one message. 409 means "an earlier message of this conversation is still being answered" (a duplicate submission).</summary>
    [HttpPost("messages")]
    [MaxRequestBody(MaxRequestBytes)]
    public async Task<IActionResult> Send([FromBody] ChatMessageInput? input, CancellationToken ct)
    {
        var entry = await EnterAsync(ct);
        if (entry.Who is not { } who) return entry.Denied!;
        if (input is null) return BadRequest();

        // RequestAborted: when the person presses Stop (the browser aborts the request), the model call is cancelled too.
        var reply = await chat.SendAsync(who, input.ConversationId, input.Message ?? "", ct);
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
        kind = reply.Kind, records = reply.Records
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
        var turns = conversations.Snapshot(conversation).Select(t => new { fromUser = t.FromUser, status = t.Status.ToString(), text = t.Text, citations = t.Citations, links = t.Links, kind = t.Kind, records = t.Records });
        return Ok(new { conversationId = conversation.Id, turns });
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
