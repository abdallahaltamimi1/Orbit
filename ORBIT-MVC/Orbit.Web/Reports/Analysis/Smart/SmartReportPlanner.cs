using Orbit.Web.Areas.School.Models.AcademicYears;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Reports.Analysis.Smart;

/// <summary>Exactly one of the three is set: a specification to calculate, a question back, or the reason why there is no report.</summary>
public sealed record SmartPlan(SmartSpec? Spec, SmartClarification? Question = null, string? Problem = null);

/// <summary>
/// Turns what was understood into a checked specification. It holds the rules of the product: nothing is guessed. When the words and the selected filters
/// disagree, when "best" has no measure or when a semester has no dates, the person is asked. It reads no data, so every rule can be tested by itself.
/// </summary>
public static class SmartReportPlanner
{
    /// <param name="earlier">The report the request changes. Its scope and tables stay unless the request says otherwise.</param>
    public static SmartPlan Plan(SmartDraft draft, SmartReportRequest request, SmartChoices choices, SmartSpec? earlier = null)
    {
        var answers = request.Answers ?? [];
        var own = choices.Audience == ReportAudience.Teacher;
        if (Barred(draft, choices) is { } barred) return Refuse(barred);
        var topic = draft.Blocks.Count > 0 || draft.Comprehensive;

        // 1. Which records: the words, the filters, or the earlier report.
        var (scope, question) = earlier is null ? Scope(draft, request, choices, answers) : (Changed(draft, earlier.Scope, choices), null);
        if (question is not null) return new(null, question);
        if (draft.Teachers.Count > 1)
        {
            var chosen = answers.GetValueOrDefault("teacher");
            if (draft.Teachers.FirstOrDefault(t => t.Id.ToString() == chosen) is not { } teacher)
                return Ask("teacher", Say("أي معلم تقصد؟", "Which teacher do you mean?"), draft.Teachers.Take(8).Select(t => new SmartOption(t.Id.ToString(), t.Label)));
            scope = scope with { Teacher = teacher.Id };
        }
        if (draft.Students.Count > 1)
        {
            var chosen = answers.GetValueOrDefault("student");
            if (draft.Students.FirstOrDefault(s => s.Id.ToString() == chosen) is not { } student)
                return Ask("student", Say("أي طالب تقصد؟", "Which student do you mean?"), draft.Students.Take(8).Select(s => new SmartOption(s.Id.ToString(), s.Label)));
            draft.Students = [student];
        }
        if (draft.Students.Count == 1) scope = scope with { Students = [draft.Students[0].Id] };

        // 2. What is measured.
        List<SmartBlock> blocks;
        if (earlier is not null) blocks = Merge(draft, earlier, answers, own);
        else if (draft.Students.Count > 0 && (draft.Comprehensive || draft.NeedsMetric || draft.Blocks.Count == 0))
            blocks = [new(SmartGroup.Student, [SmartMetric.SubmissionRate, SmartMetric.Missing, SmartMetric.LateRate]), new(SmartGroup.Subject, [SmartMetric.SubmissionRate, SmartMetric.Evaluation, SmartMetric.AssessmentAverage])];
        else if (draft.Comprehensive) blocks = Whole(own);
        else if (draft.NeedsMetric)
        {
            var rows = draft.GroupBy ?? SmartGroup.Student;
            if (Chosen(answers) is not { } metric || !SmartMetrics.Fits(metric, rows)) return AskMetric(rows, draft.Order);
            blocks = [new(rows, [metric, .. SmartMetrics.Usual(rows)], draft.Order, draft.Top)];
        }
        else blocks = draft.Blocks;
        if (blocks.Count == 0) return new(null);   // not understood: the caller may ask a model, or says so
        // There is one teacher in the reports of a teacher, so what the school sees by teacher is shown by subject.
        if (own) blocks = blocks.Select(b => b is { Group: SmartGroup.Teacher, Library: null } ? b with { Group = SmartGroup.Subject } : b).ToList();

        // 3. A semester. ORBIT stores semester dates nowhere, only the semester number of an assessment.
        var notes = new List<string>();
        foreach (var block in blocks.Where(b => b.Library is null))
            if (block.Metrics.Where(m => !SmartMetrics.Fits(m, block.Group)).Select(m => SmartMetrics.Of(m).Name).ToList() is { Count: > 0 } left && left.Count < block.Metrics.Count)
                notes.Add(Say($"لا يمكن تقسيم هذه المقاييس حسب {SmartMetrics.GroupName(block.Group).Ar}، فلم تظهر في الجدول: {string.Join("، ", left.Select(n => n.Ar))}.", $"These measures cannot be split by {SmartMetrics.GroupName(block.Group).En.ToLowerInvariant()}, so they are not in that table: {string.Join(", ", left.Select(n => n.En))}."));
        blocks = blocks.Select(SmartMetrics.Fit).OfType<SmartBlock>().ToList();
        blocks = SmartBlocks.Unique(blocks).Take(6).ToList();
        if (blocks.Count == 0) return Refuse(Say("لا يمكن حساب هذا المقياس بهذا التقسيم. جرّب تقسيمًا آخر، مثل الشعب أو المواد.", "This measure cannot be split this way. Try other rows, such as sections or subjects."));
        if (draft.Read is { } read) notes.Add(read);
        if (draft.SemesterAsked || request.Semester is not null && earlier is null)
        {
            var wanted = draft.Semester ?? request.Semester;
            var onlyAssessments = SmartMetrics.Sources(blocks) == SmartSource.Assessments;
            var answer = answers.GetValueOrDefault("semester");
            var middle = choices.Start.AddDays((choices.End.DayNumber - choices.Start.DayNumber) / 2);
            if (onlyAssessments)
            {
                wanted ??= answer switch { "1" => 1, "2" => 2, _ => null };
                if (wanted is null) return Ask("semester", Say("أي فصل دراسي تقصد؟", "Which semester do you mean?"), [new("1", Say("الفصل الأول", "First semester")), new("2", Say("الفصل الثاني", "Second semester"))]);
                scope = scope with { Semester = wanted };
            }
            else
            {
                (DateOnly From, DateOnly To)? dates = answer switch { "half1" => (choices.Start, middle), "half2" => (middle.AddDays(1), choices.End), "year" => (choices.Start, choices.End), _ => null };
                if (dates is null)
                    return Ask("semester", Say("لا تحفظ أوربت تواريخ الفصول الدراسية لهذه البيانات. أي فترة نستخدم؟ يمكنك أيضًا تحديد تاريخين في الخيارات.", "ORBIT stores no semester dates for this data. Which period should be used? You can also set two dates in the filters."),
                        new SmartOption[] { new("half1", Say("النصف الأول من السنة", "First half of the year") + Range(choices.Start, middle)), new("half2", Say("النصف الثاني من السنة", "Second half of the year") + Range(middle.AddDays(1), choices.End)), new("year", Say("السنة كاملة", "The whole year") + Range(choices.Start, choices.End)) }
                            .Where(o => wanted is null || o.Value == "year" || o.Value == $"half{wanted}"));
                scope = scope with { From = dates.Value.From, To = dates.Value.To };
                notes.Add(Say("لا تحفظ أوربت تواريخ الفصول الدراسية، لذلك استُخدمت الفترة التي اخترتها بدل الفصل.", "ORBIT stores no semester dates, so the period you chose was used instead of the semester."));
            }
        }

        // 4. The period, and the one it is compared with.
        var month = new DateOnly(choices.Today.Year, choices.Today.Month, 1);
        var compare = draft.Compare || earlier is { Compare: true };
        if (scope.From is null && scope.To is null && (draft.CompareMonth || draft.Comprehensive && draft.Monthly))
        {
            scope = scope with { From = month, To = choices.Today };
            compare = true;
            notes.Add(Say("لم يُذكر شهر محدد، لذلك يغطي التقرير الشهر الحالي ويقارنه بالشهر السابق.", "No month was named, so the report covers the current month and compares it with the month before."));
        }
        // Named days to compare with stand before the period, or they are no comparison.
        var against = draft.Against ?? earlier?.Against;
        if (against is not null && (against.From > against.To || against.To >= scope.From)) against = null;
        // Places that are compared with each other need no period. Without a word about one, there is nothing to ask.
        if (compare && scope.From is null && scope.To is null && earlier is null && against is null && new[] { scope.Grades, scope.Sections, scope.Subjects }.Any(places => places.Count > 1)) compare = false;
        // "Since October": the period ends today.
        if (compare && scope.From is not null && scope.To is null) scope = scope with { To = choices.Today < choices.End ? choices.Today : choices.End };
        if (compare && (scope.From is null || scope.To is null))
        {
            (DateOnly From, DateOnly To)? dates = answers.GetValueOrDefault("period") switch { "month" => (month, choices.Today), "days30" => (choices.Today.AddDays(-29), choices.Today), "week" => (choices.Today.AddDays(-6), choices.Today), _ => null };
            if (dates is null)
                return Ask("period", Say("ما الفترة التي تريد مقارنتها بالفترة السابقة لها؟", "Which period should be compared with the one before it?"),
                    [new("month", Say("هذا الشهر", "This month")), new("days30", Say("آخر ٣٠ يومًا", "The last 30 days")), new("week", Say("آخر ٧ أيام", "The last 7 days"))]);
            scope = scope with { From = dates.Value.From, To = dates.Value.To };
        }
        if (scope.From > scope.To) return Refuse(Say("تاريخ البداية بعد تاريخ النهاية.", "The first date is after the last date."));
        if (scope.From > choices.End || scope.To < choices.Start)
            return Refuse(Say($"الفترة المطلوبة خارج السنة الدراسية المختارة{Range(choices.Start, choices.End)}. اختر سنة أو فترة أخرى.", $"The requested period is outside the chosen academic year{Range(choices.Start, choices.End)}. Choose another year or period."));
        if (scope.From > choices.Today) return Refuse(Say("الفترة المطلوبة لم تبدأ بعد، فلا توجد بيانات عنها.", "The requested period has not started yet, so there is no data about it."));

        // 5. Combinations that would be empty or misleading are named, never hidden.
        if (scope.Teacher is not null && blocks.Any(b => b.Metrics.Any(m => SmartMetrics.Of(m).Source == SmartSource.Activity)))
        {
            blocks = blocks.Select(b => b with { Metrics = b.Metrics.Where(m => SmartMetrics.Of(m).Source != SmartSource.Activity).ToList() }).Where(b => b.Metrics.Count > 0 || b.Library is not null).ToList();
            notes.Add(Say("نشاط الطلبة لا يُسجل لمعلم بعينه، لذلك لا يظهر عند اختيار معلم.", "Student activity is not recorded for one teacher, so it is left out when a teacher is chosen."));
            if (blocks.Count == 0) return Refuse(notes[^1]);
        }
        if (scope.Students.Count > 0 && blocks.Any(b => b.Metrics.Any(OfTeachers)))
        {
            blocks = blocks.Select(b => b with { Metrics = b.Metrics.Where(m => !OfTeachers(m)).ToList() }).Where(b => b.Metrics.Count > 0 || b.Library is not null).ToList();
            notes.Add(Say("المحتوى المنشور والواجبات المنشورة لا تخص طالبًا بعينه، لذلك لا تظهر عند اختيار طالب.", "Published content and assignments do not belong to one student, so they are left out when a student is chosen."));
            if (blocks.Count == 0) return Refuse(notes[^1]);
        }
        // The model names what is missing itself. Without it the fixed list of things ORBIT does not record does.
        var missing = draft.Missing.ToList();
        if (SmartRequestReader.Unsaid(draft) is { Count: > 0 } unsaid) missing.Add(Say($"لا تسجل أوربت هذه البيانات، فلم تدخل في التقرير: {string.Join("، ", unsaid)}.", $"ORBIT does not record this data, so it is not in the report: {string.Join(", ", unsaid)}."));
        if (draft.RulesOnly) notes.Add(ByRules);
        if (draft.Unseen.Count > 0) notes.Add(Unseen(draft));
        else if (draft.Unknown.Count > 0) notes.Add(Say($"كلمات من الطلب لم تُستخدم: {string.Join("، ", draft.Unknown.Distinct().Take(8))}.", $"Words of the request that were not used: {string.Join(", ", draft.Unknown.Distinct().Take(8))}."));
        return new(new SmartSpec(blocks, scope with { School = request.School ?? earlier?.Scope.School, Year = choices.Year }, compare, draft.Comprehensive || earlier is { Comprehensive: true } && !topic) { Notes = notes, Audience = choices.Audience, Planned = draft.Planned, Missing = missing, Against = compare ? against : null, Evidence = draft.Evidence });
    }

