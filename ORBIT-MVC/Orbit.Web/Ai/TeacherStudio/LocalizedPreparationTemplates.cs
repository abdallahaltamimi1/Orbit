namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// Picks the official lesson-preparation template that matches a preparation's SAVED language and hands it to the one shared export
/// engine (<see cref="LessonPreparationTemplate"/>, unchanged). There is no second engine and no second data model: both templates carry the
/// same 23 content-control tags ("orbit.Outcomes", ...), so the same values dictionary fills either file.
///
/// Where the files are:
///   Orbit:TeacherStudio:PreparationTemplate:Paths:ar  (default App_Data/lesson-templates/lesson-preparation-ar.docx)
///   Orbit:TeacherStudio:PreparationTemplate:Paths:en  (default App_Data/lesson-templates/lesson-preparation-en.docx)
///
/// Rule: there is NO fallback - not to the other language and not to the old bilingual lesson-preparation.docx. If the English file is
/// missing, English preparations report FileMissing and stay blocked; Arabic keeps working. Exporting into the wrong form would mix languages,
/// which ORBIT's localization rule forbids.
///
/// Design pattern: Strategy chosen by configuration - the language selects which template file the unchanged engine uses.
/// </summary>
public sealed class LocalizedPreparationTemplates(IConfiguration configuration, IWebHostEnvironment environment, ILogger<LessonPreparationTemplate> log)
{
    private const string PathsSection = "Orbit:TeacherStudio:PreparationTemplate:Paths:";

    public string PathFor(string language)
    {
        if (!PreparationLanguage.IsSupported(language)) throw new ArgumentOutOfRangeException(nameof(language), language, "Only ar and en are supported.");
        var path = configuration[PathsSection + language];
        if (string.IsNullOrWhiteSpace(path)) path = Path.Combine("App_Data", "lesson-templates", $"lesson-preparation-{language}.docx");
        return Path.IsPathRooted(path) ? path : Path.Combine(environment.ContentRootPath, path);
    }

    /// <summary>
    /// The shared engine, pointed at this language's file. The path is always passed explicitly, so the engine can never fall back to its
    /// own default (the bilingual lesson-preparation.docx).
    /// </summary>
    public LessonPreparationTemplate For(string language)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Orbit:TeacherStudio:PreparationTemplate:Path"] = PathFor(language),
            ["Orbit:TeacherStudio:PreparationTemplate:Language"] = language,
            ["Orbit:TeacherStudio:PreparationTemplate:Name"] = configuration[$"Orbit:TeacherStudio:PreparationTemplate:Names:{language}"],
        };
        var languageConfiguration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new LessonPreparationTemplate(languageConfiguration, environment, log);
    }

    public PreparationTemplateStatus Status(string language) => For(language).Status();

    /// <summary>The status of every supported language, for the Prepare page's language choice.</summary>
    public IReadOnlyDictionary<string, PreparationTemplateStatus> StatusByLanguage() =>
        PreparationLanguage.All.ToDictionary(language => language, Status);

    /// <summary>
    /// The filled Word file for a preparation in <paramref name="language"/>; null when that language's template is not ready.
    /// An Arabic export also gets <see cref="ArabicNotationRuns"/> (export only; the saved draft is never changed).
    /// </summary>
    public byte[]? Fill(IReadOnlyDictionary<string, string> values, string language)
    {
        var bytes = For(language).Fill(values, PreparationLanguage.IsRightToLeft(language));
        if (bytes is null) return null;
        return language == PreparationLanguage.Arabic ? ArabicNotationRuns.Apply(bytes) : bytes;
    }
}
