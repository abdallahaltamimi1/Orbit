using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Areas.Admin.Controllers;
using Orbit.Web.Data;

/// <summary>
/// Curriculum extraction (admin) and custom lessons (teacher). Part 1 tests the pure reading rules with plain text. Part 2 uses the
/// isolated database with a stand-in model that returns whatever the check needs, so every outcome (good answer, invented entries,
/// model down) is repeatable. The data is synthetic test text, not curriculum content.
/// </summary>
internal static class CurriculumExtractionChecks
{
    // A small contents page in the shape printed books use: "title ..... page", with an introduction and a glossary that are not units.
    private const string ContentsText =
        "Contents Page ............................................. Introduction 5 ............................................ " +
        "Unit 1: Measurement 7 ............................................. Starter activity: units 9 ............................................ " +
        "Lesson 1: The International System 10 ............................................. Lesson 2: Significant Figures 19 ............................................. " +
        "Unit 2: Motion 30 ............................................. Lesson 1: Newton's Laws 31 ............................................. Glossary 40 .............................................";

    private const string PlainText = "Plain text without any contents list at all.";
    private const string BookText = ContentsText + "\n\nNewton's second law: force equals mass times acceleration. Force is measured in newtons. " +
        "A classroom activity compares acceleration at different masses under the same applied force.";

    public static async Task RunAsync(TestWorld world)
    {
        PureReadingRules();
        await LessonReliabilityAsync();
        await ExtractionAsync(world);
        await CustomLessonsAsync(world);
        AdminEndpointsAreProtected();
    }

