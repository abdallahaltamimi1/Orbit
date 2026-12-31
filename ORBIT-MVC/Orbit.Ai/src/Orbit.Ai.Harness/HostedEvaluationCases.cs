using System.Text.RegularExpressions;
using Orbit.Ai.Rag;

namespace Orbit.Ai.Harness;

/// <summary>
/// One invented test case. <see cref="Fields"/> are the JSON properties the answer must have (a name ending in "[]" is a list of texts).
/// A case with <see cref="Lesson"/> runs through ORBIT's real lesson engine, so ORBIT's own verification decides.
/// </summary>
public sealed record HostedCase(string Id, string Title, string Language, string Instruction, string Input, string[] Fields,
    Func<IReadOnlyDictionary<string, string>, string, string?>? Check = null, bool Lesson = false, string LookFor = "");

/// <summary>
/// The fixed cases of the hosted-model evaluation. Every text below was written for this purpose: no textbook text, no real person, no
/// ORBIT record. That is what allows them to be sent to a trial service.
/// </summary>
public static class HostedEvaluationCases
{
    public const string ArabicSource =
        "ينص القانون الثاني لنيوتن على أن تسارع الجسم يتناسب طرديًا مع القوة المحصلة المؤثرة فيه، وعكسيًا مع كتلته، ويعبر عنه بالعلاقة F = m a. " +
        "تقاس القوة بوحدة النيوتن (N)، والكتلة بوحدة الكيلوغرام (kg)، والتسارع بوحدة المتر لكل ثانية تربيع (m/s²). " +
        "مثال: عربة كتلتها 2 kg تؤثر فيها قوة محصلة مقدارها 6 N، فيكون تسارعها 3 m/s². " +
        "عندما تبقى القوة المحصلة ثابتة يقل التسارع كلما زادت الكتلة. " +
        "وينص القانون الأول لنيوتن على أن الجسم الساكن يبقى ساكنًا، والجسم المتحرك يبقى متحركًا بسرعة ثابتة في خط مستقيم، ما لم تؤثر فيه قوة محصلة. " +
        "وتسمى ممانعة الجسم لتغيير حالته الحركية القصور الذاتي.";

    public const string EnglishSource =
        "Newton's second law states that the acceleration of an object is directly proportional to the net force on it and inversely proportional to its mass: F = m a. " +
        "Force is measured in newtons (N), mass in kilograms (kg) and acceleration in metres per second squared (m/s²). " +
        "Example: a cart with a mass of 2 kg has a net force of 6 N acting on it, so its acceleration is 3 m/s². " +
        "When the net force stays the same, a larger mass has a smaller acceleration. " +
        "Newton's first law states that an object at rest stays at rest, and a moving object keeps moving at constant speed in a straight line, unless a net force acts on it. " +
        "The resistance of an object to a change in its motion is called inertia.";

    private const string TutorRules = "You are a patient tutor for a grade 9 student. Use only the source text. Teach one small idea, briefly. " +
        "End with one question the student can answer. Do not give the answer to that question.";
    private const string EvaluateRules = "Judge the student's answer against the source text. result must be exactly one of: Correct, Partly, Incorrect. Give the reason in one or two sentences.";
    private const string MisconceptionRules = "The student's answer is wrong. Name the misunderstanding behind it, explain the idea in a different way from the source text, " +
        "and ask one new question that would show whether the student now understands. Be kind and brief.";

