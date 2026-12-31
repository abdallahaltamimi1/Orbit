using System.Globalization;
using System.Text;
using Orbit.Ai.Text;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Reports.Analysis.Smart;

/// <summary>What a model may do with one column of a report.</summary>
public enum SmartColumnKind { Text, Code, Number, Percent, Date }

/// <param name="Codes">The only values a Code column can have.</param>
/// <param name="Filter">The report itself filters by this column, because its rows hold translated words and not the code.</param>
/// <param name="Adds">False for a number that cannot be added up: the active students of two months can be the same people.</param>
public sealed record SmartColumn(string Key, SmartColumnKind Kind, IReadOnlyList<string> Codes, ReportFilterType? Filter = null, bool Adds = true)
{
    /// <summary>The only role whose report has this column. Null means every role.</summary>
    public ReportAudience? For { get; init; }
}

/// <param name="Money">Amounts are never added up over these columns, for example two currencies.</param>
public sealed record SmartSourceReport(string Key, IReadOnlyList<SmartColumn> Columns, IReadOnlyList<string> Money);

/// <summary>
/// The catalogue of what can be calculated from ORBIT's own reports, beside showing them as they are:
/// <code>
/// "failed payments by provider"  ->  report payments, where status = Failed, by provider, Count
/// </code>
/// The report service reads the rows with its usual access check, and this class filters, groups and counts them. So a new kind of question needs no new report, and a
/// model can only name what stands here. A column that is not listed, such as the person behind an entry of the security log, cannot be grouped.
/// </summary>
public static class SmartViews
{
    private const int ChartRows = 15;

    // One line for each report. A plain word is a text to group by, "#" a number, "~" a number that cannot be added up, "%" a rate, "@" a date, and "a=X|Y" a column
    // with these codes. ">Admin" says that only the report of this role has the column. The first column is what a row of the report is. The check "every column of the catalogue exists" compares this list with the reports.
    private static readonly IReadOnlyDictionary<string, SmartSourceReport> Catalogue = new Dictionary<string, SmartSourceReport>
    {
        // The platform
        ["payments"] = Report("payments", "provider=PayPalSandbox|JopaccSandbox|Simulated status=Succeeded|Pending|Failed|Cancelled buyer kind purpose mode currency #amount #refunded @date", "currency mode status"),
        ["subscriptions"] = Report("subscriptions", $"owner kind plan={string.Join('|', Data.SubscriptionCatalog.All.Select(p => p.Id))} status=Paid|Expiring|Expired|Free #~daysLeft @started @ends"),
        ["accounts"] = Report("accounts", "role=Student|Teacher|School|Admin status=Active|Suspended|Archived school @created"),
        ["platform-growth"] = Report("platform-growth", "month #accounts #students #teachers #managers #schools #~total #~activeStudents #~activeTeachers"),
        ["school-requests"] = Report("school-requests", "school type location status=Pending|Approved|Rejected #~days #questions #unanswered @requested @decided"),
        ["schools"] = Report("schools", "school type location status=Approved|Pending|Rejected|Suspended|Archived #students #teachers #assignments #submissions #plans #lessons #posts #comments #presentations %rate @created"),
        ["academic-activity"] = Report("academic-activity", "month #assignments #submissions #plans #lessons #posts #comments #presentations"),
        ["audit-log"] = Report("audit-log", "category=Account|School|Subscription|Commercial|Moderation|Ai action @date"),
        [SmartPlatform.AiUsage] = Report(SmartPlatform.AiUsage, "service #requests %rate #~people #~seconds"),
        // The platform and a school
        ["recruitment"] = Report("recruitment", "title school>Admin subject employment status=Draft|Published|Closed #applications #waiting #shortlisted #interviews #accepted #rejected @created"),
        ["applications"] = Report("applications", "vacancy school>Admin subject qualification status=Pending|Review|Shortlisted|Accepted|Rejected #~experience @applied"),
        // A school or a teacher
        ["assignments"] = Report("assignments", "title subject teacher>School classes status=Published|Closed #expected #submitted #late %rate %lateRate @published @due"),
        ["shared-lessons"] = Report("shared-lessons", "title teacher source subject channel status=Shared|Stopped @shared"),
        ["students"] = Report("students", "name grade section status=Enrolled|Completed|Withdrawn|TransferredOut @enrolled @ended"),
        ["registrations"] = Report("registrations", "month #joined #withdrawn #transferred #completed"),
        ["teachers"] = Report("teachers", "name status=Active|Inactive #~classes #assignments @joined"),
        ["teaching"] = Report("teaching", "teacher subject grade section status=Active|Retired @since"),
        ["workload"] = Report("workload", "teacher #periods #~days #~classes #~timetabled #~subjects #~students"),
        ["classes"] = Report("classes", "section grade status=Active|Archived #students #~subjects #~teachers #periods"),
        ["channel-activity"] = Report("channel-activity", "channel status #posts #lessons #comments #~students")
    };

