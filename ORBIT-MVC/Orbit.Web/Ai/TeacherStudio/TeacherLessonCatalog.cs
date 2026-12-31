using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.TeacherStudio;

// The shapes below are sent to the page as JSON (camelCase). Every text exists in Arabic and English; the page shows the one that matches the language.
public sealed record CatalogSubject(string Code, string Ar, string En);
/// <summary>One grade of one subject in one curriculum edition. <c>Id</c> is the curriculum "Subject" node, so it also fixes the edition.</summary>
public sealed record CatalogGrade(Guid Id, string Subject, string Ar, string En);
/// <summary><c>Semester</c> is First, Second or FullYear when the textbook the unit came from says so; null when it is not known.</summary>
public sealed record CatalogUnit(Guid Id, Guid Parent, string Ar, string En, string? Semester = null);
/// <summary><c>Page</c> is the printed page where the lesson starts in the textbook, when the extraction knew it.</summary>
public sealed record CatalogLesson(Guid Id, Guid Parent, string Ar, string En, int? Page = null);
/// <summary>
/// A teaching assignment of the teacher. <c>GradeId</c> is the matching curriculum grade/subject node, or null when no curriculum entry
/// matches. <c>SubjectCode</c> is set when the subject alone matches (the school teaches the subject but the curriculum has no book for that grade yet).
/// </summary>
public sealed record CatalogAssignment(Guid Id, string Label, Guid? GradeId, string? SubjectCode = null);
public sealed record LessonCatalog(IReadOnlyList<CatalogSubject> Subjects, IReadOnlyList<CatalogGrade> Grades,
    IReadOnlyList<CatalogUnit> Units, IReadOnlyList<CatalogLesson> Lessons, IReadOnlyList<CatalogAssignment> Assignments)
{
    public bool HasLessons => Lessons.Count > 0;
    /// <summary>True when at least one grade has approved sources. A teacher can then always create a lesson, even where no official lesson list exists yet.</summary>
    public bool HasGrades => Grades.Count > 0;
}

