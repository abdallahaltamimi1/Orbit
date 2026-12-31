using System.Globalization;
using Orbit.Web.Data;
using static Orbit.Web.Data.ParticipationMetrics;

namespace Orbit.Web.Reports.Analysis.Smart;

/// <summary>A calculated table, with every row in <see cref="All"/>: "the highest" must be the highest of all rows, not only of the five that are shown.</summary>
/// <param name="Shareable">Every row is a group of enough people, so a model outside ORBIT may get the rows (without their names).</param>
public sealed record SmartCalculated(SmartBlock Block, SmartTable Table, IReadOnlyList<ReportRow> All, bool Shareable = false);

/// <summary>
/// All arithmetic of the AI reports. It is ordinary code with ordinary rules, so the same records always give the same figures; a model never calculates.
/// Nothing to divide by gives no value ("no data") and never 0%.
/// </summary>
public sealed class SmartReportCalculator(ReportContext c, SmartSpec spec, SmartChoices choices, SmartRecords now, SmartRecords? earlier, FollowUpOptions rule)
{
    private const int ChartRows = 15;
    /// <summary>A rate of fewer records than this is shown, with a note that it can change with a single one.</summary>
    internal const int SmallSample = 5;
    /// <summary>The key under which a row without a figure says why. No column shows it; the text and the notes of the table do.</summary>
    internal const string Why = "why";
    /// <summary>What would give a row its figure: "enroll", "publish", "submit", "evaluate" or "record". Empty when only time can.</summary>
    internal const string Step = "step";
    /// <summary>The share of the total, and the two numbers behind it.</summary>
    internal const string Share = "share";
    /// <summary>The days of the report and of the comparison, for a table that shows the assignments of both.</summary>
    internal SmartPeriods? Periods { get; init; }

    /// <summary>The records that belong to one row of a table.</summary>
    /// <param name="Active">The students behind the activities.</param>
    /// <param name="Open">How many of the assignments are not due yet.</param>
    private sealed record Slice(IReadOnlyList<WorkPart> Work, int? Assignments, IReadOnlyList<StudentInClass> Members, int Activities, int Active, IReadOnlyList<ContentItem> Content, IReadOnlyList<ExamPart> Exams, int Open = 0);
    /// <param name="Count">The parts of a rate: "6 of 13".</param>
    private readonly record struct Figure(decimal? Value, int? Count = null, int? Total = null);
    private sealed record Item(object Key, string Name, object? Order, StudentInClass? Student = null);

    // ---- One figure -------------------------------------------------------------------------------------------------------------------------------

    private static Figure Measure(SmartMetric metric, Slice s)
    {
        var work = Compliance.Sum(s.Work.Select(w => w.Work));
        static decimal? Mean(decimal points, int count) => count == 0 ? null : Math.Round(points / count, 1, MidpointRounding.AwayFromZero);
        switch (metric)
        {
            case SmartMetric.SubmissionRate: return new(work.SubmissionRate, work.Submitted, work.Expected);
            case SmartMetric.Missing: return new(work.Expected == 0 ? null : work.Expected - work.Submitted);
            case SmartMetric.LateRate: return new(work.LateRate, work.Late, work.Submitted);
            case SmartMetric.Evaluation: return new(Mean(s.Work.Sum(w => w.Points), s.Work.Sum(w => w.Released)), Total: s.Work.Sum(w => w.Released));
            case SmartMetric.Activities: return new(s.Activities);
            case SmartMetric.ActiveRate:
                var (active, students) = (Engagement.Count(s.Members.Where(m => m.Active)), Engagement.Count(s.Members));
                return new(Percent(active, students), active, students);
            case SmartMetric.Content: return new(s.Content.Count);
            case SmartMetric.Assignments: return new(s.Assignments);
            case SmartMetric.Completion:
                var (recorded, expected) = (s.Exams.Sum(e => e.Recorded), s.Exams.Sum(e => e.Expected));
                return new(Percent(recorded, expected), recorded, expected);
            default: return new(Mean(s.Exams.Sum(e => e.Points), s.Exams.Sum(e => e.Published)), Total: s.Exams.Sum(e => e.Published));
        }
    }

    // ---- How many people are behind a figure ------------------------------------------------------------------------------------------------------

    private readonly HashSet<string> inside = [];
    /// <summary>The keys of the facts that rest on very few students. They are shown on the page and never given to a model outside ORBIT.</summary>
    public IReadOnlySet<string> Inside => inside;

