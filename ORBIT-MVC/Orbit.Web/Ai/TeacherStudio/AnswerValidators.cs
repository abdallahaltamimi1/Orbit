using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Text;
using Orbit.Web.Ai.StudentLearning;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>What a validator found out about the key of a question.</summary>
/// <param name="Evidence">The source sentence that states the rule that was used.</param>
/// <param name="Working">The calculation in one sentence, for the teacher's explanation. It is ORBIT's own and never shown as a quotation.</param>
/// <param name="Doubt">A code for the teacher when the key cannot be confirmed by anyone but a person. Only with NotDecided.</param>
public sealed record AnswerJudgement(NumericKeyResult Result, string? Evidence = null, string? Working = null, string? Doubt = null)
{
    public static readonly AnswerJudgement NotDecided = new(NumericKeyResult.NotDecided);
}

/// <summary>
/// One kind of question whose answer ORBIT can work out by itself. A validator recognises its questions by their content and leaves every other one
/// undecided; then the next validator, and at last the independent answer from the sources, decides.
/// </summary>
public interface IAnswerValidator
{
    AnswerJudgement Check(LearningQuestion question, IReadOnlyList<string> passages, bool arabic);
}

/// <summary>All validators in the order they are asked. A new kind of question is one new class and one entry here.</summary>
public static class AnswerValidators
{
    public static IReadOnlyList<IAnswerValidator> All { get; } = [new NumericValidator(), new EquationAnswerValidator(), new ChemistryAnswerValidator(), new RateAnswerValidator(), new RelationAnswerValidator()];

    public static AnswerJudgement Check(LearningQuestion question, IReadOnlyList<string> passages, bool arabic) =>
        All.Select(x => x.Check(question, passages, arabic)).FirstOrDefault(x => x.Result != NumericKeyResult.NotDecided || x.Doubt is not null) ?? AnswerJudgement.NotDecided;

    /// <summary>
    /// Compares the key with a rule that says whether a text is right (true), wrong (false) or cannot be read (null). In a multiple-choice question exactly
    /// the marked option must be right, and every option must be readable.
    /// </summary>
    internal static NumericKeyResult Judge(LearningQuestion question, Func<string, bool?> isRight)
    {
        if (question.Kind != "MC") return isRight(question.CorrectAnswer) switch { true => NumericKeyResult.Proven, false => NumericKeyResult.Wrong, _ => NumericKeyResult.NotDecided };
        var options = question.Options.Select(isRight).ToList();
        if (!int.TryParse(question.CorrectAnswer, out var key) || key < 1 || key > options.Count || options.Contains(null)) return NumericKeyResult.NotDecided;
        return options[key - 1] == true && options.Count(x => x == true) == 1 ? NumericKeyResult.Proven : NumericKeyResult.Wrong;
    }

    internal static IEnumerable<string> Sentences(IReadOnlyList<string> passages) =>
        passages.SelectMany(x => Regex.Split(x, @"(?<=[.!?؟])\s+|\r?\n+")).Select(x => x.Trim()).Where(x => x.Length is > 5 and <= 400);
}

/// <summary>Significant figures, rounding and units: the rules of <see cref="TeacherNumericKey"/>, unchanged.</summary>
public sealed class NumericValidator : IAnswerValidator
{
    public AnswerJudgement Check(LearningQuestion question, IReadOnlyList<string> passages, bool arabic)
    {
        var (result, evidence) = TeacherNumericKey.Check(question, passages);
        return new(result, evidence);
    }
}

/// <summary>
/// "Solve 3x + 5 = 20.": the key is right when it is the whole solution set of the equation. No model and no printed answer is needed, only a source that
/// teaches equations.
/// </summary>
public sealed partial class EquationAnswerValidator : IAnswerValidator
{
    // Against ArabicText.Normalize. A question about a part or a step of the equation is another question.
    [GeneratedRegex(@"(?<!\p{L})(?:حل|حلي|جد|جدي|اوجد|اوجدي|احسب|قيمه)(?!\p{L})|\b(?:solve|solution|find|value)\b")] private static partial Regex AsksSolution();
    [GeneratedRegex(@"معامل|ثابت|خطوه|طرفي?ن?\s+(?:علي|في)|(?:ال)?تحقق\s+من|(?<!\p{L})(?:ليس|ليست|لا|غير)(?!\p{L})|\b(?:coefficient|constant|step|check|not|first|both\s+sides)\b")] private static partial Regex OtherTask();

