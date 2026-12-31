using System.Globalization;
using System.Text;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Theme;

namespace Orbit.Web.Ai.Video;

/// <summary>When a scene starts, how long it lasts, and how long its narration is (seconds).</summary>
public sealed record SceneTiming(double Start, double Duration, double Narration);

/// <summary>
/// Writes the two text files FFmpeg turns into the video:
///   - an ASS script (Advanced SubStation Alpha): every heading, point, equation and diagram shape with its position, colour and timing.
///     libass draws it onto the frames; with HarfBuzz and FriBidi it shapes Arabic correctly and handles right-to-left lines. Its drawing
///     commands give the boxes and arrows of a flowchart; its tags give the animations (fade in, scale in, step-by-step reveal).
///   - WebVTT captions of the narration, for the player and for accessibility.
/// Colours come from the ORBIT deck theme (the same values as orbit-tokens.css), so videos match the slides and the site.
/// </summary>
public static class VideoComposer
{
    private const double SceneLead = 0.35, SceneTail = 0.8, MinScene = 3.0;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>Scene timings from the narration lengths (a silent scene gets a reading time from its text).</summary>
    public static IReadOnlyList<SceneTiming> Timings(VideoScript script, IReadOnlyList<double?> narrationSeconds)
    {
        var timings = new List<SceneTiming>();
        var start = 0.0;
        for (var i = 0; i < script.Scenes.Count; i++)
        {
            var spoken = narrationSeconds[i] ?? Math.Max(2.0, script.Scenes[i].Narration.Length / 15.0);   // about 15 characters per second
            var duration = Math.Round(Math.Max(MinScene, SceneLead + spoken + SceneTail), 2);
            timings.Add(new SceneTiming(start, duration, spoken));
            start += duration;
        }
        return timings;
    }

    /// <summary>
    /// The scene heading inside the 104-pixel header band: one line at the heading size (44); a longer heading is re-wrapped at a smaller
    /// size (one line at 34, or two lines at 30) so it stays inside the band (a second line used to fall below it, white text on the light page); a heading that still
    /// needs more than two lines keeps two and ends with an ellipsis.
    /// </summary>
    public static (string Text, int? Size, double Y) Heading(string text)
    {
        var one = Wrap(text, 48);
        if (!one.Contains("\\N", StringComparison.Ordinal)) return (one, null, 28);
        var lines = Wrap(text, 62).Split("\\N");
        if (lines.Length == 1) return (lines[0], 34, 32);   // one smaller line, kept in the middle of the band
        var two = lines.Length <= 2 ? string.Join("\\N", lines) : lines[0] + "\\N" + lines[1].TrimEnd() + "…";
        return (two, 30, 14);
    }

    /// <summary>The label every scene of a video without narration carries, so the file says so wherever it is played or downloaded.</summary>
    public static string SilentLabel(string language) => language == "ar" ? "بدون تعليق صوتي" : "No narration";

