using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// Keeps scientific notation readable inside an ARABIC (right-to-left) lesson-preparation export.
///
/// The problem: in an Arabic sentence such as "قارن E = 2.5 × 10³ J مع 2.5 kJ", the Unicode bidirectional algorithm treats a number that
/// follows an Arabic word as part of the right-to-left flow, so "2.5 kJ" is drawn as "kJ 2.5" and a wrapped equation can be reordered.
/// Microsoft Word and LibreOffice both do this; it is not a template defect.
///
/// The fix (owner-approved 2026-12-16), applied ONLY to the exported Arabic .docx, never to the saved draft:
///   * each "notation island" (digits, Latin and Greek letters and math symbols, e.g. "E = 2.5 × 10³ J" or "2.5 kJ") becomes its own Word run
///     marked left-to-right (w:rtl="0", language en-US) - Microsoft Word follows this;
///   * the island is enclosed in two LEFT-TO-RIGHT MARKs (U+200E, invisible, zero width) - LibreOffice ignores run direction and needs these.
/// Measured: runs alone fix Word only, marks alone (as isolates) fix LibreOffice only, both together fix both.
///
/// Guarantees:
///   * Deterministic: the same text always produces the same runs (a fixed regular expression, no randomness, no culture rules).
///   * Idempotent: a run that is already a notation run is skipped, so applying the step twice gives the same document as applying it once.
///   * Reversible: <see cref="TextWithoutInjectedMarks"/> removes exactly the two marks this step added to each notation run. A U+200E that
///     was already in the teacher's own text is never inside a notation run (the island pattern cannot contain it), so it is preserved.
///   * Bare numbers ("5", "20", "2.5") are left alone: they already display correctly.
/// </summary>
public static partial class ArabicNotationRuns
{
    /// <summary>U+200E LEFT-TO-RIGHT MARK: invisible and zero width.</summary>
    public const char LeftToRightMark = '‎';

    // An island starts and ends with a letter, digit, superscript/subscript, % or bracket, and may contain spaces and operators inside.
    // U+00B2, U+00B3 and U+00B9 are the superscript digits outside the U+2070 block (10³ uses U+00B3).
    // The arrows of chemical equations and food chains and the signs of mathematics belong to the island: without them "2H2 + O2 → 2H2O" is two islands and is
    // drawn with its sides exchanged. A sign in front belongs to it too ("-4", which is drawn as "4-" otherwise).
    [GeneratedRegex(@"(?:(?<![\p{L}\p{N}])[+\-−±√](?=[A-Za-z0-9Α-ω√(]))?(?:[A-Za-z0-9Α-ωµ²³¹⁰-₟(√][A-Za-z0-9Α-ωµ²³¹⁰-₟.,×·÷*=≠≈<>≤≥±√+\-−/()^%°'→⟶⇌ ]*[A-Za-z0-9Α-ω²³¹⁰-₟)%°]|[A-Za-zΑ-ω]|(?<=[+\-−±√])[0-9])")]
    private static partial Regex Island();

    [GeneratedRegex(@"^[0-9.,]+$")]
    private static partial Regex BareNumber();

    /// <summary>The parts of an Arabic text in their order: ordinary text, and notation that must be written from left to right.</summary>
    internal static IReadOnlyList<(string Text, bool Notation)> Pieces(string text)
    {
        var (pieces, position) = (new List<(string, bool)>(), 0);
        foreach (var island in Islands(text))
        {
            if (island.Index > position) pieces.Add((text[position..island.Index], false));
            pieces.Add((island.Value, true));
            position = island.Index + island.Length;
        }
        if (position < text.Length) pieces.Add((text[position..], false));
        return pieces;
    }

    /// <summary>Applies the step to a whole exported Word file (main document only; the templates have no headers with controls).</summary>
    public static byte[] Apply(byte[] docx)
    {
        using var stream = new MemoryStream();
        stream.Write(docx, 0, docx.Length);
        stream.Position = 0;
        using (var document = WordprocessingDocument.Open(stream, true))
        {
            var body = document.MainDocumentPart?.Document;
            if (body is not null && Apply(body) > 0) body.Save();
        }
        return stream.ToArray();
    }

    /// <summary>Splits every text run inside the content controls into Arabic runs and left-to-right notation runs. Returns the islands marked.</summary>
    public static int Apply(Document document)
    {
        var marked = 0;
        foreach (var run in document.Descendants<Run>().Where(r => r.Ancestors<SdtElement>().Any()).ToList())
        {
            if (IsNotationRun(run)) continue;   // already done: this is what makes the step idempotent
            var texts = run.Elements<Text>().ToList();
            if (texts.Count == 1 && !run.Elements<Break>().Any()) marked += Split(run, texts[0].Text);
            else if (texts.Count > 0) marked += SplitMultiLine(run);
        }
        return marked;
    }

