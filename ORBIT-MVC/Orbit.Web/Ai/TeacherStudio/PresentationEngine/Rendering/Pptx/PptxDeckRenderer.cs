using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using D = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Theme;

namespace Orbit.Web.Ai.TeacherStudio.PresentationEngine.Rendering.Pptx;

/// <summary>Builds one complete, real, editable .pptx from a LessonDeckSpec. See the architecture doc for the
/// three-tier illustration policy and the nine-layout component library this renders.</summary>
public static class PptxDeckRenderer
{
    public static byte[] Render(LessonDeckSpec rawDeck)
    {
        ShapeHelpers.ResetIds();
        var deck = DeckSplitter.Split(rawDeck);
        var rtl = deck.Meta.Language == "ar";
        using var stream = new MemoryStream();
        using (var doc = PresentationDocument.Create(stream, PresentationDocumentType.Presentation, true))
        {
            doc.PackageProperties.Creator = "ORBIT";
            doc.PackageProperties.Title = deck.Meta.Topic;
            doc.PackageProperties.Created = DateTime.UtcNow;
            doc.PackageProperties.Modified = DateTime.UtcNow;
            var extProps = doc.AddExtendedFilePropertiesPart();
            extProps.Properties = new DocumentFormat.OpenXml.ExtendedProperties.Properties(
                new DocumentFormat.OpenXml.ExtendedProperties.Application("Microsoft Office PowerPoint"),
                new DocumentFormat.OpenXml.ExtendedProperties.PresentationFormat("On-screen Show (16:9)"),
                new DocumentFormat.OpenXml.ExtendedProperties.Slides(deck.Slides.Count.ToString()));
            var presentationPart = doc.AddPresentationPart();
            var master = presentationPart.AddNewPart<SlideMasterPart>();
            var layout = master.AddNewPart<SlideLayoutPart>();
            // The link back to the master. Without it Microsoft PowerPoint refuses the file (other programs and the schema check do not notice).
            layout.AddPart(master);
            layout.SlideLayout = new P.SlideLayout(new P.CommonSlideData(EmptyTree()), new P.ColorMapOverride(new D.MasterColorMapping())) { Type = P.SlideLayoutValues.Blank };
            master.SlideMaster = new P.SlideMaster(new P.CommonSlideData(EmptyTree()),
                new P.ColorMap { Background1 = D.ColorSchemeIndexValues.Light1, Text1 = D.ColorSchemeIndexValues.Dark1,
                    Background2 = D.ColorSchemeIndexValues.Light2, Text2 = D.ColorSchemeIndexValues.Dark2,
                    Accent1 = D.ColorSchemeIndexValues.Accent1, Accent2 = D.ColorSchemeIndexValues.Accent2,
                    Accent3 = D.ColorSchemeIndexValues.Accent3, Accent4 = D.ColorSchemeIndexValues.Accent4,
                    Accent5 = D.ColorSchemeIndexValues.Accent5, Accent6 = D.ColorSchemeIndexValues.Accent6,
                    Hyperlink = D.ColorSchemeIndexValues.Hyperlink, FollowedHyperlink = D.ColorSchemeIndexValues.FollowedHyperlink },
                new P.SlideLayoutIdList(new P.SlideLayoutId { Id = 2147483649U, RelationshipId = master.GetIdOfPart(layout) }),
                new P.TextStyles());
            var theme = master.AddNewPart<ThemePart>();
            theme.Theme = MakeTheme();

            var notesMaster = presentationPart.AddNewPart<NotesMasterPart>();
            notesMaster.NotesMaster = MakeNotesMaster();
            var notesMasterTheme = notesMaster.AddNewPart<ThemePart>();
            notesMasterTheme.Theme = MakeTheme();

            var ids = new P.SlideIdList();
            uint slideId = 256;
            foreach (var slideSpec in deck.Slides)
            {
                var slidePart = presentationPart.AddNewPart<SlidePart>();
                slidePart.AddPart(layout);
                slidePart.Slide = SlideRenderers.Render(slidePart, slideSpec, rtl);
                AddNotes(slidePart, notesMaster, slideSpec, rtl);
                ArabicSlideNotation.Apply(slidePart.Slide);
                ArabicSlideNotation.Apply(slidePart.NotesSlidePart!.NotesSlide!);
                ids.Append(new P.SlideId { Id = slideId++, RelationshipId = presentationPart.GetIdOfPart(slidePart) });
            }

            presentationPart.Presentation = new P.Presentation(
                new P.SlideMasterIdList(new P.SlideMasterId { Id = 2147483648U, RelationshipId = presentationPart.GetIdOfPart(master) }),
                new P.NotesMasterIdList(new P.NotesMasterId { Id = presentationPart.GetIdOfPart(notesMaster) }),
                ids,
                new P.SlideSize { Cx = OrbitDeckTheme.SlideWidthEmu, Cy = OrbitDeckTheme.SlideHeightEmu },
                new P.NotesSize { Cx = 6858000, Cy = 9144000 },
                new P.DefaultTextStyle())
            { RightToLeft = rtl };
            presentationPart.Presentation.Save();
        }
        return stream.ToArray();
    }

