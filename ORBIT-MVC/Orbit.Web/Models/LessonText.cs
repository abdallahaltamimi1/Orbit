using System.Text;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Html;
using Orbit.Web.Ai.StudentLearning;

namespace Orbit.Web.Models;

/// <summary>
/// Renders generated lesson text for the student lesson player: everything is HTML-encoded, and each [S#] source marker becomes a
/// small citation chip pointing to the lesson's source list (the marker's title is in the chip's tooltip).
/// </summary>
public static partial class LessonText
{
    [GeneratedRegex(@"\s*\[S(\d+)\]")] private static partial Regex Marker();

    // Format explicit notation only. Keep mixed-language equations together and encode all model text.
    [GeneratedRegex(@"(?<![\p{L}\d])(?<number>\d+(?:\.\d+)?)[eE](?<exponent>[+−-]?\d+)(?![\p{L}\d])|(?<=[\p{L}\d)])\^(?<power>[+−-]?\d+)(?!\d|\.\d)|(?<=\s)[x*](?=\s)|(?<=\d)\*(?=\d)")]
    private static partial Regex Notation();

    // A number, with its unit when it has one: "5", "5 m/s²", "2.5 kg·m/s^2", "3E8 m/s".
    private const string Unit = @"(?:km|cm|mm|kg|mg|mL|mol|min|kPa|kJ|kW|Pa|Hz|°C|Ω|[mgsNJWVAKLh])(?![a-zA-Z])(?:\^?[−-]?\d|[⁻⁺]?[¹²³]+)?";
    private const string Quantity = @"\d+(?:\.\d+)?(?:[Ee][+−-]?\d+)?";
    private const string Units = @"(?:\s?" + Unit + @"(?:\s?[·⋅/]\s?" + Unit + @")*)";

    [GeneratedRegex(@"(?<![\p{L}\d])(?:[a-zA-Zα-ω]|[A-Z]{2,3})(?:_\d+)?\s*=\s*[+\-−]?(?:" + Quantity + Units + @"?|[a-zA-Zα-ω]\b)(?:\s*(?:[×÷+*/−=-]\s*|x\s+)?(?:" + Quantity + Units + @"?|[a-zA-Zα-ω]\b|\^[−+-]?\d+|[¹²³]))*|(?<unit>(?<![\p{L}\d.])[−-]?" + Quantity + Units + ")")]
    private static partial Regex Equation();

    private static void AppendNotation(StringBuilder html, string text, bool formula)
    {
        var start = 0;
        foreach (Match match in Notation().Matches(text))
        {
            html.Append(HtmlEncoder.Default.Encode(text[start..match.Index]));
            if (match.Groups["number"].Success)
                html.Append(HtmlEncoder.Default.Encode(match.Groups["number"].Value)).Append(" × 10");
            var power = match.Groups["power"].Value + match.Groups["exponent"].Value;
            if (power.Length > 0)
                html.Append("<sup>").Append(HtmlEncoder.Default.Encode(power.Replace('-', '−'))).Append("</sup>");
            else
            {
                // A standalone variable x must stay a variable, including on the right of an equals sign.
                var left = text[..match.Index].TrimEnd();
                var right = text[(match.Index + 1)..].TrimStart();
                var multiply = formula && left.Length > 0 && right.Length > 0 &&
                    (char.IsLetterOrDigit(left[^1]) || left[^1] == ')') &&
                    (char.IsLetterOrDigit(right[0]) || right[0] == '(');
                html.Append(multiply ? "×" : match.Value);
            }
            start = match.Index + match.Length;
        }
        html.Append(HtmlEncoder.Default.Encode(text[start..]));
    }

    private static void AppendText(StringBuilder html, string text, bool formula)
    {
        if (formula)
        {
            AppendNotation(html, text, true);
            return;
        }
        var start = 0;
        foreach (Match match in Equation().Matches(text))
        {
            AppendNotation(html, text[start..match.Index], false);
            html.Append(match.Groups["unit"].Success ? "<bdi class=\"sa-quantity\" dir=\"ltr\">" : "<bdi class=\"sa-math\" dir=\"ltr\">");
            AppendNotation(html, match.Value, true);
            html.Append("</bdi>");
            start = match.Index + match.Length;
        }
        AppendNotation(html, text[start..], false);
    }

    /// <summary>
    /// The texts of an interactive lesson that need more than plain text (formulas, units, powers, source markers), as encoded HTML by their own text.
    /// The page shows every other text as it is, so one renderer serves the written and the interactive lesson.
    /// </summary>
    public static Dictionary<string, string> Rich(IEnumerable<string?> texts, IReadOnlyList<LearningCitation> citations)
    {
        var rich = new Dictionary<string, string>();
        foreach (var text in texts.OfType<string>().Where(text => text.Length > 0).Distinct())
            if (Render(text, citations).ToString() is { } html && html != HtmlEncoder.Default.Encode(text)) rich[text] = html;
        return rich;
    }

    public static IHtmlContent Formula(string text, IReadOnlyList<LearningCitation> citations) =>
        Render(text, citations, formula: true);

    public static IHtmlContent Render(string text, IReadOnlyList<LearningCitation> citations, bool summary = false, bool formula = false)
    {
        var target = summary ? "#sa-summary-sources" : "#sa-sources";
        var html = new StringBuilder();
        var last = 0;
        foreach (Match match in Marker().Matches(text))
        {
            AppendText(html, text[last..match.Index], formula);
            var marker = "S" + match.Groups[1].Value;
            var source = citations.FirstOrDefault(c => c.Marker == marker);
            var title = source is null ? marker : $"{source.SourceTitle} · {source.PageStart}-{source.PageEnd}";
            html.Append("<sup class=\"sa-cite\"><a href=\"").Append(target).Append("\" title=\"").Append(HtmlEncoder.Default.Encode(title)).Append("\">")
                .Append(HtmlEncoder.Default.Encode(marker)).Append("</a></sup>");
            last = match.Index + match.Length;
        }
        AppendText(html, text[last..], formula);
        return new HtmlString(html.ToString());
    }
}