    /// <summary>
    /// Whether a figure rests on one to four students. The records count work and not people, so the largest single assignment or assessment is taken: at least so
    /// many students are behind the figure. Published content and assignments say nothing about a student.
    /// </summary>
    private static bool Few(SmartMetric metric, Slice s)
    {
        static int Most(IEnumerable<int> counts) => counts.DefaultIfEmpty(0).Max();
        var people = metric switch
        {
            SmartMetric.SubmissionRate or SmartMetric.Missing => Most(s.Work.Select(w => w.Work.Expected)),
            SmartMetric.LateRate => Most(s.Work.Select(w => w.Work.Submitted)),
            SmartMetric.Evaluation => Most(s.Work.Select(w => w.Released)),
            SmartMetric.Activities => s.Active,
            SmartMetric.ActiveRate => Engagement.Count(s.Members),
            SmartMetric.Completion => Most(s.Exams.Select(e => e.Expected)),
            SmartMetric.AssessmentAverage => Most(s.Exams.Select(e => e.Published)),
            _ => 0
        };
        return SmartPrivacy.Small(people);
    }

    private static int ActiveStudents(IEnumerable<StudentInClass> members) => Engagement.Count(members.Where(m => m.Active));

    private static Slice Whole(SmartRecords r) => new(r.Work.Select(w => w.Part).ToList(), r.Work.Select(w => w.AssignmentId).Distinct().Count(), r.Members, r.Members.Sum(m => m.Submissions + m.Comments), ActiveStudents(r.Members), r.Content, r.Exams.Select(e => e.Part).ToList());

    /// <summary>The records of one row. Which column of a record says "this row" depends on what the rows are.</summary>
    private static Slice Of(SmartRecords r, SmartGroup group, object key)
    {
        if (group == SmartGroup.Student)
        {
            var student = (Guid)key;
            var members = r.Members.Where(m => m.Class.StudentId == student).ToList();
            return new(r.StudentWork.TryGetValue(student, out var own) ? [own] : [], null, members, members.Sum(m => m.Submissions + m.Comments), ActiveStudents(members), [], r.StudentExams.TryGetValue(student, out var marks) ? [marks] : []);
        }
        if (group == SmartGroup.Assignment)
        {
            var given = r.Work.Where(w => w.AssignmentId.Equals(key)).ToList();
            return new(given.Select(w => w.Part).ToList(), 1, [], 0, 0, [], [], given.All(w => w.Open) ? 1 : 0);
        }
        bool Day(DateOnly day) => group == SmartGroup.Month ? Month(day).Equals(key) : Week(day).Equals(key);
        bool time = group is SmartGroup.Month or SmartGroup.Week;
        var work = r.Work.Where(w => time ? Day(w.Published) : (group switch { SmartGroup.Section => w.SectionId, SmartGroup.Grade => w.GradeId, SmartGroup.Subject => w.SubjectId, _ => w.TeacherId ?? Guid.Empty }).Equals(key)).ToList();
        var classes = r.Members.Where(m => (group == SmartGroup.Section ? m.Class.SectionId : group == SmartGroup.Grade ? m.Class.GradeId : null) is { } id && id.Equals(key)).ToList();
        var done = r.Activities.Where(a => time ? Day(a.Day) : group == SmartGroup.Subject && a.SubjectId.Equals(key)).ToList();
        var byClass = !time && group != SmartGroup.Subject;
        var activities = byClass ? classes.Sum(m => m.Submissions + m.Comments) : done.Count;
        var active = byClass ? ActiveStudents(classes) : done.Select(a => a.StudentId).Distinct().Count();
        return new(work.Select(w => w.Part).ToList(), work.Select(w => w.AssignmentId).Distinct().Count(), classes, activities, active,
            r.Content.Where(x => time ? Day(x.Day) : group == SmartGroup.Teacher ? x.TeacherId.Equals(key) : x.SubjectId.Equals(key)).ToList(),
            r.Exams.Where(e => time ? Day(e.Day) : (group switch { SmartGroup.Section => e.SectionId, SmartGroup.Grade => e.GradeId, SmartGroup.Subject => e.SubjectId, _ => e.TeacherId }).Equals(key)).Select(e => e.Part).ToList(), work.Where(w => w.Open).Select(w => w.AssignmentId).Distinct().Count());
    }

