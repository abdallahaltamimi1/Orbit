using System.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Ai.Scheduling;
using Orbit.Web.Areas.School.Models.AcademicYears;
using Orbit.Web.Data;
using Orbit.Web.Scheduling;

namespace Orbit.Web.Areas.School.Controllers;

/// <summary>
/// Smart Timetable: the fifth tab of an academic year. The page is one view, and the browser reads and changes everything through the JSON
/// addresses below. Each address checks again that the person manages this school, and each change holds the same lock as the manual pages.
/// </summary>
public sealed partial class AcademicYearsController
{
    private const string Planned = "{yearId:guid}/planning";

    public sealed record WeekInput(List<int>? PeriodsPerDay, List<int>? Blocked, int? BreakAfter);
    public sealed record NeedInput(Guid SubjectId, int? Periods, int? MaxPerDay, Guid? ResourceId, int? ResourcePeriods);
    public sealed record NeedsInput(Guid GradeId, Guid? SectionId, List<NeedInput>? Rows, bool WeeklyOnly = false);
    public sealed record TeacherLimitsInput(Guid Id, int? MaxPerWeek, int? MaxPerDay, List<int>? Unavailable, List<Guid>? Subjects, bool WeeklyOnly = false);
    public sealed record WorkloadInput(int MaxPerWeek);
    public sealed record ResourceInput(Guid? Id, string? Name, int Capacity);
    public sealed record RulesInput(List<PlanRule>? Rules);
    public sealed record RequiredInput(bool Required);
    public sealed record InstructionInput(string? Text);
    /// <param name="PlanId">The open proposal to change. Without it, the saved timetable of today.</param>
    public sealed record AdjustInput(string? Text, Guid? PlanId = null, string? Version = null);
    public sealed record VersionInput(string? Version);

    // ---- The page -----------------------------------------------------------------------------------------------------------------------

    [HttpGet(Planned)]
    public async Task<IActionResult> Planning(Guid schoolId, Guid yearId, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        var years = await ReadYears(schoolId, ct);
        if (years.SingleOrDefault(row => row.Id == yearId) is not { } year) return NotFound();
        ViewData["Ready"] = await SchedulingAvailability.IsReadyAsync(db, ct);
        return View(new YearHead("planning", year, years));
    }

    /// <summary>Everything about the school that the page shows. Proposals are read one at a time.</summary>
    [HttpGet(Planned + "/state")]
    public async Task<IActionResult> PlanningState(Guid schoolId, Guid yearId, [FromServices] SchedulingStore store, [FromServices] SchedulingRunner runner, [FromServices] SchedulingAi ai, CancellationToken ct)
    {
        var (year, refused) = await Reading(schoolId, yearId, ct);
        if (year is null) return refused!;
        var facts = await store.ReadAsync(schoolId, yearId, ct);
        var extra = (await db.Set<SchedulingTeacherSubject>().AsNoTracking().Where(x => x.SchoolId == schoolId).ToListAsync(ct)).ToLookup(x => x.SchoolTeacherId, x => x.SubjectId);
        var plans = await db.Set<SchedulingPlan>().AsNoTracking().Where(x => x.SchoolId == schoolId && x.AcademicYearId == yearId && x.Kind == SchedulingPlan.Timetable && x.Status != SchedulingPlan.Discarded)
            .OrderByDescending(x => x.CreatedAt).Take(20).Select(x => new { x.Id, x.Kind, x.Status, At = x.DecidedAt ?? x.CreatedAt }).ToListAsync(ct);
        var needs = await store.ReadNeedsAsync(schoolId, yearId, ct);
        var workloads = await WorkloadCatalog.ReadAsync(db, schoolId, yearId, facts, needs, ct);
        return Data(new
        {
            canEdit = year.Status != "Archived",
            canPublish = year.Status == "Active",
            ai = ai.IsOn,
            seconds = new { usual = runner.Options.Seconds, most = runner.Options.MaxSeconds },
            week = new
            {
                saved = await db.Set<SchedulingWeek>().AnyAsync(x => x.SchoolId == schoolId && x.AcademicYearId == yearId, ct),
                periodsPerDay = facts.Week.PeriodsPerDay, blocked = WeekGrid.List(facts.Week.Blocked), breakAfter = facts.Week.BreakAfter, open = WeekGrid.List(facts.Week.Open),
                days = Enumerable.Range(0, WeekGrid.Days).Select(WeekGrid.DayName)
            },
            workloadVersion = workloads.Version,
            workloadGrades = workloads.Grades.Select(g => new { id = g.Key, name = g.Value }),
            grades = facts.Grades.Select(g => new { id = g.Key, name = g.Value }),
            sections = facts.Sections.Values.Select(s => new { s.Id, s.GradeId, s.Name }),
            subjects = facts.Subjects.Values.Select(s => new { s.Id, s.Name }),
            teachers = facts.Teachers.Values
                .Select(t => new { t.Id, t.Name, t.Active, specialization = workloads.Specializations.GetValueOrDefault(t.Id), t.HasAccount, t.MaxPerWeek, t.MaxPerDay, unavailable = WeekGrid.List(t.Unavailable), t.Subjects, added = extra[t.Id] }),
            resources = facts.Resources.Values,
            needs = needs.Select(n => new { n.GradeId, n.SectionId, n.SubjectId, n.Periods, n.MaxPerDay, n.ResourceId, n.ResourcePeriods }),
            assignments = facts.Assignments.Values,
            saved = facts.Saved.Select(l => new { l.AssignmentId, l.SectionId, l.SubjectId, l.TeacherId, l.Slot, l.Published, l.ResourceId }),
            rules = facts.Rules.Select(rule => Row(rule, facts)),
            targets = PlanRules.Targets,
            plans,
            job = runner.Running(schoolId, yearId) is { } job ? Row(job) : null
        });
    }