    public static string Ass(VideoScript script, IReadOnlyList<SceneTiming> timings, int width, int height, string font, bool narrated = true)
    {
        var arabic = script.Language == "ar";
        var sb = new StringBuilder();
        sb.AppendLine("[Script Info]").AppendLine("ScriptType: v4.00+").AppendLine($"PlayResX: {width}").AppendLine($"PlayResY: {height}")
          .AppendLine("WrapStyle: 2").AppendLine("ScaledBorderAndShadow: yes").AppendLine();
        sb.AppendLine("[V4+ Styles]")
          .AppendLine("Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding");
        // Encoding -1: libass detects each line's base direction (Arabic lines are laid out right to left).
        void Style(string name, int size, string colour, int bold) =>
            sb.AppendLine($"Style: {name},{font},{size},{Colour(colour)},{Colour(colour)},&H00000000,&H00000000,{bold},0,0,0,100,100,0,0,1,0,0,7,0,0,0,-1");
        Style("Heading", 44, OrbitDeckTheme.White, -1);
        Style("Body", 32, OrbitDeckTheme.Navy, 0);
        Style("Label", 30, OrbitDeckTheme.PrimaryDark, -1);
        Style("Formula", 40, OrbitDeckTheme.Navy, -1);
        Style("Node", 26, OrbitDeckTheme.Navy, -1);
        Style("Edge", 22, OrbitDeckTheme.Slate, 0);
        Style("Shape", 20, OrbitDeckTheme.White, 0);
        Style("Note", 22, OrbitDeckTheme.Slate, -1);
        sb.AppendLine().AppendLine("[Events]").AppendLine("Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text");

        for (var i = 0; i < script.Scenes.Count; i++)
        {
            var scene = script.Scenes[i];
            var t = timings[i];
            var end = t.Start + t.Duration;
            var c = new Canvas(sb, t, end, width, height, arabic);
            // Header band and heading.
            c.Shape(0, 0, width, 104, OrbitDeckTheme.Primary, t.Start, fade: false);
            var (heading, headingSize, headingY) = Heading(scene.Heading);
            c.Text("Heading", heading, arabic ? width - 64 : 64, headingY, t.Start, align: arabic ? 9 : 7, size: headingSize);
            // Progress bar: how far through the video this scene is.
            var done = (int)Math.Round(width * (i + 1) / (double)script.Scenes.Count);
            c.Shape(0, height - 10, width, 10, OrbitDeckTheme.Border, t.Start, fade: false);
            c.Shape(arabic ? width - done : 0, height - 10, done, 10, OrbitDeckTheme.Primary, t.Start, fade: false);
            // No licensed voice for the language (AllowSilentVideo): a fixed "no narration" label on every scene, at the reading-start corner.
            if (!narrated) c.Text("Note", SilentLabel(script.Language), arabic ? width - 40 : 40, height - 22, t.Start, align: arabic ? 3 : 1);
            switch (scene.Visual)
            {
                case VideoVisual.Flow: Flow(c, scene); break;
                case VideoVisual.Table when scene.TableRows.Count > 0: Table(c, scene); break;
                default: Points(c, scene); break;
            }
        }
        return sb.ToString();
    }

    /// <summary>Points appear one by one as the narration reaches them; equations appear in a highlighted box and scale in.</summary>
    private static void Points(Canvas c, VideoScene scene)
    {
        var y = 150.0;
        var room = c.Height - 60 - y;
        var size = 32;
        // Shrink the text until every point fits (wrapped lines included).
        List<(VideoItem Item, string Text, int Lines)> laid;
        while (true)
        {
            var perLine = (int)((c.Width - 160) / (size * 0.52));
            laid = scene.Items.Select(item => { var w = Wrap(item.Text, perLine); return (item, w, w.Split("\\N").Length); }).ToList();
            var needed = laid.Sum(x => x.Lines * size * 1.35 + (x.Item.IsFormula ? 34 : 18));
            if (needed <= room || size <= 22) break;
            size -= 2;
        }
        foreach (var (item, text, lines) in laid)
        {
            var at = c.At(item.Start);
            var block = lines * size * 1.35;
            if (item.IsFormula)
            {
                c.Shape(64, y - 6, c.Width - 128, block + 20, OrbitDeckTheme.Surface2, at);
                c.Shape(c.Arabic ? c.Width - 72 : 64, y - 6, 8, block + 20, OrbitDeckTheme.Primary, at);
                c.Text("Formula", text, c.Width / 2.0, y + block / 2 + 4, at, align: 5, size: size + 6, scaleIn: true);
                y += block + 34;
            }
            else
            {
                var bullet = item.IsLabel ? "" : "• ";
                c.Text(item.IsLabel ? "Label" : "Body", bullet + text, c.Arabic ? c.Width - 80 : 80, y, at, align: c.Arabic ? 9 : 7, size: size);
                y += block + 18;
            }
        }
    }

    /// <summary>A flowchart: boxes in reading order (right to left in Arabic) joined by arrows, each revealed when it is spoken.</summary>
    private static void Flow(Canvas c, VideoScene scene)
    {
        var nodes = scene.Items;
        if (nodes.Count == 0) return;
        const double gap = 70, boxHeight = 150;
        var boxWidth = (c.Width - 128 - gap * (nodes.Count - 1)) / nodes.Count;
        var top = 260.0;
        for (var i = 0; i < nodes.Count; i++)
        {
            var slot = c.Arabic ? nodes.Count - 1 - i : i;
            var left = 64 + slot * (boxWidth + gap);
            var at = c.At(nodes[i].Start);
            c.Shape(left, top, boxWidth, boxHeight, OrbitDeckTheme.Surface2, at);
            c.Shape(left, top, boxWidth, 8, OrbitDeckTheme.Primary, at);
            c.Text("Node", Wrap(nodes[i].Text, Math.Max(8, (int)(boxWidth / 15))), left + boxWidth / 2, top + boxHeight / 2 + 4, at, align: 5);
            if (i == 0) continue;
            // The arrow from the previous box to this one (the previous box is on the left, or on the right in Arabic), labelled above.
            var arrowLeft = c.Arabic ? left + boxWidth + 8 : left - gap + 8;
            c.Arrow(arrowLeft, top + boxHeight / 2, gap - 16, pointLeft: c.Arabic, at);
            if (i - 1 < scene.FlowEdges.Count && scene.FlowEdges[i - 1].Length > 0)
                c.Text("Edge", Wrap(scene.FlowEdges[i - 1], 14), arrowLeft + (gap - 16) / 2, top - 30, at, align: 2);
        }
    }

