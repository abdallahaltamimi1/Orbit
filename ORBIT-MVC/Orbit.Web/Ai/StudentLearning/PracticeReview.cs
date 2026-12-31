using Orbit.Ai.Rag;
using Orbit.Ai.Text;
using Orbit.Web.Ai.StudentLearning.Numeric;
using Orbit.Web.Ai.StudentLearning.Tutor;

namespace Orbit.Web.Ai.StudentLearning;

/// <summary>
/// Explains a finished practice question from the lesson the student already read. Nothing is generated here: the explanation is a sentence of the checked
/// lesson, and the idea is one of its headings. Without a clear match there is none, never a guess.
/// </summary>
public static class PracticeReview
{
    /// <summary>The text of the correct answer: the choice itself, or the expected words.</summary>
    public static string Answer(LearningQuestion question) =>
        question.Kind == "MC" && int.TryParse(question.CorrectAnswer, out var number) ? question.Options.ElementAtOrDefault(number - 1) ?? "" : question.CorrectAnswer;

    /// <summary>The sentence of the lesson that states the answer, otherwise the one that is clearly about the same question, or null.</summary>
    public static string? Why(LearningState state, LearningQuestion question)
    {
        // A calculation is explained by its steps, not by a sentence about the topic.
        if (NumericProblem.IsNumeric(question.Prompt, Answer(question)) && NumericProblem.Solve(question.Prompt, Answer(question)) is { } solution) return solution.Working.Replace("\n", " ; ");
        var answer = Words(Answer(question));
        var asked = Words(question.Prompt);
        if (answer.Count == 0) return null;
        var sentences = Ideas(state).SelectMany(idea => LessonClaimSupport.Sentences(TutorText.Clean(idea.Text))).Select(sentence => sentence.Trim())
            .Where(sentence => sentence.Length is > 15 and < 320)
            .Select(sentence => (Text: sentence, Words: Words(sentence)))
            .Select(x => (x.Text, HasAnswer: answer.IsSubsetOf(x.Words), Shared: x.Words.Intersect(asked).Count(word => word.Length > 3)))
            .OrderByDescending(x => x.Shared).ToList();
        return sentences.FirstOrDefault(x => x is { HasAnswer: true, Shared: >= 2 }).Text ?? sentences.FirstOrDefault(x => x.Shared >= 3).Text;
    }

    /// <summary>The idea of the lesson this question belongs to, or null when no idea clearly fits.</summary>
    public static string? Idea(LearningState state, LearningQuestion question)
    {
        var words = Words(question.Prompt + " " + Answer(question));
        return Ideas(state).Select(idea => (idea.Name, Shared: Words(idea.Name + " " + idea.Text).Intersect(words).Count()))
            .Where(x => x.Shared >= 2).OrderByDescending(x => x.Shared).Select(x => x.Name).FirstOrDefault();
    }

    /// <summary>The ideas the student read: of the written lesson, of interactive learning, or the single explanation.</summary>
    private static IEnumerable<(string Name, string Text)> Ideas(LearningState state)
    {
        foreach (var scene in state.Lesson?.Scenes.Where(s => s.Id?.StartsWith("concept-", StringComparison.Ordinal) == true) ?? [])
            yield return (PersonalLessonBuilder.WithoutMarkers(PersonalLessonBuilder.Heading(scene)), PersonalLessonBuilder.WithoutMarkers(PersonalLessonBuilder.PlainText(scene)));
        foreach (var concept in state.Tutor?.Concepts ?? [])
            yield return (concept.Name, string.Join(' ', state.Tutor!.Steps.Where(s => s.Concept == concept.Key && s.Kind is "Explain" or "Reteach").Select(s => s.Text)));
        if (state.Lesson is null && state.Tutor is null && state.Explanation is { } text) yield return ("", text);
    }

    private static HashSet<string> Words(string text) => [.. ArabicText.Normalize(text).ToLowerInvariant()
        .Split([' ', '\n', '\t', '.', ',', '،', ':', ';', '؛', '!', '?', '؟', '(', ')', '"', '«', '»', '|'], StringSplitOptions.RemoveEmptyEntries).Where(word => word.Length > 1 || char.IsDigit(word[0]) || char.IsAsciiLetter(word[0]))
        .Select(word => word.Length > 4 && word.StartsWith("ال", StringComparison.Ordinal) ? word[2..] : word)];
}