    // ---- The school's data ----------------------------------------------------------------------------------------------------------------

    [HttpPost(Planned + "/week")]
    public Task<IActionResult> SavePlanningWeek(Guid schoolId, Guid yearId, [FromBody] WeekInput input, CancellationToken ct) => Changing(schoolId, yearId, async _ =>
    {
        if (input.PeriodsPerDay is not { Count: WeekGrid.Days } days || days.Any(n => n is < 0 or > WeekGrid.Periods) || days.Sum() == 0 || input.BreakAfter is < 1 or > 6 || WeekGrid.Mask(input.Blocked ?? []) is not { } blocked)
            return Bad(Say("حدد من 0 إلى 7 حصص لكل يوم، ويومًا دراسيًا واحدًا على الأقل.", "Give 0 to 7 periods for each day, and at least one school day."));
        var row = await db.Set<SchedulingWeek>().SingleOrDefaultAsync(x => x.SchoolId == schoolId && x.AcademicYearId == yearId, ct);
        if (row is null) db.Add(row = new SchedulingWeek { SchoolId = schoolId, AcademicYearId = yearId });
        (row.PeriodsPerDay, row.BlockedPeriods, row.BreakAfter, row.UpdatedAt) = (string.Concat(days), blocked, (byte?)input.BreakAfter, DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
        return PlanOutcome.Ok;
    }, ct);

    /// <summary>Replaces the weekly periods of one grade, or the exceptions of one class. A subject without a number has no row.</summary>
    [HttpPost(Planned + "/needs")]
    public Task<IActionResult> SavePlanningNeeds(Guid schoolId, Guid yearId, [FromBody] NeedsInput input, [FromServices] SchedulingStore store, CancellationToken ct) => Changing(schoolId, yearId, async _ =>
    {
        var facts = await store.ReadAsync(schoolId, yearId, ct);
        var submitted = input.Rows ?? [];
        if (input.WeeklyOnly && (submitted.DistinctBy(row => row.SubjectId).Count() != submitted.Count ||
            submitted.Any(row => !facts.Subjects.ContainsKey(row.SubjectId) || row.Periods is < 0 or > WeekGrid.Slots)))
            return Bad(Say("تحقق من المواد والأنصبة الأسبوعية. لكل مادة من 0 إلى 35 حصة.", "Check the subjects and weekly periods. Use 0 to 35 periods per subject."));
        var rows = submitted.Where(row => row.Periods is not null).ToList();
        if (!facts.Grades.ContainsKey(input.GradeId) || input.SectionId is { } section && facts.Sections.GetValueOrDefault(section)?.GradeId != input.GradeId ||
            rows.Any(row => !facts.Subjects.ContainsKey(row.SubjectId) || row.ResourceId is { } room && !facts.Resources.ContainsKey(room)) || rows.DistinctBy(row => row.SubjectId).Count() != rows.Count)
            return Bad(Say("الصف أو المادة أو القاعة غير موجودة في مدرستك.", "The grade, subject or room does not exist in your school."));
        if (rows.Any(row => row.Periods is < 0 or > WeekGrid.Slots || row.MaxPerDay is < 1 or > WeekGrid.Periods || (row.ResourceId is null ? row.ResourcePeriods is > 0 : row.ResourcePeriods is not >= 1 || row.ResourcePeriods > row.Periods)))
            return Bad(Say("عدد حصص القاعة يجب أن يكون من 1 إلى عدد حصص المادة.", "The periods in a room must be from 1 to the periods of the subject."));
        if (rows.Sum(row => row.Periods) > facts.Week.OpenCount)
            return Bad(Say($"المجموع {rows.Sum(row => row.Periods)} حصة، والأسبوع فيه {facts.Week.OpenCount} فقط.", $"The total is {rows.Sum(row => row.Periods)} periods, but the week has only {facts.Week.OpenCount}."));
        if (input.WeeklyOnly)
        {
            // Edit the existing weekly counts in place. Untouched rows keep their IDs and
            // all legacy metadata, including records that are no longer visible.
            var current = await db.Set<SchedulingRequirement>()
                .Where(x => x.SchoolId == schoolId && x.AcademicYearId == yearId && x.GradeId == input.GradeId && x.SectionId == input.SectionId)
                .ToDictionaryAsync(x => x.SubjectId, ct);
            foreach (var item in submitted)
            {
                var row = current.GetValueOrDefault(item.SubjectId);
                if (row?.Periods == item.Periods) continue;
                if (item.Periods is null || item.Periods == 0 && input.SectionId is null)
                {
                    if (row is not null) db.Remove(row);
                    continue;
                }
                if (row is null)
                {
                    row = new SchedulingRequirement { Id = Guid.NewGuid(), SchoolId = schoolId, AcademicYearId = yearId,
                        GradeId = input.GradeId, SectionId = input.SectionId, SubjectId = item.SubjectId };
                    db.Add(row);
                }
                row.Periods = (byte)item.Periods.Value;
                // The database requires the room count to fit within the weekly total.
                if (row.ResourcePeriods > row.Periods) row.ResourcePeriods = row.Periods;
                if (row.Periods == 0) row.ResourceId = null;
            }
            await db.SaveChangesAsync(ct);
            return PlanOutcome.Ok;
        }
        // Rows of subjects that are not active now stay as they are: the page does not show them.
        var shown = facts.Subjects.Keys.ToArray();
        await db.Set<SchedulingRequirement>().Where(x => x.SchoolId == schoolId && x.AcademicYearId == yearId && x.GradeId == input.GradeId && x.SectionId == input.SectionId && shown.Contains(x.SubjectId)).ExecuteDeleteAsync(ct);
        db.AddRange(rows.Where(row => row.Periods > 0 || input.SectionId is not null).Select(row => new SchedulingRequirement
        {
            Id = Guid.NewGuid(), SchoolId = schoolId, AcademicYearId = yearId, GradeId = input.GradeId, SectionId = input.SectionId, SubjectId = row.SubjectId, Periods = (byte)row.Periods!,
            MaxPerDay = (byte?)row.MaxPerDay, ResourceId = row.ResourceId, ResourcePeriods = (byte)(row.ResourceId is null ? 0 : row.ResourcePeriods!.Value)
        }));
        await db.SaveChangesAsync(ct);
        return PlanOutcome.Ok;
    }, ct);

    [HttpPost(Planned + "/teachers")]
    public Task<IActionResult> SavePlanningTeacher(Guid schoolId, Guid yearId, [FromBody] TeacherLimitsInput input, [FromServices] SchedulingStore store, CancellationToken ct) => Changing(schoolId, yearId, async _ =>
    {
        var facts = await store.ReadAsync(schoolId, yearId, ct);
        if (facts.Teachers.GetValueOrDefault(input.Id) is not { Active: true } teacher || (input.Subjects ?? []).Any(id => !facts.Subjects.ContainsKey(id)))
            return Bad(Say("المعلم أو المادة غير موجودة في مدرستك.", "The teacher or subject does not exist in your school."));
        if (input.MaxPerWeek is < 1 or > WeekGrid.Slots || input.MaxPerDay is < 1 or > WeekGrid.Periods || WeekGrid.Mask(input.Unavailable ?? []) is not { } unavailable)
            return Bad(Say("النصاب من 1 إلى 35 حصة، والحد اليومي من 1 إلى 7.", "The workload is 1 to 35 periods, and the daily limit 1 to 7."));
        var row = await Limits(schoolId, yearId, input.Id, ct);
        if (input.WeeklyOnly)
        {
            row.MaxPerWeek = (byte?)input.MaxPerWeek;
            await db.SaveChangesAsync(ct);
            return PlanOutcome.Ok;
        }
        (row.MaxPerWeek, row.MaxPerDay, row.UnavailablePeriods) = ((byte?)input.MaxPerWeek, (byte?)input.MaxPerDay, unavailable);
        var old = await db.Set<SchedulingTeacherSubject>().Where(x => x.SchoolId == schoolId && x.SchoolTeacherId == input.Id).ToListAsync(ct);
        // The subject of the teacher's profile is always included and is not stored twice.
        var own = teacher.Subjects.Where(id => old.All(x => x.SubjectId != id)).ToHashSet();
        var wanted = (input.Subjects ?? []).Where(id => !own.Contains(id)).ToHashSet();
        db.RemoveRange(old.Where(x => !wanted.Contains(x.SubjectId)));
        db.AddRange(wanted.Where(id => old.All(x => x.SubjectId != id)).Select(id => new SchedulingTeacherSubject { SchoolId = schoolId, SchoolTeacherId = input.Id, SubjectId = id }));
        await db.SaveChangesAsync(ct);
        return PlanOutcome.Ok;
    }, ct);

    /// <summary>One workload for every active teacher who has none yet. Workloads that were set stay.</summary>
    [HttpPost(Planned + "/teachers/workload")]
    public Task<IActionResult> SavePlanningWorkload(Guid schoolId, Guid yearId, [FromBody] WorkloadInput input, [FromServices] SchedulingStore store, CancellationToken ct) => Changing(schoolId, yearId, async _ =>
    {
        if (input.MaxPerWeek is < 1 or > WeekGrid.Slots) return Bad(Say("النصاب من 1 إلى 35 حصة.", "The workload is 1 to 35 periods."));
        foreach (var teacher in (await store.ReadAsync(schoolId, yearId, ct)).Teachers.Values.Where(t => t.Active && t.MaxPerWeek is null))
            (await Limits(schoolId, yearId, teacher.Id, ct)).MaxPerWeek = (byte)input.MaxPerWeek;
        await db.SaveChangesAsync(ct);
        return PlanOutcome.Ok;
    }, ct);

    [HttpPost(Planned + "/resources")]
    public Task<IActionResult> SavePlanningResource(Guid schoolId, Guid yearId, [FromBody] ResourceInput input, CancellationToken ct) => Changing(schoolId, yearId, async _ =>
    {
        var name = input.Name?.Trim() ?? "";
        if (name.Length is < 2 or > 80 || input.Capacity is < 1 or > 20) return Bad(Say("اكتب اسمًا من 2 إلى 80 حرفًا، وسعة من 1 إلى 20 شعبة.", "Write a name of 2 to 80 characters and a capacity of 1 to 20 classes."));
        if (await db.Set<SchedulingResource>().AnyAsync(x => x.SchoolId == schoolId && x.Name == name && x.Id != input.Id, ct)) return new(409, Say("الاسم مستخدم لقاعة أخرى.", "Another room has this name."));
        var row = input.Id is null ? null : await db.Set<SchedulingResource>().SingleOrDefaultAsync(x => x.SchoolId == schoolId && x.Id == input.Id, ct);
        if (input.Id is not null && row is null) return new(404);
        if (row is null) db.Add(row = new SchedulingResource { Id = Guid.NewGuid(), SchoolId = schoolId });
        (row.Name, row.Capacity) = (name, (byte)input.Capacity);
        await db.SaveChangesAsync(ct);
        return PlanOutcome.Ok;
    }, ct);

    [HttpPost(Planned + "/resources/{id:guid}/delete")]
    public Task<IActionResult> DeletePlanningResource(Guid schoolId, Guid yearId, Guid id, CancellationToken ct) => Changing(schoolId, yearId, async _ =>
    {
        // A saved timetable keeps its history, so a room that was used stays.
        if (await db.Set<SchedulingRequirement>().AnyAsync(x => x.SchoolId == schoolId && x.ResourceId == id, ct) || await db.Set<TimetableCellResource>().AnyAsync(x => x.SchoolId == schoolId && x.ResourceId == id, ct))
            return new(409, Say("القاعة مستخدمة في الحصص الأسبوعية أو في جدول محفوظ.", "The room is used in the weekly periods or in a saved timetable."));
        return await db.Set<SchedulingResource>().Where(x => x.SchoolId == schoolId && x.Id == id).ExecuteDeleteAsync(ct) == 1 ? PlanOutcome.Ok : new(404);
    }, ct);

    // ---- Rules and typed instructions ------------------------------------------------------------------------------------------------------

    /// <summary>Adds rules, chosen from the lists or read from a sentence and accepted by the manager. Both pass the same check.</summary>
    [HttpPost(Planned + "/rules")]
    public Task<IActionResult> AddPlanningRules(Guid schoolId, Guid yearId, [FromBody] RulesInput input, [FromServices] SchedulingStore store, CancellationToken ct) => Changing(schoolId, yearId, async actor =>
    {
        var facts = await store.ReadAsync(schoolId, yearId, ct);
        if (input.Rules is not { Count: > 0 and <= 20 } rules) return Bad(Say("اختر قاعدة واحدة على الأقل.", "Choose at least one rule."));
        if (facts.Rules.Count + rules.Count > PlanRules.MostRules) return Bad(Say($"الحد الأعلى {PlanRules.MostRules} قاعدة.", $"The limit is {PlanRules.MostRules} rules."));
        foreach (var rule in rules)
            if (PlanRules.Problem(rule, facts) is { } problem) return Bad(problem);
        var known = facts.Rules.Select(Bare).ToHashSet();
        db.AddRange(rules.Where(rule => known.Add(Bare(rule))).Select(rule => SchedulingStore.ToRow(rule, schoolId, yearId, actor)));
        await db.SaveChangesAsync(ct);
        return PlanOutcome.Ok;

        static PlanRule Bare(PlanRule rule) => rule with { Id = default, Note = null };
    }, ct);

    [HttpPost(Planned + "/rules/{id:guid}/required")]
    public Task<IActionResult> SetPlanningRule(Guid schoolId, Guid yearId, Guid id, [FromBody] RequiredInput input, CancellationToken ct) => Changing(schoolId, yearId, async _ =>
    {
        var row = await db.Set<SchedulingRule>().SingleOrDefaultAsync(x => x.SchoolId == schoolId && x.AcademicYearId == yearId && x.Id == id, ct);
        if (row is null) return new(404);
        if (input.Required && Enum.TryParse<RuleKind>(row.Kind, out var kind) && PlanRules.IsAlwaysWish(kind)) return Bad(Say("هذه رغبة ولا يمكن جعلها إلزامية.", "This is a wish and cannot be mandatory."));
        row.Required = input.Required;
        await db.SaveChangesAsync(ct);
        return PlanOutcome.Ok;
    }, ct);

    [HttpPost(Planned + "/rules/{id:guid}/delete")]
    public Task<IActionResult> DeletePlanningRule(Guid schoolId, Guid yearId, Guid id, CancellationToken ct) => Changing(schoolId, yearId, async _ =>
        await db.Set<SchedulingRule>().Where(x => x.SchoolId == schoolId && x.AcademicYearId == yearId && x.Id == id).ExecuteDeleteAsync(ct) == 1 ? PlanOutcome.Ok : new(404), ct);

    /// <summary>Reads a sentence as rules. It stores nothing: the page shows the rules, and the manager adds them.</summary>
    [HttpPost(Planned + "/instructions")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(Infrastructure.WorkRateLimits.SchedulingInstructions)]
    public async Task<IActionResult> ReadPlanningInstruction(Guid schoolId, Guid yearId, [FromBody] InstructionInput input, [FromServices] SchedulingStore store, [FromServices] SchedulingAi ai, CancellationToken ct)
    {
        var (year, refused) = await Reading(schoolId, yearId, ct);
        if (year is null) return refused!;
        if (year.Status == "Archived") return Answer(ReadOnly());
        var text = input?.Text?.Trim() ?? "";
        if (text.Length is < 4 or > InstructionRequest.LongestText) return Answer(Bad(Say($"اكتب التعليمات في 4 إلى {InstructionRequest.LongestText} حرف.", $"Write the instruction in 4 to {InstructionRequest.LongestText} characters.")));
        var facts = await store.ReadAsync(schoolId, yearId, ct);
        var result = await ai.ReadAsync(User, schoolId, text, facts, System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" ? "ar" : "en", ct);
        return Unread(result.State) ?? Data(new { rules = result.Reading!.Rules.Select(rule => Row(rule, facts)), result.Reading.Unsupported, result.Reading.Questions });
    }

    /// <summary>
    /// Changes the current timetable by a sentence: the model only reads it, the server checks what was read, and the solver makes a separate proposal. Nothing is
    /// generated while a part of the sentence is unclear, and nothing here changes a saved timetable.
    /// </summary>
    [HttpPost(Planned + "/adjust")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(Infrastructure.WorkRateLimits.SchedulingInstructions)]
    public async Task<IActionResult> AdjustTimetable(Guid schoolId, Guid yearId, [FromBody] AdjustInput input, [FromServices] SchedulingStore store, [FromServices] SchedulingAi ai, [FromServices] SchedulingRunner runner, CancellationToken ct)
    {
        var (year, refused) = await Reading(schoolId, yearId, ct);
        if (year is null) return refused!;
        if (year.Status == "Archived") return Answer(ReadOnly());
        var text = input?.Text?.Trim() ?? "";
        if (text.Length is < 4 or > InstructionRequest.LongestText) return Answer(Bad(Say($"اكتب التعليمات في 4 إلى {InstructionRequest.LongestText} حرف.", $"Write the instruction in 4 to {InstructionRequest.LongestText} characters.")));
        if (input!.PlanId is { } id && await store.PlanAsync(schoolId, yearId, id, ct) is var plan && (plan is not { Kind: SchedulingPlan.Timetable, Status: SchedulingPlan.Draft } || PlanEditor.VersionOf(plan) != input.Version))
            return Answer(new(409, Say("تغيّر المقترح. أعد تحميل الصفحة.", "The proposal has changed. Reload the page."), Code: "Stale"));
        if (runner.Running(schoolId, yearId) is not null) return Answer(new(409, Say("توجد عملية إنشاء جارية لهذه المدرسة. انتظر انتهاءها أو أوقفها.", "A generation is already running for this school. Wait for it or stop it."), Code: "Running"));
        var facts = await store.ReadAsync(schoolId, yearId, ct);
        var result = await ai.ReadAsync(User, schoolId, text, facts, System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" ? "ar" : "en", ct);
        if (Unread(result.State) is { } unread) return unread;
        var reading = AvailabilityCheck.Check(text, result.Reading!, facts);
        if (reading.Questions.Count > 0) return Data(new { reading.Questions, reading.Understood });
        var job = runner.Start(schoolId, yearId, Guid.Parse(users.GetUserId(User)!), new(SchedulingPlan.Timetable, [], GenerateMode.Adjust, input.PlanId, WeeklyOnly: true) { Away = reading.Away });
        return job is null ? Answer(new(409, Say("توجد عملية إنشاء جارية لهذه المدرسة. انتظر انتهاءها أو أوقفها.", "A generation is already running for this school. Wait for it or stop it."), Code: "Running"))
            : Data(new { reading.Questions, reading.Understood, job = Row(job) });
    }

    /// <summary>The answer when an instruction could not be read; null when it was.</summary>
    private IActionResult? Unread(InstructionState state) => state switch
        {
            InstructionState.NotAllowed => Forbid(),
            InstructionState.Off => Answer(new(503, Say("قراءة التعليمات بالذكاء الاصطناعي غير مفعّلة.", "Reading instructions with AI is off."))),
            InstructionState.Limit => Answer(new(429, Say("وصلت إلى حد استخدام الذكاء الاصطناعي.", "You have reached the AI limit."))),
            InstructionState.Unavailable => Answer(new(503, Say("خدمة الذكاء الاصطناعي لا تستجيب الآن. حاول لاحقًا.", "The AI service does not answer now. Try later."))),
            InstructionState.NotUnderstood => Answer(new(422, Say("لم نتمكن من فهم التعليمات. اكتبها بجملة أوضح.", "The instruction was not understood. Write it more clearly."))),
            _ => null
        };

    // ---- Generating ------------------------------------------------------------------------------------------------------------------------

    [HttpPost(Planned + "/generate")]
    public async Task<IActionResult> GeneratePlan(Guid schoolId, Guid yearId, [FromBody] GenerateRequest input, [FromServices] SchedulingRunner runner, CancellationToken ct)
    {
        var (year, refused) = await Reading(schoolId, yearId, ct);
        if (year is null) return refused!;
        if (year.Status == "Archived") return Answer(ReadOnly());
        if (input is null || !ModelState.IsValid || input.Kind is not (SchedulingPlan.Assignments or SchedulingPlan.Timetable) || !Enum.IsDefined(input.Mode) || input.Mode == GenerateMode.Adjust || input.PlanId is null && input.Sections is not { Count: > 0 and <= 300 })
            return Answer(Bad(Say("اختر شعبة واحدة على الأقل.", "Choose at least one class.")));
        var job = runner.Start(schoolId, yearId, Guid.Parse(users.GetUserId(User)!), input);
        return job is null ? Answer(new(409, Say("توجد عملية إنشاء جارية لهذه المدرسة. انتظر انتهاءها أو أوقفها.", "A generation is already running for this school. Wait for it or stop it."), Code: "Running")) : Data(Row(job));
    }

    [HttpGet(Planned + "/jobs/{id:guid}")]
    public async Task<IActionResult> PlanningJob(Guid schoolId, Guid yearId, Guid id, [FromServices] SchedulingRunner runner, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        return runner.Find(schoolId, yearId, id) is { } job ? Data(Row(job)) : NotFound();
    }

    [HttpPost(Planned + "/jobs/{id:guid}/cancel")]
    public async Task<IActionResult> CancelPlanningJob(Guid schoolId, Guid yearId, Guid id, [FromServices] SchedulingRunner runner, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        if (runner.Find(schoolId, yearId, id) is not { } job) return NotFound();
        job.Stop.Cancel();
        return Data(Row(job));
    }

    // ---- Proposals --------------------------------------------------------------------------------------------------------------------------

    [HttpGet(Planned + "/plans/{id:guid}")]
    public async Task<IActionResult> PlanningPlan(Guid schoolId, Guid yearId, Guid id, [FromServices] SchedulingStore store, CancellationToken ct)
    {
        var (year, refused) = await Reading(schoolId, yearId, ct);
        return year is null ? refused! : await ShowPlan(schoolId, yearId, id, store, ct);
    }

    [HttpPost(Planned + "/plans/{id:guid}/move")]
    public Task<IActionResult> MovePlannedLesson(Guid schoolId, Guid yearId, Guid id, [FromBody] MoveInput input, [FromServices] PlanEditor editor, [FromServices] SchedulingStore store, CancellationToken ct) =>
        Changing(schoolId, yearId, _ => editor.MoveAsync(schoolId, yearId, id, input, ct), ct, () => ShowPlan(schoolId, yearId, id, store, ct));

    [HttpPost(Planned + "/plans/{id:guid}/lock")]
    public Task<IActionResult> LockPlannedLessons(Guid schoolId, Guid yearId, Guid id, [FromBody] LockInput input, [FromServices] PlanEditor editor, [FromServices] SchedulingStore store, CancellationToken ct) =>
        Changing(schoolId, yearId, _ => editor.LockAsync(schoolId, yearId, id, input, ct), ct, () => ShowPlan(schoolId, yearId, id, store, ct));

    [HttpPost(Planned + "/plans/{id:guid}/assign")]
    public Task<IActionResult> AssignPlannedClass(Guid schoolId, Guid yearId, Guid id, [FromBody] AssignInput input, [FromServices] PlanEditor editor, [FromServices] SchedulingStore store, CancellationToken ct) =>
        Changing(schoolId, yearId, _ => editor.AssignAsync(schoolId, yearId, id, input, ct), ct, () => ShowPlan(schoolId, yearId, id, store, ct));

    [HttpPost(Planned + "/plans/{id:guid}/approve")]
    public Task<IActionResult> ApprovePlannedAssignments(Guid schoolId, Guid yearId, Guid id, [FromBody] DecideInput input, [FromServices] PlanEditor editor, [FromServices] SchedulingStore store, CancellationToken ct) =>
        Changing(schoolId, yearId, actor => editor.ApproveAsync(schoolId, yearId, id, actor, input, ct), ct, () => ShowPlan(schoolId, yearId, id, store, ct));

    [HttpPost(Planned + "/plans/{id:guid}/apply")]
    public Task<IActionResult> ApplyPlannedTimetable(Guid schoolId, Guid yearId, Guid id, [FromBody] DecideInput input, [FromServices] PlanEditor editor, [FromServices] SchedulingStore store, CancellationToken ct) =>
        Changing(schoolId, yearId, async actor => await editor.ApplyAsync(schoolId, yearId, id, actor, input, await db.Set<AcademicYear>().AnyAsync(x => x.SchoolId == schoolId && x.Id == yearId && x.Status == "Active", ct), ct), ct,
            () => ShowPlan(schoolId, yearId, id, store, ct));

    [HttpPost(Planned + "/plans/{id:guid}/discard")]
    public Task<IActionResult> DiscardPlan(Guid schoolId, Guid yearId, Guid id, [FromBody] VersionInput input, [FromServices] PlanEditor editor, CancellationToken ct) =>
        Changing(schoolId, yearId, actor => editor.DiscardAsync(schoolId, yearId, id, actor, input.Version, ct), ct);

    // ---- Shared ----------------------------------------------------------------------------------------------------------------------------

    /// <summary>The year when this person may read it; otherwise the answer to send.</summary>
    private async Task<(YearRow? Year, IActionResult? Refused)> Reading(Guid schoolId, Guid yearId, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return (null, Forbid());
        if ((await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId) is not { } year) return (null, NotFound());
        return await SchedulingAvailability.IsReadyAsync(db, ct) ? (year, null) : (null, Answer(new(503, Say("جداول التخطيط غير موجودة في قاعدة البيانات بعد.", "The scheduling tables are not in the database yet."), Code: "NotReady")));
    }

    /// <summary>Runs one change under the lock of the school. Anything but success leaves the database as it was.</summary>
    private async Task<IActionResult> Changing(Guid schoolId, Guid yearId, Func<Guid, Task<PlanOutcome>> work, CancellationToken ct, Func<Task<IActionResult>>? then = null)
    {
        if (!await SchedulingAvailability.IsReadyAsync(db, ct)) return (await Reading(schoolId, yearId, ct)).Refused ?? NotFound();
        try
        {
            await using (var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
            {
                if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
                if ((await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId) is not { } year) return NotFound();
                if (year.Status == "Archived") return Answer(ReadOnly());
                if (!ModelState.IsValid) return Answer(Bad(Say("البيانات غير صالحة.", "The data is not valid.")));
                var outcome = await work(Guid.Parse(users.GetUserId(User)!));
                if (!outcome.Done) return Answer(outcome);
                await transaction.CommitAsync(ct);
            }
            return then is null ? Data(new { ok = true }) : await then();
        }
        // The database has the last word: another person took the same period or ended an assignment in the same moment.
        catch (Exception ex) when (ex is DbUpdateException || ex is SqlException { Number: 1205 or 2601 or 2627 or 547 or 51003 })
        {
            return Answer(new(409, Say("تغيّرت بيانات المدرسة في اللحظة نفسها. حدّث الصفحة وحاول مجددًا.", "The school's data changed at the same moment. Reload the page and try again."), Code: "Stale"));
        }
    }

    private async Task<SchedulingTeacher> Limits(Guid schoolId, Guid yearId, Guid teacherId, CancellationToken ct)
    {
        var row = await db.Set<SchedulingTeacher>().SingleOrDefaultAsync(x => x.SchoolId == schoolId && x.AcademicYearId == yearId && x.SchoolTeacherId == teacherId, ct);
        if (row is null) db.Add(row = new SchedulingTeacher { SchoolId = schoolId, AcademicYearId = yearId, SchoolTeacherId = teacherId });
        return row;
    }

    private async Task<IActionResult> ShowPlan(Guid schoolId, Guid yearId, Guid id, SchedulingStore store, CancellationToken ct)
    {
        db.ChangeTracker.Clear();   // after a change, show what the database holds
        if (await store.PlanAsync(schoolId, yearId, id, ct) is not { } plan) return NotFound();
        var facts = await store.ReadAsync(schoolId, yearId, ct);
        var head = new { plan.Id, plan.Kind, plan.Status, version = PlanEditor.VersionOf(plan), plan.CreatedAt, plan.DecidedAt };
        // After the decision the proposal is history. Comparing it with the school of today would only report its own result as a change.
        var open = plan.Status == SchedulingPlan.Draft;
        if (plan.Kind == SchedulingPlan.Assignments)
        {
            var own = SchedulingStore.Content<AssignmentContent>(plan);
            return Data(new { head, own.Sections, own.Items, own.Proven, loads = AssignmentPlan.Loads(facts, own.Items), issues = open ? AssignmentPlan.Check(facts, own.Items) : [] });
        }
        var content = SchedulingStore.Content<TimetableContent>(plan);
        var problem = content.WeeklyOnly
            ? TimetableProblem.Build(facts.WeeklyTimetable(content.Away), content.Sections, content.Lessons.Where(l => l.Locked).ToList())
            : PlanEditor.ProblemOf(facts, content);
        var issues = open || plan.Status == SchedulingPlan.Applied ? PlanEditor.IssuesOf(problem, content.Lessons) : [];
        return Data(new
        {
            head, content.Sections, courses = problem.Courses, content.Lessons, content.Before, content.Proven, content.WeeklyOnly, content.Suggestions, issues,
            away = content.Away.Select(row => new { teacherId = row.Key, slots = WeekGrid.List(row.Value & facts.Week.Open), text = AvailabilityCheck.Describe(row.Key, row.Value, facts) }).OrderBy(row => row.text),
            explanation = open && content.WeeklyOnly ? ResultExplanation.OfDraft(problem, content.Lessons, issues, content.Proven) : null,
            quality = TimetableCheck.Measure(problem, content.Lessons), qualityBefore = content.Before.Count == 0 ? null : TimetableCheck.Measure(problem, content.Before)
        });
    }

    private static object Row(PlanRule rule, SchoolFacts facts) => new
    {
        rule.Id, rule.Kind, rule.Required, rule.Target, rule.TargetId, rule.Second, rule.SecondId, rule.Days, rule.Periods, rule.Count, rule.Note,
        text = PlanRules.Describe(rule, facts), always = PlanRules.IsAlwaysWish(rule.Kind), forAssignments = rule.IsAboutAssignments, problem = PlanRules.Problem(rule, facts)
    };

    private static object Row(SchedulingJob job) => new
    {
        job.Id, job.Kind, job.State, job.Progress, job.Issues, job.Explanation, job.Adjusts, job.PlanId, job.LimitSeconds, over = job.IsOver, seconds = ((job.EndedAt ?? DateTime.UtcNow) - job.StartedAt).TotalSeconds
    };

    private static JsonResult Data(object value) => new(value, SchedulingStore.Json);
    private static JsonResult Answer(PlanOutcome outcome) => new(new { outcome.Message, outcome.Issues, outcome.Code }, SchedulingStore.Json) { StatusCode = outcome.Status };
    private static PlanOutcome Bad(string message) => new(400, message);
    private static PlanOutcome ReadOnly() => new(409, Orbit.Web.ServerText.Say("السنة المؤرشفة للقراءة فقط.", "Archived years are read-only."), Code: "ReadOnly");
}
