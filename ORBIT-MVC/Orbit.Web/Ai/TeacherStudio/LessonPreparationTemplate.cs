using System.Text.Json;
using System.Text;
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
        ["Topic", "Subject", "Grade", "GradeSection", "UnitTitle", "DurationMinutes", "PeriodCount", "PeriodOrder", "DeliveryDate", "AttendanceSummary",
         // Optional (step 2): filled by a control tagged "orbit.TeacherName" if a template has one; otherwise see TeacherNameLine.
         "TeacherName"];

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
        return FillAtPath(ConfiguredPath()!, values, rightToLeft, false);
    }

    /// <summary>Isolated localized export path. It is not used by the production controller until activation is approved.</summary>
    public byte[]? FillLocalized(IReadOnlyDictionary<string, string> values, string language)
    {
        if (language is not ("ar" or "en")) return null;
        var key = language == "ar" ? "ArPath" : "EnPath";
        var configured = configuration[$"Orbit:TeacherStudio:PreparationTemplate:Localized:{key}"];
        if (string.IsNullOrWhiteSpace(configured)) return null;
        var path = Path.IsPathRooted(configured) ? configured : Path.Combine(environment.ContentRootPath, configured);
        if (!File.Exists(path)) return null;
        using (var source = WordprocessingDocument.Open(path, false))
        {
            var tags = Controls(source).Select(ControlTag).OfType<string>().ToList();
            var expected = SectionFields.Concat(["Subject", "UnitTitle", "Topic", "PeriodCount", "GradeSection",
                "AttendanceSummary", "PeriodOrder", "DeliveryDate"]).Select(field => TagPrefix + field).ToHashSet();
            if (tags.Count != expected.Count || tags.Distinct().Count() != tags.Count || !expected.SetEquals(tags)) return null;
        }
        return FillAtPath(path, values, language == "ar", true);
    }

    private byte[] FillAtPath(string path, IReadOnlyDictionary<string, string> values, bool rightToLeft, bool isolateMixedText)
    {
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
                Replace(control, isolateMixedText && rightToLeft ? IsolateLeftToRightSpans(text) : text, rightToLeft);
            }
            // The approved templates print the teacher label as plain text (no control): the authenticated teacher's name is written after
            // it in this exported copy only. A template with its own TeacherName control was already filled above.
            if (!Controls(document).Any(c => ControlTag(c) is { } tag && mapping.GetValueOrDefault(tag) == "TeacherName"))
                if (values.TryGetValue("TeacherName", out var teacherName) && document.MainDocumentPart?.Document?.Body is { } body)
                    TeacherNameLine.Apply(body, teacherName, rightToLeft);
            // The whole form, with its signatures, stays on its one page.
            if (document.MainDocumentPart?.Document is { } filled && !PreparationPageFit.Apply(filled))
                log.LogWarning("The lesson preparation is too long for the one page of the official form, even with the smallest text.");
            document.MainDocumentPart?.Document?.Save();
            foreach (var part in document.MainDocumentPart?.HeaderParts ?? []) part.Header?.Save();
            foreach (var part in document.MainDocumentPart?.FooterParts ?? []) part.Footer?.Save();
        }
        return stream.ToArray();
    }

    // Unicode directional isolates give embedded equations their own reading context without altering the
    // teacher's saved draft. They are inserted only in the exported copy and can be removed to recover
    // the original field value exactly. Word and LibreOffice both honor these standard Unicode controls.
    private static string IsolateLeftToRightSpans(string value)
    {
        if (value.IndexOfAny(['\u2066', '\u2069']) >= 0) return value;
        // A numeric or Latin-only value has no Arabic/LTR boundary to isolate; wrapping it can
        // disturb small administrative cells such as the lesson-period count.
        if (!value.Any(IsArabicLetter)) return value;
        var result = new StringBuilder(value.Length + 8);
        var index = 0;
        while (index < value.Length)
        {
            if (IsArabicLetter(value[index])) { result.Append(value[index++]); continue; }
            var start = index;
            while (index < value.Length && !IsArabicLetter(value[index])) index++;
            var segment = value[start..index];
            var strong = -1;
            for (var i = 0; i < segment.Length; i++)
                if ((char.IsLetterOrDigit(segment[i]) && !IsArabicCodePoint(segment[i])) || segment[i] is '½' or '¼' or '¾')
                { strong = i; break; }
            if (strong < 0) { result.Append(segment); continue; }
            while (strong > 0 && segment[strong - 1] is '(' or '[' or '{' or '+' or '-' or '−') strong--;
            var end = segment.Length;
            while (end > strong && (char.IsWhiteSpace(segment[end - 1]) || segment[end - 1] is '،' or '؛' or '؟')) end--;
            result.Append(segment.AsSpan(0, strong));
            result.Append('\u2066');
            result.Append(segment.AsSpan(strong, end - strong));
            result.Append('\u2069');
            result.Append(segment.AsSpan(end));
        }
        return result.ToString();
    }

    private static bool IsArabicLetter(char value) => char.IsLetter(value) && IsArabicCodePoint(value);

    private static bool IsArabicCodePoint(char value) =>
        (value is >= '\u0600' and <= '\u06FF' or >= '\u0750' and <= '\u077F' or >= '\u08A0' and <= '\u08FF');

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
        string? sectionName = null, (byte Day, byte Period)? period = null, (int Present, int Absent, int Late)? attendance = null,
        string? teacherName = null)
    {
        var values = new Dictionary<string, string>
        {
            // The official form has no field for the origin of a lesson, so it stands next to the title.
            ["Topic"] = General.GeneralLesson.Is(page.Draft) ? $"{page.Draft.Topic} ({General.GeneralLesson.ShortLabel(page.Draft.Language == "ar")})" : page.Draft.Topic, ["Subject"] = subjectName, ["Grade"] = gradeName,
            ["GradeSection"] = sectionName is { Length: > 0 } ? $"{gradeName} - {sectionName}" : gradeName,
            ["UnitTitle"] = unitTitle ?? page.Draft.UnitTitle ?? "",
            ["DurationMinutes"] = page.Draft.DurationMinutes.ToString(),
            ["PeriodCount"] = TeacherLessonOptions.PeriodCount(page.Draft.DurationMinutes).ToString(),
            ["PeriodOrder"] = period is { } p ? p.Period.ToString() : "",
            // The real delivery date (set once, only when the teacher marks the lesson delivered - see TeacherAiDraft.DeliveredAt),
            // never the timetable's recurring weekly day: a schedule says "this class meets Mondays", not "it met on 2026-12-15".
            ["DeliveryDate"] = page.Draft.DeliveredAt is { } delivered ? delivered.ToString("yyyy-MM-dd") : "",
            ["AttendanceSummary"] = attendance is { } a ? $"{a.Absent}/{a.Present + a.Absent + a.Late}" : "",
            // The authenticated teacher's own name (TeacherStudioService.ResolveTeacherNameAsync), or blank - never guessed.
            ["TeacherName"] = TeacherNameLine.Clean(teacherName) ?? ""
        };
        // The official form has no source list that could explain ORBIT's internal citation markers ("[S1]"), so the printed text has none
        // (LessonCitations.ForExport). The saved draft keeps them as provenance. Wording, line breaks, formulas and units are unchanged.
        foreach (var section in page.Sections) values[section.Key] = LessonCitations.ForExport(section.Body);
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
                var paragraph = blockContent.Elements<Paragraph>().FirstOrDefault();
                if (paragraph is null) blockContent.Append(paragraph = new Paragraph());
                foreach (var extra in blockContent.Elements<Paragraph>().Skip(1).ToList()) extra.Remove();
                ReplaceParagraphText(paragraph, lines, rightToLeft);
                break;
            case SdtRun run:
                var runContent = run.SdtContentRun ??= new SdtContentRun();
                var lineRun = runContent.Elements<Run>().FirstOrDefault();
                if (lineRun is null) runContent.Append(lineRun = new Run());
                foreach (var extra in runContent.Elements<Run>().Skip(1).ToList()) extra.Remove();
                ReplaceRunText(lineRun, lines, rightToLeft);
                break;
            case SdtCell cell:
                var cellContent = cell.SdtContentCell;
                var tableCell = cellContent?.Elements<TableCell>().FirstOrDefault();
                if (tableCell is null) break;
                var cellParagraph = tableCell.Elements<Paragraph>().FirstOrDefault();
                if (cellParagraph is null) tableCell.Append(cellParagraph = new Paragraph());
                foreach (var extra in tableCell.Elements<Paragraph>().Skip(1).ToList()) extra.Remove();
                ReplaceParagraphText(cellParagraph, lines, rightToLeft);
                break;
        }
    }

    /// <summary>Keep the template's paragraph and run formatting while replacing only its text.</summary>
    private static void ReplaceParagraphText(Paragraph paragraph, string[] lines, bool rightToLeft)
    {
        var properties = paragraph.ParagraphProperties;
        if (rightToLeft && properties?.GetFirstChild<BiDi>() is null)
        {
            properties ??= paragraph.PrependChild(new ParagraphProperties());
            InsertBiDi(properties);
        }
        var run = paragraph.Elements<Run>().FirstOrDefault();
        if (run is null) paragraph.Append(run = new Run());
        foreach (var extra in paragraph.Elements<Run>().Skip(1).ToList()) extra.Remove();
        ReplaceRunText(run, lines, rightToLeft);
    }

    private static void ReplaceRunText(Run run, string[] lines, bool rightToLeft)
    {
        var properties = run.RunProperties;
        foreach (var child in run.ChildElements.Where(child => child is not RunProperties).ToList()) child.Remove();
        if (properties is not null || rightToLeft)
        {
            var clean = CleanRunProperties(properties, rightToLeft);
            if (properties is null) run.PrependChild(clean); else run.ReplaceChild(clean, properties);
        }
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) run.Append(new Break());
            run.Append(new Text(lines[i]) { Space = SpaceProcessingModeValues.Preserve });
        }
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
