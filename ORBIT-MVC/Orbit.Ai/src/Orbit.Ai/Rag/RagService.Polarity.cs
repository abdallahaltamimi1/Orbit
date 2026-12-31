using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;

namespace Orbit.Ai.Rag;

/// <summary>The "not / always / only / unless" check for the student texts that have no line-by-line verification of their own.</summary>
public sealed partial class RagService
{
    /// <summary>The tutor is checked in <see cref="LessonVerifier"/>. An answer whose key the caller confirms itself is no text for a student.</summary>
    private static bool IsStudentText(AiRequest request) => request.Principal.Role == AiRole.Student && !request.KeyCheckedByCaller &&
        request.Task is EducationalTask.Explain or EducationalTask.Summarize or EducationalTask.Hint or EducationalTask.AnswerQuestion;

    /// <summary>
    /// The text without the sentences that contradict their source, or null when nothing with a source is left. A sentence in another language than its
    /// source has no words in common with it and cannot be compared here.
    /// </summary>
    private string? WithoutOpposites(string text, string language, IReadOnlyList<RetrievedChunk> chunks)
    {
        var refused = new List<RefusedSentence>();
        var cited = MarkerRx().IsMatch(text);
        foreach (var (start, length) in LessonClaimSupport.SentenceSpans(text))
        {
            var sentence = text.Substring(start, length);
            var markers = LessonClaimSupport.Markers(sentence, chunks.Count);
            var sources = chunks.Where((x, i) => x.Source.Language == language && (markers.Count == 0 || markers.Contains(i + 1))).Select(x => x.Chunk.Text).ToList();
            if (sources.Count == 0 || markers.Count == 0 && LessonContentCheck.IsOnPurpose(sentence)) continue;
            if (SourcePolarity.Conflict(sentence, sources, cited: markers.Count > 0) is { } conflict) refused.Add(new(start, length, conflict));
        }
        if (refused.Count == 0) return text;
        _log.LogInformation("AI sentences left out reason=polarity count={Count} kinds={Kinds}", refused.Count, string.Join(",", refused.Select(x => x.Reason).Distinct()));
        foreach (var sentence in refused.OrderByDescending(x => x.Start)) text = text.Remove(sentence.Start, sentence.Length);
        text = Regex.Replace(Regex.Replace(text, @"(?m)^[ \t\-*•]+\r?$", ""), @"\n{3,}", "\n\n").Trim();
        // An explanation must keep a source; a hint may have none from the start.
        return MarkerRx().IsMatch(text) || !cited && text.Any(char.IsLetter) ? text : null;
    }
}
