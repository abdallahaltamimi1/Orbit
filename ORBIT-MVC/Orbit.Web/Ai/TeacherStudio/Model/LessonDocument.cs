using System.Text.Json;
using System.Text.RegularExpressions;
using Orbit.Ai.Text;
using Orbit.Web.Ai.TeacherStudio.Planning;

namespace Orbit.Web.Ai.TeacherStudio.Model;

/// <summary>Who reads the document. Students never receive an item whose doubt is open, nor a question whose key is not confirmed.</summary>
public enum LessonAudience { Teacher, Students }

/// <summary>An objective with its stable id and its number in the lesson. The number stays the same when only some sections are shared.</summary>
public sealed record DocumentObjective(string Id, int Number, string Text);

/// <summary>An item of the lesson that a document does not show, and why. Nothing disappears without a reason.</summary>
public sealed record LeftOutItem(string Id, string Reason)
{
    public const string NeedsReview = "NeedsReview", Incomplete = "Incomplete", Repeated = "Repeated";
}

/// <summary>
/// What the documents of a lesson are made from: the slides, the official preparation and the worksheet all read this one view of the canonical
/// <see cref="EducationalLesson"/>, so they cannot say different things. It only selects and cleans (citation marks, repeated lines, examples that cannot be used);
/// it never writes science. A lesson saved before the model existed is read from its text by <see cref="LessonRevision.Of"/> and then takes the same way.
/// </summary>
public sealed partial class LessonDocument
{
    /// <summary>The most columns a results table may be completed to, the same as for a new lesson.</summary>
    private const int MostColumns = 6;

    private readonly Dictionary<string, List<LessonItem>> _sections = [];
    private readonly List<LeftOutItem> _leftOut = [];
    // The activity as it is written, also when it is incomplete and therefore not in Teaching.Investigation.
    private ClassInvestigation? _activity;
    private readonly List<string> _teacherOnly = [];

    public EducationalLesson Lesson { get; }
    public LessonAudience Audience { get; }
    public bool Arabic => Lesson.Profile.Language == "ar";
    public IReadOnlyList<DocumentObjective> Objectives { get; }
    public TeachingContent Teaching { get; }
    /// <summary>The questions and worksheet activities this reader may have, with the objective each question checks now, also after objectives were moved.</summary>
    public TeacherAssessment Assessment { get; }
    public IReadOnlyList<LeftOutItem> LeftOut => _leftOut;
    /// <summary>What the activity already answers before the students have worked: an expected prediction, or a result among the analysis questions. For the teacher's notes only.</summary>
    public IReadOnlyList<string> TeacherOnly => _teacherOnly;
    /// <summary>Pictures the lesson describes in words, for the teacher to draw.</summary>
    public IReadOnlyList<string> Pictures { get; }

    /// <param name="sections">The keys of the sections the teacher chose to share. Null for all.</param>
    public static LessonDocument Of(TeacherStudioPage page, LessonAudience audience = LessonAudience.Teacher, IReadOnlyCollection<string>? sections = null) =>
        new(LessonRevision.Of(page), TeacherAssessment.Read(page.Draft.AssessmentJson).Verification, audience, sections);

    /// <summary>The same for a saved lesson that was not opened as a page.</summary>
    public static LessonDocument Of(Data.TeacherAiDraft draft, LessonAudience audience) =>
        Of(new TeacherStudioPage(draft, TeacherStudioService.ReadSections(draft), JsonSerializer.Deserialize<List<TeacherStudioSource>>(draft.SourcesJson, JsonSerializerOptions.Web) ?? [], true, null), audience);

    private LessonDocument(EducationalLesson lesson, LessonVerification? verification, LessonAudience audience, IReadOnlyCollection<string>? sections)
    {
        (Lesson, Audience) = (lesson, audience);
        var items = lesson.Items().ToDictionary(x => x.Id);
        foreach (var part in lesson.Outline.Where(x => sections is null || sections.Contains(x.Key)))
            _sections[part.Key] = part.Items.Where(x => x.Length > 0).Select(x => items[x]).Where(MayShow).ToList();
        Objectives = lesson.Objectives.Select((x, i) => new DocumentObjective(x.Id, i + 1, Clean(x.Text))).Where(x => Items("Objectives").Any(y => y.Id == x.Id)).ToList();
        Pictures = Shown<Diagram>().Select(x => Clean(x.Description)).ToList();
        Teaching = Teach();
        var all = new TeacherAssessment
        {
            Questions = lesson.Assessment.Select(x => x.Question).OfType<TeacherQuestion>().ToList(), Activities = lesson.Worksheet.Select(x => x.Activity).OfType<TeacherActivity>().ToList(),
            Plan = lesson.Plan, Verification = verification
        };
        Assessment = audience == LessonAudience.Students ? all.ForStudents() : all.Confirmed();
    }

