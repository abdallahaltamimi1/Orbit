using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Rag;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Data;
using Orbit.Web.Documents;

namespace Orbit.Web.Ai.Classroom;

/// <summary>
/// The optional AI reading of a teacher's own CV. The checks are those of the other teacher suggestions: the AI feature, the account, the plan and the
/// personal details. The request runs directly and keeps nothing: neither the text nor the answer is stored, and only the use is counted.
/// </summary>
public sealed class CvAssistant(TeacherStudioAccess access, ClassroomWriter writer, IAiUsageConfirmation confirmation, OrbitIdentityContext db)
{
    public const string NotAvailable = "NotAvailable", Empty = "Empty";

    public async Task<(string Status, CvDetails? Found)> ReadAsync(ClaimsPrincipal user, string? text, IReadOnlyList<CvSubject> subjects, CancellationToken ct)
    {
        if (await access.EnterAsync(user, ct) is not { } who || !Guid.TryParse(who.UserId, out var id)) return (NotAvailable, null);
        var name = await db.Users.AsNoTracking().Where(row => row.Id == id).Select(row => row.DisplayName).SingleOrDefaultAsync(ct);
        // The page showed a cleaned text, but the server never trusts what comes back.
        var clean = CvParser.WithoutPersonalDetails(text ?? "", name);
        if (clean.Count(char.IsLetter) < 40) return (Empty, null);
        var (status, found) = await writer.CvAsync(who, clean, subjects, ct);
        if (found is not null) await confirmation.ConfirmSuccessfulUseAsync(who, EducationalTask.AnswerQuestion, CancellationToken.None);
        return (status, found);
    }
}
