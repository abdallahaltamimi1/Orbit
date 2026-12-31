using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Ai.Jobs;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Classroom;

/// <summary>
/// What the three classroom jobs have in common: a teacher owns them, and the result is one <see cref="ContentSuggestion"/> that only this teacher can read.
/// The job layer brings the queue, the retry, the limits and the exactly-once rule. A suggestion is deleted together with its expired job.
/// </summary>
public abstract class ClassroomJobHandler(TeacherStudioAccess access, OrbitIdentityContext db) : IAiJobHandler, IAiJobResultCleanup
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };
    protected OrbitIdentityContext Db => db;

    public abstract string Kind { get; }
    public string OwnerRole => "Teacher";
    public string ResultUrl(AiJob job) => $"/classroom/suggestions/{job.ResultId}";
    public async Task<AiPrincipal?> EnterAsync(ClaimsPrincipal owner, CancellationToken ct) =>
        await ClassroomAvailability.IsReadyAsync(db, ct) ? await access.EnterAsync(owner, ct) : null;
    public abstract Task<AiJobPlan> PlanAsync(AiPrincipal who, JsonElement input, CancellationToken ct);
    public abstract Task<AiJobRunResult> RunAsync(AiPrincipal who, AiJob job, IAiJobProgress progress, CancellationToken ct);
    public Task<bool> ResultExistsAsync(AiJob job, CancellationToken ct) =>
        db.Set<ContentSuggestion>().AsNoTracking().AnyAsync(row => row.Id == job.ResultId && row.OwnerUserId == job.OwnerUserId, ct);
    public Task DeleteResultAsync(AiJob job, CancellationToken ct) =>
        db.Set<ContentSuggestion>().Where(row => row.Id == job.ResultId && row.OwnerUserId == job.OwnerUserId).ExecuteDeleteAsync(ct);

    protected static T? Read<T>(JsonElement input) where T : class
    {
        try { return input.Deserialize<T>(Json); }
        catch (JsonException) { return null; }
    }
    protected static T Read<T>(AiJob job) => JsonSerializer.Deserialize<T>(job.InputJson, Json)!;
    protected static AiJobPlan Plan(object input) => new(null, JsonSerializer.Serialize(input, Json), Guid.NewGuid());
    protected static string? Text(string? text, int length) => string.IsNullOrWhiteSpace(text) ? null : text.Trim() is var clean && clean.Length > length ? clean[..length] : clean;

    protected async Task<AiJobRunResult> SaveAsync(AiJob job, object result, CancellationToken ct)
    {
        db.Add(new ContentSuggestion { Id = job.ResultId, OwnerUserId = job.OwnerUserId, Kind = Kind, ResultJson = JsonSerializer.Serialize(result, Json), CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(ct);
        return new AiJobRunResult(true, "Ok");
    }
}

/// <summary>Suggests a title, a description, the subject and topic words from what the teacher typed about a video. The film itself is never sent anywhere.</summary>
public sealed class VideoDetailsJobHandler(TeacherStudioAccess access, OrbitIdentityContext db, ClassroomWriter writer, IAiUsageConfirmation confirmation) : ClassroomJobHandler(access, db)
{
    public const string KindName = "VideoDetails";
    public override string Kind => KindName;
    private sealed record Input(string? Title, string? Description, string? Unit, string? Lesson, string? Language);

    public override Task<AiJobPlan> PlanAsync(AiPrincipal who, JsonElement input, CancellationToken ct)
    {
        var form = Read<Input>(input);
        return Task.FromResult(form is null || Text(form.Title, 160) is not { Length: >= 3 } title || form.Language is not ("ar" or "en") ? AiJobPlan.Refused("Invalid")
            : Plan(new Input(title, Text(form.Description, 1000), Text(form.Unit, 160), Text(form.Lesson, 160), form.Language)));
    }

    public override async Task<AiJobRunResult> RunAsync(AiPrincipal who, AiJob job, IAiJobProgress progress, CancellationToken ct)
    {
        var form = Read<Input>(job);
        var subjects = await Db.Set<SubjectCatalogEntry>().AsNoTracking().Where(row => row.IsActive).Select(row => new { row.Id, row.NameEn }).ToListAsync(ct);
        await progress.ReportAsync(10, "Generating", ct);
        var (status, details) = await writer.VideoAsync(who, new VideoDetailsRequest(form.Title!, form.Description, form.Unit, form.Lesson, form.Language!, [.. subjects.Select(row => row.NameEn).Distinct()]), ct);
        if (details is null) return new AiJobRunResult(false, status);
        var saved = await SaveAsync(job, new { details.Title, details.Description, details.Tags, SubjectId = subjects.FirstOrDefault(row => row.NameEn == details.Subject)?.Id }, ct);
        await confirmation.ConfirmSuccessfulUseAsync(who, EducationalTask.AnswerQuestion, CancellationToken.None);
        return saved;
    }
}

/// <summary>
/// Drafts an assignment from the title and objectives of a lesson, its subject and its grade. The draft only opens in the teacher's dialog. Publishing stays
/// a separate decision of the teacher, and the answer key goes to nobody else.
/// </summary>
public sealed class AssignmentDraftJobHandler(TeacherStudioAccess access, OrbitIdentityContext db, SchoolChannelAccess channels, ClassroomWriter writer, IAiUsageConfirmation confirmation) : ClassroomJobHandler(access, db)
{
    public const string KindName = "AssignmentDraft";
    public const int MaxEach = 10, MaxAll = 15;
    public override string Kind => KindName;
    private sealed record Input(Guid ChannelId, string? Topic, string? Unit, string? Objectives, string? Wish, string? Language, int Choice, int TrueFalse, int Written, bool Activity);

    public override async Task<AiJobPlan> PlanAsync(AiPrincipal who, JsonElement input, CancellationToken ct)
    {
        var form = Read<Input>(input);
        if (form is null || Text(form.Topic, 160) is not { Length: >= 3 } topic || form.Language is not ("ar" or "en") ||
            new[] { form.Choice, form.TrueFalse, form.Written }.Any(count => count is < 0 or > MaxEach) || form.Choice + form.TrueFalse + form.Written is var all && (all > MaxAll || all == 0 && !form.Activity))
            return AiJobPlan.Refused("Invalid");
        return !Guid.TryParse(who.UserId, out var teacher) || !await channels.TeacherChannels(teacher).ContainsAsync(form.ChannelId, ct) ? AiJobPlan.Refused("NotFound")
            : Plan(form with { Topic = topic, Unit = Text(form.Unit, 200), Objectives = Text(form.Objectives, 2000), Wish = Text(form.Wish, 500) });
    }

    public override async Task<AiJobRunResult> RunAsync(AiPrincipal who, AiJob job, IAiJobProgress progress, CancellationToken ct)
    {
        var form = Read<Input>(job);
        // Asked again: the teacher may have lost the channel while the job was waiting.
        if (!await channels.TeacherChannels(job.OwnerUserId).ContainsAsync(form.ChannelId, ct)) return new AiJobRunResult(false, "NotFound");
        var channel = await Db.Set<EducationalChannel>().AsNoTracking().SingleAsync(row => row.Id == form.ChannelId, ct);
        var subject = await Db.Set<SchoolSubject>().AsNoTracking().Where(row => row.Id == channel.SubjectId).Select(row => row.Name).SingleOrDefaultAsync(ct);
        var (_, grade) = await CurriculumPlaces.OfChannelAsync(Db, channel, ct);
        await progress.ReportAsync(10, "Generating", ct);
        var (status, draft) = await writer.AssignmentAsync(who, new AssignmentDraftRequest(form.Topic!, grade?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "school", subject ?? "",
            form.Unit, form.Objectives, form.Wish, form.Language!, form.Choice, form.TrueFalse, form.Written, form.Activity), ct);
        if (draft is null) return new AiJobRunResult(false, status);
        var saved = await SaveAsync(job, draft, ct);
        await confirmation.ConfirmSuccessfulUseAsync(who, EducationalTask.PracticeQuestions, CancellationToken.None);
        return saved;
    }
}

/// <summary>
/// Compares the written answers of one submission with the teacher's model answers. The embedding model on ORBIT's own computer does it, so the work of a
/// student is never sent to an outside service. The result is a hint for reading (see <see cref="AnswerHints"/>): the teacher gives the mark. Choice questions
/// need no model, the page compares them with the key.
/// </summary>
public sealed class AnswerReviewJobHandler(TeacherStudioAccess access, OrbitIdentityContext db, SchoolChannelAccess channels, IContentMeaning meaning) : ClassroomJobHandler(access, db)
{
    public const string KindName = "AnswerReview";
    public override string Kind => KindName;
    private sealed record Input(Guid SubmissionId);

    private Task<bool> MayReadAsync(Guid teacher, Guid submissionId, CancellationToken ct)
    {
        var mine = channels.TeacherChannels(teacher);
        return Db.Set<AssignmentSubmission>().AnyAsync(row => row.Id == submissionId &&
            Db.Set<EducationalAssignment>().Any(assignment => assignment.Id == row.AssignmentId && assignment.Status != "Draft" && mine.Contains(assignment.ChannelId)), ct);
    }

    public override async Task<AiJobPlan> PlanAsync(AiPrincipal who, JsonElement input, CancellationToken ct)
    {
        var form = Read<Input>(input);
        if (form is null) return AiJobPlan.Refused("Invalid");
        return Guid.TryParse(who.UserId, out var teacher) && await MayReadAsync(teacher, form.SubmissionId, ct) ? Plan(form) : AiJobPlan.Refused("NotFound");
    }

    public override async Task<AiJobRunResult> RunAsync(AiPrincipal who, AiJob job, IAiJobProgress progress, CancellationToken ct)
    {
        var form = Read<Input>(job);
        if (!await MayReadAsync(job.OwnerUserId, form.SubmissionId, ct)) return new AiJobRunResult(false, "NotFound");
        var submission = await Db.Set<AssignmentSubmission>().AsNoTracking().SingleAsync(row => row.Id == form.SubmissionId, ct);
        var questions = AssignmentQuestions.Read(await Db.Set<AssignmentSetting>().Where(row => row.AssignmentId == submission.AssignmentId).Select(row => row.QuestionsJson).SingleOrDefaultAsync(ct));
        var answers = AssignmentQuestions.ReadAnswers(await Db.Set<SubmissionAnswerSet>().Where(row => row.SubmissionId == submission.Id).Select(row => row.AnswersJson).SingleOrDefaultAsync(ct));
        var written = AssignmentQuestions.Mark(questions, answers).Where(row => row.Correct is null && row.Answer.Length > 0).ToList();
        if (written.Count == 0) return new AiJobRunResult(false, "Invalid");
        await progress.ReportAsync(10, "Generating", ct);
        var near = await meaning.CompareAsync([.. written.Select(row => (row.Question.Answer, row.Answer))], ct);
        if (near is null) return new AiJobRunResult(false, nameof(AnswerStatus.ProviderUnavailable));
        return await SaveAsync(job, new { Answers = written.Select((row, i) => new AnswerHint(row.Question.Id, AnswerHints.LevelOf(near[i]))) }, ct);
    }
}