    private static bool OfTeachers(SmartMetric metric) => metric is SmartMetric.Content or SmartMetric.Assignments;

    /// <summary>For the limitations of a report whose request no model read.</summary>
    internal static string ByRules => Say("قُرئ الطلب بقواعد ثابتة لأن الذكاء الاصطناعي لم يقرأه، وقد لا تغطي كل ما قصدته. راجع عناوين الجداول وخيارات التقرير.",
        "The request was read by fixed rules, because no AI read it. They may not cover everything you meant, so check the titles of the tables and the filters.");

    /// <summary>Words that could be a name and were kept from a model outside ORBIT. The reader can write them in another way.</summary>
    internal static string Unseen(SmartDraft draft) => Say($"لم تُرسل هذه الكلمات إلى الذكاء الاصطناعي حمايةً للخصوصية، لأنها قد تكون أسماء: {string.Join("، ", draft.Unseen.Distinct().Take(8))}. إن كانت مهمة للطلب فاكتبها بكلمات أخرى.",
        $"To protect privacy these words were not sent to the AI, because they could be names: {string.Join(", ", draft.Unseen.Distinct().Take(8))}. If they matter for the request, write them in other words.");

    /// <summary>
    /// The request is about somebody or something this person may not see. Then no model is asked. The other reasons of <see cref="Barred"/> are found by a list of words,
    /// so there a model may still see that the request also asks for something ORBIT has.
    /// </summary>
    public static bool Denied(SmartDraft draft, SmartChoices choices) => choices.Audience != ReportAudience.Admin && (draft.OtherSchool || draft.UnknownPlaces.Count > 0 || choices.Audience == ReportAudience.Teacher && draft.NamesTeachers);

