using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Orbit.Ai.Rag;
using Orbit.Ai.Text;
using Orbit.Web.Ai.TeacherStudio.Model;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>What is known about the answer key of a question (<see cref="TeacherQuestion.Check"/>).</summary>
public static class QuestionCheck
{
    /// <summary>ORBIT calculated the key, or a source sentence answers the question with it.</summary>
    public const string Confirmed = "confirmed";
    /// <summary>The teacher wrote, edited or accepted the question.</summary>
    public const string Teacher = "teacher";
    /// <summary>The key could not be proven; CheckReason says why. The question is kept for the teacher only.</summary>
    public const string Review = "review";
}

/// <summary>One open point of a lesson. Rule is one of the names in <see cref="ContentFinding"/>, or <see cref="More"/>.</summary>
/// <param name="Located">Whether the text was found in the lesson when it was stored. Such a point closes by itself when the teacher rewrites the line.</param>
/// <param name="ItemId">The part of the lesson it is about. Null when it is not known, as in lessons saved before it was recorded: then the text decides.</param>
public sealed record LessonFinding(string Id, string Rule, string Text, string? Reason, bool Located, bool Accepted = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ItemId = null)
{
    /// <summary>There were more open lines than are listed.</summary>
    public const string More = "More";
    /// <summary>A line that is not in the lesson is only information: nothing unverified can reach a student through it.</summary>
    [JsonIgnore] public bool Blocks => Rule != ContentFinding.LeftOut;
}

/// <summary>
/// The open points of a generated lesson, stored with its questions (TeacherAiDraft.AssessmentJson). Only the points are stored; whether the lesson is
/// ready is worked out from the saved lesson every time (<see cref="LessonOutcome"/>), so it cannot be out of date.
/// </summary>
public sealed partial class LessonVerification
{
    private const int MaxFindings = 12, MaxText = 200, MaxReason = 120;
    [GeneratedRegex(@"\[S\d+\]")] private static partial Regex Marker();
    [GeneratedRegex(@"[\p{L}\p{Nd}]+")] private static partial Regex Word();

    /// <summary>True when the lesson was checked by these rules as a whole. False for an older lesson of which only a part was written again.</summary>
    public bool Complete { get; set; }
    public List<LessonFinding> Findings { get; set; } = [];

    private static string Plain(string text) => " " + string.Join(' ', Word().Matches(ArabicText.Normalize(Marker().Replace(text, " "))).Select(x => x.Value)) + " ";
    private static bool Contains(IEnumerable<string> texts, string part) => Plain(part) is { Length: > 2 } wanted && texts.Any(x => Plain(x).Contains(wanted, StringComparison.Ordinal));
    private static string Short(string text, int max) => text.Length <= max ? text : text[..(text.LastIndexOf(' ', max) is > 20 and var space ? space : max)];

    /// <summary>Adds the findings of a new text, and forgets the points whose line is no longer in the lesson.</summary>
    public static LessonVerification Add(LessonVerification? before, IReadOnlyList<ContentFinding> found, IReadOnlyList<TeacherStudioSection> sections, bool complete)
    {
        var texts = sections.Select(x => x.Body).ToList();
        var all = (before?.Findings ?? []).Where(x => !x.Located || Contains(texts, x.Text)).ToList();
        foreach (var item in found.OrderBy(x => x.Rule == ContentFinding.LeftOut))
        {
            var text = Short(item.Text, MaxText);
            if (all.Any(x => x.Rule == item.Rule && x.Text == text && x.ItemId == item.ItemId && !x.Accepted)) continue;
            if (all.Count >= MaxFindings)
            {
                // What does not fit is never forgotten silently.
                if (item.Rule != ContentFinding.LeftOut && all.All(x => x.Rule != LessonFinding.More || x.Accepted)) all.Add(new(TeacherStudioService.NewItemId(), LessonFinding.More, "", null, false));
                continue;
            }
            all.Add(new(TeacherStudioService.NewItemId(), item.Rule, text, item.Reason is null ? null : Short(item.Reason, MaxReason),
                item.Rule != ContentFinding.LeftOut && Contains(texts, text), ItemId: item.ItemId));
        }
        return new() { Complete = complete || before?.Complete == true, Findings = all };
    }