    public AnswerJudgement Check(LearningQuestion question, IReadOnlyList<string> passages, bool arabic)
    {
        var prompt = ArabicText.Normalize(question.Prompt);
        if (Parts(question, prompt, passages) is { } parts) return parts;
        if (Satisfies(question, prompt, passages, arabic) is { } satisfies) return satisfies;
        if (!AsksSolution().IsMatch(prompt) || OtherTask().IsMatch(prompt) || AlgebraicEquation.Find(question.Prompt) is not [{ Unknown: { } unknown, Solved: null } equation] ||
            equation.Solutions() is not { Count: > 0 } solutions) return AnswerJudgement.NotDecided;
        var evidence = AnswerValidators.Sentences(passages).FirstOrDefault(x => AlgebraicEquation.Find(x).Any(y => y.Unknown is not null && y.Solved is null));
        if (evidence is null) return AnswerJudgement.NotDecided;
        var result = AnswerValidators.Judge(question, text => Values(text, unknown) is { } values ? values.Count == solutions.Count && !values.Except(solutions).Any() : null);
        var working = result != NumericKeyResult.Proven ? null : string.Join(" ", solutions.Select(x => arabic ? $"عند التعويض عن {unknown} بالقيمة {x} يصبح كل طرف في المعادلة مساويًا {equation.SideAt(x)}."
            : $"With {unknown} = {x}, each side of the equation equals {equation.SideAt(x)}."));
        return new(result, null, working);
    }

    // ---- "What are the variable, the coefficient and the constant in 2x + 3 = 11?" --------------------------------------------------------------

    [GeneratedRegex(@"(?<variable>(?:ال)?متغير|\bvariable\b)|(?<coefficient>(?:ال)?معامل|\bcoefficient\b)|(?<constant>(?:(?:ال)?حد\s+)?(?:ال)?ثابت|\bconstant(?:\s+term)?\b)")] private static partial Regex PartName();
    [GeneratedRegex(@"^[\s:=]*(?:(?:هو|هي|is)\s+)?(?<value>[-−]?\s?\d+(?:[./]\d+)?|\p{L}(?!\p{L}))")] private static partial Regex PartValue();
    [GeneratedRegex(@"(?<!\p{L})(?:ليس|ليست|لا|غير|not)(?!\p{L})")] private static partial Regex Denied();

    private static AnswerJudgement? Parts(LearningQuestion question, string prompt, IReadOnlyList<string> passages)
    {
        var asked = PartName().Matches(prompt).Select(Name).Distinct().ToList();
        if (asked.Count == 0 || Denied().IsMatch(prompt) || AlgebraicEquation.Find(question.Prompt) is not [{ Unknown: { } unknown, Parts: { } parts }]) return null;
        // "Solve ... with one variable" asks for the solution, not for its parts.
        if (AsksSolution().IsMatch(prompt)) return null;
        // The source must teach the words that are asked for.
        var evidence = AnswerValidators.Sentences(passages).FirstOrDefault(x => PartName().Matches(ArabicText.Normalize(x)).Select(Name).ToHashSet().IsSupersetOf(asked));
        if (evidence is null) return null;
        string Expected(string name) => name switch { "variable" => unknown.ToString(), "coefficient" => parts.Coefficient.ToString(), _ => parts.Constant.ToString() };
        return new(AnswerValidators.Judge(question, answer =>
        {
            var plain = ArabicText.Normalize(answer).Replace('−', '-').ToLowerInvariant();
            var names = PartName().Matches(plain).ToList();
            var values = names.Count > 0 ? names.Select(x => (Name: Name(x), Value: Value(plain[(x.Index + x.Length)..]))).ToList()
                : Regex.Split(plain, @"[،,؛;]\s*|\s+(?:and|و)\s+|\s+و(?=\S)").Where(x => x.Length > 0).Select((x, i) => (Name: asked.ElementAtOrDefault(i) ?? "", Value: Value(x))).ToList();
            if (values.Count != asked.Count || values.Any(x => x.Value is null) || !values.Select(x => x.Name).ToHashSet().SetEquals(asked)) return null;
            return values.All(x => x.Value == Expected(x.Name));
        }), evidence);

        static string Name(Match match) => match.Groups["variable"].Success ? "variable" : match.Groups["coefficient"].Success ? "coefficient" : "constant";
        static string? Value(string text) => PartValue().Match(text) is { Success: true } value ? AlgebraicEquation.Value(value.Groups["value"].Value) is { Unknown: null } number ? number.Value.ToString() : value.Groups["value"].Value : null;
    }

    // ---- "Does x = 5 satisfy 3x + 4 = 19?" ----------------------------------------------------------------------------------------------------

    [GeneratedRegex(@"(?<!\p{L})(?:هل)(?!\p{L}).*(?:[يت]حقق|حل|صحيح)|^\W*(?:does|is|if)\b.*\b(?:satisf\p{L}*|solution|correct|true)\b", RegexOptions.Singleline)] private static partial Regex AsksWhether();
    [GeneratedRegex(@"^\W*(?:(?<yes>نعم|yes)|(?<no>لا|no))\s*(?:$|[،,.؛;:])")] private static partial Regex YesOrNo();

