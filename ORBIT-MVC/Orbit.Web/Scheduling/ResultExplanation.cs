using static Orbit.Web.ServerText;

namespace Orbit.Web.Scheduling;

public enum ResultKind
{
    /// <summary>All lessons are placed and no rule is broken.</summary>
    Complete,
    /// <summary>There is a draft, but something in it must be changed first.</summary>
    NeedsChanges,
    /// <summary>The search did not start: counting alone shows what is missing or cannot fit.</summary>
    NotReady,
    /// <summary>The solver proved that no complete timetable exists.</summary>
    Impossible,
    /// <summary>The search ended before it knew the answer. Not a conflict.</summary>
    SearchLimit
}

/// <summary>
/// Says in plain words what a generation really did. Every sentence is filled from the result itself, in ordinary code: no model is asked, nothing is
/// guessed and nothing is changed.
/// </summary>
/// <param name="Facts">What happened and why.</param>
/// <param name="Steps">What the school can review.</param>
public sealed record ResultExplanation(ResultKind Kind, string Title, IReadOnlyList<string> Facts, IReadOnlyList<string> Steps)
{
    private const int Shown = 6;

    public static ResultExplanation OfDraft(TimetableProblem problem, IReadOnlyList<Lesson> lessons, IReadOnlyList<Issue> issues, bool proven)
    {
        var quality = TimetableCheck.Measure(problem, lessons);
        var placed = Say($"وُضعت {quality.Placed} من {quality.Required} حصة في {problem.Sections.Count} شعبة. الجدول مسودة غير منشورة.",
            $"{quality.Placed} of {quality.Required} lessons are placed for {problem.Sections.Count} classes. The timetable is an unpublished draft.");
        var open = issues.Where(issue => issue.Level != IssueLevel.Wish).ToList();
        if (open.Count > 0)
            return new(ResultKind.NeedsChanges, Say("تحتاج المسودة إلى تعديل قبل النشر", "The draft needs changes before it can be published"), [placed, .. Texts(open)],
                [Say("انقل الحصص المذكورة أو أعد الإنشاء مع إبقاء الحصص المثبتة.", "Move the lessons named above, or regenerate around the locked lessons.")]);
        return new(ResultKind.Complete, Say("الجدول كامل ولا يوجد فيه تعارض", "The timetable is complete and has no conflict"),
        [
            placed,
            Say("لا توجد شعبة أو معلم في مكانين في الوقت نفسه، ولا حصة في وقت عدم توفر معلمها.", "No class and no teacher is in two places at once, and no lesson is at a time when its teacher is unavailable."),
            Say($"الفترات الفارغة داخل اليوم: {quality.ClassGaps} للشعب و{quality.TeacherGaps} للمعلمين.", $"Empty periods inside a day: {quality.ClassGaps} for classes and {quality.TeacherGaps} for teachers."),
            proven ? Say("أثبت البحث أنه لا يوجد توزيع أفضل وفق تفضيلات الجدول.", "The search proved that no better arrangement exists for the timetable's preferences.")
                : Say("قد يوجد توزيع أفضل قليلًا، لكن هذا الجدول يحقق كل القواعد الإلزامية.", "A slightly better arrangement may exist, but this one meets every mandatory rule.")
        ],
        [Say("راجع الشعب والمعلمين، وانقل ما تريد أو ثبّته، ثم انشر الجدول.", "Review the classes and teachers, move or lock what you want, then publish.")]);
    }

    /// <param name="searched">The search did run, but the school's data was changed in the meantime.</param>
    public static ResultExplanation OfNotReady(IReadOnlyList<Issue> issues, bool searched = false) => new(ResultKind.NotReady,
        searched ? Say("لم تُحفظ النتيجة لأن البيانات تغيّرت أثناء البحث", "The result was not saved because the data changed during the search") : Say("لم يبدأ البحث لأن البيانات تحتاج إلى مراجعة", "The search did not start because the data needs a review"),
        Texts(issues), [Say("صحّح النقاط المذكورة ثم أنشئ الجدول مرة أخرى.", "Correct the points above, then generate again.")]);

