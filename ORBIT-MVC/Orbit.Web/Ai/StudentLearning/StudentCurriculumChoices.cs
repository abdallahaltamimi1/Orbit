using Orbit.Web.Ai.Admin;

namespace Orbit.Web.Ai.StudentLearning;

/// <summary>
/// One curriculum node a student may start a lesson from, with the edition, grade and subject it belongs to.
/// HasApprovedSources says whether at least one approved source exists for that edition, grade and subject.
/// </summary>
public sealed record StudentCurriculumChoice(Guid NodeId, Guid EditionId, string GradeCode, string SubjectCode,
    string PathAr, string PathEn, string GradeNameAr, string GradeNameEn, string SubjectNameAr, string SubjectNameEn,
    bool HasApprovedSources = false, string NameAr = "", string NameEn = "", string CurriculumNameAr = "", string CurriculumNameEn = "", bool IsSubject = false)
{
    /// <summary>The name of this node alone: the subject, the unit or the lesson.</summary>
    public string Name(bool arabic) => arabic ? NameAr : NameEn;
    /// <summary>The curriculum and its edition.</summary>
    public string Curriculum(bool arabic) => arabic ? CurriculumNameAr : CurriculumNameEn;
    public string Path(bool arabic) => arabic ? PathAr : PathEn;
    public string Grade(bool arabic) => arabic ? GradeNameAr : GradeNameEn;
    public string Subject(bool arabic) => arabic ? SubjectNameAr : SubjectNameEn;
}

/// <summary>
/// Works out which curriculum nodes a student can choose. A node is a valid choice when every node above it is active, it sits
/// under an edition, and its grade matches the given grade. Pages pass no grade, so a student may choose from every grade, with or without a school.
/// </summary>
public static class StudentCurriculumChoices
{
    public static List<StudentCurriculumChoice> Build(IReadOnlyList<CurriculumRow> tree, string? verifiedGrade)
    {
        var nodes = tree.ToDictionary(row => row.Node.Id, row => row.Node);
        var choices = new List<StudentCurriculumChoice>();
        foreach (var row in tree.Where(row => row.Node.Kind is "Subject" or "Unit" or "Lesson"))
        {
            Orbit.Web.Data.AiCurriculumNode? curriculum = null, edition = null, grade = null, subject = null;
            var valid = true;
            var node = row.Node;
            while (true)
            {
                if (!node.IsActive) { valid = false; break; }
                if (node.Kind == "Curriculum") curriculum = node;
                if (node.Kind == "Edition") edition = node;
                if (node.Kind == "Grade") grade = node;
                if (node.Kind == "Subject") subject = node;
                if (node.ParentId is null) break;
                if (!nodes.TryGetValue(node.ParentId.Value, out var parent)) { valid = false; break; }
                node = parent;
            }
            var gradeMatches = grade is not null && (verifiedGrade is null || grade.Code == verifiedGrade);
            if (!valid || edition is null || subject is null || !gradeMatches) continue;
            choices.Add(new StudentCurriculumChoice(row.Node.Id, edition.Id, grade!.Code, subject.Code,
                row.PathAr, row.PathEn, grade.NameAr, grade.NameEn, subject.NameAr, subject.NameEn,
                NameAr: row.Node.NameAr, NameEn: row.Node.NameEn, IsSubject: row.Node.Kind == "Subject",
                CurriculumNameAr: string.Join(" · ", new[] { curriculum?.NameAr, edition.NameAr }.Where(name => !string.IsNullOrWhiteSpace(name))),
                CurriculumNameEn: string.Join(" · ", new[] { curriculum?.NameEn, edition.NameEn }.Where(name => !string.IsNullOrWhiteSpace(name)))));
        }
        return choices;
    }

    /// <summary>
    /// The choice to select automatically: the only one that has approved sources. When several are ready the student
    /// picks one; when none is ready there is nothing to preselect (the page explains why).
    /// </summary>
    public static StudentCurriculumChoice? OnlyReadyChoice(IReadOnlyList<StudentCurriculumChoice> choices)
    {
        var ready = choices.Where(choice => choice.HasApprovedSources).Take(2).ToList();
        return ready.Count == 1 ? ready[0] : null;
    }

    /// <summary>
    /// The place in the curriculum for a lesson title, so a student chooses only grade and subject: the unit or lesson with the most similar name, otherwise the
    /// subject itself. Null when this grade and subject cannot start a lesson. The sources are then searched by the title as before.
    /// </summary>
    public static StudentCurriculumChoice? Resolve(IReadOnlyList<StudentCurriculumChoice> choices, string? grade, string? subject, string? title)
    {
        var fitting = choices.Where(choice => choice.HasApprovedSources && choice.GradeCode == grade && choice.SubjectCode == subject).ToList();
        double Likeness(StudentCurriculumChoice choice) => string.IsNullOrWhiteSpace(title) ? 0 : Math.Max(Tutor.TutorText.Likeness(title, choice.NameAr), Tutor.TutorText.Likeness(title, choice.NameEn));
        return fitting.Where(choice => Likeness(choice) >= 0.5).MaxBy(Likeness) ?? fitting.FirstOrDefault(choice => choice.IsSubject) ?? fitting.FirstOrDefault();
    }

    /// <summary>The first selection of a page: the only ready choice of the student's own grade, otherwise the only ready choice of all.</summary>
    public static StudentCurriculumChoice? Default(IReadOnlyList<StudentCurriculumChoice> choices, string? ownGrade) =>
        OnlyReadyChoice(choices.Where(choice => choice.GradeCode == ownGrade).ToList()) ?? OnlyReadyChoice(choices);
}
