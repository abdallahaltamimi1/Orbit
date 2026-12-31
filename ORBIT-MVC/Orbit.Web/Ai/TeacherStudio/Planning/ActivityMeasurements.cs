using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Rag;
using Orbit.Ai.Text;

namespace Orbit.Web.Ai.TeacherStudio.Planning;

/// <summary>
/// Something an activity changes, measures or keeps the same. Id is given by ORBIT from its role and its place: IV1 (independent), DV1 (dependent),
/// CV1 (controlled). Unit is null when none is written.
/// </summary>
public sealed record ActivityQuantity(string Id, string Name, string? Unit)
{
    public const string Independent = "IV", Dependent = "DV", Controlled = "CV";
    public bool IsRecorded => !Id.StartsWith(Controlled, StringComparison.Ordinal);
}

/// <summary>A column of the results table and the id of the variable it is for. QuantityId is null for a column that only helps, such as a first reading.</summary>
public sealed record MeasurementColumn(string Name, string? Unit, string? QuantityId);

/// <summary>
/// Which column of a results table holds which variable of the activity. Found by comparing names and units, so it is the same for a generated and an edited
/// activity and nothing about it is stored. It knows no subject. It adds empty columns and units, never a value.
/// </summary>
public sealed partial class ActivityMeasurements
{
    public IReadOnlyList<ActivityQuantity> Quantities { get; }
    public IReadOnlyList<MeasurementColumn> Columns { get; }

    /// <summary>The variables that have to be written down and have no column.</summary>
    public IReadOnlyList<ActivityQuantity> WithoutColumn => Quantities.Where(x => x.IsRecorded && Columns.All(y => y.QuantityId != x.Id)).ToList();

    /// <summary>Columns whose unit cannot belong to their variable, such as a length in newtons.</summary>
    public IReadOnlyList<(MeasurementColumn Column, ActivityQuantity Quantity)> WrongUnits =>
        Columns.Select(x => (Column: x, Quantity: Quantities.FirstOrDefault(y => y.Id == x.QuantityId))).Where(x => x.Quantity is not null && OtherKind(x.Column.Unit, x.Quantity.Unit)).Select(x => (x.Column, x.Quantity!)).ToList();

    private ActivityMeasurements(IReadOnlyList<ActivityQuantity> quantities, IReadOnlyList<MeasurementColumn> columns) => (Quantities, Columns) = (quantities, columns);

    /// <param name="columns">Name and unit of every column. A unit may also stand in brackets after the name.</param>
    public static ActivityMeasurements Of(IReadOnlyList<string> independent, IReadOnlyList<string> dependent, IReadOnlyList<string> controlled, IEnumerable<(string Name, string? Unit)> columns)
    {
        static IEnumerable<ActivityQuantity> Role(string role, IReadOnlyList<string> names) => names.Select(Parts).Select((x, i) => new ActivityQuantity($"{role}{i + 1}", x.Name, x.Unit));
        List<ActivityQuantity> all = [.. Role(ActivityQuantity.Independent, independent), .. Role(ActivityQuantity.Dependent, dependent), .. Role(ActivityQuantity.Controlled, controlled)];
        var recorded = all.Where(x => x.IsRecorded).ToList();
        // «النابض» in «الثقل المعلق بالنابض» and «استطالة النابض» tells nothing about which of the two a column is for.
        var words = recorded.ToDictionary(x => x.Id, x =>
        {
            var own = Terms(x.Name);
            var others = recorded.Where(y => y.Id != x.Id).SelectMany(y => Terms(y.Name)).ToList();
            var only = own.Where(y => !others.Any(z => SourceSupport.StemsMatch(y, z))).ToList();
            return only.Count > 0 ? only : own;
        });
        var read = columns.Select(x => x.Unit is { Length: > 0 } ? (x.Name, x.Unit) : Parts(x.Name)).ToList();
        var linked = read.Select(x =>
        {
            var said = Terms(Core(x.Name));
            // Most shared words first: "volume of the body" is for the volume of the body, not for the kind of body.
            var best = recorded.Select(y => (Quantity: y, Shared: words[y.Id].Count(z => said.Any(w => SourceSupport.StemsMatch(z, w))))).Where(y => y.Shared > 0).OrderByDescending(y => y.Shared).FirstOrDefault();
            return new MeasurementColumn(x.Name, x.Unit, best.Quantity?.Id);
        }).ToList();
        // A column with another name for the variable ("height" for "growth (cm)"): only when the unit leaves one column and one variable.
        foreach (var quantity in recorded.Where(x => x.Unit is not null && linked.All(y => y.QuantityId != x.Id)))
            if (linked.Where(x => x.QuantityId is null && SameKind(x.Unit, quantity.Unit)).ToList() is [var column] && recorded.Count(x => SameKind(x.Unit, quantity.Unit)) == 1)
                linked[linked.IndexOf(column)] = column with { QuantityId = quantity.Id };
        return new(all, linked);
    }

    /// <summary>
    /// The columns with an empty one for every variable that had none (what is changed first, what is measured last) and with the unit of the variable where a
    /// column names none. The columns as they were when more than <paramref name="most"/> would be needed: then the gap is reported and not hidden.
    /// </summary>
    public IReadOnlyList<MeasurementColumn> Completed(int most)
    {
        var missing = WithoutColumn.Where(x => LessonTeachingText.IsColumn(x.Name)).ToList();
        IEnumerable<MeasurementColumn> New(string role) => missing.Where(x => x.Id.StartsWith(role, StringComparison.Ordinal)).Select(x => new MeasurementColumn(x.Name, x.Unit, x.Id));
        var columns = Columns.Select(x => x.Unit is null && Quantities.FirstOrDefault(y => y.Id == x.QuantityId)?.Unit is { } unit ? x with { Unit = unit } : x).ToList();
        return columns.Count + missing.Count > most ? columns : [.. New(ActivityQuantity.Independent), .. columns, .. New(ActivityQuantity.Dependent)];
    }

