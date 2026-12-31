using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Text;

namespace Orbit.Ai.Rag;

/// <summary>One verified curriculum fact a teacher document relies on: the source it cites ([S#] number), the fact, and the passage window that supports it.</summary>
public sealed record LessonEvidence(int Source, string Fact, string Passage);

/// <summary>The verifier's decision, with the cleaned text and the cost figures used by the performance report. Never logs lesson text.</summary>
public sealed record LessonVerdict(bool Supported, string Text, IReadOnlyList<LessonEvidence> Evidence, string? Reason,
    int Translations, int EmbeddedTexts, TimeSpan SemanticTime, int CheckedStatements)
{
    /// <summary>Create format only: every sentence of the checked text that was refused, so exactly those can be rewritten and checked again.</summary>
    public IReadOnlyList<RefusedSentence> Refused { get; init; } = [];

    /// <summary>Create format only: lines that named a source which does not say them. They lost their marker and stay, so a person has to look at them.</summary>
    public IReadOnlyList<string> Unsupported { get; init; } = [];

    /// <summary>
    /// Every sentence that lost its source because the source does not say it, also one that reads like a classroom action, and also when other sentences
    /// were refused. Whoever keeps sources outside the text must drop them here too.
    /// </summary>
    public IReadOnlyList<RefusedSentence> Unproven { get; init; } = [];
}

/// <summary>A refused sentence: its place in the checked text, and why it was refused.</summary>
public sealed record RefusedSentence(int Start, int Length, string Reason);

