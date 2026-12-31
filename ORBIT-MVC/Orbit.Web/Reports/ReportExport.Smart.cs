using System.Buffers.Binary;
using System.Globalization;
using System.Security;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Theme;
using Orbit.Web.Reports.Analysis.Smart;
using D = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using Pic = DocumentFormat.OpenXml.Drawing.Pictures;
using S = DocumentFormat.OpenXml.Spreadsheet;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Orbit.Web.Reports;

/// <summary>
/// The files of an AI report. They are made from the same finished <see cref="SmartReport"/> as the page and calculate nothing, so a file and the page always
/// show the same figures. The language of the report decides the direction, also when the site is used in the other language.
/// </summary>
public static partial class ReportExport
{
    private static string Say(SmartReport r, string arabic, string english) => r.Arabic ? arabic : english;
    private static string Created(SmartReport r) => ReportContext.Local(r.GeneratedAt).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>What a reader needs to know before the figures: whose report it is, from when, and which records count.</summary>
    private static IEnumerable<SmartLine> About(SmartReport r) =>
    [
        new(Say(r, "المدرسة", "School"), r.School), new(Say(r, "تاريخ الإنشاء", "Created"), Created(r)), new(Say(r, "الطلب", "Request"), r.Request), new(Say(r, "الفترة", "Period"), r.Period),
        .. r.Filters, new(Say(r, "البيانات المستخدمة", "Data used"), r.Coverage)
    ];

    /// <summary>The written parts with their headings. Facts, interpretation and suggestions never share a heading.</summary>
    private static IEnumerable<(string Heading, IReadOnlyList<SmartStatement> Items)> Parts(SmartReport r) => new (string, IReadOnlyList<SmartStatement>)[]
    {
        (Say(r, "أبرز النتائج", "Key findings"), r.Narrative.Findings), (Say(r, "أنماط ملاحظة (تفسير)", "Patterns (interpretation)"), r.Narrative.Patterns),
        (Say(r, "ما يحتاج إلى انتباه", "Needs attention"), r.Narrative.Attention), (Say(r, "توصيات للمراجعة", "Recommendations to consider"), r.Narrative.Recommendations)
    }.Where(p => p.Item2.Count > 0);

    /// <summary>A percentage with the numbers behind it, as on the page: 28% (7 / 25).</summary>
    private static string Cell(ReportRow row, ReportColumn column)
    {
        var value = row.Values.GetValueOrDefault(column.Key);
        return Text(value, column.Kind) + (value is not null && column is { CountColumn: { } count, TotalColumn: { } total } ? $" ({Text(row.Values.GetValueOrDefault(count), ReportValueKind.Number)} / {Text(row.Values.GetValueOrDefault(total), ReportValueKind.Number)})" : "");
    }

    // ---- Excel ----------------------------------------------------------------------------------------------------------------------

