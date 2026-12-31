namespace Orbit.Ai.Lessons;

/// <summary>
/// A lesson as a model returns it: typed parts instead of labelled lines. These are transfer objects between a provider and ORBIT. They hold what a
/// model may decide (words, which source it used, which objective a part serves) and nothing it may not: there is no field for a status, a check or an
/// approval, so an answer cannot claim to be verified. ORBIT gives every part its id and its check afterwards.
///
/// Nothing here is about one subject or language. Formulas, diagrams, an activity and misconceptions are lists that may be empty.
/// </summary>
public sealed record GeneratedLesson
{
    /// <summary>False when the model says that the sources are about something else. It can only stop a lesson, never approve one.</summary>
    public bool SourcesCoverTopic { get; init; } = true;
    public IReadOnlyList<GeneratedObjective> Objectives { get; init; } = [];
    public IReadOnlyList<GeneratedStatement> PriorKnowledge { get; init; } = [];
    public IReadOnlyList<GeneratedStatement> Explanations { get; init; } = [];
    public IReadOnlyList<GeneratedDefinition> Definitions { get; init; } = [];
    public IReadOnlyList<GeneratedStatement> Rules { get; init; } = [];
    public IReadOnlyList<GeneratedFormula> Formulas { get; init; } = [];
    public IReadOnlyList<GeneratedExample> Examples { get; init; } = [];
    public IReadOnlyList<GeneratedMisconception> Misconceptions { get; init; } = [];
    public IReadOnlyList<GeneratedStatement> Applications { get; init; } = [];
    public IReadOnlyList<GeneratedDiagram> Diagrams { get; init; } = [];
    public IReadOnlyList<GeneratedActivity> Activities { get; init; } = [];
    public IReadOnlyList<GeneratedPhase> Phases { get; init; } = [];
    public IReadOnlyList<GeneratedSupport> Support { get; init; } = [];
    public IReadOnlyList<GeneratedStatement> Summary { get; init; } = [];
    public IReadOnlyList<GeneratedQuestion> Questions { get; init; } = [];

    /// <summary>Every part, in the order a lesson is read.</summary>
    public IEnumerable<GeneratedItem> Items() =>
        [.. Objectives, .. PriorKnowledge, .. Explanations, .. Definitions, .. Rules, .. Formulas, .. Misconceptions, .. Diagrams, .. Examples, .. Applications, .. Phases, .. Support, .. Activities, .. Summary, .. Questions];

    /// <summary>The lesson with every part replaced by <paramref name="change"/>; null leaves the part out. Parts that come back unchanged are the same objects.</summary>
    public GeneratedLesson Select(Func<GeneratedItem, GeneratedItem?> change)
    {
        List<T> Each<T>(IReadOnlyList<T> items) where T : GeneratedItem => items.Select(x => (T?)change(x)).OfType<T>().ToList();
        return this with
        {
            Objectives = Each(Objectives), PriorKnowledge = Each(PriorKnowledge), Explanations = Each(Explanations), Definitions = Each(Definitions), Rules = Each(Rules), Formulas = Each(Formulas),
            Examples = Each(Examples), Misconceptions = Each(Misconceptions), Applications = Each(Applications), Diagrams = Each(Diagrams), Activities = Each(Activities), Phases = Each(Phases),
            Support = Each(Support), Summary = Each(Summary), Questions = Each(Questions)
        };
    }
}

/// <summary>Where a statement comes from: the number n of the source [Sn], and the sentence copied from it. Source 0 means that no source says it.</summary>
public sealed record SourceQuote(int Source, string Quote);

/// <summary>A sentence of a worked example with the source that states it. Source 0: it is worked out, not printed.</summary>
public sealed record CitedText(string Text, int Source);

/// <summary>Gives back the text that replaces one line of a part. The label is the line's name ("Idea", "Step"), the source the number it cites (0 for none).</summary>
public delegate string LineVisitor(string label, string text, int source);