/// <summary>
/// Verifies a generated teacher document claim by claim. Two formats exist:
///
/// EVIDENCE format (Prepare Lesson): the educational fields carry NO citation markers; after them an "Evidence:" block lists the
/// curriculum facts the plan relies on, each "- [S#] fact copied from that source". Then:
///   1. every evidence fact must be supported by the passage it cites (strict numbers/units/formulas, at least 3 content words or a
///      verified formula/quantity, and enough words - or meaning plus some words - of THAT passage; another passage does not count);
///   2. EVERY sentence of the fields is checked on its own: formulas, quantities and significant numbers must come from the sources or
///      the verified evidence, and any definition / rule / relationship must be supported by the evidence or the retrieved passages.
///      Ordinary classroom instructions need no source. So a few verified facts can never hide an unsupported claim elsewhere.
/// INLINE format (Create Lesson, regenerated sections): markers follow the sentences they support. A cited sentence must be supported
/// by its own passage; if it is not, it is refused when it states a definition/rule/relationship, or its decorative marker is removed
/// when it is a classroom action. Uncited definitions are checked against all passages. At least one cited statement must verify.
///
/// Example: "يقيس الطلبة طول الطاولة بالمسطرة" needs no source; "الأرقام المعنوية هي الأرقام الناتجة عن القياس" must be supported;
/// "record 12.3456 g" is refused unless the number is printed in the sources.
/// </summary>
public sealed partial class LessonVerifier(SourceSupport support,
    Func<IReadOnlyList<string>, string, CancellationToken, Task<IReadOnlyList<string>?>> translate)
{
    /// <summary>A Create lesson: in its classroom lines the statement is compared with the source without the words of the action around it.</summary>
    public bool Classroom { get; init; }

    /// <summary>
    /// Text that a student reads without a teacher in between. A sentence whose "not", "always", "only" or "unless" differs from its own source sentence is
    /// refused (<see cref="SourcePolarity"/>). Without this it only lost its source marker, or passed because of a neighbouring sentence.
    /// </summary>
    public bool ForStudent { get; init; }

    [GeneratedRegex(@"(?m)^[ \t>*#_\-•]*\**[ \t]*Evidence[ \t]*\**[ \t]*[:：][ \t]*\**")] private static partial Regex EvidenceLabel();
    // " - [S2]" or " - \"..." after text on the same line: the start of the next evidence item.
    [GeneratedRegex(@"(?<=\S)[ \t]+-[ \t]+(?=[""“«]?[ \t]*\[S\d+\]|[""“«])")] private static partial Regex ItemOnSameLine();

    /// <summary>Whether a document uses the evidence format.</summary>
    public static bool HasEvidenceBlock(string text) => EvidenceLabel().IsMatch(text);

    private static string LanguageOf(string text) => ArabicText.ArabicRatio(text) >= 0.4 ? "ar" : "en";

    /// <param name="lesson">The selected lesson's printed pages when known (from curriculum extraction). Then the evidence must come from
    /// those pages, and the numbers, examples and definitions of the fields are checked only against those pages and the evidence:
    /// content from another lesson is refused even when the textbook contains it.</param>
    public async Task<LessonVerdict> VerifyAsync(string text, string topic, IReadOnlyList<RetrievedChunk> chunks, int minEvidence,
        CancellationToken ct, Retrieval.PageHint? lesson = null)
    {
        var languages = chunks.Select(c => c.Source.Language).Distinct().ToList();
        if (languages.Count != 1) return Refuse(text, "sources in more than one language");
        return HasEvidenceBlock(text)
            ? await EvidenceFormatAsync(text, topic, languages[0], chunks, minEvidence, lesson, ct)
            : await InlineFormatAsync(text, topic, languages[0], chunks, ct);
    }

    private static bool InLesson(RetrievedChunk chunk, Retrieval.PageHint? lesson) =>
        lesson is not { HasRange: true } ||
        (chunk.Source.Id == lesson.SourceId && chunk.Chunk.PageEnd >= lesson.From && chunk.Chunk.PageStart <= lesson.To);

    private int translations;
    private TimeSpan semanticTime;
    private int checkedStatements;

    private LessonVerdict Refuse(string text, string reason) =>
        new(false, text, [], reason, translations, support.EmbeddedTexts, semanticTime, checkedStatements);

    // ---- Evidence format ---------------------------------------------------------------------------------------------

    private async Task<LessonVerdict> EvidenceFormatAsync(string text, string topic, string sourceLanguage,
        IReadOnlyList<RetrievedChunk> chunks, int minEvidence, Retrieval.PageHint? lesson, CancellationToken ct)
    {
        var label = EvidenceLabel().Match(text);
        var lessonChunks = chunks.Where(c => InLesson(c, lesson)).ToList();
        if (lessonChunks.Count == 0) return Refuse(text, "no passage of the selected lesson was retrieved");
        var body = LessonClaimSupport.WithoutMarkers(text[..label.Index]).TrimEnd();
        var items = new List<(List<int> Markers, string Fact, string Raw)>();
        // Several items written on one line ("- [S1] … - [S2] …") are split so each is checked on its own.
        var evidenceText = ItemOnSameLine().Replace(text[(label.Index + label.Length)..], "\n- ");
        foreach (var line in evidenceText.Split('\n').Select(l => l.Trim()).Where(l => l.Any(char.IsLetter)))
        {
            var cited = LessonClaimSupport.Markers(line, chunks.Count);
            var fact = Regex.Replace(LessonClaimSupport.WithoutMarkers(line), @"^[\s\-*•–]+", "").Trim();
            // P1: ORBIT resolves the quotation itself; the model's passage number is only a hint (see QuoteResolver).
            var resolution = QuoteResolver.Resolve(fact, chunks, n => InLesson(chunks[n - 1], lesson), cited);
            if (resolution.Kind == QuoteResolver.Kind.Unmatched && SymbolOnly(fact)) resolution = ResolveBySymbols(fact, topic, chunks, lesson, cited);
            switch (resolution.Kind)
            {
                case QuoteResolver.Kind.Unmatched when SymbolOnly(fact):
                    return Refuse(text, "evidence: " + (LessonClaimSupport.CheckSymbols(line, topic, chunks) ?? "unsupported formula or quantity"));
                case QuoteResolver.Kind.Unmatched:
                    return Refuse(text, cited.Count == 0 ? "an evidence line without a valid source" : "evidence is not an exact quotation of a retrieved passage");
                case QuoteResolver.Kind.OutsideLesson:
                    return Refuse(text, "evidence outside the selected lesson");
                case QuoteResolver.Kind.Unreadable:
                    return Refuse(text, "evidence quotes unreadable source text");
                case QuoteResolver.Kind.Ambiguous:
                    return Refuse(text, "evidence quotation matches several passages");
            }
            items.Add(([resolution.Passage], fact, $"- [S{resolution.Passage}] {fact}"));
        }
        if (items.Count < minEvidence) return Refuse(text, "too little evidence");

        // 1. Evidence facts: strict symbols, then wording against the passage each one cites.
        var symbolVerified = new bool[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            if (LessonClaimSupport.CheckSymbols(items[i].Raw, topic, chunks) is { } symbolProblem)
                // Step 4, diagnosis only (the evidence is refused either way): say when the formula or quantity IS in another passage of the
                // lesson, i.e. the model cited the wrong passage - the most common Step 3 case ("F = ma" cited to S2 but printed in S3/S4).
                return Refuse(text, LessonClaimSupport.CheckSymbols(items[i].Fact, topic, lessonChunks) is null
                    ? "evidence: formula or quantity cites the wrong passage" : "evidence: " + symbolProblem);
            symbolVerified[i] = LessonClaimSupport.Sentences(items[i].Fact).Any(s => s.Contains('=')) || HasQuantity(items[i].Fact);
        }
        // A fact that is only a verified formula or quantity ("F = ma") has no wording to compare, so it is never sent for translation.
        var symbolOnly = items.Select((item, i) => symbolVerified[i] && SourceSupport.ContentTerms(item.Fact).Count < support.Limits.MinContentTerms).ToArray();
        var wordingTexts = await InSourceLanguageAsync(items.Where((_, i) => !symbolOnly[i]).Select(i => i.Fact).ToList(), sourceLanguage, ct);
        IReadOnlyList<string>? factTexts = null;
        if (wordingTexts is not null)
        {
            var next = 0;
            factTexts = items.Select((item, i) => symbolOnly[i] ? item.Fact : wordingTexts[next++]).ToList();
        }
        if (factTexts is null) return Refuse(text, "the evidence could not be compared in the sources' language");
        var factScores = await ScoreAsync(factTexts.Select((fact, i) =>
            (fact, (IReadOnlyList<SourceSupport.Passage>)items[i].Markers.Select(n => SourceSupport.Passage.From(chunks[n - 1])).ToList())).ToList(), ct);
        var evidence = new List<LessonEvidence>();
        for (var i = 0; i < items.Count; i++)
        {
            var score = factScores[i];
            var supported = support.Supported(score, sameLanguage: true) ||
                            (symbolVerified[i] && score.Terms < support.Limits.MinContentTerms);
            if (!supported)
                return Refuse(text, await SupportedElsewhereAsync(factTexts[i], items[i].Markers, chunks, ct)
                    ? "evidence cites the wrong passage" : "evidence not supported by its cited passage");
            evidence.Add(new LessonEvidence(items[i].Markers[0], items[i].Fact, score.BestWindow));
        }

        // 2. Every sentence of the fields, on its own.
        var verifiedFacts = evidence.Select(e => e.Fact).ToList();
        var statements = new List<string>();
        foreach (var sentence in LessonClaimSupport.Sentences(body))
        {
            if (LessonClaimSupport.CheckSymbols(sentence, topic, lessonChunks, verifiedFacts) is { } problem) return Refuse(text, "field: " + problem);
            if (EducationalContentCheck.Problem(sentence) is { } content) return Refuse(text, "field: " + content);
            // P5: numbers printed in the book can still be combined wrongly (conversions, F = m a, W = F d, v = d / t, P = W / t).
            if (CalculationCheck.Problem(sentence) is { } calculation) return Refuse(text, "field: " + calculation);
            if (LessonClaimSupport.IsScientificStatement(sentence)) statements.Add(LessonClaimSupport.StripLabel(sentence));
        }
        if (await FirstUnsupportedStatementAsync(statements, sourceLanguage, lessonChunks, verifiedFacts, ct) is not null)
            return Refuse(text, "unsupported scientific statement in a field");

        var cleaned = new StringBuilder(body).Append("\nEvidence:\n");
        foreach (var item in items) cleaned.Append("- ").Append(string.Concat(item.Markers.Select(n => $"[S{n}]"))).Append(' ').Append(item.Fact).Append('\n');
        return new(true, cleaned.ToString().TrimEnd(), evidence, null, translations, support.EmbeddedTexts, semanticTime, checkedStatements);
    }

    // ---- Inline format -----------------------------------------------------------------------------------------------

    private async Task<LessonVerdict> InlineFormatAsync(string text, string topic, string sourceLanguage, IReadOnlyList<RetrievedChunk> chunks, CancellationToken ct)
    {
        var cited = new List<(int Start, int Length, List<int> Markers, string Plain, bool Scientific)>();
        var uncited = new List<(int Start, int Length, string Plain)>();
        var refused = new List<RefusedSentence>();
        var relations = 0;
        foreach (var (start, length) in LessonClaimSupport.SentenceSpans(text))
        {
            var sentence = text.Substring(start, length);
            if ((LessonClaimSupport.CheckSymbols(sentence, topic, chunks) ?? CalculationCheck.Problem(sentence) ?? EducationalContentCheck.Problem(sentence)) is { } problem)   // P5
            {
                refused.Add(new(start, length, problem));
                continue;
            }
            var markers = LessonClaimSupport.Markers(sentence, chunks.Count);
            var plain = LessonClaimSupport.StripLabel(LessonClaimSupport.WithoutMarkers(sentence));
            var scientific = LessonClaimSupport.IsScientificStatement(sentence);
            if (Classroom && ClassroomLine.Is(text, start) && ClassroomLine.Claim(sentence) is { } claim) plain = claim;
            // Symbols alone ("ρ = m / V") are in no language. The strict symbol check above already found the relation in the source it cites.
            if (markers.Count > 0 && OnlySymbols(plain)) { relations++; continue; }
            if (markers.Count > 0) cited.Add((start, length, markers, plain, scientific));
            else if (scientific) uncited.Add((start, length, plain));
            // Also a sentence that needs no source of its own, such as an example, must not say the opposite of the lesson.
            if (ForStudent && markers.Count == 0 && LanguageOf(plain) == sourceLanguage && !LessonContentCheck.IsOnPurpose(sentence) &&
                SourcePolarity.Conflict(sentence, chunks.Select(x => x.Chunk.Text), cited: false) is { } opposite)
                refused.Add(new(start, length, $"the sources do not say this ({opposite})"));
        }

        var citedTexts = await InSourceLanguageAsync(cited.Select(c => c.Plain).ToList(), sourceLanguage, ct);
        if (citedTexts is null) return Refuse(text, refused.Count > 0 ? refused[0].Reason : "the cited statements could not be compared in the sources' language");
        var scores = await ScoreAsync(citedTexts.Select((plain, i) =>
            (plain, (IReadOnlyList<SourceSupport.Passage>)cited[i].Markers.Select(n => SourceSupport.Passage.From(chunks[n - 1])).ToList())).ToList(), ct);
        var verified = 0;
        var decorative = new List<(int Start, int Length)>();
        var unsupported = new List<string>();
        var unproven = new List<RefusedSentence>();
        for (var i = 0; i < cited.Count; i++)
        {
            // The label «خطأ شائع:» is not in the plain text, but it says that the rest is false.
            var said = text.Substring(cited[i].Start, cited[i].Length);
            if (ForStudent && SourcePolarity.Conflict(LanguageOf(said) == sourceLanguage ? said : citedTexts[i], cited[i].Markers.Select(n => chunks[n - 1].Chunk.Text), cited: true) is { } polarity)
            {
                refused.Add(new(cited[i].Start, cited[i].Length, $"the cited source does not say this ({polarity})"));
                continue;
            }
            if (support.Supported(scores[i], sameLanguage: true)) { verified++; continue; }
            if (cited[i].Scientific) refused.Add(new(cited[i].Start, cited[i].Length, "unsupported cited scientific statement"));
            else
            {
                // What people do in class has no source, and a common mistake is wrong on purpose. Every other line says something about the subject.
                var sentence = text.Substring(cited[i].Start, cited[i].Length);
                var states = Classroom && !LessonContentCheck.IsOnPurpose(sentence) && ClassroomLine.Claim(sentence) is not null;
                // The words of the source with a changed "not", "never", "always" or "without" say something else than the source.
                if (states && scores[i].Conflict is { } conflict && scores[i].Lexical >= support.Limits.LexicalStrong)
                {
                    refused.Add(new(cited[i].Start, cited[i].Length, $"the cited source does not say this ({conflict})"));
                    continue;
                }
                if (states) unsupported.Add(cited[i].Plain);
                unproven.Add(new(cited[i].Start, cited[i].Length, "the cited source does not say this"));
                decorative.Add((cited[i].Start, cited[i].Length));
            }
        }
        foreach (var index in await UnsupportedStatementsAsync(uncited.Select(u => u.Plain).ToList(), sourceLanguage, chunks, [], ct))
            if (refused.All(x => x.Start != uncited[index].Start)) refused.Add(new(uncited[index].Start, uncited[index].Length, "unsupported scientific statement"));
        // One refused sentence refuses the document. All of them are reported together, so a correction can address each one.
        if (refused.Count > 0) return Refuse(text, refused[0].Reason) with { Refused = refused.OrderBy(r => r.Start).ToList(), Unproven = unproven };
        if (verified + relations == 0) return Refuse(text, "no cited statement is supported by its source");

        var result = new StringBuilder(text);
        foreach (var (start, length) in decorative.OrderByDescending(d => d.Start))
        {
            var cleanedSentence = Regex.Replace(text.Substring(start, length), @"\s*\[S\d+\]", "");
            result.Remove(start, length).Insert(start, cleanedSentence);
        }
        return new(true, result.ToString(), [], null, translations, support.EmbeddedTexts, semanticTime, checkedStatements) { Unsupported = unsupported, Unproven = unproven };
    }

    // ---- Shared steps ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Definitions, rules and relationships written in the plan (not in the evidence). Same language: supported by the retrieved passages
    /// or the verified evidence. Other language: linked by meaning to a VERIFIED evidence fact only (never accepted on similarity to a raw
    /// passage alone). Returns the first unsupported statement, or null.
    /// </summary>
    private async Task<string?> FirstUnsupportedStatementAsync(IReadOnlyList<string> statements, string sourceLanguage,
        IReadOnlyList<RetrievedChunk> chunks, IReadOnlyList<string> verifiedFacts, CancellationToken ct) =>
        await UnsupportedStatementsAsync(statements, sourceLanguage, chunks, verifiedFacts, ct) is [var first, ..] ? statements[first] : null;

    /// <summary>The indexes of all unsupported statements, by the same rules.</summary>
    private async Task<IReadOnlyList<int>> UnsupportedStatementsAsync(IReadOnlyList<string> statements, string sourceLanguage,
        IReadOnlyList<RetrievedChunk> chunks, IReadOnlyList<string> verifiedFacts, CancellationToken ct)
    {
        if (statements.Count == 0) return [];
        var unsupported = new List<int>();
        var passages = chunks.Select(SourceSupport.Passage.From).Concat(verifiedFacts.Select(SourceSupport.Passage.FromText)).ToList();
        var factPassages = verifiedFacts.Select(SourceSupport.Passage.FromText).ToList();
        var items = statements.Select(s => (s, (IReadOnlyList<SourceSupport.Passage>)(LanguageOf(s) == sourceLanguage ? passages : factPassages))).ToList();
        var scores = await ScoreAsync(items, ct);
        for (var i = 0; i < statements.Count; i++)
        {
            var sameLanguage = LanguageOf(statements[i]) == sourceLanguage;
            if ((!sameLanguage && factPassages.Count == 0) || !support.Supported(scores[i], sameLanguage)) unsupported.Add(i);
        }
        return unsupported;
    }

    /// <summary>Whether a statement that its cited passage does not support is supported by ANOTHER retrieved passage (a wrong citation).</summary>
    private async Task<bool> SupportedElsewhereAsync(string statement, IReadOnlyList<int> cited, IReadOnlyList<RetrievedChunk> chunks, CancellationToken ct)
    {
        var others = chunks.Where((_, i) => !cited.Contains(i + 1)).Select(SourceSupport.Passage.From).ToList();
        if (others.Count == 0) return false;
        var score = (await ScoreAsync([(statement, others)], ct))[0];
        return support.Supported(score, sameLanguage: true);
    }

    /// <summary>The statements in the sources' language: unchanged when they already are, otherwise translated in ONE short call (only these lines).</summary>
    private async Task<IReadOnlyList<string>?> InSourceLanguageAsync(IReadOnlyList<string> statements, string sourceLanguage, CancellationToken ct)
    {
        var foreign = statements.Select((s, i) => (s, i)).Where(x => LanguageOf(x.s) != sourceLanguage).ToList();
        if (foreign.Count == 0) return statements;
        translations++;
        var translated = await translate(foreign.Select(x => x.s).ToList(), sourceLanguage, ct);
        if (translated is null || translated.Count != foreign.Count) return null;
        var result = statements.ToArray();
        for (var k = 0; k < foreign.Count; k++) result[foreign[k].i] = translated[k];
        return result;
    }

    private async Task<IReadOnlyList<SourceSupport.Score>> ScoreAsync(IReadOnlyList<(string, IReadOnlyList<SourceSupport.Passage>)> items, CancellationToken ct)
    {
        if (items.Count == 0) return [];
        checkedStatements += items.Count;
        var watch = Stopwatch.StartNew();
        try { return await support.ScoreAsync(items, ct); }
        finally { semanticTime += watch.Elapsed; }
    }

    /// <summary>A relation without a single word: an equals sign, and no run of more than three letters.</summary>
    private static bool OnlySymbols(string text) => text.Contains('=') && !Regex.IsMatch(text, @"\p{L}{4,}|\p{IsArabic}");

    /// <summary>A fact that is only a formula or quantity ("F = m a", "6 N"): too short to be a quotation, resolved by its symbols instead.</summary>
    private bool SymbolOnly(string fact) =>
        SourceSupport.ContentTerms(fact).Count < support.Limits.MinContentTerms && (fact.Contains('=') || HasQuantity(fact));

    /// <summary>
    /// P1 for a formula/quantity-only fact: the passages of the lesson whose printed symbols support it (the strict CheckSymbols rule). The cited
    /// passage is kept when it is one of them; otherwise exactly one must match.
    /// </summary>
    private static QuoteResolver.Resolution ResolveBySymbols(string fact, string topic, IReadOnlyList<RetrievedChunk> chunks, Retrieval.PageHint? lesson, IReadOnlyCollection<int> cited)
    {
        var supporting = Enumerable.Range(1, chunks.Count)
            .Where(n => InLesson(chunks[n - 1], lesson) && LessonClaimSupport.CheckSymbols($"[S{n}] {fact}", topic, chunks) is null).ToList();
        if (supporting.Count == 0) return new(QuoteResolver.Kind.Unmatched, 0);
        var citedTrue = supporting.Where(cited.Contains).ToList();
        if (citedTrue.Count > 0) return new(QuoteResolver.Kind.Resolved, citedTrue[0]);
        return supporting.Count == 1 ? new(QuoteResolver.Kind.Resolved, supporting[0]) : new(QuoteResolver.Kind.Ambiguous, 0);
    }

    [GeneratedRegex(@"\d\s*(?:kg|g|N|J|W|Pa|cm|mm|km|m|s|h|mL|L|m/s|نيوتن|كغ|غرام|سم|مم|كم|متر|مل|ثانية|جول|واط)(?![\p{L}])")] private static partial Regex QuantityHint();
    private static bool HasQuantity(string text) => QuantityHint().IsMatch(text);
}
