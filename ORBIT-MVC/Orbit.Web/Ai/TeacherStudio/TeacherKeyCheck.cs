using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Rag;
using Orbit.Ai.Text;
using Orbit.Web.Ai.StudentLearning;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// Confirms the answer of a teacher's question from a second, independent answer that never saw the key. Two things must hold:
/// both answers are the same, and ONE sentence of the cited passage answers THIS question with it. A sentence that only contains the same words or the
/// same number proves nothing: it must also speak about what the question asks, and it must not support another choice as well. When that cannot be
/// shown, the question is not confirmed; it goes to the teacher with the reason (<see cref="NotAnswered"/>, <see cref="Underdetermined"/> ...).
///
/// It differs from the student check (<see cref="PracticeKeyVerifier"/>) in what it reads, not in what it requires: the whole cited passage instead
/// of its first 220 characters, and the same answer in another word form ("equal in size" and "equal sizes") instead of the same letters only.
/// Every number, sign and negation must still be the same. A number may be written in another form («ثلاثة أرقام» and «3 أرقام», "0.5 m" and "50 cm").
///
/// A calculated answer is not printed in any source. It is confirmed when the independent solution proves itself: a printed relation, the values of
/// the question, right arithmetic and right units (<see cref="DerivedCalculation"/>), with the same result as the key.
/// </summary>
public static partial class TeacherKeyCheck
{
    public const string Confirmed = "confirmed";

    // Why two equal answers are still not enough. The teacher sees the reason and corrects or accepts the question.
    /// <summary>The source has the words of the answer, but in a sentence about something else.</summary>
    public const string NotAnswered = "NotAnswered";
    /// <summary>The question compares things, and neither the question nor the source gives what the comparison needs.</summary>
    public const string Underdetermined = "Underdetermined";
    /// <summary>The source supports another choice in the same way.</summary>
    public const string TwoAnswers = "TwoAnswers";
    /// <summary>The question asks what is not so (or the source says what is not so), and the other one does not.</summary>
    public const string Opposite = "Opposite";
    /// <summary>The question already says its own answer.</summary>
    public const string GivesAnswer = "GivesAnswer";
    /// <summary>Two independent calculations agree and their arithmetic is right, but no source prints the relation they used.</summary>
    public const string RelationNotInSource = "RelationNotInSource";

    /// <summary>The part of what is asked that the sentence has to speak about.</summary>
    private const double AskedCoverage = 0.6;

