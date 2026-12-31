using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Text;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Models;

namespace Orbit.Web.Data;

/// <summary>The lesson a student is studying, as the recommendations need it.</summary>
public sealed record StudiedLesson(string SubjectCode, int? Grade, string Topic, string Language, string Text, string[]? Curriculum = null,
    string[]? LessonTitles = null);

/// <summary>
/// One recommendation. Kind is "Video", "Lesson" (a teacher's explanation), "File" or "Plan" (a shared lesson). Practice: it has practice questions or
/// activities.
/// </summary>
public sealed record Recommendation(string Kind, string Title, string? Extract, string Href, string Teacher, bool Practice, int Files, VideoCard? Video, double Score);

/// <summary>
/// Finds published content of the teachers that fits the lesson a student is studying. Only content this student may open is looked at, before anything is
/// ranked: the lists come from <see cref="ChannelReadAccess"/>. Assignments, answer keys, drafts and waiting content are never read here.
/// Without content that is really near the lesson the answer is an empty list.
/// </summary>
public sealed class LearningRecommendations(OrbitIdentityContext db, ChannelReadAccess reading, IContentMeaning meaning)
{
    public const int MaxShown = 6;
    private sealed record Candidate(MeaningItem Item, Recommendation Shown, int? Grade, string? Language, string? LessonName, string? Curriculum = null);

    public async Task<IReadOnlyList<Recommendation>> ForAsync(Guid studentId, ClaimsPrincipal student, StudiedLesson lesson, CancellationToken ct)
    {
        var arabic = OrbitCulture.Code == "ar";
        var subjects = (await db.Set<SubjectCatalogEntry>().AsNoTracking().ToListAsync(ct)).Where(row => CurriculumSubjectCodes.Same(row.Code, lesson.SubjectCode)).ToList();
        if (subjects.Count == 0) return [];
        var channelIds = await reading.ChannelsAsync(studentId, student, ct);
        var classroom = await ClassroomAvailability.IsReadyAsync(db, ct);
        var candidates = classroom ? await VideosAsync(channelIds, subjects, lesson, arabic, ct) : new List<Candidate>();
        candidates.AddRange(await PostsAndPlansAsync(channelIds, subjects, lesson.Grade, classroom, ct));
        // Require independent evidence of the lesson before asking the local model to rank it.
        // A general motion lesson can have very high similarity to an explanation of momentum.
        string[] topics = [lesson.Topic, .. lesson.LessonTitles ?? []];
        var matches = candidates.Select(row => (Row: row, Match: topics.Max(topic =>
            Math.Max(StudyTopic.TitleMatch(topic, row.Shown.Title), StudyTopic.TitleMatch(topic, row.LessonName)))))
            .Where(x => x.Match > 0).ToList();
        if (matches.Count == 0) return [];
        var question = $"{lesson.Topic}. {(lesson.Text.Length <= 700 ? lesson.Text : lesson.Text[..700])}";
        var near = classroom && matches.Count > 1 ? await meaning.NearAsync(question, [.. matches.Select(x => x.Row.Item)], ct) : null;
        var ranked = new List<Recommendation>();
        foreach (var (row, match) in matches)
        {
            var similarity = Math.Clamp(near?.GetValueOrDefault(row.Item.Id) ?? 0, 0, 1);
            var sameCurriculum = row.Curriculum is { Length: > 0 } name &&
                lesson.Curriculum?.Any(value => StudyTopic.Matches(value, name)) == true;
            var score = match + (sameCurriculum ? 0.4 : 0) + (row.Grade is not null && row.Grade == lesson.Grade ? 0.2 : 0)
                + 0.1 * similarity + (row.Language == lesson.Language ? 0.03 : 0);
            ranked.Add(row.Shown with { Score = score });
        }
        return [.. ranked.OrderByDescending(row => row.Score).Take(MaxShown)];
    }

    private async Task<List<Candidate>> VideosAsync(IReadOnlyList<Guid> channelIds, List<SubjectCatalogEntry> subjects, StudiedLesson lesson, bool arabic, CancellationToken ct)
    {
        var subjectIds = subjects.Select(row => row.Id).ToList();
        var grade = lesson.Grade ?? 0;
        var rows = await (from video in reading.PublishedVideos(channelIds).AsNoTracking()
                          join teacher in db.Users.AsNoTracking() on video.OwnerUserId equals teacher.Id
                          where subjectIds.Contains(video.SubjectId) && (grade == 0 || video.GradeLevel == grade)
                          orderby video.GradeLevel == grade descending, video.PublishedAt descending
                          select new { video, teacher.DisplayName }).Take(50).ToListAsync(ct);
        return [.. rows.Select(row =>
        {
            var video = row.video;
            var subject = subjects.First(entry => entry.Id == video.SubjectId);
            var card = new VideoCard(video, arabic ? subject.NameAr ?? subject.NameEn : subject.NameEn, row.DisplayName);
            return new Candidate(Item("Video", video.Id, video.Unit, video.Title, $"{video.Lesson} {video.Description} {string.Join(' ', VideoFormat.ReadTags(video.TagsJson))}"),
                new Recommendation("Video", video.Title, null, $"/videos/{video.Id}", row.DisplayName, AssignmentQuestions.Read(video.QuestionsJson).Count > 0, 0, card, 0),
                video.GradeLevel, video.Language, video.Lesson);
        })];
    }