    /// <summary>A table: a header band and rows revealed one by one.</summary>
    private static void Table(Canvas c, VideoScene scene)
    {
        var rows = scene.TableRows;
        var columns = rows.Max(r => r.Count);
        var colWidth = (c.Width - 128) / (double)columns;
        const double rowHeight = 72;
        var top = 150.0;
        for (var r = 0; r < rows.Count; r++)
        {
            var at = r == 0 ? c.Scene.Start + 0.3 : c.At(r < scene.Items.Count ? scene.Items[Math.Min(r, scene.Items.Count - 1)].Start : 0.5);
            c.Shape(64, top, c.Width - 128, rowHeight - 6, r == 0 ? OrbitDeckTheme.Accent : OrbitDeckTheme.Surface2, at);
            for (var col = 0; col < rows[r].Count; col++)
            {
                var slot = c.Arabic ? columns - 1 - col : col;
                var x = 64 + slot * colWidth + colWidth / 2;
                c.Text(r == 0 ? "Label" : "Body", Wrap(rows[r][col], Math.Max(8, (int)(colWidth / 15))), x, top + rowHeight / 2 - 3, at, align: 5, size: 26);
            }
            top += rowHeight;
        }
        if (scene.Items.LastOrDefault(i => i.IsFormula) is { } formula)
        {
            var at = c.At(formula.Start);
            c.Shape(64, top + 20, c.Width - 128, 80, OrbitDeckTheme.Surface2, at);
            c.Text("Formula", Wrap(formula.Text, 60), c.Width / 2.0, top + 60, at, align: 5, scaleIn: true);
        }
    }

    /// <summary>WebVTT captions: each scene's narration split into sentences timed by their length.</summary>
    public static string Captions(VideoScript script, IReadOnlyList<SceneTiming> timings)
    {
        var sb = new StringBuilder("WEBVTT").AppendLine().AppendLine();
        var cue = 1;
        for (var i = 0; i < script.Scenes.Count; i++)
        {
            var pieces = CaptionPieces(script.Scenes[i].Narration);
            var total = Math.Max(1, pieces.Sum(p => p.Length));
            var at = timings[i].Start + SceneLead;
            foreach (var piece in pieces)
            {
                var length = timings[i].Narration * piece.Length / total;
                // Arabic captions start with a right-to-left mark: a caption that begins with a Latin symbol ("a يساوي F ...") was otherwise
                // laid out left to right by the browser, so an Arabic reader met the last word first.
                var text = script.Language == "ar" ? "\u200F" + IsolateLatinRuns(piece) : piece;
                sb.AppendLine((cue++).ToString(Invariant)).AppendLine($"{Vtt(at)} --> {Vtt(at + length)}").AppendLine(text).AppendLine();
                at += length;
            }
        }
        return sb.ToString();
    }

    /// <summary>Sentences, and long sentences cut at a word boundary, so a caption is at most two short lines.</summary>
    private static List<string> CaptionPieces(string narration)
    {
        var pieces = new List<string>();
        foreach (var sentence in System.Text.RegularExpressions.Regex.Split(narration, @"(?<=[.؟?!])\s+").Where(s => s.Trim().Length > 0))
        {
            var rest = sentence.Trim();
            while (rest.Length > 84)
            {
                var cut = rest.LastIndexOf(' ', 84);
                if (cut < 20) cut = 84;
                pieces.Add(rest[..cut].Trim());
                rest = rest[cut..].Trim();
            }
            if (rest.Length > 0) pieces.Add(rest);
        }
        return pieces;
    }

