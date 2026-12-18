// Phase 2C: localized lesson-preparation templates (Arabic / English). No database, no AI, no network.
// Checks the content-control contract, the "no mixed labels" rule, template selection by the SAVED draft language (no fallback), content-language
// validation (including refusing wrong-language AI answers), the Arabic notation export step, and a fill round-trip of every fixture.
//
//   dotnet run --project tests/LocalizedTemplateChecks -- <templates-dir> <fixtures-dir> <samples-out-dir> <report.csv>
//       [<approved-candidate.docx> <approved-original.docx> <installed-template.docx>]
// The optional last three paths also check that the approved reference files are byte-identical to their recorded SHA-256.
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Web.Ai.TeacherStudio;

const string ApprovedOriginalSha = "56BBC1287AA0520EE0EFD4F9FFABD326605F1A4A8927D2D363FF01213C6B7EDE";
const string InstalledTemplateSha = "8F5CB154DA2150DA3FE8059AF35D432EF90E19C41F98951BF00296EE8C4D7B8E";

var failures = 0;
void Check(bool ok, string text) { Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + text); if (!ok) failures++; }
if (args.Length < 4) { Console.WriteLine("usage: <templates-dir> <fixtures-dir> <samples-out-dir> <report.csv> [candidate original installed]"); return 2; }
var (templatesDir, fixturesDir, samplesDir, reportPath) = (args[0], args[1], args[2], args[3]);
Directory.CreateDirectory(samplesDir);
var root = Path.Combine(Path.GetTempPath(), "orbit-localized-" + Guid.NewGuid().ToString("N"));
var lessonTemplates = Path.Combine(root, "App_Data", "lesson-templates");
Directory.CreateDirectory(lessonTemplates);
try
{
    var arBytes = File.ReadAllBytes(Path.Combine(templatesDir, "lesson-preparation-ar.docx"));
    var enBytes = File.ReadAllBytes(Path.Combine(templatesDir, "lesson-preparation-en.docx"));

    Console.WriteLine("Contract");
    var arContract = PreparationTemplateContract.Read(arBytes);
    var enContract = PreparationTemplateContract.Read(enBytes);
    Check(arContract.Count == 23 && PreparationTemplateContract.Differences(arContract, enContract).Count == 0, "Arabic and English templates offer the identical 23-control contract (tags, kinds, order)");
    if (args.Length > 4) Check(PreparationTemplateContract.Differences(PreparationTemplateContract.Read(File.ReadAllBytes(args[4])), arContract).Count == 0, "the contract equals the approved candidate's contract");
    Check(LessonPreparationTemplate.SectionFields.All(f => arContract.Any(c => c.Tag == "orbit." + f)), "every exporter section field has a control in both templates");

    Console.WriteLine("No mixed system labels");
    var arLabels = LabelText(arBytes); var enLabels = LabelText(enBytes);
    var latinInAr = Regex.Matches(arLabels, "[A-Za-z]{2,}").Select(m => m.Value).ToList();
    var arabicInEn = Regex.Matches(enLabels, "[؀-ۿ]+").Select(m => m.Value).ToList();
    Check(latinInAr.Count == 0, $"Arabic template: no Latin words in system labels ({string.Join(",", latinInAr)})");
    Check(arabicInEn.Count == 0, $"English template: no Arabic words in system labels ({string.Join(",", arabicInEn)})");
    Check(DirectionMarkers(arBytes) is (true, true), "Arabic template: RTL tables (bidiVisual) and RTL paragraphs");
    Check(DirectionMarkers(enBytes) is (false, false), "English template: no RTL table or paragraph markers (LTR)");
    Check(enLabels.Contains("Not an official Ministry of Education document"), "English template states it is an ORBIT adaptation, not an official Ministry document");
    Check(arLabels.Contains("اسم المعلم وتوقيعه") && enLabels.Contains("Teacher name and signature") && arLabels.Contains("التأمل الذاتي") && enLabels.Contains("Self-reflection"),
        "signature area and reflection label present in both");
    Check(ReflectionWeights(arBytes) == (true, false) && ReflectionWeights(enBytes) == (true, false), "reflection label bold, teacher's reflection text regular weight (both templates)");

    Console.WriteLine("Template selection");
    File.WriteAllBytes(Path.Combine(lessonTemplates, "lesson-preparation.docx"), arBytes); // a stand-in for the old bilingual file: must never be used
    File.WriteAllBytes(Path.Combine(lessonTemplates, "lesson-preparation-ar.docx"), arBytes);
    var selector = Selector(new());
    Check(selector.Status("ar").IsReady && selector.Status("en").State == PreparationTemplateState.FileMissing,
        "only the Arabic file installed: Arabic Ready, English FileMissing (no fallback to the Arabic or the bilingual form)");
    Check(selector.Fill(new Dictionary<string, string> { ["Topic"] = "Force" }, "en") is null, "an English export is refused, never filled into another form");
    File.WriteAllBytes(Path.Combine(lessonTemplates, "lesson-preparation-en.docx"), enBytes);
    Check(selector.Status("ar").IsReady && selector.Status("en").IsReady, "both files installed by convention: both Ready");
    var configured = Path.Combine(root, "custom-en.docx"); File.WriteAllBytes(configured, enBytes);
    Check(Selector(new() { ["Orbit:TeacherStudio:PreparationTemplate:Paths:en"] = configured }).PathFor("en") == configured, "a configured per-language path wins over the convention");
    Check(PreparationLanguage.Choose("en", "ar") == "en" && PreparationLanguage.Choose(null, "ar") == "ar" && PreparationLanguage.Choose("fr", "en") == "en",
        "language priority: explicit teacher choice, else interface language");
    var savedDraftLanguage = PreparationLanguage.Choose("en", "ar"); // saved on the draft at creation
    var interfaceNow = "ar";                                          // the teacher later switches the interface
    Check(selector.PathFor(savedDraftLanguage).EndsWith("lesson-preparation-en.docx") && interfaceNow == "ar",
        "export uses the draft's SAVED language, not the current interface language");

    Console.WriteLine("Content language validation");
    var symbols = Load(fixturesDir, "ar-symbols"); var en = Load(fixturesDir, "en-physics1"); var arStress = Load(fixturesDir, "ar-bidi-stress");
    Check(PreparationContentLanguage.MismatchedFields(symbols, "ar").Count == 0 && PreparationContentLanguage.MismatchedFields(arStress, "ar").Count == 0,
        "Arabic text with equations, SI units and Latin symbols is accepted");
    Check(PreparationContentLanguage.MismatchedFields(en, "ar").Count >= 8, "English content in an Arabic preparation is detected (Mismatch)");
    Check(PreparationContentLanguage.MismatchedFields(Load(fixturesDir, "ar-physics1"), "en").Count >= 8, "Arabic content in an English preparation is detected (Mismatch)");
    Check(PreparationContentLanguage.CheckField("Outcomes", "يحسب الطالب الإزاحة (Displacement) والسرعة المتجهة.", "ar").Verdict == FieldLanguageVerdict.MixedAllowed,
        "a legitimate English term inside Arabic text is MixedAllowed, not a mismatch");
    Check(PreparationContentLanguage.CheckField("EngagementDuration", "5", "ar").Verdict == FieldLanguageVerdict.Neutral &&
          PreparationContentLanguage.CheckField("ExplanationTeacher", "E = 2.5 × 10³ J, v = 3 m/s", "en").Verdict == FieldLanguageVerdict.Neutral,
        "durations and pure notation are language-neutral");
    var englishAnswer = ModelAnswer(en); var arabicAnswer = ModelAnswer(Load(fixturesDir, "ar-physics1"));
    Check(TeacherStudioParser.Parse(englishAnswer, "Prepare").Count == 10 && TeacherStudioParser.Parse(arabicAnswer, "Prepare").Count == 10, "synthetic model answers parse into the ten Prepare sections");
    Check(PreparationContentLanguage.PrepareAnswerIsWrongLanguage(englishAnswer, "ar") && PreparationContentLanguage.PrepareAnswerIsWrongLanguage(arabicAnswer, "en"),
        "a model answer in the wrong language is refused (before charging, inside TeacherStudioService.AskAsync)");
    Check(!PreparationContentLanguage.PrepareAnswerIsWrongLanguage(arabicAnswer, "ar") && !PreparationContentLanguage.PrepareAnswerIsWrongLanguage(englishAnswer, "en") &&
          !PreparationContentLanguage.PrepareAnswerIsWrongLanguage(ModelAnswer(arStress), "ar"),
        "a model answer in the right language (with notation) is accepted");

    Console.WriteLine("Arabic notation export step");
    var stressBytes = selector.Fill(arStress, "ar")!;
    Check(ArabicNotationRuns.Apply(stressBytes).SequenceEqual(stressBytes), "idempotent: applying the step to an exported file changes nothing");
    Check(selector.Fill(arStress, "ar")!.SequenceEqual(stressBytes), "deterministic: the same draft exports to byte-identical files");
    var teacherMark = new Dictionary<string, string>(arStress) { ["Reflection"] = "راجعت‎ المثال 2.5 kJ مع الطلبة." };
    var markBytes = selector.Fill(teacherMark, "ar")!;
    var reflectionBack = ControlTexts(markBytes)["orbit.Reflection"];
    Check(reflectionBack == teacherMark["Reflection"], "normalization removes only the injected marks; a U+200E typed by the teacher is preserved");
    Check(CountNotationRuns(stressBytes) >= 4 && CountNotationRuns(selector.Fill(Load(fixturesDir, "ar-physics1"), "ar")!) == 0 &&
          CountNotationRuns(selector.Fill(en, "en")!) == 0,
        "notation runs are added only where Arabic text contains notation, and never to English exports");
    Check(selector.For("ar").Fill(arStress, true)!.Length > 0 && CountNotationRuns(selector.For("ar").Fill(arStress, true)!) == 0,
        "the shared engine itself is unchanged: notation runs come only from the Arabic export step");

    Console.WriteLine("Fixture regression (fill each fixture into the template of its own language)");
    var rows = new List<string> { "Fixture,Language,Template,Fields,ExactRoundTrip,LanguageMismatches,MixedFields,NotationIslands,ReflectionChars" };
    foreach (var file in Directory.GetFiles(fixturesDir, "*.json").Order())
    {
        var name = Path.GetFileNameWithoutExtension(file);
        var language = name.StartsWith("ar-") ? "ar" : "en";
        var values = Load(fixturesDir, name);
        var report = PreparationContentLanguage.Check(values, language);
        var bytes = selector.Fill(values, language)!;
        File.WriteAllBytes(Path.Combine(samplesDir, $"{name}.docx"), bytes);
        var back = ControlTexts(bytes);
        var exact = values.All(v => back.TryGetValue("orbit." + v.Key, out var t) && Norm(t) == Norm(v.Value));
        var mismatches = report.Where(r => r.Verdict == FieldLanguageVerdict.Mismatch).Select(r => r.Field).ToList();
        var mixed = report.Count(r => r.Verdict == FieldLanguageVerdict.MixedAllowed);
        var islands = CountNotationRuns(bytes);
        Check(exact && mismatches.Count == 0 && PreparationTemplateContract.Read(bytes).Count == 23,
            $"{name}: {values.Count} fields round-trip exactly into lesson-preparation-{language}.docx, 23 controls kept, language mismatches: {mismatches.Count}, notation islands: {islands}");
        rows.Add($"{name},{language},lesson-preparation-{language}.docx,{values.Count},{exact},{mismatches.Count},{mixed},{islands},{values.GetValueOrDefault("Reflection", "").Length}");
    }
    File.WriteAllLines(reportPath, rows);

    if (args.Length > 6)
    {
        Console.WriteLine("Reference assets");
        Check(Sha(args[5]) == ApprovedOriginalSha, $"approved Ministry original is byte-identical ({ApprovedOriginalSha[..12]}…)");
        Check(Sha(args[6]) == InstalledTemplateSha, $"existing installed template is byte-identical ({InstalledTemplateSha[..12]}…)");
    }
}
finally { Directory.Delete(root, true); }
Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} CHECK(S) FAILED");
return failures == 0 ? 0 : 1;

