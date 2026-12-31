using System.Text;
using System.Text.RegularExpressions;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model;

namespace Orbit.Web.Ai.StudentLearning;

/// <summary>
/// A student's personal lesson, stored in the learning session's state. <see cref="Deck"/> is the shared, renderer-independent
/// lesson model (the same one teacher slides use); every scene carries a stable <c>Id</c> and <c>Meta</c> for the later narration,
/// animation and quiz stages. <see cref="Kind"/> says whether this is a complete structured lesson or the fallback: one verified
/// explanation shown as a single scene when the structured lesson could not be produced.
/// </summary>
public sealed class PersonalLesson
{
    public const string Structured = "Structured", Fallback = "Fallback";
    public int FormatVersion { get; set; } = 1;
    public string Kind { get; set; } = Structured;
    public string Language { get; set; } = "ar";
    public string Length { get; set; } = "standard";
    public LessonDeckSpec Deck { get; set; } = new(new DeckMeta("", "", "", "ar", 0, "Official"), []);
    public List<LearningCitation> Citations { get; set; } = [];
    public DateTimeOffset GeneratedAt { get; set; }

    public bool IsStructured => Kind == Structured;
    public IReadOnlyList<SlideSpec> Scenes => Deck.Slides;
}

/// <summary>A saved lesson's kind, language and the scene the student will resume at (1-based) out of all its scenes.</summary>
public sealed record LessonProgress(string Kind, string Language, int Scene, int Scenes, bool General = false);

/// <summary>Interactive learning in one session: the idea the student is at, out of the planned ideas (0 before the first step).</summary>
public sealed record TutorOverview(int Idea, int Ideas, bool Completed);

/// <summary>Short help attached to one scene: a simpler explanation of it, with its own citations.</summary>
public sealed record SceneHelp(string Text, List<LearningCitation> Citations, DateTimeOffset At);

/// <summary>
/// Builds the personal lesson. The model writes one keyed line per part (the request below); this class reads those lines and maps
/// them to scenes deterministically. Nothing is added that the model did not write, and a diagram scene is made only when the text
/// really is a sequence (STEPS) or a table (TABLE / ROW). The engine has already checked citations and source grounding.
/// </summary>
public static partial class PersonalLessonBuilder
{
    public static readonly string[] Lengths = ["short", "standard"];
    public const int MaxPart = 700;

    /// <summary>A quick review is short; every other lesson has the full length. Students do not choose a length.</summary>
    public static string LengthFor(string mode) => mode == "QuickReview" ? "short" : "standard";

    [GeneratedRegex(@"^\s*(?:[-*•]\s*|\d+[.)]\s*)?(?<key>HOOK|OBJECTIVE|CONCEPT|STEPS|TABLE|ROW|EXAMPLE_GIVEN|EXAMPLE_FIND|EXAMPLE_STEP|EXAMPLE_ANSWER|ACTIVITY|SUMMARY)\s*[:：]\s*(?<value>.+)$",
        RegexOptions.IgnoreCase)]
    private static partial Regex KeyedLine();
    [GeneratedRegex(@"\[S(\d+)\]")] private static partial Regex Marker();
    [GeneratedRegex(@"\s*\[S\d+\]")] private static partial Regex Markers();

