using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Models;

namespace Orbit.Web.Controllers;

public sealed partial class EducationalAssignmentsController
{
    private Task<ReleasedResult?> ReleasedEvaluation(Guid channelId, Guid id, Guid actor, DateTime now, CancellationToken ct) =>
        (from submission in ReadableSubmissions(channelId, id, actor, false, now)
         join evaluation in db.Set<AssignmentEvaluation>() on submission.Id equals evaluation.SubmissionId
         join audit in db.Set<AssignmentEvaluationAudit>() on evaluation.Id equals audit.EvaluationId
         where audit.Action == "Published" || audit.Action == "Corrected"
         orderby audit.Revision descending
         select new ReleasedResult(audit.NewScore, audit.NewFeedback, audit.OccurredAt)).FirstOrDefaultAsync(ct);

    private Task<List<EvaluationRevision>> EvaluationHistory(Guid evaluationId, CancellationToken ct) =>
        (from audit in db.Set<AssignmentEvaluationAudit>()
         join account in db.Users on audit.ActorId equals account.Id
         where audit.EvaluationId == evaluationId
         orderby audit.Revision descending
         select new EvaluationRevision(audit, account.DisplayName)).AsNoTracking().ToListAsync(ct);

    private static bool ValidScore(decimal score, decimal minimum, decimal maximum) =>
        score >= minimum && score <= maximum && decimal.Round(score, 2) == score;

    private IActionResult EvaluationConflict() =>
        EvaluationError(409, text["Assignment.Error.EvaluationChanged"].Value);

    private IActionResult EvaluationError(int status, string message)
    {
        Response.StatusCode = status;
        return View("EvaluationError", message);
    }

    public static string EvaluationStatus(string? state, DateTimeOffset? releasedAt, bool corrected) => state switch
    {
        "Draft" when releasedAt.HasValue => "مسودة تصحيح",
        "Draft" => "مسودة",
        "Published" when corrected => "تصحيح منشور",
        "Published" => "منشور",
        _ => "لم يُقيّم"
    };

    public sealed class EvaluationInput
    {
        [ModelBinder(BinderType = typeof(AssignmentDecimalBinder))]
        public decimal? Score { get; set; }
        public string? Feedback { get; set; }
        public string? Operation { get; set; }
        public string? Version { get; set; }
        public bool Confirmed { get; set; }
    }

    public sealed record ReleasedResult(decimal Score, string Feedback, DateTimeOffset ReleasedAt);
    public sealed record EvaluationRevision(AssignmentEvaluationAudit Audit, string Actor);
}

