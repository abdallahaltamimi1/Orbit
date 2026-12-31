using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Models;

namespace Orbit.Web.Controllers;

/// <summary>What the pages of assignments say beside an assignment: the numbers of the teacher, and the own work of a student.</summary>
public sealed partial class EducationalAssignmentsController
{
    private async Task<Dictionary<Guid, AssignmentFacts>> TeacherFacts(Guid channelId, IReadOnlyList<EducationalAssignment> items, bool ready, DateTime now, CancellationToken ct)
    {
        var ids = items.Select(row => row.Id).ToList();
        var settings = ready ? await db.Set<AssignmentSetting>().AsNoTracking().Where(row => ids.Contains(row.AssignmentId)).ToDictionaryAsync(row => row.AssignmentId, ct) : [];
        var work = (await db.Set<AssignmentSubmission>().Where(row => ids.Contains(row.AssignmentId))
            .Select(row => new { row.AssignmentId, Reviewed = db.Set<AssignmentEvaluation>().Any(evaluation => evaluation.SubmissionId == row.Id && evaluation.State == "Published") }).ToListAsync(ct))
            .ToLookup(row => row.AssignmentId, row => row.Reviewed);
        var targets = (await db.Set<AssignmentSection>().Where(row => ids.Contains(row.AssignmentId)).Select(row => new { row.AssignmentId, row.SectionId }).ToListAsync(ct)).ToLookup(row => row.AssignmentId, row => row.SectionId);
        // The same rule that decides which students see an assignment.
        var students = await access.StudentChannelSections(null, now, channelId).ToListAsync(ct);
        return items.ToDictionary(row => row.Id, row => new AssignmentFacts(work[row.Id].Count(), work[row.Id].Count(reviewed => !reviewed),
            students.Where(student => targets[row.Id].Contains(student.SectionId)).Select(student => student.UserId).Distinct().Count(),
            settings.GetValueOrDefault(row.Id), AssignmentQuestions.Read(settings.GetValueOrDefault(row.Id)?.QuestionsJson).Count));
    }

    private async Task<Dictionary<Guid, AssignmentFacts>> StudentFacts(IReadOnlyList<EducationalAssignment> items, Guid actor, bool ready, CancellationToken ct)
    {
        var ids = items.Select(row => row.Id).ToList();
        // The questions are only counted here, and the setting itself stays out of the page: it holds the key.
        var settings = ready ? await db.Set<AssignmentSetting>().AsNoTracking().Where(row => ids.Contains(row.AssignmentId)).ToDictionaryAsync(row => row.AssignmentId, ct) : [];
        var own = await db.Set<AssignmentSubmission>().AsNoTracking().Where(row => ids.Contains(row.AssignmentId) && Students(actor).Contains(row.StudentId)).ToDictionaryAsync(row => row.AssignmentId, ct);
        var ownIds = own.Values.Select(row => row.Id).ToList();
        var scores = (await (from evaluation in db.Set<AssignmentEvaluation>()
                             join audit in db.Set<AssignmentEvaluationAudit>() on evaluation.Id equals audit.EvaluationId
                             where ownIds.Contains(evaluation.SubmissionId) && (audit.Action == "Published" || audit.Action == "Corrected")
                             select new { evaluation.SubmissionId, audit.Revision, audit.NewScore }).ToListAsync(ct))
            .GroupBy(row => row.SubmissionId).ToDictionary(group => group.Key, group => group.MaxBy(row => row.Revision)!.NewScore);
        return items.ToDictionary(row => row.Id, row => new AssignmentFacts(Submission: own.GetValueOrDefault(row.Id),
            Score: own.GetValueOrDefault(row.Id) is { } submission && scores.TryGetValue(submission.Id, out var score) ? score : null,
            Setting: settings.GetValueOrDefault(row.Id) is { } setting ? new AssignmentSetting { AssignmentId = row.Id, TopicId = setting.TopicId } : null,
            Questions: AssignmentQuestions.Read(settings.GetValueOrDefault(row.Id)?.QuestionsJson).Count));
    }

    private async Task<AssignmentSetting?> SettingOf(Guid id, CancellationToken ct) =>
        await ClassroomAvailability.IsReadyAsync(db, ct) ? await db.Set<AssignmentSetting>().AsNoTracking().SingleOrDefaultAsync(row => row.AssignmentId == id, ct) : null;

    /// <summary>The video and the lesson an assignment belongs to, when students can still open them.</summary>
    private async Task<(AssignmentLink? Video, AssignmentLink? Lesson)> LinksOf(AssignmentSetting? setting, CancellationToken ct) => setting is null ? (null, null) :
        (await db.Set<EducationalVideo>().Where(video => video.Id == setting.VideoId && video.Status == "Published").Select(video => new AssignmentLink(video.Id, video.Title)).SingleOrDefaultAsync(ct),
         await db.Set<ChannelPost>().Where(post => post.Id == setting.LessonPostId && post.DeletedAt == null && !post.IsHidden).Select(post => new AssignmentLink(post.Id, post.Title)).SingleOrDefaultAsync(ct));

    /// <summary>Null for an assignment made before the classroom: it is answered with a text and files, as it always was.</summary>
    private async Task<AssignmentWork?> WorkOf(EducationalAssignment assignment, AssignmentSubmission? submission, bool hasFiles, CancellationToken ct)
    {
        if (await SettingOf(assignment.Id, ct) is not { } setting) return null;
        var questions = AssignmentQuestions.Read(setting.QuestionsJson);
        var answers = submission is null ? [] : AssignmentQuestions.ReadAnswers(await db.Set<SubmissionAnswerSet>().Where(row => row.SubmissionId == submission.Id).Select(row => row.AnswersJson).SingleOrDefaultAsync(ct));
        var (video, lesson) = await LinksOf(setting, ct);
        return new AssignmentWork(AssignmentQuestions.ForStudents(questions), answers, setting.AcceptsText, setting.AcceptsFiles,
            submission is null ? null : AssignmentQuestions.OwnText(submission.Text, questions, answers, hasFiles), video, lesson);
    }
}