    private bool MayShow(LessonItem item)
    {
        if (item is TeachingNote { Kind: TeachingNote.OrbitNote }) return false;
        if (Audience == LessonAudience.Teacher || item.Check.Status != ItemStatus.NeedsReview) return true;
        _leftOut.Add(new(item.Id, LeftOutItem.NeedsReview));
        return false;
    }

    public bool Has(string section) => _sections.ContainsKey(section);
    private IReadOnlyList<LessonItem> Items(string section) => _sections.GetValueOrDefault(section) ?? [];
    private IEnumerable<T> Shown<T>() where T : LessonItem => _sections.Values.SelectMany(x => x).OfType<T>();

    /// <summary>The lines of a section without labels and marks: what students know already, the summary, the support notes.</summary>
    public IReadOnlyList<string> Lines(string section) => Items(section).SelectMany(x => x.Lines()).Select(x => Clean(x.Text)).Where(x => x.Length > 1).ToList();

    /// <summary>A section as the lesson writes it, without citation marks, for the boxes of the official form.</summary>
    public string Text(string section) => Has(section) ? TeacherStudioService.WithoutMarkers(LessonTextAdapter.Write(Lesson).FirstOrDefault(x => x.Key == section)?.Body ?? "") : "";

    /// <summary>
    /// The chosen sections as students read them. The activity stands there without its conclusion and its outcome; the conclusion moves to the end of the
    /// summary, when that is shared too. Everything else keeps its words and its citations.
    /// </summary>
    public IReadOnlyList<TeacherStudioSection> ForReading(IReadOnlyList<TeacherStudioSection> chosen)
    {
        if (Items(LessonTeachingText.Investigation).OfType<PracticalActivity>().FirstOrDefault() is not { } work || _activity is not { } shown) return chosen;
        // Line by line, so a line the teacher added without a label stays too.
        bool Stays(string line) => LessonTeachingText.Labelled(line) switch
        {
            { Key: "Conclusion" or "Outcome" } => false,
            { Key: "Prediction" } => shown.Prediction.Length > 0,
            { Key: "Analysis", Value: var value } => shown.Analysis.Contains(Clean(value)),
            { Key: null } => shown.Conclusion.Length == 0 || IsTask(line) || !LessonTeachingText.Repeats(Clean(line), [shown.Conclusion]),
            _ => true
        };
        var late = shown.Conclusion.Length > 0 && !LessonTeachingText.Repeats(shown.Conclusion, Lines("Summary"));
        return chosen.Select(x => x.Key switch
        {
            LessonTeachingText.Investigation => x with { Body = string.Join('\n', LessonTextAdapter.Write(work, Arabic).Split('\n').Where(Stays)) },
            "Summary" when late => x with { Body = x.Body.TrimEnd() + "\n- " + work.Conclusion },
            _ => x
        }).ToList();
    }

    // ---- The teaching material ----------------------------------------------------------------------------------------------------------------

    /// <summary>The teacher wrote or approved this item. It is then shown as it is; ORBIT's own rules for generated text do not leave it out.</summary>
    private static bool IsTeachers(LessonItem item) => item.Check.Status is ItemStatus.TeacherEdited or ItemStatus.TeacherApproved;

