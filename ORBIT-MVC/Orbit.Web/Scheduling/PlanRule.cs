namespace Orbit.Web.Scheduling;

/// <summary>Everything a school may ask for. A request outside this closed list is refused and never guessed.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum RuleKind
{
    /// <summary>No lessons of the target in these days and periods.</summary>
    Avoid,
    /// <summary>Lessons of the target only in these days and periods.</summary>
    Only,
    /// <summary>At most Count lessons on one day.</summary>
    MaxPerDay,
    /// <summary>The lessons of a subject on different days.</summary>
    Spread,
    /// <summary>A subject not twice in a row in one class, or a teacher not more than Count lessons in a row.</summary>
    NoConsecutive,
    /// <summary>Few empty periods between the lessons of a teacher.</summary>
    FewerGaps,
    /// <summary>Classes shared out in proportion to the teachers' workloads.</summary>
    BalanceLoad,
    /// <summary>The teacher does not teach this grade, class or subject.</summary>
    NotAssigned,
    /// <summary>The teacher teaches at least one subject in this grade or class.</summary>
    Assigned
}

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum TargetKind { AllTeachers, Teacher, SubjectTeachers, AllSubjects, Subject, Grade, Section, Resource }

/// <summary>
/// One rule. Second narrows the target ("physics in grade 10") or names the class of an assignment rule. Days and Periods are bits: bit 0 is
/// Sunday or period 1. Zero means "every day" or "every period".
/// </summary>
public sealed record PlanRule(Guid Id, RuleKind Kind, bool Required, TargetKind Target, Guid? TargetId,
    TargetKind? Second = null, Guid? SecondId = null, int Days = 0, int Periods = 0, int? Count = null, string? Note = null)
{
    public bool IsAboutAssignments => Kind is RuleKind.BalanceLoad or RuleKind.NotAssigned or RuleKind.Assigned;

    /// <summary>The periods that Avoid and Only speak about.</summary>
    public bool Names(int slot) =>
        (Days == 0 || (Days >> WeekGrid.Day(slot) & 1) == 1) && (Periods == 0 || (Periods >> WeekGrid.Period(slot) - 1 & 1) == 1);

    /// <summary>Whether a lesson of this target may be in this period. Only Avoid and Only can forbid one.</summary>
    public bool Allows(int slot) => Kind switch
    {
        RuleKind.Avoid => !Names(slot),
        RuleKind.Only => Names(slot),
        _ => true
    };
}

/// <summary>Checks and describes rules. Rules from the page and from a typed instruction pass the same check.</summary>
public static class PlanRules
{
    public const int MostRules = 60;
    private static readonly TargetKind[] Teachers = [TargetKind.AllTeachers, TargetKind.Teacher, TargetKind.SubjectTeachers];

    /// <summary>Which targets a kind accepts. The page builds its lists from the same table.</summary>
    public static readonly IReadOnlyDictionary<RuleKind, TargetKind[]> Targets = new Dictionary<RuleKind, TargetKind[]>
    {
        [RuleKind.Avoid] = [.. Teachers, TargetKind.Subject, TargetKind.Grade, TargetKind.Section, TargetKind.Resource],
        [RuleKind.Only] = [TargetKind.Teacher, TargetKind.SubjectTeachers, TargetKind.Subject, TargetKind.Grade, TargetKind.Section, TargetKind.Resource],
        [RuleKind.MaxPerDay] = [.. Teachers, TargetKind.Subject],
        [RuleKind.Spread] = [TargetKind.AllSubjects, TargetKind.Subject],
        [RuleKind.NoConsecutive] = [TargetKind.AllSubjects, TargetKind.Subject, TargetKind.AllTeachers, TargetKind.Teacher],
        [RuleKind.FewerGaps] = Teachers,
        [RuleKind.BalanceLoad] = [TargetKind.AllTeachers, TargetKind.SubjectTeachers],
        [RuleKind.NotAssigned] = [TargetKind.Teacher],
        [RuleKind.Assigned] = [TargetKind.Teacher]
    };

    /// <summary>These cannot be promised, so they are always wishes.</summary>
    public static bool IsAlwaysWish(RuleKind kind) => kind is RuleKind.FewerGaps or RuleKind.BalanceLoad;

    /// <summary>The first mistake in a rule, or null. Every id must belong to this school.</summary>
    public static string? Problem(PlanRule rule, SchoolFacts facts)
    {
        if (!Enum.IsDefined(rule.Kind) || !Targets[rule.Kind].Contains(rule.Target)) return Say("لا يمكن تطبيق هذه القاعدة على هذا الاختيار.", "This rule cannot be used for this choice.");
        if (!Exists(rule.Target, rule.TargetId, facts)) return Say("الاختيار غير موجود في مدرستك.", "The choice does not exist in your school.");
        if (rule.Days is < 0 or > 31 || rule.Periods is < 0 or > 127) return Say("الأيام أو الحصص غير صالحة.", "The days or periods are not valid.");
        if (rule.Kind is RuleKind.Avoid or RuleKind.Only && rule.Days == 0 && rule.Periods == 0) return Say("اختر يومًا أو حصة واحدة على الأقل.", "Choose at least one day or period.");
        if (rule.Kind is not (RuleKind.Avoid or RuleKind.Only) && (rule.Days != 0 || rule.Periods != 0)) return Say("هذه القاعدة لا تحتاج إلى أيام أو حصص.", "This rule does not use days or periods.");
        var counts = rule.Kind == RuleKind.MaxPerDay || rule.Kind == RuleKind.NoConsecutive && Teachers.Contains(rule.Target);
        if (counts != rule.Count is >= 1 and <= 7) return Say("حدد عددًا من 1 إلى 7.", "Give a number from 1 to 7.");
        if (rule.Required && IsAlwaysWish(rule.Kind)) return Say("هذه رغبة تُراعى قدر الإمكان ولا يمكن جعلها إلزامية.", "This is a wish that is met as well as possible. It cannot be mandatory.");
        var allowedSecond = rule.Kind switch
        {
            RuleKind.NotAssigned => rule.Second is TargetKind.Grade or TargetKind.Section or TargetKind.Subject,
            RuleKind.Assigned => rule.Second is TargetKind.Grade or TargetKind.Section,
            RuleKind.Avoid or RuleKind.Only or RuleKind.MaxPerDay when rule.Target == TargetKind.Subject => rule.Second is null or TargetKind.Grade or TargetKind.Section,
            _ => rule.Second is null
        };
        if (!allowedSecond || rule.Second is { } second && !Exists(second, rule.SecondId, facts) || rule.Second is null && rule.SecondId is not null)
            return Say("اختر صفًا أو شعبة أو مادة صالحة لهذه القاعدة.", "Choose a grade, class or subject that fits this rule.");
        return null;
    }

