using DocumentFormat.OpenXml.Packaging;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Rendering.Pptx;
using D = DocumentFormat.OpenXml.Drawing;

/// <summary>Equations in the right-to-left text of a slide, and what Microsoft PowerPoint needs to open the file at all.</summary>
internal static class ArabicNotationChecks
{
    public static void Run(Action<bool, string> check)
    {
        // The text of a paragraph, and the parts that must be left-to-right runs of their own.
        foreach (var (text, notation) in new (string, string[])[]
        {
            ("حل المعادلة 3x + 5 = 20.", ["3x + 5 = 20"]),
            ("حل المعادلة -4 = 2x - 8 الآن", ["-4 = 2x - 8"]),
            ("المعادلة الموزونة هي 2H2 + O2 → 2H2O.", ["2H2 + O2 → 2H2O"]),
            ("ثابت النابض k = 6 N ÷ 0.03 m = 200 N/m.", ["k = 6 N ÷ 0.03 m = 200 N/m"]),
            ("المقاومة 4 Ω والتيار 3 A", ["4 Ω", "3 A"]),
            ("أسئلة الدرس (العدد 2)، للأهداف 1.", []),
            ("تقاس القوة بوحدة النيوتن (N) في التجربة", ["(N)"]),
            ("نحسب 2(y + 3) = 16 أولًا", ["2(y + 3) = 16"]),
            ("المبتدأ ← الخبر → النتيجة", [])
        })
        {
            var paragraph = new D.Paragraph(new D.ParagraphProperties { RightToLeft = true }, new D.Run(new D.RunProperties { Language = "ar-JO", Bold = true }, new D.Text(text)));
            ArabicSlideNotation.Apply(paragraph.Ancestors().FirstOrDefault() ?? new D.Shape(paragraph));
            var runs = paragraph.Elements<D.Run>().ToList();
            var found = runs.Where(x => x.RunProperties!.Language! == "en-US").Select(x => x.InnerText.Trim(ArabicNotationRuns.LeftToRightMark)).ToList();
            check(found.SequenceEqual(notation), $"notation in Arabic text: {text} [{string.Join(" | ", found)}]");
            check(paragraph.InnerText.Replace(ArabicNotationRuns.LeftToRightMark.ToString(), "") == text && runs.All(x => x.RunProperties!.Bold!.Value), $"the text and its format stay the same: {text}");
        }
        var english = new D.Paragraph(new D.ParagraphProperties { RightToLeft = false }, new D.Run(new D.RunProperties(), new D.Text("Solve 3x + 5 = 20.")));
        ArabicSlideNotation.Apply(new D.Shape(english));
        check(english.Elements<D.Run>().Count() == 1, "an English slide is not changed");

        using var deck = PresentationDocument.Open(new MemoryStream(PptxDeckRenderer.Render(new LessonDeckSpec(new DeckMeta("درس", "الرياضيات", "الصف 8", "ar", 45, "Official"), []))), false);
        check(deck.PresentationPart!.SlideMasterParts.All(x => x.SlideLayoutParts.Any() && x.SlideLayoutParts.All(y => y.SlideMasterPart == x)), "every slide layout links back to its master (Microsoft PowerPoint refuses the file otherwise)");
    }
}
