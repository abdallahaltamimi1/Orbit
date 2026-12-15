using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Rendering.Pptx;

var outDir = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "generated");
Directory.CreateDirectory(outDir);

var deck = new LessonDeckSpec(
    new DeckMeta("Test Topic", "Physics", "9", "ar", 10, "Official"),
    new List<SlideSpec>
    {
        new(SlideLayout.Title, new SlideNotes(3, new[] { "step" }),
            Title: new TitleContent("Topic Heading", "English sub", "Hook?", "zap")),
    });

var bytes = PptxDeckRenderer.Render(deck);
var path = Path.Combine(outDir, "onlytitle.pptx");
File.WriteAllBytes(path, bytes);
Console.WriteLine($"Wrote {path} ({bytes.Length} bytes)");

using var ms = new MemoryStream(bytes);
using var doc = PresentationDocument.Open(ms, false);
var validator = new OpenXmlValidator(FileFormatVersions.Office2016);
var errors = validator.Validate(doc).ToList();
Console.WriteLine($"Validation: {errors.Count} issue(s)");
foreach (var e in errors) Console.WriteLine($"  [{e.Part?.Uri}] {e.Description}");
