using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// Keeps the exported official preparation, with its signatures, on one page. The form's rows grow with their text, so a long preparation used
/// to push the signature line to a second page.
///
/// Only the text ORBIT writes into the form's fields changes, step by step until the page is full: first the line spacing the form itself uses
/// in its upper table, then a smaller font. Tables, columns, row heights, labels, margins and the signature line stay as the Ministry's template has them.
///
/// The height is ESTIMATED from the document (column widths, average letter widths, line heights and minimum row heights) because the server has
/// no Word. The estimate is on the safe side and keeps <see cref="SafetyPoints"/> free.
/// </summary>
public static class PreparationPageFit
{
    private const double TwipsPerPoint = 20, SafetyPoints = 18;
    /// <summary>Font sizes in half points: from the form's own 12 pt down to 8 pt, the smallest that is still readable on paper.</summary>
    private const int Largest = 24, Smallest = 16;
    /// <summary>The form's own line spacing in its upper table (0.8 of a line), in Word's unit of 1/240 line.</summary>
    private const int FormLineSpacing = 192;

    /// <summary>Makes the written text smaller only when it is needed. False: it does not fit even at the smallest size.</summary>
    public static bool Apply(Document document)
    {
        if (document.Body is not { } body) return true;
        var available = Available(body);
        if (Height(body) <= available) return true;
        var controls = body.Descendants<SdtElement>().ToList();
        foreach (var paragraph in controls.OfType<SdtCell>().SelectMany(x => x.Descendants<Paragraph>())) Tighten(paragraph);
        var runs = controls.SelectMany(x => x.Descendants<Run>()).Distinct().ToList();
        for (var size = Largest; size >= Smallest; size--)
        {
            foreach (var run in runs) Shrink(run, size);
            if (Height(body) <= available) return true;
        }
        return false;
    }

    /// <summary>Whether an exported form stays on one page, by the same estimate.</summary>
    public static bool FitsOnePage(byte[] docx)
    {
        using var stream = new MemoryStream(docx, writable: false);
        using var document = WordprocessingDocument.Open(stream, false);
        return document.MainDocumentPart?.Document?.Body is not { } body || Height(body) <= Available(body);
    }

    private static double Available(Body body)
    {
        var section = body.Elements<SectionProperties>().LastOrDefault();
        var page = section?.GetFirstChild<PageSize>()?.Height?.Value ?? 11906;
        var margin = section?.GetFirstChild<PageMargin>();
        return (page - (margin?.Top?.Value ?? 0) - (margin?.Bottom?.Value ?? 0)) / TwipsPerPoint - SafetyPoints;
    }

    private static double PageWidth(Body body)
    {
        var section = body.Elements<SectionProperties>().LastOrDefault();
        var margin = section?.GetFirstChild<PageMargin>();
        return ((section?.GetFirstChild<PageSize>()?.Width?.Value ?? 16838u) - (margin?.Left?.Value ?? 0u) - (double)(margin?.Right?.Value ?? 0u)) / TwipsPerPoint;
    }

    /// <summary>The estimated height of the whole document in points.</summary>
    public static double Height(Body body)
    {
        var width = PageWidth(body);
        return body.ChildElements.Sum(x => x switch
        {
            Table table => Height(table),
            // Outside a table Word leaves the document's default 8 pt after a paragraph.
            Paragraph paragraph => Height(paragraph, width) + (paragraph.ParagraphProperties?.SpacingBetweenLines?.After?.Value == "0" ? 0 : 8),
            _ => 0
        });
    }

    private static double Height(Table table)
    {
        var rows = new List<double>();
        // Cells merged over several rows, by their first column: where they start and how high their text is.
        var merged = new Dictionary<int, (int Row, double Height)>();
        void Close(int column)
        {
            if (!merged.Remove(column, out var cell)) return;
            var missing = cell.Height - rows.Skip(cell.Row).Sum();
            if (missing > 0) rows[^1] += missing;
        }
        foreach (var row in table.Elements<TableRow>())
        {
            double height = (row.TableRowProperties?.GetFirstChild<TableRowHeight>()?.Val?.Value ?? 0) / TwipsPerPoint;
            var column = 0;
            foreach (var cell in row.ChildElements.SelectMany(x => x is SdtCell control ? control.SdtContentCell?.Elements<TableCell>() ?? [] : x is TableCell own ? [own] : []))
            {
                var properties = cell.TableCellProperties;
                var text = cell.Descendants<Paragraph>().Sum(x => Height(x, Width(cell)));
                var starts = properties?.VerticalMerge?.Val?.Value == MergedCellValues.Restart;
                // A merged cell above ends where the same column has a cell of its own again.
                if (starts || properties?.VerticalMerge is null) Close(column);
                if (starts) merged[column] = (rows.Count, text);
                else if (properties?.VerticalMerge is null) height = Math.Max(height, text);
                column += properties?.GridSpan?.Val?.Value ?? 1;
            }
            rows.Add(height + 0.5);
        }
        foreach (var column in merged.Keys.ToList()) Close(column);
        return rows.Sum();
    }

