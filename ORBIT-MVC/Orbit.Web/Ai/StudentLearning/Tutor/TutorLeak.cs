using Orbit.Ai.Calculation;
using Orbit.Ai.Rag;

namespace Orbit.Web.Ai.StudentLearning.Tutor;

/// <summary>
/// Whether something the student can read already gives the answer of a question. Quantities are compared by value and unit, so "4000 g" and "4 kg" are
/// the same. The rules know no topic: they hold for every example and question, written by ORBIT or by the model.
/// </summary>
public static class TutorLeak
{
    /// <summary>With this share of the answer's words in one sentence of the example, the student only has to copy the sentence.</summary>
    private const double SaysAnswer = 0.9;

    /// <summary>
    /// True when one of the texts prints the numerical answer, uses two quantities of the question (then the third one follows from the example), or says the
    /// answer in a sentence with the same words.
    /// </summary>
    public static bool Reveals(string prompt, string expected, IEnumerable<string> shown)
    {
        var results = Read(expected);
        var own = Distinct([.. Read(prompt), .. results]);
        foreach (var text in shown)
        {
            var known = Read(text);
            if (results.Any(x => known.Any(y => SchoolQuantities.Same(x, y)))) return true;
            if (own.Count(x => known.Any(y => SchoolQuantities.Same(x, y))) >= 2) return true;
            if (results.Count == 0 && Says(text, expected, prompt)) return true;
        }
        return false;
    }

    private static bool Says(string text, string expected, string prompt)
    {
        var terms = SourceSupport.ContentTerms(TutorText.Clean(expected));
        // Every word of the answer also stands in the question ("which of the two ..."): shared words prove nothing then.
        if (terms.Count < 3 || terms.All(SourceSupport.ContentTerms(prompt).Contains)) return false;
        return LessonClaimSupport.Sentences(TutorText.Clean(text)).Any(x => SourceSupport.LexicalCoverage(terms, x) >= SaysAnswer);
    }

    /// <summary>Quantities with a unit. A bare number, such as "two forces", is no result of a calculation.</summary>
    private static List<SchoolQuantity> Read(string text) => SchoolQuantities.Read(TutorText.Clean(text)).Where(x => x.Unit.Length > 0).ToList();

    private static List<SchoolQuantity> Distinct(List<SchoolQuantity> all) => all.Where((x, i) => !all.Take(i).Any(y => SchoolQuantities.Same(x, y))).ToList();
}

/// <summary>What the student has seen so far, for new examples and questions.</summary>
/// <param name="Examples">Examples and explanations. A new question must not be answered by one of them.</param>
/// <param name="Numbers">Everything with numbers, earlier questions included. The same numbers are not used again.</param>
/// <param name="Waiting">Questions that are still to be answered. A new example must not answer one of them.</param>
public sealed record TutorSeen(IReadOnlyCollection<string> Examples, IReadOnlyCollection<string> Numbers, IReadOnlyCollection<TutorQuestion> Waiting)
{
    public static readonly TutorSeen Nothing = new([], [], []);

    public bool AllowsQuestion(string prompt, string expected) => !TutorText.SameNumbers(prompt + " " + expected, Numbers) && !TutorLeak.Reveals(prompt, expected, Examples);
    public bool AllowsExample(string text) => !TutorText.SameNumbers(text, Numbers) && !Waiting.Any(x => TutorLeak.Reveals(x.Prompt, x.Expected, [text]));
}
