using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Orbit.Ai.Knowledge;
using Orbit.Web.Areas.School.Controllers;
using Orbit.Web.Resources;

/// <summary>
/// Phase 5.2.4 structural checks that need no database: the school workspace controller is reachable only by school
/// accounts, protects every request, and every action runs the same guard before doing anything. Also checks the texts.
/// </summary>
internal static class SchoolWorkspaceSecurity
{
    public static void CheckController()
    {
        Verify.Section("School AI workspace: the controller is school-only and every action is guarded");
        var type = typeof(SchoolAiKnowledgeController);
        var authorize = type.GetCustomAttributes<AuthorizeAttribute>(inherit: true).ToList();
        Verify.That(authorize.Any(a => a.Roles == "School"), "[Authorize(Roles = \"School\")]: students, teachers and platform admins are stopped at the door");
        Verify.That(type.GetCustomAttributes<AutoValidateAntiforgeryTokenAttribute>(inherit: true).Any(), "anti-forgery validation on every unsafe request");
        Verify.That(type.GetCustomAttributes<AreaAttribute>(inherit: true).Any(a => a.RouteValue == "School"), "it lives in the School area");
        Verify.That(type.GetCustomAttributes<RouteAttribute>().Any(r => r.Template == "schools/{schoolId:guid}/ai/knowledge"), "routes sit under /schools/{schoolId}/ai/knowledge");
        Verify.That(!type.GetCustomAttributes<AllowAnonymousAttribute>(inherit: true).Any() &&
                    !type.GetMethods().Any(m => m.GetCustomAttributes<AllowAnonymousAttribute>().Any()), "nothing is anonymous");
        Verify.That(type.GetCustomAttributes<ResponseCacheAttribute>().Any(a => a.NoStore), "responses are never cached");

        var actions = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => typeof(Task<IActionResult>).IsAssignableFrom(m.ReturnType)).ToList();
        Verify.That(actions.Count == 14 && actions.All(a => a.GetCustomAttributes<HttpMethodAttribute>().Any()), $"every action names its HTTP verb ({actions.Count} actions)");
        var changing = new[] { "Create", "AddVersion", "Edit", "ChangeAudience", "Approve", "Reject", "Revoke", "Restore", "Retire", "RetryJob" };
        Verify.That(actions.Where(a => changing.Contains(a.Name)).All(a => a.GetCustomAttributes<HttpPostAttribute>().Any() && !a.GetCustomAttributes<HttpGetAttribute>().Any()),
            "every changing action is POST only");
        Verify.That(actions.Where(a => !changing.Contains(a.Name)).All(a => a.GetCustomAttributes<HttpGetAttribute>().Any()), "every other action is GET only (reading never changes data)");
        Verify.That(actions.All(a => a.GetParameters().Any(p => p.Name == "schoolId" && p.ParameterType == typeof(Guid))),
            "every action receives the school id, so the guard can compare it with the signed-in manager");
        // Without [FromRoute], MVC would prefer a "schoolId" posted in the FORM over the one in the URL.
        Verify.That(actions.All(a => a.GetParameters().Single(p => p.Name == "schoolId").GetCustomAttributes<FromRouteAttribute>().Any()),
            "the school id is bound from the URL only; a school id posted in a form is never used");

        // Each action must call the shared guard (feature switch + manager check) before anything else.
        var source = File.ReadAllText(Path.Combine(FindFolder("Orbit.Web", "Areas", "School", "Controllers"), "SchoolAiKnowledgeController.cs"));
        var guarded = Regex.Matches(source, @"await EnterAsync\(schoolId, ct\)").Count;
        Verify.That(guarded == actions.Count, $"all {actions.Count} actions start with the guard ({guarded} guard calls)");
        Verify.That(!Regex.IsMatch(source, @"FromForm|FromQuery|Request\.Form\[|Request\.Query\[") && !source.Contains("schoolId =") ,
            "no action reads anything from the form or query by hand, and none assigns a school id");
    }

    /// <summary>Run-time text keys of the school pages (built from kinds, actions and statuses) exist in both languages.</summary>
    public static void CheckTexts(ServiceProvider provider)
    {
        Verify.Section("School AI workspace: every text key exists in Arabic and English");
        var school = provider.GetRequiredService<IStringLocalizer<SchoolAiResource>>();
        var shared = provider.GetRequiredService<IStringLocalizer<SharedResource>>();
        var keys = new List<string>();
        foreach (var kind in Enum.GetNames<SchoolSourceKind>()) keys.AddRange([$"Kind.{kind}", $"Kind.{kind}.Hint"]);
        keys.AddRange(["Kind.Unknown", "Audience.Title", "Audience.Hint", "Audience.Management", "Audience.Teachers", "Audience.Students", "Audience.Suggested",
            "Audience.Required", "Audience.Change", "Audience.ChangeTitle", "Audience.ChangeText", "Audience.Saved", "Audience.Pending", "Audience.ManagementNote", "Table.Audience"]);
        keys.AddRange(new[] { "Pending", "Approved", "Rejected" }.Select(s => $"Version.{s}"));
        keys.AddRange(new[] { "ar", "en" }.Select(l => $"Lang.{l}"));
        keys.AddRange(new[] { "SourceCreated", "VersionUploaded", "VersionApproved", "VersionRejected", "AuthorizationRevoked",
            "AuthorizationRestored", "SourceEdited", "SourceRetired", "IngestionRetried", "AudienceChanged" }.Select(a => $"Action.{a}"));
        foreach (var culture in new[] { "ar", "en" })
        {
            CultureInfo.CurrentUICulture = new CultureInfo(culture);
            var missing = keys.Where(key => school[key].ResourceNotFound).ToList();
            if (shared["Nav.SchoolAiKnowledge"].ResourceNotFound) missing.Add("Nav.SchoolAiKnowledge");
            Verify.That(missing.Count == 0, $"{keys.Count + 1} run-time keys exist for '{culture}'" + (missing.Count > 0 ? ": missing " + string.Join(", ", missing) : ""));
        }
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
    }

    private static string FindFolder(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException(string.Join("/", parts));
    }
}
