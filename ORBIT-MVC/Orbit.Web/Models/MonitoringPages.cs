using System.Globalization;

namespace Orbit.Web.Models;

/// <summary>Shared by the monitoring tabs and the assignment evaluation and follow-up views.</summary>
/// <param name="Filters">The choices to take along to the other tabs, by address name (see <see cref="Names"/>).</param>
public sealed record MonitoringHead(Guid SchoolId, string Current, bool Manager, IReadOnlyDictionary<string, string?> Filters)
{
    /// <summary>The filters all tabs share: the name in the reports, and the name in the address of these pages.</summary>
    public static IReadOnlyDictionary<string, string> Names { get; } = new Dictionary<string, string>
    {
        ["year"] = "YearId", ["grade"] = "GradeId", ["section"] = "SectionId", ["subject"] = "SubjectId", ["teacher"] = "TeacherId", ["student"] = "StudentId", ["from"] = "From", ["to"] = "To"
    };

    public static Dictionary<string, string?> Carry(Guid? year, Guid? grade, Guid? section, Guid? subject, Guid? teacher, Guid? student, DateOnly? from, DateOnly? to) =>
        new (string Name, string? Value)[]
        {
            ("YearId", year?.ToString()), ("GradeId", grade?.ToString()), ("SectionId", section?.ToString()), ("SubjectId", subject?.ToString()),
            ("TeacherId", teacher?.ToString()), ("StudentId", student?.ToString()), ("From", Day(from)), ("To", Day(to))
        }.Where(x => x.Value is not null).ToDictionary(x => x.Name, x => x.Value);

    public static string? Day(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>One list of a filter form. A list that depends on a choice above it is empty, and disabled, until that choice is made.</summary>
public sealed record FilterSelect(string Name, string Label, string? Selected, IReadOnlyList<(string Value, string Label)> Options, bool Required = false);

/// <summary>The filter form of the server-rendered tabs. Choosing from a list sends the form; the server then drops what no longer fits.</summary>
/// <param name="Dates">Also offers the period, by the day an assignment was published, as in the reports.</param>
/// <param name="Hidden">Values the form has to keep, for example the open tab.</param>
public sealed record FilterForm(string Action, IReadOnlyList<FilterSelect> Selects, bool Dates = false, DateOnly? From = null, DateOnly? To = null,
    IReadOnlyDictionary<string, string?>? Hidden = null);