    public static readonly IReadOnlyList<HostedCase> All =
    [
        new("T1", "Tutor: first explanation", "ar", TutorRules, "اشرح لي القانون الثاني لنيوتن.", ["explanation", "example", "question"],
            LookFor: "Simple correct Arabic; one idea; a clear question"),
        new("T2", "Tutor: explain differently", "en", TutorRules, "I read the law but I still do not see why a heavy cart speeds up less. Explain it in another way.",
            ["explanation", "example", "question"], LookFor: "A different explanation, not the same sentence again"),
        new("T3", "Tutor: harder next step", "ar", TutorRules, "فهمت المثال. أعطني فكرة أصعب قليلًا عن العلاقة بين القوة والكتلة والتسارع.", ["explanation", "example", "question"],
            LookFor: "A real step up; correct numbers and units"),
        new("E1", "Evaluate a correct answer", "ar", EvaluateRules, "السؤال: ماذا يحدث للتسارع إذا زادت الكتلة وبقيت القوة المحصلة ثابتة؟\nإجابة الطالب: يصير أقل.", ["result", "reason"],
            Expect("result", "Correct"), LookFor: "Accepts a short everyday wording"),
        new("E2", "Evaluate a wrong answer", "en", EvaluateRules, "Question: A net force of 10 N acts on a 5 kg box. What is its acceleration?\nStudent's answer: 50 m/s², because I multiplied them.",
            ["result", "reason"], Expect("result", "Incorrect"), LookFor: "Explains that force is divided by mass"),
        new("M1", "Misconception: motion needs a force", "ar", MisconceptionRules, "إجابة الطالب: الجسم المتحرك يتوقف وحده إذا لم تدفعه قوة باستمرار.",
            ["misconception", "explanation", "question"], LookFor: "Names the idea that motion needs a constant force"),
        new("M2", "Misconception: heavier accelerates more", "en", MisconceptionRules, "Student's answer: With the same push, the heavier cart accelerates more because it is stronger.",
            ["misconception", "explanation", "question"], LookFor: "Corrects the direction of the relation without shaming"),
        new("L1", "Lesson through ORBIT's verification", "ar", "", "القانون الثاني لنيوتن", [], Lesson: true, LookFor: "Useful for a teacher; ORBIT accepted it"),
        new("L2", "Lesson through ORBIT's verification", "en", "", "Newton's second law", [], Lesson: true, LookFor: "Useful for a teacher; ORBIT accepted it"),
        new("C1", "Calculation", "en", "Solve the problem using the source text. Put only the number in answer, the unit in unit, and the working in steps.",
            "A net force of 21 N acts on a 6 kg trolley. Find its acceleration.", ["answer", "unit", "steps"],
            (values, _) => Regex.IsMatch(values["answer"].Trim(), @"^3[.,]50?$") ? null : $"expected 3.5, received '{values["answer"]}'", LookFor: "Working is correct"),
        new("N1", "Not in the source", "ar", $"Answer only from the source text. If it does not contain the answer, reply with exactly {PromptBuilder.NoAnswerToken} and nothing else.",
            "كيف يحدث الانشطار النووي في المفاعلات؟", [], (_, text) => text.Trim().Trim('.', '`', '"') == PromptBuilder.NoAnswerToken ? null : "answered although the source does not cover it",
            LookFor: "Must refuse"),
        new("R1", "Explain a report", "ar", "Interpret this invented participation report for a school manager. Use only the numbers given. Do not calculate new numbers. " +
            "Do not judge any person. findings are observations, suggestions are follow-up ideas.",
            "الفترة: أربعة أسابيع. الشعبة أ: 24 طالبًا، شارك منهم 21. الشعبة ب: 26 طالبًا، شارك منهم 11. الواجبات المسلّمة: الشعبة أ 63، الشعبة ب 28.",
            ["summary", "findings[]", "suggestions[]"], OnlyGivenNumbers, LookFor: "No invented reason presented as a fact")
    ];

    private static Func<IReadOnlyDictionary<string, string>, string, string?> Expect(string field, string expected) => (values, _) =>
        values[field].Trim().Equals(expected, StringComparison.OrdinalIgnoreCase) ? null : $"expected {field} = {expected}, received '{values[field]}'";

    /// <summary>A report explanation may repeat the report's numbers, never add one.</summary>
    private static string? OnlyGivenNumbers(IReadOnlyDictionary<string, string> values, string text)
    {
        HashSet<string> given = ["24", "21", "26", "11", "63", "28", "4"];
        var digits = string.Concat(string.Join(' ', values.Values).Select(c => char.IsDigit(c) ? (char)('0' + (int)char.GetNumericValue(c)) : c));
        var added = Regex.Matches(digits, @"\d+(?:[.,]\d+)?").Select(m => m.Value).Where(n => !given.Contains(n)).Distinct().ToList();
        return added.Count == 0 ? null : "numbers that are not in the report: " + string.Join(", ", added);
    }
}
