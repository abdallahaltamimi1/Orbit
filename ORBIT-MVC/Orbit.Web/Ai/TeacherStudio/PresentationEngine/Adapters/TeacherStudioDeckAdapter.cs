using System.Text.RegularExpressions;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model;

namespace Orbit.Web.Ai.TeacherStudio.PresentationEngine.Adapters;

/// <summary>
/// Builds a <see cref="LessonDeckSpec"/> from a real, saved <see cref="TeacherStudioPage"/> - today's flat
/// <see cref="TeacherStudioSection"/> list (see docs/CREATE-LESSON-PRESENTATION-ENGINE-ARCHITECTURE.md section 5,
/// phasing step 1). Nothing here invents lesson content: every field is either copied straight from the real
/// draft/section/source data, a plain reformatting of it (splitting an already-written list onto its own lines,
/// dropping markdown decoration the same way <see cref="TeacherStudioParser"/> already does for headings), or an
/// honest empty/neutral default (an empty hook question, one shared neutral icon) where the richer content
/// contract needs a field today's data has no real answer for. Sections whose real shape (table rows, flowchart
/// nodes, a Given/Find/Steps/Answer worked example) cannot be read off free text without guessing render as the
/// plain <see cref="SlideLayout.Section"/> fallback instead of being forced into a layout that would misrepresent
/// them. The richer, Codex-produced content contract (real ObjectivesGrid icons, ConceptTable, Flowchart,
/// WorkedExample, RealLifeScene, a real notes/model-answer split) is still future work - see that doc's section 5.
/// </summary>
public static class TeacherStudioDeckAdapter
{
    private const string NeutralIcon = "book-open";
    private const string BulletIcon = "check";
    private static readonly Regex LeadingMarker = new(@"^[ \t]*(?:[-*•][ \t]+|\d{1,2}[.)\-][ \t]+)", RegexOptions.Compiled);

    public static LessonDeckSpec Build(TeacherStudioPage page, string subject, string grade)
    {
        var draft = page.Draft;
        var arabic = draft.Language == "ar";
        var meta = new DeckMeta(draft.Topic, subject, grade, draft.Language, draft.DurationMinutes, draft.LessonSource);
        var slides = new List<SlideSpec> { TitleSlide(draft, subject, grade, arabic) };
        var perSlideMinutes = Math.Max(1, draft.DurationMinutes / Math.Max(1, page.Sections.Count + 1));
        foreach (var section in page.Sections) slides.Add(SectionSlide(section, arabic, perSlideMinutes));
        if (page.Sources.Count > 0) slides.Add(SourcesSlide(page.Sources, arabic, perSlideMinutes));
        return new LessonDeckSpec(meta, slides);
    }

    private static SlideSpec TitleSlide(Orbit.Web.Data.TeacherAiDraft draft, string subject, string grade, bool arabic)
    {
        var subheading = $"{grade} · {subject} · {draft.DurationMinutes} min";
        var content = new TitleContent(draft.Topic, subheading, "", NeutralIcon);
        return new SlideSpec(SlideLayout.Title, EmptyNotes(draft.DurationMinutes), Title: content);
    }

    private static SlideSpec SectionSlide(TeacherStudioSection section, bool arabic, int minutes)
    {
        // Slides show clean text (step 2): ORBIT's internal citation markers stay in the draft and its Word export; the closing Sources
        // slide still lists every cited passage.
        section = section with { Body = LessonCitations.ForExport(section.Body) };
        var lines = Lines(section.Body);
        var notes = EmptyNotes(minutes);
        switch (section.Key)
        {
            case "Objectives":
                var objectives = lines.Select(line => new Objective(BulletIcon, line)).ToList();
                return new SlideSpec(SlideLayout.ObjectivesGrid, notes,
                    ObjectivesGrid: new ObjectivesGridContent(section.Heading, objectives));
            case "Activities":
                return new SlideSpec(SlideLayout.Activity, notes,
                    Activity: new ActivityContent(section.Heading, "", lines));
            case "Summary":
                return new SlideSpec(SlideLayout.Summary, notes,
                    Summary: new SummaryContent(section.Heading, lines));
            case "Assessment":
                var questions = lines.Select(line => new AssessmentQuestion(line)).ToList();
                return new SlideSpec(SlideLayout.Assessment, notes,
                    Assessment: new AssessmentContent(section.Heading, questions));
            default: // Introduction, Concepts, Examples, and any other/custom key: no real table/flowchart/
                     // worked-example structure exists in free text, so render it honestly as paragraphs.
                return new SlideSpec(SlideLayout.Section, notes,
                    Section: new SectionContent(section.Heading, Paragraphs(section.Body)));
        }
    }

    private static SlideSpec SourcesSlide(IReadOnlyList<TeacherStudioSource> sources, bool arabic, int minutes)
    {
        var heading = arabic ? "المصادر" : "Sources";
        var lines = sources.Select(s => $"{s.Title} · v{s.Version} · pp. {s.PageStart}–{s.PageEnd}").ToList();
        return new SlideSpec(SlideLayout.Section, EmptyNotes(minutes), Section: new SectionContent(heading, lines));
    }

    private static SlideNotes EmptyNotes(int minutes) => new(minutes, []);

    /// <summary>Non-empty lines, each stripped of a leading bullet/number marker (the renderer draws its own
    /// numbering for Activity/Assessment, and a plain list item needs no marker of its own). A body with no line
    /// breaks at all becomes one single-item list - an honest fallback, not a parsing failure.</summary>
    private static List<string> Lines(string body) =>
        body.Split('\n').Select(line => LeadingMarker.Replace(line.Trim(), "").Trim())
            .Where(line => line.Length > 0).ToList() is { Count: > 0 } lines ? lines : [body.Trim()];

    /// <summary>Paragraphs for the free-text fallback: split on a blank line first (a real paragraph break), and
    /// only fall back to single line breaks when the body has none - never splits inside a sentence.</summary>
    private static List<string> Paragraphs(string body)
    {
        var blocks = Regex.Split(body.Trim(), @"\r?\n\s*\r?\n").Select(b => b.Trim()).Where(b => b.Length > 0).ToList();
        if (blocks.Count > 1) return blocks;
        var lines = body.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        return lines.Count > 0 ? lines : [body.Trim()];
    }
}
