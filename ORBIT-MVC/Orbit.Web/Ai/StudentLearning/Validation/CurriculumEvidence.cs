using System.Text.RegularExpressions;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Ai.Text;

namespace Orbit.Web.Ai.StudentLearning.Validation;

/// <summary>
/// The approved content of one subject and grade that this student may read, and one question about it: does it teach this concept?
/// Everything here stays inside ORBIT: the passages are compared by the local search and are never part of a request to a chat model.
/// </summary>
public sealed partial class CurriculumEvidence
{
    // Measured on 2026-12-28 with the approved grade 9 physics book and bge-m3. Meaning alone does not separate right from wrong ("quantum mechanics" 0.51, "mass" 0.48),
    // so it only helps a name that the book prints as a whole.
    private const double Meaning = 0.53;
    /// <summary>A concept whose whole name is printed in this many places is taught, also when a one-word name is too short for the meaning search.</summary>
    private const int ManyPlaces = 4;

    private readonly IReadOnlyList<(Chunk Chunk, KnowledgeSource Source)> _passages;
    /// <summary>The words of each passage in their order: the stem that is compared, and whether the word is a noun with its article.</summary>
    private readonly List<List<(string Stem, bool Named)>> _words;

    public CurriculumEvidence(IEnumerable<(Chunk Chunk, KnowledgeSource Source)> passages)
    {
        _passages = [.. passages];
        _words = [.. _passages.Select(x => Word().Matches(ArabicText.Normalize(x.Chunk.Text)).SelectMany(word => ArabicText.Tokenize(word.Value).Select(stem => (stem, !ArabicText.ContainsArabic(word.Value) || WithArticle().IsMatch(word.Value)))).ToList())];
    }

    [GeneratedRegex(@"[\p{L}\p{Nd}]+")] private static partial Regex Word();
    // "الدفع", "والدفع", "للدفع", but not "تدفع" or "بدفع".
    [GeneratedRegex("^[وف]?([بك]?ال|لل)")] private static partial Regex WithArticle();

    public bool Any => _passages.Count > 0;

    // ---- The terms the book itself introduces ----
    // An Arabic schoolbook prints the English term directly behind an idea that it teaches: "القوة Force", "الطاقة الحركية Kinetic Energy", "التسارع الثابت (Constant Acceleration): ...".
    // It never does that for the objects of its examples. So this tells "energy" from "the car", although both words are on many pages, and without asking a model.
    [GeneratedRegex(@"(?<words>(?:[\u0621-\u0652]{2,} ){0,3}[\u0621-\u0652]{3,}) ?(?:s )?(?<open>\()?(?<english>[A-Z][a-z]{2,}(?:[ -][A-Za-z]{2,}){0,4})(?<defined> ?\) ?:)?(?=(?<after>.{0,20}))", RegexOptions.Singleline)] private static partial Regex Introduced();
    // The title of a unit or a lesson, as the book prints it in its contents and above the lesson: "الدرس الأول: قوانين نيوتن في الحركة".
    [GeneratedRegex(@"(?:(?:الدرس|الوحدة|الفصل)\s+\S+|(?:Lesson|Unit|Chapter)\s+\w+)\s*:\s*(?<title>[\u0621-\u0652 ]{3,70}|[A-Za-z' ]{3,70})")] private static partial Regex Title();
    [GeneratedRegex(@"\s+(?:في|على|من|عن|and|in|of|on)\s+|\s+و(?=ال)")] private static partial Regex TitleParts();
    // "الدرس Applications of Forces" is the start of a heading, not a term.
    [GeneratedRegex("^(الدرس|الوحده|الفصل|الشكل|الجدول)$")] private static partial Regex HeadingWord();

    private HashSet<string>? _terms;

    /// <summary>
    /// Whether the book introduces exactly these words as an idea: in the title of a lesson, in its list of definitions, or with the English name behind them. One word
    /// alone needs two such places, because extracted text can put a word of a figure next to an English one. The order of the words does not matter ("قانون نيوتن الثاني", "القانون الثاني لنيوتن").
    /// </summary>
    public bool Introduces(string name) => Key(name) is { Length: > 0 } key && (_terms ??= Terms()).Contains(key);