/// <summary>One part of a generated lesson. It is checked and, when it fails, corrected on its own.</summary>
public abstract record GeneratedItem
{
    /// <summary>Given by ORBIT, never by the model. A corrected part keeps it.</summary>
    public string Id { get; init; } = "";

    /// <summary>
    /// The same part with every line passed through <paramref name="visit"/>, always in the same order. Writing the lines for a check, and putting the
    /// checked lines back, are both this one walk, so they can never disagree about which line belongs where.
    /// </summary>
    public abstract GeneratedItem Map(LineVisitor visit);

    /// <summary>The part without one of its lines, or null when it means nothing without it.</summary>
    public virtual GeneratedItem? Without(string label, string text) => null;

    /// <summary>The source and sentence the model names as its evidence. A claim of the model, until ORBIT has found the sentence.</summary>
    public virtual SourceQuote? Evidence => null;
    public virtual GeneratedItem WithEvidence(SourceQuote evidence) => this;

    /// <summary>
    /// Whether <paramref name="corrected"/> misses what this part had, so that it is no correction: its steps, its calculation, its materials, variables or
    /// table. Leaving out one wrong step or one column that nobody needs is still allowed.
    /// </summary>
    public virtual bool IsLostIn(GeneratedItem corrected) => false;

    /// <summary>A list that had something and is now empty, or a procedure with less than half of its different steps.</summary>
    private protected static bool Emptied<T>(IReadOnlyList<T> before, IReadOnlyList<T> after) => before.Count > 0 && after.Count == 0;
    private protected static bool Shortened(IEnumerable<string> before, IEnumerable<string> after)
    {
        static int Different(IEnumerable<string> steps) => steps.Select(GeneratedLessonReader.Letters).Where(x => x.Length > 0).Distinct().Count();
        var (had, has) = (Different(before), Different(after));
        return has < had && (has < 2 || has * 2 < had);
    }

    public IReadOnlyList<(string Label, string Text, int Source)> Lines()
    {
        var lines = new List<(string, string, int)>();
        Map((label, text, source) => { lines.Add((label, text, source)); return text; });
        return lines;
    }
}

/// <param name="Key">The name other parts of the same answer use for this objective ("O1").</param>
public sealed record GeneratedObjective(string Key, string Text) : GeneratedItem
{
    public override GeneratedItem Map(LineVisitor visit) => this with { Text = visit("Objective", Text, 0) };
}

/// <summary>One statement about the subject. Which list it stands in says what it is (an explanation, a rule, an application ...).</summary>
public sealed record GeneratedStatement(string Text, IReadOnlyList<string> Objectives, SourceQuote Source) : GeneratedItem
{
    /// <summary>The label of its line; set by ORBIT from the list it stands in.</summary>
    public string Kind { get; init; } = "Idea";
    public override SourceQuote Evidence => Source;
    public override GeneratedItem WithEvidence(SourceQuote evidence) => this with { Source = evidence };
    public override GeneratedItem Map(LineVisitor visit) => this with { Text = visit(Kind, Text, Source.Source) };
}

public sealed record GeneratedDefinition(string Term, string Meaning, SourceQuote Source) : GeneratedItem
{
    /// <summary>
    /// Only what belongs to this term. A source often defines two terms in one sentence ("A is ..., and B is ..."), and a model copies all of it for both.
    /// </summary>
    /// <param name="terms">All terms the lesson defines.</param>
    public GeneratedDefinition Own(IEnumerable<string> terms)
    {
        var names = string.Join('|', terms.Where(x => x.Length > 1).OrderByDescending(x => x.Length).Select(System.Text.RegularExpressions.Regex.Escape));
        var others = System.Text.RegularExpressions.Regex.Matches(Meaning, $@"[،,؛;]\s+(?:و|and\s+)?(?:(?:the|an?)\s+)?(?<name>{names})\s+(?:هو|هي|is|are)\s+", System.Text.RegularExpressions.RegexOptions.IgnoreCase).ToList();
        if (names.Length == 0 || others.Count == 0) return this;
        var own = others.FindIndex(x => x.Groups["name"].Value.Equals(Term, StringComparison.OrdinalIgnoreCase));
        var from = own < 0 ? 0 : others[own].Index + others[own].Length;
        var to = own + 1 < others.Count ? others[own + 1].Index : Meaning.Length;
        return this with { Meaning = Meaning[from..to].Trim() };
    }