    /// <summary>The width a cell has for its text, in points, without its side margins.</summary>
    private static double Width(TableCell cell)
    {
        static double Twips(string? value, double other) => double.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var number) ? number : other;
        var properties = cell.TableCellProperties;
        var margin = properties?.TableCellMargin;
        return Math.Max(10, (Twips(properties?.TableCellWidth?.Width?.Value, 2000) - Twips(margin?.LeftMargin?.Width?.Value, 108) - Twips(margin?.RightMargin?.Width?.Value, 108)) / TwipsPerPoint);
    }

    private static double Height(Paragraph paragraph, double width)
    {
        // One paragraph holds several lines, separated by breaks.
        double line = 0, tallest = 0;
        var lines = 1;
        foreach (var run in paragraph.Descendants<Run>())
        {
            var size = Size(run.RunProperties?.FontSizeComplexScript?.Val?.Value, run.RunProperties?.FontSize?.Val?.Value, run.RunProperties?.RightToLeftText is not null);
            if (run.InnerText.Length > 0) tallest = Math.Max(tallest, size * LineFactor(run.RunProperties?.RunFonts, run.RunProperties?.RightToLeftText is not null));
            foreach (var child in run.ChildElements)
            {
                if (child is Break) { lines++; line = 0; continue; }
                foreach (var letter in (child as Text)?.Text ?? "") line += size * LetterWidth(letter);
                // Words are not split, so a line is never quite full.
                while (line > width * 0.95) { lines++; line -= width * 0.95; }
            }
        }
        if (tallest == 0)
        {
            var mark = paragraph.ParagraphProperties?.ParagraphMarkRunProperties;
            var rtl = mark?.GetFirstChild<RightToLeftText>() is not null;
            tallest = Size(mark?.GetFirstChild<FontSizeComplexScript>()?.Val?.Value, mark?.GetFirstChild<FontSize>()?.Val?.Value, rtl) * LineFactor(mark?.GetFirstChild<RunFonts>(), rtl);
        }
        var spacing = double.TryParse(paragraph.ParagraphProperties?.SpacingBetweenLines?.Line?.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value / 240 : 1;
        return lines * tallest * spacing;
    }

    /// <summary>Points. Word uses the second size for right-to-left text; the default of the form's document is 11 pt.</summary>
    private static double Size(string? complex, string? plain, bool rightToLeft) =>
        double.TryParse(rightToLeft ? complex ?? plain : plain ?? complex, NumberStyles.Any, CultureInfo.InvariantCulture, out var half) ? half / 2 : 11;

    // Measured from the fonts themselves (bold): Traditional Arabic has very high lines, Times New Roman and similar fonts do not.
    private static double LineFactor(RunFonts? fonts, bool rightToLeft) =>
        (rightToLeft ? fonts?.ComplexScript?.Value : fonts?.Ascii?.Value)?.Contains("Arabic", StringComparison.OrdinalIgnoreCase) == true ? 1.54 : 1.2;

    private static double LetterWidth(char letter) => CharUnicodeInfo.GetUnicodeCategory(letter) switch
    {
        UnicodeCategory.NonSpacingMark or UnicodeCategory.Format => 0,
        UnicodeCategory.SpaceSeparator => 0.25,
        _ => letter is >= '\u0600' and <= '\u06FF' ? 0.33 : char.IsUpper(letter) ? 0.68 : 0.49
    };

    private static void Tighten(Paragraph paragraph)
    {
        var properties = paragraph.ParagraphProperties ??= new ParagraphProperties();
        var spacing = properties.SpacingBetweenLines ??= new SpacingBetweenLines();
        if (spacing.Line is not null) return;
        spacing.Line = FormLineSpacing.ToString(CultureInfo.InvariantCulture);
        spacing.LineRule = LineSpacingRuleValues.Auto;
    }

    /// <summary>Never makes text larger.</summary>
    private static void Shrink(Run run, int halfPoints)
    {
        var properties = run.RunProperties ??= new RunProperties();
        string Smaller(string? value) => (int.TryParse(value, out var current) ? Math.Min(current, halfPoints) : Math.Min(22, halfPoints)).ToString(CultureInfo.InvariantCulture);
        properties.FontSize = new FontSize { Val = Smaller(properties.FontSize?.Val?.Value) };
        properties.FontSizeComplexScript = new FontSizeComplexScript { Val = Smaller(properties.FontSizeComplexScript?.Val?.Value) };
    }
}
