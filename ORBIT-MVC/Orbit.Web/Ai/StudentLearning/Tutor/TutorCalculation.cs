using System.Globalization;
using Orbit.Ai.Rag;

namespace Orbit.Web.Ai.StudentLearning.Tutor;

/// <summary>
/// Calculation questions that ORBIT writes, solves and marks itself, without a model, for a relation the verified explanation states.
/// Level 1 uses the relation directly, level 2 rearranges it, level 3 also needs a unit conversion. Every question is checked once more by
/// <see cref="CalculationCheck"/> before it is used.
/// </summary>
public static class TutorCalculation
{
    // The result, two factors and their units. Every relation is written as product = first × second.
    private sealed record Shape(string Product, string First, string Second, string ProductUnit, string FirstUnit, string SecondUnit,
        double[] FirstValues, double[] SecondValues, string SmallUnit, double SmallFactor);

    private static readonly Dictionary<string, Shape> Shapes = new()
    {
        ["F = m a"] = new("F", "m", "a", "N", "kg", "m/s²", [2, 4, 5, 8, 10], [2, 3, 5, 6], "g", 1000),
        ["W = F d"] = new("W", "F", "d", "J", "N", "m", [10, 20, 25, 40, 50], [2, 3, 4, 6], "kN", 0.001),
        ["v = d / t"] = new("d", "v", "t", "m", "m/s", "s", [5, 10, 15, 20], [20, 40, 60, 120], "km/h", 3.6),
        ["P = W / t"] = new("W", "P", "t", "J", "W", "s", [50, 100, 200, 300], [5, 10, 20, 30], "kW", 0.001)
    };

    /// <summary>A new question, or null when the relation is unknown or every possible question is already used or answered by an example.</summary>
    /// <param name="random">Chooses the order in which the values are tried. The same seed gives the same question.</param>
    /// <param name="ask">The quantity to ask for, to check the same step again. Null: chosen by the level.</param>
    public static TutorQuestion? Create(string relation, int level, bool arabic, TutorSeen seen, Random random, string? ask = null) =>
        Solved(relation, level, arabic, random, ask).FirstOrDefault(x => seen.AllowsQuestion(x.Prompt, x.Expected));

    /// <summary>
    /// Every pair of values once, in a random order. Trying at random up to 40 times could miss the last free pair, so the outcome depended on luck.
    /// </summary>
    private static IEnumerable<(double First, double Second)> Values(Shape shape, Random random)
    {
        var pairs = shape.FirstValues.SelectMany(_ => shape.SecondValues, (first, second) => (first, second)).ToArray();
        random.Shuffle(pairs);
        return pairs;
    }

    private static IEnumerable<TutorQuestion> Solved(string relation, int level, bool arabic, Random random, string? ask)
    {
        if (!Shapes.TryGetValue(relation, out var shape)) yield break;
        foreach (var (first, second) in Values(shape, random))
        {
            var product = first * second;
            // The unknown: the result the relation is written for at level 1, another quantity above it.
            var direct = relation is "F = m a" or "W = F d" ? shape.Product : shape.First;
            var others = new[] { shape.Product, shape.First, shape.Second }.Where(s => s != direct).ToArray();
            var unknown = ask ?? (level <= 1 ? direct : others[random.Next(others.Length)]);
            // Level 3 gives the first factor in another unit, so it must be a given quantity.
            var convert = level >= 3;
            if (convert && unknown == shape.First) unknown = shape.Second;

            string Quantity(string symbol) => symbol == shape.Product ? N(product) + " " + shape.ProductUnit : symbol == shape.First ? N(first) + " " + shape.FirstUnit : N(second) + " " + shape.SecondUnit;
            string Given(string symbol) => symbol == shape.First && convert ? N(first * shape.SmallFactor) + " " + shape.SmallUnit : Quantity(symbol);
            var prompt = Prompt(relation, unknown, Given, arabic);
            var answer = Quantity(unknown);
            if (CalculationCheck.Verify(prompt + " " + answer).Verdict != CalculationCheck.Verdict.Consistent) continue;

            var multiply = unknown == shape.Product;
            var (left, right) = multiply ? (shape.First, shape.Second) : (shape.Product, unknown == shape.First ? shape.Second : shape.First);
            var rearranged = $"{unknown} = {left} {(multiply ? "×" : "÷")} {right}";
            var working = (convert ? $"{Given(shape.First)} = {Quantity(shape.First)}\n" : "") + $"{rearranged} = {Quantity(left)} {(multiply ? "×" : "÷")} {Quantity(right)} = {answer}";
            double Value(string symbol) => symbol == shape.Product ? product : symbol == shape.First ? first : second;
            var slip = multiply ? Value(left) / Value(right) : Value(left) * Value(right);
            yield return new TutorQuestion
            {
                Kind = "num", Relation = relation, Unknown = unknown, Level = Math.Clamp(level, 1, 3), Prompt = prompt, Expected = answer, Working = working,
                Hint = (arabic ? "استخدم العلاقة " + relation + "، واكتب الكميات المعطاة بوحداتها قبل التعويض." : $"Use the relation {relation} and write the given quantities with their units before you substitute.") +
                       (convert ? (arabic ? $" حوّل {shape.SmallUnit} إلى {shape.FirstUnit} أولًا." : $" Convert {shape.SmallUnit} to {shape.FirstUnit} first.") : ""),
                SlipValue = N(slip) + answer[answer.IndexOf(' ')..],
                SlipText = multiply ? (arabic ? "استُخدمت القسمة، والعلاقة هنا تحتاج إلى الضرب." : "The numbers were divided; this relation needs multiplication.")
                    : (arabic ? "ضُربت الكميتان، والمطلوب هنا يحتاج إلى القسمة." : "The numbers were multiplied; this question needs division.")
            };
        }
    }

