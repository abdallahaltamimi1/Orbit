using DocumentFormat.OpenXml;
using D = DocumentFormat.OpenXml.Drawing;

namespace Orbit.Web.Ai.TeacherStudio.PresentationEngine.Rendering.Pptx;

/// <summary>
/// Keeps formulas and equations readable in the right-to-left text of an Arabic slide. PowerPoint orders a run by its language: inside an Arabic run
/// "3x + 5 = 20" is drawn as "20 = 5x + 3", another equation. Invisible direction marks do not change that (measured in PowerPoint 16), a run of its own with
/// a left-to-right language does. The marks are added all the same, for programs that go by the characters, such as LibreOffice.
/// What counts as notation is decided in one place for Word and PowerPoint: <see cref="ArabicNotationRuns"/>.
/// </summary>
public static class ArabicSlideNotation
{
    /// <summary>Splits the runs of every right-to-left paragraph below an element. The text of the slide stays the same.</summary>
    public static void Apply(OpenXmlElement root)
    {
        foreach (var run in root.Descendants<D.Paragraph>().Where(x => x.ParagraphProperties?.RightToLeft?.Value == true).SelectMany(x => x.Elements<D.Run>()).ToList())
        {
            var pieces = ArabicNotationRuns.Pieces(run.Text?.Text ?? "");
            if (!pieces.Any(x => x.Notation)) continue;
            foreach (var (text, notation) in pieces)
            {
                var part = (D.Run)run.CloneNode(true);
                part.Text = new D.Text(notation ? ArabicNotationRuns.LeftToRightMark + text + ArabicNotationRuns.LeftToRightMark : text);
                if (notation) (part.RunProperties ??= new D.RunProperties()).Language = "en-US";
                run.InsertBeforeSelf(part);
            }
            run.Remove();
        }
    }
}
