namespace Orbit.Web.Ai.TeacherStudio.Model;

/// <summary>What is known about one item. Checked by ORBIT and approved by the teacher are never the same status.</summary>
public static class ItemStatus
{
    /// <summary>ORBIT's own checks passed: every statement names a source that supports it, or the answer key was proven. No doubt is open.</summary>
    public const string Verified = "Verified";
    /// <summary>The checks found nothing wrong, but a statement names no source, so it is not claimed to be verified.</summary>
    public const string NotProven = "NotProven";
    /// <summary>The teacher read it and takes it as it is. No independent check stands behind it.</summary>
    public const string TeacherApproved = "TeacherApproved";
    /// <summary>The teacher changed or wrote it. Any earlier check was about another text and no longer counts.</summary>
    public const string TeacherEdited = "TeacherEdited";
    /// <summary>A doubt is open. It does not reach students.</summary>
    public const string NeedsReview = "NeedsReview";
    /// <summary>No check of this text is recorded, for example in a lesson made before checks were stored.</summary>
    public const string NotRecorded = "NotRecorded";
    /// <summary>A task, a resource or a note: it states nothing about the subject.</summary>
    public const string NotRequired = "NotRequired";
}

/// <param name="Status">One of the names in <see cref="ItemStatus"/>.</param>
/// <param name="Basis">What a verified item rests on: Source or AnswerKey.</param>
/// <param name="Rule">Why it needs review: a rule of LessonFinding, or a code of TeacherKeyCheck for a question.</param>
/// <param name="Reason">What the check said, if anything.</param>
/// <param name="FindingId">The open point the teacher accepts to settle it.</param>
public sealed record ItemCheck(string Status, string? Basis = null, string? Rule = null, string? Reason = null, string? FindingId = null)
{
    public const string BySource = "Source", ByAnswerKey = "AnswerKey";
    /// <summary>The sentence of the source that supports the item, when ORBIT found one. It belongs to this check, so it ends with it when the text is changed.</summary>
    public ItemEvidence? Evidence { get; init; }
}

/// <param name="Reference">The curriculum reference it stands in ("S1").</param>
/// <param name="Sentence">The sentence as the source prints it.</param>
public sealed record ItemEvidence(string Reference, string Sentence);

/// <summary>Who changed a lesson. It decides what may be said about text that is new or different.</summary>
public enum LessonChange
{
    /// <summary>The teacher wrote it: the earlier check of that text ends.</summary>
    Teacher,
    /// <summary>New text of the model that has just passed the lesson checks.</summary>
    Checked,
    /// <summary>Anything else. Nothing is claimed about text that differs.</summary>
    Other
}