    /// <summary>The reason why this request gets no report, whatever it wants to measure. No answer of a model changes it, except that it can name data ORBIT does have.</summary>
    public static string? Barred(SmartDraft draft, SmartChoices choices)
    {
        if (choices.Audience == ReportAudience.Admin) return null;   // an admin may see every school
        if (choices.Audience == ReportAudience.Teacher && (draft.OtherSchool || draft.NamesTeachers)) return Say("تتضمن تقاريرك الشعب والمواد المسندة إليك فقط. لا يمكن عرض بيانات معلم آخر أو مدرسة أخرى.", "Your reports cover only the classes and subjects assigned to you. Data of another teacher or school cannot be shown.");
        if (draft.OtherSchool) return Say("تتضمن التقارير الذكية بيانات مدرستك فقط. لا يمكن عرض بيانات مدرسة أخرى.", "AI Reports cover your own school only. Data of another school cannot be shown.");
        if (draft.UnknownPlaces.Count > 0)
            return Say($"لا يوجد {string.Join("، ", draft.UnknownPlaces)} في السنة الدراسية المختارة. الصفوف المتاحة: {string.Join("، ", choices.Grades.Select(g => g.Name))}.",
                $"{string.Join(", ", draft.UnknownPlaces)} does not exist in the chosen academic year. Available grades: {string.Join(", ", choices.Grades.Select(g => g.Name))}.");
        if (draft.Unrecorded.Count > 0 && draft.Blocks.Count == 0 && !draft.Comprehensive)
            return Say($"لا تسجل أوربت هذا النوع من البيانات: {string.Join("، ", draft.Unrecorded)}. لذلك لا يمكن إعداد تقرير عنه.", $"ORBIT does not record this kind of data: {string.Join(", ", draft.Unrecorded)}. A report about it is therefore not possible.");
        return null;
    }