    /// <summary>
    /// The points that still stand: not accepted by the teacher, and their line is still in <paramref name="texts"/>. A point without a place in the
    /// lesson stands until the teacher accepts it.
    /// </summary>
    public IReadOnlyList<LessonFinding> Open(IReadOnlyList<string> texts) => Findings.Where(x => x.Blocks && !x.Accepted && (!x.Located || Contains(texts, x.Text))).ToList();

    /// <summary>Whether a text contains <paramref name="part"/>, whatever its markers, punctuation and letter forms.</summary>
    public static bool Holds(string text, string part) => Contains([text], part);
}

/// <summary>
/// The result of checking a saved lesson, in one word. Lessons that failed are never saved, so those results are the statuses of the generation
/// itself (NoRelevantSources, Rejected, InvalidModelOutput ...).
/// </summary>
public static class LessonOutcome
{
    /// <summary>Every statement and key passed ORBIT's checks, and every objective has a confirmed question. No part rests on the teacher's word alone.</summary>
    public const string Verified = "Verified";
    /// <summary>Complete and nothing is open, but a part was written, changed or approved by the teacher, so ORBIT does not claim that it checked it.</summary>
    public const string TeacherReviewed = "TeacherReviewed";
    /// <summary>A line or a question waits for the teacher.</summary>
    public const string NeedsTeacherReview = "NeedsTeacherReview";
    /// <summary>Teaching material is missing (a practical activity only counts where the strategy investigates; many lessons need none), or a phase only has the strategy's general wording.</summary>
    public const string ContentIncomplete = "ContentIncomplete";
    /// <summary>An objective has no confirmed question.</summary>
    public const string AssessmentIncomplete = "AssessmentIncomplete";
    /// <summary>A lesson of which some text has no recorded check, for example one made before checks were stored. It is not claimed to be verified.</summary>
    public const string NotRecorded = "NotRecorded";

    public static IReadOnlyList<LessonFinding> OpenFindings(TeacherStudioPage page) =>
        TeacherAssessment.Read(page.Draft.AssessmentJson).Verification?.Open(page.Sections.Select(x => x.Body).ToList()) ?? [];

    /// <summary>The outcome of a Create lesson, the most important one first; null for a preparation.</summary>
    public static string? Of(TeacherStudioPage page)
    {
        if (page.Draft.Workflow != "Create") return null;
        var assessment = TeacherAssessment.Read(page.Draft.AssessmentJson);
        var states = LessonRevision.Of(page).Items().Select(x => x.Check.Status).ToHashSet();
        if (OpenFindings(page).Count > 0 || states.Contains(ItemStatus.NeedsReview)) return NeedsTeacherReview;
        if (assessment.Verification?.Complete != true || states.Contains(ItemStatus.NotRecorded)) return NotRecorded;
        if (assessment.Plan is { } plan && (plan.Phases.Any(x => x.General) || Planning.LessonTeachingText.Missing(page.Sections, plan.InvestigatesFirst).Any(x => x != "Investigation" || plan.InvestigatesFirst))) return ContentIncomplete;
        if (TeacherStudioService.AssessmentProblem(page) is not null) return AssessmentIncomplete;
        // A point without a place in the lesson ("the review did not finish") that the teacher accepted is the teacher's word too.
        // A general lesson was never compared with a source, so the best it can be is reviewed by the teacher.
        return assessment.General || states.Contains(ItemStatus.TeacherEdited) || states.Contains(ItemStatus.TeacherApproved) || assessment.Verification.Findings.Any(x => x is { Blocks: true, Accepted: true, Located: false })
            ? TeacherReviewed : Verified;
    }
}
