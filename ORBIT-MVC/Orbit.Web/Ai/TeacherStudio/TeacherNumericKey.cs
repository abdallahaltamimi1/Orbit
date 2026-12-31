using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Text;
using Orbit.Web.Ai.StudentLearning;

namespace Orbit.Web.Ai.TeacherStudio;

public enum NumericKeyResult
{
    /// <summary>Not a question these rules can judge. It says nothing about the key; the independent answer decides.</summary>
    NotDecided,
    Proven, Wrong
}

/// <summary>
/// Calculates the answer of a teacher's numerical question instead of asking a model: how many significant figures a measurement has, which
/// measurement has that many, rounding, unit conversions and conversion factors. A key is only proven when a passage of the lesson states the
/// rule or the relation that was used. Any wording that may mean something else is left undecided, never guessed.
/// </summary>
public static partial class TeacherNumericKey
{
    [GeneratedRegex(@"(?<=[.!?؟])\s+")] private static partial Regex SentenceEnd();
    // All of these are matched against ArabicText.Normalize with number words as digits.
    [GeneratedRegex(@"معنوي|significant\s+(?:figure|digit)|\bsig\.?\s*figs?\b")] private static partial Regex SignificantFigures();
    [GeneratedRegex(@"(?<!\p{L})كم\s+(?:عدد|رقم)|(?<!\p{L})(?:ما|احسب|جد|حدد|اوجد|اكتب|اذكر)\s+عدد(?!\p{L})|عدد\s+الارقام|\bhow\s+many\b|\bnumber\s+of\b")] private static partial Regex AsksCount();
    [GeneratedRegex(@"(?<!\p{L})(?:اي|ايها|ما|حدد|اختر)(?!\p{L})|\bwhich\b")] private static partial Regex AsksWhich();
    [GeneratedRegex(@"(?<!\p{L})(?:قرب|قربي|تقريب|بتقريب|مقربا|يقرب|دور)(?!\p{L})|\bround(?:ed|ing)?\b")] private static partial Regex Rounding();
    [GeneratedRegex(@"(?<![\d.,])(?<count>\d{1,2})\s+(?:ارقام|رقما|رقم|significant|sig)(?!\p{L})")] private static partial Regex CountPhrase();
    // A sum, a product or a comparison is another question than counting the figures of one measurement.
    [GeneratedRegex(@"[+×÷*]|(?<!\p{L})(?:ناتج|مجموع|حاصل|جمع|طرح|ضرب|قسمه|ليس|ليست|لا|غير|عدا|ما\s+عدا)(?!\p{L})|\b(?:sum|product|result|add|subtract|multipl\p{L}*|divid\p{L}*|not|except)\b")] private static partial Regex OtherTask();
    [GeneratedRegex(@"(?<!\p{L})(?:و|ف)?(?:حول|حولي|تحويل|للتحويل|عند\s+التحويل|يساوي|تساوي|يعادل|تعادل|بوحده|بال\p{L}+|الي)(?!\p{L})|(?<!\p{L})كم\s|\b(?:convert\p{L}*|how\s+many|equals?|express|in)\b")] private static partial Regex Converts();
    [GeneratedRegex(@"(?<!\p{L})(?:نضرب|اضرب|يضرب|بالضرب|الضرب)(?!\p{L})|\bmultipl\p{L}*")] private static partial Regex Multiplies();
    [GeneratedRegex(@"(?<!\p{L})(?:نقسم|اقسم|يقسم|بالقسمه|القسمه)(?!\p{L})|\bdivid\p{L}*")] private static partial Regex Divides();
    [GeneratedRegex(@"(?<before>(?:(?:الى|إلى|الي|بوحدة|بال|وحدة|من|بـ|\()\s*)?)(?<unit>[\p{L}\p{M}µμ]+(?:\s*/\s*[\p{L}\p{M}µμ]+)?)")] private static partial Regex Token();
    [GeneratedRegex(@"صفر|اصفار|\bzeros?\b")] private static partial Regex Zero();
    [GeneratedRegex(@"يسار|قبل\s+اول|\bleft\b|\bleading\b|before\s+the\s+first")] private static partial Regex OnTheLeft();
    [GeneratedRegex(@"(?<!\p{L})(?:بين|المحصور\p{L}*)(?!\p{L})|\bbetween\b")] private static partial Regex Between();
    [GeneratedRegex(@"يمين|نهايه|(?<!\p{L})الاخير\p{L}*|\bright\b|\btrailing\b|\bat\s+the\s+end\b")] private static partial Regex OnTheRight();
    [GeneratedRegex(@"غير\s+(?:ال)?صفر|\bnon-?\s?zero\b|موكد|\bcertain\b")] private static partial Regex CountedDigits();
    [GeneratedRegex(@"(?<!\p{L})(?:لا|ليس|ليست)(?!\p{L})|\bnot\b|\bnever\b")] private static partial Regex Denied();
    [GeneratedRegex(@"=|≡|يساوي|تساوي|يعادل|تعادل|\bequals?\b|\bis\b|\bare\b")] private static partial Regex Joins();

