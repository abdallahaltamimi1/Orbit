using System.Globalization;
using System.Text.RegularExpressions;

namespace Orbit.Web.Ai.Records;

/// <summary>
/// What a question may do with the table of a record tool: sort it, keep the first rows, keep the rows that meet a condition, count or add up a column, or look only at the
/// people of the answer before ("which of them ..."). It is a closed set of operations on rows the tool already checked and returned, so it can narrow a result and never widen it.
/// The model names an operation; every figure here is calculated by the server.
/// </summary>
public static class RecordRefine
{
    public const string Sort = "sort", Order = "order", Top = "top", Where = "where", Group = "group", Calculate = "calc", Among = "among";

    /// <summary>The columns that counting adds: how many rows a group has, and its sum or average.</summary>
    public const string CountColumn = "count", FigureColumn = "figure";

    /// <summary>The values every entry with a table accepts, described once for the model.</summary>
    public static readonly IReadOnlyList<RecordParameter> Parameters =
    [
        new(Sort, "a column to rank by"), new(Order, "highest or lowest (for dates: highest = latest)"), new(Top, "how many rows, as a number"),
        new(Where, "conditions on columns, joined with ; for example absent > 3 or class = [N1]"), new(Group, "a column, to count the rows of each of its values"),
        new(Calculate, "sum or average, then a column, for example average result"), new(Among, "previous = only the people or items of the last answer (هدول، منهم، those)")
    ];

    private sealed record Condition(RecordColumn Column, string Is, string Value);

    public static bool Asked(RecordArguments a) => Parameters.Any(p => a[p.Name] is not null);

    /// <param name="previous">The first column of the answer before, when the question is about "those". Null when there is no such answer.</param>
    public static async Task<RecordOutcome> RunAsync(IRecordTool tool, RecordContext c, RecordArguments a, int pageSize, IReadOnlySet<string>? previous, CancellationToken ct)
    {
        if (tool.Columns.Count == 0 || !Asked(a)) return await tool.RunAsync(c, a, ct);
        var outcome = await tool.RunAsync(c, a with { Everything = true, Page = 1 }, ct);
        return outcome.Result is { } result ? Apply(c, result, a, a.Everything ? int.MaxValue : pageSize, previous) : outcome;
    }