    /// <summary>
    /// Why a row has no figure, in the words of the records: no students, nothing published, not due yet. It is known and not guessed, because every case is counted.
    /// A row without a figure is never a zero.
    /// </summary>
    private string Reason(SmartMetric metric, SmartGroup group, object key, Slice s)
    {
        var work = Compliance.Sum(s.Work.Select(w => w.Work));
        var empty = group == SmartGroup.Section && choices.Enrolled.GetValueOrDefault((Guid)key) == 0;
        switch (SmartMetrics.Of(metric).Source)
        {
            case SmartSource.Work when work.Expected > 0:
                // A submission that waits for its teacher is something else than a submission that never came.
                return metric != SmartMetric.Evaluation || work.Submitted == 0 ? c.T("لم تصل أي تسليمات", "no submissions were received")
                    : c.T($"لا توجد تقييمات منشورة للواجبات (تسليمات بانتظار تقييم منشور: {work.Submitted})", $"no released assignment evaluations ({work.Submitted} {(work.Submitted == 1 ? "submission waits" : "submissions wait")} for one)");
            case SmartSource.Work when group == SmartGroup.Student: return c.T("لم ينتهِ موعد أي واجب مطلوب", "no required assignment is past its deadline");
            case SmartSource.Work when s.Assignments is null or 0:
                return empty ? c.T("لا يوجد طلبة ولا واجبات منشورة", "no students and no published assignments") : c.T("لا توجد واجبات منشورة", "no published assignments");
            case SmartSource.Work when s.Open == s.Assignments: return group == SmartGroup.Assignment ? c.T("لم ينتهِ موعد التسليم بعد", "the deadline has not passed yet") : c.T("لم ينتهِ موعد أي واجب بعد", "no assignment is past its deadline yet");
            case SmartSource.Work when spec.Scope.Students.Count > 0: return c.T("لم يكن مطلوبًا من الطلبة المحددين", "not required of the chosen students");
            case SmartSource.Work: return group == SmartGroup.Assignment ? c.T("نُشر حين لم يكن في الشعبة طلبة مسجلون، فلا يُحسب", "it was published when no student was enrolled in the class, so it does not count")
                : c.T("لا توجد تسليمات مطلوبة انتهى موعدها، فالواجبات نُشرت قبل تسجيل الطلبة أو لم ينتهِ موعدها", "no submission is due: the assignments were published before students were enrolled, or are not due yet");
            case SmartSource.Assessments: return s.Exams.Count == 0 ? c.T("لا توجد تقييمات مدرسية مضى موعدها", "no school assessment has taken place") : c.T("لا توجد علامات منشورة", "no published marks");
            default: return c.T("لا يوجد طلبة", "no students");
        }
    }

    /// <summary>The step that would give the row a figure. It follows the same cases as <see cref="Reason"/>, so the advice fits what is really missing.</summary>
    private string Needs(SmartMetric metric, SmartGroup group, object key, Slice s)
    {
        var work = Compliance.Sum(s.Work.Select(w => w.Work));
        var empty = group == SmartGroup.Section && choices.Enrolled.GetValueOrDefault((Guid)key) == 0;
        return SmartMetrics.Of(metric).Source switch
        {
            SmartSource.Work when work.Expected > 0 => metric == SmartMetric.Evaluation && work.Submitted > 0 ? "evaluate" : "submit",
            SmartSource.Work or SmartSource.Activity when empty => "enroll",
            SmartSource.Work when s.Assignments is null or 0 => "publish",
            SmartSource.Assessments => s.Exams.Count == 0 ? "" : "record",
            _ => ""
        };
    }

    private static DateOnly Month(DateOnly day) => new(day.Year, day.Month, 1);
    /// <summary>The school week starts on Sunday.</summary>
    private static DateOnly Week(DateOnly day) => day.AddDays(-(int)day.DayOfWeek);

    // ---- The figures of the whole report -------------------------------------------------------------------------------------------------------------

    /// <summary>The two numbers behind each rate of <see cref="Facts"/>, such as 8 of 26.</summary>
    public IReadOnlyDictionary<string, (int Count, int Total)> Shares => shares;
    private readonly Dictionary<string, (int Count, int Total)> shares = [];
    /// <summary>How many records are behind each average and rate of <see cref="Facts"/>. It answers whether a figure can be relied on.</summary>
    public IReadOnlyDictionary<string, int> Records => records;
    private readonly Dictionary<string, int> records = [];

    public IReadOnlyList<ReportFact> Facts()
    {
        var wanted = spec.Blocks.Where(b => b.Library is null).SelectMany(b => b.Metrics).Distinct().ToList();
        if (wanted.Count == 0) return [];
        var (all, before) = (Whole(now), earlier is null ? null : Whole(earlier));
        var facts = new List<ReportFact>();
        if (now.Members.Count > 0) facts.Add(new("students", c.T("الطلبة ضمن النطاق", "Students in scope"), Engagement.Count(now.Members)));
        if (SmartPrivacy.Small(Engagement.Count(now.Members))) inside.Add("students");
        foreach (var metric in wanted.OrderBy(m => (int)m))
        {
            var info = SmartMetrics.Of(metric);
            var figure = Measure(metric, all);
            if (Few(metric, all) || before is not null && Few(metric, before)) inside.Add(info.Key);
            if (figure is { Count: { } count, Total: { } total } && total > 0) shares[info.Key] = (count, total);
            records[info.Key] = figure.Total ?? (metric == SmartMetric.Missing ? all.Work.Sum(w => w.Work.Expected) : (int)(figure.Value ?? 0));
            facts.Add(new(info.Key, c.T(info.Name.Ar, info.Name.En), figure.Value, info.Kind, Parts(figure), before is null ? null : Measure(metric, before).Value));
        }
        if (wanted.Contains(SmartMetric.Activities))
        {
            // What "activity" is made of, so that the number is never a mystery.
            facts.Add(new("submissions", c.T("منها تسليمات", "Of these: submissions"), now.Members.Sum(m => m.Submissions)));
            facts.Add(new("comments", c.T("منها تعليقات", "Of these: comments"), now.Members.Sum(m => m.Comments)));
            if (SmartPrivacy.Small(Engagement.Count(now.Members.Where(m => m.Submissions > 0)))) inside.Add("submissions");
            if (SmartPrivacy.Small(Engagement.Count(now.Members.Where(m => m.Comments > 0)))) inside.Add("comments");
        }
        return facts;
    }