    public override SourceQuote Evidence => Source;
    public override GeneratedItem WithEvidence(SourceQuote evidence) => this with { Source = evidence };
    public override GeneratedItem Map(LineVisitor visit)
    {
        var line = visit("Term", $"{Term}: {Meaning}", Source.Source);
        return this with { Meaning = line.StartsWith(Term + ": ", StringComparison.Ordinal) ? line[(Term.Length + 2)..] : line };
    }
}

public sealed record GeneratedSymbol(string Symbol, string Quantity, string Unit);

public sealed record GeneratedFormula(string Expression, IReadOnlyList<GeneratedSymbol> Symbols, SourceQuote Source) : GeneratedItem
{
    public override SourceQuote Evidence => Source;
    public override GeneratedItem WithEvidence(SourceQuote evidence) => this with { Source = evidence };
    public override GeneratedItem Map(LineVisitor visit)
    {
        var changed = this with { Expression = visit("Formula", Expression, Source.Source) };
        if (Symbols.Count > 0) visit("Symbols", string.Join("; ", Symbols.Select(x => $"{x.Symbol} {x.Quantity}" + (x.Unit.Length > 0 ? $" ({x.Unit})" : ""))), 0);
        return changed;
    }
}

public sealed record GeneratedExample(CitedText Given, string Question, IReadOnlyList<CitedText> Steps, CitedText Answer, IReadOnlyList<string> Objectives, SourceQuote Source) : GeneratedItem
{
    public override SourceQuote Evidence => Source;
    public override GeneratedItem WithEvidence(SourceQuote evidence) => this with { Source = evidence };
    public override GeneratedItem Map(LineVisitor visit)
    {
        CitedText Line(string label, CitedText x) => x with { Text = visit(label, x.Text, x.Source) };
        var given = Line("Given", Given);
        var question = visit("Find", Question, 0);
        var steps = Steps.Select(x => Line("Step", x)).ToList();
        return this with { Given = given, Question = question, Steps = steps, Answer = Line("Answer", Answer) };
    }
    public override bool IsLostIn(GeneratedItem corrected) => corrected is not GeneratedExample x || Shortened(Steps.Select(y => y.Text), x.Steps.Select(y => y.Text)) ||
        Steps.Any(y => Validation.WorkedAnswer.IsCalculation(y.Text)) && !x.Steps.Any(y => Validation.WorkedAnswer.IsCalculation(y.Text));
}

public sealed record GeneratedMisconception(string Wrong, string Right, SourceQuote Source) : GeneratedItem
{
    public override SourceQuote Evidence => Source;
    public override GeneratedItem WithEvidence(SourceQuote evidence) => this with { Source = evidence };
    public override GeneratedItem Map(LineVisitor visit)
    {
        var wrong = visit("Mistake", Wrong, 0);
        return this with { Wrong = wrong, Right = visit("Correction", Right, Source.Source) };
    }
}

/// <summary>A picture the teacher can draw, in words.</summary>
public sealed record GeneratedDiagram(string Description) : GeneratedItem
{
    public override GeneratedItem Map(LineVisitor visit) => this with { Description = visit("Illustrations", Description, 0) };
}

public sealed record GeneratedColumn(string Name, string Unit);