    private static AnswerJudgement? Satisfies(LearningQuestion question, string prompt, IReadOnlyList<string> passages, bool arabic)
    {
        if (!AsksWhether().IsMatch(prompt) || Denied().IsMatch(prompt)) return null;
        var equations = AlgebraicEquation.Find(question.Prompt);
        if (equations.Count != 2 || equations.FirstOrDefault(x => x.Solved is not null) is not { Solved: { } value } stated || equations.FirstOrDefault(x => x.Unknown is not null && x.Solved is null) is not { } equation ||
            equation.Unknown != stated.Unknown || equation.Solutions() is not { } solutions || !AnswerValidators.Sentences(passages).Any(x => AlgebraicEquation.Find(x).Any(y => y.Unknown is not null && y.Solved is null))) return null;
        var holds = solutions.Contains(value);
        // "It cannot be known" is wrong too: the value can be put in.
        var result = AnswerValidators.Judge(question, answer => YesOrNo().Match(ArabicText.Normalize(answer).ToLowerInvariant()) is { Success: true } said ? said.Groups["yes"].Success == holds : question.Kind == "MC" ? false : null);
        return new(result, null, result != NumericKeyResult.Proven ? null : arabic ? $"عند التعويض عن {equation.Unknown} بالقيمة {value} يكون الطرف الأول مساويًا {equation.SideAt(value)}، و{stated.Text} {(holds ? "حل للمعادلة" : "ليس حلًا للمعادلة")}."
            : $"With {stated.Text} the first side equals {equation.SideAt(value)}, so it is {(holds ? "a solution" : "no solution")}.");
    }

    /// <summary>The values an answer states: "x = 4", "4", "x = 2 or x = -2". Null when a part is no value.</summary>
    private static List<Rational>? Values(string answer, char unknown)
    {
        var values = Regex.Split(answer.Trim(), @"\s+(?:or|and|أو|او)\s+|\s+و(?=\s?[a-z\d-])|[،;]").Select(AlgebraicEquation.Value).ToList();
        return values.Contains(null) || values.Any(x => x!.Value.Unknown is { } named && named != unknown) ? null : values.Select(x => x!.Value.Value).Distinct().ToList();
    }
}

/// <summary>Balancing a chemical equation, finding the balanced one, and counting atoms in a formula.</summary>
public sealed partial class ChemistryAnswerValidator : IAnswerValidator
{
    /// <summary>The equation is balanced, but no source of the lesson prints this reaction. Counting atoms does not show that it happens.</summary>
    public const string ReactionNotInSource = "ReactionNotInSource";

    [GeneratedRegex(@"(?<!\p{L})(?:وازن|وازني|موازنه|الموزونه|موزونه)(?!\p{L})|\bbalanc(?:e|ed|ing)\b")] private static partial Regex Balance();
    [GeneratedRegex(@"(?<!\p{L})(?:غير|ليست|ليس|لا)(?!\p{L})|\b(?:not|unbalanced)\b")] private static partial Regex Denied();
    [GeneratedRegex(@"(?<!\p{L})(?:كم|عدد)\s+(?:عدد\s+)?ذر\p{L}*\s+(?:ال)?(?<element>\p{L}+)|\b(?:how\s+many|number\s+of)\s+(?<element>\p{L}+)\s+atoms\b|\batoms\s+of\s+(?<element>\p{L}+)")] private static partial Regex CountsAtoms();
    [GeneratedRegex(@"جزيء\s+واحد|جزي\s+واحد|\bone\s+molecule\b")] private static partial Regex OneMolecule();

    private static readonly Dictionary<string, string> Elements = new(StringComparer.Ordinal)
    {
        ["هيدروجين"] = "H", ["اكسجين"] = "O", ["كربون"] = "C", ["نيتروجين"] = "N", ["صوديوم"] = "Na", ["كلور"] = "Cl", ["مغنيسيوم"] = "Mg", ["كالسيوم"] = "Ca", ["كبريت"] = "S", ["بوتاسيوم"] = "K",
        ["حديد"] = "Fe", ["نحاس"] = "Cu", ["خارصين"] = "Zn", ["المنيوم"] = "Al", ["فوسفور"] = "P", ["بروم"] = "Br", ["يود"] = "I", ["فلور"] = "F", ["فضه"] = "Ag", ["رصاص"] = "Pb", ["ليثيوم"] = "Li",
        ["hydrogen"] = "H", ["oxygen"] = "O", ["carbon"] = "C", ["nitrogen"] = "N", ["sodium"] = "Na", ["chlorine"] = "Cl", ["magnesium"] = "Mg", ["calcium"] = "Ca", ["sulfur"] = "S", ["sulphur"] = "S",
        ["potassium"] = "K", ["iron"] = "Fe", ["copper"] = "Cu", ["zinc"] = "Zn", ["aluminium"] = "Al", ["aluminum"] = "Al", ["phosphorus"] = "P", ["bromine"] = "Br", ["iodine"] = "I", ["fluorine"] = "F",
        ["silver"] = "Ag", ["lead"] = "Pb", ["lithium"] = "Li"
    };