    private string? Parts(Figure f) => f is { Count: { } count, Total: { } total } && total > 0 ? c.T($"{count} من {total}", $"{count} of {total}") : f is { Count: null, Total: > 0 and var results } ? c.T($"من {results} نتيجة", $"from {results} results") : null;

    // ---- One table ---------------------------------------------------------------------------------------------------------------------------------------

    public SmartCalculated Table(SmartBlock block, string id)
    {
        var notes = new List<string>();
        var infos = block.Metrics.Select(SmartMetrics.Of).ToList();
        var main = infos[0];
        // An assignment belongs to one period only: the day it was published. So the assignments of both periods are listed, and each says which one it belongs to.
        var both = earlier is not null && block.Group == SmartGroup.Assignment && Periods?.Before is not null;
        var compares = earlier is not null && block.Group is not (SmartGroup.Month or SmartGroup.Week or SmartGroup.Assignment);
        var shared = block.Share ? SmartMetrics.Shared(block) : null;
        var (total, counted) = (0m, new List<Dictionary<string, object?>>());
        var rows = new List<(ReportRow Row, decimal? Rank, decimal Second, object? Order)>();
        // One small group keeps all rows inside: the total minus the others would be that group (the rule of SmallGroupPrivacy).
        var shareable = block.Group is not (SmartGroup.Student or SmartGroup.Teacher);
        foreach (var (records, item) in Items(block, notes, now).Select(i => (now, i)).Concat(both ? Items(block, notes, earlier!).Select(i => (earlier!, i with { Order = "9" + i.Order })) : []))
        {
            var slice = Of(records, block.Group, item.Key);
            if (!Passes(block.Only, slice)) continue;
            var figures = infos.ToDictionary(i => i.Metric, i => Measure(i.Metric, slice));
            if (shared is { } adds) total += figures[adds].Value ?? 0;   // of all rows, also of those a condition leaves out below
            if (!SmartViews.Passes(block.Limit, figures[main.Metric].Value)) continue;
            shareable = shareable && !infos.Any(i => Few(i.Metric, slice));
            var values = new Dictionary<string, object?> { ["name"] = item.Name, ["nameOrder"] = item.Order };
            foreach (var info in infos.Where(i => figures[i.Metric].Value is null))
            {
                values[Why + info.Key] = Reason(info.Metric, block.Group, item.Key, slice);
                values[Step + info.Key] = Needs(info.Metric, block.Group, item.Key, slice);
            }
            if (figures[main.Metric].Value is null) values[Why] = values[Why + main.Key];
            if (shared is { } part && figures[part].Value is { } amount) values[Share + "Count"] = (int)amount;
            counted.Add(values);
            if (block.Group == SmartGroup.Assignment)
            {
                var given = records.Work.Where(w => w.AssignmentId.Equals(item.Key)).ToList();
                values["class"] = string.Join(c.T("، ", ", "), choices.Sections.Where(s => given.Any(w => w.SectionId == s.Id)).Select(s => s.Label));
                values["due"] = given[0].Due;
                if (both) values["period"] = records == now ? SmartStory.Days(c, Periods!.From ?? choices.Start, Periods.To) : SmartStory.Days(c, Periods!.Before!.Value.From, Periods.Before.Value.To);
            }
            if (item.Student is { } student) { values["class"] = student.Class.Grade is null ? c.T("بلا شعبة", "Not placed") : $"{student.Class.Grade} {student.Class.Section}"; values["code"] = student.Class.Code; }
            foreach (var info in infos)
            {
                var figure = figures[info.Metric];
                values[info.Key] = figure.Value;
                values[info.Key + "Count"] = figure.Count;
                values[info.Key + "Total"] = figure.Total;
            }
            foreach (var (key, value) in Components(block, slice)) values[key] = value;
            if (compares)
            {
                var old = Of(earlier!, block.Group, item.Key);
                var before = Measure(main.Metric, old).Value;
                values["before"] = before;
                values["change"] = figures[main.Metric].Value - before;
                foreach (var info in infos.Skip(1)) values["before-" + info.Key] = Measure(info.Metric, old).Value;
            }
            if (block.Only == SmartOnly.FollowUp) values["signs"] = Signs(slice);
            // Equal rates are ordered by how much work stands behind them, so that 1 of 1 does not come before 40 of 40.
            rows.Add((new ReportRow(values, item.Student is { } person ? Address(person.Class) : null), figures[main.Metric].Value, figures[main.Metric].Total ?? 0, item.Order));
        }

        if (shared is { } metric)
        {
            foreach (var values in counted.Where(v => v.ContainsKey(Share + "Count"))) (values[Share + "Total"], values[Share]) = ((int)total, Percent((int)values[Share + "Count"]!, (int)total));
            if (total > 0 && Measure(metric, Whole(now)).Value is { } whole && whole != total) notes.Add(c.T($"النصيب محسوب من مجموع الصفوف ({total:0}).", $"The shares are parts of the sum of the rows ({total:0})."));
        }
        var time = block.Group is SmartGroup.Month or SmartGroup.Week;
        var ordered = time || block.Order == SmartOrder.None ? rows.OrderBy(r => r.Order, Comparer<object?>.Create(Compare)).ToList()
            : block.Order == SmartOrder.Lowest ? rows.OrderBy(r => r.Rank is null).ThenBy(r => r.Rank).ThenByDescending(r => r.Second).ThenBy(r => r.Order, Comparer<object?>.Create(Compare)).ToList()
            : rows.OrderBy(r => r.Rank is null).ThenByDescending(r => r.Rank).ThenByDescending(r => r.Second).ThenBy(r => r.Order, Comparer<object?>.Create(Compare)).ToList();
        var ranked = ordered.Where(r => r.Rank is not null).ToList();
        var shown = ordered;
        if (block.Top is { } top && !time)
        {
            shown = block.Order == SmartOrder.Both ? (ranked.Count <= top * 2 ? ranked : [.. ranked.Take(top), .. ranked.TakeLast(top)]) : ordered.Take(top).ToList();
            if (block.Order != SmartOrder.Both && ranked.Count > top && ranked[top - 1].Rank == ranked[top].Rank)
                notes.Add(c.T("بعد آخر صف معروض توجد صفوف أخرى لها القيمة نفسها.", "Rows after the last one shown have the same value."));
        }
        // "The most active" must not list somebody without any activity.
        if (block.Order == SmartOrder.Highest && main.Kind == ReportValueKind.Number && shown.Any(r => r.Rank is null or 0) && shown.Any(r => r.Rank > 0)) shown = shown.Where(r => r.Rank > 0).ToList();
        if (rows.Count > 0 && ranked.Count == 0) notes.Add(c.T($"لا توجد بيانات كافية لحساب {main.Name.Ar} في هذه الفترة. هذا لا يعني صفرًا.", $"There is not enough data for \"{main.Name.En}\" in this period. That does not mean zero."));
        var blank = rows.Where(r => r.Rank is null).ToList();
        // A person is not named for having no records, and a long list helps nobody.
        if (!time && blank.Count is > 0 and <= 5 && block.Group is not (SmartGroup.Student or SmartGroup.Teacher or SmartGroup.School))
            notes.Add(c.T("بلا بيانات لهذا المقياس: ", "No data for this measure: ") + string.Join(c.T("؛ ", "; "), blank.Select(r => $"{r.Row.Values["name"]} ({r.Row.Values[Why]})")) + ".");
        else if (blank.Count > 0 && ranked.Count > 0) notes.Add(c.T($"{blank.Count} من الصفوف بلا بيانات لهذا المقياس.", $"{blank.Count} rows have no data for this measure."));
        if (main.Kind == ReportValueKind.Percent && shown.Count(r => r.Rank is not null && r.Second is > 0 and < SmallSample) is > 0 and var small)
            notes.Add(c.T($"{small} من النسب المعروضة محسوبة من أقل من {SmallSample} سجلات، فقد تتغير كثيرًا بسجل واحد.", $"{small} of the rates shown rest on fewer than {SmallSample} records, so a single record can change them a lot."));

        // A teacher who misses an assignment in the figures should read why it is not counted.
        if (main.Source == SmartSource.Work && block.Group is SmartGroup.Section or SmartGroup.Grade or SmartGroup.Subject && spec.Scope.Students.Count == 0 && spec.Blocks.All(b => b.Group != SmartGroup.Assignment)
            && now.Work.GroupBy(w => w.AssignmentId).Where(g => g.All(w => !w.Open && w.Part.Work.Expected == 0)).Select(g => g.First().Title).ToList() is { Count: > 0 } left)
            notes.Add(c.T($"لا تُحسب واجبات عددها {left.Count}، لأنها نُشرت حين لم يكن في شعبها طلبة مسجلون: ", $"{left.Count} {(left.Count == 1 ? "assignment is" : "assignments are")} not counted, published when no student was enrolled in the class: ") + string.Join(c.T("، ", ", "), left.Take(3).Select(t => c.T($"«{t}»", $"“{t}”"))) + (left.Count > 3 ? " …" : "."));

        var columns = Columns(block, infos, compares, both);
        var title = Title(block, main) + SmartViews.Limited(c, block.Limit);
        return new(block, new SmartTable(id, title, columns, shown.Select(r => r.Row).ToList(), Charts(block, id, title, infos, shown.Select(r => r.Row).ToList(), compares), notes, main.Key, rows.Count), ordered.Select(r => r.Row).ToList(), shareable);
    }

