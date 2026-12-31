using System.Globalization;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Scheduling;

int passed = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
    Console.WriteLine("PASS " + description);
    passed++;
}
CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
Guid New() => Guid.NewGuid();
var options = new DbContextOptionsBuilder<OrbitIdentityContext>()
    .UseInMemoryDatabase("ORBIT_Workloads_Isolated_" + New()).Options;
Guid school = New(), year = New(), other = New(), grade = New(), next = New(), subject = New(), art = New(), a = New(), b = New();
Guid teacher = New(), free = New(), person = New(), second = New(), specialty = New(), foreign = New(), published = New(), assignment = New();
await using (var seed = new OrbitIdentityContext(options))
{
    seed.AddRange(
        new Grade { Id = grade, SchoolId = school, Name = "Grade 7", NormalizedName = "Grade 7", NumericLevel = 7 },
        new Grade { Id = next, SchoolId = school, Name = "Grade 8", NormalizedName = "Grade 8", NumericLevel = 8 },
        new Grade { Id = foreign, SchoolId = other, Name = "Other", NormalizedName = "Other" },
        new Section { Id = a, SchoolId = school, AcademicYearId = year, GradeId = grade, Name = "A", NormalizedName = "A" },
        new Section { Id = b, SchoolId = school, AcademicYearId = year, GradeId = grade, Name = "B", NormalizedName = "B" },
        new SubjectCatalogEntry { Id = specialty, NameEn = "Mathematics", NameAr = "الرياضيات" },
        new SchoolSubject { Id = subject, SchoolId = school, Name = "Mathematics", NormalizedName = "Mathematics", CatalogSubjectId = specialty },
        new SchoolSubject { Id = art, SchoolId = school, Name = "Art", NormalizedName = "Art" },
        new TeacherRecord { Id = person, FullName = "Sam", PrimarySubjectId = specialty },
        new TeacherRecord { Id = second, FullName = "Salma" },
        new SchoolTeacher { Id = teacher, SchoolId = school, TeacherId = person },
        new SchoolTeacher { Id = free, SchoolId = school, TeacherId = second },
        new SchoolTeacher { Id = foreign, SchoolId = other, TeacherId = person },
        new TeachingAssignment { Id = assignment, SchoolId = school, AcademicYearId = year, SectionId = a, SubjectId = subject, SchoolTeacherId = teacher },
        new TeachingAssignment { Id = New(), SchoolId = school, AcademicYearId = year, SectionId = b, SubjectId = subject, SchoolTeacherId = teacher },
        new SchedulingWeek { SchoolId = school, AcademicYearId = year, PeriodsPerDay = "22222", BlockedPeriods = 1 },
        new SchedulingRequirement { Id = New(), SchoolId = school, AcademicYearId = year, GradeId = grade, SubjectId = subject, Periods = 2, MaxPerDay = 1 },
        new SchedulingRequirement { Id = New(), SchoolId = school, AcademicYearId = year, GradeId = grade, SectionId = b, SubjectId = subject, Periods = 5 },
        new SchedulingTeacher { SchoolId = school, AcademicYearId = year, SchoolTeacherId = teacher, MaxPerWeek = 7, UnavailablePeriods = 2 },
        new TimetableRevision { Id = published, SchoolId = school, AcademicYearId = year, SectionId = a, Published = true, Current = true },
        new TimetableCell { Id = New(), SchoolId = school, AcademicYearId = year, SectionId = a, RevisionId = published, SubjectId = subject, AssignmentId = assignment, SchoolTeacherId = teacher, DayNumber = 0, PeriodNumber = 2 });
    await seed.SaveChangesAsync();
}
async Task<(SchoolFacts Facts, List<SchedulingRequirement> Needs, WorkloadCatalog Catalog)> Read()
{
    await using var db = new OrbitIdentityContext(options);
    var store = new SchedulingStore(db);
    var facts = await store.ReadAsync(school, year, default);
    var needs = await store.ReadNeedsAsync(school, year, default);
    return (facts, needs, await WorkloadCatalog.ReadAsync(db, school, year, facts, needs, default));
}
async Task<int> Save(WorkloadChanges changes)
{
    await using var db = new OrbitIdentityContext(options);
    return (await WeeklyWorkloads.SaveAsync(db, school, year, changes, default)).Status;
}
var (facts, needs, catalog) = await Read();
Check(catalog.Grades.Count == 2 && catalog.Grades.ContainsKey(next) && facts.Teachers.Count == 2 &&
    catalog.Specializations[teacher] == "Mathematics", "school roster includes unassigned teacher and grade without sections");
