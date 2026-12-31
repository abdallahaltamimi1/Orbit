using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;

namespace Orbit.Web.Ai.StudentLearning.Numeric;

/// <summary>A calculation that ORBIT did itself: the result with its unit, the relation, the quantity asked for and the steps.</summary>
/// <param name="Slip">The result of the usual wrong way, or null.</param>
/// <param name="ForgotStart">The slip divides the final speed instead of the change in speed.</param>
public sealed record NumericSolution(double Value, string Unit, string Relation, string Unknown, string Working, double? Slip = null, bool Multiplies = false, bool ForgotStart = false)
{
    public string Answer => NumericText.Show(Value, Unit);
}

/// <summary>
/// Solves the calculation of a question from its own text, without a model. A question is solved only when exactly one school relation has the asked quantity
/// and uses every given number once. In every other case the result is null: ORBIT never guesses, and the question is not used.
/// </summary>
public static partial class NumericProblem
{
    // ---- The quantities and relations ------------------------------------------------------------------------------------------------------

    /// <summary>Key: the name used in the relations. Symbol: what the student reads.</summary>
    private sealed record Quantity(string Key, string Symbol, string Unit);
    private static readonly Dictionary<string, Quantity> Quantities = new Quantity[]
    {
        new("a", "a", "m/s²"), new("dv", "Δv", "m/s"), new("v", "v", "m/s"), new("d", "d", "m"), new("h", "h", "m"), new("t", "t", "s"), new("m", "m", "kg"), new("F", "F", "N"), new("weight", "W", "N"),
        new("g", "g", "m/s²"), new("work", "W", "J"), new("power", "P", "W"), new("kinetic", "KE", "J"), new("potential", "PE", "J"), new("p", "p", "kg·m/s"), new("density", "ρ", "kg/m³"),
        new("volume", "V", "m³"), new("pressure", "P", "Pa"), new("area", "A", "m²"), new("voltage", "V", "V"), new("current", "I", "A"), new("resistance", "R", "Ω"),
        new("frequency", "f", "Hz"), new("wavelength", "λ", "m"), new("period", "T", "s")
    }.ToDictionary(x => x.Key);

    /// <summary>Whole = Coefficient × First × Second. "Text" is the form the student knows; the first four are the relations of TutorCalculation.</summary>
    private sealed record Law(string Text, string Whole, string First, string Second, double Coefficient = 1);
    private static readonly Law[] Laws =
    [
        new("F = m a", "F", "m", "a"), new("W = F d", "work", "F", "d"), new("v = d / t", "d", "v", "t"), new("P = W / t", "work", "power", "t"),
        new("W = m g", "weight", "m", "g"), new("p = m v", "p", "m", "v"), new("ρ = m / V", "m", "density", "volume"), new("P = F / A", "F", "pressure", "area"),
        new("V = I R", "voltage", "current", "resistance"), new("P = V I", "power", "voltage", "current"), new("v = f λ", "v", "frequency", "wavelength")
    ];

    // ---- The words -------------------------------------------------------------------------------------------------------------------------

