using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Actions;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Data;
using Orbit.Web.Models;
using Orbit.Web.Resources;

namespace Orbit.Web.ViewComponents;

/// <summary>Everything the widget needs to draw itself. All texts are already in the reader's language.</summary>
public sealed record AiChatbotModel(string Role, string Greeting, IReadOnlyList<string> Suggestions, IReadOnlyDictionary<string, string> Ui, int MaxMessageChars, AssistantContext? Page,
    IReadOnlyList<ActionChoice> Actions, int MaxFileBytes, int TimeoutMs);

/// <summary>
/// The one ORBIT assistant, mounted once by the shared workspace layout for all four roles. It renders NOTHING (no button,
/// no script) unless the chatbot feature is on and the signed-in person has exactly one AI role, so while the feature is off the
/// widget does not exist for anybody. The role is read from the server's records here; the browser only receives display texts.
/// </summary>
public sealed class AiChatbotViewComponent(AiFeatureService features, IAiPrincipalResolver principals, IStringLocalizer<ChatResource> text,
    PlatformAssistant assistant, ActionAssistant actions, IOptions<ChatOptions> options, DbContextOptions<OrbitIdentityContext> dbOptions) : ViewComponent
{
    private const int SuggestionCount = 3;

    public async Task<IViewComponentResult> InvokeAsync()
    {
        if (HttpContext.User.Identity?.IsAuthenticated != true || !dbOptions.Extensions.Any(e => e.Info.IsDatabaseProvider)) return Content("");
        var ct = HttpContext.RequestAborted;
        if (!await features.IsEnabledAsync(AiFeature.Chatbot, ct)) return Content("");
        var who = await principals.ResolveAsync(HttpContext.User, ct);
        if (who.Role == AiRole.Anonymous) return Content("");

        // Every "Ui.*" text goes to the browser as one small dictionary, so the script contains no hard-coded wording.
        var ui = text.GetAllStrings().Where(s => s.Name.StartsWith("Ui.")).ToDictionary(s => s.Name[3..], s => s.Value);
        // The layout draws this after the page, so the page has already said what it is about.
        var page = AssistantContext.Of(HttpContext);
        var suggestions = await assistant.SuggestionsAsync(who, HttpContext.Request.Path, page?.Page, Enumerable.Range(1, SuggestionCount).Select(n => text[$"Suggest.{who.Role}.{n}"].Value), ct);
        return View(new AiChatbotModel(who.Role.ToString(), text["Chat.Greeting"].Value, suggestions, ui, options.Value.MaxMessageChars, page,
            actions.Suggested(who, HttpContext.Request.Path), Controllers.AiChatController.MaxFileBytes,
            // The browser gives up after the server would have: the answer limit plus the time to understand the question.
            (options.Value.AnswerTimeoutSeconds + 30) * 1000));
    }
}