    /// <summary>
    /// The text of an exported element (for example a content control) with ONLY the marks this step injected removed, and line breaks as "\n".
    /// Example: a notation run "‎2.5 kJ‎" reads back as "2.5 kJ"; a U+200E typed by the teacher in an ordinary run is kept.
    /// </summary>
    public static string TextWithoutInjectedMarks(OpenXmlElement element)
    {
        var text = new StringBuilder();
        foreach (var run in element.Descendants<Run>())
        {
            var notation = IsNotationRun(run);
            foreach (var child in run.ChildElements)
            {
                if (child is Break) text.Append('\n');
                else if (child is Text piece) text.Append(notation ? piece.Text[1..^1] : piece.Text);
            }
        }
        return text.ToString();
    }

    /// <summary>A run this step created: explicitly left-to-right, one text, starting and ending with the injected mark.</summary>
    public static bool IsNotationRun(Run run)
    {
        var rtl = run.RunProperties?.GetFirstChild<RightToLeftText>();
        if (rtl?.Val is null || rtl.Val.Value) return false;
        var texts = run.Elements<Text>().ToList();
        if (texts.Count != 1) return false;
        var value = texts[0].Text;
        return value.Length >= 3 && value[0] == LeftToRightMark && value[^1] == LeftToRightMark;
    }

    private static List<(int Index, int Length, string Value)> Islands(string text)
    {
        var islands = new List<(int Index, int Length, string Value)>();
        foreach (Match match in Island().Matches(text))
        {
            var (from, to) = (match.Index, match.Index + match.Length);
            // A bracket whose partner stands in the Arabic text belongs to the Arabic text: «(العدد 2)» would be drawn with two opening brackets otherwise.
            while (to > from && (Open(text[from..to]) < 0 && text[to - 1] == ')' || text[to - 1] == ' ')) to--;
            while (to > from && (Open(text[from..to]) > 0 && text[from] == '(' || text[from] == ' ')) from++;
            if (from < to && !BareNumber().IsMatch(text[from..to])) islands.Add((from, to - from, text[from..to]));
        }
        return islands;
    }
    private static int Open(string text) => text.Count(x => x == '(') - text.Count(x => x == ')');

    private static int SplitMultiLine(Run run)
    {
        // A multi-line value is one run with <w:br/> between lines: split it into one run per line first, then each line.
        var pieces = new List<string?>();
        foreach (var child in run.ChildElements)
        {
            if (child is Text t) pieces.Add(t.Text);
            else if (child is Break) pieces.Add(null);
        }
        if (!pieces.OfType<string>().Any(piece => Islands(piece).Count > 0)) return 0;
        var marked = 0;
        OpenXmlElement anchor = run;
        var parts = new List<(Run Part, string? Piece)>();
        foreach (var piece in pieces)
        {
            var part = new Run(CloneProperties(run));
            if (piece is null) part.Append(new Break());
            else part.Append(new Text(piece) { Space = SpaceProcessingModeValues.Preserve });
            anchor.InsertAfterSelf(part);
            anchor = part;
            parts.Add((part, piece));
        }
        run.Remove();
        // Each line is split only after every line run is in place: Split replaces its run, so it must never be the anchor of the next line
        // (AI core step 2 fix: an equation on any line but the last threw "The parent of this element is null" during an Arabic export).
        foreach (var (part, piece) in parts)
            if (piece is not null) marked += Split(part, piece);
        return marked;
    }

    private static int Split(Run run, string text)
    {
        var islands = Islands(text);
        if (islands.Count == 0) return 0;
        var position = 0;
        OpenXmlElement anchor = run;
        void Add(string part, bool notation)
        {
            if (part.Length == 0) return;
            var piece = new Run(notation ? LeftToRightProperties(run) : CloneProperties(run));
            piece.Append(new Text(notation ? LeftToRightMark + part + LeftToRightMark : part) { Space = SpaceProcessingModeValues.Preserve });
            anchor.InsertAfterSelf(piece);
            anchor = piece;
        }
        foreach (var island in islands)
        {
            Add(text[position..island.Index], false);
            Add(island.Value, true);
            position = island.Index + island.Length;
        }
        Add(text[position..], false);
        run.Remove();
        return islands.Count;
    }

    private static RunProperties CloneProperties(Run run) => run.RunProperties?.CloneNode(true) as RunProperties ?? new RunProperties();

    private static RunProperties LeftToRightProperties(Run run)
    {
        var properties = CloneProperties(run);
        properties.RemoveAllChildren<RightToLeftText>();
        properties.RemoveAllChildren<Languages>();
        // Word's schema is ordered: the right-to-left switch goes before complex-script, emphasis and language settings; language near the end.
        var later = properties.ChildElements.FirstOrDefault(child => child is ComplexScript or Emphasis or Languages or EastAsianLayout or SpecVanish);
        var rtlOff = new RightToLeftText { Val = false };
        if (later is null) properties.Append(rtlOff); else properties.InsertBefore(rtlOff, later);
        var afterLanguage = properties.ChildElements.FirstOrDefault(child => child is EastAsianLayout or SpecVanish);
        var language = new Languages { Val = "en-US", Bidi = "ar-JO" };
        if (afterLanguage is null) properties.Append(language); else properties.InsertBefore(language, afterLanguage);
        return properties;
    }
}
