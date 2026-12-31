using System.Text.Json;
using Orbit.Ai.Rag;
using Orbit.Web.Ai.TeacherStudio.Model;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>One item of the lesson for the page. Status is one of <see cref="ItemStatus"/>; ObjectiveId is the objective a question checks. Evidence is the supporting sentence of the source and
/// Serves the objectives of a statement; both are null when they are not known. Teacher-only.</summary>
public sealed record LessonItemView(string Id, string Kind, string? Section, string Text, string Status, string? Basis, string? Rule, string? Reason, IReadOnlyList<string> References, string? ObjectiveId,
    Model.ItemEvidence? Evidence = null, IReadOnlyList<string>? Serves = null);

/// <summary>Keeps the canonical lesson (<see cref="EducationalLesson"/>) next to the text it was written with.</summary>
public sealed partial class TeacherStudioService
{
    private const int MaxAssessmentJson = 60000;

    /// <summary>The sections of a draft as every page and document reads them.</summary>
    public static IReadOnlyList<TeacherStudioSection> ReadSections(TeacherAiDraft draft)
    {
        var sections = JsonSerializer.Deserialize<List<TeacherStudioSection>>(draft.SectionsJson, Json) ?? [];
        // Corrects a recorded wrong term in lessons saved before the fix; the next save of the lesson stores the correction.
        if (draft is { Workflow: "Create", Language: "ar" })
        {
            var context = draft.Topic + " " + string.Join(' ', sections.Select(x => x.Body));
            sections = sections.Select(x => x with { Body = LessonContentCheck.CorrectTerms(x.Body, context) }).ToList();
        }
        // What a teacher saved is shown and exported as it was saved. Only text that no teacher has touched is still cleaned when it is read.
        if (PlanOf(draft) is not null && !TeacherAssessment.Read(draft.AssessmentJson).Edited) sections = Planning.LessonTeachingText.Clean(sections, draft.Language == "ar").ToList();
        // Saved Arabic lessons whose headings the model wrote in English are shown, exported and narrated with the Arabic names.
        return TeacherStudioParser.LocalizeHeadings(sections, draft.Workflow, draft.Language);
    }

    /// <summary>
    /// Stores the canonical lesson after the draft's text, plan or questions changed. Call it last, before saving. Questions follow their objectives when
    /// those were moved. When everything together is too long to store, the lesson is saved without the model, which then claims nothing about it.
    /// </summary>
    /// <param name="before">The lesson as it was read, before the change; null for a new one.</param>
    /// <param name="generated">Only for a new lesson that was generated as typed parts: those parts, which are then stored as they are.</param>
    public static void RecordLesson(TeacherAiDraft draft, EducationalLesson? before, LessonChange change, EducationalLesson? generated = null)
    {
        if (draft.Workflow != "Create") return;
        var assessment = TeacherAssessment.Read(draft.AssessmentJson);
        var sources = JsonSerializer.Deserialize<List<TeacherStudioSource>>(draft.SourcesJson, Json) ?? [];
        EducationalLesson Revised() => LessonRevision.Revise(before, ReadSections(draft), sources, draft, assessment, PlanOf(draft), change);
        var lesson = (generated is not null && PlanOf(draft) is { } plan ? LessonRevision.Adopt(generated, ReadSections(draft), sources, draft, assessment, plan) : null) ?? Revised();
        var questions = lesson.Assessment.Select(x => x.Question!).ToList();
        if (!questions.Select(x => x.Objective).SequenceEqual(assessment.Questions.Select(x => x.Objective)))
        {
            // The numbers in the Assessment section change with them, unless the teacher wrote that section.
            var arabic = draft.Language == "ar";
            var old = LessonTextAdapter.QuestionText(assessment, arabic);
            assessment.Questions = questions;
            var sections = JsonSerializer.Deserialize<List<TeacherStudioSection>>(draft.SectionsJson, Json) ?? [];
            if (assessment.Plan is not null && sections.FindIndex(x => x.Key == "Assessment" && LessonTextAdapter.Body(x.Body) == old) is >= 0 and var at)
            {
                sections[at] = sections[at] with { Body = LessonTextAdapter.QuestionText(assessment, arabic) };
                draft.SectionsJson = JsonSerializer.Serialize(sections, Json);
            }
            lesson = Revised();
        }
        assessment.Lesson = lesson.ToJson();
        var json = assessment.Write();
        // The supporting sentences go first: the references to the sources stay.
        if (json.Length > MaxAssessmentJson) { assessment.Lesson = lesson.WithoutEvidence().ToJson(); json = assessment.Write(); }
        if (json.Length > MaxAssessmentJson) { assessment.Lesson = null; json = assessment.Write(); }
        draft.AssessmentJson = json;
    }

    /// <summary>Every item of the lesson with what is known about it, in the order of the lesson; then its phases, questions and worksheet activities.</summary>
    public static IReadOnlyList<LessonItemView> ItemViews(EducationalLesson lesson)
    {
        var arabic = lesson.Profile.Language == "ar";
        LessonItemView View(LessonItem item, string? section) => new(item.Id, item.GetType().Name, section,
            item is PhaseItem or AssessmentItem or WorksheetItem ? string.Join('\n', item.Lines().Select(x => x.Text)) : LessonTextAdapter.Write(item, arabic),
            item.Check.Status, item.Check.Basis, item.Check.Rule, item.Check.Reason, lesson.ReferencesOf(item).Select(x => x.Id).ToList(), (item as AssessmentItem)?.ObjectiveId, item.Check.Evidence, item.Serves);
        return [.. lesson.Outline.SelectMany(part => part.Items.Where(id => id.Length > 0).Select(id => View(lesson.Find(id)!, part.Key))),
            .. lesson.Phases.Select(x => View(x, Planning.LessonPlanText.Activities)), .. lesson.Assessment.Select(x => View(x, "Assessment")), .. lesson.Worksheet.Select(x => View(x, null))];
    }
}
