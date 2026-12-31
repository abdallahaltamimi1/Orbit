using System.Globalization;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.StudentLearning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

/// <summary>
/// "From your teachers" beside a student's own lesson. The lesson page asks for it after it has loaded, because the comparison can take a few seconds.
/// An empty answer means that nothing fits, and the page then shows nothing.
/// </summary>
[Authorize(Roles = "Student")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class LearningRecommendationsController(OrbitIdentityContext db, LearningRecommendations recommendations,
    AiFeatureService features, IAiPrincipalResolver principals, StudentAiLearningService learning) : Controller
{
    [HttpGet("/student/ai-learning/{id:guid}/recommendations")]
    [EnableRateLimiting(Infrastructure.WorkRateLimits.Recommendations)]
    public async Task<IActionResult> Index(Guid id, CancellationToken ct)
    {
        if (!await features.IsEnabledAsync(AiFeature.StudentLearning, ct)) return NotFound();
        var who = await principals.ResolveAsync(User, ct);
        if (who.Role != AiRole.Student || !Guid.TryParse(who.UserId, out var student) ||
            !await db.Users.AnyAsync(user => user.Id == student && user.AccountStatus == "Active" && !user.MustChangePassword, ct)) return NotFound();
        var page = await learning.GetAsync(who, id, ct);
        if (page is not { ContentAvailable: true }) return NotFound();
        var session = page.Session;
        // Never embed a student's answers, their chat, or the keys to a quiz.
        var text = page.State.Explanation ?? page.State.Tutor?.Steps.FirstOrDefault(step => step.Kind == "Explain")?.Text;
        if (string.IsNullOrWhiteSpace(text) && page.State.Lesson is null) return NoContent();
        var grade = int.TryParse(session.GradeCode, NumberStyles.None, CultureInfo.InvariantCulture, out var level) ? level : (int?)null;
        var curriculum = await (from edition in db.Set<AiCurriculumNode>()
                                join parent in db.Set<AiCurriculumNode>() on edition.ParentId equals parent.Id
                                from node in db.Set<AiCurriculumNode>()
                                where edition.Id == session.CurriculumEditionId && parent.Kind == "Curriculum" && node.Id == session.CurriculumNodeId
                                select new { parent.Code, parent.NameAr, parent.NameEn, node.Kind, LessonAr = node.NameAr, LessonEn = node.NameEn }).SingleOrDefaultAsync(ct);
        // The resolver can fall back to a subject or a loosely related node. Only translate a confirmed lesson.
        string[] titles = curriculum is { Kind: "Lesson" } &&
            (StudyTopic.TitleMatch(session.Topic, curriculum.LessonAr) == 2 || StudyTopic.TitleMatch(session.Topic, curriculum.LessonEn) == 2)
            ? [curriculum.LessonAr, curriculum.LessonEn] : [];
        var lesson = new StudiedLesson(session.SubjectCode, grade, session.Topic, session.Language, text ?? "",
            curriculum is null ? [] : [curriculum.Code, curriculum.NameAr, curriculum.NameEn], titles);
        var found = await recommendations.ForAsync(student, User, lesson, ct);
        var experiment = StudyTopic.Experiment(session.SubjectCode, session.Topic);
        if (experiment is null && found.Count == 0) return NoContent();
        ViewData["Experiment"] = experiment;
        return PartialView("~/Views/StudentAiLearning/_Recommendations.cshtml", found);
    }
}
