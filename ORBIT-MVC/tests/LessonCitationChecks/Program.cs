using Orbit.Web.Ai.TeacherStudio;

// Checks of the stable citation helpers (LessonCitations) and the stored-source model. Pure functions: no database, no AI, no network.
// Recovered from Educational AI Phase 1 (its citation checks lived inside the lesson-template checks); they run before the helpers are
// wired into export and the Prepare contract (integration step 2).
var passed = 0;
void Check(bool ok, string what)
{
    if (!ok) throw new Exception("Citation check failed: " + what);
    passed++;
    Console.WriteLine("PASS  " + what);
}

Orbit.Ai.Rag.Citation Cite(string marker, string source, int from, bool cited = true) =>
    new(marker, source, "Book " + source, 1, from, from + 1, null, "excerpt", cited);

// Evidence list: never stored inside a field, capped when stored.
Check(LessonCitations.WithoutEvidence("- a\nEvidence:\n- [S1] b") == "- a\n", "the evidence list is cut off the document text");
var manyFacts = Enumerable.Range(1, 40).Select(i => new Orbit.Ai.Rag.LessonEvidence(1, $"fact {i} " + new string('x', 300), "passage")).ToList();
var withFacts = LessonCitations.AttachEvidence([new TeacherStudioSource("book", 1, "Book", 1, 2, "S1")], new Dictionary<int, int> { [1] = 1 }, manyFacts);
Check(withFacts[0].Evidence!.Count == LessonCitations.MaxEvidence && withFacts[0].Evidence!.All(e => e.Fact.Length <= LessonCitations.MaxEvidenceText + 1) &&
      withFacts[0].Evidence![^1].Fact.StartsWith("fact 40"),
    "stored evidence is capped (newest kept, each fact shortened) so a draft never outgrows its column");

// Stable markers: renumbered to the draft's own list, reused when a section is regenerated.
var firstAnswer = "Mass is in kilograms [S3]. Force is in newtons [S1].";
var (firstSources, firstMap) = LessonCitations.Merge([], [Cite("S1", "book", 10), Cite("S2", "book", 20, cited: false), Cite("S3", "book", 30)], firstAnswer);
var renumbered = LessonCitations.Renumber(firstAnswer, firstMap);
Check(renumbered == "Mass is in kilograms [S1]. Force is in newtons [S2]." && firstSources.Count == 2 &&
      firstSources[0].PageStart == 30 && firstSources[0].Marker == "S1" && firstSources[1].Marker == "S2",
    "a new lesson's markers are renumbered to the draft's own list (S1, S2 in first-cited order), skipping uncited passages");
var regenerated = "Force is in newtons [S1]. Speed is distance over time [S2]. Invented [S9].";
var (laterSources, laterMap) = LessonCitations.Merge(firstSources, [Cite("S1", "book", 10), Cite("S2", "book", 40)], regenerated);
Check(LessonCitations.Renumber(regenerated, laterMap) == "Force is in newtons [S2]. Speed is distance over time [S3]. Invented ." &&
      laterSources.Count == 3 && laterSources[2].PageStart == 40 && laterSources.Take(2).SequenceEqual(firstSources),
    "a regenerated section reuses the number of a passage already listed, appends a new one, and drops an unverified marker");

// Drafts saved before markers existed are read by position.
var legacy = LessonCitations.WithMarkers([new TeacherStudioSource("a", 1, "A", 1, 2), new TeacherStudioSource("b", 1, "B", 3, 4)]);
Check(legacy.Select(s => s.Marker).SequenceEqual(["S1", "S2"]), "a draft saved before markers existed is read by position (S1, S2)");

// Clean export text.
Check(LessonCitations.ForExport("* Force is in newtons [S1][S2].\n**Bold** idea (S1, S3)\n- Mass [S١] is in kg") == "- Force is in newtons.\nBold idea\n- Mass is in kg",
    "exported text has no citation markers and uses the template's '- ' list style");

Console.WriteLine($"{passed} lesson citation checks passed.");
