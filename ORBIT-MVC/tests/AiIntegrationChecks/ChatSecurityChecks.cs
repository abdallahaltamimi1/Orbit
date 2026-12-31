using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Controllers;
using Orbit.Web.Resources;

/// <summary>Phase 5.2.5 structural checks (no database): the chat endpoints are guarded, the widget script cannot render markup, and the texts exist.</summary>
internal static class ChatSecurity
{
    public static void CheckController()
    {
        Verify.Section("Chatbot: the endpoints are guarded and the widget cannot render model output as markup");
        var type = typeof(AiChatController);
        Verify.That(type.GetCustomAttributes<AuthorizeAttribute>(inherit: true).Any(), "[Authorize]: only signed-in accounts reach the chat endpoints");
        Verify.That(type.GetCustomAttributes<AutoValidateAntiforgeryTokenAttribute>(inherit: true).Any(), "anti-forgery validation on every unsafe request");
        Verify.That(type.GetCustomAttributes<EnableRateLimitingAttribute>().Any(a => a.PolicyName == "ai-chat"), "a per-person rate limit protects the AI service");
        Verify.That(type.GetCustomAttributes<RouteAttribute>().Any(r => r.Template == "ai/chat"), "routes sit under /ai/chat");
        Verify.That(type.GetCustomAttributes<ResponseCacheAttribute>().Any(a => a.NoStore), "responses are never cached");
        Verify.That(!type.GetCustomAttributes<AllowAnonymousAttribute>(inherit: true).Any() && !type.GetMethods().Any(m => m.GetCustomAttributes<AllowAnonymousAttribute>().Any()), "nothing is anonymous");

        var actions = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(m => typeof(Task<IActionResult>).IsAssignableFrom(m.ReturnType)).ToList();
        Verify.That(actions.Count == 12 && actions.All(a => a.GetCustomAttributes<HttpMethodAttribute>().Any()), "twelve actions (send, history, latest, transcript, delete, show more; open, view, change, confirm and cancel an action, attach a file), each naming its HTTP verb");
        Verify.That(actions.Where(a => a.Name is "Send" or "Delete" or "More" or "OpenAction" or "UpdateAction" or "ConfirmAction" or "CancelAction" or "AttachFile").All(a => a.GetCustomAttributes<HttpPostAttribute>().Any()) &&
                    actions.Where(a => a.Name is "Transcript" or "Latest" or "History" or "ViewAction").All(a => a.GetCustomAttributes<HttpGetAttribute>().Any()), "changing actions are POST only; reading (history, transcript, latest) is GET");
        Verify.That(actions.Single(a => a.Name == "Send").GetCustomAttributes<MaxRequestBodyAttribute>().Any(), "the message endpoint refuses oversized bodies with 413 before reading them");
        Verify.That(typeof(ChatMessageInput).GetProperties().Select(p => p.Name).OrderBy(n => n).SequenceEqual(["ConversationId", "Message", "Page"]) &&
            typeof(ChatPage).GetProperties().Select(p => p.Name).OrderBy(n => n).SequenceEqual(["Filters", "Key", "Path", "Report"]),
            "the browser can send only a conversation id, a message and which page is open: no role or user fields exist");

        var source = File.ReadAllText(Path.Combine(FindFolder("Orbit.Web", "Controllers"), "AiChatController.cs"));
        Verify.That(Regex.Matches(source, @"await EnterAsync\(ct\)").Count == 7 && Regex.Matches(source, @"\bActionAsync\(").Count == 7, "every action starts with the feature + identity guard");

        var script = Script();
        // Strip comments first: the file explains the rule in words.
        var code = Regex.Replace(Regex.Replace(script, @"/\*.*?\*/", "", RegexOptions.Singleline), @"//[^\n]*", "");
        Verify.That(!Regex.IsMatch(code, @"innerHTML|outerHTML|insertAdjacentHTML|document\.write|\beval\(|new Function|createContextualFragment"),
            "the widget script never assigns HTML: server text only goes in through textContent / text nodes");
        Verify.That(script.Contains("startsWith(\"/\")") && script.Contains("startsWith(\"//\")"), "links are limited to same-site paths");
        Verify.That(!code.Contains("localStorage"), "no conversation or message is kept in browser storage (only sessionStorage state)");

        var layout = File.ReadAllText(Path.Combine(FindFolder("Orbit.Web", "Views", "Shared"), "_OrbitLayout.cshtml"));
        Verify.That(Regex.Matches(layout, "InvokeAsync\\(\"AiChatbot\"\\)").Count == 1 && layout.Contains("if (shell)"), "the shared workspace layout mounts the widget once, only inside the signed-in shell");
    }

    public static void CheckTexts(ServiceProvider provider)
    {
        Verify.Section("Chatbot: every text key exists in Arabic and English");
        var chat = provider.GetRequiredService<IStringLocalizer<ChatResource>>();
        var script = Script();
        var keys = new List<string> { "Chat.Greeting", "Status.NoSourcesLinks" };
        keys.AddRange(new[] { "NoSources", "Unavailable", "Timeout", "Cancelled", "Busy", "QuotaClosed", "Rejected", "Error" }.Select(s => $"Status.{s}"));
        keys.AddRange(new[] { "Student", "Teacher", "SchoolAdmin", "PlatformAdmin" }.SelectMany(role => Enumerable.Range(1, 3).Select(n => $"Suggest.{role}.{n}")));
        // Every text the script reads as ui.Something must exist as Ui.Something (the view component sends all "Ui.*" texts).
        keys.AddRange(Regex.Matches(script, @"\bui\.([A-Z][A-Za-z]+)").Select(m => "Ui." + m.Groups[1].Value).Distinct());
        keys.AddRange(["Ui.Title", "Ui.Subtitle", "Ui.Open", "Ui.Notice", "Ui.NewConversation", "Ui.Placeholder", "Ui.Send", "Ui.Stop", "Ui.Messages", "Ui.Close", "Ui.Minimize"]);
        keys = keys.Distinct().ToList();
        foreach (var culture in new[] { "ar", "en" })
        {
            CultureInfo.CurrentUICulture = new CultureInfo(culture);
            var missing = keys.Where(key => chat[key].ResourceNotFound).ToList();
            Verify.That(missing.Count == 0, $"{keys.Count} chat keys exist for '{culture}'" + (missing.Count > 0 ? ": missing " + string.Join(", ", missing) : ""));
        }
        CultureInfo.CurrentUICulture = new CultureInfo("en");
        Verify.That(chat["Chat.Greeting"].Value == "Welcome to ORBIT! How can I help you today?", "the English greeting is exactly the approved sentence");
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
    }

    /// <summary>Both files of the widget: the conversation and the card of an action.</summary>
    private static string Script() => string.Join('\n', new[] { "ai-chatbot.js", "ai-chatbot-card.js" }.Select(file => File.ReadAllText(Path.Combine(FindFolder("Orbit.Web", "wwwroot", "shared"), file))));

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
