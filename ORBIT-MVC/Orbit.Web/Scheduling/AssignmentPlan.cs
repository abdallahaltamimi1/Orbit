using Google.OrTools.Sat;

namespace Orbit.Web.Scheduling;

/// <summary>Who teaches one subject in one class in a proposal. TeacherId null: nobody yet. Existing: the approved assignment that stands there now.</summary>
public sealed record AssignmentItem(Guid SectionId, Guid SubjectId, int Periods, Guid? TeacherId, bool Locked = false, Guid? Existing = null, Guid? ExistingTeacherId = null);

/// <summary>The workload of one teacher under a proposal. Limit null: the school has not set it.</summary>
public sealed record TeacherLoad(Guid TeacherId, string Name, int Assigned, int Before, int? Limit, int Classes)
{
    public int? Remaining => Limit is { } limit ? Math.Max(0, limit - Assigned) : null;
    public int Exceeded => Limit is { } limit ? Math.Max(0, Assigned - limit) : 0;
}

/// <summary>Shares out classes among teachers: which places are open, whether a proposal is allowed, and the solver that fills them.</summary>
public static class AssignmentPlan
{
    /// <summary>Every subject that these classes need, with the teacher who has it now.</summary>
    /// <param name="keepExisting">False: assignments that no timetable uses may get another teacher.</param>
    public static List<AssignmentItem> Start(SchoolFacts facts, IReadOnlyCollection<Guid> sections, bool keepExisting)
    {
        var current = facts.Assignments.Values.ToDictionary(a => (a.SectionId, a.SubjectId));
        return [.. facts.Needs.Values.Where(need => need.Periods > 0 && sections.Contains(need.SectionId))
            .OrderBy(need => facts.Sections[need.SectionId].Name, StringComparer.CurrentCulture).ThenBy(need => facts.Subjects[need.SubjectId].Name, StringComparer.CurrentCulture)
            .Select(need => current.GetValueOrDefault((need.SectionId, need.SubjectId)) is { } own
                ? new AssignmentItem(need.SectionId, need.SubjectId, need.Periods, own.TeacherId, keepExisting || own.InTimetable, own.Id, own.TeacherId)
                : new AssignmentItem(need.SectionId, need.SubjectId, need.Periods, null))];
    }

    /// <summary>The weekly periods a teacher already has in classes that are not part of the proposal.</summary>
    private static int Outside(SchoolFacts facts, IReadOnlyCollection<AssignmentItem> items, Guid teacher)
    {
        var inside = items.Select(item => (item.SectionId, item.SubjectId)).ToHashSet();
        return facts.Assignments.Values.Where(a => a.TeacherId == teacher && !inside.Contains((a.SectionId, a.SubjectId)))
            .Sum(a => facts.Needs.GetValueOrDefault((a.SectionId, a.SubjectId))?.Periods ?? 0);
    }

    public static List<TeacherLoad> Loads(SchoolFacts facts, IReadOnlyCollection<AssignmentItem> items) =>
        [.. facts.Teachers.Values.Where(t => t.Active || items.Any(i => i.TeacherId == t.Id)).OrderBy(t => t.Name, StringComparer.CurrentCulture).Select(teacher =>
        {
            var (own, outside) = (items.Where(i => i.TeacherId == teacher.Id).ToList(), Outside(facts, items, teacher.Id));
            return new TeacherLoad(teacher.Id, teacher.Name, outside + own.Sum(i => i.Periods), outside + items.Where(i => i.ExistingTeacherId == teacher.Id).Sum(i => i.Periods), teacher.MaxPerWeek,
                own.Count + facts.Assignments.Values.Count(a => a.TeacherId == teacher.Id && !items.Any(i => i.SectionId == a.SectionId && i.SubjectId == a.SubjectId)));
        })];