    /// <summary>The verdict and, for a proven key, the sentence of the source that states the rule.</summary>
    public static (NumericKeyResult Result, string? Evidence) Check(LearningQuestion question, IReadOnlyList<string> passages)
    {
        var prompt = SchoolQuantities.WordsToDigits(ArabicText.Normalize(question.Prompt));
        var quantities = SchoolQuantities.Read(question.Prompt);
        if (SignificantFigures().IsMatch(prompt)) return Figures(question, prompt, quantities, passages);
        return quantities.Count switch
        {
            0 => Factor(question, prompt, passages),
            1 when quantities[0] is { Unit.Length: > 0, Grouped: false } => Conversion(question, prompt, quantities[0], passages),
            _ => (NumericKeyResult.NotDecided, null)
        };
    }

    /// <summary>
    /// Compares the answer of the question with a rule that says whether a text is right (true), wrong (false) or cannot be read (null).
    /// In a multiple-choice question exactly the marked option must be right, and every other option must be readable and wrong.
    /// </summary>
    private static (NumericKeyResult, string?) Judge(LearningQuestion question, string? evidence, Func<string, bool?> isRight)
    {
        bool? right;
        if (question.Kind == "MC")
        {
            if (!int.TryParse(question.CorrectAnswer, out var number) || number < 1 || number > question.Options.Count) return (NumericKeyResult.NotDecided, null);
            var options = question.Options.Select(isRight).ToList();
            if (options.Contains(null)) return (NumericKeyResult.NotDecided, null);
            right = options[number - 1] == true && options.Count(x => x == true) == 1;
        }
        else right = isRight(question.CorrectAnswer);
        if (right is null) return (NumericKeyResult.NotDecided, null);
        if (right == false) return (NumericKeyResult.Wrong, null);
        // Right, but no passage of the lesson states the rule: the independent answer still has to find it in the sources.
        return evidence is null ? (NumericKeyResult.NotDecided, null) : (NumericKeyResult.Proven, evidence);
    }

    // ---- Significant figures ---------------------------------------------------------------------------------------------------------------

    private static (NumericKeyResult, string?) Figures(LearningQuestion question, string prompt, IReadOnlyList<SchoolQuantity> quantities, IReadOnlyList<string> passages)
    {
        var asked = CountPhrase().Matches(prompt).Select(x => int.Parse(x.Groups["count"].Value)).Distinct().ToList();
        if (Rounding().IsMatch(prompt))
        {
            // The digits of "to 3 significant figures" are a number of the prompt too, unless they were written as a word.
            var measured = quantities.Where(x => x.Unit.Length > 0 || x.Number.Contains('.') || asked.Count != 1 || x.Value != asked[0]).ToList();
            if (asked.Count != 1 || asked[0] == 0 || measured is not [{ Grouped: false } one] || !ScientificCalculator.TryRoundSignificant(one.Value, asked[0], out var rounded))
                return (NumericKeyResult.NotDecided, null);
            return Judge(question, Rule(passages, x => Rounding().IsMatch(x)), text => SchoolQuantities.Read(text) is not [{ Grouped: false } given] ? null
                : given.Value == rounded && (!Zeros(given.Number).Unclear ? ScientificCalculator.CountSignificantFigures(given.Number) == asked[0] : true)
                  && (given.Unit.Length == 0 || given.Unit == one.Unit));
        }
        if (OtherTask().IsMatch(prompt)) return (NumericKeyResult.NotDecided, null);
        if (AsksCount().IsMatch(prompt))
        {
            if (quantities is not [{ Grouped: false } measurement] || Zeros(measurement.Number).Unclear) return (NumericKeyResult.NotDecided, null);
            var count = ScientificCalculator.CountSignificantFigures(measurement.Number);
            return Judge(question, FigureRules(passages, [measurement.Number]), text => Count(text, measurement) is { } given ? given == count : null);
        }
        // "Which measurement has three significant figures?"
        if (question.Kind != "MC" || !AsksWhich().IsMatch(prompt) || asked is not [> 0 and var wanted] || quantities.Any(x => x.Value != wanted || x.Unit.Length > 0)) return (NumericKeyResult.NotDecided, null);
        var choices = question.Options.Select(x => SchoolQuantities.Read(x) is [{ Grouped: false } only] && !Zeros(only.Number).Unclear ? only.Number : null).ToList();
        if (choices.Contains(null)) return (NumericKeyResult.NotDecided, null);
        return Judge(question, FigureRules(passages, choices!), text => ScientificCalculator.CountSignificantFigures(SchoolQuantities.Read(text)[0].Number) == wanted);
    }

