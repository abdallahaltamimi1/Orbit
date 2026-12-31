using System.Text.RegularExpressions;
using Orbit.Ai.Text;

namespace Orbit.Ai.Rag;

/// <summary>
/// Whether a statement says "not", "always", "only" or "unless" where its source does not, or leaves out the "not" of its source. Used for everything a
/// student reads. <see cref="SourceSupport"/> compares with windows of 30 words, and there the "not" of a neighbouring sentence seemed to belong to the
/// statement: "the plant cell has no wall" passed next to "the animal cell has no wall" (release blocker RB-1).
///
/// Here the statement is compared only with the source sentence that speaks about the same thing, the one that shares most of its words. The rules hold
/// for every subject and for Arabic and English. When two sentences fit equally well and disagree, the statement is refused: a doubt never passes.
/// It does not understand meaning. A false statement without any of these words ("the wall is thin") is left to the other checks.
/// </summary>
public static partial class SourcePolarity
{
    /// <summary>A sentence, and whether it names what it says as a mistake.</summary>
    private sealed record Line(string Text, bool Mistake);

    /// <summary>A sentence repeats a mistake of the source only when it has at least this share of its words in it.</summary>
    private const double RepeatsMistake = 0.8;

    /// <summary>A sentence with a smaller share of the statement's words speaks about something else.</summary>
    private const double SameSubject = 0.5;

    // Against ArabicText.Normalize: أ/إ -> ا, ى -> ي, ة -> ه, lower case. An Arabic word may have «و» or «ف» in front («وليس», «فلا»).
    private static readonly (string Name, Regex Words)[] Classes =
    [
        ("negation", Negation()),
        ("absolute", Absolute()),
        ("condition", Condition())
    ];
    [GeneratedRegex(@"(?<!\p{L})(?:[وف]?(?:لا|ليس|ليست|ليسا|ليستا|ليسوا|لن|لم|غير|بغير|عدم|بعدم|لعدم|انعدام|بلا)|not|no|none|cannot|never|neither|nor)(?!\p{L})")] private static partial Regex Negation();
    [GeneratedRegex(@"(?<!\p{L})(?:[وف]?(?:دايما|ابدا|فقط)|always|never|only)(?!\p{L})")] private static partial Regex Absolute();
    [GeneratedRegex(@"(?<!\p{L})(?:[وف]?(?:دون|بدون|عدا|ما\s+لم)|الا|without|except|unless)(?!\p{L})")] private static partial Regex Condition();
    [GeneratedRegex(@"(?<!\p{L})(?:[وف]?(?:اذا|لو|عندما)|if|when)(?!\p{L})")] private static partial Regex Conditional();
    [GeneratedRegex(@"(?<=\p{L})n['’]t(?!\p{L})")] private static partial Regex ShortNot();
    // Words that look like a negation and are none: the "No," that opens an answer, «لا بد» (must), «لا شك» (surely), "not only".
    // A mistake that is named as one: «خطأ شائع: الظن أن ...», "it is wrong that ...". What follows is false, so it counts as denied. «الخطأ العشوائي» is no mistake.
    [GeneratedRegex(@"(?<!\p{L})(?:خطا\s+شايع|(?:من\s+)?الخطا\s+(?:ان|الاعتقاد|القول)|و?الظن|[يت]ظن|[يت]عتقد\s+(?:بعض\s+)?الطل(?:به|اب)(?:\s+ان)?|(?:ليس|غير)\s+صحيحا?\s+ان)(?!\p{L})|\b(?:(?:common\s+)?mistake|misconception|believing|students\s+(?:think|believe|say)(?:\s+that)?|(?:wrong|incorrect|not\s+true)\s+(?:that|to))\b")]
    private static partial Regex Mistake();
    [GeneratedRegex(@"^\W*(?:لا|كلا|no)\s*[،,.]|(?<!\p{L})(?:لا\s+(?:بد|شك)|(?:ليس|لا)\s+فقط|not\s+only)(?!\p{L})")] private static partial Regex NoNegation();
    [GeneratedRegex(@"[،؛;:()\n]|[.,!?؟](?=\s|$)|(?<!\p{L})(?:بينما|اما|و?لكن|but|while|whereas|however)(?!\p{L})")] private static partial Regex ClauseBreak();

    /// <summary>The kind of word on which the statement and its source disagree ("negation", "absolute", "condition"), or null.</summary>
    /// <param name="cited">The statement names these passages as its source. Then a "not" that no sentence about the same thing has is refused too.</param>
    public static string? Conflict(string statement, IEnumerable<string> passages, bool cited)
    {
        var line = Read(statement);
        var text = line.Text;
        // A question asks and does not claim.
        if (text.TrimEnd().EndsWith('?') || text.TrimEnd().EndsWith('؟')) return null;
        var sentences = passages.SelectMany(LessonClaimSupport.Sentences).Select(Read).Where(x => x.Text.Any(char.IsLetter)).ToList();
        // The source's own sentence, word for word, is always right.
        if (sentences.Any(x => x.Mistake == line.Mistake && Letters(x.Text) == Letters(text)) || Compare(line, sentences, cited) is not { } conflict) return null;
        // "A plant cell has a wall, while an animal cell has none" joins two source sentences. Each part may be right on its own. A condition belongs to
        // the statement it stands with, so a sentence with "if" or "unless" is never judged in parts.
        if (conflict == "condition" || line.Mistake || Conditional().IsMatch(text)) return conflict;
        var parts = Clauses(text).ToList();
        return parts.Count > 1 && parts.All(x => Terms(x).Count >= 2 && Compare(new(x, false), sentences, cited) is null) ? null : conflict;
    }