    // ------------------------------------------------------------------------------------------------------
    // Part 1: reading a table of contents (no database)
    // ------------------------------------------------------------------------------------------------------
    private static void PureReadingRules()
    {
        Verify.Section("Curriculum extraction: reading a table of contents (pure rules)");

        var overlapA = "alpha beta gamma delta epsilon zeta eta theta iota kappa";
        var overlapB = "zeta eta theta iota kappa lambda mu nu";
        Verify.That(CurriculumTocReader.JoinOverlapping([overlapA, overlapB]) == "alpha beta gamma delta epsilon zeta eta theta iota kappa lambda mu nu",
            "chunks that overlap are joined without repeating the shared text");

        var chunks = new List<BookChunk>
        {
            new(0, 1, 1, "Title page of the book"),
            new(1, 2, 3, ContentsText[..300]),
            new(2, 3, 3, ContentsText.Substring(250)),
            new(3, 6, 6, "Foreword text with no dotted lines at all."),
            new(9, 60, 60, "Exercise: fill the blank .................................. later in the book")
        };
        var toc = CurriculumTocReader.FindTableOfContents(chunks);
        Verify.That(toc is not null && toc.Text.Contains("Unit 2: Motion") && !toc.Text.Contains("Exercise") && toc.FirstPdfPage == 2,
            "the contents are found at the front of the book; dotted lines in later exercises are ignored");
        Verify.That(CurriculumTocReader.FindTableOfContents([new BookChunk(0, 1, 1, "No contents here"), new BookChunk(1, 2, 2, "Plain text")]) is null,
            "a book without a contents list gives nothing (no guessing)");

        var parsed = CurriculumTocReader.ParseWithPattern(ContentsText);
        Verify.That(parsed.Count == 5 && parsed.Count(e => e.Kind == TocKind.Unit) == 2 && parsed[0].Title == "Unit 1: Measurement" && parsed[0].Page == 7,
            "the fixed pattern reads units and lessons with their pages and leaves out the introduction, the starter activity and the glossary");

        var tree = CurriculumTocReader.BuildHierarchy(parsed, ContentsText, "en");
        Verify.That(tree.Units.Count == 2 && tree.Units[0].Lessons.Count == 2 && tree.Units[1].Lessons.Count == 1,
            "the hierarchy keeps the printed order: 2 units, 2 + 1 lessons");
        Verify.That(tree.Units[0].Lessons[0].PageStart == 10 && tree.Units[0].Lessons[0].PageEnd == 18 && tree.Units[1].Lessons[0].PageEnd == 39,
            "a lesson ends on the page before the next contents entry (the glossary closes the last lesson)");
        Verify.That(tree.Units[0].TitleEn == "Unit 1: Measurement" && tree.Units[0].TitleAr == "Unit 1: Measurement",
            "titles are kept exactly as printed; the other language starts as a copy, never a translation");

        // The model only LABELS the printed lines (U unit, L lesson, X other). It never writes a title.
        var lines = CurriculumTocReader.NumberedLines(ContentsText);
        Verify.That(lines.Count == 8 && lines[0].Title == "Introduction" && lines[1].Title == "Unit 1: Measurement" && lines[7].Page == 40,
            "the printed lines are numbered in order, with the introduction and the glossary as lines of their own");
        var roles = CurriculumTocReader.ParseRoles("Sure!\n```json\n{\"1\":\"X\",\"2\":\"U\",\"3\":\"X\",\"4\":\"L\",\"5\":\"L\",\"6\":\"U\",\"7\":\"L\",\"8\":\"X\",\"99\":\"U\"}\n```");
        Verify.That(roles is { Count: 9 } && roles[2] == TocRole.Unit && roles[4] == TocRole.Lesson && roles[8] == TocRole.Skip,
            "the labels are found even inside a code fence and a polite sentence");
        Verify.That(CurriculumTocReader.ParseRoles("sorry, I cannot do that") is null && CurriculumTocReader.ParseRoles("{\"units\": []}") is null,
            "an answer without labels is treated as no answer");
        Verify.That(CurriculumTocReader.ParseRoles("2: u, 4 = L")!.Count == 2, "small models vary the punctuation (2: U, 4 = L) and still work");
        var agreed = CurriculumTocReader.Classify(lines, roles);
        Verify.That(agreed.Entries.Count == 5 && agreed.Disagreements == 0 && agreed.Entries.All(e => lines.Any(l => l.Title == e.Title)),
            "a line number that does not exist (99) is ignored, and every chosen title is a printed line");
        var disagreed = CurriculumTocReader.Classify(lines, new Dictionary<int, TocRole> { [2] = TocRole.Skip, [3] = TocRole.Lesson, [4] = TocRole.Unit, [5] = TocRole.Lesson, [6] = TocRole.Unit });
        Verify.That(disagreed.Disagreements == 2 && disagreed.Entries.First(e => e.Title == "Unit 1: Measurement").Kind == TocKind.Unit &&
                    disagreed.Entries.First(e => e.Title == "Lesson 1: The International System").Kind == TocKind.Lesson &&
                    disagreed.Entries.Any(e => e.Title == "Starter activity: units"),
            "an explicit printed word (Unit, Lesson) wins over the model and the disagreement is counted; an unmarked line follows the model");
        var unmarked = new List<TocLine> { new(1, "Unidad 1: Medidas", 5), new(2, "Tema 1: El sistema internacional", 6), new(3, "Glosario", 30) };
        var byModel = CurriculumTocReader.Classify(unmarked, new Dictionary<int, TocRole> { [1] = TocRole.Unit, [2] = TocRole.Lesson, [3] = TocRole.Skip });
        Verify.That(byModel.Entries.Count == 2 && CurriculumTocReader.Classify(unmarked, null).Entries.Count == 0,
            "a book whose headings use no known word is read through the model's labels; without labels nothing is guessed");

        var arabicToc = "المحتويات ............ الوحدة الأولى: القياس 7 ............ الدرس الأول: النظام الدولي للوحدات 10 ............ مسرد المصطلحات90 ............";
        var arabic = CurriculumTocReader.ParseWithPattern(arabicToc);
        Verify.That(arabic.Count == 2 && arabic[0].Kind == TocKind.Unit && arabic[1].Kind == TocKind.Lesson && arabic[1].Page == 10,
            "Arabic units (الوحدة) and lessons (الدرس) are recognised, and a glossary page written without a space still closes the last lesson");
        var arabicTree = CurriculumTocReader.BuildHierarchy(arabic, arabicToc, "ar");
        Verify.That(arabicTree.Units[0].Lessons[0].PageEnd == 89, "the last Arabic lesson ends before the glossary page");
        Verify.That(CurriculumTocReader.ToWesternDigits("الصفحة ١٠") == "الصفحة 10", "Arabic-Indic digits become 0-9 so page numbers can be compared");

        Verify.That(CurriculumTocReader.SameTitle("الوحدة الأولى: القياس", "القياس") && CurriculumTocReader.SameTitle("الدرس الأول: النظام الدولي", "الدرس الاول - النظام الدولي") &&
                    !CurriculumTocReader.SameTitle("الدرس الأول: القياس", "الدرس الأول: الحركة"),
            "the same unit is recognised with or without its numbering words and with letter variants; different titles stay different");
        Verify.That(CurriculumSubjectCodes.Same("physcis", "physics") && CurriculumSubjectCodes.Same("Physics", "physics") && !CurriculumSubjectCodes.Same("physics", "chemistry") && !CurriculumSubjectCodes.Same("", ""),
            "the known misspelling 'physcis' is the same subject as 'physics' when comparing with the school subject catalog");

        // Draft checks: what the review page may send back.
        string Draft(string units) => "{\"units\":[" + units + "]}";
        Verify.That(AiCurriculumExtractionService.CheckDraft(Draft("{\"titleAr\":\"أ\",\"titleEn\":\"A\",\"lessons\":[{\"titleAr\":\"ب\",\"titleEn\":\"B\",\"pageStart\":3,\"pageEnd\":2}]}")).ErrorKey == "Error.Extraction.Pages",
            "a page range that ends before it starts is refused");
        Verify.That(AiCurriculumExtractionService.CheckDraft(Draft("{\"titleAr\":\"أ\",\"titleEn\":\"A\",\"lessons\":[{\"titleAr\":\"ب\",\"titleEn\":\"B\"},{\"titleAr\":\"ب \",\"titleEn\":\"B2\"}]}")).ErrorKey == "Error.Extraction.Duplicate",
            "two lessons with the same title under one unit are refused");
        Verify.That(AiCurriculumExtractionService.CheckDraft(Draft("{\"titleAr\":\"" + new string('x', 161) + "\",\"titleEn\":\"A\",\"lessons\":[]}")).ErrorKey == "Error.Curriculum.Names",
            "a title longer than 160 characters is refused");
        var copied = AiCurriculumExtractionService.CheckDraft(Draft("{\"titleAr\":\"وحدة\",\"titleEn\":\"\",\"existingNodeId\":\"" + Guid.NewGuid() + "\",\"lessons\":[]}"));
        Verify.That(copied.ErrorKey is null && copied.Draft!.Units[0].TitleEn == "وحدة" && copied.Draft.Units[0].ExistingNodeId is null && copied.Draft.Units[0].Key.Length > 0,
            "a missing second-language title copies the first, a client-sent 'existing' marker is ignored, and every row gets a fresh key");
        Verify.That(AiCurriculumExtractionService.CheckDraft("{\"units\":[]}").ErrorKey == "Error.Extraction.Draft" && AiCurriculumExtractionService.CheckDraft("not json").ErrorKey == "Error.Extraction.Draft",
            "an empty or damaged draft is refused");
    }