    public static List<Issue> Check(SchoolFacts facts, IReadOnlyCollection<AssignmentItem> items)
    {
        var issues = new List<Issue>();
        foreach (var twice in items.GroupBy(i => (i.SectionId, i.SubjectId)).Where(group => group.Count() > 1))
            issues.Add(Of("Duplicate", IssueLevel.Conflict, twice.First(), Say("أُسندت أكثر من مرة.", "is assigned more than once.")));
        foreach (var item in items)
        {
            if (facts.Needs.GetValueOrDefault((item.SectionId, item.SubjectId))?.Periods != item.Periods)
                issues.Add(Of("Changed", IssueLevel.Conflict, item, Say("تغيّر عدد الحصص الأسبوعية. أنشئ التوزيع من جديد.", "the weekly periods changed. Generate the assignment again.")));
            var now = facts.Assignments.Values.FirstOrDefault(a => a.SectionId == item.SectionId && a.SubjectId == item.SubjectId);
            if (now?.Id != item.Existing || now?.TeacherId != item.ExistingTeacherId)
                issues.Add(Of("Changed", IssueLevel.Conflict, item, Say("تغيّر الإسناد الحالي. أنشئ التوزيع من جديد.", "the current assignment changed. Generate the assignment again.")));
            else if (now is { InTimetable: true } && item.TeacherId != now.TeacherId)
                issues.Add(Of("InTimetable", IssueLevel.Conflict, item, Say("مستخدمة في جدول حالي، فلا يمكن تغيير معلمها هنا.", "is used in a current timetable, so its teacher cannot be changed here.")));
            if (item.TeacherId is not { } id)
            {
                issues.Add(Of("NoTeacher", IssueLevel.Incomplete, item, Why(facts, items, item)));
                continue;
            }
            if (facts.Teachers.GetValueOrDefault(id) is not { Active: true } teacher)
                issues.Add(Of("InactiveTeacher", IssueLevel.Conflict, item, Say("المعلم غير نشط في المدرسة.", "the teacher is not active in the school.")));
            else if (!teacher.HasAccount && id != item.ExistingTeacherId)
                issues.Add(Of("NoAccount", IssueLevel.Conflict, item, Say($"ليس لـ {teacher.Name} حساب في ORBIT. أنشئ حسابه من تبويب المعلمون أولًا.", $"{teacher.Name} has no ORBIT account. Create it on the Teachers tab first.")));
            else if (!teacher.Subjects.Contains(item.SubjectId))
                // What the school assigned by hand earlier stays its decision, but it is said.
                issues.Add(Of("NotQualified", id == item.ExistingTeacherId ? IssueLevel.Wish : IssueLevel.Conflict, item, Say($"المادة ليست ضمن تخصصات {teacher.Name}.", $"the subject is not among the subjects of {teacher.Name}.")));
        }
        foreach (var load in Loads(facts, items).Where(load => load.Exceeded > 0))
            issues.Add(new("Overload", load.Assigned > load.Before ? IssueLevel.Conflict : IssueLevel.Wish, Say(
                $"{load.Name}: {load.Assigned} حصة، والنصاب {load.Limit}. الزيادة {load.Exceeded}.", $"{load.Name}: {load.Assigned} periods, the workload is {load.Limit}. Exceeded by {load.Exceeded}."), TeacherId: load.TeacherId));
        foreach (var load in Loads(facts, items).Where(load => load.Limit is null && load.Assigned > load.Before))
            issues.Add(new("NoLimit", IssueLevel.Conflict, Say($"{load.Name}: النصاب غير محدد.", $"{load.Name}: the workload is not set."), TeacherId: load.TeacherId));
        foreach (var rule in Rules(facts))
            if (!IsMet(facts, rule, items))
                issues.Add(new("Rule", rule.Required ? IssueLevel.Conflict : IssueLevel.Wish, Say("لم تتحقق: ", "Not met: ") + PlanRules.Describe(rule, facts), TeacherId: rule.TargetId));
        return issues;

        Issue Of(string code, IssueLevel level, AssignmentItem item, string what) => new(code, level,
            $"{facts.Subjects.GetValueOrDefault(item.SubjectId)?.Name} · {facts.Sections.GetValueOrDefault(item.SectionId)?.Name}: {what}", item.SectionId, item.TeacherId, SubjectId: item.SubjectId);
    }

    private static List<PlanRule> Rules(SchoolFacts facts) =>
        [.. facts.Rules.Where(rule => rule.Kind is RuleKind.NotAssigned or RuleKind.Assigned && PlanRules.Problem(rule, facts) is null)];

    private static bool Matches(SchoolFacts facts, PlanRule rule, AssignmentItem item) =>
        rule.Second == TargetKind.Subject ? item.SubjectId == rule.SecondId : facts.Inside(rule.Second, rule.SecondId, item.SectionId);

    private static bool IsMet(SchoolFacts facts, PlanRule rule, IReadOnlyCollection<AssignmentItem> items)
    {
        var places = items.Where(item => Matches(facts, rule, item)).ToList();
        if (rule.Kind == RuleKind.NotAssigned) return places.All(item => item.TeacherId != rule.TargetId || item.Locked && item.TeacherId == item.ExistingTeacherId);
        return places.Count == 0 || places.Any(item => item.TeacherId == rule.TargetId);   // a class outside this proposal cannot be judged here
    }