    /// <summary>Names of the quantities, special ones first: "the rate of change of velocity" is an acceleration and "kinetic energy" is not just energy.</summary>
    private static readonly (string Key, Regex Name)[] Names = new (string, string)[]
    {
        ("a", @"معدل\s+(?:ال)?تغي[يّ]*ر\s+(?:في\s+)?(?:ال)?سرع|rate of change of (?:its |the )?(?:speed|velocity)|تسارع|تباط|accelerat|decelerat"),
        ("dv", @"(?:ال)?تغي[يّ]*ر\s+(?:في\s+)?(?:ال)?سرع|change (?:in|of) (?:its |the )?(?:speed|velocity)"),
        ("potential", @"طاق[ةه]\s+(?:ال)?وضع|potential energy"), ("kinetic", @"(?:ال)?طاق(?:[ةه]|ت\p{L}+)\s+(?:ال)?حركي|kinetic energy"),
        ("p", @"زخم|كمي[ةه]\s+(?:ال)?(?:حرك|تحرك)|momentum"), ("wavelength", @"طول\s+(?:ال)?موج|wavelength"), ("period", @"زمن\s+(?:ال)?دور[يةه]|(?<!\p{L})period"),
        ("voltage", @"(?:ال)?جهد|voltage|potential difference"), ("current", @"(?:ال)?تيار|current"), ("resistance", @"مقاوم[ةه]\p{L}*|مقاومت|resistance"), ("frequency", @"تردد|frequency"),
        ("density", @"كثاف|density"), ("pressure", @"(?:ال)?ضغط|pressure"), ("volume", @"(?<!\p{L})(?:ال)?حجم|volume"), ("area", @"مساح|(?<!\p{L})area"),
        ("v", @"سرع|speed|velocity|how fast"), ("weight", @"(?<!\p{L})(?:ال|و)?وزن|weight"), ("m", @"كتل|(?<!\p{L})mass"), ("F", @"(?<!\p{L})(?:ال)?قو(?:[ةه]|ت\p{L}|ى)|force"),
        ("work", @"شغل|(?<!\p{L})work"), ("power", @"(?<!\p{L})(?:ال)?قدر[ةهت]|(?<!\p{L})power"), ("h", @"ارتفاع|height|how high"),
        ("d", @"مساف|إزاح|ازاح|distance|displacement|how far|كم\s+(?:كيلو)?متر|how many (?:kilo)?met(?:re|er)s"), ("t", @"(?<!\p{L})(?:ال)?(?:زمن|وقت|مدة|مده)|(?<!\p{L})time|how long|كم\s+(?:ثاني|دقيق|ساع)|how many (?:second|minute|hour)")
    }.Select(x => (x.Item1, new Regex(x.Item2, RegexOptions.IgnoreCase | RegexOptions.Compiled))).ToArray();