    // ------------------------------------------------------------------------------------------------------
    // Reliability of generated lessons: reading the model's answer, and choosing the right textbook pages (no database)
    // ------------------------------------------------------------------------------------------------------
    private static async Task LessonReliabilityAsync()
    {
        Verify.Section("Lesson generation: reading the model's answer");
        string[] names = ["Objectives", "Introduction", "Concepts", "Examples", "Activities", "Assessment", "Summary"];
        string Body(int n) => $"Teaching content for section {n} that is long enough to be a real body. [S1]";
        var plain = string.Join("\n", names.Select((name, i) => $"{i + 1}. {name}\n{Body(i + 1)}"));
        Verify.That(TeacherStudioParser.Parse(plain, "Create").Count == 7, "plain numbered headings are still read exactly as before");
        var markdown = "**Lesson title**\n\n" + string.Join("\n\n", names.Select((name, i) => $"**{i + 1}. {name}:** [S1]\n*   {Body(i + 1)}"));
        var fromMarkdown = TeacherStudioParser.Parse(markdown, "Create");
        Verify.That(fromMarkdown.Count == 7 && fromMarkdown[0].Heading == "Objectives" && fromMarkdown[6].Key == "Summary", "markdown-decorated headings (**1. Objectives:** [S1]) are read and cleaned");
        var hashes = string.Join("\n", names.Select((name, i) => $"## {i + 1}. {name}\n{Body(i + 1)}"));
        Verify.That(TeacherStudioParser.Parse(hashes, "Create").Count == 7, "## headings are read too");
        var nested = string.Join("\n", names.Select((name, i) => $"**{i + 1}. {name}**\n1. first point of this section, long enough\n2. second point of this section, long enough\n3. third point of this section, long enough"));
        Verify.That(TeacherStudioParser.Parse(nested, "Create") is { Count: 7 } nestedSections && nestedSections[1].Body.Contains("2. second point"),
            "a numbered list inside a section is not mistaken for a heading");
        var surplus = plain + "\n10. Differentiation\nExtra section the lesson did not ask for, long enough to look real.";
        var trimmed = TeacherStudioParser.Parse(surplus, "Create");
        Verify.That(trimmed.Count == 7 && !trimmed[6].Body.Contains("Differentiation"), "a section the model added after the last requested one is left out");
        Verify.That(TeacherStudioParser.Parse(string.Join("\n", names.Take(6).Select((name, i) => $"{i + 1}. {name}\n{Body(i + 1)}")), "Create").Count == 0,
            "an answer that stops before the last section (cut off) is still refused");
        Verify.That(TeacherStudioParser.Parse(string.Join("\n", names.Select((name, i) => $"{(i == 2 ? 9 : i + 1)}. {name}\n{Body(i + 1)}")), "Create").Count == 0,
            "a missing or out-of-order section number is still refused");
        Verify.That(TeacherStudioParser.Parse("1. Objectives\ntoo short", "Create").Count == 0, "an answer that is too short is still refused");
        string[] createNames = ["Objectives", "Introduction", "Concepts", "Examples", "Activities", "Assessment", "Summary", "Strategy", "Timing", "Differentiation", "Reflection"];
        var wrongTemplate = string.Join("\n", createNames.Select((name, i) => $"{i + 1}. {name}\n{Body(i + 1)}"));
        Verify.That(TeacherStudioParser.Parse(wrongTemplate, "Prepare").Count == 0,
            "an answer written for the other workflow (lesson sections given to a preparation request) is refused, not filed under the wrong keys");
        var arabicHeadings = string.Join("\n", Enumerable.Range(1, 7).Select(i => $"**{i}. القسم رقم {i}:**\n{Body(i)}"));
        Verify.That(TeacherStudioParser.Parse(arabicHeadings, "Create").Count == 7, "headings written only in Arabic are accepted by their order");

        Verify.Section("Lesson generation: choosing the textbook pages (printed page = PDF page in the stored chunks)");
        var book = new KnowledgeSource { Id = "book", Title = "Physics", Language = "en" };
        var other = new KnowledgeSource { Id = "other", Title = "Other", Language = "en" };
        Chunk C(string id, int from, int to, string text) => new() { Id = id, SourceId = "book", Version = 1, PageStart = from, PageEnd = to, Text = text };
        var contents = C("contents", 3, 3, "Lesson 1: The International System of Units 10 ........................... Lesson 2: Errors 19 ...........................");
        var lessonText = C("lesson", 10, 11, "The International System of Units defines seven base units. The metre measures length and the kilogram measures mass in the system.");
        var elsewhere = C("elsewhere", 40, 41, "The International System of Units is used again in this later chapter about forces and units of force.");
        var store = new ListStore([(contents, book), (lessonText, book), (elsewhere, book), (C("same-pages-other-source", 10, 11, "The International System of Units appears in another book on the same pages."), other)]);
        var retriever = new Orbit.Ai.Retrieval.HybridRetriever(store, Microsoft.Extensions.Options.Options.Create(new Orbit.Ai.Abstractions.AiOptions()));
        var filter = new RetrievalFilter(new AiPrincipal(Guid.NewGuid().ToString(), AiRole.Teacher));
        const string title = "Lesson 1: The International System of Units";
        var plainRank = await retriever.RetrieveAsync(title, filter, 4);
        Verify.That(plainRank.Chunks[0].Chunk.Id == "contents", "without a hint the contents page ranks first, because the lesson title is printed there (the problem found)");
        var withoutRange = await retriever.RetrieveAsync(title, filter, 4, default, new Orbit.Ai.Retrieval.PageHint());
        Verify.That(withoutRange.Chunks[0].Chunk.Id != "contents", "a hint without a range only ranks contents pages down (meaning still decides the rest)");
        var ranged = await retriever.RetrieveAsync(title, filter, 4, default, new Orbit.Ai.Retrieval.PageHint("book", 10, 18));
        Verify.That(ranged.Chunks[0].Chunk.Id == "lesson" && ranged.Chunks.ToList().FindIndex(x => x.Chunk.Id == "lesson") < ranged.Chunks.ToList().FindIndex(x => x.Chunk.Id == "elsewhere"),
            "with the lesson's page range the lesson's own pages rank first");
        Verify.That(ranged.Chunks.ToList().FindIndex(x => x.Chunk.Id == "same-pages-other-source") > ranged.Chunks.ToList().FindIndex(x => x.Chunk.Id == "lesson"),
            "the page range only boosts the chunks of the lesson's own book");
        var typedCovered = await retriever.RetrieveAsync("International System of Units", filter, 4, default, new Orbit.Ai.Retrieval.PageHint(MinCoverage: 0.5));
        var typedUncovered = await retriever.RetrieveAsync("volcano eruption tectonic plates", filter, 4, default, new Orbit.Ai.Retrieval.PageHint(MinCoverage: 0.5));
        Verify.That(typedCovered.Sufficient && !typedUncovered.Sufficient, "a typed title is accepted only when the books contain most of its words (an unrelated title is not answered from the nearest pages)");
        var wrongBook = await retriever.RetrieveAsync(title, filter, 4, default, new Orbit.Ai.Retrieval.PageHint("missing-book", 10, 18));
        Verify.That(wrongBook.Chunks.Count == 4 && wrongBook.Chunks[0].Chunk.Id != "contents",
            "a range for a book that is not readable changes nothing except the contents ranking (semantic fallback)");
        Verify.That(plainRank.Chunks.Count == 4 && (await retriever.RetrieveAsync(title, filter, 4)).Chunks.Select(x => x.Chunk.Id).SequenceEqual(plainRank.Chunks.Select(x => x.Chunk.Id)),
            "no hint means exactly the old ranking (chat and student pages are unaffected)");
    }

