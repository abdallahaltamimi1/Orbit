using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace Orbit.Web.Data;

/// <summary>Limits for uploaded videos ("Orbit:Videos"). The teacher's storage plan is checked as well.</summary>
public sealed class VideoUploadLimits
{
    public long FileBytes { get; set; } = 200L * 1024 * 1024;
    /// <summary>The whole form: the video, its thumbnail and the attached files.</summary>
    public long RequestBytes { get; set; } = 225L * 1024 * 1024;
    /// <summary>Where the files are kept. Empty means App_Data/channel-videos. Never inside wwwroot.</summary>
    public string? Folder { get; set; }

    public bool IsValid() => FileBytes >= 1024 * 1024 && RequestBytes > FileBytes && RequestBytes <= 2L * 1024 * 1024 * 1024;
}

/// <summary>Lets the video form be larger than the other forms, but never larger than the configured limit. It runs before anything reads the form.</summary>
public sealed class VideoRequestLimit(IOptions<VideoUploadLimits> options) : IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var request = context.HttpContext.Request;
        var limit = options.Value.RequestBytes;
        if (request.ContentLength > limit)
        {
            context.Result = new StatusCodeResult(StatusCodes.Status413PayloadTooLarge);
            return;
        }
        if (context.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size) size.MaxRequestBodySize = limit;
        if (request.HasFormContentType && context.HttpContext.Features.Get<IFormFeature>()?.Form is null)
            context.HttpContext.Features.Set<IFormFeature>(new FormFeature(request, new FormOptions { MultipartBodyLengthLimit = limit }));
    }
}

/// <summary>The form of a channel post. A teacher may attach a video to it, so a teacher gets the limit of the videos and everyone else the usual one.</summary>
public sealed class PostRequestLimit(VideoRequestLimit videos, SubmissionRequestLimit files) : IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        if (context.HttpContext.User.IsInRole("Teacher")) videos.OnAuthorization(context); else files.OnAuthorization(context);
    }
}

/// <summary>Keeps uploaded videos and thumbnails on disk, outside wwwroot, so they can be reached only through the page that checks who is asking.</summary>
public sealed class VideoFiles(IWebHostEnvironment environment, IOptions<VideoUploadLimits> options, ILogger<VideoFiles> logger)
{
    public const string Mp4 = "video/mp4", WebM = "video/webm";
    private const int MaxThumbnail = 400 * 1024;

    private string Root
    {
        get
        {
            var path = Path.GetFullPath(string.IsNullOrWhiteSpace(options.Value.Folder)
                ? Path.Combine(environment.ContentRootPath, "App_Data", "channel-videos") : options.Value.Folder);
            var publicRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot")));
            if (path.Equals(publicRoot, StringComparison.OrdinalIgnoreCase) || path.StartsWith(publicRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Videos must be stored outside wwwroot.");
            return path;
        }
    }

    // The names come from the id alone. Nothing a person typed ever becomes part of a path.
    private string Folder(Guid id) => Path.Combine(Root, id.ToString("N"));
    public string VideoPath(Guid id, string contentType) => Path.Combine(Folder(id), contentType == WebM ? "video.webm" : "video.mp4");
    public string ThumbnailPath(Guid id) => Path.Combine(Folder(id), "thumbnail.jpg");

    /// <summary>Checks an uploaded video before anything is stored: its type and size, and whether browsers can play what is inside.</summary>
    public async Task<FilmCheck> CheckAsync(IFormFile file, CancellationToken ct)
    {
        var megabytes = options.Value.FileBytes / 1024 / 1024;
        if (await TypeOfAsync(file, ct) is not { } type)
            return new(null, ServerText.Say($"الملف ليس فيديو MP4 أو WebM صالحًا، أو أنه أكبر من {megabytes} م.ب.", $"The file is not a valid MP4 or WebM video, or it is larger than {megabytes} MB."));
        await using var stream = file.OpenReadStream();
        return await FilmFormat.PlaysAsync(stream, type == WebM, ct) ? new(type, null)
            : new(null, ServerText.Say("لا تستطيع المتصفحات تشغيل ترميز هذا الفيديو. احفظه بصيغة MP4 بترميز H.264 وصوت AAC، ثم ارفعه من جديد.",
                "Browsers cannot play the encoding of this video. Save it as an MP4 with H.264 video and AAC sound, then upload it again."));
    }

    /// <summary>The type of an uploaded video, decided by its first bytes and not by its name alone. Null when it is not an MP4 or a WebM within the limit.</summary>
    private async Task<string?> TypeOfAsync(IFormFile file, CancellationToken ct)
    {
        if (file.Length < 1024 || file.Length > options.Value.FileBytes) return null;
        var start = new byte[12];
        await using var stream = file.OpenReadStream();
        await stream.ReadExactlyAsync(start, ct);
        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (extension is ".mp4" or ".m4v" && start.AsSpan(4, 4).SequenceEqual("ftyp"u8)) return Mp4;
        return extension == ".webm" && start.AsSpan(0, 4).SequenceEqual(new byte[] { 0x1A, 0x45, 0xDF, 0xA3 }) ? WebM : null;
    }

    public async Task SaveAsync(Guid id, string contentType, IFormFile file, CancellationToken ct)
    {
        Directory.CreateDirectory(Folder(id));
        await using var target = new FileStream(VideoPath(id, contentType), FileMode.CreateNew, FileAccess.Write);
        await file.CopyToAsync(target, ct);
    }

    /// <summary>Saves the picture the browser took from the video. Anything that is not a small JPEG is left out, and the page shows an icon instead.</summary>
    public async Task<bool> SaveThumbnailAsync(Guid id, IFormFile? picture, CancellationToken ct)
    {
        if (picture is not { Length: > 100 and <= MaxThumbnail }) return false;
        var content = new byte[picture.Length];
        await using (var stream = picture.OpenReadStream()) await stream.ReadExactlyAsync(content, ct);
        if (!SubmissionUploads.HasSignature(content, "image/jpeg")) return false;
        Directory.CreateDirectory(Folder(id));
        await File.WriteAllBytesAsync(ThumbnailPath(id), content, ct);
        return true;
    }

    /// <summary>Opens a film for a viewer. Sharing "delete" lets its teacher remove or change the video while somebody still has the player open.</summary>
    public static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 64 * 1024, FileOptions.Asynchronous);

    /// <summary>Puts a film that was saved under a temporary id in the place of the video, instead of the film it had. Without a new film the place is only emptied.</summary>
    public void Promote(Guid temporary, Guid id)
    {
        Delete(id);
        if (Directory.Exists(Folder(temporary))) Directory.Move(Folder(temporary), Folder(id));
    }

    /// <summary>Deletes the files of a video. They are deleted after the database no longer shows the video, so a file that cannot be deleted is only logged.</summary>
    public void Delete(Guid id)
    {
        try { if (Directory.Exists(Folder(id))) Directory.Delete(Folder(id), recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { logger.LogWarning(error, "The files of video {Video} could not be deleted", id); }
    }
}

/// <summary>The result of checking an uploaded video: its content type, or the reason it was refused in the language of the reader.</summary>
public sealed record FilmCheck(string? Type, string? Refusal);
