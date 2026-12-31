using System.Text.RegularExpressions;

namespace Orbit.Web.Documents;

/// <summary>Small questions about one line of text that the comparison of an applicant with a job needs. They use the same word lists as the reading of a CV.</summary>
public static partial class CvParser
{
    // "Bachelor of Science in Physics": "of Science in" is the faculty and says nothing about the field of study.
    [GeneratedRegex(@"(?:\bof\s+)?(?:\b(?:science|arts|education)\s+in\b|(?<!\p{L})(?:ال)?(?:علوم|[آا]داب|تربية)\s+في(?!\p{L}))", RegexOptions.IgnoreCase)] private static partial Regex Faculty();

    /// <summary>Every degree that a text names, as positions in PortfolioText.Degrees, from the lowest to the highest.</summary>
    public static IReadOnlyList<int> DegreesIn(string text)
    {
        var ranks = new List<int>();
        if (HigherDiploma().IsMatch(text)) ranks.Add(2);
        // The word "diploma" also stands inside "higher diploma", so that is taken out before the plain one is looked for.
        if (Diploma().IsMatch(HigherDiploma().Replace(text, " "))) ranks.Add(0);
        if (Bachelor().IsMatch(text)) ranks.Add(1);
        if (Master().IsMatch(text)) ranks.Add(3);
        if (Doctorate().IsMatch(text)) ranks.Add(4);
        return [.. ranks.Order()];
    }

    /// <summary>The text without the names of degrees and faculties: "Bachelor of Science in Physics" leaves "Physics".</summary>
    public static string WithoutDegrees(string text)
    {
        foreach (var degree in new[] { HigherDiploma(), Diploma(), Bachelor(), Master(), Doctorate(), Faculty() }) text = degree.Replace(text, " ");
        return text;
    }

    /// <summary>True for a degree that somebody is still working on. It is not a qualification yet.</summary>
    public static bool IsUnfinished(string text) => Unfinished().IsMatch(text) || YearsIn(text).Any(InFuture);

    public static bool NamesCertificate(string text) => CourseWord().IsMatch(text) || CertificateWord().IsMatch(text);

    /// <summary>The words of a text in one common spelling, without the Arabic article.</summary>
    public static IReadOnlyList<string> PlainWords(string text) => Words(text);
}
