using System.Text;
using System.Text.RegularExpressions;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model;

namespace Orbit.Web.Ai.Video;

/// <summary>How a scene is drawn: a list of points, a flowchart of boxes and arrows, or a table.</summary>
public enum VideoVisual { List, Flow, Table }

/// <summary>One line on screen. <see cref="Start"/> is when it appears, as a share (0-1) of the scene's narration.</summary>
public sealed record VideoItem(string Text, bool IsFormula, bool IsLabel, double Start);

/// <summary>One video scene: what is drawn, what is said, and when each part appears.</summary>
public sealed record VideoScene(string Id, VideoVisual Visual, string Heading, IReadOnlyList<VideoItem> Items, string Narration,
    IReadOnlyList<string> FlowEdges, IReadOnlyList<IReadOnlyList<string>> TableRows);

/// <summary>A whole video script, in one language.</summary>
public sealed record VideoScript(string Topic, string Language, IReadOnlyList<VideoScene> Scenes);

/// <summary>
/// Builds the video script from the shared lesson model (<see cref="SlideSpec"/>), the same scenes the PowerPoint export and the student
/// lesson player show. Grounding rule: the narration is made ONLY from the scene's own visible text, which the AI engine already verified
/// against the approved sources when the lesson was generated. No new sentence is written by a model here, so nothing unverified is ever
/// spoken. Teacher-only notes and model answers are never read aloud.
/// </summary>
public static partial class VideoScriptBuilder
{
    [GeneratedRegex(@"\[S\d+\]")] private static partial Regex Marker();
    [GeneratedRegex(@"https?://\S+")] private static partial Regex Url();
    [GeneratedRegex(@"[*_#`]+")] private static partial Regex Markdown();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    // A short line that is an equation ("F = m × a", "a = Δv / Δt").
    [GeneratedRegex(@"^[^=]{1,24}=[^=]{1,48}$")] private static partial Regex FormulaLine();

    private const int MaxItemsPerScene = 6, MaxItemChars = 220;

    public static VideoScript Build(LessonDeckSpec deck, int maxScenes, int maxNarrationChars)
    {
        var arabic = deck.Meta.Language == "ar";
        var scenes = new List<VideoScene>();
        foreach (var (slide, index) in deck.Slides.Select((s, i) => (s, i)))
        {
            foreach (var scene in Scenes(slide, slide.Id ?? $"scene-{index + 1}", arabic, maxNarrationChars))
                if (scenes.Count < maxScenes) scenes.Add(scene);
        }
        return new VideoScript(Clean(deck.Meta.Topic), deck.Meta.Language, scenes);
    }

    private static IEnumerable<VideoScene> Scenes(SlideSpec slide, string id, bool arabic, int maxNarration)
    {
        string L(string ar, string en) => arabic ? ar : en;
        switch (slide.Layout)
        {
            case SlideLayout.Title when slide.Title is { } t:
                return List(id, t.Heading, [Item(t.EnglishSubheading, label: true), Item(t.HookQuestion)], arabic, maxNarration);
            case SlideLayout.ObjectivesGrid when slide.ObjectivesGrid is { } o:
                return List(id, o.Heading, o.Objectives.Select(x => Item(x.Text)), arabic, maxNarration);
            case SlideLayout.ConceptTable when slide.ConceptTable is { } c:
                var rows = c.Rows.Select(r => (IReadOnlyList<string>)r.Select(Clean).Take(3).ToList()).Where(r => r.Count > 0).Take(6).ToList();
                var tableItems = new List<(string, bool, bool)> { Item(c.Intro) };
                tableItems.AddRange(rows.Skip(1).Select(r => Item(string.Join(L("، ", ", "), r))));
                if (c.CalloutFormula is { } formula) tableItems.Add(Item(formula, formula: true));
                return [Scene(id, VideoVisual.Table, c.Heading, tableItems, arabic, maxNarration, rows: rows)];
            case SlideLayout.Flowchart when slide.Flowchart is { } f:
                var nodes = f.Nodes.Select(n => Item(n.Label)).Take(5).ToList();
                return [Scene(id, VideoVisual.Flow, f.Heading, nodes, arabic, maxNarration, edges: f.EdgeLabels.Select(Clean).ToList())];
            case SlideLayout.WorkedExample when slide.WorkedExample is { } w:
                var steps = new List<(string, bool, bool)> { Item(L("المعطيات: ", "Given: ") + w.Given, label: true), Item(L("المطلوب: ", "Find: ") + w.Find, label: true) };
                steps.AddRange(w.Steps.Select(s => Item(s.Text, formula: s.IsFormula)));
                steps.Add(Item(L("الجواب: ", "Answer: ") + w.Answer, formula: true));
                return List(id, w.Heading, steps, arabic, maxNarration);
            case SlideLayout.RealLifeScene when slide.RealLifeScene is { } r:
                return List(id, r.Heading, new[] { Item(r.Caption ?? "") }.Concat(r.Icons.Where(i => i.Label is not null).Select(i => Item(i.Label!))), arabic, maxNarration);
            case SlideLayout.Activity when slide.Activity is { } a:
                return List(id, a.Heading, new[] { Item(a.Instructions) }.Concat(a.Steps.Select(s => Item(s))), arabic, maxNarration);
            case SlideLayout.Assessment when slide.Assessment is { } q:
                // Questions only: model answers live in the teacher notes and are never shown or spoken.
                return List(id, q.Heading, q.Questions.Select(x => Item(x.Text)), arabic, maxNarration);
            case SlideLayout.Summary when slide.Summary is { } s:
                return List(id, s.Heading, s.Points.Select(x => Item(x)), arabic, maxNarration);
            case SlideLayout.Section when slide.Section is { } p:
                return List(id, p.Heading, p.Paragraphs.Select(x => Item(x)), arabic, maxNarration);
            default:
                return [];
        }
    }

