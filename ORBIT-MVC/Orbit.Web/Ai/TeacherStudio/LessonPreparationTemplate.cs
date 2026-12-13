using System.Text.Json;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Orbit.Web.Ai.TeacherStudio;

public enum PreparationTemplateState { Ready, NotConfigured, FileMissing, Invalid }

/// <summary>What the Prepare Lesson page needs to know: can a preparation be generated, what the template is called, and what is missing.</summary>
public sealed record PreparationTemplateStatus(PreparationTemplateState State, string? Name, IReadOnlyList<string> MissingFields)
{
    public bool IsReady => State == PreparationTemplateState.Ready;
}

/// <summary>
/// Fills the school's OFFICIAL lesson-preparation Word template (.docx) with a finished, validated preparation.
///
/// The pipeline around it (see TeacherStudioService): retrieve curriculum content (RAG) -> the AI writes STRUCTURED data (the ten Prepare sections)
/// -> the teacher reviews and edits it -> THIS class maps that data into the template and saves a NEW file. The AI never writes the Word file.
///
/// How the mapping works: the template author marks each place with a Word content control (Developer tab -> Rich Text content control) and
/// gives it the tag "orbit.&lt;Field&gt;", for example "orbit.Outcomes". A content control keeps its table cell, fonts, colours and place in
/// headers or footers, so layout, logos and orientation of the original are untouched; only the control's text is replaced. A mapping file
/// (the template path with ".mapping.json" appended) may use other tags: { "controls": { "MyTagInTheTemplate": "Outcomes" } }.
///
/// Nothing here invents a template. With no file configured the status is NotConfigured and generation stays blocked. The original is only ever
/// read; the result is built from a copy in memory.
/// </summary>
public sealed class LessonPreparationTemplate(IConfiguration configuration, IWebHostEnvironment environment, ILogger<LessonPreparationTemplate> log)
{
    /// <summary>The data ORBIT can put into a template: the AI sections and the teacher-set stage durations (see TeacherStudioParser), plus
    /// whatever InfoFields below adds from the lesson record and its context.</summary>
    public static readonly IReadOnlyList<string> SectionFields = TeacherStudioParser.PrepareKeys;

    /// <summary>
    /// Identification fields the official template needs that are not part of the AI-generated sections. PeriodOrder, DeliveryDate and
    /// AttendanceSummary are always supplied as an empty string (see <see cref="Values"/>) until a prepared lesson is linked to an actual
    /// timetable slot and, for attendance, a delivered and recorded session - never invented ahead of time. GradeSection shows the grade
    /// alone until a class-section picker is built (see docs/DEVELOPMENT-STATUS.md for the planned, owner-reviewed migration).
    /// </summary>
    public static readonly IReadOnlyList<string> InfoFields =
        ["Topic", "Subject", "Grade", "GradeSection", "UnitTitle", "DurationMinutes", "PeriodCount", "PeriodOrder", "DeliveryDate", "AttendanceSummary"];

    private const string TagPrefix = "orbit.";

    private string? ConfiguredPath()
    {
        var path = configuration["Orbit:TeacherStudio:PreparationTemplate:Path"];
        // Convention: the owner can simply drop the official file here, without any configuration.
        if (string.IsNullOrWhiteSpace(path)) path = Path.Combine("App_Data", "lesson-templates", "lesson-preparation.docx");
        return Path.IsPathRooted(path) ? path : Path.Combine(environment.ContentRootPath, path);
    }

    /// <summary>The language of the official template ("ar" or "en") when the owner set one in the configuration; the Prepare page then writes in it.</summary>
    public string? Language => configuration["Orbit:TeacherStudio:PreparationTemplate:Language"] is "ar" or "en" ? configuration["Orbit:TeacherStudio:PreparationTemplate:Language"] : null;

    public PreparationTemplateStatus Status()
    {
        var path = ConfiguredPath()!;
        if (!File.Exists(path))
            return new(configuration["Orbit:TeacherStudio:PreparationTemplate:Path"] is { Length: > 0 }
                ? PreparationTemplateState.FileMissing : PreparationTemplateState.NotConfigured, null, []);
        var name = configuration["Orbit:TeacherStudio:PreparationTemplate:Name"];
        if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(path);
        try
        {
            var mapping = ReadMapping(path);
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            using var document = WordprocessingDocument.Open(stream, false);
            var found = Controls(document).Select(control => ControlTag(control)).OfType<string>()
                .Select(tag => mapping.GetValueOrDefault(tag)).OfType<string>().ToHashSet();
            var missing = SectionFields.Where(field => !found.Contains(field)).ToList();
            if (missing.Count > 0)
                log.LogWarning("The lesson-preparation template has no content control for: {Fields}.", string.Join(", ", missing));
            return new(missing.Count == 0 ? PreparationTemplateState.Ready : PreparationTemplateState.Invalid, name, missing);
        }
        catch (Exception ex) when (ex is OpenXmlPackageException or InvalidDataException or IOException or JsonException or FormatException)
        {
            log.LogWarning(ex, "The lesson-preparation template could not be read.");
            return new(PreparationTemplateState.Invalid, name, []);
        }
    }

