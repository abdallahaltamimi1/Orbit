using Orbit.Ai.Security;
using Orbit.Web.Ai.StudentLearning.Laboratory;

namespace Orbit.Web.Ai.StudentLearning;

/// <summary>The laboratory as a part of student learning: the same switch, the same consent and the same credits as the lesson tutor.</summary>
public sealed partial class StudentAiLearningService
{
    public bool LabTutorAvailable(AiPrincipal who) => labTutor.Available(who);

    public Task<(string Status, LabTutorReply? Reply)> LabTutorAsync(AiPrincipal who, Guid sessionId, LabTutorRequest request, CancellationToken ct) => labTutor.AnswerAsync(who, sessionId, request, ct);
}
