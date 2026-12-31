using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Ai.Actions;

/// <summary>What a page action answered. <see cref="Message"/> is the page's own reason when it refused.</summary>
/// <param name="Values">The route values of a redirect, for example the id of a new channel.</param>
/// <param name="Url">The address of a redirect.</param>
/// <param name="Model">What the page would show.</param>
public sealed record NativeResult(bool Ok, string Message, IReadOnlyDictionary<string, object?> Values, string? Url, object? Model)
{
    public Guid Id(string name = "id") => Values.TryGetValue(name, out var value) && Guid.TryParse(value?.ToString(), out var id) ? id : Guid.Empty;
}

/// <summary>
/// Runs the action of an ordinary ORBIT page inside the server, for the person who is signed in. The controllers hold the rules (membership, ownership, plan limits,
/// duplicates, transactions, notifications), so the assistant calls them instead of repeating a rule. What MVC does before a controller action is done here too:
/// the roles of the controller and of the action are checked and the input is validated. The protection against forged requests and the request limits were already
/// applied to the request that carries the confirmation.
/// Each call has its own database context, so a refused action leaves nothing behind for a later save.
/// </summary>
public sealed class NativePages(IHttpContextAccessor accessor, IServiceScopeFactory scopes, ILogger<NativePages> log)
{
    /// <summary>The signed-in person of this request.</summary>
    public System.Security.Claims.ClaimsPrincipal User => accessor.HttpContext!.User;

    /// <param name="action">The name of the action method, for the check of its roles.</param>
    /// <param name="input">The form object of the action, when it has one.</param>
    public async Task<NativeResult> RunAsync<T>(string action, object? input, Func<T, IServiceProvider, Task<IActionResult>> call, bool changes = true) where T : Controller
    {
        var http = accessor.HttpContext ?? throw new InvalidOperationException("An action needs the request of the person who confirmed it.");
        if (!RolesAllow<T>(action, http)) return Refused(Unavailable);
        await using var scope = scopes.CreateAsyncScope();
        using var controller = ActivatorUtilities.CreateInstance<T>(scope.ServiceProvider);
        controller.ControllerContext = new ControllerContext(new ActionContext(http, new RouteData(), new ControllerActionDescriptor()));
        // A reason that breaks a rule of the form is said by the action itself, which reads ModelState.
        if (input is not null) controller.TryValidateModel(input);
        try
        {
            var result = Read(await call(controller, scope.ServiceProvider));
            // Some pages redirect and leave their answer for the next page. It is read here, and removed so that no page repeats it.
            var data = controller.TempData;
            var (problem, done) = (data["RosterImportError"] as string, data["RosterImportDone"] as string);
            data.Remove("RosterImportError");
            data.Remove("RosterImportDone");
            if (problem is not null) return Refused(problem);
            return done is null ? result : result with { Values = new Dictionary<string, object?>(result.Values) { ["done"] = done } };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Assistant: {Controller}.{Action} failed.", typeof(T).Name, action);
            return Refused(changes ? Say("لم يكتمل التنفيذ بسبب خطأ غير متوقع. افتح الصفحة وتحقق قبل أن تحاول مجددًا.", "This did not complete because of an unexpected error. Open the page and check before you try again.")
                : Say("تعذّرت قراءة البيانات الآن. حاول بعد قليل.", "The details could not be read right now. Try again shortly."));
        }
    }

    private static bool RolesAllow<T>(string action, HttpContext http)
    {
        var methods = typeof(T).GetMethods(BindingFlags.Instance | BindingFlags.Public).Where(m => m.Name == action).ToList();
        if (methods.Count == 0) throw new InvalidOperationException($"{typeof(T).Name} has no action {action}.");
        var rules = typeof(T).GetCustomAttributes<AuthorizeAttribute>(true).Concat(methods.SelectMany(m => m.GetCustomAttributes<AuthorizeAttribute>(true)));
        return http.User.Identity?.IsAuthenticated == true && rules.Where(r => r.Roles is not null).All(r => r.Roles!.Split(',', StringSplitOptions.TrimEntries).Any(http.User.IsInRole));
    }

    private static string Unavailable => Say("هذا الإجراء غير متاح لحسابك الآن، ولم يتغير شيء.", "This action is not available for your account right now, and nothing was changed.");
    private static NativeResult Refused(string message) => new(false, message, new Dictionary<string, object?>(), null, null);

    private static NativeResult Read(IActionResult result)
    {
        NativeResult Done(IEnumerable<KeyValuePair<string, object?>>? values = null, string? url = null, object? model = null) => new(true, "", new Dictionary<string, object?>(values ?? []), url, model);
        return result switch
        {
            RedirectToActionResult to => Done(to.RouteValues),
            LocalRedirectResult to => Done(url: to.Url),
            RedirectResult to => Done(url: to.Url),
            ViewResult view => Done(model: view.Model),
            JsonResult json => Done(model: json.Value),
            ObjectResult { StatusCode: null or < 400 } value => Done(model: value.Value),
            ObjectResult { Value: string { Length: > 0 } reason } => Refused(reason),
            ObjectResult value => new(false, Say("لم تُقبل البيانات. راجعها وحاول مجددًا.", "The details were not accepted. Check them and try again."), new Dictionary<string, object?>(), null, value.Value),
            NoContentResult or EmptyResult or OkResult => Done(),
            IStatusCodeActionResult { StatusCode: 400 } => Refused(Say("لم تُقبل البيانات. راجعها وحاول مجددًا.", "The details were not accepted. Check them and try again.")),
            _ => Refused(Unavailable)
        };
    }
}
