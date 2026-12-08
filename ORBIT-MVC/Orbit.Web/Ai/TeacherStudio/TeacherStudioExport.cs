using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using D = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>Builds Office files from the final saved draft. No uploaded or private source file is embedded.</summary>
public sealed class TeacherStudioExport
{
    /// <summary>
    /// The line under the title. A lesson the teacher typed (not an official curriculum lesson) says so in the file too, so a printed or
    /// shared copy never looks like official curriculum content.
    /// </summary>
    public static string LessonLine(Orbit.Web.Data.TeacherAiDraft draft)
    {
        var line = $"{draft.GradeCode} · {draft.SubjectCode} · {draft.DurationMinutes} min";
        if (draft.LessonSource != "Custom") return line;
        var note = draft.Language == "ar" ? "درس مخصص أدخله المعلم، وليس درساً رسمياً من المنهاج" : "Custom lesson entered by the teacher, not an official curriculum lesson";
        var unit = string.IsNullOrWhiteSpace(draft.UnitTitle) ? "" : $" · {draft.UnitTitle}";
        return $"{line}{unit} · {note}";
    }

    public byte[] Word(TeacherStudioPage page)
    {
        using var stream = new MemoryStream();
        using (var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document, true))
        {
            var main = document.AddMainDocumentPart();
            var body = new W.Body();
            body.Append(WordParagraph(page.Draft.Topic, true, page.Draft.Language));
            body.Append(WordParagraph(LessonLine(page.Draft), false, page.Draft.Language));
            foreach (var section in page.Sections)
            {
                body.Append(WordParagraph(section.Heading, true, page.Draft.Language));
                foreach (var line in section.Body.Split('\n')) body.Append(WordParagraph(line, false, page.Draft.Language));
            }
            body.Append(WordParagraph(page.Draft.Language == "ar" ? "المصادر" : "Sources", true, page.Draft.Language));
            foreach (var source in page.Sources)
                body.Append(WordParagraph($"{source.Title} · v{source.Version} · pp. {source.PageStart}–{source.PageEnd}", false, page.Draft.Language));
            main.Document = new W.Document(body);
            main.Document.Save();
        }
        return stream.ToArray();
    }

    public byte[] PowerPoint(TeacherStudioPage page)
    {
        using var stream = new MemoryStream();
        using (var document = PresentationDocument.Create(stream, PresentationDocumentType.Presentation, true))
        {
            var presentation = document.AddPresentationPart();
            var master = presentation.AddNewPart<SlideMasterPart>();
            var layout = master.AddNewPart<SlideLayoutPart>();
            layout.SlideLayout = new P.SlideLayout(
                new P.CommonSlideData(EmptyShapeTree()), new P.ColorMapOverride(new D.MasterColorMapping()))
                { Type = P.SlideLayoutValues.Blank };
            master.SlideMaster = new P.SlideMaster(new P.CommonSlideData(EmptyShapeTree()),
                new P.ColorMap { Background1 = D.ColorSchemeIndexValues.Light1, Text1 = D.ColorSchemeIndexValues.Dark1,
                    Background2 = D.ColorSchemeIndexValues.Light2, Text2 = D.ColorSchemeIndexValues.Dark2,
                    Accent1 = D.ColorSchemeIndexValues.Accent1, Accent2 = D.ColorSchemeIndexValues.Accent2,
                    Accent3 = D.ColorSchemeIndexValues.Accent3, Accent4 = D.ColorSchemeIndexValues.Accent4,
                    Accent5 = D.ColorSchemeIndexValues.Accent5, Accent6 = D.ColorSchemeIndexValues.Accent6,
                    Hyperlink = D.ColorSchemeIndexValues.Hyperlink,
                    FollowedHyperlink = D.ColorSchemeIndexValues.FollowedHyperlink },
                new P.SlideLayoutIdList(new P.SlideLayoutId { Id = 2147483649U,
                    RelationshipId = master.GetIdOfPart(layout) }), new P.TextStyles());
            var theme = master.AddNewPart<ThemePart>();
            theme.Theme = MakeTheme();
            var ids = new P.SlideIdList();
            var slides = new List<(string Heading, string Body)> { (page.Draft.Topic, LessonLine(page.Draft)) };
            slides.Add((page.Draft.Language == "ar" ? "مخطط الدرس" : "Lesson outline", ""));
            foreach (var section in page.Sections)
            {
                var parts = SplitForSlides(section.Body);
                for (var part = 0; part < parts.Count; part++)
                    slides.Add((part == 0 ? section.Heading : $"{section.Heading} ({part + 1})", parts[part]));
            }
            var sourceText = string.Join("\n", page.Sources.Select(x =>
                $"{x.Title} · v{x.Version} · pp. {x.PageStart}–{x.PageEnd}"));
            foreach (var part in SplitForSlides(sourceText))
                slides.Add((page.Draft.Language == "ar" ? "المصادر" : "Sources", part));
            for (var i = 0; i < slides.Count; i++)
            {
                var slidePart = presentation.AddNewPart<SlidePart>();
                slidePart.AddPart(layout);
                slidePart.Slide = i == 1 ? MakeOutlineSlide(slides[i].Heading, page.Sections, page.Draft.Language)
                    : MakeSlide(slides[i].Heading, slides[i].Body, page.Draft.Language);
                ids.Append(new P.SlideId { Id = (uint)(256 + i), RelationshipId = presentation.GetIdOfPart(slidePart) });
            }
            presentation.Presentation = new P.Presentation(
                new P.SlideMasterIdList(new P.SlideMasterId { Id = 2147483648U,
                    RelationshipId = presentation.GetIdOfPart(master) }),
                ids, new P.SlideSize { Cx = 12192000, Cy = 6858000 },
                new P.NotesSize { Cx = 6858000, Cy = 9144000 }, new P.DefaultTextStyle());
            presentation.Presentation.Save();
        }
        return stream.ToArray();
    }

    private static W.Paragraph WordParagraph(string value, bool heading, string language)
    {
        var paragraph = new W.Paragraph();
        var properties = new W.ParagraphProperties();
        if (language == "ar") properties.Append(new W.BiDi());
        if (heading) properties.Append(new W.SpacingBetweenLines { Before = "240", After = "120" });
        paragraph.Append(properties);
        paragraph.Append(new W.Run(new W.RunProperties(new W.Bold { Val = heading },
            new W.FontSize { Val = heading ? "30" : "22" },
            new W.RightToLeftText { Val = language == "ar" }), new W.Text(value) { Space = SpaceProcessingModeValues.Preserve }));
        return paragraph;
    }

    private static P.ShapeTree EmptyShapeTree() => new(
        new P.NonVisualGroupShapeProperties(new P.NonVisualDrawingProperties { Id = 1U, Name = "" },
            new P.NonVisualGroupShapeDrawingProperties(), new P.ApplicationNonVisualDrawingProperties()),
        new P.GroupShapeProperties(new D.TransformGroup()));

    private static P.Slide MakeSlide(string heading, string body, string language)
    {
        var tree = EmptyShapeTree();
        tree.Append(TextShape(2U, heading, 600000, 600000, 10900000, 900000, true, language));
        tree.Append(TextShape(3U, body, 600000, 1700000, 10900000, 4450000, false, language));
        return new P.Slide(new P.CommonSlideData(tree), new P.ColorMapOverride(new D.MasterColorMapping()));
    }

    private static P.Slide MakeOutlineSlide(string heading, IReadOnlyList<TeacherStudioSection> sections, string language)
    {
        var slide = MakeSlide(heading, "", language);
        var table = new D.Table();
        table.Append(new D.TableProperties { FirstRow = true });
        table.Append(new D.TableGrid(new D.GridColumn { Width = 1100000L },
            new D.GridColumn { Width = 9700000L }));
        var rows = new List<(string Number, string Heading)>
        {
            ("#", language == "ar" ? "القسم" : "Section")
        };
        rows.AddRange(sections.Select((section, index) => ((index + 1).ToString(), section.Heading)));
        foreach (var row in rows)
            table.Append(new D.TableRow(TableCell(row.Number, language), TableCell(row.Heading, language))
                { Height = 340000L });
        var frame = new P.GraphicFrame(
            new P.NonVisualGraphicFrameProperties(new P.NonVisualDrawingProperties { Id = 4U, Name = "Lesson outline" },
                new P.NonVisualGraphicFrameDrawingProperties(), new P.ApplicationNonVisualDrawingProperties()),
            new P.Transform(new D.Offset { X = 650000L, Y = 1600000L },
                new D.Extents { Cx = 10800000L, Cy = rows.Count * 340000L }),
            new D.Graphic(new D.GraphicData(table)
                { Uri = "http://schemas.openxmlformats.org/drawingml/2006/table" }));
        slide.CommonSlideData!.ShapeTree!.Append(frame);
        return slide;
    }

    private static D.TableCell TableCell(string text, string language) => new(
        new D.TextBody(new D.BodyProperties(), new D.ListStyle(),
            new D.Paragraph(new D.ParagraphProperties { RightToLeft = language == "ar" },
                new D.Run(new D.RunProperties { Language = language, FontSize = 1600 }, new D.Text(text)),
                new D.EndParagraphRunProperties())),
        new D.TableCellProperties());

    private static P.Shape TextShape(uint id, string text, long x, long y, long width, long height,
        bool heading, string language)
    {
        var paragraphs = text.Split('\n').Select(line => new D.Paragraph(
            new D.ParagraphProperties { RightToLeft = language == "ar" },
            new D.Run(new D.RunProperties { Language = language, FontSize = heading ? 3000 : 1800,
                Bold = heading }, new D.Text(line)),
            new D.EndParagraphRunProperties())).ToArray();
        var textBody = new P.TextBody(new D.BodyProperties { Wrap = D.TextWrappingValues.Square },
            new D.ListStyle());
        textBody.Append(paragraphs);
        return new P.Shape(
            new P.NonVisualShapeProperties(new P.NonVisualDrawingProperties { Id = id, Name = heading ? "Title" : "Content" },
                new P.NonVisualShapeDrawingProperties(), new P.ApplicationNonVisualDrawingProperties()),
            new P.ShapeProperties(new D.Transform2D(new D.Offset { X = x, Y = y },
                new D.Extents { Cx = width, Cy = height })),
            textBody);
    }

    private static List<string> SplitForSlides(string text)
    {
        var parts = new List<string>();
        var start = 0;
        while (start < text.Length)
        {
            var end = Math.Min(start + 850, text.Length);
            var lines = 0;
            for (var index = start; index < end; index++)
            {
                if (text[index] == '\n' && ++lines == 18) { end = index + 1; break; }
            }
            if (end < text.Length && char.IsHighSurrogate(text[end - 1])) end--;
            parts.Add(text[start..end]);
            start = end;
        }
        if (parts.Count == 0) parts.Add("");
        return parts;
    }

    private static D.Theme MakeTheme()
    {
        var colors = new D.ColorScheme(
            new D.Dark1Color(new D.RgbColorModelHex { Val = "050507" }),
            new D.Light1Color(new D.RgbColorModelHex { Val = "FFFFFF" }),
            new D.Dark2Color(new D.RgbColorModelHex { Val = "0D1117" }),
            new D.Light2Color(new D.RgbColorModelHex { Val = "F1F5F9" }),
            new D.Accent1Color(new D.RgbColorModelHex { Val = "10B981" }),
            new D.Accent2Color(new D.RgbColorModelHex { Val = "22D3EE" }),
            new D.Accent3Color(new D.RgbColorModelHex { Val = "64748B" }),
            new D.Accent4Color(new D.RgbColorModelHex { Val = "94A3B8" }),
            new D.Accent5Color(new D.RgbColorModelHex { Val = "334155" }),
            new D.Accent6Color(new D.RgbColorModelHex { Val = "A7F3D0" }),
            new D.Hyperlink(new D.RgbColorModelHex { Val = "0E7490" }),
            new D.FollowedHyperlinkColor(new D.RgbColorModelHex { Val = "6D28D9" })) { Name = "ORBIT" };
        var fonts = new D.FontScheme(new D.MajorFont(new D.LatinFont { Typeface = "Aptos" },
                new D.EastAsianFont { Typeface = "" }, new D.ComplexScriptFont { Typeface = "Arial" }),
            new D.MinorFont(new D.LatinFont { Typeface = "Aptos" }, new D.EastAsianFont { Typeface = "" },
                new D.ComplexScriptFont { Typeface = "Arial" })) { Name = "ORBIT" };
        D.SolidFill White() => new(new D.RgbColorModelHex { Val = "FFFFFF" });
        D.Outline Line() => new(White()) { Width = 12700 };
        var format = new D.FormatScheme(new D.FillStyleList(White(), White(), White()),
            new D.LineStyleList(Line(), Line(), Line()),
            new D.EffectStyleList(new D.EffectStyle(new D.EffectList()),
                new D.EffectStyle(new D.EffectList()), new D.EffectStyle(new D.EffectList())),
            new D.BackgroundFillStyleList(White(), White(), White())) { Name = "ORBIT" };
        return new D.Theme(new D.ThemeElements(colors, fonts, format)) { Name = "ORBIT" };
    }
}
