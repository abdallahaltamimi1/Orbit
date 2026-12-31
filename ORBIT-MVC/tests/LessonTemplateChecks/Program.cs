using System.Security.Cryptography;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Web.Ai.TeacherStudio;
using W = DocumentFormat.OpenXml.Wordprocessing;

// Checks of the lesson forms' rules and of the official-template pipeline. No database, no AI, no network.
// The Word template built here is a FICTIONAL TEST FIXTURE made only to exercise the code; it is NOT the school's official template.
//   dotnet run --project tests/LessonTemplateChecks                -> run the checks
//   dotnet run --project tests/LessonTemplateChecks -- <file.docx>  -> also write the fictional fixture to that path (for browser checks)
if (args is ["--subjects", var subjects]) return await SubjectEvaluation.RunAsync(subjects);
if (args is ["--recorded", var cases0, .. var runs]) return SubjectEvaluation.Recorded(cases0, runs);
var failures = 0;
void Check(bool condition, string text) { Console.WriteLine((condition ? "  PASS  " : "  FAIL  ") + text); if (!condition) failures++; }

var work = Path.Combine(Path.GetTempPath(), "orbit-template-checks-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(work);
try
{
    // ---- Lesson options ------------------------------------------------------------------------------------
    Check(TeacherLessonOptions.IsValidStrategy("recommend") && TeacherLessonOptions.IsValidStrategy("coop,brain,inq,pbl,disc,direct") &&
          TeacherLessonOptions.IsValidStrategy("cooperative") && !TeacherLessonOptions.IsValidStrategy("coop,unknown") && !TeacherLessonOptions.IsValidStrategy(""),
        "strategy values: recommend, new short codes and older codes are valid; unknown ones are not");
    Check("coop,brain,inq,pbl,disc,direct".Length <= 40, "all six strategies fit the 40-character draft column");
    Check(TeacherLessonOptions.NormalizeStrategy(["brain", "bogus", "coop", "coop"]) == "coop,brain" && TeacherLessonOptions.NormalizeStrategy([]) == "recommend",
        "manual strategies are filtered to known codes, in form order, once each");
    TeachingPlanChecks.Run(Check);
    VerificationChecks.Run(Check);
LessonModelChecks.Run(Check);
LessonDocumentChecks.Run(Check);
GeneratedLessonChecks.Run(Check);
LessonQualityChecks.Run(Check);
ArabicNotationChecks.Run(Check);
AnswerRuleChecks.Run(Check);
SavedLessonChecks.Run(Check);
var cases = new DirectoryInfo(AppContext.BaseDirectory);
while (cases is not null && !Directory.Exists(Path.Combine(cases.FullName, "tests", "lesson-evaluation"))) cases = cases.Parent;
if ((cases is not null ? Path.Combine(cases.FullName, "tests", "lesson-evaluation") : Directory.Exists("tests/lesson-evaluation") ? "tests/lesson-evaluation" : null) is { } evaluation) await SubjectEvaluation.RunAsync(evaluation, Check);
else Console.WriteLine("  SKIP  the subject evaluation: its files were not found");
// Optional and read-only: lessons exported from an isolated database.
if (args is ["--stored-lessons", var storedLessons]) LessonModelChecks.Stored(storedLessons, Check);
    var input = new TeacherStudioInput { Topic = "Force", Workflow = "Create", Strategy = "coop,brain", CustomStrategy = "Jigsaw",
        Components = [TeacherLessonOptions.ComponentsBase, "visuals", "homework", "videos"], Instructions = "Use\r\nlocal \"examples\"" };
    var text = TeacherLessonOptions.BuildInstruction(input);
    Check(text.Contains("Cooperative Learning, Brainstorming, Jigsaw") && text.Contains("Illustrations:") && text.Contains("Homework:") && text.Contains("never a web address"),
        "the request names the strategies, illustrations, homework and a no-links video idea");
    Check(text.Contains("only the cited, authorized sources") && text.Contains("never go beyond the sources") && !text.Contains("\r") && !text.Contains("\"examples\""),
        "the sources stay the only source of facts; the teacher's wish is one quoted line");
    Check(!TeacherLessonOptions.BuildInstruction(new TeacherStudioInput { Topic = "Force", Workflow = "Create", Strategy = "recommend" }).Contains("Lesson parts"),
        "an older form (no component list) sends no component wording");
    var all = TeacherStudioParser.CreateKeys.Select(key => new TeacherStudioSection(key, key, "body text " + key)).ToList();
    var kept = TeacherLessonOptions.KeepChosenSections(all, [TeacherLessonOptions.ComponentsBase, "examples", "experiments"]).Select(x => x.Key).ToList();
    Check(kept.SequenceEqual(["Objectives", "Introduction", "Examples", "Activities", "Summary"]), "unticked parts are left out; objectives, introduction and summary always stay");
    Check(TeacherStudioParser.Valid(all, "Create") && TeacherStudioParser.Valid(all.Where(x => x.Key != "Examples").ToList(), "Create") &&
          !TeacherStudioParser.Valid(all.Where(x => x.Key != "Summary").ToList(), "Create") && !TeacherStudioParser.Valid([.. all, all[0]], "Create"),
        "a created lesson may omit optional parts but never a required one, and never repeat a part");
    Check(!TeacherStudioParser.Valid(all.Take(6).ToList(), "Prepare"), "a preparation needs its full shape (the current or the legacy one), never a partial list");

    // ---- Official template pipeline --------------------------------------------------------------------------
    PreparationTemplateStatus StatusFor(string? path)
    {
        var settings = new Dictionary<string, string?>();
        if (path is not null) settings["Orbit:TeacherStudio:PreparationTemplate:Path"] = path;
        return Template(settings).Status();
    }
    LessonPreparationTemplate Template(Dictionary<string, string?> settings) =>
        new(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), new FakeEnvironment(work), NullLogger<LessonPreparationTemplate>.Instance);

    Check(StatusFor(null).State == PreparationTemplateState.NotConfigured, "no template file: NotConfigured, generation stays blocked");
    Check(StatusFor(Path.Combine(work, "absent.docx")).State == PreparationTemplateState.FileMissing, "a configured path with no file: FileMissing");
    var broken = Path.Combine(work, "broken.docx"); File.WriteAllText(broken, "not a word file");
    Check(StatusFor(broken).State == PreparationTemplateState.Invalid, "a file that is not a Word document: Invalid");

    var incomplete = Path.Combine(work, "incomplete.docx"); BuildFixture(incomplete, leaveOut: "Reflection");
    var incompleteStatus = StatusFor(incomplete);
    Check(incompleteStatus.State == PreparationTemplateState.Invalid && incompleteStatus.MissingFields.SequenceEqual(["Reflection"]), "a template without a control for one field: Invalid, and it names the field");

    var good = Path.Combine(work, "official-fixture.docx"); BuildFixture(good);
    if (args.Length == 1) { File.Copy(good, args[0], true); Console.WriteLine("Fictional fixture written to " + args[0]); }
    var before = SHA256.HashData(File.ReadAllBytes(good));
    var template = Template(new() { ["Orbit:TeacherStudio:PreparationTemplate:Path"] = good, ["Orbit:TeacherStudio:PreparationTemplate:Language"] = "ar" });
    Check(template.Status().IsReady && template.Language == "ar", "a template with every field: Ready, and the owner's language setting is read");
    var values = LessonPreparationTemplate.Values(new TeacherStudioPage(new Orbit.Web.Data.TeacherAiDraft { Topic = "القوة والتسارع", DurationMinutes = 45, Language = "ar" },
        TeacherStudioParser.PrepareKeys.Select(key => new TeacherStudioSection(key, key, key == "EngagementTeacher" ? "سطر أول\nسطر ثانٍ" : "نص " + key)).ToList(), [], true, null), "الفيزياء", "الصف التاسع", "النظام والفوضى");
    var bytes = template.Fill(values, true);
    Check(bytes is not null && bytes.Length > 1000, "Fill returns a new Word file");
    Check(SHA256.HashData(File.ReadAllBytes(good)).SequenceEqual(before), "the original template file is not changed");
    using var stream = new MemoryStream(bytes!);
    using var document = WordprocessingDocument.Open(stream, false);
    var body = document.MainDocumentPart!.Document!.Body!;
    var plain = body.InnerText;
    Check(plain.Contains("نص Outcomes") && plain.Contains("سطر أول") && plain.Contains("القوة والتسارع"), "section text and lesson facts are placed into the controls");
    // Phase 2C (approved 2026-12-16) keeps the template's own paragraph and run, so a multi-line value is ONE paragraph with line breaks.
    // Updated in AI core step 2: this check still expected the older one-paragraph-per-line output and stopped the run.
    var multiLine = body.Descendants<Paragraph>().First(p => p.InnerText == "سطر أولسطر ثانٍ");
    Check(multiLine.Descendants<Break>().Count() == 1 && string.Join("|", multiLine.Descendants<Text>().Select(x => x.Text)) == "سطر أول|سطر ثانٍ",
        "a multi-line value keeps its lines (one line break between them) in the template's own paragraph");
    // BuildFixture pairs fields two per row and pads the last row with one empty, untagged cell when the field count is odd.
    var expectedCells = LessonPreparationTemplate.SectionFields.Count + LessonPreparationTemplate.SectionFields.Count % 2;
    Check(body.Descendants<Table>().Count() == 1 && body.Descendants<TableCell>().Count() == expectedCells, "the template's table and its cells are kept");
    Check(document.MainDocumentPart.HeaderParts.First().Header!.InnerText.Contains("الصف التاسع"), "a control in the page header is filled too");
    Check(body.Descendants<SectionProperties>().First().GetFirstChild<PageSize>()?.Orient?.Value == PageOrientationValues.Landscape, "page orientation is kept");
    Check(multiLine.ParagraphProperties?.GetFirstChild<BiDi>() is not null && multiLine.Descendants<RunProperties>().First().GetFirstChild<RightToLeftText>() is not null, "Arabic text is right-to-left");
    Check(multiLine.Descendants<RunProperties>().First().GetFirstChild<RunFonts>()?.Ascii?.Value == "Arial" && multiLine.Descendants<RunProperties>().First().RunStyle is null, "the template's font is kept and the grey placeholder style is dropped");
    Check(!body.Descendants<ShowingPlaceholder>().Any(), "filled controls no longer show as placeholders");
}
finally { Directory.Delete(work, true); }
Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