    private static void AddNotes(SlidePart slidePart, NotesMasterPart notesMaster, SlideSpec slide, bool rtl)
    {
        var notesPart = slidePart.AddNewPart<NotesSlidePart>();
        notesPart.AddPart(notesMaster);
        var tree = new P.ShapeTree(
            new P.NonVisualGroupShapeProperties(new P.NonVisualDrawingProperties { Id = 1U, Name = "" },
                new P.NonVisualGroupShapeDrawingProperties(), new P.ApplicationNonVisualDrawingProperties()),
            new P.GroupShapeProperties(new D.TransformGroup()));
        tree.Append(new P.Shape(
            new P.NonVisualShapeProperties(new P.NonVisualDrawingProperties { Id = 2U, Name = "Slide Image Placeholder" },
                new P.NonVisualShapeDrawingProperties(new D.ShapeLocks { NoGrouping = true, NoRotation = true, NoChangeAspect = true }),
                new P.ApplicationNonVisualDrawingProperties(new P.PlaceholderShape { Type = P.PlaceholderValues.SlideImage })),
            new P.ShapeProperties()));
        var notesText = BuildNotesText(slide.Notes);
        var body = new P.TextBody(new D.BodyProperties(), new D.ListStyle());
        if (notesText.Count == 0) notesText.Add("");   // a text body needs at least one paragraph
        foreach (var line in notesText)
        {
            var para = new D.Paragraph(new D.ParagraphProperties { RightToLeft = rtl });
            para.Append(new D.Run(new D.RunProperties { Language = rtl ? "ar-JO" : "en-US" }, new D.Text(line)));
            body.Append(para);
        }
        tree.Append(new P.Shape(
            new P.NonVisualShapeProperties(new P.NonVisualDrawingProperties { Id = 3U, Name = "Notes Placeholder" },
                new P.NonVisualShapeDrawingProperties(new D.ShapeLocks { NoGrouping = true }),
                new P.ApplicationNonVisualDrawingProperties(new P.PlaceholderShape { Type = P.PlaceholderValues.Body, Index = 1U })),
            new P.ShapeProperties(), body));
        notesPart.NotesSlide = new P.NotesSlide(new P.CommonSlideData(tree), new P.ColorMapOverride(new D.MasterColorMapping()));
    }

    private static List<string> BuildNotesText(SlideNotes notes)
    {
        // Zero minutes: the slide has no time of its own (its phase is timed on another slide, or the copy is for students).
        var lines = new List<string>();
        if (notes.DurationMinutes > 0) lines.Add($"⏱ {notes.DurationMinutes} min / دقيقة");
        foreach (var (step, i) in notes.TeachingSteps.Select((s, i) => (s, i))) lines.Add($"{i + 1}) {step}");
        if (notes.CheckQuestion is not null) lines.Add($"؟ {notes.CheckQuestion}");
        if (notes.CommonMisconception is not null) lines.Add($"⚠ {notes.CommonMisconception}");
        if (notes.ModelAnswers is { Count: > 0 })
        {
            lines.Add("— Model answers (teacher only) / الإجابات النموذجية —");
            lines.AddRange(notes.ModelAnswers);
        }
        if (notes.References is { Count: > 0 })
        {
            lines.Add("References:");
            lines.AddRange(notes.References.Select(r => $"• {r.Title}{(r.Url is not null ? " — " + r.Url : "")}"));
        }
        return lines;
    }