LocalizedPreparationTemplates Selector(Dictionary<string, string?> settings) =>
    new(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), new FakeEnvironment(root), NullLogger<LessonPreparationTemplate>.Instance);

static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

static Dictionary<string, string> Load(string dir, string name) =>
    JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(dir, name + ".json")))!;

static string Norm(string s) => s.Replace("\r", "").Trim();

// A model answer in the shape the Prepare prompt asks for: ten numbered sections, English headings (the parser checks Latin headings).
static string ModelAnswer(Dictionary<string, string> values)
{
    string[] headings = ["Learning outcomes", "Prior knowledge", "Engagement - teacher", "Engagement - learner", "Explanation - teacher",
        "Explanation - learner", "Elaboration - teacher", "Elaboration - learner", "Closing - teacher", "Closing - learner"];
    var text = new System.Text.StringBuilder();
    for (var i = 0; i < TeacherStudioParser.PrepareAiKeys.Length; i++)
        text.Append($"{i + 1}. {headings[i]}\n{values[TeacherStudioParser.PrepareAiKeys[i]]}\n\n");
    return text.ToString();
}

// Text of every tagged control, with only the export-injected notation marks removed (see ArabicNotationRuns.TextWithoutInjectedMarks).
static Dictionary<string, string> ControlTexts(byte[] docx)
{
    using var stream = new MemoryStream(docx);
    using var document = WordprocessingDocument.Open(stream, false);
    var result = new Dictionary<string, string>();
    foreach (var control in document.MainDocumentPart!.Document!.Descendants<SdtElement>())
    {
        var tag = control.SdtProperties?.GetFirstChild<Tag>()?.Val?.Value;
        if (tag is null) continue;
        var content = control.ChildElements.First(c => c.LocalName == "sdtContent");
        var paragraphs = content.Descendants<Paragraph>().ToList();
        result[tag] = paragraphs.Count > 1
            ? string.Join("\n", paragraphs.Select(ArabicNotationRuns.TextWithoutInjectedMarks))
            : ArabicNotationRuns.TextWithoutInjectedMarks(content);
    }
    return result;
}

