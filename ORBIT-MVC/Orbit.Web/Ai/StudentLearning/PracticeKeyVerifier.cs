using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Rag;
using Orbit.Ai.Text;

namespace Orbit.Web.Ai.StudentLearning;

/// <summary>
/// Verifies a generated key without sending that key to the second solving pass.
/// Recognized numerical questions use the deterministic calculator; other questions
/// require a separate source-grounded answer and an exact normalized match.
/// </summary>
public static partial class PracticeKeyVerifier
{
    [GeneratedRegex(@"(?<![\p{L}\p{N}])\d+(?:[.,]\d+)?(?:[eE][+-]?\d+)?")]
    private static partial Regex Number();
    [GeneratedRegex(@"\[S\d+\]")]
    private static partial Regex Marker();
    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?<value>[0-9٠-٩۰-۹]+(?:[.,٫][0-9٠-٩۰-۹]+)?)\s*(?<unit>[A-Za-zµμ]+(?:[/·*][A-Za-zµμ]+(?:\^?[0-9]+)?)*)")]
    private static partial Regex Quantity();
    [GeneratedRegex(@"[A-Za-zµμ]+(?:[/·*][A-Za-zµμ]+(?:\^?[0-9]+)?)*")]
    private static partial Regex UnitCandidate();
    [GeneratedRegex(@"^\s*(?<expression>[0-9٠-٩۰-۹.,٫\s×*^eE+-]+)")]
    private static partial Regex AnswerExpression();

    public static bool? VerifyCalculation(LearningQuestion question)
    {
        var prompt = ArabicText.Normalize(question.Prompt).Replace('٫', '.');
        var proposed = question.Kind == "MC" && int.TryParse(question.CorrectAnswer, out var index)
            ? question.Options.ElementAtOrDefault(index - 1) : question.CorrectAnswer;
        if (prompt.Contains("significant", StringComparison.Ordinal) || prompt.Contains("معنوي", StringComparison.Ordinal))
        {
            var numbers = Number().Matches(prompt).Select(m => m.Value).ToList();
            if (numbers.Count != 1) return null;
            var expected = ScientificCalculator.CountSignificantFigures(numbers[0]);
            if (expected == 0) return null;
            return int.TryParse(ArabicText.Normalize(proposed ?? ""), out var value) && value == expected;
        }
        if (!prompt.Contains("convert", StringComparison.Ordinal) &&
            !prompt.Contains("حول", StringComparison.Ordinal) &&
            !prompt.Contains("تحويل", StringComparison.Ordinal)) return null;
        var quantity = Quantity().Match(question.Prompt);
        if (!quantity.Success || !decimal.TryParse(ArabicText.Normalize(quantity.Groups["value"].Value)
                .Replace('٫', '.'), System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out var input)) return null;
        var from = quantity.Groups["unit"].Value;
        var target = UnitCandidate().Matches(question.Prompt[(quantity.Index + quantity.Length)..])
            .Select(m => m.Value).LastOrDefault(unit =>
                ScientificCalculator.TryConvert(input, from, unit, out _));
        if (target is null || !ScientificCalculator.TryConvert(input, from, target, out var conversion)) return null;
        var match = AnswerExpression().Match(proposed ?? "");
        if (!match.Success || !ScientificCalculator.TryEvaluate(match.Groups["expression"].Value, out var stated))
            return false;
        var statedUnit = (proposed ?? "")[match.Length..].Trim();
        return stated == conversion.Value && (statedUnit.Length == 0 || statedUnit == target);
    }

    public static bool VerifyIndependent(IReadOnlyList<LearningQuestion> questions, AiAnswer independent)
    {
        if (!independent.IsSuccess || independent.Citations.All(c => !c.Cited)) return false;
        var lines = independent.Text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length != questions.Count) return false;
        for (var i = 0; i < questions.Count; i++)
        {
            var calculation = VerifyCalculation(questions[i]);
            if (calculation is false) return false;
            var parts = lines[i].Split('|', 2, StringSplitOptions.TrimEntries);
            if (calculation is true) continue;
            if (parts.Length != 2 || parts[0] != questions[i].Kind || !Marker().IsMatch(parts[1])) return false;
            var answered = Marker().Replace(parts[1], "").Trim();
            var expected = questions[i].Kind == "MC" && int.TryParse(questions[i].CorrectAnswer, out var index)
                ? questions[i].Options.ElementAtOrDefault(index - 1) : questions[i].CorrectAnswer;
            if (Normalize(answered) != Normalize(expected ?? "")) return false;
            var cited = Marker().Matches(parts[1]).Select(m => m.Value.Trim('[', ']'));
            if (!cited.Any(marker => independent.Citations.Any(c => c.Cited && c.Marker == marker &&
                    Normalize(c.Excerpt).Contains(Normalize(answered), StringComparison.Ordinal)))) return false;
        }
        return true;
    }

    /// <summary>One question per independent call avoids a small model dropping or merging line prefixes.</summary>
    public static bool VerifySingle(LearningQuestion question, AiAnswer independent)
    {
        if (!independent.IsSuccess || independent.Citations.All(c => !c.Cited)) return false;
        if (VerifyCalculation(question) is false) return false;
        var text = Marker().Replace(independent.Text, "").Trim().TrimEnd('.', '!', '?', '؟');
        var expected = question.Kind == "MC" && int.TryParse(question.CorrectAnswer, out var index)
            ? question.Options.ElementAtOrDefault(index - 1) : question.CorrectAnswer;
        if (Normalize(text) != Normalize(expected ?? "")) return false;
        var cited = Marker().Matches(independent.Text).Select(m => m.Value.Trim('[', ']'));
        return cited.Any(marker => independent.Citations.Any(c => c.Cited && c.Marker == marker &&
            Normalize(c.Excerpt).Contains(Normalize(text), StringComparison.Ordinal)));
    }

    public static string VerificationRequest(LearningQuestion question, string language)
    {
        var choice = question.Kind == "MC";
        var direction = language == "ar"
            ? (choice ? "اختر خيارا واحدا صحيحا من المصادر المعتمدة وانسخ نصه حرفيا دون أي كلمة إضافية، ثم أضف رمز مصدره [S1]. لا تكتب رقم الخيار أو السؤال أو الشرح. إذا لم يدعم المصدر أي خيار فاكتب NO_ANSWER_IN_SOURCES."
                : "حل السؤال التالي من المصادر المعتمدة فقط. اكتب نص الإجابة فقط ثم رمز مصدرها [S1]. لا تكرر السؤال ولا تشرح. إذا لم يرد الجواب في المصادر فاكتب NO_ANSWER_IN_SOURCES.")
            : (choice ? "Choose one correct option from the approved sources. Copy its text exactly, with no extra words, then its source marker [S1]. Do not output the option number, question, or explanation. If no option is supported, write NO_ANSWER_IN_SOURCES."
                : "Solve the following question from approved sources only. Write only the answer text followed by its source marker [S1]. Do not repeat the question or explain. If unsupported, write NO_ANSWER_IN_SOURCES.");
        return direction + "\n" + (question.Kind == "MC"
            ? question.Prompt + "\n" + string.Join("\n", question.Options.Select((option, i) => $"{i + 1}. {option}"))
            : question.Prompt);
    }

    public static string VerificationRequest(IReadOnlyList<LearningQuestion> questions, string language)
    {
        var direction = language == "ar"
            ? "حل الأسئلة التالية من المصادر المعتمدة فقط. لا تخمن. اكتب سطرا لكل سؤال بالشكل MC|نص الخيار الصحيح [S1] أو SHORT|الجواب القصير [S1]. لا تشرح."
            : "Solve these questions only from the approved sources. Do not guess. Write one line per question as MC|exact correct option text [S1] or SHORT|short answer [S1]. Do not explain.";
        return direction + "\n" + string.Join("\n", questions.Select(q => q.Kind == "MC"
            ? $"MC|{q.Prompt}|{string.Join('|', q.Options)}"
            : $"SHORT|{q.Prompt}"));
    }

    private static string Normalize(string text) =>
        new(ArabicText.Normalize(text).Where(char.IsLetterOrDigit).ToArray());
}