    /// <summary>A solved example with numbers the student has not seen, or null. It states only the relation and arithmetic ORBIT checked.</summary>
    public static string? Example(string relation, int level, bool arabic, TutorSeen seen, Random random, string? ask) =>
        Solved(relation, level, arabic, random, ask).Select(x => $"{x.Prompt}\n{x.Working}").FirstOrDefault(seen.AllowsExample);

    // ---- Comparisons: the same situation twice, with one quantity changed and one kept constant ----------------------------------------

    private sealed record Name(string Arabic, bool Feminine, string English);
    private static Name NameOf(string relation, string symbol) => symbol switch
    {
        "F" => relation == "F = m a" ? new("القوة المحصلة", true, "net force") : new("القوة", true, "force"),
        "m" => new("الكتلة", true, "mass"), "a" => new("التسارع", false, "acceleration"), "d" => new("المسافة", true, "distance"),
        "v" => new("السرعة", true, "speed"), "t" => new("الزمن", false, "time"), "W" => new("الشغل", false, "work"), _ => new("القدرة", true, "power")
    };

    private sealed record Comparison(Shape Shape, Dictionary<string, double> First, Dictionary<string, double> Second, int Factor, bool Direct)
    {
        public string Show(Dictionary<string, double> values, string symbol) =>
            N(values[symbol]) + " " + (symbol == Shape.Product ? Shape.ProductUnit : symbol == Shape.First ? Shape.FirstUnit : Shape.SecondUnit);
    }

    /// <summary>All pairs of cases that follow the relation, in a random order. Both cases are checked with <see cref="CalculationCheck"/>.</summary>
    private static IEnumerable<Comparison> Comparisons(TutorIdea idea, Random random)
    {
        if (!Shapes.TryGetValue(idea.Relation, out var shape)) yield break;
        int[] factors = [2, 3];
        random.Shuffle(factors);
        foreach (var factor in factors)
        foreach (var (first, second) in Values(shape, random))
        {
            Dictionary<string, double> Case(double x, double y) => new() { [shape.First] = x, [shape.Second] = y, [shape.Product] = x * y };
            // In the second case the cause is always the larger one.
            var direct = idea.Constant != shape.Product;
            var (one, two) = idea.Constant == shape.First ? (Case(first, second), Case(first, second * factor))
                : idea.Constant == shape.Second ? (Case(first, second), Case(first * factor, second))
                : idea.Cause == shape.First ? (Case(first, second * factor), Case(first * factor, second))
                : (Case(first * factor, second), Case(first, second * factor));
            var found = new Comparison(shape, one, two, factor, direct);
            string All(Dictionary<string, double> values) => string.Join(" ; ", values.Keys.Select(symbol => found.Show(values, symbol)));
            if (new[] { one, two }.Any(values => CalculationCheck.Verify(All(values)) is not (CalculationCheck.Verdict.Consistent, _))) continue;
            yield return found;
        }
    }

    /// <summary>An example that shows exactly this idea: what happens to the effect when only the cause changes.</summary>
    public static string? ComparisonExample(TutorIdea idea, bool arabic, TutorSeen seen, Random random) =>
        Comparisons(idea, random).Select(x => ExampleOf(idea, x, arabic)).FirstOrDefault(x => EducationalContentCheck.FirstProblem(x) is null && seen.AllowsExample(x));

