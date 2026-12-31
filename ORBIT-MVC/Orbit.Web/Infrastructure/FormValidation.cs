using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using static Orbit.Web.ServerText;

namespace Orbit.Web;

// Only opt-in form clients get the field dictionary. Never serialize attempted values,
// exception text, the input model, or a failed authorization result.
public sealed class FormValidation : IResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        var request = context.HttpContext.Request;
        if (!HttpMethods.IsPost(request.Method) || !request.HasFormContentType ||
            context.ModelState.IsValid || request.Headers["X-Orbit-Validation"] != "fields") return;

        var status = (context.Result as IStatusCodeActionResult)?.StatusCode ?? context.HttpContext.Response.StatusCode;
        if (context.Result is ViewResult { StatusCode: int viewStatus }) status = viewStatus;
        if (context.Result is JsonResult || context.Result is ObjectResult { Value: ValidationProblemDetails }) return;
        if (status != 400 && status != 422 && !(status == 200 && context.Result is ViewResult)) return;
        var errors = Errors(context.ModelState);
        if (errors.Count == 0) return;
        context.Result = new JsonResult(new { errors }) { StatusCode = status == 400 ? 400 : 422 };
    }

    public void OnResultExecuted(ResultExecutedContext context) { }

    public static Dictionary<string, string[]> Errors(ModelStateDictionary state) =>
        state.Where(entry => entry.Value!.Errors.Count > 0)
            .ToDictionary(entry => entry.Key, entry => entry.Value!.Errors.Select(error =>
                error.Exception != null || string.IsNullOrWhiteSpace(error.ErrorMessage)
                    ? Invalid : error.ErrorMessage).Distinct().ToArray());

    public static string Invalid => Say("أدخل قيمة صحيحة لهذا الحقل.", "Enter a valid value for this field.");
    public static string Required => Say("هذا الحقل مطلوب.", "This field is required.");
    public static string Select => Say("اختر أحد الخيارات المتاحة.", "Select an available option.");
    public static string Length(int max) => Say($"استخدم {max} حرفًا كحد أقصى.", $"Use at most {max} characters.");

    public static bool CheckText(ModelStateDictionary state, string key, string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) state.AddModelError(key, Required);
        else if (value.Trim().Length > max) state.AddModelError(key, Length(max));
        else return true;
        return false;
    }

    public static void Configure(MvcOptions options)
    {
        options.Filters.Add<FormValidation>();
        options.ModelMetadataDetailsProviders.Add(new LocalizedFormMessages());
        var messages = options.ModelBindingMessageProvider;
        // The default binder echoes the submitted value, which may contain sensitive data.
        messages.SetAttemptedValueIsInvalidAccessor((_, _) => Invalid);
        messages.SetNonPropertyAttemptedValueIsInvalidAccessor(_ => Invalid);
        messages.SetValueIsInvalidAccessor(_ => Invalid);
        messages.SetUnknownValueIsInvalidAccessor(_ => Invalid);
        messages.SetNonPropertyUnknownValueIsInvalidAccessor(() => Invalid);
        messages.SetValueMustNotBeNullAccessor(_ => Required);
        messages.SetMissingBindRequiredValueAccessor(_ => Required);
        messages.SetValueMustBeANumberAccessor(_ => Say("أدخل رقمًا صالحًا.", "Enter a valid number."));
    }
}

public static class FieldErrors
{
    public static BadRequestObjectResult FieldError(this Controller controller, string field, string message)
    {
        controller.ModelState.AddModelError(field, message);
        return controller.BadRequest(message);
    }
}

// Only supply missing display messages. The original attributes still perform validation.
// MVC resolves the resource key in the current request culture, not when caching metadata.
internal sealed class LocalizedFormMessages : IValidationMetadataProvider
{
    public void CreateValidationMetadata(ValidationMetadataProviderContext context)
    {
        foreach (var rule in context.ValidationMetadata.ValidatorMetadata.OfType<ValidationAttribute>())
        {
            if (rule.ErrorMessageResourceType != null || rule.ErrorMessageResourceName != null) continue;
            // EmailAddress and Url set their own English default in the constructor.
            if (rule.ErrorMessage != null && rule.ErrorMessage != (rule switch
            {
                EmailAddressAttribute => new EmailAddressAttribute().ErrorMessage,
                UrlAttribute => new UrlAttribute().ErrorMessage,
                _ => null
            })) continue;
            var key = rule switch
            {
                RequiredAttribute => "Validation.Required",
                StringLengthAttribute { MinimumLength: > 0 } => "Validation.Length",
                StringLengthAttribute or MaxLengthAttribute => "Validation.Max",
                MinLengthAttribute => "Validation.Min",
                EmailAddressAttribute => "Validation.Email",
                CompareAttribute => "Validation.Compare",
                RangeAttribute => "Validation.Range",
                UrlAttribute => "Validation.Url",
                RegularExpressionAttribute => "Validation.Format",
                _ => null
            };
            if (key != null) rule.ErrorMessage = key;
        }
    }
}