    private async Task<List<Candidate>> PostsAndPlansAsync(IReadOnlyList<Guid> channelIds, List<SubjectCatalogEntry> subjects, int? level, bool classroom, CancellationToken ct)
    {
        var subjectIds = subjects.Select(row => row.Id).ToList();
        var names = subjects.SelectMany(row => new[] { row.NameAr, row.NameEn }).OfType<string>().ToList();
        // A school that did not link its subject to the catalog is matched by the name of the subject.
        var channels = await db.Set<EducationalChannel>().AsNoTracking().Where(channel => channelIds.Contains(channel.Id) &&
                (channel.StandaloneSubjectId != null && subjectIds.Contains(channel.StandaloneSubjectId.Value) ||
                 db.Set<SchoolSubject>().Any(subject => subject.Id == channel.SubjectId &&
                     (subject.CatalogSubjectId != null && subjectIds.Contains(subject.CatalogSubjectId.Value) || subject.CatalogSubjectId == null && names.Contains(subject.Name)))))
            .Select(channel => channel.Id).ToListAsync(ct);
        if (channels.Count == 0) return [];
        var grades = (await (from target in db.Set<ChannelSection>()
                             join section in db.Set<Section>() on target.SectionId equals section.Id
                             join grade in db.Set<Grade>() on section.GradeId equals grade.Id
                             where channels.Contains(target.ChannelId)
                             select new { target.ChannelId, grade.NumericLevel }).ToListAsync(ct)).ToLookup(row => row.ChannelId, row => (int?)row.NumericLevel);

        // Announcements are news, not learning content. An ordinary post counts only when it brings a file.
        if (level is int targetGrade)
            channels.RemoveAll(id => grades[id].Any() && !grades[id].Contains(targetGrade));
        if (channels.Count == 0) return [];
        // A video-backed post must go through PublishedVideos, even if its video is removed, private or for another grade.
        var lessons = db.Set<ChannelPost>().AsNoTracking();
        if (classroom) lessons = lessons.Where(post => !db.Set<EducationalVideo>().Any(video => video.Id == post.Id));
        var posts = await (from post in lessons
                           join author in db.Users.AsNoTracking() on post.AuthorId equals author.Id
                           where channels.Contains(post.ChannelId) && post.DeletedAt == null && !post.IsHidden && post.Kind != "Announcement"
                           let files = db.Set<ChannelPostFile>().Count(file => file.PostId == post.Id)
                           where post.Kind == "Lesson" || classroom && files > 0
                           orderby post.CreatedAt descending
                           select new { post, author.DisplayName, files }).Take(40).ToListAsync(ct);
        var result = posts.Select(row => new Candidate(Item("Post", row.post.Id, null, row.post.Title, row.post.Body),
            new Recommendation(row.post.Kind == "Lesson" ? "Lesson" : "File", row.post.Title, Extract(row.post.Body),
                $"/channel-workspace/{row.post.ChannelId}{(row.post.Kind == "Lesson" ? "?show=Lesson" : "")}#post-{row.post.Id}", row.DisplayName, false, row.files, null, 0),
            grades[row.post.ChannelId].Contains(level) ? level : null, LanguageOf(row.post.Title), null)).ToList();

        // Shared lessons are opened on a page for school channels only.
        var plans = await (from share in db.Set<LessonPlanShare>().AsNoTracking()
                           join plan in db.Set<LessonPlan>().AsNoTracking() on share.LessonPlanId equals plan.Id
                           join teacher in db.Users.AsNoTracking() on plan.TeacherId equals teacher.Id
                           where channels.Contains(share.ChannelId) && share.RevokedAt == null && plan.Status == "Ready" && plan.DeletedAt == null &&
                               db.Set<EducationalChannel>().Any(channel => channel.Id == share.ChannelId && channel.Kind == "School")
                           orderby plan.UpdatedAt descending
                           select new { ShareId = share.Id, share.ChannelId, plan.Id, plan.Title, plan.Topic, plan.UnitTitle, plan.GradeLevel, plan.Curriculum, plan.Objectives, HasWorksheet = plan.Worksheet != null && plan.Worksheet != "", teacher.DisplayName })
            .Take(30).ToListAsync(ct);
        result.AddRange(plans.Where(row => level is null || GradeOf(row.GradeLevel) is not int number || number == level).DistinctBy(row => row.Id).Select(row => new Candidate(Item("LessonPlan", row.Id, row.UnitTitle, row.Title, $"{row.Topic}. {row.Objectives}"),
            new Recommendation("Plan", row.Title, Extract(row.Topic ?? ""), $"/lesson-planner/shared/{row.ShareId}", row.DisplayName, row.HasWorksheet, 0, null, 0),
            GradeOf(row.GradeLevel) ?? grades[row.ChannelId].FirstOrDefault(), LanguageOf(row.Title), row.Topic, row.Curriculum)));
        return result;
    }

    private static MeaningItem Item(string kind, Guid id, string? unit, string title, string? about) =>
        new(kind, id, $"{(string.IsNullOrWhiteSpace(unit) ? "" : unit.Trim() + ": ")}{title.Trim()}. {about?.Trim()}");
    private static string LanguageOf(string text) => ArabicText.ContainsArabic(text) ? "ar" : "en";
    private static int? GradeOf(string value) => int.TryParse(string.Concat(ArabicText.Normalize(value).Where(char.IsAsciiDigit)),
        NumberStyles.None, CultureInfo.InvariantCulture, out var grade) ? grade : null;
    private static string? Extract(string text) => text.ReplaceLineEndings(" ").Trim() is not { Length: > 0 } line ? null : line.Length <= 140 ? line : line[..140].TrimEnd() + "…";
}