    private static (string Text, bool Formula, bool Label) Item(string text, bool formula = false, bool label = false) => (text, formula, label);

    /// <summary>A list scene; more than six points continue on a second scene with the same heading.</summary>
    private static IEnumerable<VideoScene> List(string id, string heading, IEnumerable<(string Text, bool Formula, bool Label)> items, bool arabic, int maxNarration)
    {
        var all = items.Where(i => Clean(i.Text).Length > 0).ToList();
        if (all.Count == 0) return [Scene(id, VideoVisual.List, heading, [], arabic, maxNarration)];
        return all.Chunk(MaxItemsPerScene).Select((part, n) => Scene(n == 0 ? id : $"{id}-{n + 1}", VideoVisual.List, heading, part, arabic, maxNarration));
    }

    private static VideoScene Scene(string id, VideoVisual visual, string heading, IEnumerable<(string Text, bool Formula, bool Label)> items, bool arabic,
        int maxNarration, IReadOnlyList<string>? edges = null, IReadOnlyList<IReadOnlyList<string>>? rows = null)
    {
        // The narration is the heading, then every visible line in order. Each line's start is where its words begin in the narration,
        // so a point appears on screen when the voice reaches it.
        var spoken = new StringBuilder(Spoken(Clean(heading), arabic)).Append(". ");
        var placed = new List<(string Text, bool Formula, bool Label, int Offset)>();
        foreach (var (text, formula, label) in items)
        {
            var clean = Clean(text);
            if (clean.Length == 0) continue;
            if (clean.Length > MaxItemChars) clean = clean[..MaxItemChars].TrimEnd() + "…";
            var isFormula = formula || FormulaLine().IsMatch(clean);
            placed.Add((clean, isFormula, label, spoken.Length));
            spoken.Append(Spoken(clean, arabic)).Append(clean.EndsWith('.') || clean.EndsWith('؟') || clean.EndsWith('?') ? " " : ". ");
        }
        var narration = spoken.ToString().Trim();
        if (narration.Length > maxNarration) narration = narration[..maxNarration].TrimEnd() + ".";
        var length = Math.Max(1, narration.Length);
        var visible = placed.Select(p => new VideoItem(p.Text, p.Formula, p.Label, Math.Min(0.95, p.Offset / (double)length))).ToList();
        return new VideoScene(id, visual, Clean(heading), visible, narration, edges ?? [], rows ?? []);
    }

    /// <summary>Visible text without citation markers, links or markdown decoration, on one line.</summary>
    public static string Clean(string? text) =>
        Spaces().Replace(Markdown().Replace(Url().Replace(Marker().Replace(text ?? "", ""), ""), ""), " ").Trim();

    /// <summary>How the narration reads science aloud; the screen keeps the symbols exactly as the verified lesson wrote them.</summary>
    public static string Spoken(string text, bool arabic) => SpokenScience.Read(text, arabic);
}

