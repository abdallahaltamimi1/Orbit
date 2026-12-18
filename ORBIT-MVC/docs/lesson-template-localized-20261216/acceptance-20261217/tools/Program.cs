// 40-document regression through the INTEGRATED export path: values recovered from the 40 Phase 2C/2D DOCX fixtures are re-filled with
// LocalizedPreparationTemplates.Fill (installed ar/en templates + Arabic notation step), then checked for the 23-control contract, exact
// field content, and paginated by the route's own LessonPreparationPagination (real LibreOffice + pdfinfo stand-in).
//   Regression40 <fixtures-dir> <out-dir> <report.csv> <soffice> <pdfinfo>
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Web.Ai.TeacherStudio;

var (src, outDir, report, soffice, pdfinfo) = (args[0], args[1], args[2], args[3], args[4]);
Directory.CreateDirectory(outDir);
var contentRoot = @"C:\Projects\ORBIT\ORBIT-MVC\Orbit.Web";
var templates = new LocalizedPreparationTemplates(new ConfigurationBuilder().Build(), new Env(contentRoot), NullLogger<LessonPreparationTemplate>.Instance);
var pagination = new LessonPreparationPagination(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
    ["Orbit:TeacherStudio:PreparationTemplate:Renderer:SofficePath"] = soffice,
    ["Orbit:TeacherStudio:PreparationTemplate:Renderer:PdfInfoPath"] = pdfinfo,
    ["Orbit:TeacherStudio:PreparationTemplate:Renderer:TimeoutSeconds"] = "120" }).Build());
var isolates = new[] { '\u2066', '\u2067', '\u2068', '\u2069' };
string Squash(string s) => new string(s.Where(c => !char.IsWhiteSpace(c) && Array.IndexOf(isolates, c) < 0).ToArray());

var lines = new List<string> { "\"Fixture\",\"Language\",\"Controls\",\"FieldsExact\",\"IsolatesInOutput\",\"NotationRuns\",\"PaginationState\",\"PaginationPages\"" };
var failures = 0;
foreach (var file in Directory.GetFiles(src, "*.docx").OrderBy(f => f, StringComparer.Ordinal))
{
    var name = Path.GetFileNameWithoutExtension(file);
    var language = System.Text.RegularExpressions.Regex.IsMatch(name, "(^|-)ar(-|$)") ? "ar" : "en";
    // Inputs: remove only the LRI/PDI isolates the earlier (Phase 2D) exporter inserted into these fixture files.
    var values = Read(File.ReadAllBytes(file), out _).ToDictionary(kv => kv.Key, kv => new string(kv.Value.Where(c => Array.IndexOf(isolates, c) < 0).ToArray()));
    var bytes = templates.Fill(values, language) ?? throw new InvalidOperationException("template not ready: " + language);
    File.WriteAllBytes(Path.Combine(outDir, name + ".docx"), bytes);
    var back = Read(bytes, out var controls);
    var exact = values.Count == 23 && values.All(kv => back.TryGetValue(kv.Key, out var v) && Squash(v) == Squash(kv.Value));
    var diffs = values.Where(kv => !back.TryGetValue(kv.Key, out var v) || Squash(v) != Squash(kv.Value)).Select(kv => kv.Key).ToList();
    using var doc = WordprocessingDocument.Open(new MemoryStream(bytes), false);
    var text = doc.MainDocumentPart!.Document!.Body!.InnerText;
    var isolatesOut = text.Count(c => Array.IndexOf(isolates, c) >= 0);
    var notationRuns = doc.MainDocumentPart.Document.Descendants<Run>().Count(r => r.InnerText.Length >= 2 && r.InnerText[0] == '\u200E' && r.InnerText[^1] == '\u200E');
    var page = await pagination.VerifyAsync(bytes);
    if (controls != 23 || !exact || isolatesOut != 0) failures++;
    Console.WriteLine($"{name,-30} {language} controls={controls} exact={exact}{(diffs.Count > 0 ? " diff:" + string.Join('|', diffs) : "")} isolates={isolatesOut} notationRuns={notationRuns} pagination={page.State}/{page.Pages}");
    lines.Add($"\"{name}\",\"{language}\",\"{controls}\",\"{exact}\",\"{isolatesOut}\",\"{notationRuns}\",\"{page.State}\",\"{page.Pages}\"");
}
File.WriteAllLines(report, lines);
Console.WriteLine(failures == 0 ? "ALL 40 PASSED contract/integrity" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;

// 23 orbit.* control values. Paragraphs -> '\n', breaks -> '\n'; placeholder text counts as empty; export-injected notation marks removed.
static Dictionary<string, string> Read(byte[] docx, out int controls)
{
    using var doc = WordprocessingDocument.Open(new MemoryStream(docx), false);
    var result = new Dictionary<string, string>(StringComparer.Ordinal);
    var sdts = doc.MainDocumentPart!.Document!.Descendants<SdtElement>()
        .Where(s => s.SdtProperties?.GetFirstChild<Tag>()?.Val?.Value?.StartsWith("orbit.") == true).ToList();
    controls = sdts.Select(s => s.SdtProperties!.GetFirstChild<Tag>()!.Val!.Value).Distinct().Count();
    foreach (var sdt in sdts)
    {
        var key = sdt.SdtProperties!.GetFirstChild<Tag>()!.Val!.Value!["orbit.".Length..];
        if (sdt.SdtProperties.GetFirstChild<ShowingPlaceholder>() is not null) { result[key] = ""; continue; }
        var content = sdt.ChildElements.First(c => c.LocalName is "sdtContent");
        var paragraphs = content.Descendants<Paragraph>().ToList();
        IEnumerable<OpenXmlElement> blocks = paragraphs.Count > 0 ? paragraphs : [content];
        result[key] = string.Join("\n", blocks.Select(p => ArabicNotationRuns.TextWithoutInjectedMarks(p)));
    }
    return result;
}

sealed class Env(string root) : IWebHostEnvironment
{
    public string WebRootPath { get; set; } = root;
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    public string ApplicationName { get; set; } = "Orbit.Web";
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    public string ContentRootPath { get; set; } = root;
    public string EnvironmentName { get; set; } = "Test";
}