    /// <summary>The page of one student: the record of the school for a manager, the student report for the teacher of the class.</summary>
    private string Address(Membership student) => c.Teacher is null ? $"/schools/{c.SchoolId}/academic-years/{c.Year!.Id}/roster/{student.EnrollmentId}"
        : $"/teacher/reports/{StudentReport.ReportKey}?school={c.SchoolId}&year={c.Year!.Id}&student={student.StudentId}";

    private static int Compare(object? a, object? b) => (a, b) switch
    {
        (null, null) => 0, (null, _) => 1, (_, null) => -1, (DateOnly x, DateOnly y) => x.CompareTo(y), _ => string.Compare(a.ToString(), b.ToString(), CultureInfo.CurrentUICulture, CompareOptions.IgnoreCase)
    };

    /// <summary>The rows a table must have, also those without any record: a teacher who published nothing belongs to "who published least".</summary>
    private IEnumerable<Item> Items(SmartBlock block, List<string> notes, SmartRecords records)
    {
        switch (block.Group)
        {
            case SmartGroup.Student:
                var students = now.Members.GroupBy(m => m.Class.StudentId).Select(g => g.OrderBy(m => m.Class.Start).Last()).ToList();
                // Somebody who left cannot be followed up or praised, but the work of that time stays in the totals.
                var here = students.Where(m => m.Class.Status is "Enrolled" or "Completed").ToList();
                if (students.Count > here.Count) notes.Add(c.T($"{students.Count - here.Count} من الطلبة غادروا المدرسة: لا يظهرون في القائمة، ويبقى عملهم ضمن المجموع.", $"{students.Count - here.Count} students have left the school: they are not listed, and their work stays in the totals."));
                return here.Select(m => new Item(m.Class.StudentId, m.Class.Name, $"{m.Class.Name} {m.Class.Code}", m));
            case SmartGroup.Section:
                return choices.Sections.Where(s => (spec.Scope.Sections.Count == 0 || spec.Scope.Sections.Contains(s.Id)) && (spec.Scope.Grades.Count == 0 || spec.Scope.Grades.Contains(s.Grade)) && (spec.Scope.Teacher is null || now.Teaching.Any(t => t.SectionId == s.Id)))
                    .Select((s, i) => new Item(s.Id, s.Label, $"{i:0000}"));
            case SmartGroup.Grade:
                var chosen = choices.Sections.Where(s => spec.Scope.Sections.Contains(s.Id)).Select(s => s.Grade).ToHashSet();
                return choices.Grades.Where(g => (spec.Scope.Grades.Count == 0 || spec.Scope.Grades.Contains(g.Id)) && (chosen.Count == 0 || chosen.Contains(g.Id)) && (spec.Scope.Teacher is null || now.Teaching.Any(t => t.GradeId == g.Id)))
                    .Select((g, i) => new Item(g.Id, g.Name, $"{i:0000}"));
            case SmartGroup.Subject:
                var subjects = now.Teaching.Select(t => t.SubjectId).Concat(now.Work.Select(w => w.SubjectId)).Concat(now.Content.Select(x => x.SubjectId)).Concat(now.Exams.Select(e => e.SubjectId)).ToHashSet();
                return choices.Subjects.Where(s => subjects.Contains(s.Id)).Select(s => new Item(s.Id, s.Label, s.Label));
            case SmartGroup.Teacher:
                var teachers = now.Teaching.Select(t => t.TeacherId).Concat(now.Content.Select(x => x.TeacherId)).Concat(now.Work.Select(w => w.TeacherId ?? Guid.Empty)).ToHashSet();
                // Two teachers can have the same name; then a number tells them apart.
                return choices.Teachers.Where(t => teachers.Contains(t.Id)).GroupBy(t => t.Label).SelectMany(g => g.Select((t, i) => new Item(t.Id, g.Count() > 1 ? $"{t.Label} ({i + 1})" : t.Label, $"{t.Label} {i}")));
            case SmartGroup.Assignment:
                // Two assignments can have the same title; then a number tells them apart. The newest one stands first.
                return records.Work.DistinctBy(w => w.AssignmentId).OrderByDescending(w => w.Published).ThenBy(w => w.Title, StringComparer.CurrentCulture).ThenBy(w => w.AssignmentId).GroupBy(w => w.Title.Trim())
                    .SelectMany(g => g.Select((w, i) => (Work: w, Name: g.Count() > 1 ? $"{g.Key} ({i + 1})" : g.Key))).OrderByDescending(x => x.Work.Published).ThenBy(x => x.Name, StringComparer.CurrentCulture)
                    .Select((x, i) => new Item(x.Work.AssignmentId, x.Name, $"{i:0000}")).ToList();
            case SmartGroup.Month or SmartGroup.Week:
                var month = block.Group == SmartGroup.Month;
                var (first, last) = (spec.Scope.From is { } from && from > choices.Start ? from : choices.Start, new[] { spec.Scope.To ?? choices.End, choices.End, choices.Today }.Min());
                var days = new List<Item>();
                // Every month of the period, also an empty one: a gap in a line would hide it.
                for (var day = month ? Month(first) : Week(first); day <= last && days.Count < 60; day = month ? day.AddMonths(1) : day.AddDays(7))
                    days.Add(new(day, month ? day.ToString("MM/yyyy", CultureInfo.InvariantCulture) : ReportExport.Text(day, ReportValueKind.Date), day));
                return days;
            default:
                return [new Item(Guid.Empty, choices.School, "")];
        }
    }

