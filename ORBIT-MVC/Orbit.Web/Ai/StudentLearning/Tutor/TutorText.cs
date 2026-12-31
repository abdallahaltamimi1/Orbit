using System.Text;
using System.Text.RegularExpressions;
using Orbit.Ai.Rag;
using Orbit.Ai.Text;

namespace Orbit.Web.Ai.StudentLearning.Tutor;

/// <summary>The labelled lines of one tutor answer after the checks. Question and Expected are both set or both null.</summary>
public sealed record TutorPiece(string? Explanation, string? Example, string? Question, string? Expected, string? Hint)
{
    /// <summary>Two wrong choices for the question, why its answer is right, and the titles of the lesson's ideas. Each may be missing.</summary>
    public IReadOnlyList<string> Wrong { get; init; } = [];
    public string? Why { get; init; }
    public IReadOnlyList<string> Plan { get; init; } = [];
}

/// <summary>What the tutor asks the model for, and the strict reader of its answer. Requests are short: the state stays on the server.</summary>
public static partial class TutorText
{
    [GeneratedRegex(@"(?im)^[\s*#\-]*(?<key>EXPLANATION|EXAMPLE|QUESTION|ANSWER|HINT|WRONG|WHY|PLAN)[\s*]*[:：]")] private static partial Regex Label();
    [GeneratedRegex(@"\s*\[S\d+\]")] private static partial Regex Marker();

    // Each new explanation of a concept uses the next approach, so "explain differently" really is different.
    private static readonly string[] Approaches =
        ["the main idea in the simplest words", "a chain of cause and effect, one short step at a time", "a comparison of two cases that differ in one thing", "an everyday situation a student knows"];

    /// <summary>The same request for a session without a textbook: no sources, no markers, and an example in words, because no printed number supports it.</summary>
    public static string WithoutSources(string request) => request
        .Replace("Use only numbers that the sources print; without a suitable number describe the situation in words. End it with its marker [S#].", "Describe the situation in words, without a calculation.")
        .Replace(", each with its marker [S#].", ".").Replace(" with its marker [S#].", ".")
        .Replace("answerable in one sentence from the sources", "answerable in one sentence")
        .Replace("one or two short sentences that stay very close to the wording of the sources", "one or two short sentences that state the idea exactly as school books do")
        .Replace("If the sources do not answer this,", "If this is not a question about a school subject,");

    /// <summary>What one teaching request needs to know. The student's own answer is not repeated to the model.</summary>
    /// <param name="Retry">The student answered wrongly or asked for another explanation.</param>
    /// <param name="Misconception">The wrong idea to correct, or null.</param>
    /// <param name="Shown">Examples the student already saw.</param>
    /// <param name="Example">False when ORBIT writes the example itself.</param>
    /// <param name="Question">False when a question is still open or ORBIT writes it itself.</param>
    /// <param name="Repeated">The previous draft was too close to what the student already saw.</param>
    public sealed record Lesson(int Explanations, bool Retry, TutorMisconception? Misconception, IReadOnlyList<string> Asked, IReadOnlyList<string> Shown,
        bool Example, bool Question, bool Repeated = false)
    {
        /// <summary>What the student already knows, see <see cref="PriorKnowledge"/>.</summary>
        public string? Prior { get; init; }
        /// <summary>One idea of a guided lesson, with a fuller explanation. <see cref="Plan"/>: also name the ideas of the whole lesson.</summary>
        public bool Guided { get; init; }
        public bool Plan { get; init; }
        /// <summary>The ideas of this lesson that were already taught.</summary>
        public IReadOnlyList<string> Taught { get; init; } = [];
    }

    /// <summary>Extra lines for a session without a textbook, where the reviewer reads them too. With a textbook no source could support a wrong choice.</summary>
    public static string Extras(bool choices) => (choices ? "\nWRONG: two answers to the QUESTION that are clearly wrong but that a student could believe, each one sentence in the style and length of the ANSWER, separated by |." : "") +
        "\nWHY: one short sentence that says why the ANSWER is right.\nWhen the answer is right only under a condition, for example that the mass stays the same, the EXPLANATION and the QUESTION must say this condition.";

