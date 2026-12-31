namespace Orbit.Web.Reports.Analysis.Smart;

/// <summary>Where the records of a metric come from. A report only reads the sources its metrics need.</summary>
[Flags]
public enum SmartSource { None = 0, Work = 1, Activity = 2, Content = 4, Assessments = 8 }

/// <param name="Key">The column of the table.</param>
/// <param name="Groups">What the metric can be split by. Published content, for example, says nothing about one student.</param>
public sealed record SmartMetricInfo(SmartMetric Metric, string Key, SmartSource Source, ReportValueKind Kind, (string Ar, string En) Name, (string Ar, string En) Definition, params SmartGroup[] Groups);

/// <summary>
/// The approved metrics, in one place: name, definition, source and what each one may be split by. A metric that is not here cannot be reported.
/// The definitions are those of the traditional reports (ParticipationMetrics), so both give the same number.
/// </summary>
public static class SmartMetrics
{
    private static readonly SmartGroup[] Everything = Enum.GetValues<SmartGroup>();
    /// <summary>A school assessment is no assignment, so its results cannot be split by one.</summary>
    private static readonly SmartGroup[] OfAssessments = Everything.Where(g => g != SmartGroup.Assignment).ToArray();

    public static readonly IReadOnlyList<SmartMetricInfo> All =
    [
        new(SmartMetric.SubmissionRate, "rate", SmartSource.Work, ReportValueKind.Percent, ("نسبة التسليم", "Submission rate"),
            ("من الواجبات التي انتهى موعدها، كم سلّم الطلبة المطلوب منهم. تُحسب الفترة بيوم نشر الواجب.", "Of the assignments whose deadline has passed, how many the students who had to do them submitted. The period means the day an assignment was published."), Everything),
        new(SmartMetric.Missing, "missing", SmartSource.Work, ReportValueKind.Number, ("تسليمات ناقصة", "Missing submissions"),
            ("تسليمات مطلوبة انتهى موعدها ولم تصل. الواجب الذي لم يحن موعده لا يُحسب.", "Required submissions whose deadline passed without a submission. An assignment that is not due yet is not counted."), Everything),
        new(SmartMetric.LateRate, "lateRate", SmartSource.Work, ReportValueKind.Percent, ("نسبة التأخر", "Late submission rate"),
            ("من التسليمات المستلمة، كم وصل بعد الموعد.", "Of the received submissions, how many arrived after the deadline."), Everything),
        new(SmartMetric.Evaluation, "evaluation", SmartSource.Work, ReportValueKind.Percent, ("متوسط تقييم الواجبات", "Average assignment evaluation"),
            ("متوسط تقييمات الواجبات المنشورة للطلبة، بالنسبة المئوية، ولكل تقييم الوزن نفسه. ليس علامة رسمية.", "The average of assignment evaluations released to students, in percent, each with the same weight. It is not an official grade."), Everything),
        new(SmartMetric.Activities, "activities", SmartSource.Activity, ReportValueKind.Number, ("الأنشطة المسجلة", "Recorded activities"),
            ("عدد تسليمات الواجبات وتعليقات القنوات خلال الفترة، بحسب يوم حدوثها. ليس درجة تفاعل، ولا يقيس الحضور أو التحصيل. استخدام المساعد الذكي خاص ولا يدخل فيها.", "The number of assignment submissions and channel comments in the period, by the day they were made. It is not an engagement score and measures neither attendance nor achievement. Use of the AI tutor is private and not part of it."),
            SmartGroup.School, SmartGroup.Student, SmartGroup.Section, SmartGroup.Grade, SmartGroup.Subject, SmartGroup.Month, SmartGroup.Week),
        new(SmartMetric.ActiveRate, "activeRate", SmartSource.Activity, ReportValueKind.Percent, ("نسبة الطلبة النشطين", "Active student rate"),
            ("من الطلبة، كم سلّم واجبًا أو كتب تعليقًا في قناة مرة واحدة على الأقل خلال الفترة.", "Of the students, how many submitted an assignment or wrote a channel comment at least once in the period."),
            SmartGroup.School, SmartGroup.Section, SmartGroup.Grade),
        new(SmartMetric.Content, "content", SmartSource.Content, ReportValueKind.Number, ("المحتوى المنشور", "Published content"),
            ("واجبات منشورة، وخطط دروس مشتركة، ودروس ومنشورات في قنوات المدرسة، بحسب يوم النشر. المسودات والمحتوى المخفي لا يُحسبان.", "Published assignments, shared lesson plans, and lessons and posts in the school's channels, by the day they were published. Drafts and hidden content are not counted."),
            SmartGroup.School, SmartGroup.Subject, SmartGroup.Teacher, SmartGroup.Month, SmartGroup.Week),
        new(SmartMetric.Assignments, "assignments", SmartSource.Work, ReportValueKind.Number, ("الواجبات المنشورة", "Published assignments"),
            ("عدد الواجبات المنشورة أو المغلقة خلال الفترة.", "The number of assignments published in the period, also closed ones."),
            SmartGroup.School, SmartGroup.Section, SmartGroup.Grade, SmartGroup.Subject, SmartGroup.Teacher, SmartGroup.Month, SmartGroup.Week),
        new(SmartMetric.Completion, "completion", SmartSource.Assessments, ReportValueKind.Percent, ("نسبة اكتمال التقييمات المدرسية", "Assessment completion rate"),
            ("من نتائج الاختبارات المتوقعة (طالب واختبار مضى موعده وليس مسودة)، كم سُجلت له علامة. الغائب ومن لا علامة له غير مكتملين.", "Of the expected exam results (one student and one assessment whose date has passed and that is not a draft), how many have a recorded mark. An absent student or a missing mark is not complete."), OfAssessments),
        new(SmartMetric.AssessmentAverage, "average", SmartSource.Assessments, ReportValueKind.Percent, ("متوسط التقييمات المدرسية", "Average assessment result"),
            ("متوسط العلامات المسجلة في الاختبارات المنشورة، بالنسبة المئوية من العلامة القصوى، ولكل علامة الوزن نفسه. ليس المعدل الرسمي في الشهادة.", "The average of the marks recorded in published assessments, in percent of the maximum, each with the same weight. It is not the official result of the report card."), OfAssessments)
    ];

