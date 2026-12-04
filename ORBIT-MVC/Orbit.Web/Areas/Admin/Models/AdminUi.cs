namespace Orbit.Web.Areas.Admin.Models;

/// <summary>Model of the shared pagination partial: <paramref name="Href"/> builds the URL of a page number.</summary>
public sealed record AdminPager(int Page, int PageSize, int Total, Func<int, string> Href)
{
    public int Pages => Math.Max(1, (Total + PageSize - 1) / PageSize);
}

/// <summary>A status shown as a badge: <paramref name="Kind"/> picks the vocabulary (Account, School, Review, Post, Job).</summary>
public sealed record AdminStatus(string Kind, string Value);

/// <summary>Presentation helpers shared by the Admin views. Text never lives here: every label is a resource key.</summary>
public static class AdminUi
{
    /// <summary>Badge tone (an <c>o-badge</c> modifier) for a status value.</summary>
    public static string Tone(string value) => value switch
    {
        "Active" or "Approved" or "Published" or "Healthy" or "Dismissed" => "success",
        "Pending" => "warning",
        "Suspended" or "Hidden" => "warning",
        "Rejected" or "Unhealthy" => "danger",
        "Archived" or "Closed" or "Draft" or "Unknown" or "Removed" => "",
        _ => "info"
    };

    /// <summary>Resource key of the status label, or null for an unknown value (the raw value is shown).</summary>
    public static string? StatusKey(string kind, string value) => (kind, value) switch
    {
        ("Account", "Active" or "Suspended" or "Archived") => $"Status.Account.{value}",
        ("School", "Pending" or "Approved" or "Rejected" or "Suspended" or "Archived") => $"Status.School.{value}",
        ("Review", "Pending" or "Approved" or "Rejected") => $"Status.Review.{value}",
        ("Post", "Pending" or "Dismissed" or "Hidden") => $"Status.Post.{value}",
        ("Job", "Draft" or "Published" or "Closed") => $"Status.Job.{value}",
        ("Health", "Healthy" or "Unhealthy" or "Unknown") => $"Status.Health.{value}",
        ("Member", "Active" or "Pending" or "Removed") => $"Status.Member.{value}",
        _ => null
    };

    public static string? RoleKey(string role) => role switch
    {
        "Admin" or "School" or "Teacher" or "Student" => $"Role.Name.{role}",
        _ => null
    };

    public static string? ActionKey(string action) => action switch
    {
        "Suspend" or "Reactivate" or "Archive" or "ProfileEdit" or "Hide" or "Restore" or "Dismiss" or "Approved" or "Rejected"
            or "Activate" or "Extend" or "Downgrade" => $"Action.{action}",
        _ => null
    };

    public static string? CategoryKey(string category) => category switch
    {
        "Account" or "School" or "Moderation" or "Subscription" => $"Category.{category}",
        _ => null
    };

    public static string? PlanKey(string idOrName) => idOrName switch
    {
        "teacher-free" or "Teacher Free" => "Plan.TeacherFree",
        "teacher-pro" or "Teacher Pro" => "Plan.TeacherPro",
        "school-starter" or "Free School" => "Plan.SchoolFree",
        "school-pro" or "School Pro" => "Plan.SchoolPro",
        _ => null
    };

    public static bool IsPro(string idOrName) => idOrName is "teacher-pro" or "school-pro" or "Teacher Pro" or "School Pro";

    /// <summary>One or two initials for an avatar.</summary>
    public static string Initials(string? name)
    {
        var parts = (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? "?" : string.Concat(parts.Take(2).Select(part => char.ToUpperInvariant(part[0])));
    }
}
