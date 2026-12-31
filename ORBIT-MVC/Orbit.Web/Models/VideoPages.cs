using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.RegularExpressions;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Data;

namespace Orbit.Web.Models;

public sealed record VideoSubject(Guid Id, string Name);

/// <summary>What the reader chose above the video library.</summary>
public sealed record VideoFilter(string? Q = null, Guid? SubjectId = null, int? Grade = null, string? Language = null, bool Mine = false)
{
    public bool Any => !string.IsNullOrWhiteSpace(Q) || SubjectId is not null || Grade is not null || Language is not null || Mine;
}

public sealed record VideoLibraryPage(VideoFilter Filter, IReadOnlyList<VideoCard> Videos, IReadOnlyList<VideoSubject> Subjects, bool CanAdd);

public sealed record VideoAttachment(Guid Id, string Name, string ContentType, long Size);
public sealed record VideoChannel(Guid Id, string Name);

/// <summary>The player page. Questions hold no answers: they are checked on the server.</summary>
public sealed record VideoPage(VideoCard Card, IReadOnlyList<VideoAttachment> Files, IReadOnlyList<VideoChannel> Channels,
    IReadOnlyList<StudentQuestion> Questions, IReadOnlyList<VideoCard> Related);

/// <summary>The dialog that adds or changes a video. Video is null for a new one; the other values fill in what the channel already says.</summary>
public sealed record VideoEditor(EducationalVideo? Video, IReadOnlyList<VideoSubject> Subjects, IReadOnlyList<VideoChannel> Channels, IReadOnlyList<Guid> Chosen,
    IReadOnlyList<VideoAttachment> Files, bool CanSharePlatform, Guid? SubjectId, int? Grade, ChannelOutline? Outline, Guid? TopicId, int MaxFiles, int MaxFileBytes, long MaxVideoBytes, long FreeBytes);

public sealed class VideoInput
{
    [StringLength(160)] public string? Title { get; set; }
    [StringLength(2000)] public string? Description { get; set; }
    public string? Source { get; set; }
    [StringLength(300)] public string? YouTubeUrl { get; set; }
    public IFormFile? Video { get; set; }
    public IFormFile? Thumbnail { get; set; }
    public int? Seconds { get; set; }
    public Guid? SubjectId { get; set; }
    public int? Grade { get; set; }
    [StringLength(160)] public string? Unit { get; set; }
    [StringLength(160)] public string? Lesson { get; set; }
    public string? Language { get; set; }
    [StringLength(400)] public string? Tags { get; set; }
    public string? QuestionsJson { get; set; }
    public string? Visibility { get; set; }
    public Guid[] ChannelIds { get; set; } = [];
    /// <summary>The unit of the video in the channel the dialog was opened from.</summary>
    public Guid? TopicId { get; set; }
    public Guid? TopicChannelId { get; set; }
    public string? PublishAt { get; set; }
    public string? Operation { get; set; }
    public string? Version { get; set; }
    public List<IFormFile> Files { get; set; } = [];
    public Guid[] RemoveFiles { get; set; } = [];
}

/// <summary>The part of a form where a teacher chooses a video file or pastes a YouTube link.</summary>
public sealed record VideoSourceFields(long MaxVideoBytes, long FreeBytes)
{
    public long Limit => Math.Min(MaxVideoBytes, FreeBytes);
}

/// <summary>What the page of a channel needs to offer a video with a post. Subjects and grades are asked only when the channel does not say them itself.</summary>
public sealed record PostVideoForm(VideoSourceFields Source, bool AskSubject, bool AskGrade, IReadOnlyList<VideoSubject> Subjects, Guid? SubjectId, int? Grade);

/// <summary>The video in the form of a post. The names of the first five fields are those of the video dialog, because both use the same script.</summary>
public sealed class PostVideoInput
{
    public string? Source { get; set; }
    public IFormFile? Video { get; set; }
    public IFormFile? Thumbnail { get; set; }
    public int? Seconds { get; set; }
    public string? YouTubeUrl { get; set; }
    public Guid? VideoSubjectId { get; set; }
    public int? VideoGrade { get; set; }

    /// <summary>A post does not need a video: an empty form part means there is none.</summary>
    public bool IsGiven => Source == "YouTube" ? !string.IsNullOrWhiteSpace(YouTubeUrl) : Video is not null;
}

public static partial class VideoFormat
{
    public const int MaxTags = 8;

    /// <summary>"4:05" or "1:02:30".</summary>
    public static string Length(int seconds)
    {
        var time = TimeSpan.FromSeconds(seconds);
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes}:{time.Seconds:00}";
    }

    /// <summary>
    /// The id of a YouTube address, or null when it is not one. Only the id is stored. The player address is built from it, so nothing a person
    /// typed is ever used as an address.
    /// </summary>
    public static string? YouTubeId(string? address)
    {
        var text = address?.Trim() ?? "";
        if (!text.Contains("://", StringComparison.Ordinal)) text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;
        var host = uri.Host.ToLowerInvariant();
        foreach (var prefix in new[] { "www.", "m.", "music." }) if (host.StartsWith(prefix, StringComparison.Ordinal)) host = host[prefix.Length..];
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var id = host switch
        {
            "youtu.be" => parts.FirstOrDefault(),
            "youtube.com" or "youtube-nocookie.com" => parts switch
            {
                ["watch"] => Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query).TryGetValue("v", out var value) ? value.ToString() : null,
                ["embed" or "shorts" or "live" or "v", var given, ..] => given,
                _ => null
            },
            _ => null
        };
        return id is not null && Id().IsMatch(id) ? id : null;
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{11}$")] private static partial Regex Id();

    /// <summary>The topic words of a video, from a form field that separates them with commas (Arabic or Latin).</summary>
    public static List<string> Tags(string? text) => [.. (text ?? "").Split([',', '،', '\n', '#'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Where(tag => tag.Length <= 40).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxTags)];

    public static List<string> ReadTags(string? json)
    {
        try { return JsonSerializer.Deserialize<List<string>>(json ?? "[]") ?? []; }
        catch (JsonException) { return []; }
    }

    /// <summary>The practice questions of a video: only the types that can be checked exactly, so a student gets an honest answer at once.</summary>
    public static bool CanCheck(IReadOnlyList<TeacherQuestion> questions) => questions.All(question => question.Type is "mcq" or "tf");
}
