using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Controllers;
using Orbit.Web.Data;

namespace Orbit.Web.Models;

/// <summary>What the list of assignments says about one of them. The numbers are for the teacher; Submission and Score are the reader's own.</summary>
public sealed record AssignmentFacts(int Submitted = 0, int ToReview = 0, int Expected = 0, AssignmentSetting? Setting = null, int Questions = 0,
    AssignmentSubmission? Submission = null, decimal? Score = null)
{
    public DateTimeOffset? WaitsUntil => Setting?.PublishAt;
}

/// <summary>A lesson post or a video an assignment can belong to.</summary>
public sealed record AssignmentLink(Guid Id, string Title);

/// <summary>What a lesson brings into the dialog of a new assignment.</summary>
public sealed record AssignmentSeed(string Title, string Instructions, IReadOnlyList<TeacherQuestion> Questions);

/// <summary>
/// The dialog that writes an assignment. Outline is null while the classroom tables do not exist: the dialog then has the fields it always had.
/// </summary>
public sealed record AssignmentEditor(EducationalAssignmentsController.AssignmentContext Context, EducationalAssignment? Assignment, AssignmentSetting? Setting,
    IReadOnlyList<EducationalAssignmentsController.TargetOption> Targets, IReadOnlyList<Guid> Selected, ChannelOutline? Outline,
    IReadOnlyList<AssignmentLink> Lessons, IReadOnlyList<AssignmentLink> Videos, IReadOnlyList<TeacherLesson> Sources, AssignmentSeed? Seed)
{
    public bool HasClassroom => Outline is not null;
    public string QuestionsJson => Setting?.QuestionsJson ?? (Seed is { Questions.Count: > 0 } seed ? AssignmentQuestions.Write(seed.Questions) : "[]");
}

/// <summary>What a student needs beside the instructions: the questions without their answers, the ways to answer, and the lesson or video it belongs to.</summary>
public sealed record AssignmentWork(IReadOnlyList<StudentQuestion> Questions, IReadOnlyDictionary<string, string> Answers, bool AcceptsText, bool AcceptsFiles,
    string? OwnText, AssignmentLink? Video, AssignmentLink? Lesson);
