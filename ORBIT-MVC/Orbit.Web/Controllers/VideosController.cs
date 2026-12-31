using System.Data;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Ai.Text;
using Orbit.Web.Data;
using Orbit.Web.Models;

namespace Orbit.Web.Controllers;

/// <summary>
/// The educational videos of the teachers: the library, the player with its files and practice questions, and the dialog that adds or changes a
/// video. Who may open a video is decided in one place (<see cref="ChannelReadAccess"/>), for the page, the film, the picture and the files alike.
/// A video a person may not open answers 404, exactly like one that does not exist.
/// </summary>
[Authorize(Roles = "Teacher,Student,School")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("videos")]
public sealed partial class VideosController(OrbitIdentityContext db, UserManager<OrbitUser> users, ChannelReadAccess reading, SubscriptionEntitlements entitlements,
    ClassroomPublisher publisher, VideoFiles films, ChannelVideos channelVideos, PublicationClock clock, IOptions<VideoUploadLimits> videoLimits, IOptions<SubmissionUploadLimits> fileLimits) : Controller
{
    private const int MaxShown = 60;
    private static bool Arabic => OrbitCulture.Code == "ar";

    private async Task<OrbitUser?> Actor(CancellationToken ct) =>
        await ClassroomAvailability.IsReadyAsync(db, ct) && await users.GetUserAsync(User) is { AccountStatus: "Active", MustChangePassword: false } user ? user : null;

    private async Task<EducationalVideo?> Readable(Guid id, OrbitUser actor, CancellationToken ct) =>
        await (await reading.VideosAsync(actor.Id, User, ct)).AsNoTracking().SingleOrDefaultAsync(video => video.Id == id, ct);

    [HttpGet("")]
    public async Task<IActionResult> Index(VideoFilter filter, CancellationToken ct)
    {
        if (await Actor(ct) is not { } actor) return NotFound();
        var teacher = User.IsInRole("Teacher");
        if (!teacher) filter = filter with { Mine = false };
        var videos = (await reading.VideosAsync(actor.Id, User, ct)).AsNoTracking();
        if (filter.Mine) videos = videos.Where(video => video.OwnerUserId == actor.Id);
        if (filter.SubjectId is { } subject) videos = videos.Where(video => video.SubjectId == subject);
        if (filter.Grade is >= 1 and <= 12) videos = videos.Where(video => video.GradeLevel == filter.Grade);
        if (filter.Language is "ar" or "en") videos = videos.Where(video => video.Language == filter.Language);
        var found = await Cards(videos.OrderByDescending(video => video.PublishedAt ?? video.CreatedAt).Take(500), actor.Id, ct);
        if (!string.IsNullOrWhiteSpace(filter.Q))
        {
            // Spelling variants of Arabic letters count as the same, as in the search of a channel.
            var words = ArabicText.Normalize(filter.Q).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            found = [.. found.Where(card =>
            {
                var text = ArabicText.Normalize(string.Join(' ', card.Video.Title, card.Video.Description, card.Video.Unit, card.Video.Lesson, card.Subject, card.Teacher, string.Join(' ', VideoFormat.ReadTags(card.Video.TagsJson))));
                return words.All(text.Contains);
            })];
        }
        return View(new VideoLibraryPage(filter, [.. found.Take(MaxShown)], await Subjects(ct), teacher));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Show(Guid id, CancellationToken ct)
    {
        if (await Actor(ct) is not { } actor || await Readable(id, actor, ct) is not { } video) return NotFound();
        var visible = await reading.ChannelsAsync(actor.Id, User, ct);
        var card = (await Cards(db.Set<EducationalVideo>().AsNoTracking().Where(row => row.Id == id), actor.Id, ct)).Single();
        var channels = await (from link in db.Set<EducationalVideoChannel>()
                              join channel in db.Set<EducationalChannel>() on link.ChannelId equals channel.Id
                              where link.VideoId == id && visible.Contains(channel.Id)
                              orderby channel.NameEn
                              select new VideoChannel(channel.Id, Arabic ? channel.NameAr ?? channel.NameEn : channel.NameEn)).ToListAsync(ct);
        var related = await Cards(reading.PublishedVideos(visible).AsNoTracking()
            .Where(row => row.Id != id && row.SubjectId == video.SubjectId && row.GradeLevel == video.GradeLevel)
            .OrderByDescending(row => row.Unit != null && row.Unit == video.Unit).ThenByDescending(row => row.PublishedAt).Take(4), actor.Id, ct);
        return View(new VideoPage(card, await FilesOf(id, ct), channels, AssignmentQuestions.ForStudents(AssignmentQuestions.Read(video.QuestionsJson)), related));
    }

    /// <summary>The film itself. Range requests let the player jump to any moment.</summary>
    [HttpGet("{id:guid}/media")]
    public async Task<IActionResult> Media(Guid id, CancellationToken ct)
    {
        if (await Actor(ct) is not { } actor || await Readable(id, actor, ct) is not { Source: "Upload", ContentType: { } type }) return NotFound();
        var path = films.VideoPath(id, type);
        Response.Headers.XContentTypeOptions = "nosniff";
        return System.IO.File.Exists(path) ? File(VideoFiles.Open(path), type, System.IO.File.GetLastWriteTimeUtc(path), null!, enableRangeProcessing: true) : NotFound();
    }

    [HttpGet("{id:guid}/thumbnail")]
    public async Task<IActionResult> Thumbnail(Guid id, CancellationToken ct)
    {
        if (await Actor(ct) is not { } actor || await Readable(id, actor, ct) is not { HasThumbnail: true }) return NotFound();
        var path = films.ThumbnailPath(id);
        Response.Headers.XContentTypeOptions = "nosniff";
        return System.IO.File.Exists(path) ? PhysicalFile(path, "image/jpeg") : NotFound();
    }

    [HttpGet("{id:guid}/files/{fileId:guid}")]
    public async Task<IActionResult> Download(Guid id, Guid fileId, CancellationToken ct)
    {
        if (await Actor(ct) is not { } actor || await Readable(id, actor, ct) is null) return NotFound();
        var file = await db.Set<EducationalVideoFile>().AsNoTracking().SingleOrDefaultAsync(row => row.Id == fileId && row.VideoId == id, ct);
        if (file is null) return NotFound();
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(file.Content, file.ContentType, file.DisplayName);
    }

    /// <summary>Checks practice answers. It says which ones are right and never what the right answer is. Nothing is stored: this is practice.</summary>
    [HttpPost("{id:guid}/check")]
    [RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> Check(Guid id, Dictionary<string, string?> answers, CancellationToken ct)
    {
        if (await Actor(ct) is not { } actor || await Readable(id, actor, ct) is not { } video) return NotFound();
        var questions = AssignmentQuestions.Read(video.QuestionsJson);
        if (AssignmentQuestions.AcceptAnswers(questions, answers) is not { } accepted) return BadRequest();
        return Ok(AssignmentQuestions.Mark(questions, accepted).Select(row => new { id = row.Question.Id, answered = row.Answer.Length > 0, correct = row.Correct == true }));
    }

    private async Task<List<VideoCard>> Cards(IQueryable<EducationalVideo> videos, Guid actor, CancellationToken ct)
    {
        var rows = await (from video in videos
                          join subject in db.Set<SubjectCatalogEntry>() on video.SubjectId equals subject.Id
                          join teacher in db.Users on video.OwnerUserId equals teacher.Id
                          select new { video, subject.NameAr, subject.NameEn, teacher.DisplayName }).ToListAsync(ct);
        return [.. rows.Select(row => new VideoCard(row.video, Arabic ? row.NameAr ?? row.NameEn : row.NameEn, row.DisplayName) { IsOwn = row.video.OwnerUserId == actor })];
    }

    private Task<List<VideoAttachment>> FilesOf(Guid id, CancellationToken ct) => db.Set<EducationalVideoFile>().Where(file => file.VideoId == id).OrderBy(file => file.DisplayName)
        .Select(file => new VideoAttachment(file.Id, file.DisplayName, file.ContentType, file.Size)).ToListAsync(ct);

    private async Task<List<VideoSubject>> Subjects(CancellationToken ct) => [.. (await db.Set<SubjectCatalogEntry>().AsNoTracking().Where(row => row.IsActive).ToListAsync(ct))
        .Select(row => new VideoSubject(row.Id, Arabic ? row.NameAr ?? row.NameEn : row.NameEn)).OrderBy(row => row.Name, StringComparer.CurrentCulture)];
}
