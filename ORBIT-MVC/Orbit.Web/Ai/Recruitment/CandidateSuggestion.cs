using Orbit.Web.Recruitment;

namespace Orbit.Web.Ai.Recruitment;

/// <summary>What supports one requirement after both readings. "ByMeaning" is a record in other words, found by AI and shown with its record.</summary>
public enum Support { Documented, ByMeaning, Partly, NotDocumented, ToVerify }

/// <summary>Why no applicant is suggested. Every reason is about the information, never about the applicants.</summary>
public enum NoSuggestion { None, AiOff, AiIncomplete, NotEnough, Equal, FullestNotRead, NotConfirmed }

public sealed record SupportedRequirement(Finding Finding, Support Support, ReadMatch? Read)
{
    public bool IsDocumented => Support is Support.Documented or Support.ByMeaning;
    /// <summary>The subject, the years and a degree are the conditions of the job. Without them the evidence is not sufficient.</summary>
    public bool IsCondition => Finding.Requirement.Kind is RequirementKind.Subject or RequirementKind.Experience || Finding.Reason.StartsWith("Degree", StringComparison.Ordinal);
    /// <summary>ORBIT knows nothing about grades, and a personal attribute must not play a part.</summary>
    public bool Counts => Finding.Requirement.Kind != RequirementKind.Grades && !ApplicantPrivacy.IsPersonal(Finding.Requirement.Text);
    public bool IsConflict => Finding.Reason is "SubjectDiffers" or "YearsDiffer";
}

/// <summary>One open application with everything that the comparison knows about it.</summary>
public sealed class Candidate(Guid application, string name, string status, ApplicantRecord record, IReadOnlyList<Finding> findings, ReadResult read)
{
    public Guid Application => application;
    public string Name => name;
    public string Status => status;
    public ApplicantRecord Record => record;
    public ReadResult Read => read;
    public IReadOnlyList<SupportedRequirement> Requirements { get; } = [.. findings.Select(finding => Combine(finding, read.Reading))];

    public int Documented => Requirements.Count(row => row.Counts && row.IsDocumented);

    /// <summary>Every condition is documented, nothing about a condition is in conflict, and at least half of all requirements (two or more) are documented.</summary>
    public bool HasEnough => Requirements.Where(row => row.Counts && row.IsCondition).All(row => row.IsDocumented) && Documented >= 2 && Documented * 2 >= Requirements.Count(row => row.Counts);

    /// <summary>AI can only add support to a requirement that the fixed rules left open. It never takes a result away and never turns one into "missing".</summary>
    private static SupportedRequirement Combine(Finding finding, ApplicantReading? reading)
    {
        var read = reading?.Matches.FirstOrDefault(row => row.Requirement == finding.Requirement.Number);
        var rules = finding.Status switch { FindingStatus.Met => Support.Documented, FindingStatus.Partial => Support.Partly, FindingStatus.Manual => Support.ToVerify, _ => Support.NotDocumented };
        if (read is null || rules == Support.Documented) return new(finding, rules, null);
        return new(finding, read.Match switch { MatchKind.Equivalent => Support.ByMeaning, MatchKind.Partly => Support.Partly, _ => rules == Support.Partly ? rules : Support.ToVerify }, read);
    }
}

public sealed record SuggestionResult(Candidate? Suggested, NoSuggestion Reason);

/// <summary>
/// Chooses at most one applicant, with a rule that can be read here and not by a model: the applicant has sufficient evidence, was read by AI, and documents more of
/// the job's requirements than every other applicant with sufficient evidence. A tie or a gap in the reading gives no suggestion. Nothing is written anywhere.
/// </summary>
public static class CandidateSuggestion
{
    public static SuggestionResult Of(IReadOnlyList<Candidate> all)
    {
        if (all.All(one => one.Read.State is ReadState.Off or ReadState.NoConsent)) return new(null, NoSuggestion.AiOff);
        // If a model could read only some of the applicants, the others would lose for a reason that is not theirs.
        if (all.Any(one => one.Read.State is ReadState.Off or ReadState.Unavailable or ReadState.TimedOut or ReadState.Refused or ReadState.Limit)) return new(null, NoSuggestion.AiIncomplete);

        var enough = all.Where(one => one.HasEnough).OrderByDescending(one => one.Documented).ToList();
        if (enough.Count == 0) return new(null, NoSuggestion.NotEnough);
        if (enough.Count > 1 && enough[0].Documented == enough[1].Documented) return new(null, NoSuggestion.Equal);
        // An application that AI may not read can be the fullest one. It is then no fair basis for suggesting another, and no suggestion itself.
        return enough[0].Read.State == ReadState.Read ? new(enough[0], NoSuggestion.None) : new(null, NoSuggestion.FullestNotRead);
    }

    /// <summary>
    /// The model explains the suggestion, and it can only weaken it: when it prefers nobody or somebody else, the case is not clear and nobody is suggested. It can
    /// never put another applicant in the place. When it did not answer, the suggestion of the rule stays with the reasons of the rule.
    /// </summary>
    public static SuggestionResult Confirm(SuggestionResult result, ExplainResult explained) =>
        result.Suggested is null || explained.Explanation is not { } explanation || explanation.Strongest == result.Suggested.Application ? result : new(null, NoSuggestion.NotConfirmed);
}
