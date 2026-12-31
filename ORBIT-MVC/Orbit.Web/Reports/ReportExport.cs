using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using S = DocumentFormat.OpenXml.Spreadsheet;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Orbit.Web.Reports;

/// <summary>
/// Turns a finished report into files. It receives rows that already passed the access check and the chosen filters, and reads nothing itself.
/// Excel is written directly. PDF is a Word document converted by the same LibreOffice renderer as the lesson files, which shapes Arabic correctly.
/// </summary>
public static partial class ReportExport
{
    // Above these sizes the person is asked to narrow the filters. Nothing is ever cut without saying so.
    public const int MaxExcelRows = 20_000;
    public const int MaxPdfRows = 1_000;

    private const uint Plain = 0, Heading = 1, DateStyle = 2, PercentStyle = 3, Title = 4, Wrapped = 5;

    // ---- Excel ----------------------------------------------------------------------------------------------------------------------

    public static byte[] Excel(ReportResult report)
    {
        var (view, c) = (report.View, report.Context);
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook, true))
        {
            var workbook = document.AddWorkbookPart();
            workbook.Workbook = new S.Workbook();
            workbook.AddNewPart<WorkbookStylesPart>().Stylesheet = Styles();
            var sheets = workbook.Workbook.AppendChild(new S.Sheets());

            var data = new List<S.Row> { RowOf(view.Columns.Select(column => TextCell(column.Label, Heading))) };
            data.AddRange(report.AllRows.Select(row => RowOf(view.Columns.Select(column => ValueCell(row.Values.GetValueOrDefault(column.Key), column.Kind)))));
            AddSheet(workbook, sheets, c.T("البيانات", "Data"), data, view.Columns.Count, c.Arabic, freezeHeader: true);

            var summary = new List<S.Row> { RowOf([TextCell(view.Title, Title)]), RowOf([TextCell(view.Scope)]), RowOf([TextCell(Generated(report))]) };
            summary.AddRange(FilterLines(report).Select(line => RowOf([TextCell(line)])));
            summary.Add(new S.Row());
            summary.AddRange(view.Facts.Select(fact => RowOf([TextCell(fact.Label), ValueCell(fact.Value, fact.Kind), TextCell(fact.Note ?? "")])));
            summary.Add(new S.Row());
            summary.AddRange(view.Notes.Select(note => RowOf([TextCell(note)])));
            AddSheet(workbook, sheets, c.T("الملخص", "Summary"), summary, 3, c.Arabic, freezeHeader: false);

            // The chart numbers, so a chart can be drawn in Excel from the same figures as the page.
            if (view.Charts.Count > 0)
            {
                var charts = new List<S.Row>();
                foreach (var chart in view.Charts)
                {
                    charts.Add(RowOf([TextCell(chart.Title, Title)]));
                    charts.Add(RowOf([TextCell(chart.XLabel, Heading), .. chart.Series.Select(series => TextCell(chart.Unit.Length == 0 ? series.Name : $"{series.Name} ({chart.Unit})", Heading))]));
                    charts.AddRange(chart.Categories.Select((category, i) => RowOf([TextCell(category), .. chart.Series.Select(series => ValueCell(series.Values[i], ReportValueKind.Number))])));
                    charts.Add(new S.Row());
                }
                AddSheet(workbook, sheets, c.T("بيانات الرسوم", "Chart data"), charts, 4, c.Arabic, freezeHeader: false);
            }
            workbook.Workbook.Save();
        }
        return stream.ToArray();
    }

    private static void AddSheet(WorkbookPart workbook, S.Sheets sheets, string name, List<S.Row> rows, int columns, bool rightToLeft, bool freezeHeader, double width = 24D)
    {
        var part = workbook.AddNewPart<WorksheetPart>();
        var view = new S.SheetView { WorkbookViewId = 0U, RightToLeft = rightToLeft };
        if (freezeHeader) view.Append(new S.Pane { VerticalSplit = 1D, TopLeftCell = "A2", ActivePane = S.PaneValues.BottomLeft, State = S.PaneStateValues.Frozen });
        var sheet = new S.Worksheet(new S.SheetViews(view));
        if (columns > 0) sheet.Append(new S.Columns(new S.Column { Min = 1U, Max = (uint)columns, Width = width, CustomWidth = true }));
        sheet.Append(new S.SheetData(rows));
        part.Worksheet = sheet;
        sheets.Append(new S.Sheet { Id = workbook.GetIdOfPart(part), SheetId = (uint)sheets.Count() + 1, Name = name });
    }

    private static S.Row RowOf(IEnumerable<S.Cell> cells) => new(cells);

    /// <summary>An inline string is always text, so a name that starts with "=" is never run as a formula.</summary>
    private static S.Cell TextCell(string text, uint style = Plain) =>
        new(new S.InlineString(new S.Text(Clean(text)) { Space = SpaceProcessingModeValues.Preserve })) { DataType = S.CellValues.InlineString, StyleIndex = style };

    private static S.Cell ValueCell(object? value, ReportValueKind kind) => value switch
    {
        null => new S.Cell(),
        string text => TextCell(text),
        // Excel keeps a date as the number of days since 1899-12-30.
        DateOnly date => NumberCell(date.DayNumber - new DateOnly(1899, 12, 30).DayNumber, DateStyle),
        _ when kind == ReportValueKind.Percent => NumberCell(Convert.ToDecimal(value, CultureInfo.InvariantCulture) / 100m, PercentStyle),
        _ => NumberCell(Convert.ToDecimal(value, CultureInfo.InvariantCulture), Plain)
    };

    private static S.Cell NumberCell(decimal value, uint style) => new(new S.CellValue(value.ToString(CultureInfo.InvariantCulture))) { StyleIndex = style };

    /// <summary>Removes the few characters XML does not allow, so one odd character in a name cannot break the whole file.</summary>
    private static string Clean(string text)
    {
        var clean = new string(text.Where((ch, i) => XmlConvert.IsXmlChar(ch) || char.IsHighSurrogate(ch) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ||
            char.IsLowSurrogate(ch) && i > 0 && char.IsHighSurrogate(text[i - 1])).ToArray());
        return clean.Length <= 32_000 ? clean : clean[..32_000];
    }

    private static S.Stylesheet Styles() => new(
        new S.NumberingFormats(new S.NumberingFormat { NumberFormatId = 164U, FormatCode = "yyyy-mm-dd" }, new S.NumberingFormat { NumberFormatId = 165U, FormatCode = "0.0%" }) { Count = 2U },
        new S.Fonts(new S.Font(), new S.Font(new S.Bold()), new S.Font(new S.Bold(), new S.FontSize { Val = 14D })) { Count = 3U },
        new S.Fills(new S.Fill(new S.PatternFill { PatternType = S.PatternValues.None }), new S.Fill(new S.PatternFill { PatternType = S.PatternValues.Gray125 })) { Count = 2U },
        new S.Borders(new S.Border()) { Count = 1U },
        new S.CellStyleFormats(new S.CellFormat()) { Count = 1U },
        new S.CellFormats(new S.CellFormat(), new S.CellFormat { FontId = 1U, ApplyFont = true }, new S.CellFormat { NumberFormatId = 164U, ApplyNumberFormat = true },
            new S.CellFormat { NumberFormatId = 165U, ApplyNumberFormat = true }, new S.CellFormat { FontId = 2U, ApplyFont = true },
            new S.CellFormat(new S.Alignment { WrapText = true, Vertical = S.VerticalAlignmentValues.Top }) { ApplyAlignment = true }) { Count = 6U });

    // ---- Word, then PDF ---------------------------------------------------------------------------------------------------------------

    public static byte[] Word(ReportResult report)
    {
        var (view, c) = (report.View, report.Context);
        using var stream = new MemoryStream();
        using (var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document, true))
        {
            var main = document.AddMainDocumentPart();
            var body = new W.Body(Paragraph(view.Title, c.Arabic, 32, true), Paragraph(view.Scope, c.Arabic, 22, false), Paragraph(Generated(report), c.Arabic, 18, false));
            foreach (var line in FilterLines(report)) body.Append(Paragraph(line, c.Arabic, 18, false));
            if (view.Facts.Count > 0)
                body.Append(Table(c.Arabic, view.Facts.Select(f => f.Label).ToList(), [view.Facts.Select(f => Text(f.Value, f.Kind) + (f.Note is null ? "" : $" ({f.Note})")).ToList()]), Paragraph("", c.Arabic, 12, false));
            body.Append(report.AllRows.Count == 0
                ? Paragraph(view.Availability == ReportAvailability.NotRecorded ? c.T("لا توجد بيانات مسجلة لهذا التقرير.", "No data is recorded for this report.") : c.T("لا توجد نتائج لهذه الخيارات.", "No results for these filters."), c.Arabic, 22, false)
                : Table(c.Arabic, view.Columns.Select(column => column.Label).ToList(), report.AllRows.Select(row => view.Columns.Select(column => Text(row.Values.GetValueOrDefault(column.Key), column.Kind)).ToList())));
            body.Append(Paragraph("", c.Arabic, 12, false));
            foreach (var note in view.Notes) body.Append(Paragraph(note, c.Arabic, 18, false));

            body.Append(PageOf(main, c.Arabic));
            main.Document = new W.Document(body);
            main.Document.Save();
        }
        return stream.ToArray();
    }

    /// <summary>A4 landscape, because most reports have many columns, with the page number below.</summary>
    private static W.SectionProperties PageOf(MainDocumentPart main, bool rightToLeft)
    {
        var footer = main.AddNewPart<FooterPart>();
        var pageNumber = new W.SimpleField(new W.Run(new W.Text("1"))) { Instruction = " PAGE " };
        footer.Footer = new W.Footer(new W.Paragraph(new W.ParagraphProperties(new W.Justification { Val = W.JustificationValues.Center }), pageNumber));
        var page = new W.SectionProperties(new W.FooterReference { Type = W.HeaderFooterValues.Default, Id = main.GetIdOfPart(footer) },
            new W.PageSize { Width = 16838U, Height = 11906U, Orient = W.PageOrientationValues.Landscape },
            new W.PageMargin { Top = 850, Bottom = 850, Left = 850U, Right = 850U, Header = 450U, Footer = 450U, Gutter = 0U });
        if (rightToLeft) page.Append(new W.BiDi());
        return page;
    }

    // A name in the other language: letters of it, with spaces, hyphens and numbers between them, and a number at its end such as "Unit 3". A percentage is no part of a name.
    private const string InsideName = @"(?:[\p{M}\p{Nd} \-_'.&/]*{0})*(?: ?\p{Nd}+(?![\p{Nd}.,%]))?";
    private static readonly Regex ArabicName = new(@"[\p{IsArabic}-[\P{L}]]" + InsideName.Replace("{0}", @"[\p{IsArabic}-[\P{L}]]\p{M}*"));
    private static readonly Regex Marks = new("([\u200E\u200F])");
    private static readonly Regex IsoDate = new(@"\d{4}-\d{2}-\d{2}(?: \d{2}:\d{2})?");
    private static readonly Regex LatinName = new("[A-Za-z]" + InsideName.Replace("{0}", "[A-Za-z]"));

    /// <summary>
    /// Keeps the figures after a name of the other language in their place. A number takes the direction of the word before it, so "(12.5%, 1 of 8)" after an Arabic name
    /// in an English sentence was shown in reverse. The invisible mark after the name (left-to-right or right-to-left) ends its direction there.
    /// </summary>
    internal static string InOrder(string text, bool rightToLeft)
    {
        var mark = rightToLeft ? '\u200F' : '\u200E';
        var named = (rightToLeft ? LatinName : ArabicName).Replace(text, name => $"{mark}{name.Value}{mark}");
        // After Arabic letters the parts of 2026-12-29 were shown as 29-12-2026.
        return rightToLeft ? IsoDate.Replace(named, date => $"\u200E{date.Value}\u200F") : named;
    }

    private static W.Paragraph Paragraph(string text, bool rightToLeft, int halfPoints, bool bold, string? color = null)
    {
        var properties = new W.ParagraphProperties();
        if (rightToLeft) properties.Append(new W.BiDi());
        properties.Append(new W.SpacingBetweenLines { Before = "0", After = "60" });
        // The order of these elements is fixed by the Word format: font, bold, colour, size, direction.
        var run = new W.RunProperties(new W.RunFonts { Ascii = "Arial", HighAnsi = "Arial", ComplexScript = "Arial" });
        if (bold) run.Append(new W.Bold(), new W.BoldComplexScript());
        if (color is not null) run.Append(new W.Color { Val = color });
        run.Append(new W.FontSize { Val = halfPoints.ToString(CultureInfo.InvariantCulture) }, new W.FontSizeComplexScript { Val = halfPoints.ToString(CultureInfo.InvariantCulture) });
        if (rightToLeft) run.Append(new W.RightToLeftText());
        var line = new W.Run(run);
        // The marks are symbols of their own, so the text in the file stays exactly the text of the page.
        foreach (var part in Marks.Split(InOrder(Clean(text), rightToLeft)))
            if (part is "\u200E" or "\u200F") line.Append(new W.SymbolChar { Font = "Arial", Char = ((int)part[0]).ToString("X4", CultureInfo.InvariantCulture) });
            else if (part.Length > 0) line.Append(new W.Text(part) { Space = SpaceProcessingModeValues.Preserve });
        return new W.Paragraph(properties, line);
    }

    private static W.Table Table(bool rightToLeft, IReadOnlyList<string> headings, IEnumerable<IReadOnlyList<string>> rows, string? headingFill = null)
    {
        static T Border<T>() where T : W.BorderType, new() => new() { Val = W.BorderValues.Single, Size = 4U, Color = Orbit.Web.Ai.TeacherStudio.PresentationEngine.Theme.OrbitDeckTheme.PrintBorder };
        var properties = new W.TableProperties();
        if (rightToLeft) properties.Append(new W.BiDiVisual());
        properties.Append(new W.TableWidth { Width = "5000", Type = W.TableWidthUnitValues.Pct },
            new W.TableBorders(Border<W.TopBorder>(), Border<W.LeftBorder>(), Border<W.BottomBorder>(), Border<W.RightBorder>(), Border<W.InsideHorizontalBorder>(), Border<W.InsideVerticalBorder>()));
        // 15138 is the page width without its margins, in twentieths of a point.
        var width = (15138 / headings.Count).ToString(CultureInfo.InvariantCulture);
        // 8 points, or 6.5 for a very wide table, so that a date or a word is not split over two lines.
        var size = headings.Count > 12 ? 13 : 16;
        var table = new W.Table(properties, new W.TableGrid(headings.Select(_ => new W.GridColumn { Width = width })));
        W.TableRow Line(IReadOnlyList<string> cells, bool heading)
        {
            var row = new W.TableRow(new W.TableRowProperties(new W.CantSplit()));
            // The heading row is repeated on every page.
            if (heading) row.TableRowProperties!.Append(new W.TableHeader());
            foreach (var cell in cells)
            {
                var look = new W.TableCellProperties(new W.TableCellWidth { Width = width, Type = W.TableWidthUnitValues.Dxa });
                if (heading && headingFill is not null) look.Append(new W.Shading { Val = W.ShadingPatternValues.Clear, Color = "auto", Fill = headingFill });
                row.Append(new W.TableCell(look, Paragraph(cell, rightToLeft, size, heading)));
            }
            return row;
        }
        table.Append(Line(headings, true));
        foreach (var row in rows) table.Append(Line(row, false));
        return table;
    }

    // ---- Shared wording ---------------------------------------------------------------------------------------------------------------

    public static string Text(object? value, ReportValueKind kind) => value switch
    {
        null => "-",
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        string text => text,
        _ => Convert.ToDecimal(value, CultureInfo.InvariantCulture).ToString("0.##", CultureInfo.InvariantCulture) + (kind == ReportValueKind.Percent ? "%" : "")
    };

    private static string Generated(ReportResult report)
    {
        var c = report.Context;
        return c.T("تاريخ الإنشاء: ", "Created: ") + ReportContext.LocalDate(report.View.GeneratedAt).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) +
            c.T($" · عدد السجلات: {report.AllRows.Count}", $" · Records: {report.AllRows.Count}");
    }

    /// <summary>The filters that were used, by name, so a printed report explains itself.</summary>
    private static IEnumerable<string> FilterLines(ReportResult report)
    {
        var c = report.Context;
        foreach (var filter in report.View.Filters.Where(f => !string.IsNullOrEmpty(f.Value) && f.Type is not (ReportFilterType.School or ReportFilterType.Year)))
        {
            var label = filter.Name switch
            {
                "search" => c.T("بحث", "Search"), "from" => c.T("من", "From"), "to" => c.T("إلى", "To"), "grade" => c.T("الصف", "Grade"), "section" => c.T("الشعبة", "Class"),
                "subject" => c.T("المادة", "Subject"), "teacher" => c.T("المعلم", "Teacher"), "student" => c.T("الطالب", "Student"),
                "role" => c.T("الدور", "Role"), "plan" => c.T("الباقة", "Plan"), "provider" => c.T("طريقة الدفع", "Payment provider"), "category" => c.T("النوع", "Category"), _ => c.T("الحالة", "Status")
            };
            yield return $"{label}: {(filter.Options.Count == 0 ? filter.Value : filter.Options.FirstOrDefault(o => o.Value.Equals(filter.Value, StringComparison.OrdinalIgnoreCase))?.Label ?? "-")}";
        }
    }
}