    private bool Passes(SmartOnly only, Slice slice)
    {
        if (only == SmartOnly.All) return true;
        var work = Compliance.Sum(slice.Work.Select(w => w.Work));
        return only switch { SmartOnly.Missing => work.Expected > work.Submitted, SmartOnly.RepeatedMissing => work.Expected - work.Submitted >= 2, _ => Low(work) || Late(work) };
    }

    // The follow-up rule of the report assistant (Orbit:Reports:Analysis:FollowUp), so both list the same students.
    private bool Low(Compliance w) => w.Expected >= rule.MinimumAssignments && w.SubmissionRate < rule.SubmissionRateBelow;
    private bool Late(Compliance w) => w.Submitted >= rule.MinimumAssignments && w.LateRate >= rule.LateRateFrom;

    private string Signs(Slice slice)
    {
        var w = Compliance.Sum(slice.Work.Select(x => x.Work));
        return string.Join(c.T("؛ ", "; "), new[] { Low(w) ? c.T($"سلّم {w.Submitted} من {w.Expected}", $"submitted {w.Submitted} of {w.Expected}") : null, Late(w) ? c.T($"{w.Late} من {w.Submitted} متأخرة", $"{w.Late} of {w.Submitted} late") : null }.OfType<string>());
    }

    // ---- Columns, charts and words ----------------------------------------------------------------------------------------------------------------------------