    // A store that returns a fixed list. Authorization is the real store's job (and is tested elsewhere); here only ranking is under test.
    private sealed class ListStore(IReadOnlyList<(Chunk, KnowledgeSource)> items) : Orbit.Ai.Knowledge.IKnowledgeStore
    {
        public Task<IReadOnlyList<(Chunk Chunk, KnowledgeSource Source)>> GetReadableChunksAsync(RetrievalFilter filter, bool includeEmbeddings, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<(Chunk Chunk, KnowledgeSource Source)>>(items.Select(x => (x.Item1, x.Item2)).ToList());
        public Task<KnowledgeSource?> GetSourceAsync(string sourceId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<KnowledgeSource>> ListSourcesAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SourceVersion>> ListVersionsAsync(string sourceId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<SourceVersion> AddVersionAsync(KnowledgeSource source, SourceVersion version, IReadOnlyList<Chunk> chunks, CancellationToken ct = default) => throw new NotSupportedException();
        public Task RetireSourceAsync(string sourceId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<KnowledgeSource>> GetReadableSourcesAsync(RetrievalFilter filter, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<long> GetRevisionAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }

    // ------------------------------------------------------------------------------------------------------
    // Part 2: extraction, review, publish (isolated database)
    // ------------------------------------------------------------------------------------------------------
    private static async Task ExtractionAsync(TestWorld world)
    {
        await world.ResetAiTablesAsync();
        Verify.Section("Curriculum extraction: draft, review, publish and duplicate prevention");
        var (subject, sourceId) = await SeedBookAsync(world, "Physics");
        // The model labels the 8 printed lines. It wrongly calls "Lesson 2" other (X): the printed word "Lesson" wins and the reviewer is told.
        var good = new TocModel("{\"1\":\"X\",\"2\":\"U\",\"3\":\"X\",\"4\":\"L\",\"5\":\"X\",\"6\":\"U\",\"7\":\"L\",\"8\":\"X\",\"40\":\"U\"}");
        using var services = TestWorld.BuildServices(true, customize: s => Replace<IChatModelProvider>(s, good));

        var off = TestWorld.BuildServices(false, customize: s => Replace<IChatModelProvider>(s, good));
        Verify.That((await Extraction(off, e => e.ExtractAsync(world.PlatformAdmin, sourceId, null, false, default))).ErrorKey == "Error.Extraction.AiOff",
            "with AI switched off nothing is extracted");
        off.Dispose();

        var first = await Extraction(services, e => e.ExtractAsync(world.PlatformAdmin, sourceId, null, false, default));
        Verify.That(first.Ok && Guid.TryParse(first.Value, out _), "an admin can extract units and lessons from a book that is already stored (no new upload)");
        var draftId = Guid.Parse(first.Value!);
        var review = await Extraction(services, e => e.GetAsync(draftId, default));
        Verify.That(review is not null && review.Draft.Units.Count == 2 && review.Draft.Units[0].Lessons.Count == 2 && review.Run.Status == "Draft" && review.Run.Method == "Model",
            "the draft lists exactly the units and lessons the book prints, titles untouched");
        Verify.That(review!.Warnings.Contains("ModelDisagreed:1"), "the reviewer is told when the model disagreed with the printed words");
        Verify.That(await CountAsync(services, "Unit") == 0 && await CountAsync(services, "Lesson") == 0,
            "a draft does not touch the real curriculum tree");

        var again = await Extraction(services, e => e.ExtractAsync(world.PlatformAdmin, sourceId, null, false, default));
        Verify.That(again.Ok && again.Value == first.Value && await DraftCountAsync(services) == 1, "repeating the extraction keeps the open draft instead of piling up copies");
        var replaced = await Extraction(services, e => e.ExtractAsync(world.PlatformAdmin, sourceId, null, true, default));
        Verify.That(replaced.Ok && replaced.Value == first.Value && await DraftCountAsync(services) == 1, "only an explicit replace refreshes the draft, and there is still exactly one");

        // The admin edits: rename a lesson, add a unit with a lesson, remove nothing. The server re-checks everything.
        // The replace above wrote a new row version, so the page is read again (as the admin's browser would after the redirect).
        review = await Extraction(services, e => e.GetAsync(draftId, default));
        var edited = review!.Draft;
        edited.Units[0].Lessons[0].TitleEn = "Lesson 1: The International System of Units";
        edited.Units.Add(new ExtractedUnit { TitleAr = "Unit 3: Work", TitleEn = "Unit 3: Work", PageStart = 41, Lessons = [new ExtractedLesson { TitleAr = "Lesson 1: Work and Power", TitleEn = "Lesson 1: Work and Power" }] });
        var json = System.Text.Json.JsonSerializer.Serialize(edited, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        var stale = await Extraction(services, e => e.SaveDraftAsync(world.PlatformAdmin, draftId, json, "00", default));
        Verify.That(stale.ErrorKey == "Error.Extraction.Stale", "saving with an out-of-date version is refused");
        var saved = await Extraction(services, e => e.SaveDraftAsync(world.PlatformAdmin, draftId, json, Convert.ToHexString(review.Run.Version), default));
        Verify.That(saved.Ok, "the admin can edit titles and add units and lessons in the draft");

        // Something typed by hand already exists: it must be recognised and left alone.
        var manualUnit = await Node(world, subject, "Unit", "manual-measure", "القياس يدوي", "Measurement");
        var manualLesson = await Node(world, manualUnit, "Lesson", "manual-intl", "النظام الدولي", "The International System");
        await Run(services, async s => { var db = s.GetRequiredService<OrbitIdentityContext>(); var node = await db.Set<AiCurriculumNode>().SingleAsync(x => x.Id == manualUnit);
            node.NameEn = "Unit 1: Measurement"; node.SortOrder = 5; await db.SaveChangesAsync(); return true; });
        var beforeNames = await NodeNamesAsync(services);
        review = await Extraction(services, e => e.GetAsync(draftId, default));
        Verify.That(review!.Draft.Units[0].ExistingNodeId == manualUnit, "a unit that already exists in the curriculum is recognised by its title");

        var publishStale = await Extraction(services, e => e.PublishAsync(world.PlatformAdmin, draftId, "00", default));
        Verify.That(publishStale.ErrorKey == "Error.Extraction.Stale" && await CountAsync(services, "Unit") == 1, "publishing a stale draft changes nothing");
        var published = await Extraction(services, e => e.PublishAsync(world.PlatformAdmin, draftId, Convert.ToHexString(review.Run.Version), default));
        // The save above changed the row version, so read the current one.
        if (!published.Ok)
        {
            review = await Extraction(services, e => e.GetAsync(draftId, default));
            published = await Extraction(services, e => e.PublishAsync(world.PlatformAdmin, draftId, Convert.ToHexString(review!.Run.Version), default));
        }
        Verify.That(published.Ok && published.Value == "2,3", "publishing adds only what is missing: 2 new units and 3 new lessons (Unit 1 and its first lesson already existed)");
        var afterNames = await NodeNamesAsync(services);
        Verify.That(beforeNames.All(pair => afterNames.TryGetValue(pair.Key, out var name) && name == pair.Value),
            "existing curriculum nodes keep their names, so publishing never overwrites approved content");
        var units = await Run(services, async s => await s.GetRequiredService<OrbitIdentityContext>().Set<AiCurriculumNode>().AsNoTracking().Where(x => x.Kind == "Unit").OrderBy(x => x.SortOrder).ToListAsync());
        var motion = units.Single(x => x.NameEn == "Unit 2: Motion");
        Verify.That(units.Count == 3 && motion.ExtractionId is not null && motion.SourcePageStart == 30 && units.Single(x => x.Id == manualUnit).ExtractionId is null && units.Single(x => x.Id == manualUnit).SortOrder == 5,
            "new nodes remember where they came from and their printed pages; the hand-made unit keeps its order and has no extraction mark");
        Verify.That(units.Count(x => x.NameEn == "Unit 1: Measurement") == 1, "the repeated unit exists once");
        Verify.That((await Extraction(services, e => e.PublishAsync(world.PlatformAdmin, draftId, "00", default))).ErrorKey == "Error.Extraction.Closed", "a published draft cannot be published twice");

        // Extracting again after publishing finds everything already there and adds nothing.
        var second = await Extraction(services, e => e.ExtractAsync(world.PlatformAdmin, sourceId, null, false, default));
        var secondReview = await Extraction(services, e => e.GetAsync(Guid.Parse(second.Value!), default));
        Verify.That(second.Ok && secondReview!.Draft.Units.All(u => u.ExistingNodeId is not null) && secondReview.Draft.Units.SelectMany(u => u.Lessons).All(l => l.ExistingNodeId is not null),
            "extracting again after publishing recognises every unit and lesson as already published");
        var republish = await Extraction(services, e => e.PublishAsync(world.PlatformAdmin, Guid.Parse(second.Value!), Convert.ToHexString(secondReview!.Run.Version), default));
        Verify.That(republish.Ok && republish.Value == "0,0" && await CountAsync(services, "Unit") == 3, "publishing the repeated extraction creates no duplicate node");

        var discardDraft = await Extraction(services, e => e.ExtractAsync(world.PlatformAdmin, sourceId, null, false, default));
        Verify.That(discardDraft.Ok && (await Extraction(services, e => e.DiscardAsync(world.PlatformAdmin, Guid.Parse(discardDraft.Value!), default))).Ok &&
                    (await Extraction(services, e => e.GetAsync(Guid.Parse(discardDraft.Value!), default)))!.Run.Status == "Discarded", "a draft can be discarded without changing the curriculum");

        // The model is down: the fixed pattern reads the same printed text.
        await Run(services, async s => { await s.GetRequiredService<OrbitIdentityContext>().Database.ExecuteSqlRawAsync("UPDATE ai.CurriculumNodes SET ExtractionId = NULL; DELETE FROM ai.CurriculumExtractions; DELETE FROM ai.CurriculumNodes WHERE Kind IN ('Unit','Lesson')"); return true; });
        using var down = TestWorld.BuildServices(true, customize: s => Replace<IChatModelProvider>(s, new TocModel(null)));
        var viaPattern = await Extraction(down, e => e.ExtractAsync(world.PlatformAdmin, sourceId, null, false, default));
        var patternReview = await Extraction(down, e => e.GetAsync(Guid.Parse(viaPattern.Value!), default));
        Verify.That(viaPattern.Ok && patternReview!.Run.Method == "Parser" && patternReview.Draft.Units.Count == 2 && patternReview.Warnings.Contains("UsedParser"),
            "when the AI model is unavailable the fixed pattern reads the contents and the reviewer is told");

        // A school source, a book without any contents list, and a subject the admin deactivated are all refused.
        var noToc = await Run(services, s => s.GetRequiredService<AiSourceAdminService>().CreateAsync(world.Admin,
            new SourceInput("No contents", "Curriculum", subject, "en", null, null), new UploadedFile("plain.txt", Encoding.UTF8.GetByteCount(PlainText), new MemoryStream(Encoding.UTF8.GetBytes(PlainText))), default));
        await RunIngestionAsync(services);
        Verify.That((await Extraction(services, e => e.ExtractAsync(world.PlatformAdmin, noToc.Value!, null, false, default))).ErrorKey == "Error.Extraction.NoToc",
            "a book without a table of contents is refused with a clear message; nothing is invented");
        Verify.That((await Extraction(services, e => e.ExtractAsync(world.PlatformAdmin, "missing-book", null, false, default))).ErrorKey == "Error.NotFound", "an unknown book is not found");
    }

    // ------------------------------------------------------------------------------------------------------
    // Teacher: custom unit and lesson
    // ------------------------------------------------------------------------------------------------------
    private static async Task CustomLessonsAsync(TestWorld world)
    {
        await world.ResetAiTablesAsync();
        Verify.Section("Custom lessons: private to the teacher, grounded only in approved sources");
        var (subject, sourceId) = await SeedBookAsync(world, "Physics");
        var officialLesson = await Node(world, await Node(world, subject, "Unit", "u1", "وحدة", "Unit"), "Lesson", "l1", "درس", "Lesson");
        using var services = TestWorld.BuildServices(true, customize: s =>
        {
            Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy());
            Replace<IChatModelProvider>(s, new ScriptedChatProvider());
        });
        var nodesBefore = await Run(services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiCurriculumNode>().CountAsync());

        // TeacherStudioInput is a class, so each variation is built fresh from a small recipe.
        TeacherStudioInput Typed(Action<TeacherStudioInput>? change = null)
        {
            var input = new TeacherStudioInput { NodeId = subject, LessonSource = "Custom", UnitTitle = "  My   unit\n title ", Topic = "Newton's second law force mass acceleration",
                Language = "en", Workflow = "Create", Strategy = "recommend", Format = "pptx" };
            change?.Invoke(input);
            return input;
        }
        var made = await Studio(services, s => s.GenerateAsync(world.Teacher, Typed(), default));
        Verify.That(made.Status == "Ok" && made.Id.HasValue, "a teacher can create a lesson from a typed title when approved sources cover it");
        var page = made.Id is { } id ? await Studio(services, s => s.GetAsync(world.Teacher, id, default)) : null;
        Verify.That(page is { } && page.Draft.LessonSource == "Custom" && page.Draft.CurriculumNodeId == subject && page.Draft.UnitTitle == "My unit title" &&
                    page.Draft.Topic == "Newton's second law force mass acceleration" && page.Sources.Count > 0,
            "the typed unit and lesson live only in the teacher's private draft, with cleaned text and real source stamps");
        Verify.That(await Run(services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiCurriculumNode>().CountAsync()) == nodesBefore,
            "a custom lesson never creates or changes a curriculum node");
        Verify.That(page is not null && TeacherStudioExport.LessonLine(page.Draft).Contains("not an official curriculum lesson"),
            "exports say a custom lesson is not an official curriculum lesson");
        Verify.That(page is not null && await Studio(services, s => s.GetAsync(world.OtherTeacher, page.Draft.Id, default)) is null &&
                    await Studio(services, s => s.GetAsync(world.IndependentTeacherPrincipal, page.Draft.Id, default)) is null,
            "another teacher cannot open the custom draft");
        var copy = page is null ? null : await Studio(services, s => s.DuplicateAsync(world.Teacher, page.Draft.Id, default));
        var copied = copy?.Id is { } copyId ? await Studio(services, s => s.GetAsync(world.Teacher, copyId, default)) : null;
        Verify.That(copied?.Draft.LessonSource == "Custom" && copied.Draft.UnitTitle == "My unit title", "duplicating keeps the lesson's custom marking");
        var prepared = page is null ? null : await Studio(services, s => s.ContinueAsPreparationAsync(world.Teacher, page.Draft.Id, default));
        var preparedPage = prepared?.Id is { } preparedId ? await Studio(services, s => s.GetAsync(world.Teacher, preparedId, default)) : null;
        Verify.That(preparedPage?.Draft.LessonSource == "Custom" && preparedPage.Sections.Count == TeacherStudioParser.PrepareKeys.Length, "continuing into Prepare Lesson keeps it custom");

        var uncovered = await Studio(services, s => s.GenerateAsync(world.Teacher, Typed(i => i.Topic = "volcano eruption tectonic plates magma"), default));
        Verify.That(uncovered.Status == "CustomNoSources" && uncovered.Id is null, "a typed title that no approved source covers produces no lesson (no claim of curriculum alignment)");
        Verify.That((await Studio(services, s => s.GenerateAsync(world.Teacher, Typed(i => i.NodeId = officialLesson), default))).Status == "InvalidCurriculum",
            "a custom lesson must point at a subject, not a lesson node");
        Verify.That((await Studio(services, s => s.GenerateAsync(world.Teacher, Typed(i => i.NodeId = Guid.NewGuid()), default))).Status == "InvalidCurriculum",
            "an unknown subject node is refused");
        Verify.That((await Studio(services, s => s.GenerateAsync(world.Teacher, Typed(i => i.LessonSource = "Official"), default))).Status == "InvalidCurriculum",
            "an official lesson still has to be a curriculum lesson");
        Verify.That((await Studio(services, s => s.GenerateAsync(world.Teacher, Typed(i => i.Topic = "x"), default))).Status == "Invalid", "a lesson title shorter than 2 characters is refused");
        var official = await Studio(services, s => s.GenerateAsync(world.Teacher, new TeacherStudioInput { NodeId = officialLesson, Topic = "force mass acceleration newton",
            Language = "en", Workflow = "Create", Strategy = "recommend", Format = "pptx" }, default));
        var officialPage = official.Id is { } officialId ? await Studio(services, s => s.GetAsync(world.Teacher, officialId, default)) : null;
        Verify.That(official.Status == "Ok" && officialPage?.Draft.LessonSource == "Official" && officialPage.Draft.UnitTitle is null, "an official lesson still works and is marked official");

        await Run(services, s => s.GetRequiredService<AiSourceAdminService>().RevokeAuthorizationAsync(world.PlatformAdmin, sourceId, "check", default));
        Verify.That((await Studio(services, s => s.GenerateAsync(world.Teacher, Typed(), default))).Status is "CustomNoSources" or "NoSources" or "NoRelevantSources",
            "when the source authorization is withdrawn a custom lesson cannot be written");
        Verify.That(page is not null && (await Studio(services, s => s.GetAsync(world.Teacher, page.Draft.Id, default)))?.SourcesReadable == false,
            "a stored custom draft stops being readable when its sources are revoked");
    }

    // ------------------------------------------------------------------------------------------------------
    // Authorization: the admin actions sit behind the admin base controller
    // ------------------------------------------------------------------------------------------------------
    private static void AdminEndpointsAreProtected()
    {
        Verify.Section("Curriculum extraction: only an active admin reaches the extraction pages");
        var controller = typeof(AdminAiCurriculumController);
        var authorize = controller.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), inherit: true)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Any(a => a.Roles == "Admin");
        var antiforgery = controller.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.AutoValidateAntiforgeryTokenAttribute), inherit: true).Length > 0;
        Verify.That(authorize && antiforgery, "the curriculum controller (and its extraction actions) require the Admin role and an anti-forgery token");
        var names = new[] { "Extraction", "Extract", "SaveExtraction", "PublishExtraction", "DiscardExtraction" };
        Verify.That(names.All(name => controller.GetMethod(name) is not null), "all five extraction actions exist on that controller");
        Verify.That(controller.GetMethod("Extract")!.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.HttpPostAttribute), false).Length == 1 &&
                    controller.GetMethod("PublishExtraction")!.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.HttpPostAttribute), false).Length == 1,
            "extraction and publishing are POST-only");
    }

    // ------------------------------------------------------------------------------------------------------
    // helpers
    // ------------------------------------------------------------------------------------------------------
    private static async Task<(Guid Subject, string SourceId)> SeedBookAsync(TestWorld world, string subjectCode)
    {
        async Task<Guid> Add(Guid? parent, string kind, string code) => await Node(world, parent, kind, code, code, code);
        var country = await Add(null, "Country", "JO");
        var curriculum = await Add(country, "Curriculum", "national");
        var edition = await Add(curriculum, "Edition", "2026");
        var subject = await Add(await Add(edition, "Grade", "9"), "Subject", subjectCode);
        var upload = new UploadedFile("physics.txt", Encoding.UTF8.GetByteCount(BookText), new MemoryStream(Encoding.UTF8.GetBytes(BookText)));
        var created = await Run(world.Services, s => s.GetRequiredService<AiSourceAdminService>()
            .CreateAsync(world.Admin, new SourceInput("Approved physics", "Curriculum", subject, "en", null, null, Semester: "First"), upload, default));
        await RunIngestionAsync(world.Services);
        await Run(world.Services, s => s.GetRequiredService<AiSourceAdminService>().ApproveVersionAsync(world.Admin, created.Value!, 1, "permission on file", default));
        return (subject, created.Value!);
    }

    private static async Task RunIngestionAsync(IServiceProvider services)
    {
        var jobs = await Run(services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiIngestionJob>().AsNoTracking().Where(x => x.Status == "Queued").ToListAsync());
        foreach (var job in jobs) await Run(services, async s => { await s.GetRequiredService<AiIngestionRunner>().RunAsync(job.Id, default); return true; });
    }

    private static Task<Guid> Node(TestWorld world, Guid? parent, string kind, string code, string ar, string en) => NodeIn(world.Services, world.PlatformAdmin, parent, kind, code, ar, en);
    private static async Task<Guid> NodeIn(IServiceProvider services, Guid admin, Guid? parent, string kind, string code, string ar, string en) =>
        Guid.Parse((await Run(services, s => s.GetRequiredService<AiCurriculumService>().AddAsync(admin, new CurriculumNodeInput(parent, kind, code, ar, en, 0), default))).Value!);

    private static Task<int> CountAsync(IServiceProvider services, string kind) =>
        Run(services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiCurriculumNode>().CountAsync(x => x.Kind == kind));
    private static Task<int> DraftCountAsync(IServiceProvider services) =>
        Run(services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiCurriculumExtraction>().CountAsync(x => x.Status == "Draft"));
    private static Task<Dictionary<Guid, string>> NodeNamesAsync(IServiceProvider services) =>
        Run(services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiCurriculumNode>().AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.NameAr + "|" + x.NameEn + "|" + x.SortOrder));

    private static Task<TResult> Extraction<TResult>(IServiceProvider root, Func<AiCurriculumExtractionService, Task<TResult>> work) =>
        Run(root, s => work(s.GetRequiredService<AiCurriculumExtractionService>()));
    private static Task<TResult> Studio<TResult>(IServiceProvider root, Func<TeacherStudioService, Task<TResult>> work) =>
        Run(root, s => work(s.GetRequiredService<TeacherStudioService>()));
    private static async Task<TResult> Run<TResult>(IServiceProvider root, Func<IServiceProvider, Task<TResult>> work)
    {
        await using var scope = root.CreateAsyncScope();
        return await work(scope.ServiceProvider);
    }
    private static void Replace<T>(IServiceCollection services, T instance) where T : class
    {
        foreach (var prior in services.Where(x => x.ServiceType == typeof(T)).ToList()) services.Remove(prior);
        services.AddSingleton(instance);
    }

    /// <summary>A stand-in model that answers the contents request with fixed JSON (or is "down" when the JSON is null).</summary>
    private sealed class TocModel(string? json) : IChatModelProvider
    {
        public string Name => "toc-check";
        public bool IsLocal => true;
        public Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
            json is null ? throw new AiProviderException(AiErrorKind.Unavailable, Name, "model down")
                         : Task.FromResult(new ChatResponse(json, "toc-model", Name, TimeSpan.FromMilliseconds(5), null, null, false));
        public async IAsyncEnumerable<string> StreamAsync(ChatRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        { yield return (await ChatAsync(request, cancellationToken)).Text; }
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default) => Task.FromResult(new ProviderHealth(true, "x", ["x"], null));
    }
}