    /// <summary>
    /// The request for a structured personal lesson. Field names stay in English (they are read by the server, never shown); the text
    /// is written in the lesson's language because the engine is told the response language. The mode keeps the existing depth choice.
    /// </summary>
    /// <param name="general">For a lesson without a textbook: nothing in the request speaks of sources or markers.</param>
    public static string Request(string topic, string mode, string length, bool general = false, string? prior = null)
    {
        var concepts = length == "short" ? "2" : "3 or 4";
        var depth = mode switch
        {
            "FromScratch" => "Start from the very basics and assume no prior knowledge.",
            "QuickReview" => "Keep it brief, as a review for a student who has met the topic before.",
            "Examples" => general ? "Teach mainly through the worked example and everyday applications." : "Teach mainly through the worked example and applications found in the sources.",
            _ => "Explain clearly for a school student."
        };
        if (prior is not null) depth += " " + (PriorKnowledge.Request(prior) + PriorKnowledge.Depth).Trim();
        if (general) return "Write a personal lesson for a student about this topic: " + topic + ". " + depth + "\n" +
            "Write ONLY lines in this exact format, each line starting with its field name and a colon. Write the text after the colon in the response language.\n" +
            "HOOK: one sentence or question that opens the lesson\n" +
            "OBJECTIVE: one thing the student will learn (write 2 or 3 OBJECTIVE lines)\n" +
            "CONCEPT: a short title | two to four sentences explaining one idea (write " + concepts + " CONCEPT lines)\n" +
            "STEPS: first step > second step > third step   (only if the topic is a process or a sequence; otherwise leave it out)\n" +
            "TABLE: column title | column title   then   ROW: value | value   (only for a table of the topic's quantities, symbols and units; otherwise leave it out)\n" +
            "EXAMPLE_GIVEN: the given values of one simple, realistic problem, then EXAMPLE_FIND: what is asked, EXAMPLE_STEP: each solution step (2 to 4 lines), EXAMPLE_ANSWER: the answer   (only if the topic has a standard relation to calculate with). Write every value with its unit symbol, never with the unit in words, and calculate in one step that ends with the result, for example: v = d / t = 100 m / 20 s = 5 m/s. EXAMPLE_ANSWER names the same quantity as EXAMPLE_FIND, with the same result and unit symbol\n" +
            "SUMMARY: one key point to remember (write 2 to 4 SUMMARY lines)\n" +
            "Do not use markdown.";
        return "Write a personal lesson for a student about this topic: " + topic + ". " + depth + "\n" +
            "Write ONLY lines in this exact format, each line starting with its field name and a colon. Write the text after the colon in the response language. End every line that states a fact with its source marker such as [S1].\n" +
            "HOOK: one sentence or question that opens the lesson\n" +
            "OBJECTIVE: one thing the student will learn (write 2 or 3 OBJECTIVE lines)\n" +
            "CONCEPT: a short title | two to four sentences explaining one idea (write " + concepts + " CONCEPT lines)\n" +
            "STEPS: first step > second step > third step   (only if the sources describe a process or sequence; otherwise leave it out)\n" +
            "TABLE: column title | column title   then   ROW: value | value   (only for a table of quantities, symbols or units that is in the sources; otherwise leave it out)\n" +
            "EXAMPLE_GIVEN: the given values of one solved example from the sources, then EXAMPLE_FIND: what is asked, EXAMPLE_STEP: each solution step (2 to 4 lines), EXAMPLE_ANSWER: the answer   (only if the sources contain a solved example; never invent one)\n" +
            "ACTIVITY: a short title | a short learning activity from the sources, steps separated by ;   (only if the sources suggest one)\n" +
            "SUMMARY: one key point to remember (write 2 to 4 SUMMARY lines)\n" +
            "Use only facts, numbers, formulas and units from the sources. Do not use markdown.";
    }

    private sealed record Parts(string? Hook, List<string> Objectives, List<(string Title, string Text)> Concepts, List<string>? Steps, string? StepsSource,
        List<string>? TableHead, List<List<string>> Rows, string? Given, string? Find, List<string> ExampleSteps, string? Answer,
        (string Title, List<string> Steps)? Activity, List<string> Summary);

