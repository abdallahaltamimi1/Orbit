using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using D = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Icons;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Theme;

namespace Orbit.Web.Ai.TeacherStudio.PresentationEngine.Rendering.Pptx;

public sealed record Run(string Text, bool Bold = false, bool Superscript = false, string? ColorHex = null, int? SizeOverridePt = null);
public sealed record Para(IReadOnlyList<Run> Runs, bool Bullet = false);

/// <summary>
/// Shared native-OpenXML shape builders for every PPTX slide layout. Everything here produces real, editable
/// PowerPoint elements (text boxes, rectangles, arrows, tables) - the only raster content the engine ever
/// places is a small icon glyph from IconLibrary (Tier B; see the architecture doc).
/// </summary>
public static class ShapeHelpers
{
    private static uint _nextId = 100;
    public static uint NextId() => ++_nextId;
    public static void ResetIds() => _nextId = 100;

    public static Para Tx(string text, bool bold = false, string? colorHex = null) => new([new Run(text, bold, ColorHex: colorHex)]);

    public static P.Shape TextBox(string name, long x, long y, long w, long h, IReadOnlyList<Para> paragraphs,
        int sizePt, string colorHex, bool rtl, string align = "l", bool wordWrap = true, string font = "Cairo")
    {
        var body = new P.TextBody(
            new D.BodyProperties { Wrap = wordWrap ? D.TextWrappingValues.Square : D.TextWrappingValues.None, Anchor = D.TextAnchoringTypeValues.Top },
            new D.ListStyle());
        foreach (var para in paragraphs)
        {
            var dPara = new D.Paragraph();
            var pPr = new D.ParagraphProperties { RightToLeft = rtl, Alignment = align switch { "r" => D.TextAlignmentTypeValues.Right, "ctr" => D.TextAlignmentTypeValues.Center, _ => D.TextAlignmentTypeValues.Left } };
            if (para.Bullet) pPr.Append(new D.CharacterBullet { Char = "•" });
            else pPr.Append(new D.NoBullet());
            dPara.Append(pPr);
            foreach (var run in para.Runs)
            {
                var rPr = new D.RunProperties { Language = rtl ? "ar-JO" : "en-US", FontSize = (run.SizeOverridePt ?? sizePt) * 100, Bold = run.Bold };
                if (run.Superscript) rPr.Baseline = 30000;
                rPr.Append(new D.SolidFill(new D.RgbColorModelHex { Val = run.ColorHex ?? colorHex }));
                rPr.Append(new D.LatinFont { Typeface = font });
                rPr.Append(new D.ComplexScriptFont { Typeface = font });
                dPara.Append(new D.Run(rPr, new D.Text(run.Text)));
            }
            dPara.Append(new D.EndParagraphRunProperties { Language = rtl ? "ar-JO" : "en-US" });
            body.Append(dPara);
        }
        return new P.Shape(
            new P.NonVisualShapeProperties(new P.NonVisualDrawingProperties { Id = NextId(), Name = name },
                new P.NonVisualShapeDrawingProperties(), new P.ApplicationNonVisualDrawingProperties()),
            new P.ShapeProperties(new D.Transform2D(new D.Offset { X = x, Y = y }, new D.Extents { Cx = w, Cy = h }),
                new D.PresetGeometry(new D.AdjustValueList()) { Preset = D.ShapeTypeValues.Rectangle }),
            body);
    }

    public static P.Shape Filled(string name, D.ShapeTypeValues preset, long x, long y, long w, long h,
        string fillHex, string? name2 = null, string? textColorHex = null, string? text = null, int textSizePt = 12, bool rtl = false)
    {
        var shapeProps = new P.ShapeProperties(
            new D.Transform2D(new D.Offset { X = x, Y = y }, new D.Extents { Cx = w, Cy = h }),
            new D.PresetGeometry(new D.AdjustValueList()) { Preset = preset },
            new D.SolidFill(new D.RgbColorModelHex { Val = fillHex }),
            new D.Outline(new D.NoFill()));
        var shape = new P.Shape(
            new P.NonVisualShapeProperties(new P.NonVisualDrawingProperties { Id = NextId(), Name = name2 ?? name },
                new P.NonVisualShapeDrawingProperties(), new P.ApplicationNonVisualDrawingProperties()),
            shapeProps);
        if (text is not null)
        {
            var body = new P.TextBody(new D.BodyProperties { Anchor = D.TextAnchoringTypeValues.Center, Wrap = D.TextWrappingValues.Square }, new D.ListStyle());
            var para = new D.Paragraph(new D.ParagraphProperties { RightToLeft = rtl, Alignment = D.TextAlignmentTypeValues.Center });
            var rPr = new D.RunProperties { FontSize = textSizePt * 100, Bold = true, Language = rtl ? "ar-JO" : "en-US" };
            rPr.Append(new D.SolidFill(new D.RgbColorModelHex { Val = textColorHex ?? OrbitDeckTheme.White }));
            rPr.Append(new D.LatinFont { Typeface = "Cairo" });
            rPr.Append(new D.ComplexScriptFont { Typeface = "Cairo" });
            para.Append(new D.Run(rPr, new D.Text(text)));
            body.Append(para);
            shape.Append(body);
        }
        return shape;
    }

