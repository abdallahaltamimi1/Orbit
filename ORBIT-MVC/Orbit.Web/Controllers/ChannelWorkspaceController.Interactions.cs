using System.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

public sealed partial class ChannelWorkspaceController
{
    [HttpPost("{id:guid}/posts/{postId:guid}/comments")]
    public async Task<IActionResult> Comment(Guid id, Guid postId, string body, Guid? parentId, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (string.IsNullOrWhiteSpace(body) || body.Trim().Length > 2000)
            return this.FieldError(nameof(body), string.IsNullOrWhiteSpace(body) ? FormValidation.Required : FormValidation.Length(2000));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(id, ct)) return NotFound();
        var grant = await Grant(id, actor, ct);
        if (grant is not { Writable: true } || !(grant.CanInteract || grant.CanPost)) return NotFound();
        var author = await OpenPost(id, postId).Select(x => (Guid?)x.AuthorId).SingleOrDefaultAsync(ct);
        if (author is null) return NotFound();
        if (parentId.HasValue && !await db.Set<ChannelComment>().AnyAsync(x => x.Id == parentId &&
            x.PostId == postId && x.DeletedAt == null, ct)) return BadRequest();
        var now = DateTimeOffset.UtcNow;
        var comment = new ChannelComment { Id = Guid.NewGuid(), PostId = postId, AuthorId = actor.Id,
            ParentId = parentId, Body = body.Trim(), CreatedAt = now, UpdatedAt = now };
        db.Add(comment);
        await db.SaveChangesAsync(ct);
        await notifications.PostComment(grant.Channel, postId, author.Value, comment, ct);
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:guid}/posts/{postId:guid}/comments/{commentId:guid}/edit")]
    public async Task<IActionResult> EditComment(Guid id, Guid postId, Guid commentId, string body,
        string version, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (string.IsNullOrWhiteSpace(body) || body.Trim().Length > 2000)
            return this.FieldError(nameof(body), string.IsNullOrWhiteSpace(body) ? FormValidation.Required : FormValidation.Length(2000));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(id, ct)) return NotFound();
        var grant = await Grant(id, actor, ct);
        if (grant is not { Writable: true } || !(grant.CanInteract || grant.CanPost) ||
            !await db.Set<ChannelPost>().AnyAsync(x => x.Id == postId && x.ChannelId == id && x.DeletedAt == null && !x.IsHidden, ct)) return NotFound();
        var comment = await db.Set<ChannelComment>().SingleOrDefaultAsync(x => x.Id == commentId &&
            x.PostId == postId && x.DeletedAt == null, ct);
        if (comment is null || (comment.AuthorId != actor.Id && !grant.CanModerate)) return NotFound();
        if (Convert.ToHexString(comment.Version) != version) return Conflict();
        comment.Body = body.Trim(); comment.UpdatedAt = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:guid}/posts/{postId:guid}/comments/{commentId:guid}/delete")]
    public async Task<IActionResult> DeleteComment(Guid id, Guid postId, Guid commentId,
        string version, bool confirmed, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (!confirmed) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(id, ct)) return NotFound();
        var grant = await Grant(id, actor, ct);
        if (grant is not { Writable: true } || !(grant.CanInteract || grant.CanPost) ||
            !await db.Set<ChannelPost>().AnyAsync(x => x.Id == postId && x.ChannelId == id && x.DeletedAt == null && !x.IsHidden, ct)) return NotFound();
        var comment = await db.Set<ChannelComment>().SingleOrDefaultAsync(x => x.Id == commentId &&
            x.PostId == postId && x.DeletedAt == null, ct);
        if (comment is null || (comment.AuthorId != actor.Id && !grant.CanModerate)) return NotFound();
        if (Convert.ToHexString(comment.Version) != version) return Conflict();
        comment.DeletedAt = DateTimeOffset.UtcNow; comment.UpdatedAt = comment.DeletedAt.Value;
        try { await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:guid}/posts/{postId:guid}/like")]
    public async Task<IActionResult> Like(Guid id, Guid postId, CancellationToken ct) => await SetLike(id, postId, true, ct);

    [HttpPost("{id:guid}/posts/{postId:guid}/unlike")]
    public async Task<IActionResult> Unlike(Guid id, Guid postId, CancellationToken ct) => await SetLike(id, postId, false, ct);

    private async Task<IActionResult> SetLike(Guid id, Guid postId, bool liked, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(id, ct)) return NotFound();
        var grant = await Grant(id, actor, ct);
        if (grant is not { Writable: true } || !(grant.CanInteract || grant.CanPost)) return NotFound();
        var author = await OpenPost(id, postId).Select(x => (Guid?)x.AuthorId).SingleOrDefaultAsync(ct);
        if (author is null) return NotFound();
        var current = await db.Set<ChannelPostLike>().SingleOrDefaultAsync(x => x.PostId == postId && x.UserId == actor.Id, ct);
        if (liked && current is null) db.Add(new ChannelPostLike { PostId = postId, UserId = actor.Id, CreatedAt = DateTimeOffset.UtcNow });
        if (!liked && current is not null) db.Remove(current);
        await db.SaveChangesAsync(ct);
        if (liked && current is null) await notifications.PostLike(grant.Channel, postId, author.Value, actor.Id, ct);
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>A post of this channel that is neither deleted nor hidden by moderation.</summary>
    private IQueryable<ChannelPost> OpenPost(Guid channelId, Guid postId) => db.Set<ChannelPost>()
        .Where(x => x.Id == postId && x.ChannelId == channelId && x.DeletedAt == null && !x.IsHidden);

    private async Task<List<SubmissionAttachment>?> ReadFiles(List<IFormFile> files, CancellationToken ct)
    {
        var limits = uploadOptions.Value;
        if (files.Count > limits.FileCount || files.Sum(x => x.Length) > limits.TotalBytes) return null;
        var result = new List<SubmissionAttachment>();
        foreach (var file in files)
        {
            var item = await SubmissionUploads.Read(file, limits, ct);
            if (item is null) return null;
            result.Add(item);
        }
        return result;
    }

    [HttpPost("{id:guid}/posts/{postId:guid}/files")]
    [ServiceFilter(typeof(SubmissionRequestLimit), Order = 900)]
    public async Task<IActionResult> Upload(Guid id, Guid postId, List<IFormFile> files, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (!User.IsInRole("Teacher")) return Forbid();
        if (files.Count == 0) return BadRequest();
        var uploaded = await ReadFiles(files, ct);
        if (uploaded is null) return BadRequest(Orbit.Web.ServerText.Say("المرفق غير مسموح.", "The attachment is not allowed."));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(id, ct)) return NotFound();
        var grant = await Grant(id, actor, ct);
        if (grant is not { CanAuthor: true }) return NotFound();
        var post = await (await EditablePost(id, postId, ct)).AsNoTracking().SingleOrDefaultAsync(ct);
        if (post is null || !grant.CanEdit(post.AuthorId, actor.Id)) return NotFound();
        var limits = uploadOptions.Value;
        var existing = await db.Set<ChannelPostFile>().Where(x => x.PostId == postId).Select(x => x.Size).ToListAsync(ct);
        if (existing.Count + uploaded.Count > limits.FileCount || existing.Sum() + uploaded.Sum(x => x.Size) > limits.TotalBytes)
            return BadRequest(Orbit.Web.ServerText.Say("تجاوزت حدود المرفقات.", "The attachment limits were exceeded."));
        db.AddRange(uploaded.Select(file => new ChannelPostFile { Id = file.Id, PostId = postId,
            DisplayName = file.DisplayName, ContentType = file.ContentType, Size = file.Size,
            Content = file.Content, UploadedAt = DateTimeOffset.UtcNow }));
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet("{id:guid}/posts/{postId:guid}/files/{fileId:guid}")]
    public async Task<IActionResult> Download(Guid id, Guid postId, Guid fileId, bool inline, CancellationToken ct)
    {
        var actor = await Actor();
        if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (await Grant(id, actor, ct) is not { } grant) return NotFound();
        // The files of a waiting post can already be opened by the people who may publish it.
        var posts = grant.CanPost ? await EditablePost(id, postId, ct) : OpenPost(id, postId);
        var file = await (from post in posts.AsNoTracking()
                          join item in db.Set<ChannelPostFile>().AsNoTracking() on post.Id equals item.PostId
                          where item.Id == fileId
                          select item).SingleOrDefaultAsync(ct);
        if (file is null) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        Response.Headers.CacheControl = "no-store";
        return inline ? File(file.Content, file.ContentType) : File(file.Content, "application/octet-stream", file.DisplayName);
    }
}
