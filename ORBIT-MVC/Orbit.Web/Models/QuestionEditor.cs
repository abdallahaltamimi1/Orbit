using Orbit.Web.Ai.TeacherStudio;

namespace Orbit.Web.Models;

/// <summary>
/// The shared question editor (Views/Shared/Channel/_QuestionEditor.cshtml, wwwroot/shared/question-editor.js), used by videos and assignments.
/// Json is the value of the form field Name. Written questions are offered only where a teacher marks them.
/// </summary>
public sealed record QuestionEditor(string Id, string Json, bool Written, string Name = "QuestionsJson")
{
    public int MaxQuestions => TeacherAssessment.MaxQuestions;
    public int MaxPrompt => TeacherAssessment.MaxPrompt;
    public int MaxOption => TeacherAssessment.MaxOption;
    public int MaxAnswer => TeacherAssessment.MaxAnswer;
}

/// <summary>The questions a student answers (Views/Shared/Channel/_QuestionFields.cshtml). The answers are sent as answers[id].</summary>
public sealed record QuestionFields(IReadOnlyList<Data.StudentQuestion> Questions, string Prefix, IReadOnlyDictionary<string, string>? Answers = null, bool ReadOnly = false);
