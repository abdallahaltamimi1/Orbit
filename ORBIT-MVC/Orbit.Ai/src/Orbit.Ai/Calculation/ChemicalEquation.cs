using System.Text.RegularExpressions;

namespace Orbit.Ai.Calculation;

/// <summary>A chemical formula with its coefficient: "2Ca(OH)2" is 2 units of Ca 1, O 2, H 2.</summary>
public sealed record ChemicalFormula(int Coefficient, string Formula, IReadOnlyDictionary<string, int> Atoms, int Charge)
{
    private static readonly HashSet<string> Elements = [.. ("H He Li Be B C N O F Ne Na Mg Al Si P S Cl Ar K Ca Sc Ti V Cr Mn Fe Co Ni Cu Zn Ga Ge As Se Br Kr Rb Sr Y Zr Nb Mo Tc Ru Rh Pd Ag Cd In Sn Sb Te I Xe " +
        "Cs Ba La Ce Pr Nd Pm Sm Eu Gd Tb Dy Ho Er Tm Yb Lu Hf Ta W Re Os Ir Pt Au Hg Tl Pb Bi Po At Rn Fr Ra Ac Th Pa U Np Pu").Split(' ')];

    /// <summary>One formula, or null when a letter is no element: "H2O", "3 CO₂(g)", "SO4^2-".</summary>
    public static ChemicalFormula? Read(string text)
    {
        var plain = Regex.Replace(Digits(text).Replace(" ", ""), @"\((?:s|l|g|aq)\)$", "");
        if (Regex.Match(plain, @"^(?<count>\d{0,3})(?<formula>[A-Z][A-Za-z0-9()]*)(?:\^?(?<charge>\d?[+-]))?$") is not { Success: true } match) return null;
        var (formula, at) = (match.Groups["formula"].Value, 0);
        // "Fe3+" is read as the ion, never as three atoms of iron.
        if (match.Groups["charge"].Success && !text.Contains('^') && char.IsAsciiDigit(formula[^1])) return null;
        var atoms = Group(0);
        if (atoms is null || at != formula.Length) return null;
        var charge = match.Groups["charge"].Value is { Length: > 0 } sign ? (sign.Length == 2 ? sign[0] - '0' : 1) * (sign[^1] == '-' ? -1 : 1) : 0;
        return match.Groups["count"].Value is var count && count == "0" ? null : new(count.Length == 0 ? 1 : int.Parse(count), formula, atoms, charge);

        Dictionary<string, int>? Group(int depth)
        {
            var found = new Dictionary<string, int>();
            while (at < formula.Length && formula[at] != ')')
            {
                Dictionary<string, int>? part;
                if (formula[at] == '(')
                {
                    at++;
                    part = Group(depth + 1);
                    if (part is null || at >= formula.Length || formula[at++] != ')') return null;
                }
                else
                {
                    if (!char.IsAsciiLetterUpper(formula[at])) return null;
                    var symbol = at + 1 < formula.Length && char.IsAsciiLetterLower(formula[at + 1]) ? formula.Substring(at, 2) : formula.Substring(at, 1);
                    if (!Elements.Contains(symbol)) return null;
                    at += symbol.Length;
                    part = new() { [symbol] = 1 };
                }
                var from = at;
                while (at < formula.Length && char.IsAsciiDigit(formula[at])) at++;
                var times = from == at ? 1 : at - from <= 3 && formula[from] != '0' ? int.Parse(formula[from..at]) : 0;
                if (times == 0) return null;
                foreach (var (symbol, count) in part) found[symbol] = found.GetValueOrDefault(symbol) + count * times;
            }
            return found.Count == 0 || depth == 0 && at < formula.Length ? null : found;
        }
    }

    /// <summary>Subscripts and Arabic digits as ASCII digits, superscript charges after "^". Every other character stays.</summary>
    internal static string Digits(string text) => Regex.Replace(SchoolQuantities.AsciiDigits(text), "[₀-₉⁰¹²³⁴-⁹⁺⁻−]+", x =>
    {
        var plain = string.Concat(x.Value.Select(c => c is >= '₀' and <= '₉' ? (char)('0' + c - '₀') : c switch { '⁺' => '+', '⁻' or '−' => '-', _ => "⁰¹²³⁴⁵⁶⁷⁸⁹".IndexOf(c) is >= 0 and var i ? (char)('0' + i) : c }));
        return x.Value.Any(c => c is '⁺' or '⁻') ? "^" + plain : plain;
    });
}