    /// <summary>Breaks text into lines of at most <paramref name="perLine"/> characters at spaces (ASS line break "\N").</summary>
    public static string Wrap(string text, int perLine)
    {
        var lines = new List<string>();
        var line = new StringBuilder();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > perLine) { lines.Add(line.ToString()); line.Clear(); }
            if (line.Length > 0) line.Append(' ');
            line.Append(word);
        }
        if (line.Length > 0) lines.Add(line.ToString());
        return string.Join("\\N", lines.Select(Escape));
    }

    /// <summary>
    /// In Arabic text, each run of Latin letters, digits and formula symbols ("3 m/s²", "F = 6 N") is wrapped in Unicode directional
    /// isolates (LRI ... PDI). Without them the bidirectional algorithm reorders a mixed run inside a right-to-left line, so «الجواب: 3 m/s²»
    /// would show as "m/s² 3". The isolate keeps the run in its own left-to-right order; Arabic around it is unchanged.
    /// </summary>
    public static string IsolateLatinRuns(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text,
            @"(?<![\\\p{L}\p{N}])[A-Za-z0-9Δ(][A-Za-z0-9 .,/=×·÷²³+\-−()Δ]*[A-Za-z0-9²³)]|(?<![\\\p{L}\p{N}])[A-Za-z0-9](?![\p{L}\p{N}])",
            match => "\u2066" + match.Value + "\u2069");

    /// <summary>ASS treats braces as tags and a backslash as an escape; lesson text must never be read as either.</summary>
    private static string Escape(string text) => text.Replace("\\", "∖").Replace("{", "(").Replace("}", ")");

    /// <summary>ASS colour: &amp;HAABBGGRR (blue-green-red order), from the theme's RRGGBB.</summary>
    private static string Colour(string rgb) => $"&H00{rgb[4..6]}{rgb[2..4]}{rgb[0..2]}";

    private static string Time(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds / 10:00}";
    }

    private static string Vtt(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds:000}";
    }

    private static string N(double value) => value.ToString("0.##", Invariant);

    /// <summary>Writes the events of one scene: shapes and texts that appear at a given time and stay until the scene ends.</summary>
    private sealed class Canvas(StringBuilder sb, SceneTiming scene, double end, int width, int height, bool arabic)
    {
        public SceneTiming Scene => scene;
        public int Width => width;
        public int Height => height;
        public bool Arabic => arabic;

        /// <summary>The moment a part appears: its share of the narration, after the scene's short lead-in.</summary>
        public double At(double share) => Math.Min(end - 0.6, scene.Start + SceneLead + share * scene.Narration);

        public void Shape(double x, double y, double w, double h, string colour, double at, bool fade = true)
        {
            var path = $"m 0 0 l {N(w)} 0 l {N(w)} {N(h)} l 0 {N(h)}";
            Event(0, at, "Shape", $"{{\\an7\\pos({N(x)},{N(y)})\\1c{Colour(colour)}\\bord0\\shad0{(fade ? "\\fad(250,200)" : "")}\\p1}}{path}{{\\p0}}");
        }

        public void Arrow(double x, double y, double length, bool pointLeft, double at)
        {
            var path = pointLeft
                ? $"m 0 0 l 14 -10 l 14 -3 l {N(length)} -3 l {N(length)} 3 l 14 3 l 14 10"
                : $"m {N(length)} 0 l {N(length - 14)} -10 l {N(length - 14)} -3 l 0 -3 l 0 3 l {N(length - 14)} 3 l {N(length - 14)} 10";
            Event(0, at, "Shape", $"{{\\an7\\pos({N(x)},{N(y)})\\1c{Colour(OrbitDeckTheme.PrimaryDark)}\\bord0\\shad0\\fad(250,200)\\p1}}{path}{{\\p0}}");
        }

        public void Text(string style, string text, double x, double y, double at, int align, int? size = null, bool scaleIn = false)
        {
            var tags = $"\\an{align}\\pos({N(x)},{N(y)})\\q2\\fad(250,200)" + (size is { } s ? $"\\fs{s}" : "") +
                       (scaleIn ? "\\fscx80\\fscy80\\t(0,400,\\fscx100\\fscy100)" : "");
            Event(1, at, style, $"{{{tags}}}{(arabic ? IsolateLatinRuns(text) : text)}");
        }

        private void Event(int layer, double at, string style, string text) =>
            sb.AppendLine($"Dialogue: {layer},{Time(at)},{Time(end)},{style},,0,0,0,,{text}");
    }
}
