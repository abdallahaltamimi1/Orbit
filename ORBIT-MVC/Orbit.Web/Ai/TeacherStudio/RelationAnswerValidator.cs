using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Rag;
using Orbit.Ai.Text;
using Orbit.Ai.Validation;
using Orbit.Web.Ai.StudentLearning;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// Questions about a relation that holds under a condition. The source prints "when the mass stays constant, the acceleration increases as the net force
/// increases". Two questions follow from such a sentence: what happens to the acceleration when the net force changes and the mass is constant, and which
/// of two bodies with two masses accelerates more under the same net force.
///
/// The condition of the question must be the condition of the sentence, word for word in meaning: another condition, or none, leaves the question undecided.
/// So does every word this class does not understand. It knows no subject and no quantity by name.
/// </summary>
public sealed partial class RelationAnswerValidator : IAnswerValidator
{
    /// <summary>"While Constant stays the same, Effect moves the same way as Cause (Sign 1) or the other way (Sign -1)."</summary>
    private sealed record Rule(string Sentence, List<string> Constant, List<string> Cause, List<string> Effect, int Sign);

    // All patterns are read against ArabicText.Normalize in lower case.
    [GeneratedRegex(@"[،,]?\s*(?<!\p{L})(?:و|ف)?(?:(?:عندما|اذا|حين|بينما|علي\s+ان|مع|عند)\s+)?(?:[تي]بقي|بقيت|بقي|بقاء|ظلت|ظل|[تي]ظل|كانت|كان)\s+(?<q>\p{L}+(?:\s+\p{L}+){0,2}?)\s+ثابت(?:ه|ا)?(?!\p{L})" +
        @"|(?:مع|عند)\s+(?:ثبات|ثبوت|تثبيت)\s+(?<q>ال\p{L}+(?:\s+ال\p{L}+){0,2})(?!\p{L})" +
        @"|(?:\s+و|[،,]\s*و?)(?<q>ال\p{L}+(?:\s+ال\p{L}+){0,2})\s+ثابت(?:ه|ا)?(?!\p{L})" +
        @"|,?\s*\b(?:and|when|if|while|with|provided(?:\s+that)?|as\s+long\s+as)\s+(?:the\s+)?(?<q>\p{L}+(?:\s+\p{L}+){0,2}?)\s+(?:(?:is|are|stays?|remains?|kept|held)\s+)*(?:constant|fixed|unchanged|the\s+same)\b" +
        @"|,?\s*\b(?:at|for|with|under)\s+(?:a\s+)?(?:constant|fixed)\s+(?<q>\p{L}+(?:\s+\p{L}+){0,2}?)(?=\s*(?:[,.?]|$))")] private static partial Regex Condition();
    [GeneratedRegex(@"(?<!\p{L})(?:كلما|عندما|اذا|عند|when|whenever|as|if)(?!\p{L})")] private static partial Regex Link();
    [GeneratedRegex(@"(?<!\p{L})ف?ماذا\s+يحدث\s+لل?|(?<!\p{L})ف?كيف\s+[يت]تغير\s+|\bwhat\s+(?:happens|will\s+happen)\s+to\s+|\bhow\s+(?:does|will|do)\s+")] private static partial Regex AsksEffect();
    [GeneratedRegex(@"(?<!\p{L})(?:ايهما|ايهم|اي|ايه)(?!\p{L})|\bwhich\b")] private static partial Regex AsksWhich();
    [GeneratedRegex(@"(?<!\p{L})[وب]?(?:نفس|نفسها|نفسه|ذاتها|ذاته|واحده|واحد|متساويه|متساوي|متساويان|ثابته|ثابت|ثابتا)(?!\p{L})|\b(?:same|equal|equally|identical|constant|fixed)\b")] private static partial Regex Sameness();
    [GeneratedRegex(@"(?<!\p{L})(?:و|ف)?(?:لا\s+[يت]تغير|لن\s+[يت]تغير|[يت]بقي\s+(?:كما\s+(?:هو|هي)|ثابت(?:ا|ه)?)|لا\s+[يت]تاثر)(?!\p{L})|\b(?:(?:does|will|do)\s+not\s+change|stays?\s+(?:the\s+same|constant)|remains?\s+(?:the\s+same|constant|unchanged)|no\s+change|unchanged)\b")] private static partial Regex NoChange();
    [GeneratedRegex(@"(?<!\p{L})[وف]?(?:لا|ليس|ليست|لم|لن|غير|دون|بدون|الا|ما\s+لم|حتي|not|no|never|without|unless|until|except)(?!\p{L})")] private static partial Regex Limits();
    // "It doubles" says more than "it increases".
    [GeneratedRegex(@"تضاعف|ضعف|نصف|\b(?:doubl|halv|half|twice|tripl)\p{L}*")] private static partial Regex HowMuch();
    [GeneratedRegex(@"\p{L}+")] private static partial Regex Word();
    // Words that name no quantity.
    private static readonly HashSet<string> Empty = new(StringComparer.Ordinal)
        { "the", "a", "an", "of", "its", "it", "in", "is", "are", "has", "have", "does", "do", "will", "change", "changes", "هو", "هي", "له", "لها", "مقدار", "قيمه", "من", "في" };

