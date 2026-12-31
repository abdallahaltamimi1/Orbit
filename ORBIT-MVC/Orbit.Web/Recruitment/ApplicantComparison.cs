using Orbit.Web.Documents;

namespace Orbit.Web.Recruitment;

/// <summary>
/// "Not documented" says that nothing was found in the shared information. It never says that the applicant lacks something. When a recorded value differs
/// from the requirement, or when fixed rules cannot judge the text, a person must look: that is "Manual".
/// </summary>
public enum FindingStatus { Met, Partial, NotDocumented, Manual }

/// <summary>The result for one requirement. Reason is a text of ApplicantAnalysisResource, and Evidence is what the reader can check it with.</summary>
public sealed record Finding(JobRequirement Requirement, FindingStatus Status, string Reason, IReadOnlyList<Evidence> Evidence);

/// <summary>
/// Compares the documented information of ONE applicant with the requirements of the job, with fixed rules and without any AI. There is no score, no total and no
/// order between applicants, and the result changes nothing in the application. In doubt a rule chooses the weaker statement.
/// </summary>
public sealed class ApplicantComparison(ApplicantRecord record, Guid subjectId)
{
    /// <summary>A skill with more words than this is a sentence. Not finding a sentence word by word would say nothing.</summary>
    private const int MostSkillWords = 4;
    private static readonly EvidenceKind[] TextKinds = [EvidenceKind.Skill, EvidenceKind.Certificate, EvidenceKind.Position, EvidenceKind.Degree];
    private readonly RequirementWords words = new(record.Subjects);

    public List<Finding> Compare(IEnumerable<JobRequirement> requirements) => [.. requirements.Select(Compare)];

    private Finding Compare(JobRequirement asked) => asked.Kind switch
    {
        RequirementKind.Subject => CompareSubject(asked),
        RequirementKind.Experience => CompareYears(asked),
        RequirementKind.Grades => new Finding(asked, FindingStatus.Manual, "Grades", Of(EvidenceKind.Position)),   // ORBIT has no field for the grades that a teacher taught
        _ => CvParser.DegreesIn(asked.Text).Count > 0 ? CompareDegree(asked) : CompareText(asked)
    };

    private List<Evidence> Of(params EvidenceKind[] kinds) => [.. record.Evidence.Where(item => kinds.Contains(item.Kind))];

    private Finding CompareSubject(JobRequirement asked)
    {
        var sign = RequirementWords.SubjectSign(subjectId);
        var stated = Of(EvidenceKind.Subject);
        var same = stated.Where(item => item.SubjectId == subjectId).ToList();
        var degrees = Of(EvidenceKind.Degree).Where(item => !CvParser.IsUnfinished(item.Text) && words.Shown(item.Text).Contains(sign)).ToList();
        var positions = Of(EvidenceKind.Position).Where(item => words.Shown(item.Text).Contains(sign)).ToList();

        // The sources name two subjects. A person decides which one is right; a fitting degree does not settle it.
        if (stated.Count > same.Count && same.Count + degrees.Count > 0) return new(asked, FindingStatus.Manual, "SubjectDiffers", [.. stated, .. degrees, .. positions]);
        if (same.Count + degrees.Count > 0) return new(asked, FindingStatus.Met, "SubjectFound", [.. same, .. degrees, .. positions]);
        if (positions.Count > 0) return new(asked, FindingStatus.Partial, "SubjectInPositions", [.. positions, .. stated]);
        if (stated.Count > 0) return new(asked, FindingStatus.Manual, "SubjectOther", stated);
        return new(asked, FindingStatus.NotDocumented, "SubjectNone", []);
    }

    /// <summary>Only numbers that the applicant stated. ORBIT does not add up the periods of jobs, because a year in a CV is not always a full year.</summary>
    private Finding CompareYears(JobRequirement asked)
    {
        var stated = Of(EvidenceKind.Years);
        var positions = Of(EvidenceKind.Position);
        if (stated.Count == 0)
            return positions.Count > 0 ? new(asked, FindingStatus.Partial, "YearsInPositions", positions) : new(asked, FindingStatus.NotDocumented, "YearsNone", []);
        List<Evidence> shown = [.. stated, .. positions];
        if (stated.All(item => item.Years >= asked.Years)) return new(asked, FindingStatus.Met, "YearsReached", shown);
        return new(asked, FindingStatus.Manual, stated.Any(item => item.Years >= asked.Years) ? "YearsDiffer" : "YearsFewer", shown);
    }

    private Finding CompareDegree(JobRequirement asked)
    {
        var recorded = Of(EvidenceKind.Degree);
        if (recorded.Count == 0) return new(asked, FindingStatus.NotDocumented, "DegreeNone", []);

        // "Bachelor's degree or higher": the lowest degree that the text names is the minimum.
        var minimum = CvParser.DegreesIn(asked.Text)[0];
        var finished = recorded.Where(item => !CvParser.IsUnfinished(item.Text) && CvParser.DegreesIn(item.Text).Count > 0).ToList();
        if (finished.Count == 0) return new(asked, FindingStatus.Manual, "DegreeUnread", recorded);
        var enough = finished.Where(item => CvParser.DegreesIn(item.Text)[^1] >= minimum).ToList();
        if (enough.Count == 0) return new(asked, FindingStatus.Manual, "DegreeOther", finished);

        // The field of study must stand in the same record as the degree. Everything else in the text stays open.
        var rest = words.Asked(CvParser.WithoutDegrees(asked.Text));
        var fitting = enough.Where(item => rest.IsSubsetOf(words.Shown(item.Text))).ToList();
        return fitting.Count > 0 ? new(asked, FindingStatus.Met, "DegreeFound", fitting) : new(asked, FindingStatus.Partial, "DegreeLevelOnly", enough);
    }

    private Finding CompareText(JobRequirement asked)
    {
        var parts = words.Asked(asked.Text);
        // A number ("3 years in an international school") needs a judgement that no word comparison can give.
        if (parts.Count == 0 || parts.Any(part => part.All(char.IsDigit))) return new(asked, FindingStatus.Manual, "TextUnclear", []);

        var shown = Of(TextKinds).Select(item => (Item: item, Words: words.Shown(item.Text))).ToList();
        var whole = shown.Where(row => parts.IsSubsetOf(row.Words)).Select(row => row.Item).ToList();
        if (whole.Count > 0) return new(asked, FindingStatus.Met, "TextFound", whole);

        // Several known skills or subjects in one line may each have their own record.
        var found = parts.Where(part => shown.Any(row => row.Words.Contains(part))).ToHashSet();
        var related = shown.Where(row => row.Words.Overlaps(found)).Select(row => row.Item).ToList();
        if (found.Count == parts.Count && parts.All(RequirementWords.IsKnown)) return new(asked, FindingStatus.Met, "TextFound", related);
        if (found.Count * 2 >= parts.Count) return new(asked, FindingStatus.Partial, "TextPartly", related);

        var checkable = parts.Count <= MostSkillWords && (asked.Kind == RequirementKind.Skill || parts.Any(RequirementWords.IsKnown) || CvParser.NamesCertificate(asked.Text));
        return checkable ? new(asked, FindingStatus.NotDocumented, "TextNone", []) : new(asked, FindingStatus.Manual, "TextUnclear", related);
    }
}