    private static Parts? Read(string text)
    {
        string? hook = null, given = null, find = null, answer = null;
        List<string> objectives = [], summary = [], exampleSteps = [];
        List<(string, string)> concepts = [];
        List<string>? steps = null, tableHead = null;
        string? stepsSource = null;
        List<List<string>> rows = [];
        (string, List<string>)? activity = null;
        foreach (var raw in text.Split('\n'))
        {
            var match = KeyedLine().Match(raw.Trim());
            if (!match.Success) continue;
            var value = match.Groups["value"].Value.Trim();
            if (value.Length < 2) continue;
            if (value.Length > MaxPart) value = value[..MaxPart];
            switch (match.Groups["key"].Value.ToUpperInvariant())
            {
                case "HOOK": hook ??= value; break;
                case "OBJECTIVE": if (objectives.Count < 4) objectives.Add(value); break;
                case "CONCEPT":
                    var bar = value.IndexOf('|');
                    var (title, body) = bar is > 1 and < 90 ? (value[..bar].Trim(), value[(bar + 1)..].Trim()) : ("", value);
                    if (body.Length >= 10 && concepts.Count < 5) concepts.Add((Markers().Replace(title, "").Trim(), body));
                    break;
                case "STEPS":
                    var nodes = Markers().Replace(value, "").Split(['>', '→', '←'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                        .Where(x => x.Length >= 2).Take(6).ToList();
                    if (nodes.Count >= 3 && steps is null) { steps = nodes; stepsSource = value; }
                    break;
                case "TABLE":
                    var head = Cells(value);
                    if (head.Count is >= 2 and <= 4) tableHead ??= head;
                    break;
                case "ROW":
                    var cells = Cells(value);
                    if (tableHead is not null && cells.Count == tableHead.Count && rows.Count < 8) rows.Add(cells);
                    break;
                case "EXAMPLE_GIVEN": given ??= value; break;
                case "EXAMPLE_FIND": find ??= value; break;
                case "EXAMPLE_STEP": if (exampleSteps.Count < 6) exampleSteps.Add(value); break;
                case "EXAMPLE_ANSWER": answer ??= value; break;
                case "ACTIVITY":
                    var cut = value.IndexOf('|');
                    if (cut is > 1 and < 90)
                    {
                        var parts = value[(cut + 1)..].Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(x => x.Length >= 3).Take(6).ToList();
                        if (parts.Count > 0) activity ??= (Markers().Replace(value[..cut], "").Trim(), parts);
                    }
                    break;
                case "SUMMARY": if (summary.Count < 5) summary.Add(value); break;
            }
        }
        // A complete lesson needs at least what students learn, one explained idea and what to remember; anything less is the fallback.
        if (objectives.Count == 0 || concepts.Count == 0 || summary.Count == 0) return null;
        return new Parts(hook, objectives, concepts, steps, stepsSource, rows.Count > 0 ? tableHead : null, rows, given, find, exampleSteps, answer, activity, summary);
    }

    public static string WithoutMarkers(string text) => Markers().Replace(text, "").Trim();

    private static List<string> Cells(string value) =>
        Markers().Replace(value, "").Split('|', StringSplitOptions.TrimEntries).Where(x => x.Length > 0).ToList();

    /// <summary>The structured lesson, or null when the model's text does not contain a complete lesson (the caller then uses the fallback).</summary>
    public static PersonalLesson? Build(string text, string topic, string subject, string grade, string language, string length,
        IReadOnlyList<LearningCitation> citations, DateTimeOffset now)
    {
        var parts = Read(text);
        if (parts is null) return null;
        var ar = language == "ar";
        string H(string arText, string enText) => ar ? arText : enText;
        var scenes = new List<SlideSpec>();
        void Add(string id, string purpose, SlideSpec scene, params string?[] texts) =>
            scenes.Add(scene with { Id = id, Meta = Meta(purpose, texts), Citations = Cite(citations, texts) });

        Add("title", "hook", new SlideSpec(SlideLayout.Title, Notes(),
            Title: new TitleContent(topic, "", parts.Hook ?? "", "lightbulb")), parts.Hook);
        Add("objectives", "objectives", new SlideSpec(SlideLayout.ObjectivesGrid, Notes(),
            ObjectivesGrid: new ObjectivesGridContent(H("أهداف التعلم", "Learning objectives"), parts.Objectives.Select(o => new Objective("check", o)).ToList())),
            [.. parts.Objectives]);
        for (var i = 0; i < parts.Concepts.Count; i++)
        {
            var (title, body) = parts.Concepts[i];
            var heading = title.Length > 0 ? title : H($"الفكرة {i + 1}", $"Idea {i + 1}");
            Add($"concept-{i + 1}", "concept", new SlideSpec(SlideLayout.Section, Notes(), Section: new SectionContent(heading, [body])), body);
        }
        if (parts.Steps is { } steps)
            Add("diagram-steps", "diagram", new SlideSpec(SlideLayout.Flowchart, Notes(),
                Flowchart: new FlowchartContent(H("خطوات العملية", "How it happens"), steps.Select(x => new FlowchartNode(x)).ToList(), [])), parts.StepsSource);
        if (parts.TableHead is { } head)
            Add("diagram-table", "diagram", new SlideSpec(SlideLayout.ConceptTable, Notes(),
                ConceptTable: new ConceptTableContent(H("جدول المفاهيم", "Key quantities"), "",
                    [head, .. parts.Rows.Select(r => (IReadOnlyList<string>)r)])), [.. parts.Rows.SelectMany(r => r)]);
        if (parts.Given is { } given && parts.ExampleSteps.Count > 0 && parts.Answer is { } answer)
            Add("example", "example", new SlideSpec(SlideLayout.WorkedExample, Notes(),
                WorkedExample: new WorkedExampleContent(H("مثال محلول", "Worked example"), given, parts.Find ?? "",
                    parts.ExampleSteps.Select(s => new WorkedStep(s, LooksLikeFormula(s))).ToList(), answer)),
                [given, parts.Find, answer, .. parts.ExampleSteps]);
        if (parts.Activity is { } activity)
            Add("activity", "activity", new SlideSpec(SlideLayout.Activity, Notes(),
                Activity: new ActivityContent(activity.Title, "", activity.Steps)), [.. activity.Steps]);
        Add("summary", "summary", new SlideSpec(SlideLayout.Summary, Notes(),
            Summary: new SummaryContent(H("تذكّر", "Remember"), parts.Summary)), [.. parts.Summary]);

        return new PersonalLesson
        {
            Kind = PersonalLesson.Structured, Language = language, Length = length, Citations = citations.ToList(), GeneratedAt = now,
            Deck = new LessonDeckSpec(new DeckMeta(topic, subject, grade, language, Minutes(scenes), "Official"), scenes)
        };
    }

    /// <summary>The fallback: the existing single verified explanation, shown as one scene and clearly labelled as not a full lesson.</summary>
    public static PersonalLesson Fallback(string explanation, string topic, string subject, string grade, string language,
        IReadOnlyList<LearningCitation> citations, DateTimeOffset now)
    {
        var paragraphs = explanation.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        var scene = new SlideSpec(SlideLayout.Section, Notes(), Section: new SectionContent(topic, paragraphs)) with
        {
            Id = "explanation", Meta = Meta("explanation", [explanation]), Citations = Cite(citations, [explanation])
        };
        return new PersonalLesson
        {
            Kind = PersonalLesson.Fallback, Language = language, Citations = citations.ToList(), GeneratedAt = now,
            Deck = new LessonDeckSpec(new DeckMeta(topic, subject, grade, language, Minutes([scene]), "Official"), [scene])
        };
    }

    /// <summary>All visible text of one scene (for the tutor, the "simpler" request and the session's plain explanation).</summary>
    public static string PlainText(SlideSpec s) => s.Layout switch
    {
        SlideLayout.Title => s.Title!.HookQuestion,
        SlideLayout.ObjectivesGrid => string.Join("\n", s.ObjectivesGrid!.Objectives.Select(o => o.Text)),
        SlideLayout.Section => string.Join("\n", s.Section!.Paragraphs),
        SlideLayout.Flowchart => string.Join(" > ", s.Flowchart!.Nodes.Select(n => n.Label)),
        SlideLayout.ConceptTable => string.Join("\n", s.ConceptTable!.Rows.Select(r => string.Join(" | ", r))),
        SlideLayout.WorkedExample => string.Join("\n", new[] { s.WorkedExample!.Given, s.WorkedExample.Find }
            .Concat(s.WorkedExample.Steps.Select(x => x.Text)).Append(s.WorkedExample.Answer).Where(x => x.Length > 0)),
        SlideLayout.Activity => string.Join("\n", s.Activity!.Steps),
        SlideLayout.Summary => string.Join("\n", s.Summary!.Points),
        _ => ""
    };

    public static string Heading(SlideSpec s) => s.Layout switch
    {
        SlideLayout.Title => s.Title!.Heading,
        SlideLayout.ObjectivesGrid => s.ObjectivesGrid!.Heading,
        SlideLayout.Section => s.Section!.Heading,
        SlideLayout.Flowchart => s.Flowchart!.Heading,
        SlideLayout.ConceptTable => s.ConceptTable!.Heading,
        SlideLayout.WorkedExample => s.WorkedExample!.Heading,
        SlideLayout.Activity => s.Activity!.Heading,
        SlideLayout.Summary => s.Summary!.Heading,
        _ => ""
    };

    /// <summary>The whole lesson as plain text (stored as the session's explanation, which the practice step and the tutor read).</summary>
    public static string PlainText(PersonalLesson lesson)
    {
        var text = new StringBuilder();
        foreach (var scene in lesson.Scenes) text.AppendLine(Heading(scene)).AppendLine(PlainText(scene)).AppendLine();
        var all = text.ToString().Trim();
        return all.Length > 6000 ? all[..6000] : all;
    }

    private static SlideNotes Notes() => new(0, []);

    private static SceneMeta Meta(string purpose, IEnumerable<string?> texts)
    {
        var parts = texts.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!).ToList();
        var markers = parts.SelectMany(t => Marker().Matches(t).Select(m => "S" + m.Groups[1].Value)).Distinct().ToList();
        var words = parts.Sum(t => t.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
        // About 130 words a minute for a school reader, and never less than 15 seconds on a scene.
        return new SceneMeta(purpose, markers, Math.Max(15, words * 60 / 130), QuizItemIds: []);
    }

    private static IReadOnlyList<Citation> Cite(IReadOnlyList<LearningCitation> citations, IEnumerable<string?> texts)
    {
        var used = texts.Where(t => t is not null).SelectMany(t => Marker().Matches(t!).Select(m => "S" + m.Groups[1].Value)).ToHashSet();
        return citations.Where(c => used.Contains(c.Marker))
            .Select(c => new Citation(c.Marker, c.SourceTitle, c.PageStart == c.PageEnd ? $"{c.PageStart}" : $"{c.PageStart}-{c.PageEnd}")).ToList();
    }

    private static int Minutes(IEnumerable<SlideSpec> scenes) => Math.Max(1, (int)Math.Ceiling(scenes.Sum(s => s.Meta?.EstimatedSeconds ?? 0) / 60.0));

    /// <summary>A short line built around "=" (an equation or a substitution), not a sentence that happens to mention one; markers are ignored.</summary>
    private static bool LooksLikeFormula(string step)
    {
        var text = WithoutMarkers(step);
        return text.Contains('=') && text.Length <= 60 && text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 10;
    }
}