    public AnswerJudgement Check(LearningQuestion question, IReadOnlyList<string> passages, bool arabic)
    {
        var prompt = Normal(question.Prompt);
        if (Limits().IsMatch(prompt) || HowMuch().IsMatch(prompt)) return AnswerJudgement.NotDecided;
        var (effect, which) = (AsksEffect().Matches(prompt), AsksWhich().Matches(prompt));
        if (effect.Count + which.Count != 1) return AnswerJudgement.NotDecided;
        var rules = AnswerValidators.Sentences(passages).Select(Read).OfType<Rule>().ToList();
        if (rules.Count == 0) return AnswerJudgement.NotDecided;
        return effect.Count == 1 ? Direction(question, prompt, rules) : Comparison(question, prompt, which[0], rules);
    }

    // ---- The rule of the source ---------------------------------------------------------------------------------------------------------------

    private static Rule? Read(string sentence)
    {
        var text = Normal(sentence);
        if (Limits().IsMatch(text) || HowMuch().IsMatch(text) || TakeCondition(text) is not var (constant, rest) || Link().Matches(rest) is not [var link]) return null;
        var (before, after) = (rest[..link.Index], rest[(link.Index + link.Length)..]);
        if (Terms(before).Count == 0)
        {
            // "As the force increases, the acceleration increases." The two parts stand after the link.
            if (Regex.Split(after, @"[،,]") is not [var first, var second]) return null;
            (before, after) = (second, first);
        }
        return Moved(before) is var (effect, up) && Moved(after) is var (cause, changed) ? new(sentence, constant, cause, effect, up * changed) : null;
    }

    /// <summary>What is kept constant, and the text without it. Null when the text names no condition or more than one.</summary>
    private static (List<string> Constant, string Text)? TakeCondition(string text) =>
        Condition().Matches(text) is [var one] && Terms(one.Groups["q"].Value) is { Count: > 0 } constant && ChangedFact.Directions(one.Groups["q"].Value).Count == 0
            ? (constant, text[..one.Index] + " " + text[(one.Index + one.Length)..]) : null;

    /// <summary>"The net force increases": the quantity and its direction.</summary>
    private static (List<string> Quantity, int Direction)? Moved(string text) =>
        ChangedFact.Directions(text) is [var direction] && Terms(ChangedFact.WithoutDirections(text)) is { Count: > 0 } quantity ? (quantity, direction) : null;

    /// <summary>The rule that the question is about. None when two sentences say different things.</summary>
    private static Rule? Only(IEnumerable<Rule> rules) => rules.ToList() is { Count: > 0 } found && found.All(x => x.Sign == found[0].Sign) ? found[0] : null;

    // ---- "What happens to E when C increases and X is constant?" ------------------------------------------------------------------------------

    private static AnswerJudgement Direction(LearningQuestion question, string prompt, List<Rule> rules)
    {
        if (TakeCondition(prompt) is not var (constant, rest) || AsksEffect().Matches(rest) is not [var ask] || Link().Matches(rest) is not [var link]) return AnswerJudgement.NotDecided;
        var (asked, change) = link.Index > ask.Index ? (rest[(ask.Index + ask.Length)..link.Index], rest[(link.Index + link.Length)..]) : (rest[(ask.Index + ask.Length)..], rest[(link.Index + link.Length)..ask.Index]);
        if (ChangedFact.Directions(asked).Count > 0 || Moved(change) is not var (cause, moved)) return AnswerJudgement.NotDecided;
        var effect = Terms(asked);
        if (Only(rules.Where(x => Same(x.Constant, constant) && Same(x.Cause, cause) && Same(x.Effect, effect))) is not { } rule) return AnswerJudgement.NotDecided;
        return new(AnswerValidators.Judge(question, text => Said(Normal(text), effect) is { } said ? said == rule.Sign * moved : null), rule.Sentence);
    }

    /// <summary>1 "it increases", -1 "it decreases", 0 "it does not change", null when the answer says anything else.</summary>
    private static int? Said(string text, List<string> effect)
    {
        var (still, rest) = (NoChange().Matches(text).Count, NoChange().Replace(text, " "));
        if (Limits().IsMatch(rest) || HowMuch().IsMatch(rest) || rest.Any(char.IsDigit) || !Terms(ChangedFact.WithoutDirections(rest)).All(x => effect.Any(y => SourceSupport.StemsMatch(x, y)))) return null;
        return (still, ChangedFact.Directions(rest)) switch { (1, []) => 0, (0, [var one]) => one, _ => null };
    }