    public static P.Picture Icon(SlidePart slidePart, string iconName, IconTint tint, long x, long y, long size)
    {
        var asset = IconLibrary.Get(iconName, tint);
        var imagePart = slidePart.AddImagePart(ImagePartType.Png);
        using (var stream = new MemoryStream(asset.Bytes)) imagePart.FeedData(stream);
        var rId = slidePart.GetIdOfPart(imagePart);
        return new P.Picture(
            new P.NonVisualPictureProperties(
                new P.NonVisualDrawingProperties { Id = NextId(), Name = iconName },
                new P.NonVisualPictureDrawingProperties(),
                new P.ApplicationNonVisualDrawingProperties()),
            new P.BlipFill(new D.Blip { Embed = rId }, new D.Stretch(new D.FillRectangle())),
            new P.ShapeProperties(new D.Transform2D(new D.Offset { X = x, Y = y }, new D.Extents { Cx = size, Cy = size }),
                new D.PresetGeometry(new D.AdjustValueList()) { Preset = D.ShapeTypeValues.Rectangle }));
    }

    /// <summary>A real, native PowerPoint table. rows[0] is the header row.</summary>
    public static P.GraphicFrame Table(IReadOnlyList<IReadOnlyList<string>> rows, long x, long y, long w, long h, bool rtl, bool mirrored = false)
    {
        var colCount = rows[0].Count;
        var colWidth = w / colCount;
        var table = new D.Table();
        var properties = new D.TableProperties(new D.TableStyleId("{5C22544A-7EE6-4342-B048-85BDC9FD1C3A}")) { FirstRow = true, BandRow = true };
        if (mirrored) properties.RightToLeft = true;
        table.Append(properties);
        var grid = new D.TableGrid();
        for (var c = 0; c < colCount; c++) grid.Append(new D.GridColumn { Width = colWidth });
        table.Append(grid);
        var rowHeight = h / rows.Count;
        for (var r = 0; r < rows.Count; r++)
        {
            var row = new D.TableRow { Height = rowHeight };
            var isHeader = r == 0;
            foreach (var cellText in rows[r])
                row.Append(TableCell(cellText, isHeader, rtl));
            table.Append(row);
        }
        return new P.GraphicFrame(
            new P.NonVisualGraphicFrameProperties(new P.NonVisualDrawingProperties { Id = NextId(), Name = "Table" },
                new P.NonVisualGraphicFrameDrawingProperties(), new P.ApplicationNonVisualDrawingProperties()),
            new P.Transform(new D.Offset { X = x, Y = y }, new D.Extents { Cx = w, Cy = h }),
            new D.Graphic(new D.GraphicData(table) { Uri = "http://schemas.openxmlformats.org/drawingml/2006/table" }));
    }

    private static D.TableCell TableCell(string text, bool header, bool rtl)
    {
        var rPr = new D.RunProperties { FontSize = header ? 1300 : 1200, Bold = header, Language = rtl ? "ar-JO" : "en-US" };
        rPr.Append(new D.SolidFill(new D.RgbColorModelHex { Val = header ? OrbitDeckTheme.White : OrbitDeckTheme.Navy }));
        rPr.Append(new D.LatinFont { Typeface = "Cairo" });
        rPr.Append(new D.ComplexScriptFont { Typeface = "Cairo" });
        var para = new D.Paragraph(new D.ParagraphProperties { RightToLeft = rtl, Alignment = D.TextAlignmentTypeValues.Center },
            new D.Run(rPr, new D.Text(text)), new D.EndParagraphRunProperties());
        var cellProps = new D.TableCellProperties { Anchor = D.TextAnchoringTypeValues.Center };
        cellProps.Append(new D.SolidFill(new D.RgbColorModelHex { Val = header ? OrbitDeckTheme.Primary : OrbitDeckTheme.White }));
        return new D.TableCell(new D.TextBody(new D.BodyProperties(), new D.ListStyle(), para), cellProps);
    }

    public static long In(double inches) => (long)(inches * OrbitDeckTheme.EmuPerInch);
}
