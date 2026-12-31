namespace Orbit.Web.Reports.Analysis.Smart;

/// <summary>
/// Keeps every table of a report once. A model sometimes plans the same table twice, or shows the assignments through a view although the measures of ORBIT can be
/// split by assignment. Two plans of one table become one, and every table is calculated in one way.
/// </summary>
internal static class SmartBlocks
{
    private static bool SameLimit(SmartBlock a, SmartBlock b) => a.Limit == b.Limit;
    private static bool SameView(SmartView? a, SmartView? b) => a is null || b is null ? a is null && b is null : a.By == b.By && a.Where.ToHashSet().SetEquals(b.Where) && (a.By is not null || Same(a, b));
    private static bool Same(SmartView a, SmartView b) => a.How == b.How && a.Of == b.Of && a.Per == b.Per;

    /// <summary>The same rows of the same records. The measures and the order can still differ.</summary>
    public static bool SameRows(SmartBlock a, SmartBlock b) => a.Library == b.Library && SameView(a.View, b.View) && SameLimit(a, b) && (a.Library is not null || a.Group == b.Group && a.Only == b.Only);

    public static List<SmartBlock> Unique(IEnumerable<SmartBlock> blocks)
    {
        var kept = new List<SmartBlock>();
        foreach (var block in blocks.Select(Native))
        {
            var at = kept.FindIndex(k => SameRows(k, block) && Merge(k, block) is not null);
            if (at < 0) kept.Add(block);
            else kept[at] = Merge(kept[at], block)!;
        }
        return kept;
    }

    /// <summary>Both tables as one, or null when each says something of its own, for example the best by one measure and the best by another.</summary>
    private static SmartBlock? Merge(SmartBlock a, SmartBlock b)
    {
        if (a.Library is null)
        {
            // Without a number of rows both tables show every row, so the second one says nothing the first does not.
            var part = b.Metrics.All(a.Metrics.Contains) && b.Order == SmartOrder.None || a.Top is null && b.Top is null && a.Limit is null && a.Only == SmartOnly.All;
            if (a.Metrics[0] != b.Metrics[0] && !part) return null;
            if (a.Metrics.Union(b.Metrics).Count() > 4) return null;
            if (a.Metrics[0] != b.Metrics[0]) b = b with { Order = SmartOrder.None };   // the first table ranks the rows
        }
        else if (a.View is { } first && b.View is { } second && !Same(first, second))
        {
            // The students and the teachers of each school are two numbers of the same rows. Amounts of money stay apart, because each one can have its own currencies.
            if (SmartViews.Of(a.Library)!.Money.Count > 0 || a.Limit is not null || a.Top is not null && b.Top is not null && b.Order != SmartOrder.None && b.Order != a.Order) return null;
            var also = (first.Also ?? []).Append(new SmartNumber(second.How, second.Of)).Concat(second.Also ?? []).Distinct().Where(n => n != new SmartNumber(first.How, first.Of)).ToList();
            // The table that ranks the rows leads. A list without a number of rows must not become shorter.
            return also.Count > 3 || first.Per is not null || second.Per is not null ? null : a with { View = first with { Also = also }, Top = a.Top is null || b.Top is null ? null : Math.Max(a.Top.Value, b.Top.Value), Order = a.Order == SmartOrder.None ? b.Order : a.Order, Share = a.Share || b.Share };
        }
        var order = a.Order == b.Order || b.Order == SmartOrder.None ? a.Order : a.Order == SmartOrder.None ? b.Order : SmartOrder.Both;
        // "The five highest" and "the five lowest" are one table with both ends. With different numbers they stay apart.
        if (order == SmartOrder.Both && a.Order != b.Order && a.Top != b.Top) return null;
        // Both orders without a number show every row either way.
        if (order == SmartOrder.Both && a.Top is null && a.Order != SmartOrder.Both) order = a.Order;
        return a with { Share = a.Share || b.Share, Metrics = a.Metrics.Union(b.Metrics).ToList(), Order = order, Top = a.Top is null || b.Top is null ? null : Math.Max(a.Top.Value, b.Top.Value) };
    }

    /// <summary>"The submission rate of each assignment" as a view of the report about assignments is the same as the measure split by assignment.</summary>
    private static SmartBlock Native(SmartBlock block) =>
        block is { Library: "assignments", View: { By: "title", Where.Count: 0, How: not SmartHow.Count, Of: "rate" or "lateRate" } view }
            ? new SmartBlock(SmartGroup.Assignment, [view.Of == "rate" ? SmartMetric.SubmissionRate : SmartMetric.LateRate], block.Order, block.Top) { Limit = block.Limit, Share = block.Share } : block;
}
