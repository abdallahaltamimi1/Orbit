using Orbit.Web.Ai.Admin;

namespace Orbit.Web.Ai.StudentLearning;

/// <summary>
/// One curriculum node a student may start a lesson from, with the edition, grade and subject it belongs to.
/// HasApprovedSources says whether at least one approved source exists for that edition, grade and subject.
/// </summary>
public sealed record StudentCurriculumChoice(Guid NodeId, Guid EditionId, string GradeCode, string SubjectCode,
    string PathAr, string PathEn, string GradeNameAr, string GradeNameEn, string SubjectNameAr, string SubjectNameEn,
    bool HasApprovedSources = false)
{
    public string Path(bool arabic) => arabic ? PathAr : PathEn;
    public string Grade(bool arabic) => arabic ? GradeNameAr : GradeNameEn;
    public string Subject(bool arabic) => arabic ? SubjectNameAr : SubjectNameEn;
}

/// <summary>
/// Works out which curriculum nodes a student can choose. A node is a valid choice when every node above it is active, it sits
/// under an edition, and its grade matches the student's verified school grade (an independent student has no verified grade,
/// so every grade is allowed).
/// </summary>
public static class StudentCurriculumChoices
{
    public static List<StudentCurriculumChoice> Build(IReadOnlyList<CurriculumRow> tree, string? verifiedGrade)
    {
        var nodes = tree.ToDictionary(row => row.Node.Id, row => row.Node);
        var choices = new List<StudentCurriculumChoice>();
        foreach (var row in tree.Where(row => row.Node.Kind is "Subject" or "Unit" or "Lesson"))
        {
            Orbit.Web.Data.AiCurriculumNode? edition = null, grade = null, subject = null;
            var valid = true;
            var node = row.Node;
            while (true)
            {
                if (!node.IsActive) { valid = false; break; }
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
                row.PathAr, row.PathEn, grade.NameAr, grade.NameEn, subject.NameAr, subject.NameEn));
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
}
