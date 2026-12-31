using System.Numerics;

namespace Orbit.Web.Scheduling;

/// <summary>One approved assignment that must be placed: this class, this subject, this teacher, so many periods.</summary>
public sealed record Course(Guid AssignmentId, Guid SectionId, Guid SubjectId, Guid TeacherId, int Periods, int? MaxPerDay, Guid? ResourceId, int ResourcePeriods);

/// <summary>
/// The question for the solver, and at the same time the measure for the checker: which lessons of which classes are to be placed, and what is
/// already taken by classes that are not part of this plan.
/// </summary>
public sealed class TimetableProblem
{
    public required SchoolFacts Facts { get; init; }
    public required IReadOnlySet<Guid> Sections { get; init; }
    public required IReadOnlyList<Course> Courses { get; init; }
    public required IReadOnlyList<PlanRule> Rules { get; init; }
    /// <summary>When a teacher teaches a class outside this plan, in its draft or in its published timetable.</summary>
    public required IReadOnlyDictionary<Guid, long> Busy { get; init; }
    /// <summary>How many classes outside this plan use a shared room in a period.</summary>
    public required IReadOnlyDictionary<(Guid Resource, int Slot), int> RoomUse { get; init; }
    public IReadOnlyList<Lesson> Locked { get; init; } = [];
    /// <summary>The timetable to improve. The solver keeps lessons where they are unless moving them helps.</summary>
    public IReadOnlyList<Lesson> Previous { get; init; } = [];

    private Dictionary<Guid, Course>? byId;
    public IReadOnlyDictionary<Guid, Course> ById => byId ??= Courses.ToDictionary(course => course.AssignmentId);
    public int TotalPeriods => Courses.Sum(course => course.Periods);

    public static TimetableProblem Build(SchoolFacts facts, IReadOnlyCollection<Guid> sections, IReadOnlyList<Lesson>? locked = null, IReadOnlyList<Lesson>? previous = null)
    {
        var scope = sections.Where(facts.Sections.ContainsKey).ToHashSet();
        var courses = new List<Course>();
        foreach (var assignment in facts.Assignments.Values.Where(a => scope.Contains(a.SectionId)).OrderBy(a => a.Id))
        {
            if (facts.Needs.TryGetValue((assignment.SectionId, assignment.SubjectId), out var need))
            {
                if (need.Periods > 0) courses.Add(new(assignment.Id, assignment.SectionId, assignment.SubjectId, assignment.TeacherId, need.Periods, need.MaxPerDay, need.ResourceId, need.ResourcePeriods));
                continue;
            }
            // A school that only improves its timetable has perhaps never entered weekly periods. What is placed today is then what is needed.
            var placed = previous?.Count(lesson => lesson.AssignmentId == assignment.Id) ?? 0;
            if (placed > 0) courses.Add(new(assignment.Id, assignment.SectionId, assignment.SubjectId, assignment.TeacherId, placed, null, null, 0));
        }

        var outside = facts.Saved.Where(lesson => !scope.Contains(lesson.SectionId)).ToList();
        return new TimetableProblem
        {
            Facts = facts,
            Sections = scope,
            Courses = courses,
            Rules = [.. facts.Rules.Where(rule => !rule.IsAboutAssignments && PlanRules.Problem(rule, facts) is null)],
            Busy = outside.GroupBy(lesson => lesson.TeacherId).ToDictionary(group => group.Key, group => group.Aggregate(0L, (mask, lesson) => mask | 1L << lesson.Slot)),
            // As for the teachers, a class holds the room in its draft and in its publication. The same class in both is one class.
            RoomUse = outside.Where(lesson => lesson.ResourceId is not null).GroupBy(lesson => (lesson.ResourceId!.Value, lesson.Slot))
                .ToDictionary(group => group.Key, group => group.Select(lesson => lesson.SectionId).Distinct().Count()),
            Locked = locked ?? [],
            Previous = previous ?? []
        };
    }

    /// <summary>Whether a rule speaks about the lessons of this assignment. Rules about rooms are asked separately.</summary>
    public bool Applies(PlanRule rule, Course course) => rule.Target switch
    {
        TargetKind.AllSubjects => true,
        TargetKind.Subject => rule.TargetId == course.SubjectId && Facts.Inside(rule.Second, rule.SecondId, course.SectionId),
        TargetKind.Grade or TargetKind.Section => Facts.Inside(rule.Target, rule.TargetId, course.SectionId),
        TargetKind.Resource => false,
        _ => Facts.TeachersOf(rule)!.Contains(course.TeacherId)
    };

    public long BusyOf(Guid teacher) => Busy.GetValueOrDefault(teacher);
    public static int CountOn(long mask, int day) => BitOperations.PopCount((ulong)(mask >> day * WeekGrid.Periods & 0x7F));

    /// <summary>How many periods a day are normal for this subject: 5 periods in 5 days is one a day, 6 periods is two.</summary>
    public int FairPerDay(Course course) => FairPerDay(course.Periods);
    public int FairPerDay(int periods) => (periods + Math.Max(1, Facts.Week.SchoolDays) - 1) / Math.Max(1, Facts.Week.SchoolDays);
}