/// <summary>
/// A chemical equation read from a text. Whether it is balanced is counting, so ORBIT counts: every element, and the charge, must be the same on both sides.
/// That a reaction really happens cannot be counted. It has to be printed in the source (<see cref="SameReaction"/>).
/// </summary>
public sealed partial record ChemicalEquation(IReadOnlyList<ChemicalFormula> Left, IReadOnlyList<ChemicalFormula> Right, string Text)
{
    private const string OneFormula = @"\d{0,3}\s?[A-Z][A-Za-z0-9()₀-₉^⁰¹²³⁴-⁹⁺⁻]*(?:\((?:s|l|g|aq)\))?";
    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?<left>" + OneFormula + @"(?:\s*\+\s*" + OneFormula + @")*)\s*(?:→|⟶|⟹|->|=>|⇌|⇄|=)\s*(?<right>" + OneFormula + @"(?:\s*\+\s*" + OneFormula + @")*)(?![\p{L}\p{N}])")]
    private static partial Regex Equation();
    [GeneratedRegex(@"(?<![\p{L}\p{N}])" + OneFormula + @"(?![\p{L}\p{N}])")] private static partial Regex Formula();

    /// <summary>The chemical equations of a text. "A → B", a food chain and "F = ma" are not among them.</summary>
    public static IReadOnlyList<ChemicalEquation> Find(string text)
    {
        var found = new List<ChemicalEquation>();
        foreach (Match match in Equation().Matches(SchoolQuantities.AsciiDigits(text)))
        {
            static List<ChemicalFormula?> Side(string side) => Regex.Split(side, @"\s*\+\s*").Select(ChemicalFormula.Read).ToList();
            var (left, right) = (Side(match.Groups["left"].Value), Side(match.Groups["right"].Value));
            if (left.Contains(null) || right.Contains(null)) continue;
            // "V = IR" has letters of elements too. Something must show that these are substances: an arrow or a number, and a compound, a molecule or an ion.
            var all = left.Concat(right).ToList();
            if (!all.Any(x => x!.Atoms.Values.Sum() > 1 || x.Charge != 0) || match.Value.Contains('=') && !match.Value.Contains("=>") && !all.Any(x => x!.Formula.Any(char.IsAsciiDigit))) continue;
            found.Add(new(left!, right!, match.Value.Trim()));
        }
        return found;
    }

    /// <summary>The formulas of a text that are certainly substances: more than one atom, and a number or a small letter in them ("H2O", "NaCl").</summary>
    public static IReadOnlyList<ChemicalFormula> Formulas(string text) => Formula().Matches(ChemicalFormula.Digits(text)).Select(x => ChemicalFormula.Read(x.Value))
        .Where(x => x is not null && x.Atoms.Values.Sum() > 1 && (x.Formula.Any(char.IsAsciiDigit) || x.Atoms.Count > 1 && x.Formula.Any(char.IsAsciiLetterLower))).Select(x => x!).ToList();

    public bool IsBalanced => Count(Left).OrderBy(x => x.Key).SequenceEqual(Count(Right).OrderBy(x => x.Key)) && Charge(Left) == Charge(Right);

    /// <summary>Balanced with the smallest whole numbers, as a school answer is written.</summary>
    public bool IsReduced => Left.Concat(Right).Select(x => x.Coefficient).Aggregate(Divisor) == 1;

    /// <summary>The same substances on the same sides, whatever the coefficients are.</summary>
    public bool SameReaction(ChemicalEquation other) => Names(Left).SetEquals(Names(other.Left)) && Names(Right).SetEquals(Names(other.Right));

    private static HashSet<string> Names(IReadOnlyList<ChemicalFormula> side) => [.. side.Select(x => x.Formula + x.Charge)];
    private static Dictionary<string, int> Count(IReadOnlyList<ChemicalFormula> side) =>
        side.SelectMany(x => x.Atoms.Select(y => (y.Key, Count: y.Value * x.Coefficient))).GroupBy(x => x.Key).ToDictionary(x => x.Key, x => x.Sum(y => y.Count));
    private static int Charge(IReadOnlyList<ChemicalFormula> side) => side.Sum(x => x.Charge * x.Coefficient);
    private static int Divisor(int a, int b) => b == 0 ? a : Divisor(b, a % b);
}