    private static SmartPlan Refuse(string problem) => new(null, null, problem);
    private static SmartPlan Ask(string key, string question, IEnumerable<SmartOption> options) => new(null, new(key, question, options.ToList()));
    private static string Range(DateOnly from, DateOnly to) => $" ({ReportExport.Text(from, ReportValueKind.Date)} – {ReportExport.Text(to, ReportValueKind.Date)})";

    private static SmartMetric? Chosen(IReadOnlyDictionary<string, string> answers) =>
        answers.TryGetValue("metric", out var value) && Enum.TryParse<SmartMetric>(value, out var metric) && Enum.IsDefined(metric) ? metric : null;

    private static SmartPlan AskMetric(SmartGroup rows, SmartOrder order) => Ask("metric",
        order == SmartOrder.Lowest ? Say($"بحسب أي مقياس نرتب {SmartMetrics.GroupNames(rows).Ar} من الأدنى؟", $"By which measure should the lowest {SmartMetrics.GroupNames(rows).En} be found?")
            : Say($"بحسب أي مقياس نقارن {SmartMetrics.GroupNames(rows).Ar}؟", $"By which measure should the {SmartMetrics.GroupNames(rows).En} be compared?"),
        SmartMetrics.All.Where(m => m.Groups.Contains(rows) && m.Metric != SmartMetric.Missing).Select(m => new SmartOption(m.Metric.ToString(), Say(m.Name.Ar, m.Name.En))));