    /// <param name="withoutAbsences">Whether everything fits when the unavailable periods are left out. Null when nobody has any, or when this is not known.</param>
    public static ResultExplanation OfImpossible(TimetableProblem problem, bool? withoutAbsences)
    {
        var away = Away(problem);
        List<string> facts = [Say("أثبت البحث أنه لا يوجد أي جدول كامل بهذه البيانات. هذه نتيجة مؤكدة وليست انتهاء وقت البحث.", "The search proved that no complete timetable exists with this data. This is a certain result, not a search that ran out."), Required(problem)];
        if (problem.Locked.Count > 0) facts.Add(Say($"الحصص المثبتة ({problem.Locked.Count}) بقيت في أماكنها. قد يساعد إلغاء تثبيت بعضها.", $"The {problem.Locked.Count} locked lessons were kept in place. Unlocking some of them may help."));
        if (withoutAbsences == true) facts.AddRange([Say("السبب هو أوقات عدم توفر المعلمين: من دونها يوجد جدول كامل.", "The cause is the teachers' unavailable periods: without them a complete timetable exists."), .. away]);
        if (withoutAbsences == false) facts.Add(Say("أوقات عدم توفر المعلمين ليست السبب الوحيد: لا يوجد جدول كامل حتى من دونها.", "The teachers' unavailable periods are not the only cause: even without them no complete timetable exists."));
        return new(ResultKind.Impossible, Say("لا يوجد جدول كامل ممكن بهذه البيانات", "No complete timetable is possible with this data"), facts,
            [withoutAbsences == true ? Say("راجع أوقات عدم توفر هؤلاء المعلمين، أو أسند بعض شعبهم إلى معلم آخر.", "Review the unavailable periods of these teachers, or give some of their classes to another teacher.")
                : Say("راجع الأنصبة الأسبوعية وإسناد المعلمين وفترات الأسبوع المفتوحة.", "Review the weekly periods, the teachers' classes and the open periods of the week.")]);
    }

    public static ResultExplanation OfSearchLimit(TimetableProblem problem) => new(ResultKind.SearchLimit, Say("توقف البحث قبل الوصول إلى نتيجة", "The search stopped before it had an answer"),
        [
            Say("استهلك البحث حدّه المحدد دون إيجاد جدول كامل ودون إثبات استحالته. لم يُكتشف تعارض في البيانات.", "The search used its fixed limit without finding a complete timetable and without proving that none exists. No conflict was found in the data."),
            Required(problem), .. Away(problem), Say("لم تُحفظ مسودة ولم يتغير شيء.", "No draft was saved and nothing changed.")
        ],
        [Say("إعادة المحاولة بالبيانات نفسها قد تعطي النتيجة نفسها. فتح فترات أكثر أو تقليل أوقات عدم التوفر يسهّل البحث.", "Trying again with the same data may end the same way. More open periods or fewer unavailable periods make the search easier.")]);

    private static string Required(TimetableProblem problem) => Say(
        $"المطلوب {problem.TotalPeriods} حصة لـ {problem.Sections.Count} شعبة، وفي الأسبوع {problem.Facts.Week.OpenCount} فترة مفتوحة.",
        $"{problem.TotalPeriods} lessons are required for {problem.Sections.Count} classes, and the week has {problem.Facts.Week.OpenCount} open periods.");

    /// <summary>The teachers of this timetable who are away in open periods, the ones with the least room first.</summary>
    private static List<string> Away(TimetableProblem problem)
    {
        var rows = problem.Courses.GroupBy(course => course.TeacherId).Select(own =>
        {
            var teacher = problem.Facts.Teachers[own.Key];
            return (teacher.Name, Away: WeekGrid.List(problem.Facts.Week.Open & teacher.Unavailable).Count, Free: WeekGrid.List(problem.Facts.Week.Open & ~teacher.Unavailable & ~problem.BusyOf(own.Key)).Count, Needs: own.Sum(course => course.Periods));
        }).Where(row => row.Away > 0).OrderBy(row => row.Free - row.Needs).ThenBy(row => row.Name).ToList();
        return Few([.. rows.Select(row => Say($"{row.Name}: يحتاج {row.Needs} حصة، ومتاح في {row.Free} فترة.", $"{row.Name}: needs {row.Needs} lessons and is available in {row.Free} periods."))]);
    }

    private static List<string> Texts(IReadOnlyList<Issue> issues) => Few([.. issues.Where(issue => issue.Level != IssueLevel.Wish).Select(issue => issue.Text).Distinct()]);
    private static List<string> Few(List<string> all) => all.Count <= Shown ? all : [.. all.Take(Shown), Say($"و{all.Count - Shown} أخرى.", $"and {all.Count - Shown} more.")];
}