    private static string? Compare(Line line, List<Line> sentences, bool cited)
    {
        var text = line.Text;
        var terms = Terms(text);
        if (terms.Count < 2) return null;
        var scored = sentences.Select(x => (Line: x, Share: SourceSupport.LexicalCoverage(terms, x.Text))).ToList();
        var best = scored.Count == 0 ? 0 : scored.Max(x => x.Share);
        if (best < SameSubject) return cited ? Classes.FirstOrDefault(x => x.Words.IsMatch(text)).Name : null;
        var closest = scored.Where(x => x.Share >= best - 1e-9).Select(x => x.Line).ToList();
        // "Plants do not make their food" shares as many words with the sentence about plants as with the one about fungi. The first word decides.
        if (closest.Where(x => SourceSupport.LexicalCoverage([terms[0]], x.Text) > 0).ToList() is { Count: > 0 } named) closest = named;
        // With a named mistake on one side, the statement must deny what the mistake claims: "a moving body needs no force" next to "common mistake: a moving
        // body always needs a force".
        var denies = line.Mistake ^ Negation().IsMatch(text);
        if (closest.Any(x => (line.Mistake || x.Mistake) && denies != (x.Mistake ^ Negation().IsMatch(ClosestClause(x.Text, terms))) && (denies || best >= RepeatsMistake))) return "negation";
        if (line.Mistake || closest.RemoveAll(x => x.Mistake) > 0 && closest.Count == 0) return null;
        foreach (var (name, words) in Classes)
        {
            if (words.IsMatch(text) && closest.Any(x => !Says(x.Text, words, terms))) return name;
            // Without its "not" or "unless" a statement says more than the source. Without its "always" or "only" it says less, and stays true.
            if (name != "absolute" && !words.IsMatch(text) && closest.All(x => words.IsMatch(ClosestClause(x.Text, terms)))) return name;
        }
        return Negation().IsMatch(text) && closest.Any(x => Moved(text, x.Text)) ? "negation" : null;
    }

    /// <summary>The source sentence has such a word in a clause that the statement also speaks about, not in a remark about something else.</summary>
    private static bool Says(string sentence, Regex words, IReadOnlyList<string> terms) => Clauses(sentence).Where(x => words.IsMatch(x)).Any(clause =>
        Terms(clause) is var own && (own.Count == 0 || own.Count(x => terms.Any(y => SourceSupport.StemsMatch(x, y))) * 2 >= own.Count));

    private static string ClosestClause(string sentence, IReadOnlyList<string> terms) =>
        Clauses(sentence).OrderByDescending(x => SourceSupport.LexicalCoverage(terms, x)).FirstOrDefault() ?? sentence;

    /// <summary>
    /// The same "not" in another place: "it does not stay at rest if a force acts" for "it stays at rest if no force acts". The source uses the denied words
    /// too, but does not deny them.
    /// </summary>
    private static bool Moved(string text, string sentence)
    {
        var all = Terms(sentence);
        var denied = After(sentence, 4).SelectMany(x => x).ToList();
        return After(text, 2).Any(next => next.Any(x => all.Any(y => SourceSupport.StemsMatch(x, y))) && !next.Any(x => denied.Any(y => SourceSupport.StemsMatch(x, y))));
    }

    /// <summary>For every negation, the next content words of its clause.</summary>
    private static IEnumerable<List<string>> After(string text, int count) => Clauses(text).SelectMany(clause => Negation().Matches(clause).Select(x => Terms(clause[(x.Index + x.Length)..]).Take(count).ToList()));

    private static IEnumerable<string> Clauses(string text) => ClauseBreak().Split(text).Where(x => x.Any(char.IsLetter));

    /// <summary>The content words without the words of the three classes.</summary>
    private static IReadOnlyList<string> Terms(string text) => SourceSupport.ContentTerms(Classes.Aggregate(text, (rest, x) => x.Words.Replace(rest, " ")));

    private static string Letters(string text) => string.Concat(text.Where(char.IsLetterOrDigit));

    private static Line Read(string text)
    {
        var plain = ShortNot().Replace(ArabicText.Normalize(LessonClaimSupport.WithoutMarkers(text)), " not");
        var claim = Mistake().Replace(ArabicText.Normalize(LessonClaimSupport.StripLabel(plain)), " ");
        return new(NoNegation().Replace(claim, " ").Trim(), Mistake().IsMatch(plain));
    }
}
