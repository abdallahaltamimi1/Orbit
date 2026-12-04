namespace Orbit.Web.Ai.Admin;

/// <summary>The AI features an administrator can switch on or off. Each one is a separate product surface.</summary>
public enum AiFeature { Chatbot, StudentLearning, TeacherLessonStudio, SchoolWorkspace }

/// <summary>
/// What an admin action returns. On success <see cref="ErrorKey"/> is null. On failure it is a resource key (not text), so
/// the controller can show the message in the user's language. <see cref="Value"/> carries a result such as a new id.
/// </summary>
public sealed record AiAdminResult(string? ErrorKey, string? Value = null)
{
    public bool Ok => ErrorKey is null;
    public static AiAdminResult Success(string? value = null) => new(null, value);
    public static AiAdminResult Fail(string errorKey) => new(errorKey);
}

/// <summary>An uploaded file as the services see it: no web types, so the services stay easy to test.</summary>
public sealed record UploadedFile(string FileName, long Length, Stream Content);