    /// <summary>The count an answer states, as a digit or a word: "3", «ثلاثة أرقام معنوية», «رقمان». Null when it states no count or more than one.</summary>
    private static int? Count(string answer, SchoolQuantity measurement)
    {
        var plain = SchoolQuantities.WordsToDigits(ArabicText.Normalize(answer));
        if (Denied().IsMatch(plain)) return null;
        var numbers = SchoolQuantities.Read(plain).Where(x => x.Number != measurement.Number).Select(x => x.Value).Distinct().ToList();
        if (numbers.Count == 0) return Regex.IsMatch(plain, @"^\W*(?:رقم\s+)?(?:معنوي\s+)?(?:واحد|one)(?!\p{L})") ? 1 : null;
        return numbers.Count == 1 && numbers[0] is >= 1 and <= 28 && numbers[0] == Math.Floor(numbers[0]) ? (int)numbers[0] : null;
    }

    /// <summary>Where the zeros of a number stand. Unclear: zeros at the end of a whole number, which may or may not be significant, or no other digit.</summary>
    private static (bool Left, bool Inside, bool Right, bool Unclear) Zeros(string number)
    {
        var digits = number.Replace(".", "");
        var inner = digits.TrimStart('0');
        var body = inner.TrimEnd('0');
        return (digits.Length > inner.Length, body.Contains('0'), number.Contains('.') && inner.Length > body.Length, body.Length == 0 || !number.Contains('.') && inner.Length > body.Length);
    }

    /// <summary>The source sentences that state every rule needed to count these numbers, or null when a rule is not in the lesson.</summary>
    private static string? FigureRules(IReadOnlyList<string> passages, IReadOnlyList<string> numbers)
    {
        var zeros = numbers.Select(Zeros).ToList();
        var rules = new List<string?>();
        bool Figures(string x) => SignificantFigures().IsMatch(x);
        if (zeros.Any(x => x.Left)) rules.Add(Rule(passages, x => Figures(x) && Zero().IsMatch(x) && OnTheLeft().IsMatch(x) && Denied().IsMatch(x)));
        if (zeros.Any(x => x.Inside)) rules.Add(Rule(passages, x => Figures(x) && Zero().IsMatch(x) && Between().IsMatch(x)));
        if (zeros.Any(x => x.Right)) rules.Add(Rule(passages, x => Figures(x) && Zero().IsMatch(x) && OnTheRight().IsMatch(x)));
        if (rules.Count == 0) rules.Add(Rule(passages, x => Figures(x) && CountedDigits().IsMatch(x)));
        return rules.Contains(null) ? null : string.Join(" ", rules.Distinct());
    }

    // ---- Units -----------------------------------------------------------------------------------------------------------------------------

    private static (NumericKeyResult, string?) Conversion(LearningQuestion question, string prompt, SchoolQuantity given, IReadOnlyList<string> passages)
    {
        if (!Converts().IsMatch(prompt)) return (NumericKeyResult.NotDecided, null);
        var others = Units(question.Prompt.Remove(given.Index, given.Length)).Where(x => x != given.Unit && ScientificCalculator.TryConvert(1, given.Unit, x, out _)).Distinct().ToList();
        if (others is not [var target] || !ScientificCalculator.TryConvert(given.Value, given.Unit, target, out var converted)) return (NumericKeyResult.NotDecided, null);
        return Judge(question, Relation(passages, given.Unit, target), text => SchoolQuantities.Read(text) is [{ Grouped: false } or { Grouped: true, Unit.Length: > 0 }] and [var answer]
            ? (answer.Unit.Length == 0 || answer.Unit == target) && SchoolQuantities.IsRounded(answer, converted.Value) : null);
    }