    private static P.ShapeTree EmptyTree() => new(
        new P.NonVisualGroupShapeProperties(new P.NonVisualDrawingProperties { Id = 1U, Name = "" },
            new P.NonVisualGroupShapeDrawingProperties(), new P.ApplicationNonVisualDrawingProperties()),
        new P.GroupShapeProperties(new D.TransformGroup()));

    private static P.NotesMaster MakeNotesMaster() => new(
        new P.CommonSlideData(EmptyTree()),
        new P.ColorMap { Background1 = D.ColorSchemeIndexValues.Light1, Text1 = D.ColorSchemeIndexValues.Dark1,
            Background2 = D.ColorSchemeIndexValues.Light2, Text2 = D.ColorSchemeIndexValues.Dark2,
            Accent1 = D.ColorSchemeIndexValues.Accent1, Accent2 = D.ColorSchemeIndexValues.Accent2,
            Accent3 = D.ColorSchemeIndexValues.Accent3, Accent4 = D.ColorSchemeIndexValues.Accent4,
            Accent5 = D.ColorSchemeIndexValues.Accent5, Accent6 = D.ColorSchemeIndexValues.Accent6,
            Hyperlink = D.ColorSchemeIndexValues.Hyperlink, FollowedHyperlink = D.ColorSchemeIndexValues.FollowedHyperlink },
        new P.NotesStyle());

    private static D.Theme MakeTheme()
    {
        var colors = new D.ColorScheme(
            new D.Dark1Color(new D.RgbColorModelHex { Val = OrbitDeckTheme.Navy }),
            new D.Light1Color(new D.RgbColorModelHex { Val = OrbitDeckTheme.White }),
            new D.Dark2Color(new D.RgbColorModelHex { Val = OrbitDeckTheme.Slate }),
            new D.Light2Color(new D.RgbColorModelHex { Val = OrbitDeckTheme.BgLight }),
            new D.Accent1Color(new D.RgbColorModelHex { Val = OrbitDeckTheme.Primary }),
            new D.Accent2Color(new D.RgbColorModelHex { Val = OrbitDeckTheme.Accent }),
            new D.Accent3Color(new D.RgbColorModelHex { Val = OrbitDeckTheme.PrimaryDark }),
            new D.Accent4Color(new D.RgbColorModelHex { Val = OrbitDeckTheme.Coral }),
            new D.Accent5Color(new D.RgbColorModelHex { Val = OrbitDeckTheme.Amber }),
            new D.Accent6Color(new D.RgbColorModelHex { Val = OrbitDeckTheme.Surface2 }),
            new D.Hyperlink(new D.RgbColorModelHex { Val = OrbitDeckTheme.PrimaryDark }),
            new D.FollowedHyperlinkColor(new D.RgbColorModelHex { Val = OrbitDeckTheme.Slate })) { Name = "ORBIT Aqua Horizon" };
        var fonts = new D.FontScheme(
            new D.MajorFont(new D.LatinFont { Typeface = "Cairo" }, new D.EastAsianFont { Typeface = "" }, new D.ComplexScriptFont { Typeface = "Cairo" }),
            new D.MinorFont(new D.LatinFont { Typeface = "Cairo" }, new D.EastAsianFont { Typeface = "" }, new D.ComplexScriptFont { Typeface = "Cairo" }))
        { Name = "ORBIT Aqua Horizon" };
        D.SolidFill White() => new(new D.RgbColorModelHex { Val = OrbitDeckTheme.White });
        D.Outline Line() => new(White()) { Width = 12700 };
        var format = new D.FormatScheme(new D.FillStyleList(White(), White(), White()),
            new D.LineStyleList(Line(), Line(), Line()),
            new D.EffectStyleList(new D.EffectStyle(new D.EffectList()), new D.EffectStyle(new D.EffectList()), new D.EffectStyle(new D.EffectList())),
            new D.BackgroundFillStyleList(White(), White(), White())) { Name = "ORBIT Aqua Horizon" };
        return new D.Theme(new D.ThemeElements(colors, fonts, format)) { Name = "ORBIT Aqua Horizon" };
    }
}
