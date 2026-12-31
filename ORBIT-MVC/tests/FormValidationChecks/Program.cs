// Isolated MVC tests. No database, HTTP listener, or external services.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web;
using Orbit.Web.Controllers;
using Orbit.Web.Resources;

var b = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(RecruitmentController).Assembly.FullName });
b.Services.AddLocalization();
b.Services.AddControllersWithViews(FormValidation.Configure).AddDataAnnotationsLocalization(options =>
    options.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(SharedResource)));
using var app = b.Build(); // No listener, database, network or ORBIT startup.
using var scope = app.Services.CreateScope();
var services = scope.ServiceProvider;
var validator = services.GetRequiredService<IObjectModelValidator>();
var checks = 0;
void Check(bool pass, string scenario)
{
    if (!pass) { Console.WriteLine("FAIL " + scenario); Environment.ExitCode = 1; return; }
    Console.WriteLine($"PASS {++checks} {scenario}");
}

foreach (var lang in new[] { "ar", "en" })
{
    CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(lang);
    var http = new DefaultHttpContext { RequestServices = services };
    http.Request.Method = "POST";
    http.Request.ContentType = "application/x-www-form-urlencoded";
    var action = new ActionContext(http, new(), new());
    var state = action.ModelState;
    var controller = new RecruitmentController(null!, null!, null!, null!, null!, null!, null!);
    var validate = typeof(RecruitmentController).GetMethod("ValidateSchedule", BindingFlags.NonPublic | BindingFlags.Instance)!;
    var input = new RecruitmentController.InterviewInput { Mode = "InPerson", Start = "2000-01-01T09:30", Duration = 5 };
    void Schedule(bool reschedule = false)
    {
        controller.ModelState.Clear();
        validate.Invoke(controller, [input, reschedule]);
    }
    Schedule(true);
    var errors = FormValidation.Errors(controller.ModelState);
    Check(errors.Keys.Order().SequenceEqual(new[] { "Duration", "Location", "Reason", "Start" }), lang + " all rescheduling fields");
    Check(errors["Start"][0] == (lang == "en" ? "The interview date must be in the future." : "يجب أن يكون موعد المقابلة في المستقبل."), lang + " past appointment");
    input.Start = "2090-06-15T12:00";
    input.Duration = 30;
    input.Location = "School";
    input.ExternalUrl = "bad";
    Schedule();
    Check(controller.ModelState.IsValid, lang + " in person ignores irrelevant link");
    input.Mode = "Online";
    input.Location = null;
    foreach (var url in new[]{"", "http://example.com", "https://name@example.com/"})
    {
        input.ExternalUrl = url;
        Schedule();
        Check(FormValidation.Errors(controller.ModelState).Keys.SequenceEqual(new[]{"ExternalUrl"}), lang + " invalid online link");
    }
    input.ExternalUrl = "https://example.com/room";
    Schedule();
    Check(controller.ModelState.IsValid, lang + " online ignores location");

    validator.Validate(action, null, "", new AccountController.LoginInput { Email = "bad" });
    var fields = FormValidation.Errors(state);
    Check(fields.Count == 2 && fields["Email"][0] == (lang == "en" ? "Enter a valid email address." : "أدخل عنوان بريد إلكتروني صالحًا."), lang + " email annotation ");
    Check(fields["Password"][0] == FormValidation.Required, lang + " required password");
    state.Clear();
    validator.Validate(action, null, "", new RecruitmentController.InterviewInput { Notes = new string('x',1501) });
    Check(FormValidation.Errors(state)["Notes"][0].Contains("1500"), lang + " annotation length");
    state.Clear();
    validator.Validate(action, null, "", new AccountController.PasswordInput { CurrentPassword = "a", NewPassword = "short", ConfirmPassword = "other" });
    fields = FormValidation.Errors(state);
    Check(fields["NewPassword"][0].Contains("10") && fields["NewPassword"][0].Contains("256"), lang + " password length");
    Check(fields["ConfirmPassword"][0] == (lang == "en" ? "The two values must match." : "القيمتان غير متطابقتين."), lang + " confirmation");
    state.Clear();
    validator.Validate(action, null, "", new RecruitmentController.InterviewInput { Notes = new string('x',1501) });
    state.SetModelValue("Secret", "private value", "private value");
    state.AddModelError("Secret", new Exception("private exception"), new EmptyModelMetadataProvider().GetMetadataForType(typeof(string)));
    state.AddModelError("", "form error");
    var filter = new FormValidation();
    IActionResult Result(IActionResult result)
    {
        var context = new ResultExecutingContext(action, new List<IFilterMetadata>(), result, controller);
        filter.OnResultExecuting(context);
        return context.Result;
    }
    Check(Result(new BadRequestResult()) is BadRequestResult, "non-opt-in client unchanged");
    http.Request.Headers["X-Orbit-Validation"] = "fields";
    var result = (JsonResult)Result(new BadRequestResult());
    var payload = JsonSerializer.Serialize(result.Value);
    Check(result.StatusCode == 400 && payload.Contains("form error") && payload.Contains("Notes") && !payload.Contains("private"), "safe errors only");
    http.Response.StatusCode = 400;
    Check(Result(new ViewResult { ViewName = "Error" }) is JsonResult { StatusCode: 400 }, "recruitment error view");
    http.Response.StatusCode = 200;
    Check(Result(new ViewResult()) is JsonResult { StatusCode: 422 }, "invalid view response");
    Check(Result(new ForbidResult()) is ForbidResult && Result(new NotFoundResult()) is NotFoundResult &&
        Result(new ChallengeResult()) is ChallengeResult && Result(new ConflictResult()) is ConflictResult, "security and conflict results unchanged");
    http.Request.Method = "GET";
    Check(Result(new BadRequestResult()) is BadRequestResult, "GET untouched");
}