    private static string Key(string name) => string.Join(' ', ArabicText.Tokenize(name).Order(StringComparer.Ordinal));

    private HashSet<string> Terms()
    {
        var places = new Dictionary<string, HashSet<string>>();
        var defined = new HashSet<string>();
        foreach (Match match in _passages.SelectMany(x => Introduced().Matches(x.Chunk.Text)))
        {
            var (words, english) = (match.Groups["words"].Value.Split(' '), match.Groups["english"].Value);
            if (HeadingWord().IsMatch(ArabicText.Normalize(words[^1]))) continue;
            // How many of the words before it belong to the term is not marked, so each length counts: a wrong one is no text that a student writes.
            var names = Enumerable.Range(1, words.Length).Select(length => string.Join(' ', words[^length..])).Append(english).Append(english.Split(' ', '-')[^1]);
            // "الطاقة الحركية Kinetic Energy" also introduces "الطاقة", the idea it is a kind of.
            if (words.Length > 1 && words[^1].StartsWith("ال", StringComparison.Ordinal) && words[^2].StartsWith("ال", StringComparison.Ordinal) && !HeadingWord().IsMatch(ArabicText.Normalize(words[^2]))) names = names.Append(words[^2]);
            foreach (var key in names.Select(Key).Where(x => x.Length > 1).Distinct())
            {
                if (match.Groups["open"].Success && match.Groups["defined"].Success) defined.Add(key);
                // Passages overlap, so the same place can be read twice. The text behind it tells places apart.
                var place = english + match.Groups["after"].Value;
                if (!places.TryGetValue(key, out var seen)) places[key] = seen = [];
                if (!seen.Any(x => x.StartsWith(place, StringComparison.Ordinal) || place.StartsWith(x, StringComparison.Ordinal))) seen.Add(place);
            }
        }
        foreach (var title in _passages.SelectMany(x => Title().Matches(x.Chunk.Text)).Select(x => x.Groups["title"].Value))
            // "تطبيقات على القوى": the forces are an idea of the book, "applications" alone is not.
            defined.UnionWith(TitleParts().Split(title).Where(x => x.StartsWith("ال", StringComparison.Ordinal) || char.IsAsciiLetterUpper(x.FirstOrDefault())).Append(title).Select(Key).Where(x => x.Length > 1));
        defined.UnionWith(places.Where(x => x.Value.Count >= 2 || x.Key.Contains(' ')).Select(x => x.Key));
        return defined;
    }

    /// <summary>For each concept the sources that teach it, or null. One name of the concept is enough: a book uses only one of them, and in one language.</summary>
    public async Task<IReadOnlyList<List<LearningSourceStamp>?>> FindAsync(IReadOnlyList<IReadOnlyList<string>> concepts, IEmbeddingProvider embeddings, CancellationToken ct)
    {
        var names = concepts.SelectMany(x => x).Distinct().ToList();
        if (!Any || names.Count == 0) return [.. concepts.Select(_ => (List<LearningSourceStamp>?)null)];
        var vectors = await VectorsAsync(names, embeddings, ct);
        var found = names.ToDictionary(name => name, name => Find(name, vectors?.GetValueOrDefault(name)));
        return [.. concepts.Select(concept => concept.Select(name => found[name]).FirstOrDefault(x => x is not null))];
    }

    /// <summary>What the book has for one name: how many different places print it as a whole, in how many it is a noun with its article, which passages these are, and how close the nearest passage is in meaning.</summary>
    public sealed record Proof(int Places, int Named, IReadOnlyList<int> Passages, double Meaning);