    internal static RecordOutcome Apply(RecordContext c, RecordResult result, RecordArguments a, int pageSize, IReadOnlySet<string>? previous)
    {
        var rows = result.Rows.ToList();
        var (said, narrowed) = (new List<(string Ar, string En)>(), false);
        if (a[Among] is not null)
        {
            if (previous is null) return RecordOutcome.Ask("لا توجد قائمة سابقة أرجع إليها. اذكر الأسماء أو الشعبة.", "There is no earlier list to refer to. Name the people or the class.");
            rows = rows.Where(r => result.Columns.Any(col => previous.Contains(RecordArgs.Key(r.GetValueOrDefault(col.Key, ""))))).ToList();
            said.Add(("من القائمة السابقة فقط", "Only from the previous list"));
            narrowed = true;
        }
        if (a[Where] is { } conditions)
        {
            foreach (var part in conditions.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (Read(part, result.Columns) is not { } condition) return Unclear(c, result, part);
                if (condition.Column.Kind == RecordValueKind.Status && condition.Is == "=" && rows.Count > 0 && !rows.Any(r => Meets(r, condition)))
                {
                    // The word may only be written differently, so the person sees which values there are.
                    var values = rows.Select(r => r.GetValueOrDefault(condition.Column.Key, "")).Distinct().ToList();
                    return RecordOutcome.Ask($"لا يوجد سجل حالته «{condition.Value}». الموجود:", $"No record is \"{condition.Value}\". There is:", values);
                }
                rows = rows.Where(r => Meets(r, condition)).ToList();
                said.Add(($"{condition.Column.LabelAr} {condition.Is} {condition.Value}", $"{condition.Column.LabelEn} {condition.Is} {condition.Value}"));
                narrowed = true;
            }
        }

        var columns = result.Columns;
        // The figures of the tool count every row. Next to a narrowed table they would look like its total, so only the texts stay.
        var facts = result.Facts.Where(f => !narrowed || f.Kind != RecordValueKind.Number).ToList();
        if (narrowed) facts.Insert(0, new("matching", "المطابق", "Matching", RecordArgs.Number(rows.Count)));

        (string How, RecordColumn Column)? calculation = null;
        // "Absences of each class, the highest first" sorts by a figure that every group must get first.
        var grouped = a[Group] is { } groupBy ? Column(groupBy, columns) : null;
        var ranked = grouped is not null && a[Sort] is { } rankBy && Column(rankBy, columns) is { Kind: RecordValueKind.Number } figures && figures != grouped ? figures : null;
        if ((a[Calculate] ?? (ranked is null ? null : (Percent(rows.Select(r => r.GetValueOrDefault(ranked.Key, ""))) ? "average " : "sum ") + ranked.Key)) is { } calc)
        {
            var how = calc.Contains("av", StringComparison.OrdinalIgnoreCase) || calc.Contains("متوسط") || calc.Contains("معدل") ? "average" : calc.Contains("sum", StringComparison.OrdinalIgnoreCase) || calc.Contains("total", StringComparison.OrdinalIgnoreCase) || calc.Contains("مجموع") ? "sum" : null;
            var of = columns.FirstOrDefault(col => Regex.IsMatch(calc, $@"(?<![\w]){Regex.Escape(col.Key)}(?![\w])", RegexOptions.IgnoreCase)) ?? columns.FirstOrDefault(col => calc.Contains(col.LabelAr, StringComparison.Ordinal));
            if (how is null || of is null || rows.Count > 0 && rows.All(r => Number(r.GetValueOrDefault(of.Key)) is null)) return Unclear(c, result, calc);
            calculation = (how, of);
            facts.Insert(0, Figure(rows, how, of));
        }
        if (a[Group] is { } by)
        {
            if (Column(by, columns) is not { } column) return Unclear(c, result, by);
            (rows, columns) = Grouped(rows, column, calculation);
            said.Add(($"حسب {column.LabelAr}", $"By {column.LabelEn.ToLowerInvariant()}"));
        }

        var (leadAr, leadEn) = ((string?)null, (string?)null);
        // "The highest" without saying of what: the first column with figures, or else with dates.
        var sort = a[Sort] ?? (a[Order] is null ? null : columns.FirstOrDefault(col => col.Kind == RecordValueKind.Number)?.Key ?? columns.FirstOrDefault(col => col.Kind == RecordValueKind.Date)?.Key);
        if (sort is not null)
        {
            // After counting, the column itself is gone and its sum or average stands for it. A group without one is ranked by its number of rows.
            if ((Column(sort, columns) ?? (grouped is null || Column(sort, result.Columns) is null ? null : columns.FirstOrDefault(col => col.Key == FigureColumn) ?? columns.First(col => col.Key == CountColumn))) is not { } column) return Unclear(c, result, sort);
            var lowest = a[Order] is { } order && Regex.IsMatch(order, "low|least|old|few|asc|أقل|اقل|أدنى|أقدم", RegexOptions.IgnoreCase) && !order.Contains("desc", StringComparison.OrdinalIgnoreCase);
            rows = Ranked(rows, column, lowest);
            (leadAr, leadEn) = Lead(rows, columns, column, lowest);
            said.Add(($"الترتيب حسب {column.LabelAr}، {(lowest ? "الأدنى" : "الأعلى")} أولًا", $"Sorted by {column.LabelEn.ToLowerInvariant()}, {(lowest ? "lowest" : "highest")} first"));
        }
        if (a[Top] is { } top)
        {
            if (!int.TryParse(new string(top.Where(char.IsAsciiDigit).ToArray()), out var number) || number is < 1 or > 500) return Unclear(c, result, top);
            if (rows.Count > number) said.Add(($"أول {number} من {rows.Count}", $"First {number} of {rows.Count}"));
            rows = rows.Take(number).ToList();
        }

        var (page, total, pageNumber) = RecordArgs.Page(rows, a.Page, pageSize);
        string Scope(string? before, IEnumerable<string> parts) => string.Join(" · ", new[] { before }.Concat(parts).Where(x => !string.IsNullOrEmpty(x)));
        return RecordOutcome.Ok(result with
        {
            Columns = columns, Rows = page, Facts = facts, TotalRows = total, Page = pageNumber, PageSize = pageSize, LeadAr = leadAr, LeadEn = leadEn,
            ScopeAr = Scope(result.ScopeAr, said.Select(s => s.Ar)), ScopeEn = Scope(result.ScopeEn, said.Select(s => s.En)),
            // The links of a tool are those of its first rows, which are other rows now. The link to the page itself stays.
            Links = result.Links.Where(l => !result.Rows.Any(r => r.Values.Contains(l.Label))).ToList()
        });
    }

