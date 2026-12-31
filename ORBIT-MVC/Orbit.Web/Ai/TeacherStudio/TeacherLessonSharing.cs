using System.Data;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Security;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Adapters;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Rendering.Pptx;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>A class channel the teacher may share a lesson to: their own active school channel and the class sections it serves.</summary>
public sealed record LessonShareTarget(Guid ChannelId, string Name, string Sections);

/// <summary>What the teacher chose in the share dialog. Approved must be true: the teacher confirms they reviewed the content.</summary>
public sealed record LessonShareRequest(Guid ChannelId, string Version, IReadOnlyList<string> SectionKeys, bool IncludeSlides,
    bool IncludeQuestions, bool Approved);

/// <summary>
/// Shares a reviewed Create Lesson draft with one of the teacher's own classes, as a Lesson post in that class's existing school channel
/// (Facade over the existing channel, publication-entitlement and storage rules; no new sharing system). Students then read it through the
/// channel's own access check, which admits only students placed in the channel's class sections. What is shared is a copy: later edits,
/// archiving or deleting the draft do not change or remove it. Answer keys and explanations are never part of it.
/// </summary>
public sealed class TeacherLessonSharing(OrbitIdentityContext db, TeacherStudioService studio, SchoolChannelAccess channels,
    SubscriptionEntitlements entitlements, PublicationClock clock, NotificationWriter notifications)
{
    /// <summary>The channel file table's own limit (CK_ChannelPostFiles_Size).</summary>
    public const int MaxFileBytes = 5 * 1024 * 1024;
    public const int MaxBody = 10000;
    private const string LessonPublicationMigration = "20261201211321_LessonChannelPublication";

    /// <summary>Same rule as sharing a lesson plan: the teacher's own active school channel, in an active year, that still passes the channel roster checks.</summary>
    private IQueryable<EducationalChannel> Eligible(Guid teacherUserId) => db.Set<EducationalChannel>()
        .Where(row => row.OwnerUserId == teacherUserId && row.Kind == "School" && row.Status == "Active" &&
            row.SchoolId != null && row.AcademicYearId != null &&
            db.Set<AcademicYear>().Any(year => year.Id == row.AcademicYearId && year.SchoolId == row.SchoolId && year.Status == "Active") &&
            channels.TeacherChannels(teacherUserId).Contains(row.Id));

    public async Task<IReadOnlyList<LessonShareTarget>> TargetsAsync(AiPrincipal who, CancellationToken ct)
    {
        if (who.Role != AiRole.Teacher || !Guid.TryParse(who.UserId, out var owner) || !Guid.TryParse(who.SchoolId, out var school)) return [];
        var list = await Eligible(owner).Where(row => row.SchoolId == school)
            .Select(row => new { row.Id, Name = row.NameAr ?? row.NameEn }).ToListAsync(ct);
        var ids = list.Select(x => x.Id).ToList();
        var sections = await (from target in db.Set<ChannelSection>()
                              join section in db.Set<Section>() on target.SectionId equals section.Id
                              join grade in db.Set<Grade>() on section.GradeId equals grade.Id
                              where ids.Contains(target.ChannelId)
                              orderby grade.Name, section.Name
                              select new { target.ChannelId, Label = grade.Name + " · " + section.Name }).ToListAsync(ct);
        return list.OrderBy(x => x.Name)
            .Select(x => new LessonShareTarget(x.Id, x.Name, string.Join("، ", sections.Where(s => s.ChannelId == x.Id).Select(s => s.Label))))
            .ToList();
    }

    public async Task<TeacherStudioResult> ShareAsync(AiPrincipal who, Guid id, LessonShareRequest request, string subjectName, string gradeName,
        CancellationToken ct)
    {
        var page = await studio.GetAsync(who, id, ct);
        if (page is null || page.Draft.Workflow != "Create") return new("NotFound");
        if (page.Draft.ArchivedAt is not null) return new("Archived");
        if (!page.SourcesReadable) return new("SourcesChanged");
        if (Convert.ToHexString(page.Draft.Version) != request.Version) return new("Busy");
        if (!request.Approved) return new("ApprovalRequired");
        // Students get what the documents show: a part the teacher left out is not sent either.
        page = studio.ForDocuments(page);
        var chosen = page.Sections.Where(x => request.SectionKeys.Contains(x.Key)).ToList();
        var assessment = TeacherAssessment.Read(page.Draft.AssessmentJson);
        var arabic = page.Draft.Language == "ar";
        // Students get their own tasks, never the teacher's role or the notes on student levels.
        chosen = Planning.LessonPlanText.ForStudents(chosen, assessment.Plan, arabic).ToList();
        if (chosen.Count == 0) return new("ShareNothing");
        // The teacher's general confirmation is not enough: a doubted line or an unconfirmed key is corrected or accepted on the lesson page first.
        if (Unverified(assessment, chosen, request.IncludeQuestions) is { } unverified) return new(unverified);
        if (WaitingItems(Model.LessonRevision.Of(page), chosen).Count > 0) return new("ShareUnverified");
        var keys = chosen.Select(x => x.Key).ToList();
        // Students get the activity without its expected conclusion.
        chosen = Model.LessonDocument.Of(page, Model.LessonAudience.Students, keys).ForReading(chosen).ToList();
        var body = Body(page, chosen, request.IncludeQuestions ? assessment.ForStudents() : null, arabic);
        if (body.Length > MaxBody) return new("Limit");
        if (await db.Database.SqlQueryRaw<int>(
                "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = {0}) THEN 1 ELSE 0 END AS [Value]",
                LessonPublicationMigration).SingleAsync(ct) != 1) return new("PublishClosed");
        if (!Guid.TryParse(who.SchoolId, out var school)) return new("NotFound");
        byte[]? slides = null;
        if (request.IncludeSlides)
        {
            slides = PptxDeckRenderer.Render(StudentDeckBuilder.Build(page, subjectName, gradeName, forStudents: true, includeQuestions: request.IncludeQuestions, sections: keys));
            if (slides.Length > MaxFileBytes) return new("Limit");
        }
        var owner = page.Draft.TeacherUserId;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await db.Database.SqlQuery<int>($"SELECT 1 AS [Value] FROM dbo.Channels WITH (UPDLOCK,HOLDLOCK) WHERE Id={request.ChannelId}").AnyAsync(ct))
            return new("NotFound");
        // Ownership, roster, year and channel status are read again under the lock: any of them may have changed since the dialog opened.
        var channel = await Eligible(owner).AsNoTracking().SingleOrDefaultAsync(row => row.Id == request.ChannelId && row.SchoolId == school, ct);
        if (channel is null) return new("NotFound");
        var publishedAt = await entitlements.CanPublishLesson(owner, channel, clock.UtcNow, ct);
        if (publishedAt is not { } now) return new("PublishClosed");
        if (slides is not null && !await entitlements.CanUploadFile("School", channel.SchoolId!.Value, slides.Length, now, ct)) return new("StorageFull");
        var title = page.Draft.Topic.Trim();
        var post = new ChannelPost
        {
            Id = Guid.NewGuid(), ChannelId = channel.Id, AuthorId = owner, Kind = "Lesson",
            Title = title[..Math.Min(160, title.Length)], Body = body, CreatedAt = now, UpdatedAt = now
        };
        db.Add(post);
        await entitlements.RecordPublication("School", channel.SchoolId!.Value, owner, SubscriptionResourceKind.Lesson, post.Id, now, ct);
        if (slides is not null)
            db.Add(new ChannelPostFile
            {
                Id = Guid.NewGuid(), PostId = post.Id, DisplayName = FileName(title) + ".pptx",
                // The channel file table allows 64 characters, shorter than the PowerPoint media type; downloads are always sent as an
                // attachment with the file name, so the generic type is what the browser receives anyway.
                ContentType = "application/octet-stream", Size = slides.Length, Content = slides, UploadedAt = now
            });
        await db.SaveChangesAsync(ct);
        await notifications.NewPost(channel, post, ct);
        await transaction.CommitAsync(ct);
        return new("SharedOk", channel.Id);
    }

    /// <summary>
    /// Why these parts may not be sent to students, or null. Questions that wait for the teacher are left out of the set; only when none is left is the
    /// request refused. An unconfirmed question that stands in the text of a chosen section refuses it too.
    /// </summary>
    public static string? Unverified(TeacherAssessment assessment, IReadOnlyList<TeacherStudioSection> chosen, bool includeQuestions)
    {
        var texts = chosen.Select(x => x.Body).ToList();
        if (assessment.Verification?.Open(texts).Count > 0) return "ShareUnverified";
        if (assessment.Questions.Any(q => !TeacherAssessment.MayReachStudents(q) && texts.Any(x => LessonVerification.Holds(x, q.Prompt)))) return "ShareQuestionsUnverified";
        return includeQuestions && assessment.Questions.Count > 0 && !assessment.Questions.Any(TeacherAssessment.MayReachStudents) ? "ShareQuestionsUnverified" : null;
    }

    /// <summary>The items of the chosen sections whose doubt is still open. The second lock, on the lesson's own items, next to the comparison of texts above.</summary>
    public static IReadOnlyList<string> WaitingItems(Model.EducationalLesson lesson, IReadOnlyList<TeacherStudioSection> chosen)
    {
        var keys = chosen.Select(x => x.Key).ToHashSet();
        var items = lesson.Outline.Where(x => keys.Contains(x.Key)).SelectMany(x => x.Items).Where(x => x.Length > 0).Select(x => lesson.Find(x)!);
        return items.Where(x => x.Check.Status == Model.ItemStatus.NeedsReview).Select(x => x.Id).ToList();
    }

    /// <summary>
    /// The lesson text students read: the chosen sections in the draft's order, the source list the [S#] markers point to, and optionally
    /// the practice questions without their answers.
    /// </summary>
    public static string Body(TeacherStudioPage page, IReadOnlyList<TeacherStudioSection> chosen, TeacherAssessment? questions, bool arabic)
    {
        var text = new StringBuilder();
        foreach (var section in chosen)
            text.AppendLine(section.Heading.Trim()).AppendLine(section.Body.Trim()).AppendLine();
        if (questions is { Questions.Count: > 0 })
            text.AppendLine(arabic ? "أسئلة للتدريب" : "Practice questions")
                .AppendLine(new TeacherAssessment { Questions = questions.Questions }.StudentWorksheet(arabic, includeActivities: false)).AppendLine();
        if (General.GeneralLesson.Is(page.Draft)) text.AppendLine(General.GeneralLesson.Label(arabic));
        if (page.Sources.Count > 0)
        {
            text.AppendLine(arabic ? "المصادر" : "Sources");
            for (var i = 0; i < page.Sources.Count; i++)
                text.Append("[S").Append(i + 1).Append("] ").Append(page.Sources[i].Title).Append(", ")
                    .Append(arabic ? "ص " : "pp. ").Append(page.Sources[i].PageStart).Append('–').AppendLine(page.Sources[i].PageEnd.ToString());
        }
        return text.ToString().Trim();
    }

    private static string FileName(string topic)
    {
        var clean = new string(topic.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_').Take(120).ToArray()).Trim();
        return clean.Length == 0 ? "lesson" : clean;
    }
}