    public static string Teach(TutorConcept concept, string topic, Lesson lesson)
    {
        var text = new StringBuilder($"Topic: {topic}. Idea to teach: {concept.Name}. ");
        if (concept.Doubt is { } doubt) text.Append($"The student says: \"{Quoted(doubt, 300)}\". ");
        if (lesson.Misconception is { } wrong) text.Append(Target(wrong)).Append("Teach only this idea and why the wrong idea fails. Do not move on to another idea of the topic. ");
        if (lesson.Plan) text.Append("This is the first step of a longer lesson about the topic: teach only its first idea now. ");
        if (lesson.Taught.Count > 0) text.Append($"The student already learned: {string.Join(", ", lesson.Taught.Select(name => $"\"{Quoted(name, 90)}\""))}. Do not define or explain these again. " +
            $"Begin with what is new in \"{Quoted(concept.Name, 90)}\", and ask only about that new part. ");
        if (!lesson.Retry) text.Append(PriorKnowledge.Request(lesson.Prior));
        if (lesson.Guided) text.Append(PriorKnowledge.Depth);
        text.Append($"Teach directly. Do not ask for clarification or include questions in the explanation or worked example. Explain through {Approaches[lesson.Explanations % Approaches.Length]}. ");
        if (lesson.Retry) text.Append("The student already read an explanation, so use other words and another way to see it. " +
            "Use simpler language than before: everyday words and sentences of at most 12 words. ");
        if (lesson.Repeated) text.Append("Your last draft was too close to what the student already saw. Choose a clearly different situation and different sentences. ");
        if (lesson.Example && lesson.Shown.Count > 0)
            text.Append($"The student already saw these examples; do not use them, their objects or their numbers: {string.Join(" / ", lesson.Shown.TakeLast(3).Select(e => $"\"{Quoted(Clean(e), 160)}\""))}. ");
        text.Append("Write exactly these lines:\nEXPLANATION: " + (lesson.Guided ? "three to five" : "two or three") + " short sentences, each with its marker [S#]." + (lesson.Example ? "" : " Do not calculate and give no example.") + "\n");
        if (lesson.Example)
            text.Append("EXAMPLE: one short worked example. Show the reasoning and result step by step in a situation from daily life with real, named things (for example a truck, a ball, a door), showing what happens to them. Never write only 'an object' or 'two bodies', and never repeat the rule or the definition as the example. Use only numbers that the sources print; without a suitable number describe the situation in words. End it with its marker [S#].\n");
        if (lesson.Question) text.Append(QuestionLines(concept.Level, lesson.Asked, lesson.Misconception));
        if (lesson.Plan) text.Append("\nPLAN: the short titles, two to five words each, of the three to five ideas of this lesson in teaching order, separated by |. Each title is a different step that adds something new. The first title is the idea you explain now.");
        return text.ToString();
    }

    public static string NextQuestion(TutorConcept concept, string topic, IReadOnlyList<string> asked, TutorMisconception? wrong) =>
        $"Topic: {topic}. Idea being practised: {concept.Name}. " + (wrong is null ? "" : Target(wrong)) +
        "Do not explain anything. Write exactly these lines:\n" + QuestionLines(concept.Level, asked, wrong);

    /// <summary>The second and last try when a full step did not pass the checks: only what the book says, close to its own words.</summary>
    public static string PlainExplanation(TutorConcept concept, string topic, TutorMisconception? wrong) =>
        $"Topic: {topic}. Idea to teach: {concept.Name}. " + (wrong is null ? "" : Target(wrong)) + "Write exactly one line:\n" +
        "EXPLANATION: one or two short sentences that stay very close to the wording of the sources, each with its marker [S#].";

    public static string AnotherExample(TutorConcept concept, string topic, IReadOnlyList<string> shown) =>
        $"Topic: {topic}. Idea being learned: {concept.Name}. " +
        (shown.Count == 0 ? "" : $"The student already saw these examples; do not use them, their objects or their numbers: {string.Join(" / ", shown.TakeLast(3).Select(e => $"\"{Quoted(Clean(e), 160)}\""))}. ") +
        "Write exactly one line:\nEXAMPLE: one short situation from daily life with real, named things that shows this idea, what happens in it, and in one sentence why. Never repeat the rule alone as the example. " +
        "Use only numbers that the sources print; without a suitable number describe the situation in words. End it with its marker [S#].";

    public static string Reply(TutorConcept concept, string topic, string question) =>
        $"Topic: {topic}. The student is learning: {concept.Name}. The student asks: \"{Quoted(question, 500)}\". " +
        $"If the sources do not answer this, reply {PromptBuilder.NoAnswerToken}. Otherwise write exactly one line:\n" +
        "ANSWER: two or three short sentences that answer it, each with its marker [S#].";

    /// <summary>The exact wrong idea, tied to its question, its verified answer and what should be understood instead.</summary>
    private static string Target(TutorMisconception wrong) =>
        $"A wrong answer was given to this question: \"{Quoted(wrong.Question, 220)}\". The verified answer is: \"{Quoted(wrong.Expected, 220)}\". " +
        ((wrong.Statement ?? wrong.Gap) is { } claim ? $"The exact wrong idea to correct: \"{Quoted(claim, 200)}\". " : "") +
        (wrong.Understanding.Length > 0 && wrong.Understanding != wrong.Expected ? $"What the student should understand instead: \"{Quoted(wrong.Understanding, 220)}\". " : "");

    private static string QuestionLines(int level, IReadOnlyList<string> asked, TutorMisconception? wrong)
    {
        var difficulty = level switch { 1 => "about the idea itself", 2 => "that applies the idea to a new situation", _ => "that needs a reason or a comparison, not only recall" };
        var earlier = string.Join(" / ", asked.TakeLast(2).Select(q => Quoted(q, 150)));
        // The same idea is checked again before anything else is asked.
        if (wrong is not null) difficulty = "that a student with exactly this wrong idea would answer wrongly, about the same point and nothing else, in a new everyday situation";
        return $"QUESTION: one question {difficulty}, answerable in one sentence from the sources, without a calculation and without giving its answer away. It must not ask what an example already shows: use another situation and other numbers.\n" +
            "ANSWER: the correct answer as one full sentence of at least five words with its marker [S#].\n" +
            "HINT: one short guiding question that does not contain the answer." + (earlier.Length > 0 ? $"\nDo not repeat these questions: {earlier}" : "");
    }

    private static string Quoted(string text, int max)
    {
        var clean = string.Join(' ', text.Replace('"', '\'').Replace('<', '(').Replace('>', ')').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return clean.Length > max ? clean[..max] : clean;
    }

    /// <summary>
    /// Reads the verified text. An explanation needs a citation and the lesson's language. The expected answer needs a citation that is still
    /// there after the verification, because the verifier removes the marker of a sentence its source does not support.
    /// </summary>
    /// <param name="sourced">False for a session without a textbook, whose texts have no markers.</param>
    public static TutorPiece? Read(string text, bool arabic, bool sourced = true)
    {
        var labels = Label().Matches(text).ToList();
        var parts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < labels.Count; i++)
        {
            var from = labels[i].Index + labels[i].Length;
            parts.TryAdd(labels[i].Groups["key"].Value, text[from..(i + 1 < labels.Count ? labels[i + 1].Index : text.Length)].Trim(' ', '\r', '\n', '*'));
        }
        string? Part(string key, int max) => parts.GetValueOrDefault(key) is { Length: >= 3 } value && value.Length <= max &&
            ArabicText.ArabicRatio(Marker().Replace(value, "")) >= 0.4 == arabic && !(arabic && EducationalContentCheck.EnglishWord(value) is not null) ? value : null;
        var explanation = Part("EXPLANATION", 1200) is { } e && (!sourced || Marker().IsMatch(e)) ? e : null;
        var example = Part("EXAMPLE", 700);
        if (example?.IndexOfAny(['?', '؟']) >= 0) example = null;
        var question = Part("QUESTION", 400) is { } q ? Clean(q) : null;
        var expected = Part("ANSWER", 900) is { } a && (!sourced || Marker().IsMatch(a)) ? a : null;
        if (question is null || question.Count(c => c is '?' or '؟') != 1 || expected is null ||
            Compact(question).Contains(Compact(Clean(expected)), StringComparison.Ordinal)) question = null;
        var hint = Part("HINT", 300) is { } h && expected is not null && !Compact(h).Contains(Compact(Clean(expected)), StringComparison.Ordinal) ? Clean(h) : null;
        // The choices must be two different answers, neither of them the right one.
        var wrong = question is null || Part("WRONG", 600) is not { } w ? [] : Titles(w, 240).Where(x => Compact(x) != Compact(Clean(expected!))).ToList();
        return explanation is null && example is null && question is null && expected is null ? null : new(explanation, example, question, expected, question is null ? null : hint)
        {
            Wrong = wrong.Count == 2 ? wrong : [], Why = question is null ? null : Part("WHY", 400) is { } why ? Clean(why) : null,
            Plan = Part("PLAN", 500) is { } plan && !EducationalContentCheck.HasForeignScript(plan) ? Titles(plan, 90) : []
        };
    }

    private static List<string> Titles(string line, int max) => Clean(line).Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Select(x => x.TrimStart('1', '2', '3', '4', '5', '.', ')', '-', ' ')).Where(x => x.Length >= 2 && x.Length <= max && x.Any(char.IsLetter)).DistinctBy(Compact).Take(5).ToList();

    // ---- Repetition. Two texts are compared by their numbers and by their words. ----

    [GeneratedRegex(@"\d+(?:[.,]\d+)?\s*[^\s\d.,،؛;:()؟?]+")] private static partial Regex Measured();
    private static HashSet<string> Numbers(string text) =>
        Measured().Matches(ArabicText.Normalize(Clean(text)).Replace('٫', '.').Replace("/s2", "/ss").Replace("/ث2", "/ثث")).Select(m => string.Concat(m.Value.Where(c => !char.IsWhiteSpace(c)))).ToHashSet();

    /// <summary>Whether one of the earlier texts uses the same set of quantities ("4 kg, 12 N, 3 m/s²"), whatever the wording is.</summary>
    public static bool SameNumbers(string text, IEnumerable<string> earlier)
    {
        var own = Numbers(text);
        return own.Count >= 2 && earlier.Select(Numbers).Any(other => other.Count >= 2 && own.Intersect(other).Count() >= Math.Min(3, Math.Min(own.Count, other.Count)));
    }

    /// <summary>The share of common words, 0 to 1.</summary>
    public static double Likeness(string first, string second)
    {
        var (a, b) = (ArabicText.Tokenize(Clean(first)).ToHashSet(), ArabicText.Tokenize(Clean(second)).ToHashSet());
        return a.Count + b.Count == 0 ? 0 : 2.0 * a.Intersect(b).Count() / (a.Count + b.Count);
    }

    public static bool RepeatsExample(string example, IReadOnlyList<string> shown) => SameNumbers(example, shown) || shown.Any(s => Likeness(example, s) >= 0.6);
    public static bool RepeatsExplanation(string explanation, IEnumerable<string> earlier) => earlier.Any(e => Likeness(explanation, e) >= 0.75);

    /// <summary>
    /// The same question again. Questions about force and about mass use almost the same words, so two questions with different ideas are never "the same".
    /// </summary>
    public static bool RepeatsQuestion(string question, IEnumerable<string> asked) => asked.Any(q => Compact(q) == Compact(question) ||
        Likeness(q, question) >= 0.85 && (TutorIdea.Detect(q, null) is not { } idea || idea.Same(TutorIdea.Detect(question, null))));

    /// <summary>
    /// Whether a question checks exactly the recorded wrong idea: true or false when ORBIT knows its point or its two quantities, null when it
    /// cannot tell. Shared words are never enough: "do the forces act on one body or two?" has the words of "which force is larger?".
    /// </summary>
    public static bool? Targets(string question, string expected, TutorConcept concept, TutorMisconception wrong)
    {
        if (TutorPoint.For(concept, wrong) is { } point)
            return TutorPoint.OfQuestion(concept.Subject, question, expected) is [var only] && only.Id == point.Id;
        return wrong.Idea is { } idea ? idea.Same(TutorIdea.Detect(question, expected)) : null;
    }

    // Words of the rules themselves. An example made only of these ("when two bodies collide, each exerts an equal force") shows nothing concrete.
    [GeneratedRegex(@"^(?:(?:و|ف|ب|ل|ك)*(?:ال|لل)?(?:جسم|اجسام|قو[هتي]|كتل|تسارع|يتسارع|سرع|مقدار|اتجاه|متساو|مساو|معاكس|متعاكس|فعل|رد$|محصل|موثر|توثر|يوثر|اثر|تاثير|تصادم|يصطدم|تصطدم|اصطد|يتصادم|اكبر|اكثر|اقل|اصغر|زاد|يزداد|تزداد|زياد|يقل|تقل|نقص|ثابت|يبقي|تبقي|تساوي|يساوي|علاق|قانون|نيوتن|مسافه|زمن|شغل|قدره|وزن|وحده|حرك|يتحرك|تتحرك|متحرك|ساكن|مختلف|نفس|احد|اخر|اخري|عندما|بحيث|لكن|لان|كلما|لذلك|فان|مثال|مثلا|بقوه|منهما|كل$|كلا|من$|علي$|الي$|التي$|الذي$|هذا$|هذه$|حيث$|بعد$|قبل$|بين$|عند$|اذا$|كان|يكون|تكون|كما$|حتي$|دون$|كلتا|بينهما|احداهما|عليه|فيه)" +
        @"|(?:object|bod(?:y|ies)|force|mass|accelerat|speed|velocit|magnitude|size|equal|opposite|direction|action|reaction|net$|exert|act|collid|collision|larger|greater|smaller|more|less|increas|decreas|constant|same|stay|move|moving|motion|rest$|work|power|weight|distance|time|unit|law|newton|another|other|each|both|two|one|first|second|when|while|but|because|so$|then|if$|example|has|have|not|than|their|there|they|them|will|always|(?:the|and|for|its|are|was|were|with|this|that|from|into|which|what|you|can|only|very|also|just|does|did)$))")]
    private static partial Regex GeneralWord();

    /// <summary>A real situation: it names things of its own and is not the explanation or the answer in other words.</summary>
    public static bool IsConcrete(string example, IEnumerable<string> rules)
    {
        if (rules.Any(rule => Likeness(example, rule) >= 0.6)) return false;
        var named = ArabicText.Normalize(Clean(example)).Split([' ', '\n', '\t', '.', ',', '،', '؛', ':', '(', ')', '؟', '?', '"'], StringSplitOptions.RemoveEmptyEntries)
            .Where(word => word.Length > 2 && word.All(char.IsLetter) && !GeneralWord().IsMatch(word)).Distinct().Count();
        return named >= 2 || (named == 1 && Numbers(example).Count > 0);
    }

    public static string Clean(string text) => Marker().Replace(text, "").Trim();
    public static string Compact(string text) => new(ArabicText.Normalize(text).Where(char.IsLetterOrDigit).ToArray());

    // Words of increase and decrease, for one safety rule: an answer that says the opposite of the verified one is never marked correct.
    [GeneratedRegex(@"(?<!\p{L})(?:increas\w*|more|larger|greater|faster|ي?زداد|تزداد|يزيد|تزيد|زاد|زادت|اكبر|اسرع|طردي\w*)(?!\p{L})")] private static partial Regex Up();
    [GeneratedRegex(@"(?<!\p{L})(?:decreas\w*|less|smaller|lower|slower|يقل|تقل|قل|قلت|ينقص|تنقص|اقل|اصغر|ابطا|عكسي\w*)(?!\p{L})")] private static partial Regex Down();
    public static bool Opposite(string given, string expected)
    {
        static int Direction(string text)
        {
            var normal = ArabicText.Normalize(text);
            return (Up().IsMatch(normal), Down().IsMatch(normal)) switch { (true, false) => 1, (false, true) => -1, _ => 0 };
        }
        return Direction(given) * Direction(expected) < 0;
    }
}
