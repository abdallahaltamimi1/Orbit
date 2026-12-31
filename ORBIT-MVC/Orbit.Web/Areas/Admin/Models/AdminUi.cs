namespace Orbit.Web.Areas.Admin.Models;

/// <summary>Model of the shared pagination partial: <paramref name="Href"/> builds the URL of a page number.</summary>
public sealed record AdminPager(int Page, int PageSize, int Total, Func<int, string> Href)
{
    public int Pages => Math.Max(1, (Total + PageSize - 1) / PageSize);
}

/// <summary>A status shown as a badge: <paramref name="Kind"/> picks the vocabulary (Account, School, Review, Post, Job).</summary>
public sealed record AdminStatus(string Kind, string Value);

/// <summary>Model of the School Management tabs: <paramref name="Current"/> is "schools" or "requests".</summary>
public sealed record SchoolTabs(string Current, int PendingRequests);

/// <summary>What an administrator can do about Pro now. Each name is also part of the resource keys, for example "Subs.ExtendTitle".</summary>
public enum ProIntent { Activate, Extend, Renew }

/// <summary>The available subscription actions of one school or teacher. The list, the confirmation page and the save all ask
/// <see cref="Of"/>, so they can never disagree about the status.</summary>
/// <param name="Intent">Free: Activate. Active Pro: Extend. Expired Pro: Renew. Null when Pro has no end date, because there is nothing to extend.</param>
/// <param name="CanReturnToFree">True only while Pro is active; an expired account already works on the free plan.</param>
public sealed record ProActions(ProIntent? Intent, bool CanReturnToFree)
{
    public static ProActions Of(Orbit.Web.Data.OrbitSubscription? subscription, string ownerKind, DateTimeOffset now)
    {
        if (subscription is null || !AdminUi.IsPro(subscription.PlanId)) return new(ProIntent.Activate, false);
        if (!AdminUi.IsPro(Orbit.Web.Data.SubscriptionCatalog.Effective(subscription, ownerKind, now).Id)) return new(ProIntent.Renew, false);
        return new(subscription.ProExpiresAt is null ? null : ProIntent.Extend, true);
    }
}

/// <summary>Model of the Pro dialog partial: one dialog per intent, for the list of schools ("school") or teachers ("teacher").</summary>
public sealed record ProDialog(ProIntent Intent, string Kind);

/// <summary>Presentation helpers shared by the Admin views. Text never lives here: every label is a resource key.</summary>
public static class AdminUi
{
    /// <summary>Badge tone (an <c>o-badge</c> modifier) for a status value.</summary>
    public static string Tone(string value) => value switch
    {
        "Active" or "Approved" or "Published" or "Healthy" or "Dismissed" => "success",
        "Pending" or "InformationRequested" or "Incomplete" => "warning",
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
        ("Application", "Ready" or "InformationRequested" or "Incomplete") => $"Status.Application.{value}",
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
            or "Activate" or "Extend" or "Downgrade" or "Confirmed" or "Completed" or "Refused" or "Queued" => $"Action.{action}",
        _ => null
    };

    /// <summary>Badge tone of an audited action: green restores or completes, amber limits, red refuses, blue is information.</summary>
    public static string ActionTone(string action) => action switch
    {
        "Approved" or "Activate" or "Reactivate" or "Restore" or "Completed" => "success",
        "Suspend" or "Hide" or "Downgrade" or "Archive" => "warning",
        "Rejected" or "Refused" => "danger",
        "Extend" or "ProfileEdit" or "Confirmed" or "Queued" => "info",
        _ => ""
    };

    public static readonly IReadOnlyList<string> AuditCategories = ["Account", "School", "Moderation", "Subscription", "Assistant"];

    /// <summary>The actions that exist in one audit category, so the filter never offers a combination without results. "all" gives every action.</summary>
    public static IReadOnlyList<string> ActionsOf(string category) => category switch
    {
        "Account" => ["Suspend", "Reactivate", "Archive", "ProfileEdit"],
        "School" => ["Approved", "Rejected"],
        "Moderation" => ["Hide", "Restore", "Dismiss"],
        "Subscription" => ["Activate", "Reactivate", "Extend", "Downgrade"],
        "Assistant" => ["Confirmed", "Completed", "Refused", "Queued"],
        _ => AuditCategories.SelectMany(ActionsOf).Distinct().ToList()
    };

    /// <summary>Resource key of a profile field named in a "ProfileEdit" record, or null for an unknown field.</summary>
    public static string? FieldKey(string field) => field is "Name" or "Contact" or "Location" ? $"Users.Field{field}" : null;

    /// <summary>Shortens full identifiers inside a sentence ("order 8f21d202-8b39-..." becomes "order 8f21d202…"). The full text stays in the record's details.</summary>
    public static string ShortIds(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text, "([0-9a-fA-F]{8})(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}", "$1…");

    public static string? CategoryKey(string category) => category switch
    {
        "Account" or "School" or "Moderation" or "Subscription" or "Assistant" => $"Category.{category}",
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