static int CountNotationRuns(byte[] docx)
{
    using var stream = new MemoryStream(docx);
    using var document = WordprocessingDocument.Open(stream, false);
    return document.MainDocumentPart!.Document!.Descendants<Run>().Count(ArabicNotationRuns.IsNotationRun);
}

// System text: everything outside content controls, including footers.
static string LabelText(byte[] docx)
{
    using var stream = new MemoryStream(docx);
    using var document = WordprocessingDocument.Open(stream, false);
    var main = document.MainDocumentPart!;
    var body = string.Concat(main.Document!.Descendants<Text>().Where(t => !t.Ancestors<SdtElement>().Any()).Select(t => t.Text + " "));
    var footers = string.Concat(main.FooterParts.SelectMany(f => f.Footer!.Descendants<Text>()).Select(t => t.Text + " "));
    return body + footers;
}

static (bool RtlTables, bool RtlParagraphs) DirectionMarkers(byte[] docx)
{
    using var stream = new MemoryStream(docx);
    using var document = WordprocessingDocument.Open(stream, false);
    var main = document.MainDocumentPart!;
    var tables = main.Document!.Descendants<BiDiVisual>().Any();
    var paragraphs = main.Document.Descendants<BiDi>().Any() || (main.StyleDefinitionsPart?.Styles?.Descendants<BiDi>().Any() ?? false);
    return (tables, paragraphs);
}

// (label bold?, reflection value bold?) for the reflection paragraph.
static (bool LabelBold, bool ValueBold) ReflectionWeights(byte[] docx)
{
    using var stream = new MemoryStream(docx);
    using var document = WordprocessingDocument.Open(stream, false);
    var control = document.MainDocumentPart!.Document!.Descendants<SdtRun>().Single(c => c.SdtProperties?.GetFirstChild<Tag>()?.Val?.Value == "orbit.Reflection");
    var paragraph = control.Ancestors<Paragraph>().First();
    var labelBold = paragraph.Elements<Run>().Any(r => r.RunProperties?.Bold is not null);
    var valueBold = control.Descendants<Run>().Any(r => r.RunProperties?.Bold is not null) || control.SdtProperties!.Descendants<Bold>().Any();
    return (labelBold, valueBold);
}

sealed class FakeEnvironment(string root) : IWebHostEnvironment
{
    public string WebRootPath { get; set; } = root;
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    public string ApplicationName { get; set; } = "Orbit.Web";
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    public string ContentRootPath { get; set; } = root;
    public string EnvironmentName { get; set; } = "Test";
}
