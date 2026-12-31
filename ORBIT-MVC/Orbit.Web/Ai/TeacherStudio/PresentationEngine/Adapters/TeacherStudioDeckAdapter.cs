using System.Text.RegularExpressions;
using Orbit.Web.Ai.TeacherStudio.Planning;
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

    public static LessonDeckSpec Build(TeacherStudioPage page, string subject, string grade, bool forStudents = false)
    {
        var draft = page.Draft;
        var arabic = draft.Language == "ar";
        var meta = new DeckMeta(draft.Topic, subject, grade, draft.Language, draft.DurationMinutes, draft.LessonSource);
        var slides = new List<SlideSpec> { TitleSlide(draft, subject, grade, arabic) };
        var perSlideMinutes = Math.Max(1, draft.DurationMinutes / Math.Max(1, page.Sections.Count + 1));
        var plan = TeacherStudioService.PlanOf(draft);
        foreach (var section in page.Sections)
        {
            // The timed phases become one slide each; the teacher's role and the level notes go to the speaker notes, not onto a slide.
            if (plan is not null && section.Key == LessonPlanText.Activities) slides.AddRange(PhaseSlides(section.Heading, plan, page.Sections, arabic, forStudents));
            else if (plan is null || section.Key != LessonPlanText.Differentiation) slides.Add(SectionSlide(section, arabic, perSlideMinutes));
        }
        if (page.Sources.Count > 0) slides.Add(SourcesSlide(page.Sources, arabic, perSlideMinutes));
        return new LessonDeckSpec(meta, slides);
    }

    /// <summary>An overview of the phases with their time, then one slide per phase. The text is the saved plan's own.</summary>
    private static IEnumerable<SlideSpec> PhaseSlides(string heading, LessonTeachingPlan plan, IReadOnlyList<TeacherStudioSection> sections, bool arabic, bool forStudents)
    {
        string Minutes(int value) => arabic ? $"{value} {(value is >= 3 and <= 10 ? "دقائق" : "دقيقة")}" : $"{value} min";
        var rows = new List<IReadOnlyList<string>> { arabic ? new[] { "المرحلة", "الزمن" } : new[] { "Phase", "Time" } };
        rows.AddRange(plan.Phases.Select((x, i) => (IReadOnlyList<string>)[$"{i + 1}. {x.Name}", Minutes(x.Minutes)]));
        yield return new SlideSpec(SlideLayout.ConceptTable, EmptyNotes(1), ConceptTable: new ConceptTableContent(heading, "", rows));
        var levels = Lines(LessonCitations.ForExport(sections.FirstOrDefault(x => x.Key == LessonPlanText.Differentiation)?.Body ?? "")).Where(x => x.Length > 0).ToList();
        for (var i = 0; i < plan.Phases.Count; i++)
        {
            var phase = plan.Phases[i];
            List<string> steps = [LessonCitations.ForExport(phase.Teacher), .. phase.Stage == "Elaboration" ? levels : []];
            var notes = forStudents ? EmptyNotes(phase.Minutes) : new SlideNotes(phase.Minutes, steps, phase.Stage == "Closing" && plan.Check.Length > 0 ? LessonCitations.ForExport(plan.Check) : null);
            yield return new SlideSpec(SlideLayout.Activity, notes, Activity: new ActivityContent($"{i + 1}. {phase.Name} ({Minutes(phase.Minutes)})", "", Lines(LessonCitations.ForExport(phase.Students))));
        }
    }

    private static SlideSpec TitleSlide(Orbit.Web.Data.TeacherAiDraft draft, string subject, string grade, bool arabic)
    {
        var subheading = arabic ? $"{grade} · {subject} · {draft.DurationMinutes} دقيقة" : $"{grade} · {subject} · {draft.DurationMinutes} min";
        if (General.GeneralLesson.Is(draft)) subheading += " · " + General.GeneralLesson.ShortLabel(arabic);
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
            default: // Introduction, Concepts, Examples, and any other/custom key. A native table or worked example is used ONLY when the
                     // text itself already has that shape (see ConceptRows / WorkedExample); otherwise it is rendered honestly as paragraphs.
                if (WorkedExample(section, arabic) is { } worked)
                    return new SlideSpec(SlideLayout.WorkedExample, notes, WorkedExample: worked);
                if (ConceptRows(section.Body, arabic) is { } table)
                    return new SlideSpec(SlideLayout.ConceptTable, notes, ConceptTable: table with { Heading = section.Heading });
                return new SlideSpec(SlideLayout.Section, notes,
                    Section: new SectionContent(section.Heading, Paragraphs(section.Body)));
        }
    }

    private static SlideSpec SourcesSlide(IReadOnlyList<TeacherStudioSource> sources, bool arabic, int minutes)
    {
        var heading = arabic ? "المصادر" : "Sources";
        // Arabic uses words and the Arabic comma: "v1 · pp." was read aloud letter by letter, and "1 · pp" as a product («في»).
        var lines = sources.Select(s => arabic
            ? (s.PageStart == s.PageEnd ? $"{s.Title}، الإصدار {s.Version}، الصفحة {s.PageStart}" : $"{s.Title}، الإصدار {s.Version}، الصفحات {s.PageStart} إلى {s.PageEnd}")
            : $"{s.Title} · v{s.Version} · pp. {s.PageStart}–{s.PageEnd}").ToList();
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

    // ---- Structure already present in the text (never invented) -------------------------------------------------------------------

    /// <summary>"Term (English gloss): definition" at the start of a line, e.g. «الكمية الفيزيائية (Physical Quantity): كل جزء ...».</summary>
    private static readonly Regex TermLine = new(@"^(?<term>[^:：.؟?!\n]{2,60}?)\s*(?<gloss>\([A-Za-z][A-Za-z ,'\-]{1,40}\))?\s*[:：]\s*(?<def>.{6,})$", RegexOptions.Compiled);
    /// <summary>A printed relation such as "V = l × w × h" or "F = ma": Latin symbols on both sides of one equals sign.</summary>
    private static readonly Regex Relation = new(@"(?<![A-Za-z])(?:[A-Za-zΔ][A-Za-z0-9]?\s*=\s*[A-Za-zΔπ0-9][A-Za-z0-9 ×·*/+\-πΔ²³]{0,30})", RegexOptions.Compiled);
    private static readonly Regex ExampleMarker = new(@"^(?:مثال|Example)\s*[0-9]*\s*[:：]\s*", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SolutionMarker = new(@"(?:الحل|Solution)\s*[:：]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex FindMarker = new(@"(?:المطلوب|Find)\s*[:：]", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// A native, editable concept table when at least two lines of the section are written as "term: definition". The rows are
    /// those lines exactly (term, then definition); other lines stay out of the table, and a printed relation becomes the callout.
    /// </summary>
    internal static ConceptTableContent? ConceptRows(string body, bool arabic)
    {
        var lines = body.Replace("\r", "").Split('\n').Select(l => LeadingMarker.Replace(l.Trim(), "").Trim()).Where(l => l.Length > 0).ToList();
        var rows = new List<IReadOnlyList<string>>();
        foreach (var line in lines)
            if (TermLine.Match(line) is { Success: true } m && !m.Groups["term"].Value.Contains('=') && m.Groups["term"].Value.Split(' ').Length <= 6)
                rows.Add([(m.Groups["term"].Value.Trim() + (m.Groups["gloss"].Success ? " " + m.Groups["gloss"].Value : "")).Trim(), m.Groups["def"].Value.Trim()]);
        if (rows.Count < 2) return null;
        var relation = lines.Select(l => Relation.Match(l)).FirstOrDefault(m => m.Success)?.Value.Trim();
        var header = arabic ? new[] { "المفهوم", "التعريف" } : new[] { "Concept", "Definition" };
        return new ConceptTableContent("", "", [header, .. rows],
            relation is null ? null : (arabic ? "العلاقة" : "Relation"), relation);
    }

    /// <summary>
    /// A worked-example slide when the section itself writes one: an example statement, then "الحل:" / "Solution:". The statement is
    /// the Given box, an explicit "المطلوب:" / "Find:" part the Find box, each sentence of the solution a step (a step with a printed
    /// relation is shown as a formula), and the last step the answer. Only the first example of the section is used.
    /// </summary>
    internal static WorkedExampleContent? WorkedExample(TeacherStudioSection section, bool arabic)
    {
        var text = section.Body.Replace("\r", "");
        var solution = SolutionMarker.Match(text);
        if (!solution.Success) return null;
        var statement = text[..solution.Index];
        var start = statement.LastIndexOf(arabic ? "مثال" : "Example", StringComparison.OrdinalIgnoreCase);
        if (start < 0) return null;
        statement = ExampleMarker.Replace(statement[start..].Trim(), "").Trim();
        var rest = text[(solution.Index + solution.Length)..];
        var next = Regex.Match(rest, @"\n\s*(?:-|\*|•)?\s*(?:مثال|Example)", RegexOptions.IgnoreCase);
        if (next.Success) rest = rest[..next.Index];
        var find = "";
        if (FindMarker.Match(statement) is { Success: true } f) { find = statement[(f.Index + f.Length)..].Trim(); statement = statement[..f.Index].Trim(); }
        var steps = Regex.Split(rest.Trim(), @"(?<=[.؛;])\s+|\n+").Select(x => LeadingMarker.Replace(x.Trim(), "").Trim()).Where(x => x.Length > 1)
            .Select(x => new WorkedStep(x, Relation.IsMatch(x) && x.Length <= 60)).ToList();
        if (statement.Length < 8 || steps.Count == 0) return null;
        var answer = steps[^1].Text;
        return new WorkedExampleContent(section.Heading, statement, find,
            steps.Count > 1 ? steps[..^1] : [], answer);
    }
}