    /// <summary>The finished Word file as bytes, or null when the template is not ready. The template file itself is never changed.</summary>
    public byte[]? Fill(IReadOnlyDictionary<string, string> values, bool rightToLeft)
    {
        if (!Status().IsReady) return null;
        var path = ConfiguredPath()!;
        var mapping = ReadMapping(path);
        using var stream = new MemoryStream();
        var original = File.ReadAllBytes(path);
        stream.Write(original, 0, original.Length);
        stream.Position = 0;
        using (var document = WordprocessingDocument.Open(stream, true))
        {
            foreach (var control in Controls(document).ToList())
            {
                var tag = ControlTag(control);
                if (tag is null || !mapping.TryGetValue(tag, out var field) || !values.TryGetValue(field, out var text)) continue;
                Replace(control, text, rightToLeft);
            }
            document.MainDocumentPart?.Document?.Save();
            foreach (var part in document.MainDocumentPart?.HeaderParts ?? []) part.Header?.Save();
            foreach (var part in document.MainDocumentPart?.FooterParts ?? []) part.Footer?.Save();
        }
        return stream.ToArray();
    }

    /// <summary>
    /// The values to put into the template, from a saved Prepare draft (the teacher's reviewed text, not the model's first answer).
    /// <paramref name="unitTitle"/> comes from the caller because resolving it for an Official lesson needs the curriculum tree
    /// (<see cref="Orbit.Web.Ai.Admin.AiCurriculumService.ResolveUnitTitleAsync"/>), which this class does not have access to.
    /// <paramref name="sectionName"/>, <paramref name="period"/> and <paramref name="attendance"/> are likewise resolved by the
    /// caller (<see cref="Orbit.Web.Ai.TeacherStudio.TeacherStudioService"/>) from the teacher's real teaching assignment, the real
    /// published timetable, and real recorded attendance - every one of them is null until that real fact exists, and this method
    /// never invents a value to fill the gap; the template cell is simply left blank (see <see cref="InfoFields"/>).
    /// </summary>
    public static Dictionary<string, string> Values(TeacherStudioPage page, string subjectName, string gradeName, string? unitTitle,
        string? sectionName = null, (byte Day, byte Period)? period = null, (int Present, int Absent, int Late)? attendance = null)
    {
        var values = new Dictionary<string, string>
        {
            ["Topic"] = page.Draft.Topic, ["Subject"] = subjectName, ["Grade"] = gradeName,
            ["GradeSection"] = sectionName is { Length: > 0 } ? $"{gradeName} - {sectionName}" : gradeName,
            ["UnitTitle"] = unitTitle ?? page.Draft.UnitTitle ?? "",
            ["DurationMinutes"] = page.Draft.DurationMinutes.ToString(),
            ["PeriodCount"] = TeacherLessonOptions.PeriodCount(page.Draft.DurationMinutes).ToString(),
            ["PeriodOrder"] = period is { } p ? p.Period.ToString() : "",
            // The real delivery date (set once, only when the teacher marks the lesson delivered - see TeacherAiDraft.DeliveredAt),
            // never the timetable's recurring weekly day: a schedule says "this class meets Mondays", not "it met on 2026-12-15".
            ["DeliveryDate"] = page.Draft.DeliveredAt is { } delivered ? delivered.ToString("yyyy-MM-dd") : "",
            ["AttendanceSummary"] = attendance is { } a ? $"{a.Absent}/{a.Present + a.Absent + a.Late}" : ""
        };
        foreach (var section in page.Sections) values[section.Key] = section.Body;
        return values;
    }

    private Dictionary<string, string> ReadMapping(string templatePath)
    {
        // Default: tag "orbit.Outcomes" fills the field "Outcomes".
        var map = SectionFields.Concat(InfoFields).ToDictionary(field => TagPrefix + field, field => field);
        var file = templatePath + ".mapping.json";
        if (!File.Exists(file)) return map;
        using var json = JsonDocument.Parse(File.ReadAllText(file));
        if (json.RootElement.TryGetProperty("controls", out var controls))
            foreach (var entry in controls.EnumerateObject())
                if (entry.Value.GetString() is { } field && (SectionFields.Contains(field) || InfoFields.Contains(field))) map[entry.Name] = field;
        return map;
    }

