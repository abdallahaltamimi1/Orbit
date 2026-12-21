using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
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
                // Step 2: a printed marker always matches an entry of the numbered Sources list below; unmatched (and legacy) markers are
                // removed, never re-pointed (LessonCitations.ForCitedExport).
                foreach (var line in LessonCitations.ForCitedExport(section.Body, page.Sources).Split('\n')) body.Append(WordParagraph(line, false, page.Draft.Language));
            }
            body.Append(WordParagraph(page.Draft.Language == "ar" ? "المصادر" : "Sources", true, page.Draft.Language));
            var withMarkers = LessonCitations.HasStableMarkers(page.Sources);
            foreach (var source in page.Sources)
                body.Append(WordParagraph(LessonCitations.SourceLine(source, withMarkers), false, page.Draft.Language));
            // A4 portrait with 2 cm margins (the school paper size; without this Word and LibreOffice fall back to US Letter), and a
            // right-to-left section for an Arabic lesson.
            // Schema order inside w:sectPr: page size, margins, then the bidi flag.
            var pageSetup = new W.SectionProperties(new W.PageSize { Width = 11906U, Height = 16838U },
                new W.PageMargin { Top = 1134, Bottom = 1134, Left = 1134U, Right = 1134U, Header = 709U, Footer = 709U, Gutter = 0U });
            if (page.Draft.Language == "ar") pageSetup.Append(new W.BiDi());
            body.Append(pageSetup);
            main.Document = new W.Document(body);
            main.Document.Save();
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

}