    /// <summary>The parts of a count that has several kinds in it.</summary>
    private static IEnumerable<(string Key, object? Value)> Components(SmartBlock block, Slice slice)
    {
        if (block.Metrics.Contains(SmartMetric.Activities) && block.Group is SmartGroup.Student or SmartGroup.Section or SmartGroup.Grade)
            return [("submissions", slice.Members.Sum(m => m.Submissions)), ("comments", slice.Members.Sum(m => m.Comments))];
        if (block.Metrics.Contains(SmartMetric.Content))
            return new[] { "Assignment", "Plan", "Lesson", "Post" }.Select(kind => (kind, (object?)slice.Content.Count(x => x.Kind == kind)));
        return [];
    }

    private List<ReportColumn> Columns(SmartBlock block, List<SmartMetricInfo> infos, bool compares, bool both)
    {
        var name = SmartMetrics.GroupName(block.Group);
        var columns = new List<ReportColumn> { new("name", c.T(name.Ar, name.En), block.Group is SmartGroup.Student or SmartGroup.Teacher ? ReportValueKind.Person : ReportValueKind.Text, SortBy: "nameOrder") };
        if (block.Group == SmartGroup.Student) columns.AddRange([new("class", c.T("الشعبة", "Class")), new("code", c.T("الرمز", "Code"))]);
        if (block.Group == SmartGroup.Assignment) columns.AddRange([new("class", c.T("الشعبة", "Class")), new("due", c.T("موعد التسليم", "Deadline"), ReportValueKind.Date)]);
        if (both) columns.Add(new("period", c.T("الفترة", "Period")));
        foreach (var info in infos)
        {
            var rate = info.Metric is SmartMetric.SubmissionRate or SmartMetric.LateRate or SmartMetric.ActiveRate or SmartMetric.Completion;
            columns.Add(new(info.Key, c.T(info.Name.Ar, info.Name.En), info.Kind, CountColumn: rate ? info.Key + "Count" : null, TotalColumn: rate ? info.Key + "Total" : null));
            if (info == infos[0] && compares)
                columns.AddRange([new("before", c.T("الفترة السابقة", "Period before"), info.Kind), new("change", info.Kind == ReportValueKind.Percent ? c.T("التغير (نقاط مئوية)", "Change (percentage points)") : c.T("التغير", "Change"), ReportValueKind.Number)]);
            else if (compares) columns.Add(new("before-" + info.Key, c.T($"{info.Name.Ar}: الفترة السابقة", $"{info.Name.En}: period before"), info.Kind));
            if (block.Share && info.Metric == SmartMetrics.Shared(block)) columns.Add(new(Share, c.T("النصيب من المجموع", "Share of the total"), ReportValueKind.Percent, CountColumn: Share + "Count", TotalColumn: Share + "Total"));
            if (info.Metric == SmartMetric.Activities && block.Group is SmartGroup.Student or SmartGroup.Section or SmartGroup.Grade)
                columns.AddRange([new("submissions", c.T("تسليمات", "Submissions"), ReportValueKind.Number), new("comments", c.T("تعليقات", "Comments"), ReportValueKind.Number)]);
            if (info.Metric == SmartMetric.Content)
                columns.AddRange([new("Assignment", c.T("واجبات", "Assignments"), ReportValueKind.Number), new("Plan", c.T("خطط دروس", "Lesson plans"), ReportValueKind.Number), new("Lesson", c.T("دروس القنوات", "Channel lessons"), ReportValueKind.Number), new("Post", c.T("منشورات", "Posts"), ReportValueKind.Number)]);
        }
        if (block.Only == SmartOnly.FollowUp) columns.Add(new("signs", c.T("سبب الإدراج", "Why listed")));
        return columns;
    }