    private static IEnumerable<SdtElement> Controls(WordprocessingDocument document)
    {
        var main = document.MainDocumentPart;
        if (main is null) yield break;
        foreach (var control in main.Document?.Descendants<SdtElement>() ?? []) yield return control;
        foreach (var header in main.HeaderParts) foreach (var control in header.Header?.Descendants<SdtElement>() ?? []) yield return control;
        foreach (var footer in main.FooterParts) foreach (var control in footer.Footer?.Descendants<SdtElement>() ?? []) yield return control;
    }

    private static string? ControlTag(SdtElement control) => control.SdtProperties?.GetFirstChild<Tag>()?.Val?.Value;

    private static void Replace(SdtElement control, string text, bool rightToLeft)
    {
        var lines = text.Replace("\r", "").Split('\n');
        // The text is real content now, not the grey placeholder.
        control.SdtProperties?.RemoveAllChildren<ShowingPlaceholder>();
        switch (control)
        {
            case SdtBlock block:
                var blockContent = block.SdtContentBlock ??= new SdtContentBlock();
                var prototype = blockContent.Elements<Paragraph>().FirstOrDefault();
                blockContent.RemoveAllChildren();
                foreach (var line in lines) blockContent.Append(NewParagraph(prototype, line, rightToLeft));
                break;
            case SdtRun run:
                var runContent = run.SdtContentRun ??= new SdtContentRun();
                var runProps = runContent.Descendants<Run>().FirstOrDefault()?.RunProperties;
                runContent.RemoveAllChildren();
                var lineRun = new Run();
                if (runProps is not null) lineRun.Append(CleanRunProperties(runProps, rightToLeft));
                for (var i = 0; i < lines.Length; i++)
                {
                    if (i > 0) lineRun.Append(new Break());
                    lineRun.Append(new Text(lines[i]) { Space = SpaceProcessingModeValues.Preserve });
                }
                runContent.Append(lineRun);
                break;
            case SdtCell cell:
                var cellContent = cell.SdtContentCell;
                var tableCell = cellContent?.Elements<TableCell>().FirstOrDefault();
                if (tableCell is null) break;
                var cellPrototype = tableCell.Elements<Paragraph>().FirstOrDefault();
                foreach (var paragraph in tableCell.Elements<Paragraph>().ToList()) paragraph.Remove();
                foreach (var line in lines) tableCell.Append(NewParagraph(cellPrototype, line, rightToLeft));
                break;
        }
    }

    /// <summary>A paragraph that looks like the template's own placeholder paragraph (style, alignment, font) but holds one line of the lesson.</summary>
    private static Paragraph NewParagraph(Paragraph? prototype, string line, bool rightToLeft)
    {
        var paragraph = new Paragraph();
        var properties = prototype?.ParagraphProperties?.CloneNode(true) as ParagraphProperties;
        if (rightToLeft && properties?.GetFirstChild<BiDi>() is null)
        {
            properties ??= new ParagraphProperties();
            InsertBiDi(properties);
        }
        if (properties is not null) paragraph.Append(properties);
        var runProps = prototype?.Descendants<Run>().FirstOrDefault()?.RunProperties;
        var run = new Run();
        if (runProps is not null || rightToLeft) run.Append(CleanRunProperties(runProps, rightToLeft));
        run.Append(new Text(line) { Space = SpaceProcessingModeValues.Preserve });
        paragraph.Append(run);
        return paragraph;
    }

    private static RunProperties CleanRunProperties(RunProperties? source, bool rightToLeft)
    {
        var properties = source?.CloneNode(true) as RunProperties ?? new RunProperties();
        // "PlaceholderText" is the grey style Word gives an empty content control.
        if (properties.RunStyle?.Val?.Value == "PlaceholderText") properties.RunStyle = null;
        if (rightToLeft && properties.GetFirstChild<RightToLeftText>() is null)
        {
            // Word's schema is ordered: the right-to-left switch goes before the complex-script, emphasis and language settings.
            var later = properties.ChildElements.FirstOrDefault(child => child is ComplexScript or Emphasis or Languages);
            var rtl = new RightToLeftText();
            if (later is null) properties.Append(rtl); else properties.InsertBefore(rtl, later);
        }
        return properties;
    }

    private static void InsertBiDi(ParagraphProperties properties)
    {
        // The bidi element must come after the style, numbering, borders and tab settings, but before spacing, indents and alignment.
        var before = properties.ChildElements.LastOrDefault(child => child is ParagraphStyleId or KeepNext or KeepLines or PageBreakBefore or
            FrameProperties or WidowControl or NumberingProperties or SuppressLineNumbers or ParagraphBorders or Shading or Tabs or
            SuppressAutoHyphens or Kinsoku or WordWrap or OverflowPunctuation or TopLinePunctuation or AutoSpaceDE or AutoSpaceDN);
        var bidi = new BiDi();
        if (before is null) properties.PrependChild(bidi); else properties.InsertAfter(bidi, before);
    }
}