/// <summary>
/// The practical activity. The four variable and column lists are empty when nothing is measured. There is no field for results on purpose: the
/// activity was not done yet, so a model has nowhere to write invented measurements.
/// </summary>
public sealed record GeneratedActivity(string Question, string Prediction, IReadOnlyList<string> Materials, IReadOnlyList<string> Steps, bool Measures,
    IReadOnlyList<string> Independent, IReadOnlyList<string> Dependent, IReadOnlyList<string> Controlled, IReadOnlyList<GeneratedColumn> ResultsColumns,
    IReadOnlyList<string> Analysis, string Conclusion, string Outcome, SourceQuote Source) : GeneratedItem
{
    public override SourceQuote Evidence => Source;
    public override GeneratedItem WithEvidence(SourceQuote evidence) => this with { Source = evidence };
    public override GeneratedItem Map(LineVisitor visit)
    {
        string Optional(string label, string text, int source = 0) => text.Length == 0 ? "" : visit(label, text, source);
        void Listed(string label, IEnumerable<string> items) => Optional(label, string.Join("; ", items));
        var question = visit("Question", Question, 0);
        var prediction = Optional("Prediction", Prediction);
        Listed("Materials", Materials);
        var steps = Steps.Select(x => visit("Step", x, 0)).ToList();
        Listed("Independent", Independent);
        Listed("Dependent", Dependent);
        Listed("Controlled", Controlled);
        Listed("Table", ResultsColumns.Select(x => x.Unit.Length > 0 ? $"{x.Name} ({x.Unit})" : x.Name));
        var analysis = Analysis.Select(x => visit("Analysis", x, 0)).ToList();
        var conclusion = Optional("Conclusion", Conclusion, Source.Source);
        return this with { Question = question, Prediction = prediction, Steps = steps, Analysis = analysis, Conclusion = conclusion, Outcome = Optional("Outcome", Outcome) };
    }

    public override bool IsLostIn(GeneratedItem corrected) => corrected is not GeneratedActivity x || Shortened(Steps, x.Steps) || Emptied(Materials, x.Materials) ||
        Emptied(Independent, x.Independent) || Emptied(Dependent, x.Dependent) || Emptied(Controlled, x.Controlled) || Emptied(ResultsColumns, x.ResultsColumns) || Emptied(Analysis, x.Analysis);

    /// <summary>The students can still do the work and answer the analysis when ORBIT could not confirm the conclusion.</summary>
    public override GeneratedItem? Without(string label, string text) => label switch
    {
        "Conclusion" => this with { Conclusion = "", Source = new(0, "") },
        "Prediction" => this with { Prediction = "" },
        "Outcome" => this with { Outcome = "" },
        "Analysis" => this with { Analysis = Analysis.Where(x => x != text).ToList() },
        _ => null
    };
}

/// <param name="Phase">The letter of the phase in the plan ("A"). The model never decides its name, order or minutes.</param>
public sealed record GeneratedPhase(string Phase, string Teacher, string Students) : GeneratedItem
{
    public override GeneratedItem Map(LineVisitor visit)
    {
        var teacher = visit("Teacher" + Phase, Teacher, 0);
        return this with { Teacher = teacher, Students = visit("Students" + Phase, Students, 0) };
    }
}

/// <summary>What a lesson needs around its content. Kind is one of the names below.</summary>
public sealed record GeneratedSupport(string Kind, string Text) : GeneratedItem
{
    public const string Resources = "Resources", ForSupport = "Support", Extension = "Extension", Check = "Check", Homework = "Homework";
    public static readonly string[] Kinds = [Resources, ForSupport, Extension, Check, Homework];
    public override GeneratedItem Map(LineVisitor visit) => this with { Text = visit(Kind, Text, 0) };
}

/// <summary>
/// A question that still has to be confirmed. Its answer is a proposal: an independent answer that never sees it decides whether it is used.
/// </summary>
/// <param name="Kind">MC or SHORT.</param>
/// <param name="Objective">The key of the objective it checks.</param>
/// <param name="Answer">The answer in words; for MC exactly one of the options.</param>
public sealed record GeneratedQuestion(string Kind, string Objective, string Prompt, IReadOnlyList<string> Options, string Answer, string Hint, SourceQuote Source) : GeneratedItem
{
    public const string Choice = "MC", Short = "SHORT";
    public override SourceQuote Evidence => Source;
    public override GeneratedItem WithEvidence(SourceQuote evidence) => this with { Source = evidence };
    // Its key is not one of the lesson's statements and is checked by its own rules, so it has no line here.
    public override GeneratedItem Map(LineVisitor visit) => this;
}