/// <summary>
/// What the two lesson forms may offer a teacher: the real curriculum tree (active nodes under an edition, as the student pages use it),
/// limited to the subjects that have approved sources this teacher may read, plus the teacher's own teaching assignments. Nothing is
/// invented here; the server checks the chosen lesson again when generating, so this list only keeps the teacher from picking what would be refused.
/// </summary>
public sealed class TeacherLessonCatalog(OrbitIdentityContext db, AiCurriculumService curriculum, IKnowledgeStore sources, SchoolChannelAccess assignments,
    Materials.SchoolMaterialSources materials)
{
    /// <summary>
    /// The official preparation page works for a class, so a teacher who has classes sees the curriculum of those classes. A teacher without any
    /// class, in a school or not, sees every curriculum with approved sources. Creating a lesson never uses this limit (see BuildAsync).
    /// </summary>
    public async Task<LessonCatalog> BuildPreparationAsync(AiPrincipal who, CancellationToken ct)
    {
        var catalog = await BuildAsync(who, ct);
        if (string.IsNullOrWhiteSpace(who.SchoolId) || catalog.Assignments.Count == 0) return catalog;
        var gradeIds = catalog.Assignments.Where(row => row.GradeId is not null)
            .Select(row => row.GradeId!.Value).ToHashSet();
        var grades = catalog.Grades.Where(row => gradeIds.Contains(row.Id)).ToList();
        var subjectCodes = grades.Select(row => row.Subject).ToHashSet();
        var units = catalog.Units.Where(row => gradeIds.Contains(row.Parent)).ToList();
        var unitIds = units.Select(row => row.Id).ToHashSet();
        return new LessonCatalog(catalog.Subjects.Where(row => subjectCodes.Contains(row.Code)).ToList(), grades,
            units, catalog.Lessons.Where(row => unitIds.Contains(row.Parent)).ToList(), catalog.Assignments);
    }

    public async Task<LessonCatalog> BuildAsync(AiPrincipal who, CancellationToken ct)
    {
        var tree = await curriculum.ListAsync(ct);
        var nodes = tree.ToDictionary(row => row.Node.Id, row => row.Node);
        // Same chain rules as the student pages: every node above is active and the lesson sits under an edition and a grade.
        var choices = StudentCurriculumChoices.Build(tree, null);

        // A subject and grade with the school's own material can be taught too, also where ORBIT has no approved textbook.
        var own = await materials.ReadableAsync(who, ct);
        var readyCache = new Dictionary<(Guid, string, string), bool>();
        async Task<bool> HasSourcesAsync(StudentCurriculumChoice choice)
        {
            var key = (choice.EditionId, choice.GradeCode, choice.SubjectCode);
            if (!readyCache.TryGetValue(key, out var ready))
            {
                ready = own.Any(source => Materials.SchoolMaterialSources.IsFor(source, choice.SubjectCode, choice.GradeCode)) || (await sources.GetReadableSourcesAsync(new RetrievalFilter(who, choice.SubjectCode, choice.GradeCode, null, choice.EditionId.ToString()), ct)).Count > 0;
                readyCache[key] = ready;
            }
            return ready;
        }

        var subjectNodes = new Dictionary<Guid, StudentCurriculumChoice>();
        foreach (var choice in choices.Where(choice => nodes[choice.NodeId].Kind == "Subject"))
            if (await HasSourcesAsync(choice)) subjectNodes[choice.NodeId] = choice;

        // A grade is told apart by its edition only when the same subject and grade exist in more than one edition.
        var editionCount = subjectNodes.Values.GroupBy(choice => (choice.SubjectCode, choice.GradeCode)).ToDictionary(group => group.Key, group => group.Count());
        var grades = subjectNodes.Values.Select(choice =>
        {
            var edition = nodes[choice.EditionId];
            var many = editionCount[(choice.SubjectCode, choice.GradeCode)] > 1;
            return new CatalogGrade(choice.NodeId, choice.SubjectCode,
                many ? $"{choice.GradeNameAr} · {edition.NameAr}" : choice.GradeNameAr,
                many ? $"{choice.GradeNameEn} · {edition.NameEn}" : choice.GradeNameEn);
        }).OrderBy(grade => grade.En, StringComparer.Ordinal).ToList();
        var subjects = subjectNodes.Values.GroupBy(choice => choice.SubjectCode)
            .Select(group => new CatalogSubject(group.Key, group.First().SubjectNameAr, group.First().SubjectNameEn))
            .OrderBy(subject => subject.En, StringComparer.Ordinal).ToList();

        // The semester of a unit comes from the textbook it was extracted from (nodes typed in by hand have none).
        var semesterOfExtraction = await (from extraction in db.Set<AiCurriculumExtraction>()
                                          join source in db.Set<AiKnowledgeSource>() on extraction.SourceId equals source.Id
                                          select new { extraction.Id, source.Semester }).AsNoTracking().ToDictionaryAsync(row => row.Id, row => row.Semester, ct);
        string? SemesterOf(AiCurriculumNode node) => node.ExtractionId is { } id ? semesterOfExtraction.GetValueOrDefault(id) : null;

        var choiceIds = choices.Select(choice => choice.NodeId).ToHashSet();
        var units = tree.Select(row => row.Node).Where(node => node.Kind == "Unit" && node.IsActive && node.ParentId is { } parent && subjectNodes.ContainsKey(parent))
            .Where(node => choiceIds.Contains(node.Id))
            .Select(node => new CatalogUnit(node.Id, node.ParentId!.Value, node.NameAr, node.NameEn, SemesterOf(node))).ToList();
        var unitIds = units.Select(unit => unit.Id).ToHashSet();
        var lessons = tree.Select(row => row.Node).Where(node => node.Kind == "Lesson" && node.IsActive && node.ParentId is { } parent && unitIds.Contains(parent))
            .Where(node => choiceIds.Contains(node.Id))
            .Select(node => new CatalogLesson(node.Id, node.ParentId!.Value, node.NameAr, node.NameEn, node.SourcePageStart)).ToList();

        return new LessonCatalog(subjects, grades, units, lessons, await AssignmentsAsync(who, subjectNodes.Values, ct));
    }

    /// <summary>The name of an active curriculum lesson in the given language, or null when the id is not an active lesson. It becomes the lesson topic.</summary>
    public async Task<string?> LessonTitleAsync(Guid nodeId, string language, CancellationToken ct)
    {
        var node = await db.Set<AiCurriculumNode>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == nodeId, ct);
        if (node is null || node.Kind != "Lesson" || !node.IsActive) return null;
        var name = (language == "ar" ? node.NameAr : node.NameEn).Trim();
        return name.Length is >= 2 and <= 200 ? name : null;
    }

    /// <summary>
    /// The teacher's active teaching assignments, each matched (when possible) to a curriculum grade. The match uses facts, not spelling:
    /// the school subject's catalog subject and the grade's numeric level. Names are used only when a school subject was typed by hand
    /// (no catalog subject) or a grade has no numeric level.
    /// </summary>
    private async Task<IReadOnlyList<CatalogAssignment>> AssignmentsAsync(AiPrincipal who, IEnumerable<StudentCurriculumChoice> gradeChoices, CancellationToken ct)
    {
        if (!Guid.TryParse(who.UserId, out var userId)) return [];
        var rows = await assignments.Assignments(userId, ct);
        if (rows.Count == 0) return [];
        var ids = rows.Select(row => row.Id).ToList();
        // Extra facts the shared assignment list does not carry: the numeric grade level and the school subject's catalog link and names.
        var extra = await (from assignment in db.Set<TeachingAssignment>()
                           where ids.Contains(assignment.Id)
                           join section in db.Set<Section>() on assignment.SectionId equals section.Id
                           join grade in db.Set<Grade>() on section.GradeId equals grade.Id
                           join subject in db.Set<SchoolSubject>() on assignment.SubjectId equals subject.Id
                           join catalogEntry in db.Set<SubjectCatalogEntry>() on subject.CatalogSubjectId equals catalogEntry.Id into catalog
                           from entry in catalog.DefaultIfEmpty()
                           select new { assignment.Id, grade.NumericLevel, GradeName = grade.Name, subject.Name, subject.NameAr, subject.NameEn, CatalogCode = entry.Code })
            .ToDictionaryAsync(row => row.Id, ct);
        var choices = gradeChoices.ToList();
        var result = new List<CatalogAssignment>();
        foreach (var row in rows)
        {
            Guid? gradeMatch = null;
            string? subjectMatch = null;
            if (extra.TryGetValue(row.Id, out var facts))
            {
                var subjectChoices = choices.Where(choice => SubjectMatches(choice, facts.CatalogCode, facts.Name, facts.NameAr, facts.NameEn)).ToList();
                subjectMatch = subjectChoices.FirstOrDefault()?.SubjectCode;
                gradeMatch = subjectChoices.FirstOrDefault(choice => GradeMatches(choice, facts.NumericLevel, facts.GradeName))?.NodeId;
            }
            result.Add(new CatalogAssignment(row.Id, $"{row.Subject} · {row.Grade} {row.Section} — {row.School}", gradeMatch, subjectMatch));
        }
        return result;
    }

    /// <summary>Whether this class is one of the teacher's own active assignments and studies the grade and subject of this curriculum node.</summary>
    public async Task<bool> AssignmentFitsAsync(AiPrincipal who, Guid assignmentId, Guid nodeId, CancellationToken ct)
    {
        var choice = StudentCurriculumChoices.Build(await curriculum.ListAsync(ct), null).FirstOrDefault(x => x.NodeId == nodeId);
        return choice is not null && (await AssignmentsAsync(who, [choice], ct)).Any(row => row.Id == assignmentId && row.GradeId == nodeId);
    }

    private static bool Same(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Same subject? A school subject linked to the subject catalog is compared by its catalog code (so "physics" and the curriculum's
    /// misspelt "physcis" still match); a hand-typed school subject has no link, so its names are compared instead.
    /// </summary>
    private static bool SubjectMatches(StudentCurriculumChoice choice, string? catalogCode, params string?[] schoolNames) =>
        catalogCode is not null
            ? CurriculumSubjectCodes.Same(choice.SubjectCode, catalogCode)
            : schoolNames.Any(name => Same(name, choice.SubjectNameAr) || Same(name, choice.SubjectNameEn) || CurriculumSubjectCodes.Same(name, choice.SubjectCode));

    /// <summary>Same grade? The numeric level (9) is compared with the curriculum grade code ("9"); the grade's name is only a fallback.</summary>
    private static bool GradeMatches(StudentCurriculumChoice choice, byte? numericLevel, string schoolGradeName) =>
        numericLevel is { } level
            ? level.ToString() == choice.GradeCode
            : Same(schoolGradeName, choice.GradeNameAr) || Same(schoolGradeName, choice.GradeNameEn);
}
