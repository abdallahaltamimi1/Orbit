using Orbit.Web.Documents;
using Orbit.Web.Models;

namespace Orbit.Web.Recruitment;

/// <summary>Where a piece of evidence was read. One piece may stand in several places, so the values can be combined.</summary>
[Flags]
public enum EvidenceSource { Application = 1, Portfolio = 2, Cv = 4, Orbit = 8 }

public enum EvidenceKind { Subject, Years, Degree, Position, Certificate, Skill, Activity }

/// <summary>What the school may see of a source. "NotShared" never says whether the teacher has a CV: that is the teacher's own matter.</summary>
public enum SourceState { NotShared, Read, PartlyRead, Unreadable }

/// <summary>One thing that the applicant recorded, in the words of the source.</summary>
public sealed record Evidence(EvidenceKind Kind, string Text, EvidenceSource Sources)
{
    public int? Years { get; init; }
    public Guid? SubjectId { get; init; }
}

/// <summary>A value that is different in the application and in the portfolio of today. Both are shown and none is judged.</summary>
public sealed record SourceDifference(EvidenceKind Kind, string InApplication, string InPortfolio);

/// <summary>Everything that the comparison may use about one applicant. It lives only while the page is being answered and is never stored.</summary>
public sealed class ApplicantRecord(IReadOnlyList<CvSubject> subjects)
{
    private readonly List<Evidence> evidence = [];

    public IReadOnlyList<CvSubject> Subjects => subjects;
    public IReadOnlyList<Evidence> Evidence => evidence;
    /// <summary>Public lessons of the teacher in ORBIT. They stand apart from the evidence: the fixed rules never read them, and nobody loses anything without them.</summary>
    public List<Evidence> Activity { get; } = [];
    public SourceState Portfolio { get; set; }
    public SourceState Cv { get; set; }
    public List<SourceDifference> Differences { get; } = [];

    /// <summary>Adds one line. The same line from a second source does not appear twice: it gets both sources.</summary>
    public void Add(EvidenceKind kind, string? text, EvidenceSource source, int? years = null, Guid? subjectId = null)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text)) return;
        var known = evidence.FindIndex(item => item.Kind == kind && CvParser.Key(item.Text) == CvParser.Key(text));
        if (known >= 0) evidence[known] = evidence[known] with { Sources = evidence[known].Sources | source };
        else evidence.Add(new Evidence(kind, text, source) { Years = years, SubjectId = subjectId });
    }

    public void AddYears(int? years, EvidenceSource source)
    {
        if (years is { } count) Add(EvidenceKind.Years, PortfolioText.Years(count), source, years: count);
    }

    public void AddSubject(Guid? id, string? name, EvidenceSource source)
    {
        // The application keeps the name of the subject, the portfolio its key. Both become the subject of the catalogue.
        var subject = subjects.FirstOrDefault(item => item.Id == id) ??
            subjects.FirstOrDefault(item => name is not null && (CvParser.Key(item.English) == CvParser.Key(name) || CvParser.Key(item.Arabic) == CvParser.Key(name)));
        Add(EvidenceKind.Subject, subject is null ? name : SubjectName(subject), source, subjectId: subject?.Id);
    }

    /// <summary>The portfolio keeps one record per line.</summary>
    public void AddLines(EvidenceKind kind, string? lines, EvidenceSource source)
    {
        foreach (var line in (lines ?? "").Split('\n')) Add(kind, line, source);
    }

    public static string SubjectName(CvSubject subject) => OrbitCulture.IsRtl ? subject.Arabic ?? subject.English : subject.English;
}