    [GeneratedRegex(@"\[S\d+\]")] private static partial Regex Marker();
    [GeneratedRegex(@"(?<=[.!?؟])\s+|\r?\n+")] private static partial Regex SentenceEnd();
    [GeneratedRegex(@"[\p{L}\p{Nd}]+")] private static partial Regex Word();
    [GeneratedRegex(@"^(?:it|they|he|she)\s+(?=\p{L}+$)")] private static partial Regex Pronoun();
    [GeneratedRegex(@"«[^»]*»|""[^""]*""|“[^”]*”")] private static partial Regex Quoted();
    /// <summary>A question without the text it quotes: «In the sentence "..."» does not give away what it asks about.</summary>
    public static string WithoutQuoted(string text) => Quoted().Replace(text, " ");
    // A language lesson teaches these words. They are too common to count as content, but "She was" and "She did not" are not the same answer.
    [GeneratedRegex(@"(?<!\p{L})(?:is|are|am|was|were|be|been|do|does|did|has|have|had|will|would|can|could)(?!\p{L})")] private static partial Regex Auxiliary();
    private static bool KeepsAuxiliaries(string answer, string text) =>
        Auxiliary().Matches(Plain(answer)).Select(x => x.Value).ToHashSet().IsSubsetOf(Auxiliary().Matches(Plain(text)).Select(x => x.Value).ToHashSet());
    // «walk becomes walked»: a form and what it changes to.
    [GeneratedRegex(@"(?<!\p{L})(?<from>\p{L}+)\s+(?:becomes|(?:changes|turns)\s+(?:in)?to|[يت]صبح)\s+(?<to>\p{L}+)")] private static partial Regex Change();
    [GeneratedRegex(@"[0-9]+(?:[.,٫][0-9]+)?")] private static partial Regex Number();
    [GeneratedRegex(@"(?<!\p{L})(?:و?لا|و?ليس|و?ليست|لن|لم|غير|دون|بدون|not|no|never|without)(?!\p{L})")] private static partial Regex Negation();
    // "more precise", "largest", «أي قياس أدق», «الأكبر»: the word that says what is compared. Without «ال» the Arabic form only counts after «أي», because
    // «أين» and «أثر» look the same. A word that only looks like a comparison ("water") is asked for in the source sentence too, which can only be stricter.
    [GeneratedRegex(@"\b(?:more|less|most|least)\s+(?<word>\p{L}{3,})|\b(?<word>\p{L}{2,}(?:er|est))\b|(?<!\p{L})ال(?<word>أ\p{L}{2,3})(?!\p{L})" +
        @"|(?<=(?<!\p{L})[أا]ي(?:هما|ها|هم)?\s[^؟?]*)(?<!\p{L})(?<word>أ\p{L}{2,3})(?!\p{L})", RegexOptions.IgnoreCase)]
    private static partial Regex Comparison();
    // A textbook also prints what is wrong («خطأ شائع: الظن أن ...», "Many people think that ..."). Such a sentence is no evidence.
    [GeneratedRegex(@"(?<!\p{L})(?:خط[أا]\s+شائع|فهم\s+خاطئ|مفهوم\s+خاطئ|(?:ال)?ظن|يظن\p{L}*|يعتقد\p{L}*)(?!\p{L})|\b(?:common\s+(?:mistake|error)|misconception|(?:think|believe)s?\s+that|mistakenly|wrongly)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Mistaken();
    [GeneratedRegex(@"[،؛,;:]\s+")] private static partial Regex ClauseEnd();
    // Two facts joined by "and" or «و».
    [GeneratedRegex(@"[،؛,;:]\s+|\s+and\s+|\s+و(?=\p{L})", RegexOptions.IgnoreCase)] private static partial Regex FactEnd();
    // "Which is larger, A or B?" names its answers without giving one away.
    [GeneratedRegex(@"\b(?:or|and|than)\b|(?<!\p{L})(?:ام|او|من\s+بين)(?!\p{L})|\s+و(?=\p{L}|\p{Nd})", RegexOptions.IgnoreCase)] private static partial Regex Alternatives();
    // A sentence that starts like this still speaks about the sentence before it.
    [GeneratedRegex(@"^\W*(?:و?هو|و?هي|و?هما|و?هم|it|they|this|these)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex SameSubject();
    [GeneratedRegex(@"^\s*(?:[(\[]?[1-3أ-تA-Ca-c][)\].:\-]|[-*•])\s+")] private static partial Regex OptionMark();

    /// <returns>Result is <see cref="Confirmed"/> or why not (for the log, without the question's text). Evidence is the source sentence that states the answer.
    /// Doubt is the code of a question that only the teacher can decide; it is null for a confirmed question and for one that is simply refused.</returns>
    public static (string Result, string? Evidence, string? Doubt) Check(LearningQuestion question, AiAnswer? independent)
    {
        var (result, evidence) = CheckAnswer(question, independent, out var doubt);
        return (result, evidence, doubt);
    }

    private static (string Result, string? Evidence) CheckAnswer(LearningQuestion question, AiAnswer? independent, out string? doubt)
    {
        doubt = null;
        if (independent is not { IsSuccess: true }) return ("no independent answer from the sources", null);
        var numbers = Marker().Matches(independent.Text).Select(x => x.Value.Trim('[', ']')).ToHashSet();
        var passages = independent.Citations.Where(x => x.Cited && numbers.Contains(x.Marker)).Select(x => x.Passage ?? x.Excerpt).ToList();
        // An answer of two words often has no marker. The sentence that states it is then looked for in everything the model read.
        if (passages.Count == 0) passages = [.. independent.Passages];
        if (passages.Count == 0) return ("the independent answer cites no source", null);
        if (IsCalculation(question)) return Calculated(question, independent, passages, out doubt);

        var given = OptionMark().Replace(Marker().Replace(independent.Text, ""), "").Trim().TrimEnd('.', '!', '?', '؟', '،', ' ');
        string key;
        if (question.Kind == "MC")
        {
            if (!int.TryParse(question.CorrectAnswer, out var number) || question.Options.ElementAtOrDefault(number - 1) is not { } correct) return ("unreadable key", null);
            key = correct;
            var chosen = ChosenOption(question.Options, given);
            if (chosen < 0) chosen = SaidOption(question.Options, given);
            if (chosen != number - 1) return (chosen < 0 ? "no single option was named" : "another option was chosen", null);
        }
        else
        {
            key = question.CorrectAnswer;
            // An answer of several sentences gives the key when one of them does.
            if (!SameAnswer(question.Prompt, key, given) && !(SentenceEnd().Split(given) is { Length: > 1 } parts && parts.Any(x => SameAnswer(question.Prompt, key, x)))) return ("a different answer was given", null);
        }
        var sentences = passages.SelectMany(Statements).ToList();
        if (!sentences.Any(x => States(x.Text, key))) return ("no source sentence states the answer", null);
        // «العلمَ» where the source writes «العلمُ»: in a language lesson the ending is the answer.
        if (Orbit.Ai.Validation.ChangedFact.Ending(key, passages) is not null) return ("another ending than in the source", null);
        var evidence = Changed(question.Prompt, key, passages) ?? Supporting(question, key, sentences, out doubt);
        return evidence is null ? ("not proven: " + doubt, null) : (Confirmed, evidence);
    }

    /// <summary>The sentences of a passage. What a sentence is about includes the one before it when it starts with "it" or «وهي».</summary>
    private static IEnumerable<(string Text, string About)> Statements(string passage)
    {
        var before = "";
        foreach (var sentence in SentenceEnd().Split(passage).Select(x => x.Trim()).Where(x => x.Length > 0))
        {
            if (!Mistaken().IsMatch(sentence)) yield return (sentence, SameSubject().IsMatch(sentence) ? before + " " + sentence : sentence);
            before = sentence;
        }
    }

    /// <summary>
    /// "What is the past simple of play?" is answered by "play becomes played", when everything else the question asks about stands in the sentences right
    /// before it, which say what the change is. One form with two results in the source proves nothing.
    /// </summary>
    private static string? Changed(string prompt, string key, IReadOnlyList<string> passages)
    {
        const int before = 4;
        var (asked, answer) = (Plain(prompt), Plain(key));
        if (Negation().IsMatch(Normal(prompt))) return null;
        foreach (var passage in passages)
        {
            var sentences = SentenceEnd().Split(passage);
            var changes = sentences.SelectMany((x, i) => Change().Matches(Normal(x)).Select(y => (From: y.Groups["from"].Value, To: y.Groups["to"].Value, At: i))).Where(x => HasWords(asked, x.From)).ToList();
            if (changes.Select(x => (x.From, x.To)).Distinct().Count() != 1 || changes[0].To != answer) continue;
            var (from, _, at) = changes[0];
            var rest = SourceSupport.ContentTerms(Normal(prompt)).Where(x => x != from).ToList();
            var near = Normal(string.Join(' ', sentences.Skip(Math.Max(0, at - before)).Take(Math.Min(at, before) + 1)));
            if (rest.Count >= 1 && SourceSupport.LexicalCoverage(rest, near) >= 1) return sentences[at];
        }
        return null;
    }

    /// <summary>The source sentence that answers the question with the key, or null and why no sentence does.</summary>
    private static string? Supporting(LearningQuestion question, string key, IReadOnlyList<(string Text, string About)> sentences, out string? doubt)
    {
        // A source sentence about the very text the question quotes: the quoted words are what both speak about, not what the sentence answers.
        var quoted = Quoted().Matches(question.Prompt).Select(x => Plain(x.Value)).Where(x => x.Length > 0).ToHashSet();
        var same = quoted.Count > 0 && sentences.Any(x => Quoted().Matches(x.Text).Any(y => quoted.Contains(Plain(y.Value))));
        var full = sentences.Where(x => Quoted().Matches(x.Text).Any(y => quoted.Contains(Plain(y.Value)))).ToList();
        if (same) sentences = [.. full.Select(x => (WithoutQuoted(x.Text), WithoutQuoted(x.About)))];
        // The teacher sees the sentence as the source prints it.
        string AsPrinted(string text) => same ? full.First(x => WithoutQuoted(x.Text) == text).Text : text;
        var prompt = Normal(same ? WithoutQuoted(question.Prompt) : question.Prompt);
        var others = question.Kind == "MC" ? question.Options.Where(x => x != key).ToList() : [];
        // What the question says besides its answer and its choices. The choices of "Which is larger, A or B?" are not what it asks.
        var said = SourceSupport.ContentTerms(Normal(key)).Concat(others.Where(x => HasWords(Plain(question.Prompt), Plain(x))).SelectMany(x => SourceSupport.ContentTerms(Normal(x)))).ToList();
        var asked = SourceSupport.ContentTerms(prompt).Where(x => !said.Any(y => SourceSupport.StemsMatch(x, y))).ToList();
        var compared = Comparison().Matches(question.Prompt).Select(x => Normal(x.Groups["word"].Value)).Where(x => !HasWords(Plain(key), x)).Distinct().ToList();
        var (keyText, promptText) = (Plain(key), Plain(question.Prompt));
        // «In the sentence "..."»: a text the question is about does not give its answer away.
        if (HasWords(Plain(Quoted().Replace(question.Prompt, " ")), keyText) && !others.Any(x => HasWords(promptText, Plain(x))) && !Alternatives().IsMatch(prompt)) { doubt = GivesAnswer; return null; }

        // A comparison needs a sentence that makes the same comparison. A general rule («the smaller the division, the ...») does not say which of two
        // values it holds for, and nothing about the instrument or the uncertainty can be guessed from the values themselves.
        bool Compares(string about) => compared.All(x => HasStem(about, x));
        bool Speaks(string about) => asked.Count == 0 || SourceSupport.LexicalCoverage(asked, Normal(about)) >= AskedCoverage;
        var stated = sentences.Where(x => States(x.Text, key)).OrderByDescending(x => SourceSupport.LexicalCoverage(asked, Normal(x.About))).ToList();
        var speaking = stated.Where(x => Speaks(x.About) && Compares(x.About)).ToList();
        if (speaking.Count == 0)
        {
            doubt = compared.Count > 0 && !stated.Any(x => Compares(x.About)) || others.Count > 0 && question.Options.Count(x => OneQuantity(x) is not null) >= 2 ? Underdetermined : NotAnswered;
            return null;
        }
        // "Which one is NOT ...": a sentence without a negation speaks for the wrong side, and the other way round.
        // Another sentence that speaks about more of what is asked, and does not give this answer, is the one that answers it: "a voltmeter is connected in
        // parallel" against "an ammeter is connected in series" when the question is about the voltmeter.
        double Share(string text) => asked.Count == 0 ? 0 : SourceSupport.LexicalCoverage(asked, Normal(text));
        var best = speaking.Max(x => Share(x.About));
        if (sentences.Any(x => !States(x.Text, key) && Share(x.About) > best && Compares(x.About))) { doubt = NotAnswered; return null; }
        // The same inside one sentence that gives each of two things its own answer.
        bool Outdone((string Text, string About) x) => Fact(x.Text, key) is var own && own != x.Text && FactEnd().Split(x.Text).Any(y => !States(y, key) && others.Any(r => States(y, r)) && Share(y) > Share(own));
        if (speaking.All(Outdone)) { doubt = NotAnswered; return null; }
        speaking.RemoveAll(Outdone);
        var denies = Negation().IsMatch(prompt) || Negation().IsMatch(Normal(key));
        var agreeing = speaking.Where(x => Negation().IsMatch(Normal(Part(x.Text, key))) == denies).ToList();
        if (agreeing.Count == 0) { doubt = Opposite; return null; }
        if (Definition(question.Prompt, key, others, agreeing, sentences) is { } defining) { doubt = null; return AsPrinted(defining); }
        // A choice that contains the key, or is contained in it, is told apart by the words the two do not share.
        var rivals = others.Where(x => !HasWords(Plain(x), keyText) && !HasWords(keyText, Plain(x))).ToList();
        // "A larger current passes" has all its words in "a larger resistance lets a smaller current pass", but not next to each other; the key has.
        // The sentence must say it of the key alone: in "mass in kilograms, length in metres" each part has its own answer.
        var alone = agreeing.Where(x => rivals.All(r => !States(x.Text, r) || InOrder(key, x.Text) && !InOrder(r, x.Text)) || (Fact(x.Text, key) is var fact && !rivals.Any(r => States(fact, r)) && Speaks(fact))).ToList();
        if (alone.Count == 0 || sentences.Any(x => rivals.Any(r => States(x.Text, r) && !States(x.Text, key)) && Speaks(x.About) && Share(x.About) >= Share(alone[0].About) && Compares(x.About) &&
                Negation().IsMatch(Normal(x.Text)) == denies)) { doubt = TwoAnswers; return null; }
        doubt = null;
        return AsPrinted(alone[0].Text);
    }

    // "What is X?", "X is:", «ما X؟», «ما المقصود بـ X؟», «X هي:».
    [GeneratedRegex(@"^\W*(?:(?:ما|ماذا)\s+(?:(?:هو|هي)\s+)?(?:(?:معني|تعريف|مفهوم)\s+|(?:المقصود|يقصد|نقصد)\s+ب(?:ـ\s*)?)?|what\s+(?:is|are)\s+(?:meant\s+by\s+|the\s+meaning\s+of\s+|the\s+definition\s+of\s+)?(?:the\s+|an?\s+)?|define\s+(?:the\s+|an?\s+)?)(?<term>[\p{L}\p{Nd}\s]+?)\s*[؟?.:]*\s*$|^\W*(?<term>[\p{L}\p{Nd}\s]+?)\s+(?:هو|هي|is|are)\s*:?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex AsksMeaning();
    [GeneratedRegex(@"(?<!\p{L})(?:هو|هي|تسمي|يسمي|نسمي|يعرف|تعرف|تعني|يعني|يقصد|is|are|means?|called|known|named|defined)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Defining();

    /// <summary>
    /// "What is X?" is answered by a sentence that says "X is" and then the key, word for word. The other choices are often made of the same words («the
    /// original length» in «the increase of the length over the original length»), or stand in a sentence that only uses X. That is no second answer. It
    /// is one when a sentence defines X with that choice too, or when the defining sentence says the choice besides the key. Null: decided as any question.
    /// </summary>
    private static string? Definition(string prompt, string key, IReadOnlyList<string> others, IReadOnlyList<(string Text, string About)> agreeing,
        IReadOnlyList<(string Text, string About)> sentences)
    {
        if (AsksMeaning().Match(ArabicText.Normalize(prompt)) is not { Success: true } asked) return null;
        var (term, answer) = (Plain(asked.Groups["term"].Value), Plain(key));
        if (term.Length < 3 || term.Split(' ').Length > 4 || answer.Split(' ').Length < 2) return null;
        bool Defines(string text, string meaning) => new[] { "هو", "هي", "is", "are", "is the", "is a", "is an", "are the" }.Any(x => HasWords(text, $"{term} {x} {meaning}"));
        foreach (var sentence in agreeing.Select(x => x.Text).Where(x => Defines(Plain(x), answer)))
        {
            var rest = (" " + Plain(sentence) + " ").Replace(" " + answer + " ", " ", StringComparison.Ordinal);
            if (!others.Any(x => States(rest, x)) && !sentences.Any(x => HasWords(Plain(x.Text), term) && Defining().IsMatch(Normal(x.Text)) && !HasWords(Plain(x.Text), answer) && others.Any(y => States(x.Text, y)))) return sentence;
        }
        return null;
    }

    /// <summary>The part of a sentence, between commas, that states the answer; the whole sentence when no part does alone.</summary>
    private static string Part(string sentence, string key) => ClauseEnd().Split(sentence).FirstOrDefault(x => States(x, key)) ?? sentence;

    /// <summary>The single fact of a joined sentence that states the answer; the whole sentence when no fact does alone.</summary>
    private static string Fact(string sentence, string key) => FactEnd().Split(sentence).FirstOrDefault(x => States(x, key)) ?? sentence;

    private static bool HasStem(string text, string word) =>
        ArabicText.Tokenize(word, dropStopWords: false).All(x => ArabicText.Tokenize(Normal(text), dropStopWords: false).Any(y => SourceSupport.StemsMatch(x, y)));

    /// <summary>
    /// The request for the independent answer. It never shows the key. A calculated answer is asked for with its relation and its substitution, so
    /// that ORBIT can check each step.
    /// </summary>
    public static string Request(LearningQuestion question, string language)
    {
        var arabic = language == "ar";
        var text = IsCalculation(question)
            ? arabic
                ? "حل المسألة الآتية بالعلاقة المطبوعة في المصادر المعتمدة فقط. اكتب سطرًا واحدًا فقط بهذا الترتيب: العلاقة بالرموز = التعويض بالأعداد والوحدات = الناتج مع وحدته، ثم رمز المصدر. " +
                  "استخدم × للضرب و / للقسمة، واكتب الوحدات بالرموز اللاتينية. مثال للشكل فقط: P = W / t = 900 J / 6 s = 150 W [S1]. لا تكتب شرحًا ولا رقم الخيار. إذا لم تكن العلاقة في المصادر فاكتب NO_ANSWER_IN_SOURCES."
                : "Solve this problem only with a relation printed in the approved sources. Write one line in this order: the relation in symbols = the values with their units = the result with its unit, then the source marker. " +
                  "Use × to multiply and / to divide. Layout only: P = W / t = 900 J / 6 s = 150 W [S1]. No explanation and no option number. If the relation is not in the sources, write NO_ANSWER_IN_SOURCES."
            : question.Kind == "MC"
                ? arabic
                    ? "اختر الخيار الصحيح الوحيد اعتمادًا على المصادر المعتمدة، وانسخ نصه كما هو دون كلمات أخرى، ثم رمز المصدر مثل [S1]. لا تكتب رقم الخيار ولا شرحًا. إذا لم يدعم المصدر خيارًا واحدًا بعينه فاكتب NO_ANSWER_IN_SOURCES."
                    : "Choose the only correct option from the approved sources and copy its text exactly, with no other words, then the source marker such as [S1]. No option number and no explanation. If the sources do not support exactly one option, write NO_ANSWER_IN_SOURCES."
                : arabic
                    ? "أجب عن السؤال الآتي من المصادر المعتمدة فقط. اكتب الجواب وحده بكلمات المصدر نفسها وبأقل عدد من الكلمات، ثم رمز المصدر مثل [S1]. لا تكرر السؤال ولا تشرح. إذا لم يرد الجواب في المصادر فاكتب NO_ANSWER_IN_SOURCES."
                    : "Answer this question from the approved sources only. Write only the answer, in the source's own words and as few of them as possible, then the source marker such as [S1]. Do not repeat the question or explain. If the sources do not answer it, write NO_ANSWER_IN_SOURCES.";
        return text + "\n" + question.Prompt + (question.Kind == "MC" ? "\n" + string.Join("\n", question.Options.Select((x, i) => $"{i + 1}. {x}")) : "");
    }

    private static string? KeyText(LearningQuestion question) => question.Kind != "MC" ? question.CorrectAnswer
        : int.TryParse(question.CorrectAnswer, out var number) ? question.Options.ElementAtOrDefault(number - 1) : null;

    /// <summary>A question that gives two or more quantities and whose answer is one other quantity.</summary>
    private static bool IsCalculation(LearningQuestion question) =>
        SchoolQuantities.Read(question.Prompt) is { Count: >= 2 } given && KeyText(question) is { } key && SchoolQuantities.Read(key) is [var asked] && !given.Any(x => SchoolQuantities.Same(x, asked)) && !ArabicText.Normalize(question.Prompt).Contains("معنوي") &&
        !question.Prompt.Contains("significant", StringComparison.OrdinalIgnoreCase);

    private static (string Result, string? Evidence) Calculated(LearningQuestion question, AiAnswer independent, IReadOnlyList<string> passages, out string? doubt)
    {
        doubt = null;
        if (DerivedCalculation.Verify(question.Prompt, independent.Text, passages) is not { } solved)
        {
            // Only a person can say whether the relation is the right one. A key that the second calculation does not reach is simply refused.
            var last = SchoolQuantities.Read(Marker().Replace(independent.Text, " ")).LastOrDefault();
            if (last is not null && SchoolQuantities.Read(KeyText(question) ?? "") is [var expected] && SchoolQuantities.Same(last, expected) && DerivedCalculation.Arithmetic(independent.Text) != false) doubt = RelationNotInSource;
            return ("the calculation could not be confirmed from a printed relation", null);
        }
        bool Right(string text) => SchoolQuantities.Read(text) is [var one] && SchoolQuantities.Same(one, solved.Result);
        if (!Right(KeyText(question) ?? "")) return ("wrong calculation", null);
        if (question.Kind == "MC" && question.Options.Count(Right) != 1) return ("more than one option is right", null);
        return (Confirmed, passages.SelectMany(x => SentenceEnd().Split(x)).Select(x => x.Trim()).FirstOrDefault(x => DerivedCalculation.States(x, solved.Relation)) ?? solved.Relation);
    }

    private static string Plain(string text) => string.Join(' ', Word().Matches(Normal(text)).Select(x => x.Value));
    /// <summary>Normalized text in which small numbers are always digits, whether they were written as words or not.</summary>
    private static string Normal(string text) => SchoolQuantities.WordsToDigits(ArabicText.Normalize(text));
    private static bool HasWords(string text, string words) => words.Length > 0 && (" " + text + " ").Contains(" " + words + " ", StringComparison.Ordinal);

    /// <summary>The one option the answer names, or -1. An answer that names two options, or denies one, chooses none.</summary>
    private static int ChosenOption(IReadOnlyList<string> options, string answer)
    {
        var text = Plain(answer);
        var plain = options.Select(Plain).ToList();
        if (plain.IndexOf(text) is >= 0 and var exact) return exact;
        var named = Enumerable.Range(0, plain.Count).Where(i => HasWords(text, plain[i])).ToList();
        // "net force" also contains the option "force": the longest one is meant when it contains the others.
        var longest = named.OrderByDescending(i => plain[i].Length).FirstOrDefault(-1);
        if (longest < 0 || named.Any(i => !HasWords(plain[longest], plain[i]))) return -1;
        return SameSigns(options[longest], answer) ? longest : -1;
    }

    /// <summary>
    /// The one option whose words stand next to each other in an answer that is a whole sentence: "A smaller current passes" in "a larger resistance lets a
    /// smaller current pass". The words alone are not enough, because "a larger current passes" has all of its words there too.
    /// </summary>
    private static int SaidOption(IReadOnlyList<string> options, string answer) =>
        Enumerable.Range(0, options.Count).Where(i => States(answer, options[i]) && InOrder(options[i], answer)).ToList() is [var one] ? one : -1;
    private static bool InOrder(string option, string answer)
    {
        var (a, b) = (ArabicText.Tokenize(Normal(option)).ToList(), ArabicText.Tokenize(Normal(answer)).ToList());
        return a.Count >= 2 && Enumerable.Range(0, Math.Max(0, b.Count - a.Count + 1)).Any(i => a.Select((x, j) => SourceSupport.StemsMatch(x, b[i + j])).All(x => x));
    }

    private static bool SameAnswer(string prompt, string key, string answer)
    {
        if (Plain(key) == Plain(answer)) return SameSigns(key, answer);
        // "study becomes studied" is a full answer to "What is the past simple of study?".
        if (Change().Match(Normal(answer)) is { Success: true } change && Change().Match(Plain(answer)).Value == Plain(answer)) return change.Groups["to"].Value == Plain(key) && HasWords(Plain(prompt), change.Groups["from"].Value);
        if (key.Contains('=') || answer.Contains('=')) return false;
        if (OneQuantity(key) is { } expected && OneQuantity(answer) is { } stated) return SchoolQuantities.Same(expected, stated);
        // An answer may repeat the question before it answers. Those words and numbers are not part of the answer.
        if (!SameSigns(key, answer, prompt) || !KeepsAuxiliaries(key, answer)) return false;
        var a = SourceSupport.ContentTerms(Normal(key)).ToList();
        var asked = SourceSupport.ContentTerms(Normal(prompt));
        var b = SourceSupport.ContentTerms(Normal(answer)).Where(x => a.Any(y => SourceSupport.StemsMatch(x, y)) || !asked.Any(y => SourceSupport.StemsMatch(x, y))).ToList();
        var (shorter, longer) = a.Count <= b.Count ? (a, b) : (b, a);
        // The same content words, and at most a few more in one of them.
        return shorter.Count >= 2 && shorter.Count >= 0.6 * longer.Count && shorter.All(x => longer.Any(y => SourceSupport.StemsMatch(x, y)));
    }

    /// <summary>The quantity of a text that is nothing but one quantity ("0.5 m", «٥٠ سم»).</summary>
    private static SchoolQuantity? OneQuantity(string text) =>
        SchoolQuantities.Read(text) is [var one] && one.Unit.Length > 0 && !text.Remove(one.Index, one.Length).Any(char.IsLetterOrDigit) ? one : null;

    /// <summary>The same numbers and the same number of negations. Numbers of the question may be repeated in <paramref name="b"/>.</summary>
    private static bool SameSigns(string a, string b, string question = "")
    {
        static List<string> Numbers(string text) => Number().Matches(Normal(text)).Select(x => x.Value.Replace('٫', '.').Replace(',', '.')).Order().ToList();
        var (first, second, asked) = (Numbers(a), Numbers(b), Numbers(question));
        return first.SequenceEqual(second.Where(x => first.Contains(x) || !asked.Contains(x))) && Negation().Count(Normal(a)) == Negation().Count(Normal(b));
    }

    /// <summary>Whether one source sentence states the answer: word for word, or with all its content words and without a changed negation or condition.</summary>
    private static bool States(string sentence, string answer)
    {
        if (HasWords(Plain(sentence), Plain(answer))) return true;
        // One word: "decomposers" is stated by "a decomposer is ...", and "it increases" by "increases".
        var bare = Pronoun().Replace(Plain(answer), "");
        if (bare.Length >= 4 && !bare.Contains(' ') && char.IsAsciiLetter(bare[0])) return Plain(sentence).Split(' ').Any(x => x.TrimEnd('s') == bare.TrimEnd('s'));
        if (OneQuantity(answer) is { } quantity) return SchoolQuantities.Read(sentence).Any(x => SchoolQuantities.Same(x, quantity));
        var (said, stated) = (Normal(answer), Normal(sentence));
        var terms = SourceSupport.ContentTerms(said);
        var numbers = Number().Matches(stated).Select(x => x.Value).ToHashSet();
        return terms.Count >= 2 && !answer.Contains('=') && SourceSupport.LexicalCoverage(terms, stated) >= 1 && KeepsAuxiliaries(answer, sentence) && SourceSupport.Conflicts(said, terms, stated) is null &&
               Number().Matches(said).All(x => numbers.Contains(x.Value));
    }
}
