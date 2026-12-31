namespace Orbit.Web.Scheduling;

public sealed record FactSection(Guid Id, Guid GradeId, string Name);
/// <param name="StoredName">The name that timetable cells keep, the same one the manual timetable page writes.</param>
public sealed record FactSubject(Guid Id, string Name, string StoredName);
/// <param name="HasAccount">Each assignment opens a channel that its teacher owns, so a teacher without a login cannot get a new one.</param>
/// <param name="Subjects">The subjects this teacher may teach: the primary subject of the profile and those the school added.</param>
public sealed record FactTeacher(Guid Id, string Name, bool Active, int? MaxPerWeek, int? MaxPerDay, long Unavailable, IReadOnlySet<Guid> Subjects, bool HasAccount = true);
public sealed record FactResource(Guid Id, string Name, int Capacity);

/// <summary>What one class needs in one subject: periods a week, and how many of them are in a shared room.</summary>
public sealed record Need(Guid SectionId, Guid SubjectId, int Periods, int? MaxPerDay = null, Guid? ResourceId = null, int ResourcePeriods = 0);

/// <summary>An approved assignment. InTimetable: a current timetable uses it, so its teacher cannot be changed here.</summary>
public sealed record Teaching(Guid Id, Guid SectionId, Guid SubjectId, Guid TeacherId, bool InTimetable = false);

/// <summary>A lesson that is already saved in the draft or the published timetable of a class.</summary>
public sealed record SavedLesson(Guid AssignmentId, Guid SectionId, Guid SubjectId, Guid TeacherId, int Slot, bool Published, Guid? ResourceId = null);

/// <summary>A lesson of a proposal.</summary>
public sealed record Lesson(Guid AssignmentId, int Slot, bool Locked = false, Guid? ResourceId = null);

/// <summary>
/// Everything the engine knows about one school and one year, read once from the database. The solvers and the checks work only with this
/// object, so they need no database and never see another school.
/// </summary>
public sealed class SchoolFacts
{
    public required SchoolWeek Week { get; init; }
    public required IReadOnlyDictionary<Guid, string> Grades { get; init; }
    public required IReadOnlyDictionary<Guid, FactSection> Sections { get; init; }
    public required IReadOnlyDictionary<Guid, FactSubject> Subjects { get; init; }
    public required IReadOnlyDictionary<Guid, FactTeacher> Teachers { get; init; }
    public required IReadOnlyDictionary<Guid, FactResource> Resources { get; init; }
    public required IReadOnlyDictionary<(Guid Section, Guid Subject), Need> Needs { get; init; }
    public required IReadOnlyDictionary<Guid, Teaching> Assignments { get; init; }
    public required IReadOnlyList<SavedLesson> Saved { get; init; }
    public required IReadOnlyList<PlanRule> Rules { get; init; }

    /// <summary>
    /// Only new Smart Timetable proposals use this view of the school. Preserve the director's
    /// assignments, weekly workloads, school week, occupied slots and the periods in which a
    /// teacher is unavailable. Retired configuration stays in storage for older proposals,
    /// without silently constraining a new one.
    /// </summary>
    /// <param name="away">Further unavailable periods that belong to one proposal, from an instruction of the manager.</param>
    public SchoolFacts WeeklyTimetable(IReadOnlyDictionary<Guid, long>? away = null) => new()
    {
        Week = Week, Grades = Grades, Sections = Sections, Subjects = Subjects, Assignments = Assignments,
        Teachers = Teachers.ToDictionary(x => x.Key, x => x.Value with { MaxPerDay = null, Unavailable = x.Value.Unavailable | (away?.GetValueOrDefault(x.Key) ?? 0) }),
        Needs = Needs.ToDictionary(x => x.Key, x => x.Value with { MaxPerDay = null, ResourceId = null, ResourcePeriods = 0 }),
        Saved = Saved.Select(x => x with { ResourceId = null }).ToList(),
        Resources = new Dictionary<Guid, FactResource>(),
        Rules = []
    };

    /// <summary>The same school as if every teacher were always there. Only for explaining a result, never for a timetable.</summary>
    public SchoolFacts AlwaysAvailable() => new()
    {
        Week = Week, Grades = Grades, Sections = Sections, Subjects = Subjects, Assignments = Assignments, Needs = Needs, Saved = Saved, Resources = Resources, Rules = Rules,
        Teachers = Teachers.ToDictionary(x => x.Key, x => x.Value with { Unavailable = 0 })
    };

    /// <summary>The saved timetable of a class: its draft, or its published timetable when there is no draft.</summary>
    public IEnumerable<SavedLesson> CurrentLessons(Guid sectionId)
    {
        var own = Saved.Where(lesson => lesson.SectionId == sectionId).ToList();
        return own.Any(lesson => !lesson.Published) ? own.Where(lesson => !lesson.Published) : own;
    }

    /// <summary>The teachers a rule speaks about, or null when it is not about teachers.</summary>
    public IReadOnlySet<Guid>? TeachersOf(PlanRule rule) => rule.Target switch
    {
        TargetKind.AllTeachers => Teachers.Keys.ToHashSet(),
        TargetKind.Teacher => new HashSet<Guid> { rule.TargetId ?? default },
        // "The mathematics teacher" is somebody who teaches it this year. Before assignments exist, it is somebody who may teach it.
        TargetKind.SubjectTeachers => Assignments.Values.Where(a => a.SubjectId == rule.TargetId).Select(a => a.TeacherId).ToHashSet() is { Count: > 0 } teaching
            ? teaching : Teachers.Values.Where(t => t.Subjects.Contains(rule.TargetId ?? default)).Select(t => t.Id).ToHashSet(),
        _ => null
    };

    /// <summary>Whether the class of a lesson is inside the grade or class that narrows a rule.</summary>
    public bool Inside(TargetKind? kind, Guid? id, Guid sectionId) => kind switch
    {
        null => true,
        TargetKind.Section => id == sectionId,
        TargetKind.Grade => Sections.TryGetValue(sectionId, out var section) && section.GradeId == id,
        _ => false
    };
}

public enum IssueLevel
{
    /// <summary>A mandatory rule is broken. Such a proposal can be neither saved as a timetable nor published.</summary>
    Conflict,
    /// <summary>Something required is still missing. It can be kept as a draft and not published.</summary>
    Incomplete,
    /// <summary>A wish that is not met, or something worth knowing.</summary>
    Wish
}

/// <summary>One finding of a check, in the language of the page, with what the page needs to highlight it.</summary>
public sealed record Issue(string Code, IssueLevel Level, string Text, Guid? SectionId = null, Guid? TeacherId = null, int? Slot = null, Guid? AssignmentId = null, Guid? SubjectId = null);