    // ---- "The same net force acts on 4 kg and on 8 kg. Which accelerates more?" ----------------------------------------------------------------

    private static AnswerJudgement Comparison(LearningQuestion question, string prompt, Match which, List<Rule> rules)
    {
        // One thing is the same, two values differ, and one word says what is asked: more or less.
        if (Sameness().Matches(prompt) is not [var same] || SchoolQuantities.Read(question.Prompt) is not [{ Unit.Length: > 0 } a, { Unit.Length: > 0 } b] || ChangedFact.Directions(prompt) is not [var wanted] ||
            !ScientificCalculator.TryConvert(b.Value, b.Unit, a.Unit, out var second) || SchoolQuantities.Same(a, b)) return AnswerJudgement.NotDecided;
        var asked = prompt[(which.Index + which.Length)..];
        if (ChangedFact.Directions(asked).Count != 1) return AnswerJudgement.NotDecided;
        // Objects may be named again ("which box"), other words may not appear.
        var earlier = Terms(prompt[..which.Index]);
        var effect = Terms(ChangedFact.WithoutDirections(Sameness().Replace(asked, " ")));
        bool About(Rule rule) => rule.Effect.All(x => effect.Any(y => Names(x, y))) && effect.All(x => rule.Effect.Any(y => Names(y, x)) || earlier.Any(y => SourceSupport.StemsMatch(x, y))) &&
            Beside(prompt, same, rule.Constant) && NamedBefore(question.Prompt, 0, a, rule.Cause) && NamedBefore(question.Prompt, a.Index + a.Length, b, rule.Cause);
        if (Only(rules.Where(About)) is not { } found) return AnswerJudgement.NotDecided;
        var larger = second.Value > a.Value ? b : a;
        var (right, other) = found.Sign * wanted > 0 == ReferenceEquals(larger, a) ? (a, b) : (b, a);
        var known = Terms(prompt);
        return new(AnswerValidators.Judge(question, text =>
        {
            var plain = Normal(text);
            if (Limits().IsMatch(plain) || ChangedFact.Directions(plain).Count > 0) return null;
            var values = SchoolQuantities.Read(text);
            if (values.Count == 0) return Sameness().IsMatch(plain) ? false : null;
            if (values is not [var one] || !Terms(plain).Where(x => SchoolQuantities.Unit(x) is null).All(x => known.Any(y => SourceSupport.StemsMatch(x, y)))) return null;
            return SchoolQuantities.Same(one, right) ? true : SchoolQuantities.Same(one, other) ? false : null;
        }), found.Sentence);
    }

    /// <summary>Whether the word "same" stands next to exactly this quantity: «قوة محصلة واحدة», "the same net force".</summary>
    private static bool Beside(string prompt, Match same, List<string> quantity) =>
        Same(Terms(prompt[..same.Index]).TakeLast(quantity.Count).ToList(), quantity) || Same(Terms(prompt[(same.Index + same.Length)..]).Take(quantity.Count).ToList(), quantity);

    /// <summary>Whether the value is a value of this quantity: its name stands right before it («كتلته 4 kg», "a mass of 4 kg").</summary>
    private static bool NamedBefore(string prompt, int from, SchoolQuantity value, List<string> quantity) => Same(Terms(Normal(prompt[from..value.Index])).TakeLast(quantity.Count).ToList(), quantity);

    /// <summary>The name of a quantity and the verb for it: «التسارع» and «يتسارع», "acceleration" and "accelerates".</summary>
    private static bool Names(string noun, string word) => SourceSupport.StemsMatch(noun, word) || (word.Length > 4 && word[0] == 'ي' && SourceSupport.StemsMatch(noun, word[1..])) ||
        (noun.Length >= 7 && word.Length >= 7 && char.IsAsciiLetter(noun[0]) && noun[..7] == word[..7]);

    private static string Normal(string text) => ArabicText.Normalize(text).ToLowerInvariant();
    private static List<string> Terms(string text) => Word().Matches(text).Select(x => x.Value).Where(x => !Empty.Contains(x)).SelectMany(x => ArabicText.Tokenize(x, dropStopWords: false)).ToList();
    /// <summary>The same words in any order, none missing and none more. "Force" is not "net force".</summary>
    private static bool Same(List<string> a, List<string> b) => a.Count == b.Count && a.All(x => b.Any(y => SourceSupport.StemsMatch(x, y))) && b.All(x => a.Any(y => SourceSupport.StemsMatch(x, y)));
}
