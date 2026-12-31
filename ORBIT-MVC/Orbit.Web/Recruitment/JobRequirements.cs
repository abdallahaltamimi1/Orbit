using Orbit.Web.Data;

namespace Orbit.Web.Recruitment;

public enum RequirementKind { Subject, Experience, Qualification, Skill, Grades }

/// <summary>One thing that the job asks for. The text is the school's own wording; only the subject and the years come from fixed fields.</summary>
public sealed record JobRequirement(int Number, RequirementKind Kind, string Text)
{
    /// <summary>The minimum years of experience. Only for <see cref="RequirementKind.Experience"/>.</summary>
    public int Years { get; init; }
}

/// <summary>Splits the fields of a job into single requirements, in the same way as the job page shows them. The description stays out: it is a free story.</summary>
public static class JobRequirements
{
    public static List<JobRequirement> Of(RecruitmentOpportunity job, string subject)
    {
        var list = new List<JobRequirement>();
        void Add(RequirementKind kind, string text, int years = 0) => list.Add(new JobRequirement(list.Count + 1, kind, text) { Years = years });

        Add(RequirementKind.Subject, subject);
        if (job.Experience > 0) Add(RequirementKind.Experience, Models.PortfolioText.Years(job.Experience), job.Experience);
        foreach (var line in Split(job.Qualifications, '\n', '\r')) Add(RequirementKind.Qualification, line);
        foreach (var skill in Split(job.Skills, ',', '،', ';', '؛', '\n', '\r')) Add(RequirementKind.Skill, skill);
        if (!string.IsNullOrWhiteSpace(job.Grades)) Add(RequirementKind.Grades, job.Grades.Trim());
        return list;
    }

    private static IEnumerable<string> Split(string text, params char[] separators) =>
        text.Split(separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct();
}
