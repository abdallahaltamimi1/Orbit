using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Localization;
using Orbit.Web.Resources;

namespace Orbit.Web.Models;

// HTML number inputs submit invariant decimals even when the request culture is Arabic.
// Accept localized decimal digits and separators as well, but never interpret grouping.
public sealed class AssignmentDecimalBinder(IStringLocalizer<SharedResource> localizer) : IModelBinder
{
    public Task BindModelAsync(ModelBindingContext context)
    {
        var value = context.ValueProvider.GetValue(context.ModelName);
        if (value == ValueProviderResult.None) return Task.CompletedTask;

        context.ModelState.SetModelValue(context.ModelName, value);
        var input = value.FirstValue?.Trim();
        if (string.IsNullOrEmpty(input))
        {
            context.Result = ModelBindingResult.Success(null);
            return Task.CompletedTask;
        }

        if (TryParse(input, out var parsed))
            context.Result = ModelBindingResult.Success(parsed);
        else
            context.ModelState.TryAddModelError(context.ModelName, localizer["Assignment.InvalidDecimal"]);

        return Task.CompletedTask;
    }

    internal static bool TryParse(string input, out decimal value)
    {
        var normalized = new StringBuilder(input.Length);
        foreach (var character in input)
        {
            if (character is >= '\u0660' and <= '\u0669') normalized.Append((char)('0' + character - '\u0660'));
            else if (character is >= '\u06F0' and <= '\u06F9') normalized.Append((char)('0' + character - '\u06F0'));
            else if (character == '\u066B') normalized.Append('.');
            else normalized.Append(character);
        }
        return decimal.TryParse(normalized.ToString(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out value);
    }
}
