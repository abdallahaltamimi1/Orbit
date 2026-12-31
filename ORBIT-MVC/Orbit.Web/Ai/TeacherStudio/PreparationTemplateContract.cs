using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>One content control of a template: its tag and whether it sits in a table cell, a paragraph, or inline in a line of text.</summary>
public sealed record TemplateControl(string Tag, string Kind);

/// <summary>
/// The "content-control contract": the list of tagged controls a template offers. The Arabic and English templates must offer exactly
/// the same list, so one values dictionary fills both and nothing is silently dropped in one language. Run at startup (or in a check
/// program) and refuse a template pair that differs.
/// </summary>
public static class PreparationTemplateContract
{
    public static IReadOnlyList<TemplateControl> Read(byte[] docx)
    {
        using var stream = new MemoryStream(docx);
        using var document = WordprocessingDocument.Open(stream, false);
        var controls = new List<TemplateControl>();
        foreach (var control in document.MainDocumentPart?.Document?.Descendants<SdtElement>() ?? [])
        {
            var tag = control.SdtProperties?.GetFirstChild<Tag>()?.Val?.Value;
            if (tag is null) continue;
            var kind = control switch { SdtCell => "cell", SdtBlock => "block", SdtRun => "inline", _ => "other" };
            controls.Add(new TemplateControl(tag, kind));
        }
        return controls;
    }

    /// <summary>The differences between two templates' contracts; an empty list means identical (same tags, same kinds, same order).</summary>
    public static IReadOnlyList<string> Differences(IReadOnlyList<TemplateControl> first, IReadOnlyList<TemplateControl> second)
    {
        var problems = new List<string>();
        foreach (var control in first.Except(second)) problems.Add($"only in the first template: {control.Tag} ({control.Kind})");
        foreach (var control in second.Except(first)) problems.Add($"only in the second template: {control.Tag} ({control.Kind})");
        if (problems.Count == 0 && !first.SequenceEqual(second)) problems.Add("same controls, different reading order");
        if (first.GroupBy(control => control.Tag).Any(group => group.Count() > 1)) problems.Add("a tag is used more than once");
        return problems;
    }
}