    private static SmartSourceReport Report(string key, string columns, string money = "") => new(key, columns.Split(' ').Select(Column).ToList(), money.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static SmartColumn Column(string text)
    {
        if (text.Split('>') is [var column, var role]) return Column(column) with { For = Enum.Parse<ReportAudience>(role) };
        if (text.StartsWith("#~", StringComparison.Ordinal)) return new(text[2..], SmartColumnKind.Number, [], Adds: false);
        if (text.Split('=') is [var key, var codes])
            return new(key, SmartColumnKind.Code, codes.Split('|'), key switch { "role" => ReportFilterType.Role, "plan" => ReportFilterType.Plan, "provider" => ReportFilterType.Provider, "category" => ReportFilterType.Category, _ => null });
        return text[0] switch { '#' => new(text[1..], SmartColumnKind.Number, []), '%' => new(text[1..], SmartColumnKind.Percent, []), '@' => new(text[1..], SmartColumnKind.Date, []), _ => new(text, SmartColumnKind.Text, []) };
    }

    public static IEnumerable<SmartSourceReport> All => Catalogue.Values;
    public static SmartSourceReport? Of(string? report) => report is null ? null : Catalogue.GetValueOrDefault(report);
    /// <summary>The report with the columns this role has.</summary>
    public static SmartSourceReport? Of(string? report, ReportAudience audience) => Of(report) is { } source ? source with { Columns = source.Columns.Where(c => c.For is null || c.For == audience).ToList() } : null;

    /// <summary>One report in the words of the prompt.</summary>
    public static string Describe(SmartSourceReport report)
    {
        string Names(params SmartColumnKind[] kinds) => string.Join(", ", report.Columns.Where(c => kinds.Contains(c.Kind)).Select(c => c.Codes.Count == 0 ? c.Key : $"{c.Key} ({string.Join("|", c.Codes)})"));
        var numbers = Names(SmartColumnKind.Number, SmartColumnKind.Percent);
        return $"by: {Names(SmartColumnKind.Text, SmartColumnKind.Code, SmartColumnKind.Date)}{(numbers.Length == 0 ? "" : $"; of: {numbers}")}";
    }

    /// <summary>Why a view cannot be calculated, in words a model can correct. Null when it can.</summary>
    public static string? Problem(string? report, SmartView view, ReportAudience audience)
    {
        if (Of(report, audience) is not { } source) return $"the report '{report}' has no view. Show it under reports.";
        SmartColumn? Find(string? key) => source.Columns.FirstOrDefault(c => c.Key == key);
        var (by, of) = (Find(view.By), Find(view.Of));
        if (view.By is not null && by is not { Kind: SmartColumnKind.Text or SmartColumnKind.Code or SmartColumnKind.Date }) return $"{report} cannot be split by '{view.By}'. {Describe(source)}.";
        if (view.How != SmartHow.Count && of is not { Kind: SmartColumnKind.Number or SmartColumnKind.Percent }) return $"{report} has no number '{view.Of}'. {Describe(source)}.";
        if (view.How == SmartHow.Sum && of is { Kind: SmartColumnKind.Number, Adds: false } && view.By != source.Columns[0].Key) return $"'{view.Of}' of {report} cannot be added up. Use Average, or by {source.Columns[0].Key}.";
        if (view.Per is not null && (view.How != SmartHow.Sum || source.Money.Count > 0 || of is not { Kind: SmartColumnKind.Number } || Find(view.Per) is not { Kind: SmartColumnKind.Number } per || per.Key == of.Key || !per.Adds && view.By != source.Columns[0].Key)) return $"'{view.Per}' cannot be the per of this view. per needs how Sum and two different numbers that can be added up. {Describe(source)}.";
        foreach (var where in view.Where)
        {
            if (Find(where.Column) is not { } column || column.Kind == SmartColumnKind.Date) return $"{report} has no condition on '{where.Column}'. {Describe(source)}. Dates belong into period, from and to.";
            var number = column.Kind is SmartColumnKind.Number or SmartColumnKind.Percent;
            if (number && !decimal.TryParse(where.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out _)) return $"the condition on '{where.Column}' needs a number.";
            if (!number && where.Is is not (SmartIs.Equals or SmartIs.Not)) return $"the condition on '{where.Column}' can only be Equals or Not.";
            if (column.Kind == SmartColumnKind.Code && !column.Codes.Contains(where.Value)) return $"'{where.Column}' of {report} is one of: {string.Join(", ", column.Codes)}.";
            if (column.Filter is not null && (where.Is != SmartIs.Equals || view.Where.Count(w => w.Column == where.Column) > 1)) return $"'{where.Column}' of {report} takes one condition with Equals. To compare its values use by.";
        }
        return null;
    }

    /// <summary>Conditions the report checks itself.</summary>
    public static void Narrow(string report, SmartView view, ReportQuery query)
    {
        foreach (var where in view.Where)
            switch (Of(report)?.Columns.FirstOrDefault(c => c.Key == where.Column)?.Filter)
            {
                case ReportFilterType.Role: query.Role = where.Value; break;
                case ReportFilterType.Plan: query.Plan = where.Value; break;
                case ReportFilterType.Provider: query.Provider = where.Value; break;
                case ReportFilterType.Category: query.Category = where.Value; break;
            }
    }

    // ---- The calculation ---------------------------------------------------------------------------------------------------------------------------------------

    /// <param name="Inside">The figures rest on one to four records and stay in ORBIT.</param>
    public sealed record Result(IReadOnlyList<ReportFact> Facts, SmartCalculated Table, bool Inside);

    /// <summary>Filters, groups and counts the rows of a report that was read for this person.</summary>
    /// <param name="before">The same report for the days it is compared with.</param>
    public static Result Calculate(ReportContext c, SmartBlock block, string id, ReportResult now, ReportResult? before)
    {
        var (view, source) = (block.View!, Of(block.Library)!);
        var columns = now.View.Columns.ToDictionary(x => x.Key);
        var (rows, old) = (Chosen(now, source, view), before is null ? null : Chosen(before, source, view));
        var of = view.How == SmartHow.Count ? null : columns.GetValueOrDefault(view.Of!);
        var kind = of?.Kind ?? ReportValueKind.Number;
        string Label(SmartHow how, ReportColumn? number) => number is null ? c.T("العدد", "Count") : how == SmartHow.Average && number.Kind != ReportValueKind.Percent ? c.T("متوسط ", "Average ") + number.Label : number.Label;
        var per = view.Per is null ? null : columns.GetValueOrDefault(view.Per);
        var measure = per is null ? Label(view.How, of) : $"{of!.Label} ÷ {per.Label}";
        // A ratio of two sums. Without anything to divide by there is none.
        decimal? Main(IEnumerable<ReportRow> some) => per is null ? Value(view.How, of, some) : some.ToList() is var list && Value(SmartHow.Sum, per, list) is { } by && by != 0 && Value(SmartHow.Sum, of, list) is { } sum ? Math.Round(sum / by, 1, MidpointRounding.AwayFromZero) : null;
        var also = (view.Also ?? []).Select((n, i) => (n.How, Of: n.How == SmartHow.Count ? null : columns.GetValueOrDefault(n.Of!), Key: $"{id}-also{i + 1}")).ToList();
        var conditions = string.Join(c.T("، ", ", "), view.Where.Select(w => Words(c, w, columns, now, source)));
        var title = now.View.Title + (conditions.Length == 0 ? "" : $" ({conditions})");

        // Amounts in two currencies, or real and test payments, are different things. They get a row or a figure each.
        var units = source.Money.Count > 0 && of is not null ? source.Money.Where(m => m != view.By && !view.Where.Any(w => w.Column == m && w.Is == SmartIs.Equals)).ToList() : [];
        string Unit(ReportRow row) => string.Join(" · ", units.Select(u => ReportExport.Text(row.Values.GetValueOrDefault(u), ReportValueKind.Text)));

        var facts = new List<ReportFact>();
        // The number of months in a monthly report says nothing.
        if (of is null) facts.Add(new(id, $"{title}: {measure}", rows.Count, Previous: old?.Count));
        else if (source.Columns[0].Key != "month") facts.Add(new($"{id}-rows", $"{title}: {c.T("عدد السجلات", "records")}", rows.Count, Previous: old?.Count));
        var column = source.Columns.FirstOrDefault(x => x.Key == view.Of);
        // A number that cannot be added up has no total, but it does have an average.
        if (of is not null && (view.How == SmartHow.Average || column is { Adds: true }))
            foreach (var part in rows.GroupBy(Unit).OrderBy(g => g.Key, StringComparer.Ordinal))
                facts.Add(new(units.Count == 0 ? id : $"{id}-{part.Key}", $"{title}: {measure}{(part.Key.Length == 0 ? "" : $" · {part.Key}")}", Main(part), kind, Previous: old is null ? null : Main(old.Where(r => Unit(r) == part.Key))));
        foreach (var more in also.Where(m => m.Of is null || m.How == SmartHow.Average || source.Columns.Any(x => x.Key == m.Of.Key && x.Adds)))
            facts.Add(new(more.Key, $"{title}: {Label(more.How, more.Of)}", Value(more.How, more.Of, rows), more.Of?.Kind ?? ReportValueKind.Number, Previous: old is null ? null : Value(more.How, more.Of, old)));

        var notes = now.View.Notes.ToList();
        if (units.Count > 0) notes.Add(c.T($"لا تُجمع المبالغ المختلفة معًا، لذلك تظهر منفصلة حسب: {string.Join("، ", units.Select(u => columns[u].Label))}.", $"Different kinds of amounts are never added up, so they are shown separately by: {string.Join(", ", units.Select(u => columns[u].Label.ToLowerInvariant()))}."));
        if (view.By is null || !columns.TryGetValue(view.By, out var split))
        {
            // Nothing to split by: the records themselves are the answer.
            var listed = of is null || block.Order == SmartOrder.None ? rows : Ordered(rows, r => ReportFigures.Number(r.Values.GetValueOrDefault(of.Key)), block.Order);
            return new(facts, new(block, new SmartTable(id, title, now.View.Columns, Take(listed, block), [], notes, of?.Key, rows.Count), listed), SmartPrivacy.Small(rows.Count) || SmartPrivacy.Small(old?.Count));
        }

        // A date is split by its month. A column "month" is already one.
        var time = split.Kind == ReportValueKind.Date || split.Key == "month";
        (string Name, string Order) Name(ReportRow row)
        {
            var value = row.Values.GetValueOrDefault(split.Key);
            if (value is DateOnly day) return (day.ToString("MM/yyyy", CultureInfo.InvariantCulture), day.ToString("yyyy-MM", CultureInfo.InvariantCulture));
            var name = ReportExport.Text(value, ReportValueKind.Text);
            return name.Trim().Length == 0 ? (c.T("غير مسجل", "Not recorded"), "~") : (name, row.Values.GetValueOrDefault(split.SortBy ?? split.Key)?.ToString() ?? name);
        }
        var earlier = old?.GroupBy(r => (Name(r).Name, Unit(r))).ToDictionary(g => g.Key, g => Main(g));
        // The whole of each kind of amount, before a condition on the result leaves rows out.
        var totals = block.Share ? rows.GroupBy(Unit).ToDictionary(g => g.Key, g => Main(g) ?? 0) : null;
        static object Whole(decimal n) => n == decimal.Truncate(n) ? (int)n : n;
        var groups = rows.GroupBy(r => (Name(r).Name, Unit(r))).Select(g =>
        {
            var value = Main(g);
            var values = new Dictionary<string, object?> { ["name"] = g.Key.Item2.Length == 0 ? g.Key.Name : $"{g.Key.Name} · {g.Key.Item2}", ["nameOrder"] = Name(g.First()).Order, [id] = value, ["records"] = g.Count() };
            foreach (var more in also) values[more.Key] = Value(more.How, more.Of, g);
            if (totals is not null && value is { } part && totals[g.Key.Item2] is var total and not 0)
                (values[SmartReportCalculator.Share], values[SmartReportCalculator.Share + "Count"], values[SmartReportCalculator.Share + "Total"]) = (Math.Round(part * 100 / total, 1, MidpointRounding.AwayFromZero), Whole(part), Whole(total));
            // Months are already beside each other, so the period before would only repeat them.
            if (earlier is not null && !time)
            {
                values["before"] = earlier.GetValueOrDefault(g.Key) ?? (view.How == SmartHow.Average || kind == ReportValueKind.Percent ? null : 0m);
                values["change"] = value - (decimal?)values["before"];
            }
            return new ReportRow(values, view.By == source.Columns[0].Key && g.Count() == 1 ? g.First().Url : null);
        }).Where(r => Passes(block.Limit, ReportFigures.Number(r.Values[id]))).ToList();

        var ordered = time ? groups.OrderBy(r => r.Values["nameOrder"] as string, StringComparer.Ordinal).ToList() : Ordered(groups, r => ReportFigures.Number(r.Values[id]), block.Order == SmartOrder.None ? SmartOrder.Highest : block.Order);
        var shown = new List<ReportColumn> { new("name", split.Label, split.Kind == ReportValueKind.Person ? ReportValueKind.Person : ReportValueKind.Text, SortBy: "nameOrder"), new(id, measure, kind) };
        if (earlier is not null && !time) shown.AddRange([new("before", c.T("الفترة السابقة", "Period before"), kind), new("change", kind == ReportValueKind.Percent ? c.T("التغير (نقاط مئوية)", "Change (percentage points)") : c.T("التغير", "Change"), ReportValueKind.Number)]);
        if (totals is not null) shown.Insert(2, new(SmartReportCalculator.Share, c.T("النصيب من المجموع", "Share of the total"), ReportValueKind.Percent, CountColumn: SmartReportCalculator.Share + "Count", TotalColumn: SmartReportCalculator.Share + "Total"));
        shown.AddRange(also.Select(m => new ReportColumn(m.Key, Label(m.How, m.Of), m.Of?.Kind ?? ReportValueKind.Number)));
        if (of is not null) shown.Add(new("records", c.T("عدد السجلات", "Records"), ReportValueKind.Number));
        var table = time ? ordered : Take(ordered, block);
        var heading = c.T($"{title}: {measure} حسب {split.Label}", $"{title}: {measure} by {split.Label.ToLowerInvariant()}") + Limited(c, block.Limit);
        // One group of one to four records, now or in the period before, keeps the whole table inside: a model outside ORBIT gets no figure about so few.
        var small = groups.Any(r => SmartPrivacy.Small(ReportFigures.Number(r.Values["records"]))) || old?.GroupBy(r => (Name(r).Name, Unit(r))).Any(g => SmartPrivacy.Small(g.Count())) == true;
        return new(facts, new(block, new SmartTable(id, heading, shown, table, Charts(id, heading, split.Label, measure, kind, table, time), notes, id, ordered.Count), ordered, Shareable: c.Platform && !small), SmartPrivacy.Small(rows.Count) || SmartPrivacy.Small(old?.Count));
    }

    /// <summary>The rows that meet every condition. Two values of one column mean "one of them".</summary>
    private static List<ReportRow> Chosen(ReportResult report, SmartSourceReport source, SmartView view)
    {
        bool Fits(ReportRow row, SmartWhere where)
        {
            var column = source.Columns.First(c => c.Key == where.Column);
            if (column.Filter is not null) return true;   // the report has filtered already
            if (column.Kind is SmartColumnKind.Number or SmartColumnKind.Percent) return Meets(where.Is, ReportFigures.Number(row.Values.GetValueOrDefault(column.Key)), decimal.Parse(where.Value, NumberStyles.Number, CultureInfo.InvariantCulture));
            var same = column.Kind == SmartColumnKind.Code ? string.Equals(row.Values.GetValueOrDefault(column.Key + "Code") as string, where.Value, StringComparison.OrdinalIgnoreCase)
                : Normal(ReportExport.Text(row.Values.GetValueOrDefault(column.Key), ReportValueKind.Text)).Contains(Normal(where.Value), StringComparison.Ordinal);
            return same == (where.Is == SmartIs.Equals);
        }
        var groups = view.Where.GroupBy(w => (w.Column, w.Is == SmartIs.Equals)).ToList();
        return report.Data.Rows.Where(row => groups.All(g => g.Key.Item2 ? g.Any(w => Fits(row, w)) : g.All(w => Fits(row, w)))).ToList();
    }

    private static string Normal(string text) => string.Join(' ', QuestionPrivacy.Words(text));

    public static bool Meets(SmartIs condition, decimal? value, decimal limit) => value is { } v && condition switch
    {
        SmartIs.Not => v != limit, SmartIs.Above => v > limit, SmartIs.AtLeast => v >= limit, SmartIs.Below => v < limit, SmartIs.AtMost => v <= limit, _ => v == limit
    };

    public static bool Passes(SmartLimit? limit, decimal? value) => limit is null || Meets(limit.Is, value, limit.Value);

    private static decimal? Value(SmartHow how, ReportColumn? of, IEnumerable<ReportRow> rows)
    {
        if (of is null) return rows.Count();
        var all = rows.ToList();
        decimal Sum(string key) => all.Sum(r => ReportFigures.Number(r.Values.GetValueOrDefault(key)) ?? 0);
        // A rate of several rows comes from the numbers behind it. The average of two rates would give a small class the weight of a large one.
        if (of.Kind == ReportValueKind.Percent && of is { CountColumn: { } count, TotalColumn: { } total }) return Sum(total) == 0 ? null : Math.Round(Sum(count) * 100 / Sum(total), 1, MidpointRounding.AwayFromZero);
        var known = all.Select(r => ReportFigures.Number(r.Values.GetValueOrDefault(of.Key))).OfType<decimal>().ToList();
        if (known.Count == 0) return null;
        if (of.Kind == ReportValueKind.Percent) return known.Count == 1 ? known[0] : null;
        return how == SmartHow.Average ? Math.Round(known.Average(), 1, MidpointRounding.AwayFromZero) : known.Sum();
    }

    private static List<ReportRow> Ordered(IEnumerable<ReportRow> rows, Func<ReportRow, decimal?> value, SmartOrder order) => (order == SmartOrder.Lowest
        ? rows.OrderBy(r => value(r) is null).ThenBy(value) : rows.OrderBy(r => value(r) is null).ThenByDescending(value)).ThenBy(r => r.Values.GetValueOrDefault("nameOrder") as string, StringComparer.CurrentCulture).ToList();

    private static List<ReportRow> Take(List<ReportRow> rows, SmartBlock block) => block.Top is not { } top ? rows : block.Order == SmartOrder.Both && rows.Count > top * 2 ? [.. rows.Take(top), .. rows.TakeLast(top)] : rows.Take(block.Order == SmartOrder.Both ? top * 2 : top).ToList();

    private static IReadOnlyList<ReportChart> Charts(string id, string title, string by, string measure, ReportValueKind kind, List<ReportRow> rows, bool time) =>
        rows.Count < 2 || rows.Count > (time ? 60 : ChartRows) || rows.All(r => r.Values[id] is null) ? []
            : [new ReportChart(id + "-chart", title, time ? "line" : "bar", by, measure, kind == ReportValueKind.Percent ? "%" : "", rows.Select(r => (string)r.Values["name"]!).ToList(), [new(measure, rows.Select(r => ReportFigures.Number(r.Values[id])).ToList())])];

    // ---- Words -------------------------------------------------------------------------------------------------------------------------------------------------

    private static string Words(ReportContext c, SmartWhere where, IReadOnlyDictionary<string, ReportColumn> columns, ReportResult report, SmartSourceReport source)
    {
        var options = source.Columns.First(x => x.Key == where.Column).Filter is { } filter ? report.Data.Choices.GetValueOrDefault(filter) : where.Column == "status" ? report.Data.Statuses : null;
        var value = options?.FirstOrDefault(o => o.Value == where.Value)?.Label ?? where.Value;
        return $"{columns.GetValueOrDefault(where.Column)?.Label ?? where.Column}{Sign(c, where.Is)} {value}";
    }

    private static string Sign(ReportContext c, SmartIs condition) => condition switch
    {
        SmartIs.Not => c.T(": ليس", ": not"), SmartIs.Above => c.T(": أكثر من", ": above"), SmartIs.AtLeast => c.T(": على الأقل", ": at least"), SmartIs.Below => c.T(": أقل من", ": below"), SmartIs.AtMost => c.T(": على الأكثر", ": at most"), _ => ":"
    };

    /// <summary>The condition of a table as a part of its title.</summary>
    public static string Limited(ReportContext c, SmartLimit? limit) => limit is null ? "" : $" ({c.T("القيمة", "value")}{Sign(c, limit.Is)} {limit.Value.ToString("0.##", CultureInfo.InvariantCulture)})";
}