    private static bool Exists(TargetKind kind, Guid? id, SchoolFacts facts) => kind switch
    {
        TargetKind.AllTeachers or TargetKind.AllSubjects => id is null,
        TargetKind.Teacher => id is { } teacher && facts.Teachers.ContainsKey(teacher),
        TargetKind.Subject or TargetKind.SubjectTeachers => id is { } subject && facts.Subjects.ContainsKey(subject),
        TargetKind.Grade => id is { } grade && facts.Grades.ContainsKey(grade),
        TargetKind.Section => id is { } section && facts.Sections.ContainsKey(section),
        TargetKind.Resource => id is { } resource && facts.Resources.ContainsKey(resource),
        _ => false
    };

    /// <summary>The rule as a sentence in the language of the page.</summary>
    public static string Describe(PlanRule rule, SchoolFacts facts)
    {
        var who = Name(rule.Target, rule.TargetId, facts) + (rule.Second is { } second && !rule.IsAboutAssignments ? Say(" في ", " in ") + Name(second, rule.SecondId, facts) : "");
        var other = rule.Second is { } place ? Name(place, rule.SecondId, facts) : "";
        return rule.Kind switch
        {
            RuleKind.Avoid => Say($"{who}: لا حصص {When(rule)}", $"{who}: no lessons {When(rule)}"),
            RuleKind.Only => Say($"{who}: الحصص فقط {When(rule)}", $"{who}: lessons only {When(rule)}"),
            RuleKind.MaxPerDay => Say($"{who}: {rule.Count} حصص في اليوم كحد أقصى", $"{who}: at most {rule.Count} lessons a day"),
            RuleKind.Spread => Say($"{who}: توزيع الحصص على أيام الأسبوع", $"{who}: lessons spread over the week"),
            RuleKind.NoConsecutive when rule.Count is { } most => Say($"{who}: {most} حصص متتالية كحد أقصى", $"{who}: at most {most} lessons in a row"),
            RuleKind.NoConsecutive => Say($"{who}: دون حصتين متتاليتين للشعبة نفسها", $"{who}: not twice in a row for the same class"),
            RuleKind.FewerGaps => Say($"{who}: تقليل الحصص الفارغة", $"{who}: fewer empty periods"),
            RuleKind.BalanceLoad => Say($"{who}: توزيع متوازن حسب الأنصبة", $"{who}: classes shared in proportion to workloads"),
            RuleKind.NotAssigned => Say($"{who}: دون إسناد {other}", $"{who}: not assigned to {other}"),
            _ => Say($"{who}: إسناد {other}", $"{who}: assigned to {other}")
        };
    }

    public static string Name(TargetKind kind, Guid? id, SchoolFacts facts) => kind switch
    {
        TargetKind.AllTeachers => Say("جميع المعلمين", "All teachers"),
        TargetKind.AllSubjects => Say("جميع المواد", "All subjects"),
        TargetKind.Teacher => facts.Teachers.GetValueOrDefault(id ?? default)?.Name,
        TargetKind.SubjectTeachers => facts.Subjects.GetValueOrDefault(id ?? default) is { } subject ? Say($"معلمو {subject.Name}", $"{subject.Name} teachers") : null,
        TargetKind.Subject => facts.Subjects.GetValueOrDefault(id ?? default)?.Name,
        TargetKind.Grade => facts.Grades.GetValueOrDefault(id ?? default),
        TargetKind.Section => facts.Sections.GetValueOrDefault(id ?? default)?.Name,
        _ => facts.Resources.GetValueOrDefault(id ?? default)?.Name
    } ?? Say("(محذوف)", "(deleted)");

    private static string When(PlanRule rule)
    {
        var days = string.Join(Say(" و", ", "), Enumerable.Range(0, WeekGrid.Days).Where(d => (rule.Days >> d & 1) == 1).Select(WeekGrid.DayName));
        var periods = string.Join(Say(" و", ", "), Enumerable.Range(1, WeekGrid.Periods).Where(p => (rule.Periods >> p - 1 & 1) == 1));
        return (days.Length > 0 ? Say("يوم ", "on ") + days : "") + (days.Length > 0 && periods.Length > 0 ? " " : "") +
            (periods.Length > 0 ? Say("في الحصة ", "in period ") + periods : "");
    }

    private static string Say(string arabic, string english) => ServerText.Say(arabic, english);
}
