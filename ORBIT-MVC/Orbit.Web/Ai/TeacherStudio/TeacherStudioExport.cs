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
    /// <param name="names">The subject and grade as people read them. Without them the stored codes are used.</param>
    public static string LessonLine(Orbit.Web.Data.TeacherAiDraft draft, (string Subject, string Grade)? names = null)
    {
        var minutes = draft.Language == "ar" ? $"{draft.DurationMinutes} دقيقة" : $"{draft.DurationMinutes} min";
        var line = $"{names?.Grade ?? draft.GradeCode} · {names?.Subject ?? draft.SubjectCode} · {minutes}";
        // What the lesson is based on stands in the first line of every file.
        if (General.GeneralLesson.Is(draft)) line += " · " + General.GeneralLesson.Label(draft.Language == "ar");
        if (draft.LessonSource != "Custom") return line;
        var note = draft.Language == "ar" ? "درس مخصص أدخله المعلم، وليس درساً رسمياً من المنهاج" : "Custom lesson entered by the teacher, not an official curriculum lesson";
        var unit = string.IsNullOrWhiteSpace(draft.UnitTitle) ? "" : $" · {draft.UnitTitle}";
        return $"{line}{unit} · {note}";
    }

    public byte[] Word(TeacherStudioPage page, (string Subject, string Grade)? names = null)
    {
        using var stream = new MemoryStream();
        using (var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document, true))
        {
            var main = document.AddMainDocumentPart();
            var body = new W.Body();
            body.Append(WordParagraph(page.Draft.Topic, true, page.Draft.Language));
            body.Append(WordParagraph(LessonLine(page.Draft, names), false, page.Draft.Language));
            foreach (var section in page.Sections.Where(x => !Planning.LessonTeachingText.IsTeacherNote(x)))
            {
                body.Append(WordParagraph(section.Heading, true, page.Draft.Language));
                // Step 2: a printed marker always matches an entry of the numbered Sources list below; unmatched (and legacy) markers are
                // removed, never re-pointed (LessonCitations.ForCitedExport).
                foreach (var line in LessonCitations.ForCitedExport(section.Body, page.Sources).Split('\n')) body.Append(WordParagraph(line, false, page.Draft.Language));
            }
            if (Content.LessonParts.OwnActivities(TeacherAssessment.Read(page.Draft.AssessmentJson)) is { Count: > 0 } activities)
            {
                var worksheet = new TeacherAssessment { Activities = [.. activities] }.StudentWorksheet(page.Draft.Language == "ar").Split('\n');
                for (var i = 0; i < worksheet.Length; i++) body.Append(WordParagraph(worksheet[i].TrimEnd('\r'), i == 0, page.Draft.Language));
            }
            // A planned lesson without confirmed questions says so in the file, so it never looks complete.
            if (TeacherStudioService.AssessmentProblem(page) == "AssessmentMissing")
                body.Append(WordParagraph(page.Draft.Language == "ar" ? "تنبيه للمعلم: التقويم غير مكتمل، لا توجد أسئلة مؤكدة لهذا الدرس بعد."
                    : "Note for the teacher: the assessment is not complete, this lesson has no confirmed questions yet.", true, page.Draft.Language));
            if (LessonOutcome.OpenFindings(page).Count is > 0 and var open)
                body.Append(WordParagraph(page.Draft.Language == "ar" ? $"تنبيه للمعلم: في هذا الدرس {open} من النقاط تنتظر مراجعتك. افتح صفحة الدرس قبل استخدام الملف."
                    : $"Note for the teacher: {open} points of this lesson wait for your review. Open the lesson page before you use this file.", true, page.Draft.Language));
            body.Append(WordParagraph(page.Draft.Language == "ar" ? "المصادر" : "Sources", true, page.Draft.Language));
            if (General.GeneralLesson.Is(page.Draft)) body.Append(WordParagraph(General.GeneralLesson.Note(page.Draft.Language == "ar"), false, page.Draft.Language));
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