    /// <summary>What the steps tell students to measure and no column can hold: "measure the temperature" with a table of lengths.</summary>
    public IReadOnlyList<string> MeasuredWithoutColumn(IEnumerable<string> steps)
    {
        var found = new List<string>();
        // What is kept the same needs no column, and a variable without one is already named by WithoutColumn.
        var known = Columns.Select(x => x.Name).Concat(Quantities.Select(x => x.Name)).SelectMany(Terms).ToList();
        foreach (var step in steps.Select(ArabicText.Normalize))
            foreach (Match match in Taking().Matches(step))
            {
                var what = Core(match.Groups["what"].Value).Trim();
                if (what.Length == 0 || Once().IsMatch(match.Value)) continue;
                // «زن الجسم» measures a mass and names a body.
                if (match.Groups["weigh"].Success) { if (!Columns.Any(x => Mass().IsMatch(ArabicText.Normalize(x.Name)) || SameKind(x.Unit, "g") || SameKind(x.Unit, "N"))) found.Add(what); continue; }
                // Only the quantity itself, the first word that says something: "length" in "the length of the spring".
                if (Terms(what) is not [var quantity, ..] || General.Any(x => SourceSupport.StemsMatch(quantity, ArabicText.Stem(x)))) continue;
                if (!known.Any(x => SourceSupport.StemsMatch(x, quantity))) found.Add(what);
            }
        return found.Distinct().ToList();
    }

    // ---- Names and units -------------------------------------------------------------------------------------------------------------------------

    // Words that name no quantity by themselves.
    private static readonly string[] General = ["نتائج", "نتيجه", "قراءه", "قراءات", "ملاحظات", "بيانات", "قياسات", "قيم", "قيمه", "جدول", "result", "results", "reading", "readings", "observation", "observations", "data", "measurement", "measurements", "value", "values", "table", "time", "times"];
    private static readonly string[] Vague = ["نوع", "مقدار", "قيمه", "عدد", "تغير", "تغيير", "اختلاف", "type", "kind", "size", "amount", "value", "number", "change"];

    // "after", "before", "at": what follows says when it was measured, not what.
    [GeneratedRegex(@"(?<!\p{L})(?:بعد|قبل|عند|عندما|خلال|اثناء|بواسطه|باستخدام|في|كل|after|before|when|while|at|during|using|with|in|for|every|each)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Circumstance();
    [GeneratedRegex(@"^(?<name>.+?)\s*\((?<unit>[^()]{1,20})\)$")] private static partial Regex WithUnit();
    [GeneratedRegex(@"(?<!\p{L})(?:[وف]?(?:قس|قيسوا|نقيس|يقيس\p{L}*)|measures?|(?<weigh>[وف]?(?:زن|زنوا|نزن|weigh)))\s+(?<what>[^.,،؛;:]+)", RegexOptions.IgnoreCase)] private static partial Regex Taking();
    [GeneratedRegex(@"(?<!\p{L})(?:ال)?(?:اصلي|اصليه|ابتدائي|ابتدائيه|ابتدايي|ابتداييه|اولي|اوليه|original|initial|starting)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Once();
    [GeneratedRegex(@"(?<!\p{L})(?:ال)?(?:كتل|وزن|ثقل)\p{L}*|\b(?:mass|weight|load)", RegexOptions.IgnoreCase)] private static partial Regex Mass();

    private static (string Name, string? Unit) Parts(string text)
    {
        var plain = LessonClaimSupport.WithoutMarkers(text).Trim();
        return WithUnit().Match(plain) is { Success: true } x ? (x.Groups["name"].Value, x.Groups["unit"].Value.Trim()) : (plain, null);
    }

    private static List<string> Terms(string text)
    {
        var all = SourceSupport.ContentTerms(text).ToList();
        var own = all.Where(x => !Vague.Any(y => SourceSupport.StemsMatch(x, ArabicText.Stem(y)))).ToList();
        return own.Count > 0 ? own : all;
    }

    /// <summary>The text up to the first circumstance. The whole text when nothing that names a quantity stands before it ("change in length").</summary>
    private static string Core(string text)
    {
        var plain = ArabicText.Normalize(text);
        if (Circumstance().Match(plain) is not { Success: true, Index: > 0 } match) return plain;
        var before = plain[..match.Index];
        return SourceSupport.ContentTerms(before).Any(x => !Vague.Any(y => SourceSupport.StemsMatch(x, ArabicText.Stem(y)))) ? before : plain;
    }

    /// <summary>The unit as ORBIT calculates with it, or null when it does not know it. An unknown unit is never called wrong.</summary>
    private static string? Symbol(string? unit) => unit is { Length: > 0 } && SchoolQuantities.Read("1 " + unit) is [{ Unit.Length: > 0 } one] && one.Index + one.Length == unit.Length + 2 ? one.Unit : null;
    private static bool SameKind(string? a, string? b) => Symbol(a) is { } x && Symbol(b) is { } y && ScientificCalculator.TryConvert(1, x, y, out _);
    private static bool OtherKind(string? a, string? b) => Symbol(a) is { } x && Symbol(b) is { } y && !ScientificCalculator.TryConvert(1, x, y, out _);
}
