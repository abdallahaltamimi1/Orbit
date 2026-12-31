using Orbit.Web.Ai.TeacherStudio;

namespace Orbit.Web.Models;

/// <summary>Where a created lesson is: 1 setup, 2 content review, 3 documents and sharing. Lesson is null while the teacher still fills in the setup form.</summary>
public sealed record LessonSteps(int Current, Guid? Lesson = null, bool Approved = false);

/// <summary>The questions or the learning activities of a lesson, for the partial view that lists them on the lesson page and on the preparation page.</summary>
public sealed record LessonQuestionsView(TeacherDraftView Lesson, string Part);
