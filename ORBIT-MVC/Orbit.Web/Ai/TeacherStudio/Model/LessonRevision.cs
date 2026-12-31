using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Orbit.Ai.Text;
using Orbit.Web.Ai.TeacherStudio.Planning;

namespace Orbit.Web.Ai.TeacherStudio.Model;

/// <summary>
/// Reads the canonical lesson of a saved lesson, and carries ids and checks over a change. An item whose text is the same keeps both. An item that was
/// corrected keeps its id and loses its check. What an item's check says is decided here and nowhere else.
/// </summary>
public static partial class LessonRevision
{
    /// <summary>At least this share of two texts' words is common when one is a correction of the other. Below it the text is a new item.</summary>
    private const double SameItem = 0.5;

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"(?m)^\s*(?:[-*•–]|\d{1,2}[.)])\s+")] private static partial Regex ListMarks();
    [GeneratedRegex(@"[\p{L}\p{M}\p{N}]+")] private static partial Regex Word();

    /// <summary>
    /// The canonical lesson of a page. The stored one when the text is still the text it was written with, and then no text is read at all. Otherwise the
    /// text is read, and only what is the same keeps its check. A lesson saved before the model existed is read the same way: nothing is claimed about it.
    /// </summary>
    public static EducationalLesson Of(TeacherStudioPage page)
    {
        if (page.Lesson is { } known) return known;
        var assessment = TeacherAssessment.Read(page.Draft.AssessmentJson);
        var plan = TeacherStudioService.PlanOf(page.Draft);
        var stored = EducationalLesson.FromJson(assessment.Lesson);
        if (stored is null || stored.TextHash != Hash(page.Sections, plan, assessment) || stored.Phases.Count != (plan?.Phases.Count ?? 0))
            return Revise(stored, page.Sections, page.Sources, page.Draft, assessment, plan, LessonChange.Other);
        var lesson = Fill(stored, page.Sources, page.Draft, plan) with
        {
            Phases = stored.Phases.Select((x, i) => x with { Phase = plan!.Phases[i] }).ToList(),
            Worksheet = stored.Worksheet.Select(x => x with { Activity = assessment.Activities.FirstOrDefault(y => y.Id == x.Id) }).ToList()
        };
        return lesson with { Assessment = Questions(stored, lesson.Objectives, assessment) };
    }

    /// <summary>The lesson after a change, from its new text.</summary>
    /// <param name="before">The lesson before the change. Null for a new lesson, or when there is nothing to compare with.</param>
    internal static EducationalLesson Revise(EducationalLesson? before, IReadOnlyList<TeacherStudioSection> sections, IReadOnlyList<TeacherStudioSource> sources, Data.TeacherAiDraft draft,
        TeacherAssessment assessment, LessonTeachingPlan? plan, LessonChange change)
    {
        var arabic = draft.Language == "ar";
        var now = Fill(LessonTextAdapter.Read(sections, assessment, plan, arabic), sources, draft, plan);
        // Every id of the lesson before stays taken, and the ids of questions and worksheet activities are their own.
        var taken = (before?.Items().Select(x => x.Id) ?? []).Concat(assessment.Questions.Select(x => x.Id)).Concat(assessment.Activities.Select(x => x.Id)).ToHashSet();
        var names = new Dictionary<string, string>();
        // The numbers of markers saved before they were stable do not name a source with certainty.
        var known = LessonCitations.HasStableMarkers(sources) ? now.References.Select(x => x.Id).ToHashSet() : [];
        // A doubt belongs to its own part while that part is unchanged. After that its text decides, so a doubted line cannot be hidden by moving it.
        var all = now.Items().ToList();
        var findings = Located(assessment, id => before?.Find(id) is { } part && all.Any(x => x.GetType() == part.GetType() && Same(x, part, arabic)));

        static Dictionary<string, string> SectionsOf(EducationalLesson? lesson) => (lesson?.Outline ?? []).SelectMany(x => x.Items.Where(id => id.Length > 0).Select(id => (id, x.Key))).ToDictionary(x => x.id, x => x.Key);
        var (earlierSections, newSections) = (SectionsOf(before), SectionsOf(now));

        List<T> Carry<T>(string prefix, IReadOnlyList<T>? old, IEnumerable<T> items) where T : LessonItem
        {
            var list = items.ToList();
            var match = Match((old ?? []).Cast<LessonItem>().ToList(), list, (o, n) => earlierSections.GetValueOrDefault(old![o].Id) == newSections.GetValueOrDefault(list[n].Id), arabic);
            return list.Select((item, i) =>
            {
                var earlier = match[i] is { } at ? old![at] : null;
                var id = earlier?.Id ?? (item is WorksheetItem ? item.Id : NewId(prefix, item, arabic, taken));
                names[item.Id] = id;
                return (T)((LessonItem)item with { Id = id, Check = Check(item, earlier, arabic, known, findings, change), Serves = earlier?.Serves });
            }).ToList();
        }

        var result = now with
        {
            Objectives = Carry("obj", before?.Objectives, now.Objectives), Claims = Carry("claim", before?.Claims, now.Claims), Explanations = Carry("exp", before?.Explanations, now.Explanations),
            Definitions = Carry("def", before?.Definitions, now.Definitions), Formulas = Carry("formula", before?.Formulas, now.Formulas), Examples = Carry("example", before?.Examples, now.Examples),
            Misconceptions = Carry("mistake", before?.Misconceptions, now.Misconceptions), Diagrams = Carry("diagram", before?.Diagrams, now.Diagrams),
            Experiments = Carry("experiment", before?.Experiments, now.Experiments), Notes = Carry("note", before?.Notes, now.Notes),
            Phases = Carry("phase", before?.Phases, (plan?.Phases ?? []).Select((x, i) => new PhaseItem(Print(x.Teacher + "\n" + x.Students)) { Id = "phase-new-" + i, Phase = x })),
            TextHash = Hash(sections, plan, assessment)
        };
        // A worksheet activity is matched by its own id, never by its words.
        result = result with
        {
            Worksheet = assessment.Activities.Select(x =>
            {
                var item = new WorksheetItem(Print(x.Title + "\n" + x.Steps)) { Id = x.Id, Activity = x };
                return item with { Check = Check(item, before?.Worksheet.FirstOrDefault(y => y.Id == x.Id), arabic, known, findings, change) };
            }).ToList(),
            Outline = result.Outline.Select(x => x with { Items = x.Items.Select(id => id.Length == 0 ? "" : names[id]).ToList() }).ToList()
        };
        return Linked(result) with { Assessment = Questions(before, result.Objectives, assessment) };
    }

    /// <summary>
    /// The canonical lesson of a newly generated lesson, straight from its typed parts: no text is read. The ids are given here and the checks come from
    /// ORBIT's verdicts; an open point still wins over them, and an item without a source for every statement is never called verified. Null when the text
    /// that every page shows is not exactly what these parts write; the caller then reads the text.
    /// </summary>
    internal static EducationalLesson? Adopt(EducationalLesson generated, IReadOnlyList<TeacherStudioSection> sections, IReadOnlyList<TeacherStudioSource> sources, Data.TeacherAiDraft draft,
        TeacherAssessment assessment, LessonTeachingPlan plan)
    {
        var arabic = draft.Language == "ar";
        var now = Fill(generated, sources, draft, plan);
        if (!LessonTextAdapter.Write(now).Select(x => (x.Key, x.Heading, x.Body)).SequenceEqual(sections.Select(x => (x.Key, x.Heading, LessonTextAdapter.Body(x.Body))))) return null;
        var taken = new HashSet<string>();
        var names = new Dictionary<string, string>();
        var known = now.References.Select(x => x.Id).ToHashSet();
        var parts = now.Items().Select(x => x.Id).ToHashSet();
        var findings = Located(assessment, parts.Contains);
        List<T> Named<T>(string prefix, IEnumerable<T> items) where T : LessonItem => items.Select(item =>
        {
            var id = names[item.Id] = NewId(prefix, item, arabic, taken);
            var check = Check(item, null, arabic, known, findings, LessonChange.Checked);
            // The rule of the citations and ORBIT's verdict must both hold.
            if (check.Status == ItemStatus.Verified) check = item.Check.Status == ItemStatus.Verified ? item.Check : new(ItemStatus.NotProven);
            return (T)((LessonItem)item with { Id = id, Check = check });
        }).ToList();
        now = now with
        {
            Objectives = Named("obj", now.Objectives), Claims = Named("claim", now.Claims), Explanations = Named("exp", now.Explanations), Definitions = Named("def", now.Definitions),
            Formulas = Named("formula", now.Formulas), Examples = Named("example", now.Examples), Misconceptions = Named("mistake", now.Misconceptions), Diagrams = Named("diagram", now.Diagrams),
            Experiments = Named("experiment", now.Experiments), Notes = Named("note", now.Notes),
            Phases = Named("phase", plan.Phases.Select((x, i) => new PhaseItem(Print(x.Teacher + "\n" + x.Students)) { Id = "phase-new-" + i, Phase = x })), TextHash = Hash(sections, plan, assessment)
        };
        now = now with { Outline = now.Outline.Select(x => x with { Items = x.Items.Select(id => id.Length == 0 ? "" : names[id]).ToList() }).ToList() };
        // The open points keep their parts under the new ids.
        if (assessment.Verification is { } verification) verification.Findings = verification.Findings.Select(x => x.ItemId is { } id ? x with { ItemId = names.GetValueOrDefault(id) } : x).ToList();
        List<T> Serving<T>(IReadOnlyList<T> items) where T : LessonItem => items.Select(x => x.Serves is { } keys ? (T)((LessonItem)x with { Serves = keys.Select(names.GetValueOrDefault).OfType<string>().ToList() }) : x).ToList();
        return now with { Claims = Serving(now.Claims), Explanations = Serving(now.Explanations), Examples = Serving(now.Examples) };
    }

    /// <summary>The lesson without links to objectives that are no longer there.</summary>
    private static EducationalLesson Linked(EducationalLesson lesson)
    {
        var known = lesson.Objectives.Select(x => x.Id).ToHashSet();
        List<T> Each<T>(IReadOnlyList<T> items) where T : LessonItem => items.Select(x => x.Serves is { } ids && !ids.All(known.Contains) ? (T)((LessonItem)x with { Serves = ids.Where(known.Contains).ToList() }) : x).ToList();
        return lesson with { Claims = Each(lesson.Claims), Explanations = Each(lesson.Explanations), Examples = Each(lesson.Examples) };
    }

    private static EducationalLesson Fill(EducationalLesson lesson, IReadOnlyList<TeacherStudioSource> sources, Data.TeacherAiDraft draft, LessonTeachingPlan? plan) => lesson with
    {
        Profile = new(draft.Topic, draft.Language, draft.SubjectCode, draft.GradeCode, draft.DurationMinutes), Plan = plan,
        References = sources.Select((x, i) => new CurriculumReference($"S{i + 1}", x.SourceId, x.Version, x.Title, x.PageStart, x.PageEnd)).ToList()
    };

    // ---- Questions -----------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The questions with the objective each one checks. A question stays with its objective when objectives are moved or corrected; when its objective was
    /// removed or replaced by another one, it checks none, so the new objective is reported as unchecked.
    /// </summary>
    private static List<AssessmentItem> Questions(EducationalLesson? before, IReadOnlyList<LearningObjective> objectives, TeacherAssessment assessment) =>
        assessment.Questions.Select(q =>
        {
            var link = before?.Assessment.FirstOrDefault(x => x.Id == q.Id)?.ObjectiveId;
            var objective = link is not null ? objectives.FirstOrDefault(x => x.Id == link)
                : q.Objective is { } number && number >= 1 && number <= objectives.Count ? objectives[number - 1] : null;
            return new AssessmentItem(objective?.Id)
            {
                Id = q.Id, Check = CheckOf(q),
                Question = q with { Objective = objective is null ? null : objectives.ToList().IndexOf(objective) + 1 }
            };
        }).ToList();

    /// <summary>The state a question already records (<see cref="QuestionCheck"/>), in the words of an item.</summary>
    private static ItemCheck CheckOf(TeacherQuestion q) => q.Check switch
    {
        QuestionCheck.Confirmed => new(ItemStatus.Verified, ItemCheck.ByAnswerKey),
        QuestionCheck.Teacher => new(ItemStatus.TeacherApproved),
        QuestionCheck.Review => new(ItemStatus.NeedsReview, Rule: q.CheckReason),
        // Older sets: a question without a source was written by the teacher.
        _ => new(q.Source is null ? ItemStatus.TeacherApproved : ItemStatus.NotRecorded)
    };

    /// <summary>The open points with a place in the lesson. One whose part is no longer <paramref name="known"/> loses its id and is found by its text.</summary>
    private static List<LessonFinding> Located(TeacherAssessment assessment, Func<string, bool> known) =>
        (assessment.Verification?.Findings ?? []).Where(x => x is { Located: true, Blocks: true }).Select(x => x.ItemId is { } id && !known(id) ? x with { ItemId = null } : x).ToList();

    /// <summary>Whether an open point is about this item: it names it, or it names none and the item holds its text.</summary>
    private static bool IsAbout(LessonFinding finding, string? id, string text) => (finding.ItemId is null || finding.ItemId == id) && LessonVerification.Holds(text, finding.Text);

    // ---- The check of one item --------------------------------------------------------------------------------------------------------------

    private static ItemCheck Check(LessonItem item, LessonItem? earlier, bool arabic, IReadOnlySet<string> known, IReadOnlyList<LessonFinding> findings, LessonChange change)
    {
        var text = Plain(item, arabic);
        var about = findings.Where(x => IsAbout(x, earlier?.Id ?? item.Id, text)).ToList();
        // An open doubt always wins, whoever wrote the rest of the item.
        if (about.FirstOrDefault(x => !x.Accepted) is { } open) return new(ItemStatus.NeedsReview, Rule: open.Rule, Reason: open.Reason, FindingId: open.Id);
        if (earlier is not null && Same(item, earlier, arabic))
            return earlier.Check.Status != ItemStatus.NeedsReview ? earlier.Check : new(about.Count > 0 ? ItemStatus.TeacherApproved : ItemStatus.NotRecorded);
        if (change == LessonChange.Teacher) return new(ItemStatus.TeacherEdited);
        // What the teacher accepted in a lesson without a stored model.
        if (change == LessonChange.Other && earlier is null && about.Count > 0) return new(ItemStatus.TeacherApproved);
        var statements = item.Statements().Where(x => x.Length > 0).ToList();
        if (statements.Count == 0) return new(ItemStatus.NotRequired);
        if (change != LessonChange.Checked) return new(ItemStatus.NotRecorded);
        return statements.All(x => LessonItem.CitationsIn(x) is { Count: > 0 } cited && cited.All(known.Contains)) ? new(ItemStatus.Verified, ItemCheck.BySource) : new(ItemStatus.NotProven);
    }

    /// <summary>The lesson after the teacher took one item as it is, or null when there is nothing to approve. Its open points are accepted with it.</summary>
    public static EducationalLesson? Approve(EducationalLesson lesson, string id, LessonVerification? verification)
    {
        if (lesson.Find(id) is not { Check.Status: ItemStatus.NeedsReview or ItemStatus.TeacherEdited or ItemStatus.NotRecorded or ItemStatus.NotProven } item || item is AssessmentItem) return null;
        var arabic = lesson.Profile.Language == "ar";
        if (verification is not null)
            verification.Findings = verification.Findings.Select(x => x is { Located: true, Blocks: true } && (x.ItemId is { } part && lesson.Find(part) is null ? x with { ItemId = null } : x) is var point && IsAbout(point, id, Plain(item, arabic)) ? x with { Accepted = true } : x).ToList();
        List<T> In<T>(IReadOnlyList<T> list) where T : LessonItem => list.Select(x => x.Id == id ? (T)((LessonItem)x with { Check = new(ItemStatus.TeacherApproved) }) : x).ToList();
        return lesson with
        {
            Objectives = In(lesson.Objectives), Claims = In(lesson.Claims), Explanations = In(lesson.Explanations), Definitions = In(lesson.Definitions), Formulas = In(lesson.Formulas),
            Examples = In(lesson.Examples), Misconceptions = In(lesson.Misconceptions), Diagrams = In(lesson.Diagrams), Experiments = In(lesson.Experiments), Notes = In(lesson.Notes),
            Phases = In(lesson.Phases), Worksheet = In(lesson.Worksheet)
        };
    }

    // ---- Which item is which ----------------------------------------------------------------------------------------------------------------

    private static string Plain(LessonItem item, bool arabic) =>
        Spaces().Replace(ListMarks().Replace(LessonTextAdapter.Write(item, arabic), ""), " ").Trim();

    private static string? PrintOf(LessonItem item) => item switch { PhaseItem x => x.Print, WorksheetItem x => x.Print, _ => null };

    private static bool Same(LessonItem a, LessonItem b, bool arabic) => PrintOf(a) is { } print ? print == PrintOf(b) : Plain(a, arabic) == Plain(b, arabic);

    /// <summary>
    /// For each new item the place of the earlier item it continues, or null. The same section comes first, with the same text and then the closest
    /// correction, because one sentence may stand in two sections; then the other sections, for a line that was moved.
    /// </summary>
    private static int?[] Match(IReadOnlyList<LessonItem> old, IReadOnlyList<LessonItem> now, Func<int, int, bool> sameSection, bool arabic)
    {
        var match = new int?[now.Count];
        var free = Enumerable.Range(0, old.Count).ToList();
        HashSet<string> Words(LessonItem item) => Word().Matches(ArabicText.Normalize(Plain(item, arabic))).Select(x => x.Value).ToHashSet();
        var (before, after) = (old.Select(Words).ToList(), now.Select(Words).ToList());
        double Shared(int o, int n) => before[o].Count + after[n].Count is > 0 and var all ? 2.0 * before[o].Count(after[n].Contains) / all : 0;
        foreach (var near in new[] { true, false })
        {
            for (var n = 0; n < now.Count; n++)
                if (match[n] is null && free.FindIndex(o => (!near || sameSection(o, n)) && Same(now[n], old[o], arabic)) is >= 0 and var at) { match[n] = free[at]; free.RemoveAt(at); }
            foreach (var (o, n, _) in (from o in free from n in Enumerable.Range(0, now.Count) where match[n] is null && (!near || sameSection(o, n)) let shared = Shared(o, n) where shared >= SameItem
                                       orderby shared descending, Math.Abs(o - n), n select (o, n, shared)).ToList())
                if (match[n] is null && free.Remove(o)) match[n] = o;
        }
        return match;
    }

    /// <summary>An id made from the text, so a lesson that is only read, never saved, has the same ids every time.</summary>
    private static string NewId(string prefix, LessonItem item, bool arabic, HashSet<string> taken)
    {
        var name = prefix + "-" + Print(PrintOf(item) ?? Plain(item, arabic))[..8];
        var id = name;
        for (var i = 2; !taken.Add(id); i++) id = $"{name}-{i}";
        return id;
    }

    private static string Print(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    /// <summary>Everything a check depends on: the text of the sections, the tasks of the phases, the worksheet activities and the open points.</summary>
    private static string Hash(IReadOnlyList<TeacherStudioSection> sections, LessonTeachingPlan? plan, TeacherAssessment assessment) => Print(JsonSerializer.Serialize(new[]
    {
        sections.Select(x => $"{x.Key}\n{x.Heading}\n{LessonTextAdapter.Body(x.Body)}"), (plan?.Phases ?? []).Select(x => $"{x.Stage}\n{x.Strategy}\n{x.Name}\n{x.Minutes}\n{x.Teacher}\n{x.Students}"),
        assessment.Activities.Select(x => $"{x.Id}\n{x.Title}\n{x.Steps}"), (assessment.Verification?.Findings ?? []).Select(x => $"{x.Id}\n{x.Accepted}")
    }));
}
