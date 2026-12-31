using Orbit.Web.Ai.Structured;
using Orbit.Web.Recruitment;

namespace Orbit.Web.Ai.Recruitment;

/// <summary>A sentence of the model about one documented requirement, with the records that it names.</summary>
public sealed record ExplainedReason(int Requirement, string Text, IReadOnlyList<Evidence> Evidence);

/// <summary>What is left of an answer after the check. Strongest is null when the model preferred nobody.</summary>
public sealed record Explanation(Guid? Strongest, IReadOnlyList<ExplainedReason> Reasons);

/// <summary>
/// The server's check of an explanation. A reason counts only for a requirement that the server itself found documented, with records that prove this requirement,
/// and its sentence may say nothing beyond them.
/// </summary>
public static class ExplanationCheck
{
    /// <param name="last">On the last attempt the correct reasons are kept and the others left out.</param>
    public static (Explanation? Explanation, string Problem) Check(string reply, ExplanationRequest request, bool last)
    {
        if (StructuredAi.Parse<ExplanationAnswer>(reply) is not { Strongest: { } strongest, Reasons: { } reasons }) return (null, "the answer must be one JSON object with strongest and reasons, and nothing else.");
        if (strongest == ExplanationRequest.Nobody) return (new(null, []), "");
        if (!request.Applicants.TryGetValue(strongest, out var chosen)) return (null, "strongest names an application that does not exist.");

        var problems = new List<string>();
        var kept = new List<ExplainedReason>();
        foreach (var reason in reasons.OfType<AnswerReason>())
        {
            var problem = Problem(reason, chosen, request);
            if (problem is null && kept.Any(known => "R" + known.Requirement == reason.Requirement)) problem = "a requirement appears twice.";
            if (problem is null) kept.Add(new(request.Requirements[reason.Requirement!].Finding.Requirement.Number, reason.Text!.Trim(), [.. reason.Evidence!.Distinct().Select(id => chosen.Records[id])]));
            else problems.Add(problem);
        }
        if (problems.Count > 0 && !last) return (null, string.Join(' ', problems.Distinct().Take(4)));
        return kept.Count == 0 ? (null, problems.FirstOrDefault() ?? "the strongest application needs at least one reason.") : (new(chosen.Candidate.Application, kept), "");
    }

    private static string? Problem(AnswerReason reason, ExplanationRequest.Entry chosen, ExplanationRequest request)
    {
        if (reason.Requirement is null || !chosen.Documented.TryGetValue(reason.Requirement, out var proof)) return "a reason names a requirement that is not documented for this application.";
        if (reason.Evidence is not { Count: > 0 } ids || ids.Any(id => id is null || !chosen.Records.ContainsKey(id))) return "a reason names no record of this application.";
        if (!ids.Any(proof.Contains)) return "a reason needs a record that proves its requirement.";
        // The requirement is documented, so its own words may be repeated.
        var asked = request.Requirements[reason.Requirement].Finding.Requirement.Text;
        return ApplicantAnswerCheck.TextProblem(reason.Text, [.. ids.Select(id => ApplicantAnswerCheck.Said(chosen.Records[id], chosen.Sent[id])), asked], request.Language, chosen.Candidate.Name);
    }
}