    /// <summary>The reason why a place is empty, from the figures: nobody may teach it, or everybody who may is full.</summary>
    private static string Why(SchoolFacts facts, IReadOnlyCollection<AssignmentItem> items, AssignmentItem item)
    {
        var able = facts.Teachers.Values.Where(t => t.Active && t.Subjects.Contains(item.SubjectId)).ToList();
        if (able.Count == 0) return Say("لا يوجد معلم نشط متخصص في هذه المادة.", "no active teacher may teach this subject.");
        able.RemoveAll(t => !t.HasAccount);
        if (able.Count == 0) return Say("ليس لمعلمي هذه المادة حسابات في ORBIT بعد.", "the teachers of this subject have no ORBIT account yet.");
        var limited = able.Where(t => t.MaxPerWeek is not null).ToList();
        if (limited.Count == 0) return Say("نصاب معلمي هذه المادة غير محدد.", "the workload of the teachers of this subject is not set.");
        var free = Loads(facts, items).Where(load => limited.Any(t => t.Id == load.TeacherId)).Max(load => load.Remaining ?? 0);
        return free < item.Periods
            ? Say($"تحتاج {item.Periods} حصص، وأكثر ما بقي لمعلم متخصص هو {free}.", $"needs {item.Periods} periods, and the most that is left for one teacher of the subject is {free}.")
            : Say($"لا يوجد معلم بعد ({item.Periods} حصص).", $"has no teacher yet ({item.Periods} periods).");
    }

    // ---- The solver ---------------------------------------------------------------------------------------------------------------------

    private const int NoTeacher = 100_000, Unmet = 5_000, Wish = 60, PoolBalance = 12, Balance = 2, Changed = 5, NewGrade = 1;

