namespace Orbit.Web.Models;

// Presentation data only. The job handler rechecks ownership and source availability.
public sealed record VideoLessonChoice(Guid Id, string Topic, string Language, DateTimeOffset Updated, string? Next = null);

public sealed record VideoStudioPage(bool Teacher, IReadOnlyList<VideoLessonChoice> Lessons, bool FromSession = false)
{
    public string Home => Teacher ? "/teacher/ai-studio" : "/student/ai-learning";
    public string Kind => Teacher ? "TeacherLessonVideo" : "StudentLessonVideo";
}