    private static string ExampleOf(TutorIdea idea, Comparison c, bool arabic)
    {
        var (cause, effect, constant) = (NameOf(idea.Relation, idea.Cause), NameOf(idea.Relation, idea.Effect), NameOf(idea.Relation, idea.Constant));
        string Was(Name n) => n.Feminine ? "كانت" : "كان";
        string Became(Name n) => n.Feminine ? "أصبحت" : "أصبح";
        string Times(bool larger) => (c.Factor, larger, arabic) switch
        {
            (2, true, true) => "ضعف القيمة الأولى", (2, false, true) => "نصف القيمة الأولى", (_, true, true) => "ثلاثة أمثال القيمة الأولى", (_, false, true) => "ثلث القيمة الأولى",
            (2, true, _) => "twice its first value", (2, false, _) => "half of its first value", (_, true, _) => "three times its first value", _ => "one third of its first value"
        };
        return arabic
            ? $"نقارن حالتين باستخدام العلاقة {idea.Relation}، و{constant.Arabic} في الحالتين {c.Show(c.First, idea.Constant)}.\n" +
              $"الحالة الأولى: {Was(cause)} {cause.Arabic} {c.Show(c.First, idea.Cause)}، و{Was(effect)} {effect.Arabic} {c.Show(c.First, idea.Effect)}.\n" +
              $"الحالة الثانية: {Became(cause)} {cause.Arabic} {c.Show(c.Second, idea.Cause)}، و{Became(effect)} {effect.Arabic} {c.Show(c.Second, idea.Effect)}.\n" +
              $"{Became(cause)} {cause.Arabic} {Times(true)}، ف{Became(effect)} {effect.Arabic} {Times(c.Direct)}."
            : $"We compare two cases with the relation {idea.Relation}. The {constant.English} is {c.Show(c.First, idea.Constant)} in both.\n" +
              $"Case 1: the {cause.English} is {c.Show(c.First, idea.Cause)} and the {effect.English} is {c.Show(c.First, idea.Effect)}.\n" +
              $"Case 2: the {cause.English} is {c.Show(c.Second, idea.Cause)} and the {effect.English} is {c.Show(c.Second, idea.Effect)}.\n" +
              $"The {cause.English} became {Times(true)}, so the {effect.English} became {Times(c.Direct)}.";
    }

    /// <summary>A new question about exactly this idea, with new numbers. ORBIT knows the answer and marks it without a model.</summary>
    public static TutorQuestion? ComparisonQuestion(TutorIdea idea, int level, bool arabic, TutorSeen seen, Random random) =>
        Comparisons(idea, random).Select(x => QuestionOf(idea, x, level, arabic)).FirstOrDefault(x => EducationalContentCheck.FirstProblem(x.Prompt) is null && seen.AllowsQuestion(x.Prompt, x.Expected));

    private static TutorQuestion QuestionOf(TutorIdea idea, Comparison c, int level, bool arabic)
    {
        var (cause, effect, constant) = (NameOf(idea.Relation, idea.Cause), NameOf(idea.Relation, idea.Effect), NameOf(idea.Relation, idea.Constant));
        var prompt = arabic
            ? $"في تجربة {(constant.Feminine ? "بقيت" : "بقي")} {constant.Arabic} {(constant.Feminine ? "ثابتة ومقدارها" : "ثابتًا ومقداره")} {c.Show(c.First, idea.Constant)}. " +
              $"عندما {(cause.Feminine ? "كانت" : "كان")} {cause.Arabic} {c.Show(c.First, idea.Cause)}، {(effect.Feminine ? "كانت" : "كان")} {effect.Arabic} {c.Show(c.First, idea.Effect)}. " +
              $"ثم {(cause.Feminine ? "أصبحت" : "أصبح")} {cause.Arabic} {c.Show(c.Second, idea.Cause)}. ما مقدار {effect.Arabic} الآن؟"
            : $"In an experiment the {constant.English} stays constant at {c.Show(c.First, idea.Constant)}. When the {cause.English} is {c.Show(c.First, idea.Cause)}, " +
              $"the {effect.English} is {c.Show(c.First, idea.Effect)}. Then the {cause.English} becomes {c.Show(c.Second, idea.Cause)}. What is the {effect.English} now?";
        var multiply = idea.Effect == c.Shape.Product;
        var (left, right) = multiply ? (c.Shape.First, c.Shape.Second) : (c.Shape.Product, idea.Effect == c.Shape.First ? c.Shape.Second : c.Shape.First);
        var sign = multiply ? "×" : "÷";
        var answer = c.Show(c.Second, idea.Effect);
        // The change in the wrong direction, which is what the reversed idea leads to.
        var reversed = c.Direct ? c.First[idea.Effect] / c.Factor : c.First[idea.Effect] * c.Factor;
        return new TutorQuestion
        {
            Kind = "num", Idea = idea, Relation = idea.Relation, Unknown = idea.Effect, Level = Math.Clamp(level, 1, 3), Prompt = prompt, Expected = answer,
            Working = $"{idea.Effect} = {left} {sign} {right} = {c.Show(c.Second, left)} {sign} {c.Show(c.Second, right)} = {answer}",
            Hint = arabic ? $"حدّد الكمية التي بقيت ثابتة، ثم استخدم العلاقة {idea.Relation} للحالة الجديدة." : $"Find the quantity that stays constant, then use the relation {idea.Relation} for the new case.",
            SlipValue = N(reversed) + answer[answer.IndexOf(' ')..],
            SlipText = arabic ? $"هذه النتيجة تعكس العلاقة. عند ثبات {constant.Arabic} تكون العلاقة بين {cause.Arabic} و{effect.Arabic} {(c.Direct ? "طردية" : "عكسية")}."
                : $"This result reverses the relationship. With a constant {constant.English}, the {effect.English} is {(c.Direct ? "directly" : "inversely")} proportional to the {cause.English}."
        };
    }