    /// <summary>
    /// Fills the open places. y[place, teacher] = 1 means the teacher gets the class. Each place has at most one teacher, only a qualified one, and no
    /// teacher goes above the workload. An empty place costs far more than any unequal distribution.
    /// </summary>
    public static (List<AssignmentItem> Items, bool Proven) Solve(SchoolFacts facts, IReadOnlyList<AssignmentItem> items, TimeSpan limit, int workers, Action<SolverProgress>? report = null, CancellationToken ct = default)
    {
        var model = new CpModel();
        var costs = new List<(IntVar Var, long Cost)>();
        var y = new Dictionary<(int Item, Guid Teacher), BoolVar>();
        var empty = new List<(IntVar Var, int Periods)>();
        var rules = Rules(facts);
        var week = facts.Week.Open;
        // Without a workload ORBIT would have to invent one, so such a teacher gets nothing new.
        var teachers = facts.Teachers.Values.Where(t => t.Active && t.HasAccount && t.MaxPerWeek is not null).OrderBy(t => t.Id).ToList();

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.Locked) continue;
            var own = new List<BoolVar>();
            foreach (var teacher in teachers.Where(t => t.Subjects.Contains(item.SubjectId)))
            {
                var against = rules.Where(r => r.Kind == RuleKind.NotAssigned && r.TargetId == teacher.Id && Matches(facts, r, item)).ToList();
                if (against.Any(r => r.Required)) continue;
                var gets = y[(i, teacher.Id)] = model.NewBoolVar($"y_{i}_{own.Count}");
                own.Add(gets);
                if (against.Count > 0) costs.Add((gets, Wish));
                if (item.ExistingTeacherId is { } before && before != teacher.Id) costs.Add((gets, Changed));
            }
            var nobody = model.NewBoolVar("nobody_" + i);
            model.AddExactlyOne(own.Append(nobody));
            costs.Add((nobody, NoTeacher * (long)item.Periods));
            empty.Add((nobody, item.Periods));
        }

        var loads = new Dictionary<Guid, LinearExpr>();
        var given = new Dictionary<Guid, int>();
        foreach (var teacher in teachers)
        {
            given[teacher.Id] = Outside(facts, items, teacher.Id) + items.Where(i => i.Locked && i.TeacherId == teacher.Id).Sum(i => i.Periods);
            var own = y.Where(pair => pair.Key.Teacher == teacher.Id).ToList();
            loads[teacher.Id] = LinearExpr.WeightedSum(own.Select(pair => (LinearExpr)pair.Value), own.Select(pair => (long)items[pair.Key.Item].Periods)) + given[teacher.Id];
            // The teacher must also have enough free periods for the lessons.
            var hours = System.Numerics.BitOperations.PopCount((ulong)(week & ~teacher.Unavailable));
            var most = Math.Min(teacher.MaxPerWeek!.Value, Math.Min(hours, (teacher.MaxPerDay ?? 7) * facts.Week.SchoolDays));
            model.Add(loads[teacher.Id] <= Math.Max(most, given[teacher.Id]));
            // Few different grades mean fewer lessons to prepare.
            foreach (var grade in own.GroupBy(pair => (facts.Sections[items[pair.Key.Item].SectionId].GradeId, items[pair.Key.Item].SubjectId)))
            {
                var teaches = model.NewBoolVar("grade_" + costs.Count);
                foreach (var pair in grade) model.AddImplication(pair.Value, teaches);
                costs.Add((teaches, NewGrade));
            }
        }
        foreach (var rule in rules.Where(r => r.Kind == RuleKind.Assigned))
        {
            var places = items.Select((item, index) => (item, index)).Where(p => Matches(facts, rule, p.item)).ToList();
            if (places.Count == 0 || places.Any(p => p.item.Locked && p.item.TeacherId == rule.TargetId)) continue;
            var unmet = model.NewBoolVar("unmet_" + costs.Count);
            model.Add(LinearExpr.Sum(places.Where(p => y.ContainsKey((p.index, rule.TargetId!.Value))).Select(p => y[(p.index, rule.TargetId!.Value)])) + unmet >= 1);
            costs.Add((unmet, rule.Required ? Unmet : Wish));
        }

        // Balance: every teacher of a subject should have the same share of the own workload. The school can ask for more weight on it.
        var strong = facts.Rules.Where(r => r.Kind == RuleKind.BalanceLoad && PlanRules.Problem(r, facts) is null).ToList();
        foreach (var subject in items.Where(i => !i.Locked).Select(i => i.SubjectId).Distinct())
        {
            var pool = teachers.Where(t => t.Subjects.Contains(subject)).ToList();
            var open = items.Where(i => !i.Locked && pool.Any(t => t.Subjects.Contains(i.SubjectId))).Where(i => i.SubjectId == subject).Sum(i => i.Periods);
            var total = open + pool.Sum(t => given[t.Id]);
            var capacity = pool.Sum(t => t.MaxPerWeek!.Value);
            if (pool.Count < 2 || capacity == 0) continue;
            var weight = strong.Any(r => r.Target == TargetKind.AllTeachers || r.TargetId == subject) ? PoolBalance : Balance;
            foreach (var teacher in pool)
            {
                var share = Math.Min(teacher.MaxPerWeek!.Value, (int)Math.Round((double)total * teacher.MaxPerWeek.Value / capacity));
                var off = model.NewIntVar(0, 200, "off_" + costs.Count);
                model.Add(off >= loads[teacher.Id] - share);
                model.Add(off >= share - loads[teacher.Id]);
                costs.Add((off, weight));
            }
        }

        model.Minimize(LinearExpr.WeightedSum(costs.Select(c => (LinearExpr)c.Var), costs.Select(c => c.Cost)));
        var solver = new CpSolver { StringParameters = FormattableString.Invariant($"max_time_in_seconds:{limit.TotalSeconds:0.##},num_workers:{workers},random_seed:7") };
        using var callback = new Progress(empty, items.Sum(i => i.Periods), report);
        using var stop = ct.Register(callback.StopSearch);
        var status = solver.Solve(model, callback);
        ct.ThrowIfCancellationRequested();
        if (status is not (CpSolverStatus.Optimal or CpSolverStatus.Feasible)) return ([.. items], false);
        var chosen = y.Where(pair => solver.BooleanValue(pair.Value)).ToDictionary(pair => pair.Key.Item, pair => pair.Key.Teacher);
        return ([.. items.Select((item, i) => item.Locked ? item : item with { TeacherId = chosen.TryGetValue(i, out var teacher) ? teacher : null })], status == CpSolverStatus.Optimal);
    }

    private static string Say(string arabic, string english) => ServerText.Say(arabic, english);

    private sealed class Progress(List<(IntVar Var, int Periods)> empty, int required, Action<SolverProgress>? report) : CpSolverSolutionCallback
    {
        private int solutions;
        public override void OnSolutionCallback() =>
            report?.Invoke(new(++solutions, required - empty.Sum(e => (int)Value(e.Var) * e.Periods), required, ObjectiveValue(), BestObjectiveBound()));
    }
}