    public Proof Measure(string name, float[]? vector)
    {
        var words = ArabicText.Tokenize(name).Where(x => x.Length >= 2).Distinct().ToList();
        List<string> places = [];
        List<int> passages = [];
        var named = 0;
        for (var i = 0; words.Count > 0 && i < _words.Count; i++)
        {
            var text = _words[i];
            var here = false;
            for (var at = 0; at < text.Count; at++)
            {
                if (!words.Contains(text[at].Stem)) continue;
                // The words of a name stand together, in any order and with at most two others between them (words like "of" are not counted): "قانون نيوتن الثاني", "القانون الثاني لنيوتن".
                // Words that are only somewhere on the same page say nothing about the concept.
                var end = Math.Min(text.Count, at + words.Count + 2);
                var left = new HashSet<string>(words);
                var last = at;
                for (; last < end && left.Count > 0; last++) left.Remove(text[last].Stem);
                if (left.Count > 0) continue;
                here = true;
                // Passages overlap, so one place can be read twice. The words behind it tell places apart.
                var behind = string.Join(' ', text.Skip(last).Take(4).Select(x => x.Stem));
                if (!places.Any(x => x.StartsWith(behind, StringComparison.Ordinal) || behind.StartsWith(x, StringComparison.Ordinal)))
                {
                    places.Add(behind);
                    if (text[at].Named) named++;
                }
                at = last - 1;
            }
            if (here) passages.Add(i);
        }
        return new(places.Count, named, passages, vector is null ? 0 : _passages.Max(x => Cosine(vector, x.Chunk.Embedding)));
    }

    /// <summary>
    /// Whether a topic is certain enough to be suggested. An ordinary word can have the name of a concept: a book of mechanics that pushes things does not teach impulse.
    /// So one word has to be a term of the book itself, be part of one ("friction" of "force of friction"), or be printed in both languages. A longer name is clear.
    /// </summary>
    public bool Certain(TopicName topic)
    {
        if (topic.All.Any(Introduces)) return true;
        var printed = topic.All.Select(name => (Words: ArabicText.Tokenize(name).Count, Measure(name, null).Places)).ToList();
        return printed.Any(x => x.Words > 1 && x.Places >= Math.Min(2, Enough)) || printed.Count == 2 && printed.All(x => x.Places > 0) ||
            topic.Ar is { } ar && Key(ar) is { Length: > 1 } key && (_terms ??= Terms()).Any(term => term.Contains(' ') && term.Split(' ').Contains(key));
    }

    // A short document has fewer passages, so it needs fewer places. In a whole book one place is a mention, for example in an exercise about units, and no lesson.
    private int Enough => Math.Min(ManyPlaces, _passages.Count / 40 + 1);

    private List<LearningSourceStamp>? Find(string name, float[]? vector)
    {
        if (!Any) return null;
        var proof = Measure(name, vector);
        // The search compares stems, so "تدفع" (she pushes) also counts for "الدفع" (impulse). A concept of one word is a noun of the book, not only a verb in its examples.
        var noun = proof.Named >= Math.Min(2, Enough) || ArabicText.Tokenize(name).Count > 1;
        var taught = proof.Places > 0 && (Introduces(name) || noun && (proof.Places >= Enough || proof.Places >= Math.Min(2, Enough) && (vector is null || proof.Meaning >= Meaning)));
        return taught ? [.. proof.Passages.Select(i => new LearningSourceStamp(_passages[i].Source.Id, _passages[i].Chunk.Version)).Distinct()] : null;
    }

    /// <summary>Null when there is no meaning search; the words then have to be found completely.</summary>
    private async Task<Dictionary<string, float[]>?> VectorsAsync(List<string> names, IEmbeddingProvider embeddings, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(embeddings.DefaultModel) || _passages.All(x => x.Chunk.Embedding is null) || !EmbeddingPrivacy.MayEmbed(embeddings, _passages.Select(x => x.Source.Scope))) return null;
        try
        {
            var result = await embeddings.EmbedAsync(names, embeddings.DefaultModel, ct);
            return names.Zip(result.Vectors).ToDictionary(x => x.First, x => x.Second);
        }
        catch (AiProviderException ex) when (ex.Kind != AiErrorKind.Cancelled) { return null; }
    }

    private static double Cosine(float[] a, float[]? b)
    {
        if (b is null || a.Length != b.Length) return 0;
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++) { dot += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i]; }
        return na == 0 || nb == 0 ? 0 : dot / Math.Sqrt(na * nb);
    }
}
