using System.Text.RegularExpressions;
using Orbit.Ai.Rag;
using Orbit.Ai.Text;

namespace Orbit.Ai.Validation;

/// <summary>
/// Compares a statement with single facts of the source: who does what, in which order, and which thing "is" what. All words of a wrong statement can stand
/// in the source ("a producer eats other organisms"), so counting words over a passage proves nothing. Each rule below only raises a doubt; a statement
/// without a doubt is still read by the AI review. No rule knows a subject, and a language only adds its own small words.
/// </summary>
public static partial class FactSupport
{
    [GeneratedRegex(@"(?<=[.!?؟])\s+|\r?\n+")] private static partial Regex SentenceEnd();
    [GeneratedRegex(@"[،؛,;:]\s+|\s+(?:and|but|so|because|while)\s+|\s+(?:و(?=ال)|لان\s|لانه\s|لكن\s|بينما\s|اما\s)", RegexOptions.IgnoreCase)] private static partial Regex FactEnd();
    // An ending that a language lesson teaches ("-ed") is a word of its own.
    [GeneratedRegex(@"(?<![\p{L}\p{Nd}])-\p{L}{1,4}(?!\p{L})|\p{Nd}+(?:[.,]\p{Nd}+)?|\p{L}+(?:['’]\p{L}+)?")] private static partial Regex Word();
    [GeneratedRegex(@"^\W*(?:و?هو|و?هي|و?هما|و?هم|it|they|this|these)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex SameSubject();
    [GeneratedRegex(@"^\s*\p{L}+\s*:\s*")] private static partial Regex Heading();
    // Words that change nothing when they are missing or stand somewhere else.
    private static readonly HashSet<string> Small = Set("a an the of that which who this these those also about only then there it its they their them he she one to in on for from by at as with be been has have can will may must when if so and or but " +
        "التي الذي الذين اللذين ان انه انها هذا هذه ذلك تلك ايضا قد ثم او اما في من عن علي الي به بها له لها فيه فيها عند كل بين غالبا");
    // "A is B", "A becomes B", «A هي B».
    private static readonly HashSet<string> Links = Set("is are was were becomes means equals هو هي هما هم تسمي يسمي تساوي يساوي يصبح تصبح");
    private static HashSet<string> Set(string words) => words.Split(' ').ToHashSet(StringComparer.Ordinal);

    // A small word that a language lesson speaks about ("we use were with they") is content there.
    private static readonly HashSet<string> Naming = Set("use uses word say write نستخدم نستعمل كلمه نكتب");
    private static readonly HashSet<string> Namable = Set("is are was were do does did has have had not am هو هي هما هم");

    private sealed record Fact(string Text, List<string> Words)
    {
        public List<string> Content { get; } = Words.Where(x => !Small.Contains(x) && !Links.Contains(x)).ToList();
    }

    /// <summary>What the source says instead, or why no single fact of it says this; null when nothing speaks against the statement.</summary>
    public static string? Doubt(string statement, IReadOnlyList<string> sources)
    {
        var sentences = sources.SelectMany(Windows).ToList();
        var facts = sentences.SelectMany(x => Parts(x.Text)).Select(Read).Where(x => x.Content.Count > 0).DistinctBy(x => x.Text).ToList();
        // "Values: the mass is 54 g": a heading the source does not use is not part of the fact.
        if (Heading().Match(statement) is { Success: true } heading && Read(heading.Value).Words is [var name] && !sentences.Any(x => x.Words.Any(y => Same(y, name)))) statement = statement[heading.Length..];
        foreach (var part in SentenceEnd().Split(statement).Where(x => x.Any(char.IsLetter)))
        {
            var said = Read(part);
            if ((OtherReason(part, sources) ?? Conceded(part, sources)) is { } differs) return differs;
            if (said.Content.Count < 2 || AboutQuoted(part, sources) is not { } quoted) continue;
            if (quoted.Length > 0) return quoted;
            if (sentences.Any(x => Holds(x, said))) continue;
            if ((OtherComparison(said, facts) ?? OtherNumbers(said, facts) ?? OtherLink(said, facts) ?? Exchanged(said, facts) ?? Reordered(said, facts)) is { } other) return $"the source says \"{(other.Text.Length <= 160 ? other.Text : other.Text[..160] + "...")}\"";
            // Each part of a long statement may come from its own sentence. A calculation is judged by calculating.
            if (!part.Contains('=') && FactEnd().Split(part).Select(Read).Where(x => x.Content.Count >= 4).Any(x => facts.Max(y => Share(x.Content, y.Content)) < 0.6)) return "no single sentence of the source says this";
        }
        return null;
    }

    /// <summary>The sentences of a source. One that starts with "it" or «وهي» is joined with the one before, which names what it speaks about.</summary>
    private static IEnumerable<Fact> Windows(string source)
    {
        var before = "";
        foreach (var sentence in SentenceEnd().Split(source).Select(x => x.Trim()).Where(x => x.Any(char.IsLetter)))
        {
            yield return Read(sentence);
            if (before.Length > 0 && SameSubject().Match(sentence) is { Success: true } pronoun)
            {
                yield return Read(before + " " + sentence);
                // "Green plants and algae are producers. They use light energy": the name instead of the pronoun.
                if (Link(Read(before)) is { } link) yield return Read(string.Join(' ', link.Name) + " " + sentence[pronoun.Length..]);
            }
            before = sentence;
        }
    }

    private static Fact Read(string text)
    {
        var words = Word().Matches(ArabicText.Normalize(text)).Select(x => x.Value.Replace('’', '\'')).ToList();
        for (var i = words.Count - 1; i > 0; i--) if (Namable.Contains(words[i]) && Naming.Contains(words[i - 1])) words[i] = "'" + words[i];
        return new(text.Trim(' ', '.'), words);
    }

    /// <summary>A sentence, its single facts, and two or three of them that stand together ("If the verb ends in -e, we add only -d").</summary>
    private static IEnumerable<string> Parts(string sentence)
    {
        yield return sentence;
        var ends = FactEnd().Matches(sentence).ToList();
        for (var i = 0; i <= ends.Count; i++)
            for (var j = i; j <= Math.Min(ends.Count, i + 2); j++)
            {
                var (start, end) = (i == 0 ? 0 : ends[i - 1].Index + ends[i - 1].Length, j == ends.Count ? sentence.Length : ends[j].Index);
                if (end > start) yield return sentence[start..end];
            }
    }

    // ---- Another reason, an added "even if" ---------------------------------------------------------------------------------------------------

    [GeneratedRegex(@"\s(?:because|لأن\p{L}*|لان\p{L}*)\s+", RegexOptions.IgnoreCase)] private static partial Regex Because();
    [GeneratedRegex(@"\beven\s+(?:if|when)\b|(?<!\p{L})حتى\s+(?:لو|إذا|اذا|عندما)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex EvenIf();

    /// <summary>The same result with a reason that the source does not give for it.</summary>
    private static string? OtherReason(string statement, IReadOnlyList<string> sources)
    {
        if (Because().Split(statement, 2) is not [var result, var reason]) return null;
        var (said, why) = (Read(result), Read(reason));
        if (said.Content.Count < 2 || why.Content.Count < 1 || statement.Contains('=')) return null;
        var given = sources.SelectMany(x => SentenceEnd().Split(x)).Select(x => Because().Split(x, 2)).Where(x => x.Length == 2 && Share(said.Content, Read(x[0]).Content) >= 0.75).ToList();
        return given.Count > 0 && given.All(x => Share(why.Content, Read(x[1]).Content) < 0.5) ? $"the source gives another reason: \"{given[0][1].Trim()}\"" : null;
    }

    private static string? Conceded(string statement, IReadOnlyList<string> sources) =>
        EvenIf().IsMatch(statement) && !sources.Any(EvenIf().IsMatch) ? $"the source has no \"{EvenIf().Match(statement).Value}\"" : null;

    // ---- "Greater than" for "equal to", and numbers in another order ---------------------------------------------------------------------------

    private static readonly HashSet<string> Unequal = Set("greater larger bigger higher smaller less lower more fewer اكبر اصغر اقل اكثر اعلي ادني");
    private static readonly HashSet<string> Equal = Set("equals equal same يساوي تساوي متساويه متساوي متساويان");

    private static Fact? OtherComparison(Fact said, IReadOnlyList<Fact> facts)
    {
        bool Has(Fact x, HashSet<string> words) => x.Words.Any(words.Contains);
        var (more, same) = (Has(said, Unequal), Has(said, Equal));
        if (more == same) return null;
        List<string> Rest(Fact x) => x.Words.Where(y => !Small.Contains(y) && !Unequal.Contains(y) && !Equal.Contains(y) && y != "than").ToList();
        var rest = Rest(said);
        if (rest.Count < 3) return null;
        var close = facts.Where(x => Share(rest, Rest(x)) >= 0.85).ToList();
        return close.Any(x => Has(x, more ? Unequal : Equal)) ? null : close.FirstOrDefault(x => Has(x, more ? Equal : Unequal));
    }

    /// <summary>The same things in the same order, with the same numbers in another order: "2 atoms of A and 4 of B".</summary>
    private static Fact? OtherNumbers(Fact said, IReadOnlyList<Fact> facts)
    {
        static List<string> Numbers(Fact x) => x.Words.Where(y => char.IsDigit(y[0])).ToList();
        static List<string> Things(Fact x) => x.Content.Where(y => !char.IsDigit(y[0])).ToList();
        var (numbers, things) = (Numbers(said), Things(said));
        if (numbers.Distinct().Count() < 2 || things.Count < 2) return null;
        var close = facts.Where(x => Numbers(x).Order().SequenceEqual(numbers.Order()) && Common(things, Things(x)) >= 0.7 * things.Count && Things(x).Count <= things.Count + 2).ToList();
        return close.Any(x => Numbers(x).SequenceEqual(numbers)) ? null : close.FirstOrDefault();
    }

    /// <summary>The same words in the same order, whatever small words stand between them.</summary>
    private static bool Holds(Fact fact, Fact said) => Common(said.Content, fact.Content) == said.Content.Count;

    // ---- "A is B" where the source says that A is C -------------------------------------------------------------------------------------------

    private static Fact? OtherLink(Fact said, IReadOnlyList<Fact> facts)
    {
        if (Link(said) is not { } link) return null;
        var about = facts.Select(x => (Fact: x, Link: Link(x))).Where(x => x.Link is { } own && Name(link.Name) is var name && Name(own.Name) is var other &&
            (name == other || Small.Contains(said.Words[0]) && name.EndsWith(" " + other, StringComparison.Ordinal))).ToList();   // "in this chain the A is ..."
        if (about.Count == 0 || about.Any(x => Share(link.Value, x.Link!.Value.Value) >= 0.99)) return null;
        // Another sentence that has the thing and all of the value may say it in its own way.
        return facts.Any(x => Share(link.Name, x.Content) >= 0.99 && Share(link.Value, x.Content) >= 0.99) && !about.Any(x => x.Link!.Value.Value.Count == link.Value.Count) ? null : about[0].Fact;
        static string Name(List<string> words) => string.Join(' ', words.Select(x => ArabicText.Stem(x)));
    }

    private static (List<string> Name, List<string> Value)? Link(Fact fact)
    {
        var at = fact.Words.FindIndex(Links.Contains);
        if (at <= 0 || at == fact.Words.Count - 1) return null;
        List<string> Content(IEnumerable<string> words) => words.Where(x => !Small.Contains(x) && !Links.Contains(x)).ToList();
        var (name, value) = (Content(fact.Words.Take(at)), Content(fact.Words.Skip(at + 1)));
        return name.Count is 0 or > 5 || value.Count == 0 ? null : (name, value);
    }

    // ---- One or two words exchanged -----------------------------------------------------------------------------------------------------------

    private static Fact? Exchanged(Fact said, IReadOnlyList<Fact> facts)
    {
        // The small words count here: "we use were with I, he, she and it".
        foreach (var x in facts.Select(x => (Fact: x, Without: Missing(said.Words, x.Words), Instead: Missing(x.Words, said.Words))).Select(x => (x.Fact, Without: Heavy(x.Without), Instead: Heavy(x.Instead)))
            .Where(x => x.Without.Count is 1 or 2 && x.Instead.Count is >= 1 and <= 4).OrderBy(x => x.Without.Count + x.Instead.Count))
        {
            var kept = said.Words.Count - x.Without.Count;
            if (kept < (x.Without.Count == 1 ? 3 : 4) || kept < 0.6 * said.Words.Count) continue;
            // At the same place: the word before or after it is the same in both.
            if (x.Without.All(w => !x.Instead.Any(i => OneRoot(w, i)) && x.Instead.Any(i => Beside(said.Words, w, x.Fact.Words, i)))) return x.Fact;
        }
        return null;
        static List<string> Heavy(List<string> words) => words.Where(x => !Small.Contains(x)).ToList();
    }

    /// <summary>«بارتفاع» for «عندما ترتفع»: another form of the same Arabic verb is no exchange. Short roots stay apart, because «فعل» and «فاعل» are two terms.</summary>
    private static bool OneRoot(string a, string b)
    {
        static string Root(string word) => new(word.TrimStart('ب', 'ل', 'و', 'ف', 'ي', 'ت', 'ن', 'ا').Where(x => x is not ('ا' or 'و' or 'ي')).ToArray());
        return ArabicText.ContainsArabic(a) && Root(a) is { Length: >= 4 } root && root == Root(b);
    }

    private static bool Beside(List<string> a, string x, List<string> b, string y)
    {
        var (first, second) = (a.Where(w => w == x || !Small.Contains(w)).ToList(), b.Where(w => w == y || !Small.Contains(w)).ToList());
        var (i, j) = (first.IndexOf(x), second.IndexOf(y));
        return i > 0 && j > 0 && Same(first[i - 1], second[j - 1]) || i < first.Count - 1 && j < second.Count - 1 && Same(first[i + 1], second[j + 1]);
    }

    // ---- Two words in each other's place ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// "From the organism that eats to the organism that is eaten": all words are right, and exchanging two of them gives the source's sentence. A part of a sentence that
    /// only moved to the front is not repaired by such an exchange, and "A and B" may always be "B and A".
    /// </summary>
    private static Fact? Reordered(Fact said, IReadOnlyList<Fact> facts)
    {
        var words = said.Content;
        if (words.Count is < 4 or > 40) return null;
        foreach (var fact in facts.Where(x => Share(words, x.Content) >= 0.99))
        {
            var before = Common(words, fact.Content);
            if (before == words.Count) return null;
            for (var i = 0; i < words.Count; i++)
                for (var j = i + 2; j < words.Count; j++)
                {
                    if (words[i] == words[j]) continue;
                    var turned = words.ToList();
                    (turned[i], turned[j]) = (turned[j], turned[i]);
                    if (Common(turned, fact.Content) is var after && after >= before + 2 && after >= words.Count - 1) return fact;
                }
        }
        return null;
    }

    // ---- A statement about a quoted text ------------------------------------------------------------------------------------------------------

    [GeneratedRegex(@"«([^»]{3,})»|""([^""]{3,})""|“([^”]{3,})”")] private static partial Regex Quoted();

    /// <summary>
    /// "In the sentence «A B» the subject is A." The source must say it about this very text, or show with every other quoted text that the answer has the same place
    /// in it. Null: the source says it. Empty: nothing speaks against it.
    /// </summary>
    private static string? AboutQuoted(string statement, IReadOnlyList<string> sources)
    {
        if (Quoted().Matches(statement) is not [var quote] || Link(Read(Quoted().Replace(statement, " "))) is not { } link) return "";
        List<string> Text(Match x) => Read(x.Groups.Values.Skip(1).First(y => y.Success).Value).Words;
        var (text, place) = (Text(quote), string.Join(' ', link.Name));
        var alike = sources.SelectMany(x => SentenceEnd().Split(x)).Select(x => (Quote: Quoted().Match(x), Fact: Read(Quoted().Replace(x, " ")), Line: x)).Where(x => x.Quote.Success)
            .Select(x => (Text: Text(x.Quote), Link: Link(x.Fact), x.Line)).Where(x => x.Link is not null && string.Join(' ', x.Link.Value.Name) == place).ToList();
        if (alike.FirstOrDefault(x => x.Text.SequenceEqual(text)) is { Line: not null } own) return own.Link!.Value.Value.SequenceEqual(link.Value) ? null : $"the source says \"{own.Line.Trim()}\"";
        if (alike.Count == 0) return "";
        int At(List<string> of, List<string> value) => of.IndexOf(value[0]);
        var places = alike.Select(x => (Of: x.Text.Count, At: At(x.Text, x.Link!.Value.Value))).Distinct().ToList();
        return places is [{ At: >= 0 } one] && one.Of == text.Count && one.At == At(text, link.Value) ? "" : $"the source does not say this about {quote.Value}";
    }

    // ---- Words --------------------------------------------------------------------------------------------------------------------------------

    private static bool Same(string a, string b)
    {
        if (a == b) return true;
        if (a[0] is '-' or '\'' || b[0] is '-' or '\'' || char.IsDigit(a[0]) || char.IsDigit(b[0]) || a.Contains('\'') || b.Contains('\'')) return false;
        return a.Length > 2 && b.Length > 2 && SourceSupport.StemsMatch(ArabicText.Stem(a), ArabicText.Stem(b));
    }

    private static List<string> Missing(IReadOnlyList<string> of, IReadOnlyList<string> from) => of.Where(x => !from.Any(y => Same(x, y))).ToList();
    private static double Share(IReadOnlyList<string> of, IReadOnlyList<string> from) => of.Count == 0 ? 0 : 1 - Missing(of, from).Count / (double)of.Count;

    /// <summary>The length of the longest common subsequence. Here a word must be the very same one, or "eats" and "eaten" could not be told apart.</summary>
    private static int Common(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        var row = new int[b.Count + 1];
        foreach (var x in a)
            for (int j = 1, corner = 0; j <= b.Count; j++)
            {
                var above = row[j];
                row[j] = x == b[j - 1] || x.Length > 3 && ArabicText.Stem(x) == ArabicText.Stem(b[j - 1]) ? corner + 1 : Math.Max(above, row[j - 1]);
                corner = above;
            }
        return row[^1];
    }
}
