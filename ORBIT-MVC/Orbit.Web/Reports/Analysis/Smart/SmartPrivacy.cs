namespace Orbit.Web.Reports.Analysis.Smart;

/// <summary>
/// Decides which figures a model outside ORBIT may get. Only totals of groups may leave: never a row about one student or teacher, and never a group of fewer than
/// <see cref="SmallGroupPrivacy.MinimumStudents"/> people. The page itself still shows everything the signed-in person may see.
/// </summary>
internal static class SmartPrivacy
{
    public static bool Small(decimal? number) => number is { } n && n != 0 && Math.Abs(n) < SmallGroupPrivacy.MinimumStudents;

    /// <summary>
    /// The figures of one of ORBIT's own reports that stay inside. Those reports do not say how many people are behind a rate or an amount, so with a small count
    /// beside them none of the rates and amounts leaves.
    /// </summary>
    public static IEnumerable<ReportFact> Inside(ReportResult report)
    {
        var facts = report.View.Facts.Where(ReportFigures.IsFigure).ToList();
        static bool Hidden(ReportFact f) => Small(ReportFigures.Number(f.Value)) || Small(ReportFigures.Number(f.Previous));
        // An amount of money has its currency in the key, such as "net-JOD".
        static bool Amount(ReportFact f) => f.Kind == ReportValueKind.Percent || f.Key.Contains('-');
        var counts = facts.Where(f => !Amount(f)).ToList();
        var few = counts.Count == 0 || counts.Any(Hidden);
        var inside = facts.Where(f => Hidden(f) || few && Amount(f)).ToHashSet();
        // Where the report counts people, a handful of people hides everything they did.
        if (counts.Any(f => f.Key == "people" && Hidden(f))) return facts;
        // The total minus the other parts would show a hidden count again. So the next smallest count stays inside too.
        if (counts.Any(Hidden) && counts.Where(f => !Hidden(f) && ReportFigures.Number(f.Value) > 0).MinBy(f => ReportFigures.Number(f.Value)) is { } next) inside.Add(next);
        return inside;
    }
}
