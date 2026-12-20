using System.Text.RegularExpressions;

namespace Orbit.Ai.Rag;

/// <summary>
/// Decides whether two formulas are the SAME relationship written differently, for the simple product/quotient formulas of school
/// science ("F = m a", "a = F / m", "Fg = m g", "P = W / t", "KE = 1/2 m v²").
///
/// Why: the verifier accepted a formula only when the textbook printed exactly the same text, so a correct rearrangement such as
/// "a = F / m" (the book prints "F = ma") was refused. Rearranging does not change a formula's meaning, so accepting an exact
/// algebraic equivalent does not weaken the check: a wrong formula ("F = m / a", "P = W × t") is still never equivalent.
///
/// How: each side is read as a coefficient times symbols raised to powers. Moving everything to one side gives one "monomial"
/// (for example F = m a  ->  F¹ m⁻¹ a⁻¹ = 1). Two formulas are equivalent when their monomials are equal, or one is the inverse of
/// the other (a = F / m  ->  a¹ F⁻¹ m¹ = 1, the inverse of the first).
///
/// Anything it cannot read with certainty - sums and differences (v = u + a t), brackets, functions (sin, cos), two or more
/// symbols after "/" without brackets ("a / b c" is ambiguous) - returns null, and the caller keeps its exact-text rule.
/// Symbols are compared case-sensitively (m is mass, M may be another quantity).
/// </summary>
public static class FormulaEquivalence
{
    /// <summary>One side moved to the other: coefficient × Π symbol^power = 1.</summary>
    private sealed record Monomial(decimal Coefficient, SortedDictionary<string, int> Powers);

    // Functions and words that are not product symbols: a formula containing one is not read.
    private static readonly HashSet<string> Functions = new(StringComparer.OrdinalIgnoreCase) { "sin", "cos", "tan", "log", "ln", "exp", "sqrt" };

    // An atom: a number (2, 0.5, ½), Δ with a letter (Δt), a capital with letters/digits (F, Fg, WF, KE, F1), or lower-case letters
    // with an optional digit (m, ma, v0). Then an optional power (², ³, ^2, ^-1, ⁻¹). Digits are 0-9 only: "²" is a power, not part of a name.
    private static readonly Regex Atom = new(
        @"\G\s*(?:(?<num>\d+(?:[.,]\d+)?|½|¼)|(?<sym>Δ\p{L}[\p{L}0-9]?|\p{Lu}[\p{L}0-9]{0,7}|\p{Ll}{1,3}[0-9]?))(?<pow>\^\s*-?\d|²|³|⁻¹|⁻²)?\s*",
        RegexOptions.Compiled);

    /// <summary>
    /// True when <paramref name="candidate"/> is algebraically the same product/quotient relationship as <paramref name="reference"/>;
    /// false when both are readable and different; null when either one cannot be read (the caller then decides by exact text).
    /// </summary>
    public static bool? Equivalent(string candidate, string reference)
    {
        var a = Read(candidate);
        var b = Read(reference);
        if (a is null || b is null) return null;
        return Same(a, b) || Same(a, Inverse(b));
    }

    /// <summary>True when the candidate is equivalent to at least one readable formula among <paramref name="references"/>.</summary>
    public static bool EquivalentToAny(string candidate, IEnumerable<string> references) =>
        references.Any(reference => Equivalent(candidate, reference) == true);

    private static bool Same(Monomial a, Monomial b) =>
        a.Coefficient == b.Coefficient && a.Powers.Count == b.Powers.Count &&
        a.Powers.All(power => b.Powers.TryGetValue(power.Key, out var other) && other == power.Value);

    private static Monomial Inverse(Monomial m) =>
        new(m.Coefficient == 0 ? 0 : 1 / m.Coefficient, new SortedDictionary<string, int>(m.Powers.ToDictionary(p => p.Key, p => -p.Value), StringComparer.Ordinal));