    private static RecordColumn? Column(string words, IReadOnlyList<RecordColumn> columns) =>
        columns.FirstOrDefault(col => col.Key.Equals(words.Trim(), StringComparison.OrdinalIgnoreCase)) ??
        columns.FirstOrDefault(col => RecordArgs.Key(col.LabelAr) == RecordArgs.Key(words) || RecordArgs.Key(col.LabelEn) == RecordArgs.Key(words));

    private static RecordOutcome Unclear(RecordContext c, RecordResult r, string words) => RecordOutcome.Ask(
        $"لا أستطيع تطبيق «{words}» على {r.TitleAr}. المتاح فيها: {string.Join("، ", r.Columns.Select(x => x.LabelAr))}.",
        $"I cannot apply \"{words}\" to {r.TitleEn}. It has: {string.Join(", ", r.Columns.Select(x => x.LabelEn))}.");

    private static Condition? Read(string text, IReadOnlyList<RecordColumn> columns)
    {
        var match = Regex.Match(text, @"^\s*(?<column>[^<>=!]+?)\s*(?<is>>=|<=|!=|=|>|<)\s*(?<value>.+?)\s*$");
        if (!match.Success || Column(match.Groups["column"].Value, columns) is not { } column) return null;
        var (sign, value) = (match.Groups["is"].Value, match.Groups["value"].Value.Trim('"', '\'', ' '));
        // "greater than" needs a number or a date on the right side.
        return value.Length == 0 || sign is not ("=" or "!=") && Number(value) is null && column.Kind != RecordValueKind.Date ? null : new(column, sign, value);
    }

    private static bool Meets(IReadOnlyDictionary<string, string> row, Condition condition)
    {
        var cell = row.GetValueOrDefault(condition.Column.Key, "");
        if (condition.Is is "=" or "!=")
        {
            var same = Number(cell) is { } left && Number(condition.Value) is { } right ? left == right
                : RecordArgs.Key(cell).Length > 0 && SubjectNames.Holds(cell, condition.Value);
            return same == (condition.Is == "=");
        }
        int order;
        if (condition.Column.Kind == RecordValueKind.Date) { if (cell.Length < 10) return false; order = string.CompareOrdinal(cell[..10], condition.Value); }
        else if (Number(cell) is { } a && Number(condition.Value) is { } b) order = a.CompareTo(b);
        else return false;
        return condition.Is switch { ">" => order > 0, ">=" => order >= 0, "<" => order < 0, _ => order <= 0 };
    }

    /// <summary>The number of a cell. "8 / 10" and "80%" are both 80, so that results with different maximum scores can be compared.</summary>
    internal static decimal? Number(string? cell)
    {
        if (string.IsNullOrWhiteSpace(cell)) return null;
        var parts = cell.Replace("%", "").Split('/');
        decimal? Parse(string text) => decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null;
        return parts.Length switch { 1 => Parse(parts[0]), 2 when Parse(parts[0]) is { } score && Parse(parts[1]) is { } maximum and > 0 => score / maximum * 100, _ => null };
    }

    private static bool Percent(IEnumerable<string> cells) => cells.Any(x => x.Contains('%') || x.Contains('/'));

    private static string Combine(IReadOnlyList<IReadOnlyDictionary<string, string>> rows, string how, string key)
    {
        var cells = rows.Select(r => r.GetValueOrDefault(key, "")).ToList();
        var numbers = cells.Select(Number).OfType<decimal>().ToList();
        if (numbers.Count == 0) return "-";
        if (how == "average") return RecordArgs.Number(Math.Round(numbers.Average(), 1)) + (Percent(cells) ? "%" : "");
        if (!Percent(cells)) return RecordArgs.Number(numbers.Sum());
        // Scores are added as scores: 8 / 10 and 15 / 20 make 23 / 30, never 155 %.
        var scores = cells.Select(x => x.Split('/')).Where(x => x.Length == 2 && Number(x[0]) is not null && Number(x[1]) is not null).ToList();
        return scores.Count == 0 ? "-" : $"{RecordArgs.Number(scores.Sum(x => Number(x[0])!.Value))} / {RecordArgs.Number(scores.Sum(x => Number(x[1])!.Value))}";
    }

    private static RecordFact Figure(IReadOnlyList<IReadOnlyDictionary<string, string>> rows, string how, RecordColumn of) => how == "average"
        ? new("average", $"متوسط {of.LabelAr}", $"Average {of.LabelEn.ToLowerInvariant()}", Combine(rows, how, of.Key))
        : new("sum", $"مجموع {of.LabelAr}", $"Total {of.LabelEn.ToLowerInvariant()}", Combine(rows, how, of.Key));

