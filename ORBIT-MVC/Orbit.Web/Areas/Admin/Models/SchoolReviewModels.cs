using Orbit.Web.Data;

namespace Orbit.Web.Areas.Admin.Models.SchoolReview;

/// <summary>State: Ready (waiting for the admin), InformationRequested (waiting for the applicant) or Incomplete (older request without details).</summary>
public sealed record PendingSchool(Guid Id, string Name, string Location, string Type, string Applicant, DateTime SubmittedAt, string State);

public sealed record InformationRequestRow(string Message, DateTime RequestedAt, DateTime? AnsweredAt);

public sealed record PossibleDuplicate(Guid Id, string Name, string Location, string Status);

public sealed record SchoolReviewPage(SchoolRegistrationReview Review, Orbit.Web.Data.School School, SchoolApplication? Application, string AccountEmail,
    string? DecidedBy, IReadOnlyList<SchoolApplicationService.DocumentRow> Documents, IReadOnlyList<InformationRequestRow> Requests,
    IReadOnlyList<PossibleDuplicate> PossibleDuplicates)
{
    public bool Pending => Review.Status == "Pending";
    public bool WaitingForApplicant => Pending && Requests.Any(x => x.AnsweredAt is null);
    /// <summary>The admin can record checks: details are present and nothing is outstanding.</summary>
    public bool CanVerify => Pending && Application is not null && !WaitingForApplicant;
    public bool HasLetter => Documents.Any(x => x.Kind == SchoolApplicationDocument.Authorization);
    public bool Verified => Application is { LegitimacyVerifiedById: not null, InformationVerifiedById: not null, AuthorizationVerifiedById: not null };
}