    /// <summary>"left = right" as one monomial (left ÷ right), or null when it is not a plain product/quotient formula.</summary>
    private static Monomial? Read(string formula)
    {
        var parts = formula.Split('=');
        if (parts.Length != 2) return null;
        var left = Side(parts[0]);
        var right = Side(parts[1]);
        if (left is null || right is null || right.Coefficient == 0) return null;
        var powers = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (symbol, power) in left.Powers) Add(powers, symbol, power);
        foreach (var (symbol, power) in right.Powers) Add(powers, symbol, -power);
        // A formula needs symbols on the left: "2 = 2" or "x = x" says nothing to compare.
        if (powers.Count == 0) return null;
        return new Monomial(left.Coefficient / right.Coefficient, powers);
    }

    /// <summary>One side: a numerator (a product) and at most one "/" followed by exactly one atom.</summary>
    private static Monomial? Side(string side)
    {
        var text = side.Trim().Replace('⁄', '/').Replace('÷', '/');
        if (text.Length == 0 || Regex.IsMatch(text, @"[+\-−()\[\]{}∑√]")) return null;
        var slash = text.Split('/');
        if (slash.Length > 2) return null;
        var top = Product(slash[0], out _);
        if (top is null) return null;
        if (slash.Length == 1) return top;
        var bottom = Product(slash[1], out var bottomAtoms);
        // "a / b c" could mean (a / b) c or a / (b c): only a single atom after "/" is read ("ma" counts as two).
        if (bottom is null || bottomAtoms != 1 || bottom.Coefficient == 0) return null;
        var powers = new SortedDictionary<string, int>(top.Powers, StringComparer.Ordinal);
        foreach (var (symbol, power) in bottom.Powers) Add(powers, symbol, -power);
        return new Monomial(top.Coefficient / bottom.Coefficient, powers);
    }

    /// <summary>A product of atoms joined by spaces, ×, ·, * or nothing ("m a", "m × a", "ma").</summary>
    private static Monomial? Product(string text, out int atoms)
    {
        atoms = 0;
        var cleaned = Regex.Replace(text, @"[×·*]", " ").Trim();
        if (cleaned.Length == 0) return null;
        var coefficient = 1m;
        var powers = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var position = 0;
        while (position < cleaned.Length)
        {
            var match = Atom.Match(cleaned, position);
            if (!match.Success || match.Length == 0) return null;
            position += match.Length;
            var power = Power(match.Groups["pow"].Value);
            if (match.Groups["num"].Success)
            {
                var number = Number(match.Groups["num"].Value);
                if (number is null || power != 1) return null;
                coefficient *= number.Value;
                atoms++;
                continue;
            }
            var symbol = match.Groups["sym"].Value;
            if (Functions.Contains(symbol)) return null;
            // Lower-case letters written together are a product in school formulas ("ma" = m × a, "mg" = m × g); a symbol with a capital
            // ("Fg", "WF") or a Δ ("Δt") is one quantity. Both sides of every comparison are read with this same rule.
            if (char.IsLower(symbol[0]) && symbol.Length > 1 && !char.IsDigit(symbol[^1]))
            {
                foreach (var letter in symbol) Add(powers, letter.ToString(), power);
                atoms += symbol.Length;
            }
            else
            {
                Add(powers, symbol, power);
                atoms++;
            }
        }
        return new Monomial(coefficient, powers);
    }

    private static int Power(string written) => written switch
    {
        "" => 1,
        "²" => 2,
        "³" => 3,
        "⁻¹" => -1,
        "⁻²" => -2,
        _ => int.Parse(written.Replace("^", "").Replace(" ", ""))
    };

    private static decimal? Number(string written) => written switch
    {
        "½" => 0.5m,
        "¼" => 0.25m,
        _ => decimal.TryParse(written.Replace(',', '.'), System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : null
    };

    private static void Add(SortedDictionary<string, int> powers, string symbol, int power)
    {
        powers[symbol] = (powers.TryGetValue(symbol, out var existing) ? existing : 0) + power;
        if (powers[symbol] == 0) powers.Remove(symbol);
    }
}