    /// <summary>The whole school, or all classes of one teacher: each table answers another question.</summary>
    private static List<SmartBlock> Whole(bool own) =>
    [
        new(SmartGroup.Section, [SmartMetric.SubmissionRate, SmartMetric.ActiveRate, SmartMetric.Completion]),
        new(SmartGroup.Subject, [SmartMetric.SubmissionRate, SmartMetric.Evaluation, SmartMetric.AssessmentAverage]),
        own ? new(SmartGroup.Month, [SmartMetric.Content, SmartMetric.Assignments]) : new(SmartGroup.Teacher, [SmartMetric.Content, SmartMetric.SubmissionRate], SmartOrder.Highest, 10),
        new(SmartGroup.Student, [SmartMetric.SubmissionRate, SmartMetric.Missing, SmartMetric.LateRate], SmartOrder.Lowest, 20, SmartOnly.FollowUp)
    ];

    // ---- Which records -----------------------------------------------------------------------------------------------------------------------

    internal static (SmartScope Scope, SmartClarification? Question) Scope(SmartDraft d, SmartReportRequest q, SmartChoices c, IReadOnlyDictionary<string, string> answers)
    {
        SmartClarification? question = null;
        // Returns whether the words win. Without an answer the person is asked, and nothing is chosen for them.
        bool Words(string key, string words, string filter)
        {
            var answer = answers.GetValueOrDefault("conflict-" + key);
            if (answer is not ("text" or "filter"))
                question ??= new("conflict-" + key, Say("النص والخيارات المحددة مختلفان. أيهما نستخدم؟", "Your text and the selected filters differ. Which one should be used?"),
                    [new("text", Say("ما كتبته: ", "What you wrote: ") + words), new("filter", Say("الخيار المحدد: ", "The selected filter: ") + filter)]);
            return answer != "filter";
        }
        string Names(IEnumerable<Guid> ids) => string.Join(Say("، ", ", "), ids.Select(id => c.Grades.FirstOrDefault(g => g.Id == id)?.Name ?? c.Sections.FirstOrDefault(s => s.Id == id)?.Label ?? c.Subjects.Concat(c.Teachers).FirstOrDefault(s => s.Id == id)?.Label).OfType<string>());
        List<Guid> One(string key, List<Guid> words, Guid? filter) => filter is not { } id ? words : words.Count == 0 || words is [var only] && only == id || !Words(key, Names(words), Names([id])) ? [id] : words;

        var (grade, section) = (q.Grade, q.Section);
        var sections = One("section", d.Sections, section);
        // A section already says its grade, so the grade is only compared when it does not fit.
        var grades = d.Grades;
        if (d.Sections.Count > 0 && grade is { } wanted && c.Sections.Where(s => d.Sections.Contains(s.Id)).Any(s => s.Grade != wanted)) { if (!Words("grade", Names(d.Sections), Names([wanted]))) (grades, sections) = ([wanted], []); }
        else if (d.Sections.Count == 0 && section is { } chosen && d.Grades.Count > 0 && c.Sections.First(s => s.Id == chosen).Grade is var its && !d.Grades.Contains(its)) { if (Words("grade", Names(d.Grades), Names([chosen]))) sections = []; }
        else if (d.Sections.Count == 0 && section is null) grades = One("grade", d.Grades, grade);
        if (sections.Count > 0) grades = [];

        var (from, to) = (d.From, d.To);
        if (q.From is not null || q.To is not null)
        {
            static string Dates(DateOnly? a, DateOnly? b) => $"{(a is { } x ? ReportExport.Text(x, ReportValueKind.Date) : "…")} – {(b is { } y ? ReportExport.Text(y, ReportValueKind.Date) : "…")}";
            var same = (from, to) == (q.From, q.To);
            if (from is null && to is null || same || !Words("dates", Dates(from, to), Dates(q.From, q.To))) (from, to) = (q.From, q.To);
        }
        if (d.Semester is { } said && q.Semester is { } selected && said != selected && !Words("semester", said.ToString(), selected.ToString())) d.Semester = selected;
        Guid? teacher = d.Teachers.Count == 1 ? d.Teachers[0].Id : null;
        if (q.Teacher is { } picked)
        {
            if (d.Teachers.Any(t => t.Id == picked)) { teacher = picked; d.Teachers = [d.Teachers.First(t => t.Id == picked)]; }
            else if (d.Teachers.Count == 0 || !Words("teacher", string.Join(Say("، ", ", "), d.Teachers.Select(t => t.Label)), Names([picked]))) { teacher = picked; d.Teachers = []; }
        }
        return (new SmartScope { From = from, To = to, Grades = grades, Sections = sections, Subjects = One("subject", d.Subjects, q.Subject), Teacher = teacher }, question);
    }