    public AnswerJudgement Check(LearningQuestion question, IReadOnlyList<string> passages, bool arabic)
    {
        var prompt = ArabicText.Normalize(question.Prompt);
        if (CountsAtoms().Match(prompt) is { Success: true } count) return Atoms(question, passages, arabic, count.Groups["element"].Value, OneMolecule().IsMatch(prompt));
        if (!Balance().IsMatch(prompt)) return AnswerJudgement.NotDecided;
        var asked = ChemicalEquation.Find(question.Prompt);
        static ChemicalEquation? One(string text) => ChemicalEquation.Find(text) is [var one] ? one : null;

        // "Balance N2 + H2 → NH3.": the same substances, balanced, with the smallest whole numbers.
        if (asked is [var given])
        {
            var result = AnswerValidators.Judge(question, text => One(text) is { } answer ? answer.SameReaction(given) && answer.IsBalanced && answer.IsReduced : null);
            if (result != NumericKeyResult.Proven) return new(result);
            return Printed(passages, given) is { } sentence ? new(result, sentence, Working(given.SameReaction(One(Key(question))!) ? One(Key(question))! : given, arabic))
                : new(NumericKeyResult.NotDecided, null, null, ReactionNotInSource);
        }
        // "Which equation is (not) balanced?"
        if (asked.Count == 0 && question.Kind == "MC" && question.Options.All(x => One(x) is not null))
        {
            var denied = Denied().IsMatch(prompt);
            var result = AnswerValidators.Judge(question, text => One(text)!.IsBalanced != denied);
            return new(result, null, result == NumericKeyResult.Proven ? Working(One(Key(question))!, arabic, !denied) : null);
        }
        return AnswerJudgement.NotDecided;
    }

    private static string Key(LearningQuestion question) => question.Kind == "MC" ? question.Options[int.Parse(question.CorrectAnswer) - 1] : question.CorrectAnswer;

    private static string? Printed(IReadOnlyList<string> passages, ChemicalEquation reaction) =>
        AnswerValidators.Sentences(passages).FirstOrDefault(x => ChemicalEquation.Find(x).Any(y => y.SameReaction(reaction) && y.IsBalanced));

    private static string Working(ChemicalEquation equation, bool arabic, bool balanced = true) => balanced
        ? arabic ? $"في المعادلة {equation.Text} عدد ذرات كل عنصر متساوٍ على الطرفين." : $"In {equation.Text} each element has the same number of atoms on both sides."
        : arabic ? $"في المعادلة {equation.Text} عدد ذرات عنصر واحد على الأقل مختلف بين الطرفين." : $"In {equation.Text} at least one element has different numbers of atoms on the two sides.";

    private static AnswerJudgement Atoms(LearningQuestion question, IReadOnlyList<string> passages, bool arabic, string name, bool oneMolecule)
    {
        // Only a lesson that works with formulas, one formula in the question, and one element that ORBIT knows.
        if (ChemicalFormula.Read(question.Prompt.Trim()) is not null || !passages.Any(x => ChemicalEquation.Formulas(x).Count > 0) || ChemicalEquation.Find(question.Prompt).Count > 0 ||
            ChemicalEquation.Formulas(question.Prompt) is not [var formula] || Symbol(name) is not { } element) return AnswerJudgement.NotDecided;
        if (oneMolecule && formula.Coefficient > 1) return AnswerJudgement.NotDecided;
        var each = formula.Atoms.GetValueOrDefault(element);
        var total = each * formula.Coefficient;
        var result = AnswerValidators.Judge(question, text => SchoolQuantities.Read(SchoolQuantities.WordsToDigits(ArabicText.Normalize(text))) is [{ Unit.Length: 0, Grouped: false } one] ? one.Value == total : null);
        return new(result, null, result == NumericKeyResult.Proven ? $"{element}: {formula.Coefficient} × {each} = {total}" : null);
    }

    private static string? Symbol(string name) => Elements.GetValueOrDefault(name) ?? (name.StartsWith("ال", StringComparison.Ordinal) ? Elements.GetValueOrDefault(name[2..]) : null);
}