    private static string N(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Prompt(string relation, string unknown, Func<string, string> given, bool arabic) => (relation, unknown) switch
    {
        ("F = m a", "F") => arabic ? $"جسم كتلته {given("m")} وتسارعه {given("a")}. ما مقدار القوة المحصلة المؤثرة فيه؟"
            : $"An object of mass {given("m")} has an acceleration of {given("a")}. What is the net force on it?",
        ("F = m a", "a") => arabic ? $"تؤثر قوة محصلة مقدارها {given("F")} في جسم كتلته {given("m")}. ما مقدار تسارعه؟"
            : $"A net force of {given("F")} acts on an object of mass {given("m")}. What is its acceleration?",
        ("F = m a", _) => arabic ? $"تؤثر قوة محصلة مقدارها {given("F")} في جسم فيكتسب تسارعًا مقداره {given("a")}. ما كتلته؟"
            : $"A net force of {given("F")} gives an object an acceleration of {given("a")}. What is its mass?",
        ("W = F d", "W") => arabic ? $"تدفع قوة مقدارها {given("F")} صندوقًا مسافة {given("d")} في اتجاه القوة. ما مقدار الشغل المبذول؟"
            : $"A force of {given("F")} pushes a box a distance of {given("d")} in the direction of the force. How much work is done?",
        ("W = F d", "F") => arabic ? $"بُذل شغل مقداره {given("W")} لتحريك صندوق مسافة {given("d")} في اتجاه القوة. ما مقدار القوة؟"
            : $"Moving a box a distance of {given("d")} in the direction of the force takes {given("W")} of work. How large is the force?",
        ("W = F d", _) => arabic ? $"بذلت قوة مقدارها {given("F")} شغلًا مقداره {given("W")} في اتجاهها. ما المسافة التي تحركها الجسم؟"
            : $"A force of {given("F")} does {given("W")} of work in its own direction. How far does the object move?",
        ("v = d / t", "v") => arabic ? $"تقطع سيارة تسير بسرعة ثابتة مسافة {given("d")} في زمن {given("t")}. ما سرعتها؟"
            : $"A car moving at constant speed covers {given("d")} in {given("t")}. What is its speed?",
        ("v = d / t", "d") => arabic ? $"تسير سيارة بسرعة ثابتة مقدارها {given("v")} لمدة {given("t")}. ما المسافة التي تقطعها بالمتر؟"
            : $"A car moves at a constant speed of {given("v")} for {given("t")}. How far does it travel, in metres?",
        ("v = d / t", _) => arabic ? $"تسير سيارة بسرعة ثابتة مقدارها {given("v")} وتقطع مسافة {given("d")}. ما الزمن الذي تستغرقه بالثواني؟"
            : $"A car moves at a constant speed of {given("v")} and covers {given("d")}. How long does it take, in seconds?",
        ("P = W / t", "P") => arabic ? $"تبذل آلة شغلًا مقداره {given("W")} في زمن {given("t")}. ما قدرتها؟"
            : $"A machine does {given("W")} of work in {given("t")}. What is its power?",
        ("P = W / t", "W") => arabic ? $"تعمل آلة بقدرة {given("P")} لمدة {given("t")}. ما الشغل الذي تبذله؟"
            : $"A machine works with a power of {given("P")} for {given("t")}. How much work does it do?",
        _ => arabic ? $"تعمل آلة بقدرة {given("P")} وتبذل شغلًا مقداره {given("W")}. ما الزمن الذي تستغرقه بالثواني؟"
            : $"A machine works with a power of {given("P")} and does {given("W")} of work. How long does it take, in seconds?"
    };
}