    public static byte[] Excel(SmartReport r)
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook, true))
        {
            var workbook = document.AddWorkbookPart();
            workbook.Workbook = new S.Workbook();
            workbook.AddNewPart<WorkbookStylesPart>().Stylesheet = Styles();
            var sheets = workbook.Workbook.AppendChild(new S.Sheets());
            S.Row Line(string label, string text) => RowOf([TextCell(label, Heading), TextCell(text, Wrapped)]);

            var summary = new List<S.Row> { RowOf([TextCell(r.Title, Title)]) };
            summary.AddRange(About(r).Select(line => Line(line.Label, line.Value)));
            summary.Add(new S.Row());
            summary.Add(Line(Say(r, "الملخص التنفيذي", "Executive summary"), r.Narrative.Summary));
            foreach (var (heading, items) in Parts(r)) summary.AddRange(items.Select((item, i) => Line(i == 0 ? heading : "", item.Text)));
            if (r.Narrative.Message.Length > 0) summary.Add(Line(Say(r, "مصدر النص", "About this text"), r.Narrative.Message));
            summary.Add(new S.Row());
            summary.AddRange(r.Limitations.Select((text, i) => Line(i == 0 ? Say(r, "حدود التقرير", "Limitations") : "", text)));
            AddSheet(workbook, sheets, Say(r, "الملخص", "Summary"), summary, 2, r.Arabic, freezeHeader: false, width: 60D);

            if (r.Facts.Count > 0)
            {
                var facts = new List<S.Row> { RowOf(new[] { Say(r, "المؤشر", "Figure"), Say(r, "القيمة", "Value"), Say(r, "الفترة السابقة", "Previous period"), Say(r, "ملاحظة", "Note") }.Select(x => TextCell(x, Heading))) };
                facts.AddRange(r.Facts.Select(f => RowOf([TextCell(f.Label), ValueCell(f.Value, f.Kind), ValueCell(f.Previous, f.Kind), TextCell(f.Note ?? "", Wrapped)])));
                AddSheet(workbook, sheets, Say(r, "المؤشرات", "Figures"), facts, 4, r.Arabic, freezeHeader: true);
            }
            foreach (var (table, i) in r.Tables.Select((t, i) => (t, i)))
            {
                var columns = WithCounts(r, table.Columns).ToList();
                var rows = new List<S.Row> { RowOf(columns.Select(c => TextCell(c.Label, Heading))) };
                rows.AddRange(table.Rows.Select(row => RowOf(columns.Select(c => ValueCell(row.Values.GetValueOrDefault(c.Key), c.Kind)))));
                if (table.Notes.Count > 0) { rows.Add(new S.Row()); rows.AddRange(table.Notes.Select(note => RowOf([TextCell(note)]))); }
                AddSheet(workbook, sheets, SheetName(i + 1, table.Title), rows, columns.Count, r.Arabic, freezeHeader: true);
            }
            var meaning = new List<S.Row> { RowOf([TextCell(Say(r, "المقياس", "Measure"), Heading), TextCell(Say(r, "التعريف", "Definition"), Heading)]) };
            meaning.AddRange(r.Definitions.Select(d => Line(d.Label, d.Value)));
            meaning.AddRange(r.Sources.Select((source, i) => Line(i == 0 ? Say(r, "مصادر البيانات", "Data sources") : "", source)));
            AddSheet(workbook, sheets, Say(r, "التعريفات والمصادر", "Definitions and sources"), meaning, 2, r.Arabic, freezeHeader: true, width: 60D);
            workbook.Workbook.Save();
        }
        return stream.ToArray();
    }

    /// <summary>In Excel the two numbers behind a percentage get their own columns, so that they can be used in formulas.</summary>
    private static IEnumerable<ReportColumn> WithCounts(SmartReport r, IReadOnlyList<ReportColumn> columns)
    {
        foreach (var column in columns)
        {
            yield return column;
            if (column is not { CountColumn: { } count, TotalColumn: { } total }) continue;
            if (columns.All(c => c.Key != count)) yield return new(count, column.Label + Say(r, " - العدد", " - count"), ReportValueKind.Number);
            if (columns.All(c => c.Key != total)) yield return new(total, column.Label + Say(r, " - من أصل", " - out of"), ReportValueKind.Number);
        }
    }

    /// <summary>Excel allows 31 characters and not all of them. The number keeps two similar titles apart.</summary>
    private static string SheetName(int number, string title)
    {
        var name = $"{number} {new string(title.Where(ch => !"[]:*?/\\'".Contains(ch) && !char.IsControl(ch)).ToArray())}";
        return (name.Length <= 31 ? name : name[..31]).TrimEnd();
    }

    // ---- Word, then PDF ---------------------------------------------------------------------------------------------------------------

    /// <param name="logo">The logo of ORBIT as a PNG, or null to leave it out.</param>
    public static byte[] Word(SmartReport r, byte[]? logo)
    {
        using var stream = new MemoryStream();
        using (var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document, true))
        {
            var main = document.AddMainDocumentPart();
            var body = new W.Body();
            W.Paragraph Plain(string text) => Paragraph(text, r.Arabic, 20, false);
            W.Paragraph Head(string text)
            {
                var line = Paragraph(text, r.Arabic, 26, true, OrbitDeckTheme.Primary);
                // A heading never stands alone at the end of a page.
                line.ParagraphProperties!.PrependChild(new W.KeepNext());
                line.ParagraphProperties.SpacingBetweenLines!.Before = "240";
                return line;
            }
            if (logo is not null) body.Append(Logo(main, logo, r.Arabic));
            body.Append(Paragraph(r.Title, r.Arabic, 36, true, OrbitDeckTheme.Navy));
            body.Append(About(r).Select(line => Paragraph($"{line.Label}: {line.Value}", r.Arabic, 18, false)));

            body.Append(Head(Say(r, "الملخص التنفيذي", "Executive summary")), Plain(r.Narrative.Summary));
            if (r.Narrative.Message.Length > 0) body.Append(Paragraph(r.Narrative.Message, r.Arabic, 16, false, OrbitDeckTheme.Slate));
            foreach (var (heading, items) in Parts(r)) { body.Append(Head(heading)); body.Append(items.Select(item => Plain("• " + item.Text))); }
            // Six figures in a row stay readable.
            if (r.Facts.Count > 0) body.Append(Head(Say(r, "المؤشرات", "Figures")));
            foreach (var row in r.Facts.Chunk(6))
                body.Append(Table(r.Arabic, row.Select(f => f.Label).ToList(), [row.Select(f => Text(f.Value, f.Kind) + (f.Previous is null ? "" : Say(r, $" (السابق: {Text(f.Previous, f.Kind)})", $" (previous: {Text(f.Previous, f.Kind)})")) + (f.Note is null ? "" : $" ({f.Note})")).ToList()], OrbitDeckTheme.Surface2), Paragraph("", r.Arabic, 8, false));

            foreach (var table in r.Tables)
            {
                body.Append(Head(table.Title));
                foreach (var chart in table.Charts.Where(c => c.Series.Any(s => s.Values.Any(v => v is not null)))) body.Append(Chart(main, chart, r.Arabic));
                body.Append(table.Rows.Count == 0 ? Plain(Say(r, "لا توجد نتائج.", "No results."))
                    : Table(r.Arabic, table.Columns.Select(c => c.Label).ToList(), table.Rows.Select(row => table.Columns.Select(c => Cell(row, c)).ToList()), OrbitDeckTheme.Surface2));
                body.Append(table.Notes.Select(note => Paragraph(note, r.Arabic, 16, false, OrbitDeckTheme.Slate)));
            }
            body.Append(Head(Say(r, "التعريفات والمصادر والحدود", "Definitions, sources and limitations")));
            body.Append(r.Definitions.Select(d => Paragraph($"{d.Label}: {d.Value}", r.Arabic, 18, false)));
            body.Append(r.Sources.Concat(r.Limitations).Select(text => Paragraph("• " + text, r.Arabic, 18, false)));
            body.Append(PageOf(main, r.Arabic));
            main.Document = new W.Document(body);
            main.Document.Save();
        }
        return stream.ToArray();
    }

    private const long Centimetre = 360_000;
    private static W.Paragraph Drawing(OpenXmlElement graphic, string kind, long width, long height, uint id, string description, bool rightToLeft)
    {
        var properties = new W.ParagraphProperties();
        if (rightToLeft) properties.Append(new W.BiDi());
        return new W.Paragraph(properties, new W.Run(new W.Drawing(new DW.Inline(new DW.Extent { Cx = width, Cy = height }, new DW.DocProperties { Id = id, Name = $"drawing-{id}", Description = Clean(description) },
            new D.Graphic(new D.GraphicData(graphic) { Uri = kind })))));
    }

    private static W.Paragraph Logo(MainDocumentPart main, byte[] png, bool rightToLeft)
    {
        var part = main.AddImagePart(ImagePartType.Png);
        using (var stream = new MemoryStream(png)) part.FeedData(stream);
        // A PNG names its width and height at a fixed place, so the logo is never stretched.
        var (width, height) = (BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16)), BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20)));
        var (cx, cy) = (Centimetre * 4, Centimetre * 4 * height / width);
        var picture = new Pic.Picture(new Pic.NonVisualPictureProperties(new Pic.NonVisualDrawingProperties { Id = 1U, Name = "ORBIT" }, new Pic.NonVisualPictureDrawingProperties()),
            new Pic.BlipFill(new D.Blip { Embed = main.GetIdOfPart(part) }, new D.Stretch(new D.FillRectangle())),
            new Pic.ShapeProperties(new D.Transform2D(new D.Offset { X = 0, Y = 0 }, new D.Extents { Cx = cx, Cy = cy }), new D.PresetGeometry(new D.AdjustValueList()) { Preset = D.ShapeTypeValues.Rectangle }));
        return Drawing(picture, "http://schemas.openxmlformats.org/drawingml/2006/picture", cx, cy, 1, "ORBIT", rightToLeft);
    }

    /// <summary>A bar or line chart from the numbers of the page. An empty value stays empty and never becomes a bar of zero.</summary>
    private static W.Paragraph Chart(MainDocumentPart main, ReportChart chart, bool rightToLeft)
    {
        static string X(string text) => SecurityElement.Escape(Clean(text)) ?? "";
        var line = chart.Type == "line";
        string[] colours = [OrbitDeckTheme.Primary, OrbitDeckTheme.Accent, OrbitDeckTheme.Navy, OrbitDeckTheme.Slate];
        var font = $"<c:txPr><a:bodyPr/><a:p><a:pPr><a:defRPr sz=\"900\"><a:latin typeface=\"Arial\"/><a:cs typeface=\"Arial\"/></a:defRPr></a:pPr><a:endParaRPr lang=\"{(rightToLeft ? "ar" : "en")}\"/></a:p></c:txPr>";
        var series = new StringBuilder();
        foreach (var (s, i) in chart.Series.Select((s, i) => (s, i)))
        {
            var colour = $"<a:solidFill><a:srgbClr val=\"{colours[i % colours.Length]}\"/></a:solidFill>";
            series.Append($"<c:ser><c:idx val=\"{i}\"/><c:order val=\"{i}\"/><c:tx><c:strRef><c:f>s{i}</c:f><c:strCache><c:ptCount val=\"1\"/><c:pt idx=\"0\"><c:v>{X(s.Name)}</c:v></c:pt></c:strCache></c:strRef></c:tx>")
                .Append(line ? $"<c:spPr><a:ln w=\"28575\">{colour}</a:ln></c:spPr><c:marker><c:symbol val=\"circle\"/><c:size val=\"6\"/><c:spPr>{colour}</c:spPr></c:marker>" : $"<c:spPr>{colour}</c:spPr><c:invertIfNegative val=\"0\"/>")
                .Append("<c:dLbls><c:showLegendKey val=\"0\"/><c:showVal val=\"1\"/><c:showCatName val=\"0\"/><c:showSerName val=\"0\"/><c:showPercent val=\"0\"/><c:showBubbleSize val=\"0\"/></c:dLbls>")
                .Append($"<c:cat><c:strRef><c:f>c</c:f><c:strCache><c:ptCount val=\"{chart.Categories.Count}\"/>").AppendJoin("", chart.Categories.Select((name, n) => $"<c:pt idx=\"{n}\"><c:v>{X(name)}</c:v></c:pt>"))
                .Append($"</c:strCache></c:strRef></c:cat><c:val><c:numRef><c:f>v{i}</c:f><c:numCache><c:formatCode>General</c:formatCode><c:ptCount val=\"{s.Values.Count}\"/>")
                .AppendJoin("", s.Values.Select((v, n) => v is null ? "" : $"<c:pt idx=\"{n}\"><c:v>{v.Value.ToString(CultureInfo.InvariantCulture)}</c:v></c:pt>"))
                .Append("</c:numCache></c:numRef></c:val>").Append(line ? "<c:smooth val=\"0\"/>" : "").Append("</c:ser>");
        }
        var plot = line ? $"<c:lineChart><c:grouping val=\"standard\"/><c:varyColors val=\"0\"/>{series}<c:marker val=\"1\"/><c:axId val=\"1\"/><c:axId val=\"2\"/></c:lineChart>"
            : $"<c:barChart><c:barDir val=\"col\"/><c:grouping val=\"clustered\"/><c:varyColors val=\"0\"/>{series}<c:gapWidth val=\"70\"/><c:axId val=\"1\"/><c:axId val=\"2\"/></c:barChart>";
        var top = chart.Unit == "%" && chart.Series.All(s => s.Values.All(v => v is null or <= 100)) ? "<c:max val=\"100\"/>" : "";
        var xml = $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <c:chartSpace xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"><c:roundedCorners val="0"/><c:chart><c:autoTitleDeleted val="1"/><c:plotArea><c:layout/>{plot}
            <c:catAx><c:axId val="1"/><c:scaling><c:orientation val="{(rightToLeft ? "maxMin" : "minMax")}"/></c:scaling><c:delete val="0"/><c:axPos val="b"/><c:majorTickMark val="none"/><c:minorTickMark val="none"/><c:tickLblPos val="low"/>{font}<c:crossAx val="2"/><c:crosses val="autoZero"/></c:catAx>
            <c:valAx><c:axId val="2"/><c:scaling><c:orientation val="minMax"/>{top}<c:min val="0"/></c:scaling><c:delete val="0"/><c:axPos val="{(rightToLeft ? "r" : "l")}"/><c:majorGridlines><c:spPr><a:ln w="6350"><a:solidFill><a:srgbClr val="{OrbitDeckTheme.Border}"/></a:solidFill></a:ln></c:spPr></c:majorGridlines><c:numFmt formatCode="General" sourceLinked="0"/><c:majorTickMark val="none"/><c:minorTickMark val="none"/><c:tickLblPos val="nextTo"/>{font}<c:crossAx val="1"/><c:crosses val="autoZero"/></c:valAx>
            </c:plotArea><c:legend><c:legendPos val="b"/><c:overlay val="0"/>{font}</c:legend><c:plotVisOnly val="1"/><c:dispBlanksAs val="gap"/></c:chart></c:chartSpace>
            """;
        var part = main.AddNewPart<ChartPart>();
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml))) part.FeedData(stream);
        var id = (uint)main.ChartParts.Count() + 1;
        return Drawing(new D.Charts.ChartReference { Id = main.GetIdOfPart(part) }, "http://schemas.openxmlformats.org/drawingml/2006/chart", Centimetre * 25, Centimetre * 7, id, chart.Title, rightToLeft);
    }
}