    /// <summary>"By what do we multiply to change km into m?"</summary>
    private static (NumericKeyResult, string?) Factor(LearningQuestion question, string prompt, IReadOnlyList<string> passages)
    {
        var (multiplies, divides) = (Multiplies().IsMatch(prompt), Divides().IsMatch(prompt));
        if (multiplies == divides || !Converts().IsMatch(prompt) || Units(question.Prompt).Distinct().ToList() is not [var from, var to]) return (NumericKeyResult.NotDecided, null);
        if (!(multiplies ? ScientificCalculator.TryConvert(1, from, to, out var factor) : ScientificCalculator.TryConvert(1, to, from, out factor))) return (NumericKeyResult.NotDecided, null);
        return Judge(question, Relation(passages, from, to), text => SchoolQuantities.Read(text) is [{ Unit.Length: 0 } answer] ? SchoolQuantities.Close(answer.Value, factor.Value) : null);
    }

    /// <summary>The units a text names, in order. A one or two letter Arabic word such as «كم» or «م» is only a unit after a preposition or a bracket.</summary>
    private static IEnumerable<string> Units(string text)
    {
        foreach (Match token in Token().Matches(text))
        {
            var word = token.Groups["unit"].Value;
            var after = token.Groups["before"].Length > 0;
            // «بالغ» is a word, not "in g".
            if (word.Length == 1 && token.Groups["before"].Value.TrimEnd() == "بال") continue;
            if (SchoolQuantities.Unit(word) is not { } unit)
            {
                // «بالمتر», «للمتر»
                var bare = Regex.Replace(ArabicText.Normalize(word), "^(?:و)?(?:بال|لل|بـ)", "");
                if (bare.Length < 3 || SchoolQuantities.Unit(bare) is not { } attached) continue;
                unit = attached;
            }
            else if (word.Length <= 2 && ArabicText.ContainsArabic(word) && !after) continue;
            // In English text a single letter is often a word or a name.
            else if (word.Length == 1 && !ArabicText.ContainsArabic(text) && !after && !Regex.IsMatch(text[..token.Groups["unit"].Index], @"\b(?:to|in|into|from)\s+$")) continue;
            yield return unit;
        }
    }

    /// <summary>
    /// The sentences of the lesson that state how two units are related, directly ("1 km = 1000 m") or over a unit between them. Each stated
    /// relation is itself checked. A compound unit needs a relation for each part that changes.
    /// </summary>
    private static string? Relation(IReadOnlyList<string> passages, string from, string to)
    {
        static string Bare(string unit) => unit.TrimEnd('²', '³');
        var (a, b) = (from.Split('/'), to.Split('/'));
        if (a.Length != b.Length) return null;
        var stated = new List<(string A, string B, string Sentence)>();
        foreach (var sentence in passages.SelectMany(Sentences))
        {
            var found = SchoolQuantities.Read(sentence);
            for (var i = 0; i + 1 < found.Count; i++)
            {
                var (x, y) = (found[i], found[i + 1]);
                var between = sentence[(x.Index + x.Length)..y.Index];
                if (x.Unit.Length == 0 || y.Unit.Length == 0 || x.Unit == y.Unit || between.Length > 40 || !Joins().IsMatch(between.ToLowerInvariant()) || !SchoolQuantities.Same(x, y)) continue;
                stated.Add((x.Unit, y.Unit, sentence));
            }
        }
        var used = new List<string>();
        foreach (var (first, last) in a.Zip(b).Select(x => (Bare(x.First), Bare(x.Second))).Where(x => x.Item1 != x.Item2))
        {
            var reached = new Dictionary<string, List<string>> { [first] = [] };
            for (var grown = true; grown && !reached.ContainsKey(last);)
            {
                grown = false;
                foreach (var (x, y, sentence) in stated)
                {
                    if (reached.TryGetValue(x, out var path) && reached.TryAdd(y, [.. path, sentence])) grown = true;
                    if (reached.TryGetValue(y, out path) && reached.TryAdd(x, [.. path, sentence])) grown = true;
                }
            }
            if (!reached.TryGetValue(last, out var way)) return null;
            used.AddRange(way);
        }
        return used.Count == 0 ? null : string.Join(" ", used.Distinct());
    }

    // ---- Sources ---------------------------------------------------------------------------------------------------------------------------

    private static IEnumerable<string> Sentences(string passage) =>
        SentenceEnd().Split(Regex.Replace(passage, @"\s+", " ")).Select(x => x.Trim()).Where(x => x.Length is > 5 and <= 400);

    private static string? Rule(IReadOnlyList<string> passages, Func<string, bool> states) =>
        passages.SelectMany(Sentences).FirstOrDefault(x => states(ArabicText.Normalize(x)));
}
