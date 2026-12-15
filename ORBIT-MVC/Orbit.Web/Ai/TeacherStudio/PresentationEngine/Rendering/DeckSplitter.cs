using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model;

namespace Orbit.Web.Ai.TeacherStudio.PresentationEngine.Rendering;

/// <summary>
/// Splits a slide whose content would overflow its layout into several slides, each a complete layout of the
/// same kind, before any renderer sees it - so PPTX, DOCX and the HTML preview split identically and stay
/// consistent with each other. This is item-boundary splitting (never mid-sentence, mid-row or mid-step), the
/// deterministic replacement for the old character/line-count splitter (see
/// docs/CREATE-LESSON-EXPORT-REDESIGN-PROPOSAL.md finding 9).
/// </summary>
public static class DeckSplitter
{
    public static LessonDeckSpec Split(LessonDeckSpec deck)
    {
        var slides = new List<SlideSpec>();
        foreach (var slide in deck.Slides) slides.AddRange(SplitSlide(slide));
        return deck with { Slides = slides };
    }

    private static IEnumerable<SlideSpec> SplitSlide(SlideSpec slide)
    {
        switch (slide.Layout)
        {
            case SlideLayout.ObjectivesGrid when slide.ObjectivesGrid is { } g:
                return Chunk(g.Objectives, 6, (items, part, total) => slide with
                { ObjectivesGrid = g with { Heading = Suffix(g.Heading, part, total), Objectives = items } });

            case SlideLayout.ConceptTable when slide.ConceptTable is { } t:
                // Keep the header row (index 0) on every part; chunk only the data rows.
                var header = t.Rows[0];
                var dataRows = t.Rows.Skip(1).ToList();
                return Chunk(dataRows, 6, (items, part, total) => slide with
                {
                    ConceptTable = t with
                    {
                        Heading = Suffix(t.Heading, part, total),
                        Rows = new List<IReadOnlyList<string>> { header }.Concat(items).ToList(),
                        CalloutLabel = part == total ? t.CalloutLabel : null,
                        CalloutFormula = part == total ? t.CalloutFormula : null,
                    }
                });

            case SlideLayout.WorkedExample when slide.WorkedExample is { } w:
                return Chunk(w.Steps, 6, (items, part, total) => slide with
                { WorkedExample = w with { Heading = Suffix(w.Heading, part, total), Steps = items, Answer = part == total ? w.Answer : "" } });

            case SlideLayout.Activity when slide.Activity is { } a:
                return Chunk(a.Steps, 5, (items, part, total) => slide with
                { Activity = a with { Heading = Suffix(a.Heading, part, total), Steps = items } });

            case SlideLayout.Assessment when slide.Assessment is { } asmt:
                return Chunk(asmt.Questions, 5, (items, part, total) => slide with
                { Assessment = asmt with { Heading = Suffix(asmt.Heading, part, total), Questions = items } });

            case SlideLayout.Summary when slide.Summary is { } s:
                return Chunk(s.Points, 5, (items, part, total) => slide with
                { Summary = s with { Heading = Suffix(s.Heading, part, total), Points = items } });

            case SlideLayout.Section when slide.Section is { } sec:
                return Chunk(sec.Paragraphs, 5, (items, part, total) => slide with
                { Section = sec with { Heading = Suffix(sec.Heading, part, total), Paragraphs = items } });

            case SlideLayout.Flowchart when slide.Flowchart is { } f:
                // Nodes/edges stay together (the chain must read as one diagram); only extra worked examples split off.
                if (f.Examples is null || f.Examples.Count <= 3) return new[] { slide };
                var firstPart = slide with { Flowchart = f with { Examples = f.Examples.Take(3).ToList() } };
                var restExamples = f.Examples.Skip(3).ToList();
                var continuation = slide with
                {
                    Flowchart = f with { Heading = Suffix(f.Heading, 2, 2), Nodes = f.Nodes, EdgeLabels = f.EdgeLabels, Examples = restExamples }
                };
                return new[] { firstPart, continuation };

            default:
                return new[] { slide };
        }
    }

    private static IEnumerable<SlideSpec> Chunk<T>(IReadOnlyList<T> items, int maxPerSlide,
        Func<IReadOnlyList<T>, int, int, SlideSpec> build)
    {
        if (items.Count <= maxPerSlide) { yield return build(items, 1, 1); yield break; }
        var total = (int)Math.Ceiling(items.Count / (double)maxPerSlide);
        for (var part = 1; part <= total; part++)
            yield return build(items.Skip((part - 1) * maxPerSlide).Take(maxPerSlide).ToList(), part, total);
    }

    private static string Suffix(string heading, int part, int total) => total <= 1 ? heading : $"{heading} ({part}/{total})";
}