    [GeneratedRegex(@"(?<!\p{L})(?:و|ف)?(?:ما(?:ذا)?|كم|احسب|أحسب|أوجد|اوجد|جد|حدد|what|how|calculate|find|determine|compute|solve|at what|حل|convert|حو[لّ]+)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Asks();
    // The clause asks for words, not for an amount.
    [GeneratedRegex(@"تعريف|عر[فّ]+(?!\p{L})|وحد[ةه]\s+(?:ال)?قياس|(?:ما|هي|هو)\s+وحد[ةه]|معنى|المقصود|لماذا|سبب|علاق|نوع|اتجاه|قانون|صيغ|رمز|يحدث|سيحدث|كيف|الفرق\s+بين|يعتمد|مثال|defin|mean|unit of|why|reason|relation|type of|kind of|direction|formula|\blaw\b|symbol|happen|difference between|depend|example|how (?:does|do|is|are|will|would|can)", RegexOptions.IgnoreCase)]
    private static partial Regex AsksForWords();

    // Situations in which the numbers alone do not decide the result.
    [GeneratedRegex(@"زاوي[ةه]|مائل|angle|inclin|كفاء|efficien|ضعف|تضاعف|مضاعف|double|twice|triple|half|نصف|المتبقي|remaining|يعود|عاد[ةت]?(?!\p{L})|ذهاب|(?<!\p{L})return|توازي|توالي|parallel|series", RegexOptions.IgnoreCase)] private static partial Regex Undecided();
    [GeneratedRegex(@"احتكاك|مقاوم[ةه]\s+(?:ال)?هواء|friction|air resistance|(?<!\p{L})drag(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Friction();
    [GeneratedRegex(@"(?:بدون|دون|عديم|إهمال|اهمال|مهمل|لا\s+يوجد|without|no|ignor\w*|neglect\w*)\s+(?:\p{L}+\s+){0,2}(?:ال)?(?:احتكاك|مقاوم|friction|air|drag)|frictionless|أملس|املس", RegexOptions.IgnoreCase)] private static partial Regex NoFriction();
    [GeneratedRegex(@"يحمل|تحمل|حمل(?!\p{L})|عمودي|carr(?:y|ies|ied)|perpendicular", RegexOptions.IgnoreCase)] private static partial Regex NotAlongForce();
    [GeneratedRegex(@"تسارع|تباط|accelerat|decelerat|سكون|from rest|at rest", RegexOptions.IgnoreCase)] private static partial Regex SpeedChanges();
    [GeneratedRegex(@"تباط|فرامل|كبح|decelerat|brak|slow", RegexOptions.IgnoreCase)] private static partial Regex Slowing();
    [GeneratedRegex(@"تباط|decelerat", RegexOptions.IgnoreCase)] private static partial Regex Deceleration();
    [GeneratedRegex(@"(?<!\p{L})(?:ال|و)?وزن|weigh", RegexOptions.IgnoreCase)] private static partial Regex WeightWord();
    [GeneratedRegex(@"من\s+(?:وضع\s+|حال[ةه]\s+)?(?:ال)?سكون|from rest|starts? at rest|initially at rest", RegexOptions.IgnoreCase)] private static partial Regex FromRest();
    [GeneratedRegex(@"(?:حتى|إلى\s+أن|الى\s+ان)\s+(?:ت?ي?توقف|ي?ت?سكن)|(?<!\p{L})[فو]?(?:ت|ي)?توقف(?:ت)?(?!\p{L})|to rest|to a stop|(?<!\p{L})stops?(?!\p{L})|until it stops", RegexOptions.IgnoreCase)] private static partial Regex ToStop();
    [GeneratedRegex(@"متعاكس|معاكس|متضاد|عكس|opposite|(?:يمين|right|شرق|east).*(?:يسار|left|غرب|west)|(?:يسار|left|غرب|west).*(?:يمين|right|شرق|east)", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex Opposite();
    [GeneratedRegex(@"الاتجاه\s+نفسه|نفس\s+(?:ال)?اتجاه|same direction", RegexOptions.IgnoreCase)] private static partial Regex SameDirection();
    [GeneratedRegex(@"قمر|مريخ|كوكب|المشتري|moon|mars|planet|jupiter", RegexOptions.IgnoreCase)] private static partial Regex OtherPlanet();
    [GeneratedRegex(@"نهائي|أصبح|اصبح|لتصبح|صارت|بلغ|وصل|تصل|(?<!\p{L})(?:إلى|الى|to)(?!\p{L})|final|reach|becom", RegexOptions.IgnoreCase)] private static partial Regex FinalWord();
    [GeneratedRegex(@"ابتدائي|(?<!\p{L})(?:من|كانت|from|was)(?!\p{L})|initial|start", RegexOptions.IgnoreCase)] private static partial Regex InitialWord();
    [GeneratedRegex(@"\A\s*(?:as (?:its |the )?|for (?:its |the )?|ك?سرعة\s+)?(?<word>initial|final|(?:ال)?ابتدائي[ةه]|(?:ال)?نهائي[ةه])", RegexOptions.IgnoreCase)] private static partial Regex WordAfter();
    [GeneratedRegex(@"(?:بوحدة|بال|(?<!\p{L})in\s+)\s*(?:ال)?(?<unit>[\p{L}]+(?:\s*/\s*[\p{L}]+)?[²³]?(?:\s+(?:لكل|per)\s+\p{L}+²?)?)", RegexOptions.IgnoreCase)] private static partial Regex WantedUnit();
    [GeneratedRegex(@"(?:كم|how many)\s+(?<unit>\p{L}+(?:\s*/\s*\p{L}+)?)|(?:إلى|الى|to|بوحدة|into)\s+(?:ال)?(?<unit>\p{L}+(?:\s*/\s*\p{L}+)?[²³]?)", RegexOptions.IgnoreCase)] private static partial Regex ConversionTarget();
    [GeneratedRegex(@"حو[لّ]+|تحويل|convert|كم\s+\p{L}+\s+في|how many\s+\p{L}+\s+(?:are\s+)?(?:there\s+)?in", RegexOptions.IgnoreCase)] private static partial Regex AsksToConvert();
    [GeneratedRegex(@"[\d(][\d\s.()+\-−×*÷/^]*[\d)]")] private static partial Regex Expression();
    [GeneratedRegex(@"ناتج|احسب|أوجد|اوجد|يساوي|calculate|evaluate|compute|find|what is", RegexOptions.IgnoreCase)] private static partial Regex AsksForResult();

    // ---- Reading a question ----------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Whether the answer of a question is a number that has to be calculated. "What happens to the acceleration when the speed grows from 2 to 6 m/s?" stays a
    /// question in words, unless its own answer states a new amount.
    /// </summary>
    public static bool IsNumeric(string prompt, string expected)
    {
        var plain = NumericText.Plain(prompt);
        var given = NumericText.Read(plain);
        if (given.Count == 0) return false;
        if (AsksForAmount(plain) && (given.Any(x => x.Unit.Length > 0) && (Asked(plain) is not null || AsksToConvert().IsMatch(plain)) || Arithmetic(plain) is not null)) return true;
        // An answer with an amount that the question does not print is the result of a calculation.
        return given.Any(x => x.Unit.Length > 0) && Amounts(expected).Any(x => given.All(y => !SameAmount(x, y)));
    }

    private static bool AsksForAmount(string plain) => Asks().Match(plain) is { Success: true } && !AsksForWords().IsMatch(Clause(plain));

    /// <summary>The part of the question that asks: from its question word to the next comma, condition or the end.</summary>
    private static string Clause(string plain)
    {
        var words = Asks().Matches(plain);
        if (words.Count == 0) return plain;
        var rest = plain[words[^1].Index..];
        var end = Regex.Match(rest, @"[،؛,;]|(?<!\p{L})(?:إذا|اذا|عندما|if|when)(?!\p{L})", RegexOptions.IgnoreCase);
        return end.Success && end.Index > 0 ? rest[..end.Index] : rest;
    }

    /// <summary>The quantity asked for: the first one named after the question word. Null when the question names none.</summary>
    private static string? Asked(string plain)
    {
        var clause = Clause(plain);
        return Names.Select((x, order) => (x.Key, Match: x.Name.Match(clause), order)).Where(x => x.Match.Success).OrderBy(x => x.Match.Index).ThenBy(x => x.order).Select(x => x.Key).FirstOrDefault();
    }

    private static List<Amount> Amounts(string expected) => NumericText.Read(NumericText.Plain(expected)).Where(x => x.Unit.Length > 0).ToList();
    private static bool SameAmount(Amount a, Amount b) => NumericText.Convert(a.Value, a.Unit, b.Unit) is { } value && Math.Abs(value - b.Value) <= 0.02 * Math.Max(Math.Abs(value), Math.Abs(b.Value));

    /// <summary>
    /// The checked solution of a question, or null when ORBIT cannot decide it. An answer of the model that states another amount of the same quantity
    /// also makes it undecided: then one of the two did not read the question rightly.
    /// </summary>
    public static NumericSolution? Solve(string prompt, string? expected = null)
    {
        var solution = SolveText(NumericText.Plain(prompt));
        if (solution is null || expected is null || solution.Unit.Length == 0) return solution;
        var stated = Amounts(expected).Where(x => NumericText.Convert(1, x.Unit, solution.Unit) is not null).ToList();
        return stated.Count == 0 || stated.Any(x => NumericAnswer.Judge(NumericText.Show(x.Value, x.Unit), solution.Answer) == NumericMark.Correct) ? solution : null;
    }

    private static NumericSolution? SolveText(string plain)
    {
        var given = NumericText.Read(plain);
        if (given.Count == 0) return null;
        if (given.All(x => x.Unit.Length == 0)) return Arithmetic(plain);
        // Every number must have a known meaning: "3 boxes" or "20%" could change the result.
        if (given.Any(x => x.Unit is "" or "?")) return null;
        if (AsksToConvert().IsMatch(plain)) return Conversion(plain, given);
        if (Asked(plain) is not { } asked || Undecided().IsMatch(plain) || Friction().IsMatch(plain) && !NoFriction().IsMatch(plain)) return null;
        var solution = SpeedChange(plain, asked, given) ?? Relation(plain, asked, given);
        return solution is null || !double.IsFinite(solution.Value) ? null : InWantedUnit(plain, solution);
    }

    [GeneratedRegex(@"(?<![\p{L}\d.])\d+(?!\d|[.]\d)")] private static partial Regex WholeNumber();

    /// <summary>
    /// The same question with other numbers, so a mistake can be checked again: "from 2 m/s to 6 m/s in 4 s" becomes "from 4 m/s to 12 m/s in 4 s".
    /// All numbers of one quantity grow by the same factor. Only questions that ORBIT can solve, with a new result, are returned.
    /// </summary>
    public static IEnumerable<string> WithOtherNumbers(string prompt)
    {
        var text = SchoolQuantities.AsciiDigits(prompt);
        // Numbers written as words are changed in the text where they are digits.
        if (WholeNumber().Count(text) != NumericText.Read(NumericText.Plain(prompt)).Count) text = NumericText.Plain(prompt);
        var amounts = NumericText.Read(NumericText.Plain(text));
        var numbers = WholeNumber().Matches(text);
        if (Solve(prompt) is not { Unit.Length: > 0 } original || numbers.Count != amounts.Count || amounts.Any(x => x.Value == 0 && amounts.Count == 1)) yield break;
        // The time comes last: «4 ثوانٍ» and "11 ثانية" need different words after the number.
        var units = amounts.Select(x => BaseUnits.FirstOrDefault(unit => NumericText.Convert(1, x.Unit, unit) is not null)).ToList();
        foreach (var unit in units.Distinct().OrderBy(x => x == "s"))
        foreach (var factor in new[] { 2, 3, 5 })
        {
            var at = 0;
            var changed = WholeNumber().Replace(text, match => units[at++] == unit ? (long.Parse(match.Value) * factor).ToString() : match.Value);
            if (Solve(changed) is { } solution && solution.Relation == original.Relation && solution.Unknown == original.Unknown && solution.Answer != original.Answer) yield return changed;
        }
    }

    // ---- Changes of speed: a = Δv / t ------------------------------------------------------------------------------------------------------

    private static NumericSolution? SpeedChange(string plain, string asked, List<Amount> given)
    {
        List<Amount> Of(string unit) => given.Where(x => NumericText.Convert(1, x.Unit, unit) is not null).ToList();
        var (speeds, times, accelerations) = (Of("m/s"), Of("s"), Of("m/s²"));
        if (speeds.Count + times.Count + accelerations.Count != given.Count || times.Count > 1 || accelerations.Count > 1 || Speeds(plain, speeds) is not (var start, var end)) return null;
        var (v1, v2) = (Value(start), Value(end));
        var time = times.Count == 1 ? Base(times[0], "s") : (double?)null;
        var acceleration = accelerations.Count == 1 ? Base(accelerations[0], "m/s²") : (double?)null;
        var steps = Converted(given.Where(x => x != start && x != end).Append(start).Append(end).OfType<Amount>());
        string Speed(double value) => NumericText.Show(value, "m/s");

        if (v1 is { } from && v2 is { } to)
        {
            var change = $"{Speed(to)} − {Speed(from)}";
            if (asked == "a" && time > 0 && acceleration is null)
            {
                var value = (to - from) / time.Value;
                // "What is the deceleration?" asks for its size.
                var size = Deceleration().IsMatch(Clause(plain));
                var slip = from != 0 ? to / time.Value : to * time.Value;
                return new(size ? Math.Abs(value) : value, "m/s²", "a = Δv / t", "a", steps + $"a = (v₂ − v₁) ÷ t = ({change}) ÷ {NumericText.Show(time.Value, "s")} = {NumericText.Show(value, "m/s²")}", slip, ForgotStart: from != 0);
            }
            if (asked == "dv" && acceleration is null) return new(to - from, "m/s", "a = Δv / t", "Δv", steps + $"Δv = v₂ − v₁ = {change} = {Speed(to - from)}");
            if (asked == "t" && time is null && acceleration is { } rate && rate != 0 && (to - from) / rate is > 0 and var seconds)
                return new(seconds, "s", "a = Δv / t", "t", steps + $"t = (v₂ − v₁) ÷ a = ({change}) ÷ {NumericText.Show(rate, "m/s²")} = {NumericText.Show(seconds, "s")}");
            return null;
        }
        if (acceleration is not { } a || time is not { } t || Slowing().IsMatch(plain) && a > 0) return null;
        if (asked == "dv") return new(a * t, "m/s", "a = Δv / t", "Δv", steps + $"Δv = a × t = {NumericText.Show(a, "m/s²")} × {NumericText.Show(t, "s")} = {Speed(a * t)}", a / t, Multiplies: true);
        if (asked == "v" && v1 is { } first && !InitialWord().IsMatch(Clause(plain)))
            return new(first + a * t, "m/s", "a = Δv / t", "v", steps + $"v₂ = v₁ + a × t = {Speed(first)} + {NumericText.Show(a, "m/s²")} × {NumericText.Show(t, "s")} = {Speed(first + a * t)}");
        return null;

        static double? Value(Amount? x) => x is null ? null : Base(x, "m/s");
    }

    /// <summary>
    /// Which speed is the first and which the last. "From 2 m/s to 6 m/s" and "to 6 m/s from 2 m/s" are the same change, so the words in front of each number decide, not the order.
    /// </summary>
    private static (Amount? Start, Amount? End)? Speeds(string plain, List<Amount> speeds)
    {
        var rest = new Amount(0, "m/s", false, 0, 0);
        var (fromRest, toStop) = (FromRest().IsMatch(plain), ToStop().IsMatch(plain));
        if (speeds.Count == 2 && !fromRest && !toStop)
        {
            var (one, two) = (Role(plain, 0, speeds[0]), Role(plain, speeds[0].End, speeds[1]));
            if (one == 0 && two == 0 || one * two > 0) return null;
            return one < 0 || two > 0 ? (speeds[0], speeds[1]) : (speeds[1], speeds[0]);
        }
        if (fromRest && toStop || speeds.Count > 1) return null;
        if (speeds.Count == 0) return (fromRest ? rest : null, toStop ? rest : null);
        if (fromRest) return (rest, speeds[0]);
        if (toStop) return (speeds[0], rest);
        return Role(plain, 0, speeds[0]) > 0 ? null : (speeds[0], null);
    }

    /// <summary>-1 for the initial speed, 1 for the final one, 0 when the text does not say.</summary>
    private static int Role(string plain, int from, Amount speed)
    {
        if (WordAfter().Match(plain[speed.End..]) is { Success: true } after) return InitialWord().IsMatch(after.Value) ? -1 : 1;
        var before = plain[from..speed.Index];
        // "2 m/s initial velocity and ...": this word belongs to the number before it.
        if (WordAfter().Match(before) is { Success: true } other) before = before[other.Length..];
        var (first, last) = (InitialWord().Matches(before).LastOrDefault()?.Index ?? -1, FinalWord().Matches(before).LastOrDefault()?.Index ?? -1);
        return first == last ? 0 : first > last ? -1 : 1;
    }

    // ---- Relations of three quantities -----------------------------------------------------------------------------------------------------

    private static NumericSolution? Relation(string plain, string asked, List<Amount> all)
    {
        if (asked == "work" && NotAlongForce().IsMatch(plain) || FromRest().IsMatch(plain) || ToStop().IsMatch(plain)) return null;
        var steps = "";
        var given = all;
        var forces = given.Where(x => NumericText.Convert(1, x.Unit, "N") is not null).ToList();
        if (forces.Count == 2)
        {
            // Two forces on one body: the net force is their difference or their sum.
            if (Opposite().IsMatch(plain) == SameDirection().IsMatch(plain)) return null;
            var (one, two) = (forces.Max(x => Base(x, "N")), forces.Min(x => Base(x, "N")));
            var opposite = Opposite().IsMatch(plain);
            var net = opposite ? one - two : one + two;
            steps = Converted(forces) + $"F = {NumericText.Show(one, "N")} {(opposite ? "−" : "+")} {NumericText.Show(two, "N")} = {NumericText.Show(net, "N")}";
            given = given.Except(forces).Append(new Amount(net, "N", false, 0, 0)).ToList();
            if (asked == "F" && given.Count == 1) return new(net, "N", "ΣF", "F", steps, opposite ? one + two : one - two);
            steps += "\n";
        }
        if (asked == "frequency" && given is [var once] && NumericText.Convert(1, once.Unit, "s") is not null) return Inverse("frequency", "f = 1 / T", Base(once, "s"), "T", "s", "Hz");
        if (asked == "period" && given is [var often] && NumericText.Convert(1, often.Unit, "Hz") is not null) return Inverse("period", "T = 1 / f", Base(often, "Hz"), "f", "Hz", "s");
        if (asked == "kinetic") return Kinetic(given);
        // Near the surface of the Earth g is known: the mass alone is enough.
        if (asked is "weight" or "potential" && !OtherPlanet().IsMatch(plain) && given.All(x => NumericText.Convert(1, x.Unit, "m/s²") is null)) given = [.. given, new Amount(9.8, "m/s²", false, 0, 0)];
        if (asked == "potential") return Potential(given);

        var found = Laws.Select(law => Apply(law, plain, asked, given, steps)).OfType<NumericSolution>().ToList();
        return found is [var only] ? only : null;
    }

    private static NumericSolution? Apply(Law law, string plain, string asked, List<Amount> given, string steps)
    {
        string[] parts = [law.Whole, law.First, law.Second];
        if (!parts.Contains(asked) || given.Count != 2) return null;
        var others = parts.Where(x => x != asked).ToArray();
        // F = m a and W = m g use the same units. The weight is meant only when the question names it.
        if (asked != "weight" && WeightWord().IsMatch(plain) ? law.Text == "F = m a" : law.Text == "W = m g" && asked != "weight") return null;
        // Which number is which quantity follows from its unit.
        var (one, two) = Fits(given[0], others[0]) && Fits(given[1], others[1]) ? (given[0], given[1]) : Fits(given[1], others[0]) && Fits(given[0], others[1]) ? (given[1], given[0]) : (null, null);
        if (one is null || two is null) return null;
        // A constant speed is needed for d = v × t.
        if (law.Text == "v = d / t" && SpeedChanges().IsMatch(plain)) return null;

        var multiply = asked == law.Whole;
        var unit = UsualUnit(asked, multiply, one.Unit, two.Unit);
        double x, y;
        string shownOne, shownTwo;
        if (unit is not null) (x, y, shownOne, shownTwo) = (one.Value, two.Value, NumericText.Show(one.Value, one.Unit), NumericText.Show(two.Value, two.Unit));
        else
        {
            // Mixed units: first everything in the basic units.
            unit = Quantities[asked].Unit;
            steps += Converted(given);
            (x, y) = (Base(one, Quantities[others[0]].Unit), Base(two, Quantities[others[1]].Unit));
            (shownOne, shownTwo) = (NumericText.Show(x, Quantities[others[0]].Unit), NumericText.Show(y, Quantities[others[1]].Unit));
        }
        if (!multiply && y == 0) return null;
        var result = multiply ? x * y : x / y;
        var sign = multiply ? "×" : "÷";
        var symbol = Quantities[asked].Symbol;
        var working = $"{symbol} = {Quantities[others[0]].Symbol} {sign} {Quantities[others[1]].Symbol} = {shownOne} {sign} {shownTwo} = {NumericText.Show(result, unit)}";
        return new(result, unit, law.Text, symbol, steps + working, multiply ? y == 0 ? null : x / y : x * y, Multiplies: multiply);
    }

    private static bool Fits(Amount amount, string key) => NumericText.Convert(1, amount.Unit, Quantities[key].Unit) is not null;

    /// <summary>
    /// The unit of the result when the given units already belong together: km and h give km/h, g and cm³ give g/cm³. Null: the basic units are used.
    /// </summary>
    private static string? UsualUnit(string asked, bool multiply, string one, string two)
    {
        if (!multiply) return asked is "v" or "density" && $"{one}/{two}" is "km/h" or "cm/s" or "km/s" or "g/cm³" ? $"{one}/{two}" : two.Split('/') is [var top, _] && top == one ? two.Split('/')[1] : null;
        return one.Split('/') is [var whole, var per] && per == two && asked is "d" or "m" ? whole : two.Split('/') is [var other, var each] && each == one && asked is "d" or "m" ? other : null;
    }

    private static NumericSolution Inverse(string asked, string text, double value, string symbol, string unit, string result) =>
        new(1 / value, result, text, Quantities[asked].Symbol, $"{Quantities[asked].Symbol} = 1 ÷ {symbol} = 1 ÷ {NumericText.Show(value, unit)} = {NumericText.Show(1 / value, result)}");

    private static NumericSolution? Kinetic(List<Amount> given)
    {
        if (given.Count != 2 || given.FirstOrDefault(x => Fits(x, "m")) is not { } mass || given.FirstOrDefault(x => Fits(x, "v")) is not { } speed) return null;
        var (m, v) = (Base(mass, "kg"), Base(speed, "m/s"));
        var result = 0.5 * m * v * v;
        return new(result, "J", "KE = ½ m v²", "KE", Converted(given) + $"KE = ½ × m × v² = ½ × {NumericText.Show(m, "kg")} × ({NumericText.Show(v, "m/s")})² = {NumericText.Show(result, "J")}", m * v * v, Multiplies: true);
    }

    private static NumericSolution? Potential(List<Amount> given)
    {
        if (given.Count != 3 || given.FirstOrDefault(x => Fits(x, "m")) is not { } mass || given.FirstOrDefault(x => Fits(x, "g")) is not { } gravity || given.FirstOrDefault(x => Fits(x, "h")) is not { } height) return null;
        var (m, g, h) = (Base(mass, "kg"), Base(gravity, "m/s²"), Base(height, "m"));
        return new(m * g * h, "J", "PE = m g h", "PE", Converted(given) + $"PE = m × g × h = {NumericText.Show(m, "kg")} × {NumericText.Show(g, "m/s²")} × {NumericText.Show(h, "m")} = {NumericText.Show(m * g * h, "J")}", m * h, Multiplies: true);
    }

    // ---- Units -----------------------------------------------------------------------------------------------------------------------------

    private static readonly string[] BaseUnits = [.. Quantities.Values.Select(x => x.Unit).Distinct()];
    private static double Base(Amount amount, string unit) => NumericText.Convert(amount.Value, amount.Unit, unit) ?? double.NaN;

    /// <summary>One line for every given number that is not in a basic unit: "72 km/h = 20 m/s".</summary>
    private static string Converted(IEnumerable<Amount> given) => string.Concat(given.Where(x => !BaseUnits.Contains(x.Unit)).Distinct()
        .Select(x => (x, Unit: BaseUnits.FirstOrDefault(unit => NumericText.Convert(1, x.Unit, unit) is not null))).Where(x => x.Unit is not null)
        .Select(x => $"{NumericText.Show(x.x.Value, x.x.Unit)} = {NumericText.Show(Base(x.x, x.Unit!), x.Unit!)}\n"));

    /// <summary>The result in the unit that the question names ("in km/h", «بالمتر»).</summary>
    private static NumericSolution InWantedUnit(string plain, NumericSolution solution)
    {
        foreach (Match match in WantedUnit().Matches(plain[(Asks().Matches(plain).LastOrDefault()?.Index ?? 0)..]))
        {
            if (Unit(match.Groups["unit"].Value) is not { } unit || unit == solution.Unit || NumericText.Convert(solution.Value, solution.Unit, unit) is not { } value) continue;
            return solution with { Value = value, Unit = unit, Working = $"{solution.Working}\n{solution.Answer} = {NumericText.Show(value, unit)}", Slip = solution.Slip is { } slip ? NumericText.Convert(slip, solution.Unit, unit) : null };
        }
        return solution;
    }

    private static string? Unit(string written) => SchoolQuantities.Read("1 " + written) is [{ Unit.Length: > 0 } one] ? one.Unit : null;

    private static NumericSolution? Conversion(string plain, List<Amount> given)
    {
        if (given is not [var amount]) return null;
        var units = ConversionTarget().Matches(plain).Select(x => Unit(x.Groups["unit"].Value)).OfType<string>().Where(x => x != amount.Unit).Distinct().ToList();
        if (units is not [var unit] || NumericText.Convert(amount.Value, amount.Unit, unit) is not { } value) return null;
        return new(value, unit, "unit conversion", "", $"{NumericText.Show(amount.Value, amount.Unit)} = {NumericText.Show(value, unit)}");
    }

    // ---- Numbers without units -------------------------------------------------------------------------------------------------------------

    /// <summary>"What is 3 + 4 × 2?" and "Solve 2x + 3 = 7". Only when every number of the question belongs to the one expression.</summary>
    private static NumericSolution? Arithmetic(string plain)
    {
        var numbers = NumericText.Read(plain).Count;
        if (AlgebraicEquation.Find(plain) is [{ Unknown: { } unknown } equation] && equation.Solutions() is [var root])
        {
            if (NumericText.Read(equation.Text).Count < numbers) return null;
            var value = (double)root.Top / (double)root.Bottom;
            var steps = "";
            if (equation.Parts is (var coefficient, var constant) && !coefficient.IsZero)
            {
                var right = equation.SideAt(root);
                steps = $"{coefficient}{unknown} = {right} − ({constant}) = {right - constant}\n{unknown} = {right - constant} ÷ {coefficient} = ";
            }
            else steps = $"{unknown} = ";
            return new(value, "", "equation", unknown.ToString(), $"{equation.Text}\n{steps}{NumericText.Show(value)}");
        }
        if (!AsksForResult().IsMatch(plain)) return null;
        var found = Expression().Matches(plain).Where(x => x.Value.Any(c => "+-−×*÷/^".Contains(c))).ToList();
        if (found is not [var expression] || NumericText.Read(expression.Value).Count < numbers || !ScientificCalculator.TryEvaluate(expression.Value, out var result)) return null;
        return new((double)result, "", "arithmetic", "", $"{expression.Value.Trim()} = {NumericText.Show((double)result)}");
    }
}
