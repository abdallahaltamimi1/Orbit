using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Models;

/// <summary>The units and topics of a channel, in the order the teacher gave them. CanManage: the reader may add, rename, move and delete them.</summary>
public sealed record ChannelOutline(Guid ChannelId, IReadOnlyList<ChannelTopic> Topics, bool CanManage)
{
    public IEnumerable<ChannelTopic> Units => Topics.Where(topic => topic.ParentId is null);
    public IEnumerable<ChannelTopic> In(ChannelTopic unit) => Topics.Where(topic => topic.ParentId == unit.Id);
    public ChannelTopic? Find(Guid? id) => id is null ? null : Topics.FirstOrDefault(topic => topic.Id == id);

    /// <summary>"Unit · Topic", or null for an item without a unit.</summary>
    public string? Path(Guid? id) => Find(id) is not { } topic ? null : Find(topic.ParentId) is { } unit ? $"{unit.Title} · {topic.Title}" : topic.Title;

    /// <summary>The ids an item is found under: its own topic, and the unit around it.</summary>
    public string Keys(Guid? id) => Find(id) is not { } topic ? "" : topic.ParentId is { } unit ? $"{unit} {topic.Id}" : topic.Id.ToString();

    public static async Task<ChannelOutline> ReadAsync(OrbitIdentityContext db, Guid channelId, bool canManage, CancellationToken ct) =>
        new(channelId, await db.Set<ChannelTopic>().AsNoTracking().Where(topic => topic.ChannelId == channelId)
            .OrderBy(topic => topic.Position).ThenBy(topic => topic.CreatedAt).ToListAsync(ct), canManage);
}

/// <summary>What the classroom adds to the page of the posts. Null on a page means that the classroom tables do not exist yet.</summary>
public sealed record ClassroomFacts(ChannelOutline Outline, IReadOnlyDictionary<Guid, ChannelPostSetting> Settings, IReadOnlyList<ChannelPost> Waiting)
{
    public bool Pinned(Guid postId) => Settings.GetValueOrDefault(postId)?.PinnedAt is not null;
    public Guid? TopicOf(Guid postId) => Settings.GetValueOrDefault(postId)?.TopicId;
}

/// <summary>A select with the units and topics of a channel. Name is the form field, Id the element, Selected the current topic.</summary>
public sealed record TopicSelect(ChannelOutline Outline, string Id, string Name = "topicId", Guid? Selected = null, string? Bind = null);

/// <summary>"Now" or "at a time", as one form field that holds an Amman time or nothing.</summary>
public sealed record ScheduleField(string Id, string Name = "publishAt", string? Value = null);

/// <summary>The members of a channel. Students is null for a reader who may only know how many there are.</summary>
public sealed record ChannelMembersPage(ChannelHeader Header, IReadOnlyList<ChannelMember>? Students, bool ReadOnly);
public sealed record ChannelMember(string Name, string? Class, DateTime? JoinedAt);

/// <summary>What a search inside one channel found. Kind is "Post", "Announcement", "Lesson", "File", "Video" or "Assignment".</summary>
public sealed record ChannelSearchHit(string Kind, string Title, string? Extract, string Href);
public sealed record ChannelSearchPage(string Query, IReadOnlyList<ChannelSearchHit> Hits);

/// <summary>A video as it is shown in a list.</summary>
public sealed record VideoCard(EducationalVideo Video, string Subject, string Teacher)
{
    public Guid? TopicId { get; init; }
    public bool IsOwn { get; init; }
}