    private IReadOnlyList<ReportChart> Charts(SmartBlock block, string id, string title, List<SmartMetricInfo> infos, IReadOnlyList<ReportRow> rows, bool compares)
    {
        // One bar is not a comparison, and a list of names with signs is read as a table.
        if (rows.Count < 2 || block.Only == SmartOnly.FollowUp || rows.Count > ChartRows && block.Group is not (SmartGroup.Month or SmartGroup.Week)) return [];
        var (main, group) = (infos[0], SmartMetrics.GroupName(block.Group));
        if (rows.All(r => r.Values[main.Key] is null)) return [];
        static decimal? Number(object? value) => ReportFigures.Number(value);
        var names = rows.Select(r => (string)r.Values["name"]!).ToList();
        var unit = main.Kind == ReportValueKind.Percent ? "%" : "";
        var line = block.Group is SmartGroup.Month or SmartGroup.Week;
        ReportSeries Series(SmartMetricInfo i) => new(c.T(i.Name.Ar, i.Name.En), rows.Select(r => Number(r.Values[i.Key])).ToList());
        List<ReportSeries> series;
        if (compares) series = [new(c.T("الفترة المختارة", "Chosen period"), rows.Select(r => Number(r.Values[main.Key])).ToList()), new(c.T("الفترة السابقة", "Period before"), rows.Select(r => Number(r.Values["before"])).ToList())];
        // Two rates share one scale; a rate and a count do not.
        else series = infos.Where(i => i.Kind == main.Kind).Take(2).Select(Series).Where(s => s.Values.Any(v => v is not null)).ToList();
        return [new ReportChart(id + "-chart", title, line ? "line" : "bar", c.T(group.Ar, group.En), c.T(main.Name.Ar, main.Name.En), unit, names, series)];
    }

    private string Title(SmartBlock block, SmartMetricInfo main)
    {
        var (names, one) = (SmartMetrics.GroupNames(block.Group), SmartMetrics.GroupName(block.Group));
        if (block.Only == SmartOnly.FollowUp) return c.T("طلبة يحتاجون متابعة أكاديمية", "Students to follow up");
        if (block.Only == SmartOnly.RepeatedMissing) return c.T("طلبة لديهم تسليمات ناقصة متكررة", "Students with repeated missing submissions");
        if (block.Only == SmartOnly.Missing) return c.T("طلبة لديهم تسليمات ناقصة", "Students with missing submissions");
        if (block.Order == SmartOrder.Both) return c.T($"الأعلى والأدنى بين {names.Ar}: {main.Name.Ar}", $"Highest and lowest {names.En}: {main.Name.En.ToLowerInvariant()}");
        if (block.Order == SmartOrder.Highest) return c.T($"الأعلى بين {names.Ar}: {main.Name.Ar}", $"Highest {names.En}: {main.Name.En.ToLowerInvariant()}");
        if (block.Order == SmartOrder.Lowest) return c.T($"الأدنى بين {names.Ar}: {main.Name.Ar}", $"Lowest {names.En}: {main.Name.En.ToLowerInvariant()}");
        return c.T($"{main.Name.Ar} حسب {one.Ar}", $"{main.Name.En} by {one.En.ToLowerInvariant()}");
    }
}
