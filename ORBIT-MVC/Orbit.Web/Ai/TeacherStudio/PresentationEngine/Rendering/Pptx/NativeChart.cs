using System.Globalization;
using System.Security;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using D = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;
using S = DocumentFormat.OpenXml.Spreadsheet;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Theme;

namespace Orbit.Web.Ai.TeacherStudio.PresentationEngine.Rendering.Pptx;

/// <summary>A real PowerPoint line chart with its own small workbook, so the teacher can edit its data ("Edit data" in PowerPoint).</summary>
internal static class NativeChart
{
    public static P.GraphicFrame Add(SlidePart slide, ChartContent chart, long x, long y, long w, long h, bool rtl)
    {
        var part = slide.AddNewPart<ChartPart>();
        var workbook = part.AddEmbeddedPackagePart("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        using (var data = new MemoryStream(Workbook(chart))) workbook.FeedData(data);
        using (var xml = new MemoryStream(Encoding.UTF8.GetBytes(ChartXml(chart, part.GetIdOfPart(workbook), rtl)))) part.FeedData(xml);
        return new P.GraphicFrame(
            new P.NonVisualGraphicFrameProperties(new P.NonVisualDrawingProperties { Id = ShapeHelpers.NextId(), Name = "Chart", Description = chart.Heading },
                new P.NonVisualGraphicFrameDrawingProperties(), new P.ApplicationNonVisualDrawingProperties()),
            new P.Transform(new D.Offset { X = x, Y = y }, new D.Extents { Cx = w, Cy = h }),
            new D.Graphic(new D.GraphicData(new DocumentFormat.OpenXml.Drawing.Charts.ChartReference { Id = slide.GetIdOfPart(part) })
            { Uri = "http://schemas.openxmlformats.org/drawingml/2006/chart" }));
    }

    private static string Number(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static byte[] Workbook(ChartContent chart)
    {
        using var stream = new MemoryStream();
        using (var file = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var book = file.AddWorkbookPart();
            var sheet = book.AddNewPart<WorksheetPart>();
            static S.Cell Text(string at, string value) => new() { CellReference = at, DataType = S.CellValues.InlineString, InlineString = new S.InlineString(new S.Text(value)) };
            static S.Cell Value(string at, double value) => new() { CellReference = at, CellValue = new S.CellValue(Number(value)) };
            var rows = new S.SheetData(new S.Row(Text("A1", chart.XTitle), Text("B1", chart.YTitle)) { RowIndex = 1U });
            for (var i = 0; i < chart.Points.Count; i++)
                rows.Append(new S.Row(Value($"A{i + 2}", chart.Points[i].X), Value($"B{i + 2}", chart.Points[i].Y)) { RowIndex = (uint)(i + 2) });
            sheet.Worksheet = new S.Worksheet(rows);
            book.Workbook = new S.Workbook(new S.Sheets(new S.Sheet { Id = book.GetIdOfPart(sheet), SheetId = 1U, Name = "Sheet1" }));
        }
        return stream.ToArray();
    }

    private static string ChartXml(ChartContent chart, string workbookId, bool rtl)
    {
        var last = chart.Points.Count + 1;
        string Cache(Func<ChartPoint, double> value) => $"<c:formatCode>General</c:formatCode><c:ptCount val=\"{chart.Points.Count}\"/>" +
            string.Concat(chart.Points.Select((p, i) => $"<c:pt idx=\"{i}\"><c:v>{Number(value(p))}</c:v></c:pt>"));
        string Title(string text) => "<c:title><c:tx><c:rich><a:bodyPr/><a:lstStyle/><a:p><a:pPr rtl=\"" + (rtl ? 1 : 0) + "\"><a:defRPr sz=\"1400\" b=\"1\"/></a:pPr><a:r><a:rPr lang=\"" +
            (rtl ? "ar-JO" : "en-US") + "\" sz=\"1400\" b=\"1\"/><a:t>" + SecurityElement.Escape(text) + "</a:t></a:r></a:p></c:rich></c:tx><c:overlay val=\"0\"/></c:title>";
        string Axis(int id, int other, string side, string title) => $"<c:valAx><c:axId val=\"{id}\"/><c:scaling><c:orientation val=\"minMax\"/><c:min val=\"0\"/></c:scaling><c:delete val=\"0\"/>" +
            $"<c:axPos val=\"{side}\"/><c:majorGridlines/>{Title(title)}<c:numFmt formatCode=\"General\" sourceLinked=\"0\"/><c:majorTickMark val=\"out\"/><c:minorTickMark val=\"none\"/>" +
            $"<c:tickLblPos val=\"nextTo\"/><c:crossAx val=\"{other}\"/><c:crosses val=\"autoZero\"/><c:crossBetween val=\"midCat\"/></c:valAx>";
        return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><c:chartSpace xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" " +
            "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
            "<c:roundedCorners val=\"0\"/><c:chart><c:autoTitleDeleted val=\"1\"/><c:plotArea><c:layout/><c:scatterChart><c:scatterStyle val=\"lineMarker\"/><c:varyColors val=\"0\"/>" +
            "<c:ser><c:idx val=\"0\"/><c:order val=\"0\"/><c:tx><c:strRef><c:f>Sheet1!$B$1</c:f><c:strCache><c:ptCount val=\"1\"/><c:pt idx=\"0\"><c:v>" + SecurityElement.Escape(chart.YTitle) + "</c:v></c:pt></c:strCache></c:strRef></c:tx>" +
            $"<c:spPr><a:ln w=\"38100\"><a:solidFill><a:srgbClr val=\"{OrbitDeckTheme.PrimaryDark}\"/></a:solidFill></a:ln></c:spPr><c:marker><c:symbol val=\"circle\"/><c:size val=\"8\"/></c:marker>" +
            $"<c:xVal><c:numRef><c:f>Sheet1!$A$2:$A${last}</c:f><c:numCache>{Cache(p => p.X)}</c:numCache></c:numRef></c:xVal>" +
            $"<c:yVal><c:numRef><c:f>Sheet1!$B$2:$B${last}</c:f><c:numCache>{Cache(p => p.Y)}</c:numCache></c:numRef></c:yVal><c:smooth val=\"0\"/></c:ser>" +
            "<c:axId val=\"111111111\"/><c:axId val=\"222222222\"/></c:scatterChart>" + Axis(111111111, 222222222, "b", chart.XTitle) + Axis(222222222, 111111111, "l", chart.YTitle) +
            $"</c:plotArea><c:plotVisOnly val=\"1\"/><c:dispBlanksAs val=\"gap\"/></c:chart><c:externalData r:id=\"{workbookId}\"><c:autoUpdate val=\"0\"/></c:externalData></c:chartSpace>";
    }
}