/// <summary>
/// Turns written science into words a text-to-speech voice reads naturally, in the lesson's language. Measured on the installed Piper
/// voices: numbers are already read well in both languages, but units after a number were spelled as letters ("6 N" as "six en",
/// "m/s" as "em slash es"), and the Arabic voice skipped "=" and "×" entirely. So:
///   - a unit right after a number becomes its name ("6 N" -> "6 newtons" / «6 نيوتن», "3 m/s²" -> "3 metres per second squared");
///   - operators become words ("=" -> "equals" / «يساوي», "×" -> "times" / «ضرب», "/" between symbols -> "divided by" / «مقسومًا على»);
///   - Δ, powers and "≈" are read as words.
/// Single Latin symbols (F, m, a) stay: both voices read them as letter names, which is how Jordanian classrooms read them.
/// Units are matched only after a number, so the mass symbol "m" in "F = m × a" is never read as "metres".
/// </summary>
public static partial class SpokenScience
{
    // Longest units first, so "m/s²" wins over "m/s" and "m".
    private static readonly (string Unit, string English, string EnglishOne, string Arabic)[] Units =
    [
        ("kg·m/s²", "kilogram metres per second squared", "kilogram metre per second squared", "كيلوغرام متر لكل ثانية تربيع"),
        ("m/s²", "metres per second squared", "metre per second squared", "متر لكل ثانية تربيع"),
        ("m/s2", "metres per second squared", "metre per second squared", "متر لكل ثانية تربيع"),
        ("km/h", "kilometres per hour", "kilometre per hour", "كيلومتر لكل ساعة"),
        ("m/s", "metres per second", "metre per second", "متر لكل ثانية"),
        ("kg", "kilograms", "kilogram", "كيلوغرام"), ("km", "kilometres", "kilometre", "كيلومتر"), ("cm", "centimetres", "centimetre", "سنتيمتر"),
        ("mm", "millimetres", "millimetre", "مليمتر"), ("mL", "millilitres", "millilitre", "مليلتر"), ("kJ", "kilojoules", "kilojoule", "كيلوجول"),
        ("kW", "kilowatts", "kilowatt", "كيلوواط"), ("Pa", "pascals", "pascal", "باسكال"), ("Hz", "hertz", "hertz", "هيرتز"),
        ("°C", "degrees Celsius", "degree Celsius", "درجة سلسيوس"), ("N", "newtons", "newton", "نيوتن"), ("J", "joules", "joule", "جول"),
        ("W", "watts", "watt", "واط"), ("g", "grams", "gram", "غرام"), ("m", "metres", "metre", "متر"), ("s", "seconds", "second", "ثانية"),
        ("h", "hours", "hour", "ساعة"), ("L", "litres", "litre", "لتر"), ("K", "kelvins", "kelvin", "كلفن"), ("A", "amperes", "ampere", "أمبير"),
        ("V", "volts", "volt", "فولت")
    ];

    [GeneratedRegex(@"(?<![\p{L}\p{N}.,])(\d+(?:[.,٫]\d+)?)\s*(kg·m/s²|m/s²|m/s2|km/h|m/s|kg|km|cm|mm|mL|kJ|kW|Pa|Hz|°C|N|J|W|g|m|s|h|L|K|A|V)(?![\p{L}\p{N}²³/])")]
    private static partial Regex Quantity();
    // A unit written on its own (a table cell "kg", "unit: m/s²"). Only multi-letter units: a single letter alone ("m", "N") may be a symbol.
    [GeneratedRegex(@"(?<![\p{L}\p{N}/·])(kg·m/s²|m/s²|m/s2|km/h|m/s|kg|km|cm|mm|kJ|kW|Hz|°C|Pa)(?![\p{L}\p{N}²³/·])")]
    private static partial Regex StandaloneUnit();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    // A "/" between two symbols or numbers (a division), not inside a unit (units were read first).
    [GeneratedRegex(@"(?<=[\p{L}\p{N}Δ)])\s*/\s*(?=[\p{L}\p{N}Δ(])")] private static partial Regex Division();
    // "·" between two short symbols or numbers is a product ("N·m", "2·3"); between words it separates them ("Physics · Grade 9").
    [GeneratedRegex(@"(?<=(?:^|[^A-Za-z0-9])[A-Za-z0-9]{1,3}\)?)\s*·\s*(?=\(?[A-Za-z0-9]{1,3}(?:[^A-Za-z0-9]|$))")] private static partial Regex Product();

    public static string Read(string text, bool arabic)
    {
        text = Quantity().Replace(text, m =>
        {
            var unit = Units.First(u => u.Unit == m.Groups[2].Value);
            var one = m.Groups[1].Value is "1";
            return m.Groups[1].Value + " " + (arabic ? unit.Arabic : one ? unit.EnglishOne : unit.English);
        });
        text = StandaloneUnit().Replace(text, m => { var unit = Units.First(u => u.Unit == m.Value); return arabic ? unit.Arabic : unit.English; });
        // Arabic operator words are written without diacritics: the voice's own diacritization adds them (it replaces any we supply), and
        // «في» for "×" is the usual classroom reading and cannot be mis-read as a verb (as «ضرب» was: «ضَرَبَ», "he hit").
        text = Product().Replace(text, arabic ? " في " : " times ");
        text = Division().Replace(text, arabic ? " مقسوما على " : " divided by ");
        var words = arabic
            ? new (string, string)[] { ("=", " يساوي "), ("×", " في "), ("÷", " مقسوما على "), ("≈", " يساوي تقريبا "),
                ("²", " تربيع "), ("³", " تكعيب "), ("Δ", " دلتا "), ("·", "، ") }
            : [("=", " equals "), ("×", " times "), ("÷", " divided by "), ("≈", " is about "),
                ("²", " squared "), ("³", " cubed "), ("Δ", " delta "), ("·", ", ")];
        foreach (var (symbol, spoken) in words) text = text.Replace(symbol, spoken);
        return Regex.Replace(Spaces().Replace(text, " "), @"\s+([،,])", "$1").Trim();
    }
}