    private static (List<IReadOnlyDictionary<string, string>> Rows, IReadOnlyList<RecordColumn> Columns) Grouped(List<IReadOnlyDictionary<string, string>> rows, RecordColumn by, (string How, RecordColumn Column)? calculation)
    {
        List<RecordColumn> columns = [by, new(CountColumn, "العدد", "Count", RecordValueKind.Number)];
        if (calculation is { } extra) { var figure = Figure([], extra.How, extra.Column); columns.Add(new(FigureColumn, figure.LabelAr, figure.LabelEn, RecordValueKind.Number)); }
        var groups = rows.GroupBy(r => r.GetValueOrDefault(by.Key) is { Length: > 0 } value ? value : "-").OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.CurrentCulture).Select(g =>
        {
            var row = new Dictionary<string, string> { [by.Key] = g.Key, [CountColumn] = RecordArgs.Number(g.Count()) };
            if (calculation is { } more) row[FigureColumn] = Combine(g.ToList(), more.How, more.Column.Key);
            return (IReadOnlyDictionary<string, string>)row;
        }).ToList();
        return (groups, columns);
    }

    /// <summary>Rows without a value always come last. They are neither the highest nor the lowest.</summary>
    private static List<IReadOnlyDictionary<string, string>> Ranked(List<IReadOnlyDictionary<string, string>> rows, RecordColumn column, bool lowest)
    {
        string Cell(IReadOnlyDictionary<string, string> r) => r.GetValueOrDefault(column.Key, "");
        if (column.Kind == RecordValueKind.Number || rows.Any(r => Number(Cell(r)) is not null) && column.Kind != RecordValueKind.Date)
        {
            var known = rows.Where(r => Number(Cell(r)) is not null);
            return [.. lowest ? known.OrderBy(r => Number(Cell(r))) : known.OrderByDescending(r => Number(Cell(r))), .. rows.Where(r => Number(Cell(r)) is null)];
        }
        var filled = rows.Where(r => Cell(r) is not ("" or "-"));
        return [.. lowest ? filled.OrderBy(Cell, StringComparer.Ordinal) : filled.OrderByDescending(Cell, StringComparer.Ordinal), .. rows.Where(r => Cell(r) is "" or "-")];
    }

    private static (string?, string?) Lead(List<IReadOnlyDictionary<string, string>> rows, IReadOnlyList<RecordColumn> columns, RecordColumn column, bool lowest)
    {
        if (rows.Count == 0 || rows[0].GetValueOrDefault(column.Key, "") is not { Length: > 0 } best || best == "-" || columns[0].Key == column.Key) return (null, null);
        // "Physics" says nothing when every row is physics, so the first column that tells the rows apart names them.
        var name = columns.FirstOrDefault(x => x.Key != column.Key && x.Kind is RecordValueKind.Text or RecordValueKind.Person && rows.Select(r => r.GetValueOrDefault(x.Key, "")).Distinct().Count() == rows.Count) ?? columns[0];
        // A class is named by two columns, its grade and its letter: neither of them alone says which class it is.
        var pair = columns.Where(x => x.Key != column.Key && x.Kind is RecordValueKind.Text or RecordValueKind.Person).Take(2).ToList();
        string Name(IReadOnlyDictionary<string, string> r) => string.Join(' ', pair.Select(x => r.GetValueOrDefault(x.Key, "")));
        var both = pair.Count == 2 && rows.Select(r => r.GetValueOrDefault(name.Key, "")).Distinct().Count() < rows.Count && rows.Select(Name).Distinct().Count() == rows.Count;
        var same = rows.TakeWhile(r => r.GetValueOrDefault(column.Key, "") == best || Number(r.GetValueOrDefault(column.Key)) is { } n && n == Number(best)).Select(r => both ? Name(r) : r.GetValueOrDefault(name.Key, "")).ToList();
        var date = column.Kind == RecordValueKind.Date;
        var names = same.Take(3).ToList();
        return ($"{(date ? lowest ? "الأقدم" : "الأحدث" : lowest ? "الأدنى" : "الأعلى")} في {column.LabelAr}: {string.Join("، ", names)}{(same.Count > 3 ? $" و{same.Count - 3} غيرهم" : "")} ({best}).",
            $"{(date ? lowest ? "Earliest" : "Latest" : lowest ? "Lowest" : "Highest")} by {column.LabelEn.ToLowerInvariant()}: {string.Join(", ", names)}{(same.Count > 3 ? $" and {same.Count - 3} more" : "")} ({best}).");
    }
}
