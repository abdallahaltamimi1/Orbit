namespace Orbit.Web.Reports;

/// <summary>One student in a group whose results are added up. Answered is false for a student who opened the lesson but answered nothing.</summary>
public sealed record GroupMember(Guid StudentId, Guid? GradeId, Guid? SectionId, bool Answered);

/// <summary>
/// Decides whether results that were added up may be shown. Fewer than five students never are: a manager could tell whose result it is.
/// The same goes for a number that gives such a group away by subtraction (the whole grade minus the other sections), so the smaller parts
/// of a lesson are only shown when every one of them is large enough.
/// </summary>
public static class SmallGroupPrivacy
{
    public const int MinimumStudents = 5;
    /// <summary>Below this many answers no rate is shown. With ten answers, one right or one wrong answer falls in the same step as none.</summary>
    public const int EnoughAnswers = 10;
    private const int Step = 5;

    /// <summary>
    /// A number in steps of five: 23 becomes 20, and fewer than five is null. An exact number would show what one student did when the
    /// report of today is compared with the one of yesterday.
    /// </summary>
    public static int? AtLeast(int number) => number < Step ? null : number / Step * Step;

    /// <summary>
    /// A rate in steps of ten, from 10 (that much or less) to 90 (that much or more). An exact 0% or 100% would tell the result of every
    /// student in the group, however large it is.
    /// </summary>
    public static int? RoundedRate(int correct, int attempts) => attempts < EnoughAnswers ? null
        : Math.Clamp((int)Math.Round(10m * correct / attempts, MidpointRounding.AwayFromZero) * 10, 10, 90);

    /// <summary>Whether the results of one lesson may be shown for the school, one grade or one section.</summary>
    /// <param name="all">Every student of the school with this lesson, before the grade and section are chosen.</param>
    public static bool MayShow(IReadOnlyCollection<GroupMember> all, Guid? grade, Guid? section)
    {
        if (!LargeEnough(all)) return false;
        if (grade is null && section is null) return true;
        // One small grade hides all grades: the school's total minus the others would be that grade.
        if (!all.GroupBy(x => x.GradeId).All(LargeEnough)) return false;
        var gradeOfSection = section is null ? grade : all.FirstOrDefault(x => x.SectionId == section)?.GradeId;
        if (section is null) return all.Any(x => x.GradeId == grade);
        return gradeOfSection is not null && (grade is null || grade == gradeOfSection) &&
               all.Where(x => x.GradeId == gradeOfSection).GroupBy(x => x.SectionId).All(LargeEnough);
    }

    /// <summary>Five students with the lesson, and five who answered: four who only opened it would not protect the one who did.</summary>
    private static bool LargeEnough(IEnumerable<GroupMember> group)
    {
        var students = group.GroupBy(x => x.StudentId).Select(x => x.Any(y => y.Answered)).ToList();
        var answered = students.Count(x => x);
        return students.Count >= MinimumStudents && (answered == 0 || answered >= MinimumStudents);
    }
}