string v = catalog.Version;
Check(await Save(new(v, [new(foreign, subject, 3)], [])) == 400, "cross-school grade rejected");
Check(await Save(new(v, [new(grade, art, 1)], [new(foreign, 8)])) == 400, "foreign teacher rejects entire batch");
Check(await Save(new(v, [new(grade, New(), 3)], [])) == 400, "unknown subject rejected");
Check(await Save(new(v, [new(grade, art, -1)], [])) == 400 && await Save(new(v, [], [new(teacher, 36)])) == 400, "out-of-range hours rejected");
Check(await Save(new(v, [new(grade, art, 2), new(grade, art, 3)], [])) == 400, "duplicate cells rejected");
Check(await Save(new(v, [new(grade, art, 8)], [])) == 422, "blocked slots reduce grade capacity");
Check(await Save(new(v, [new(grade, art, 5)], [])) == 422, "section override counts toward capacity");
var batch = new WorkloadChanges(v, [new(grade, subject, 4), new(grade, art, 2), new(next, art, 0)], [new(teacher, 8), new(free, 7)]);
Check(await Save(batch) == 409, "overrides require explicit replacement");
Check((await Read()).Catalog.Version == v, "invalid batches have no partial writes");
Check(await Save(batch with { ReplaceExceptions = true }) == 200, "bulk save");
Check(await Save(batch) == 409, "stale edits rejected");
(facts, needs, catalog) = await Read();
Check(facts.Needs[(a, subject)].Periods == 4 && facts.Needs[(b, subject)].Periods == 4 && facts.Needs[(b, art)].Periods == 2, "both sections inherit changed requirements after reload");
Check(facts.Teachers[teacher].MaxPerWeek == 8 && facts.Teachers[free].MaxPerWeek == 7 && facts.Teachers[teacher].Unavailable == 2 &&
    facts.Needs[(a, subject)].MaxPerDay == 1, "individual exceptions and hidden settings persist");
Check(facts.Assignments.Count == 2 && facts.Assignments[assignment].TeacherId == teacher &&
    facts.Saved.Single() is { Published: true, Slot: 1 }, "assignments and published lesson unchanged");
Check(facts.Assignments.Values.Sum(x => facts.Needs[(x.SectionId, x.SubjectId)].Periods) == 8, "workload sums the assigned sections");
foreach (var language in new[] { "en", "ar" })
{
    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
    (facts, needs, catalog) = await Read();
    foreach (var teachers in new[] { false, true })
    {
        var file = new WorkloadWorkbook(teachers, catalog, facts, needs);
        var bytes = file.Template();
        using (var document = SpreadsheetDocument.Open(new MemoryStream(bytes), false))
        {
            var errors = new OpenXmlValidator().Validate(document).Take(1).ToList();
            Check(errors.Count == 0, $"valid {language} workbook " + errors.FirstOrDefault()?.Description);
        }
        var parsed = file.Read(new MemoryStream(bytes));
        Check(teachers ? parsed.Teachers.Count == 2 && parsed.Teachers.Contains(new(teacher, 8)) :
            parsed.Grades.Count == 3 && parsed.Grades.Contains(new(next, art, 0)), $"round-trip {language} " + (teachers ? "teacher limits" : "grade matrix, blank and zero"));
        // Simulate a saved Excel edit with an omitted blank cell and a shared-string value.
        using (var modified = new MemoryStream())
        {
            modified.Write(bytes);
            modified.Position = 0;
            using (var doc = SpreadsheetDocument.Open(modified, true))
            {
                var book = doc.WorkbookPart!;
                var strings = book.AddNewPart<SharedStringTablePart>();
                strings.SharedStringTable = new SharedStringTable(new SharedStringItem(new Text(language == "ar" ? "٦" : "6")));
                var cells = book.WorksheetParts.Single().Worksheet!.Descendants<Row>().Skip(1).First().Elements<Cell>().ToList();
                for (var i = 0; i < cells.Count; i++) cells[i].CellReference = ((char)('A' + i)) + "2";
                if (!teachers) cells[1].Remove();
                var changed = cells[teachers ? 1 : 2];
                changed.DataType = CellValues.SharedString;
                changed.CellValue = new CellValue(0);
            }
            modified.Position = 0;
            var preview = file.Read(modified);
            Check(teachers ? preview.Teachers.Any(t => t.MaxPerWeek == 6) :
                preview.Grades.Any(g => g.GradeId == next && g.Periods == 6) && !preview.Grades.Any(g => g.GradeId == grade && g.SubjectId == art),
                $"edited {language} workbook uses correct columns");
        }
        void Reject(Action<Row> edit, string label)
        {
            using var stream = new MemoryStream();
            stream.Write(bytes);
            stream.Position = 0;
            using (var doc = SpreadsheetDocument.Open(stream, true))
                edit(doc.WorkbookPart!.WorksheetParts.Single().Worksheet!.Descendants<Row>().Skip(1).First());
            stream.Position = 0;
            bool failed = false;
            try { file.Read(stream); } catch (Exception ex) when (ex is WorkloadRowException or InvalidDataException) { failed = true; }
            Check(failed, label);
        }
        if (language == "en")
        {
            Reject(row => row.Elements<Cell>().ElementAt(1).CellValue = new CellValue(2.5), "fraction rejected");
            Reject(row => row.Elements<Cell>().ElementAt(1).CellValue = new CellValue(36), "Excel value over 35 rejected");
            Reject(row => row.Parent!.AppendChild(row.CloneNode(true)), "duplicate workbook row rejected");
            Reject(row => row.Elements<Cell>().ElementAt(1).CellFormula = new CellFormula("1+2"), "formula rejected");
            Reject(row => row.Elements<Cell>().Last().InlineString = new InlineString(new Text(foreign.ToString())), "foreign row rejected");
        }
    }
}
Check(await Save(new(catalog.Version, [new(grade, art, null)], [new(free, null)])) == 200, "explicitly clear a workload");
var after = await Read();
Check(!after.Facts.Needs.ContainsKey((a, art)) && after.Facts.Teachers[free].MaxPerWeek == null && after.Facts.Saved.Count == 1, "cleared values persist without changing timetable");
Console.WriteLine($"{passed} checks passed.");

