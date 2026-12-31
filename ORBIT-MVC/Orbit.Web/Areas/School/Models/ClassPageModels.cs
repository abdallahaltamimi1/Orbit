namespace Orbit.Web.Areas.School.Models.AcademicYears;

// View models of the "Grades and Sections" page and of the detail dialogs opened from it.

/// <summary>One section chip. StudentCount is the number of students currently placed in it.</summary>
public sealed record SectionCard(Guid Id, string Name, string NormalizedName, string Status, byte[] Version, int StudentCount, bool CanDelete);

/// <summary>
/// One grade card with its sections for the selected academic year.
/// CanRename / CanDelete are false when other records depend on the grade, so the page can explain it instead of failing later.
/// </summary>
public sealed record GradeCard(Guid Id, string Name, byte? Level, byte[] Version, bool CanRename, bool CanDelete,
    IReadOnlyList<SectionCard> Sections)
{
    public int StudentCount => Sections.Sum(section => section.StudentCount);
}

/// <param name="Grades">Active grades in academic order (1-12 first, custom grades after).</param>
/// <param name="ExistingLevels">Standard levels 1-12 the school already has, so the "add grades" dialog can disable them.</param>
/// <param name="CountsAvailable">False when the enrollment tables are missing, so student counts cannot be shown.</param>
public sealed record GradesPage(YearRow Year, IReadOnlyList<GradeCard> Grades, IReadOnlySet<int> ExistingLevels, bool CountsAvailable)
{
    /// <summary>Every year of the school, for the year list at the top. Empty for the small detail dialogs.</summary>
    public IReadOnlyList<YearRow> Years { get; init; } = [];
    public int SectionTotal => Grades.Sum(grade => grade.Sections.Count);
    public int StudentTotal => Grades.Sum(grade => grade.StudentCount);
}

public sealed record GradeDetails(YearRow Year, GradeCard Grade);

public sealed record SectionDetails(YearRow Year, GradeCard Grade, SectionCard Section);

public sealed record SectionStudent(Guid EnrollmentId, string FullName, string StudentCode);

public sealed record SectionStudents(YearRow Year, GradeCard Grade, SectionCard Section, IReadOnlyList<SectionStudent> Students);

/// <summary>A student opened from a section list: the existing enrollment history plus where the student is placed now.</summary>
public sealed record SectionStudentDetails(string FullName, string StudentCode, string GradeName, string SectionName,
    IReadOnlyList<StudentYear> Years);