    public static SmartMetricInfo Of(SmartMetric metric) => All.First(m => m.Metric == metric);
    public static bool Fits(SmartMetric metric, SmartGroup group) => Of(metric).Groups.Contains(group);

    /// <summary>The first figure of a table that can be added up over its rows. A rate has no share of a total.</summary>
    public static SmartMetric? Shared(SmartBlock block) => block.Metrics.Where(m => Of(m).Kind == ReportValueKind.Number).Cast<SmartMetric?>().FirstOrDefault();
    public static bool CanShare(SmartBlock block) => block.Library is null ? Shared(block) is not null : block.View is { By: not null, Per: null } view && (view.How == SmartHow.Count || view.How == SmartHow.Sum && SmartViews.Of(block.Library)?.Columns.Any(c => c.Key == view.Of && c is { Kind: SmartColumnKind.Number, Adds: true }) == true);

    /// <summary>What a table shows when the request names the rows but not what to measure.</summary>
    public static IReadOnlyList<SmartMetric> Usual(SmartGroup group) => group == SmartGroup.Teacher
        ? [SmartMetric.Content, SmartMetric.SubmissionRate] : [SmartMetric.SubmissionRate, SmartMetric.Missing];

    public static (string Ar, string En) GroupName(SmartGroup group) => group switch
    {
        SmartGroup.Student => ("الطالب", "Student"), SmartGroup.Section => ("الشعبة", "Section"), SmartGroup.Grade => ("الصف", "Grade"), SmartGroup.Subject => ("المادة", "Subject"),
        SmartGroup.Teacher => ("المعلم", "Teacher"), SmartGroup.Month => ("الشهر", "Month"), SmartGroup.Week => ("الأسبوع", "Week"), SmartGroup.Assignment => ("الواجب", "Assignment"), _ => ("المدرسة", "School")
    };

    public static (string Ar, string En) GroupNames(SmartGroup group) => group switch
    {
        SmartGroup.Student => ("الطلبة", "students"), SmartGroup.Section => ("الشعب", "sections"), SmartGroup.Grade => ("الصفوف", "grades"), SmartGroup.Subject => ("المواد", "subjects"),
        SmartGroup.Teacher => ("المعلمين", "teachers"), SmartGroup.Month => ("الأشهر", "month"), SmartGroup.Week => ("الأسابيع", "week"), SmartGroup.Assignment => ("الواجبات", "assignments"), _ => ("المدرسة", "school")
    };

    public static SmartSource Sources(IEnumerable<SmartBlock> blocks) => blocks.Where(b => b.Library is null)
        .Aggregate(SmartSource.None, (all, block) => block.Metrics.Aggregate(all | (block.Only == SmartOnly.All ? SmartSource.None : SmartSource.Work), (sum, metric) => sum | Of(metric).Source));

    /// <summary>What a condition about students means for other rows: the ones with the most missing work stand first.</summary>
    private static SmartBlock Ranked(SmartBlock block)
    {
        var metrics = block.Only != SmartOnly.FollowUp && !block.Metrics.Contains(SmartMetric.Missing) ? [SmartMetric.Missing, .. block.Metrics] : block.Metrics;
        return block with { Only = SmartOnly.All, Metrics = metrics, Order = block.Order != SmartOrder.None ? block.Order : metrics.Count > 0 && metrics[0] is SmartMetric.Missing or SmartMetric.LateRate ? SmartOrder.Highest : SmartOrder.Lowest };
    }

    /// <summary>The same table with only the metrics that fit its rows; null when none does.</summary>
    public static SmartBlock? Fit(SmartBlock block)
    {
        if (block.Library is not null) return block;
        // These conditions choose students. The rows the request asks for are never exchanged for students because of one: "which assignment needs follow-up" is about assignments.
        if (block.Only != SmartOnly.All && block.Group != SmartGroup.Student) block = Ranked(block);
        if (block.Share && !CanShare(block)) block = block with { Share = false };
        var metrics = block.Metrics.Distinct().Where(m => Fits(m, block.Group)).Take(4).ToList();
        return metrics.Count == 0 ? null : block with { Metrics = metrics, Top = block.Top is { } top ? Math.Clamp(top, 1, 50) : null };
    }
}