// A fictional landscape template: a header control, a table whose cells hold the ten fields' controls (one in a cell, one as inline text) and block controls.
static void BuildFixture(string path, string? leaveOut = null)
{
    using var document = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
    var main = document.AddMainDocumentPart();
    var header = main.AddNewPart<HeaderPart>();
    header.Header = new Header(new Paragraph(new Run(new Text("FICTIONAL TEST TEMPLATE ")),
        new SdtRun(new SdtProperties(new Tag { Val = "orbit.Grade" }, new ShowingPlaceholder()), new SdtContentRun(new Run(new RunProperties(new RunStyle { Val = "PlaceholderText" }), new Text("grade"))))));
    var headerId = main.GetIdOfPart(header);
    var fieldKeys = LessonPreparationTemplate.SectionFields.Where(key => key != leaveOut).ToList();
    var body = new Body();
    body.Append(new Paragraph(new Run(new Text("Topic: ")),
        new SdtRun(new SdtProperties(new Tag { Val = "orbit.Topic" }), new SdtContentRun(new Run(new Text("topic"))))));
    var table = new Table(new TableProperties(new TableBorders(new TopBorder { Val = BorderValues.Single, Size = 4 })));
    var cells = new List<TableCell>();
    foreach (var key in fieldKeys)
    {
        var prototype = new Paragraph(new ParagraphProperties(new Justification { Val = JustificationValues.Right }),
            new Run(new RunProperties(new RunStyle { Val = "PlaceholderText" }, new RunFonts { Ascii = "Arial", ComplexScript = "Arial" }), new Text(key)));
        OpenXmlElement control = cells.Count % 2 == 0
            ? new SdtBlock(new SdtProperties(new Tag { Val = "orbit." + key }, new ShowingPlaceholder()), new SdtContentBlock(prototype))
            : new SdtBlock(new SdtProperties(new Tag { Val = "orbit." + key }), new SdtContentBlock(prototype));
        cells.Add(new TableCell(control));
    }
    for (var i = 0; i < cells.Count; i += 2)
    {
        var row = new TableRow(cells[i]);
        if (i + 1 < cells.Count) row.Append(cells[i + 1]); else row.Append(new TableCell(new Paragraph()));
        table.Append(row);
    }
    body.Append(table);
    body.Append(new SectionProperties(new HeaderReference { Type = HeaderFooterValues.Default, Id = headerId },
        new PageSize { Width = 16838, Height = 11906, Orient = PageOrientationValues.Landscape }));
    main.Document = new Document(body);
    main.Document.Save();
}

sealed class FakeEnvironment(string root) : IHostEnvironment, Microsoft.AspNetCore.Hosting.IWebHostEnvironment
{
    public string ApplicationName { get; set; } = "checks";
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    public string ContentRootPath { get; set; } = root;
    public string EnvironmentName { get; set; } = "Test";
    public string WebRootPath { get; set; } = root;
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
}