    private TeachingContent Teach()
    {
        var problems = new List<WorkedProblem>();
        foreach (var x in Shown<WorkedExample>())
            if (LessonTeachingText.Usable(Clean(x.Given), Clean(x.Asked), x.Steps.Select(Clean).ToList(), Clean(x.Answer), Arabic) is { } usable) problems.Add(usable);
            else if (IsTeachers(x) && x is { Given.Length: > 0, Steps.Count: > 0, Answer.Length: > 0 })
                problems.Add(new(Clean(x.Given), Clean(x.Asked), x.Steps.Select(Clean).ToList(), Clean(x.Answer)));
            else _leftOut.Add(new(x.Id, LeftOutItem.Incomplete));

        // A line that only repeats a worked example or another line is not shown twice.
        var said = problems.Select(x => LessonTeachingText.Letters(x.Given)).ToHashSet();
        List<string> New(IEnumerable<(LessonItem Item, string Text)> lines, bool alsoReworded = false)
        {
            var kept = new List<string>();
            foreach (var (item, raw) in lines)
            {
                var text = Clean(raw);
                if (IsTeachers(item) && text.Length > 0) { said.Add(LessonTeachingText.Letters(text)); kept.Add(text); }
                else if (text.Length <= 2 || LessonTeachingText.SaysMissing(text)) _leftOut.Add(new(item.Id, LeftOutItem.Incomplete));
                else if (!said.Add(LessonTeachingText.Letters(text)) || (alsoReworded && LessonTeachingText.Repeats(text, kept))) _leftOut.Add(new(item.Id, LeftOutItem.Repeated));
                else kept.Add(text);
            }
            return kept;
        }
        static IEnumerable<(LessonItem, string)> Plain(IEnumerable<LessonItem> items) => items.Select(x => x switch
        {
            Explanation y => ((LessonItem)y, y.Text),
            ScientificClaim { Kind: ScientificClaim.Statement } y => (y, y.Text),
            _ => (x, "")
        }).Where(x => x.Item2.Length > 0);
        IEnumerable<(LessonItem, string)> Claims(string kind) => Shown<ScientificClaim>().Where(x => x.Kind == kind).Select(x => ((LessonItem)x, x.Text));

        var ideas = New(Plain(Items("Concepts")));
        var laws = New(Claims(ScientificClaim.Law));
        var formulas = Shown<Formula>().ToList();
        // An activity that students cannot do is not taught from. The lesson keeps it for the teacher to complete.
        IReadOnlyList<string> gaps = [];
        if (Shown<PracticalActivity>().FirstOrDefault() is { } work)
        {
            _activity = Investigation(work);
            gaps = IsTeachers(work) ? [] : LessonTeachingText.Gaps(_activity);
            if (gaps.Count > 0) _leftOut.Add(new(work.Id, LeftOutItem.Incomplete));
        }
        var relations = formulas.Select(x => Clean(x.Expression).TrimEnd('.', ' ')).Where(x => x.Length > 0).ToList();
        return new TeachingContent(ideas, Shown<Definition>().Select(x => new TeachingTerm(Clean(x.Term), Clean(x.Meaning))).Distinct().ToList(), laws, relations.FirstOrDefault() ?? "",
            formulas.SelectMany(x => x.Symbols).Select(x => new TeachingSymbol(Clean(x.Symbol), Clean(x.Quantity), Clean(x.Unit))).Distinct().ToList(), problems, New(Plain(Items("Examples"))),
            New(Claims(ScientificClaim.Application), alsoReworded: true), Shown<Misconception>().Select(x => new CommonMistake(Clean(x.Wrong), Clean(x.Right))).ToList(),
            gaps.Count == 0 ? _activity : null) { ActivityGaps = gaps, OtherFormulas = relations.Skip(1).ToList() };
    }

    private ClassInvestigation Investigation(PracticalActivity work)
    {
        List<string> All(IEnumerable<string>? texts) => (texts ?? []).Select(Clean).Where(x => x.Length > 0).ToList();
        // Every variable that is written down gets its column, and every column its unit. Never a value.
        IEnumerable<ResultsColumn> columns = work.Measurements is { } measured && measured.Quantities.Any(x => x.IsRecorded)
            ? measured.Completed(MostColumns).Select(x => new ResultsColumn(x.Name, x.Unit)) : work.Results?.Columns ?? [];
        var (prediction, conclusion) = (Clean(work.Prediction), Clean(work.Conclusion));
        if (prediction.Length > 0 && !IsTask(prediction)) { _teacherOnly.Add(prediction); prediction = ""; }
        // A line without a known label has no place on a slide. The teacher is told; the lesson keeps it.
        if (work.Saved is { } saved && LessonTeachingText.Read(saved).Any(x => x.Key is null && x.Text.Trim().Length > 0)) _leftOut.Add(new(work.Id, LeftOutItem.Incomplete));
        var analysis = new List<string>();
        foreach (var line in All(work.Analysis))
            if (!IsTask(line) && conclusion.Length > 0 && LessonTeachingText.Repeats(line, [conclusion])) _teacherOnly.Add(line); else analysis.Add(line);
        return new(Clean(work.Question), prediction, All(work.Materials), All(work.Steps), All(work.Variables?.Independent), All(work.Variables?.Dependent), All(work.Variables?.Controlled),
            All(columns.Select(x => x.Unit is { Length: > 0 } unit ? $"{x.Name} ({unit})" : x.Name)).Where(LessonTeachingText.IsColumn).ToList(), analysis, conclusion, Clean(work.Outcome),
            LessonTeachingText.IsSuggested(work.Origin, work.Steps));
    }

    [GeneratedRegex(@"[?؟]|^\W*(?:توقع(?!\s+ان)|خمن|predict(?!\s+that)|guess)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Asks();

    /// <summary>Whether a line asks the students for something, instead of telling them what will come out.</summary>
    private static bool IsTask(string text) => Asks().IsMatch(ArabicText.Normalize(text)) || text.Contains('؟') || LessonTeachingText.IsTask(text);

    /// <summary>One text without citation marks. It is cleaned as a list line, so a text that starts with a minus sign keeps it.</summary>
    private static string Clean(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var line = LessonCitations.ForExport("- " + text.Trim());
        return (line.StartsWith("- ", StringComparison.Ordinal) ? line[2..] : line).Trim();
    }
}
