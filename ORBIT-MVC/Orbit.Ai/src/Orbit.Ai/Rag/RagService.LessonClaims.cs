using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;

namespace Orbit.Ai.Rag;

/// <summary>Claim-level verification of teacher documents (see <see cref="LessonVerifier"/>), kept apart from the student solvers.</summary>
public sealed partial class RagService
{
    /// <summary>
    /// Verifies a generated teacher document. A regenerated single section (SECTION_ONLY) needs one evidence fact; a whole document two.
    /// Statements in another language than the sources are translated in ONE short call (only those lines, never the whole document).
    /// </summary>
    private async Task<LessonVerdict> CheckLessonClaimsAsync(string text, AiRequest request, string lang,
        IReadOnlyList<RetrievedChunk> chunks, CancellationToken ct)
    {
        // Passages of non-curriculum sources never go to a non-local embedding provider (see EmbeddingPrivacy); the check then falls back to
        // its lexical comparison, which is stricter, never to skipping a check.
        var embeddings = EmbeddingPrivacy.MayEmbed(_embeddings, chunks.Select(c => c.Source.Scope)) ? _embeddings : null;
        var verifier = new LessonVerifier(new SourceSupport(embeddings, _embeddings?.DefaultModel),
            (lines, target, token) => TranslateLinesAsync(lines, target, request.Model, request.Task.ToString(), token));
        var minEvidence = request.Input.StartsWith("SECTION_ONLY", StringComparison.Ordinal) ? 1 : 2;
        var verdict = await verifier.VerifyAsync(text, request.RetrievalQuery ?? request.Input, chunks, minEvidence, ct, request.Pages);
        _log.LogInformation("AI lesson verification task={Task} supported={Supported} reason={Reason} statements={Statements} embedded={Embedded} " +
            "semanticMs={SemanticMs} translations={Translations}", request.Task, verdict.Supported, verdict.Reason, verdict.CheckedStatements,
            verdict.EmbeddedTexts, (int)verdict.SemanticTime.TotalMilliseconds, verdict.Translations);
        return verdict;
    }

    /// <summary>
    /// Translates a few short lines into the sources' language for checking only. Returns null when a line is missing or a number changed
    /// (then the caller refuses: a check that cannot be done is never skipped).
    /// </summary>
    private async Task<IReadOnlyList<string>?> TranslateLinesAsync(IReadOnlyList<string> lines, string targetLanguage, string? model, string purpose, CancellationToken ct,
        bool numberWords = false)
    {
        // Step 4: at most TranslationBatch lines per call. One call for a whole Create lesson (69 cited lines in the Step 3 real run) hit the
        // 800-token cap after 36 lines, so a complete lesson was refused as "could not be compared". Every line is still checked exactly as before.
        var result = new List<string>();
        for (var start = 0; start < lines.Count; start += TranslationBatch)
        {
            var batch = await TranslateBatchAsync(lines.Skip(start).Take(TranslationBatch).ToList(), targetLanguage, model, purpose, ct, numberWords);
            if (batch is null) return null;
            result.AddRange(batch);
        }
        return result;
    }

    private const int TranslationBatch = 12;

    private async Task<IReadOnlyList<string>?> TranslateBatchAsync(IReadOnlyList<string> lines, string targetLanguage, string? model, string purpose, CancellationToken ct,
        bool numberWords = false)
    {
        var target = targetLanguage == "ar" ? "Arabic" : targetLanguage == "en" ? "English" : null;
        if (target is null) return null;
        var numbered = string.Join("\n", lines.Select((line, i) => $"{i + 1}. {line}"));
        var reply = await _chat.ChatAsync(new ChatRequest(
        [
            // Starts with "Translate the user's" like the retrieval translation, so the scripted verification provider answers both alike.
            new ChatMessage(ChatRole.System, $"Translate the user's numbered lines into {target} for source verification only. " +
                "Return the same numbers, one line each, and keep every number, unit and formula unchanged. Output only the numbered lines."),
            new ChatMessage(ChatRole.User, numbered)
        ], model, Temperature: 0, MaxOutputTokens: 90 * lines.Count + 60, Purpose: purpose), ct);
        var translated = NumberedLines(reply.Text);
        var result = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (!translated.TryGetValue(i + 1, out var line) || !(numberWords ? SameMarkersAndNumberValues(lines[i], line) : SameMarkersAndNumbers(lines[i], line))) return null;
            result.Add(line);
        }
        return result;
    }

    [GeneratedRegex(@"(?m)^\s*(\d{1,3})\s*[.)\-:]\s*(.+?)\s*$")] private static partial Regex NumberedLineRx();

    /// <summary>"1. text" lines by number (Arabic-Indic digits included). A number that appears twice keeps its first line.</summary>
    private static Dictionary<int, string> NumberedLines(string text)
    {
        var lines = new Dictionary<int, string>();
        foreach (Match m in NumberedLineRx().Matches(text))
        {
            var number = 0;
            foreach (var digit in m.Groups[1].Value) number = number * 10 + (int)char.GetNumericValue(digit);
            lines.TryAdd(number, m.Groups[2].Value);
        }
        return lines;
    }

    // Arabic-Indic (٠-٩) and Eastern Arabic-Indic (۰-۹) digits inside a citation marker, for example "[S١]" or "[S١، S٢]".
    [GeneratedRegex(@"\[S[\dS\s,،;]+\]")] private static partial Regex AnyDigitMarkerRx();

    /// <summary>
    /// "[S١]" means "[S1]". The marker parsers use int.Parse, which only reads ASCII digits and throws on others (an HTTP 500 before this),
    /// so the digits inside markers are converted once, before any marker is read. Text outside markers is not changed.
    /// </summary>
    internal static string AsciiMarkerDigits(string text) =>
        AnyDigitMarkerRx().Replace(text, m => string.Concat(m.Value.Select(ch =>
            char.IsDigit(ch) && ch is not (>= '0' and <= '9') ? (char)('0' + (int)char.GetNumericValue(ch)) : ch)));
}