    /// <summary>"Only Grade 7": what the change names replaces that part of the earlier scope, and the rest stays.</summary>
    internal static SmartScope Changed(SmartDraft d, SmartScope old, SmartChoices c)
    {
        var scope = old;
        if (d.Year is not null && d.Year != old.Year) scope = new SmartScope { School = old.School };   // the classes of one year do not exist in another
        if (d.Sections.Count > 0) scope = scope with { Sections = d.Sections, Grades = [] };
        else if (d.Grades.Count > 0) scope = scope with { Grades = d.Grades, Sections = [] };
        if (d.Subjects.Count > 0) scope = scope with { Subjects = d.Subjects };
        if (d.Teachers.Count == 1) scope = scope with { Teacher = d.Teachers[0].Id };
        if (d.Students.Count == 1) scope = scope with { Students = [d.Students[0].Id] };
        if (d.From is not null || d.To is not null) scope = scope with { From = d.From, To = d.To, Semester = null };
        return scope;
    }

    // ---- The change of an earlier report --------------------------------------------------------------------------------------------------------

    private static List<SmartBlock> Merge(SmartDraft d, SmartSpec earlier, IReadOnlyDictionary<string, string> answers, bool own)
    {
        var old = earlier.Blocks.ToList();
        if (d.Comprehensive) return Whole(own);
        // The metrics of the earlier report, for "compare sections" without a measure.
        List<SmartMetric> Same(SmartGroup rows) => old.SelectMany(b => b.Metrics).Distinct().Where(m => SmartMetrics.Fits(m, rows)).Take(4).ToList();
        if (d.Blocks.Count > 0)
        {
            var added = d.AssumedMetrics ? d.Blocks.Select(b => Same(b.Group) is { Count: > 0 } metrics ? b with { Metrics = metrics } : b).ToList() : d.Blocks;
            // The same rows and condition twice would be the same table: the new one takes its place.
            return d.Adds ? [.. old.Where(b => !added.Any(a => a.Group == b.Group && a.Only == b.Only && a.Library == b.Library)), .. added] : added;
        }
        if (d.NeedsMetric && Chosen(answers) is { } metric) return [new(d.GroupBy ?? old[0].Group, [metric], d.Order, d.Top)];
        if (d.GroupBy is { } group && old.All(b => b.Group != group))
        {
            var metrics = Same(group);
            var block = new SmartBlock(group, metrics.Count > 0 ? metrics : SmartMetrics.Usual(group), d.Order, d.Top);
            return d.Adds ? [.. old, block] : [block];
        }
        // "The five highest and lowest": another order of the tables that are there.
        if (d.Order != SmartOrder.None || d.Top is not null)
            return old.Select(b => b.Library is not null || d.GroupBy is { } only && b.Group != only ? b : b with { Order = d.Order != SmartOrder.None ? d.Order : b.Order == SmartOrder.None ? SmartOrder.Highest : b.Order, Top = d.Top ?? b.Top ?? 5 }).ToList();
        return d.HasScope || d.Compare ? old : [];
    }
}
