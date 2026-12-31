using System.Collections.Concurrent;
using System.Globalization;

namespace Orbit.Web.Scheduling;

public sealed class SchedulingOptions
{
    public const string SectionName = "Orbit:Scheduling";
    /// <summary>How long the solver may look for a better timetable. The page can choose less or up to the maximum.</summary>
    public int Seconds { get; set; } = 30;
    public int MaxSeconds { get; set; } = 90;
    /// <summary>Processor threads for one search. Zero: half of the processors, at most four, so that ORBIT stays quick for everybody else.</summary>
    public int Workers { get; set; }

    public bool IsValid() => Seconds is >= 1 and <= 300 && MaxSeconds >= Seconds && MaxSeconds <= 300 && Workers is >= 0 and <= 32;
    public int Threads => Workers > 0 ? Workers : Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
}

/// <summary>What the work is doing at this moment. Each value is set where that work really begins.</summary>
public enum JobState { Waiting, Reading, Validating, Searching, Explaining, Verifying, Saving, Done, Blocked, Cancelled, Failed }

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum GenerateMode
{
    /// <summary>A new timetable. Only locked lessons stay.</summary>
    New,
    /// <summary>Start from the timetable of today and move lessons only where it helps.</summary>
    Improve,
    /// <summary>Keep every lesson that is placed and add the missing ones.</summary>
    Fill,
    /// <summary>Open what is there as a proposal for manual work. Nothing is searched.</summary>
    Manual,
    Smart,
    /// <summary>The current timetable with new unavailable periods: as few lessons as possible move. Only the instruction endpoint starts it.</summary>
    Adjust
}

/// <param name="PlanId">An open proposal to continue from: its locked places stay.</param>
/// <param name="KeepExisting">For classes: approved assignments keep their teacher.</param>
/// <param name="AcceptIncomplete">Generate although data is missing for some subjects. The result cannot be published until it is complete.</param>
public sealed record GenerateRequest(string Kind, List<Guid> Sections, GenerateMode Mode = GenerateMode.New, Guid? PlanId = null, bool KeepExisting = true, bool AcceptIncomplete = false, int? Seconds = null, bool WeeklyOnly = false)
{
    /// <summary>New unavailable periods, already checked by the server. The browser cannot send them.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public IReadOnlyDictionary<Guid, long>? Away { get; init; }
}

public sealed class SchedulingJob(Guid schoolId, Guid yearId, Guid userId, string kind)
{
    public Guid Id { get; } = Guid.NewGuid();
    public Guid SchoolId { get; } = schoolId;
    public Guid YearId { get; } = yearId;
    public Guid UserId { get; } = userId;
    public string Kind { get; } = kind;
    public DateTime StartedAt { get; } = DateTime.UtcNow;
    public DateTime? EndedAt { get; set; }
    public volatile JobState State = JobState.Waiting;
    public volatile SolverProgress? Progress;
    public volatile IReadOnlyList<Issue> Issues = [];
    /// <summary>Why a run ended without a proposal, in plain words. A proposal explains itself when it is opened.</summary>
    public volatile ResultExplanation? Explanation;
    /// <summary>True for a change of the current timetable, so that the page stays where it is.</summary>
    public bool Adjusts { get; init; }
    public int LimitSeconds { get; set; }
    public Guid? PlanId { get; set; }
    public CancellationTokenSource Stop { get; } = new();
    public bool IsOver => State >= JobState.Done;
}

/// <summary>
/// Runs the solver in the background, one search at a time on this server, and tells the page how far it really is:
/// <code>page -> Start -> job id;   page asks for the job every second;   Done -> the id of the saved proposal</code>
/// The result is only a proposal. When ORBIT is restarted during a search, the search is lost and nothing else.
/// </summary>
public sealed class SchedulingRunner(IServiceScopeFactory scopes, Microsoft.Extensions.Options.IOptions<SchedulingOptions> options, IHostApplicationLifetime application, ILogger<SchedulingRunner> log)
{
    private static readonly TimeSpan Kept = TimeSpan.FromHours(1), Explaining = TimeSpan.FromSeconds(8);
    private readonly ConcurrentDictionary<Guid, SchedulingJob> jobs = new();
    private readonly SemaphoreSlim one = new(1, 1);
    private readonly Lock starting = new();

    public SchedulingOptions Options => options.Value;

    /// <summary>The job, or null when it does not belong to this school and year.</summary>
    public SchedulingJob? Find(Guid schoolId, Guid yearId, Guid id) => jobs.TryGetValue(id, out var job) && job.SchoolId == schoolId && job.YearId == yearId ? job : null;
    public SchedulingJob? Running(Guid schoolId, Guid yearId) => jobs.Values.FirstOrDefault(job => job.SchoolId == schoolId && job.YearId == yearId && !job.IsOver);

    /// <summary>Null when a search of the same school is already running.</summary>
    public SchedulingJob? Start(Guid schoolId, Guid yearId, Guid userId, GenerateRequest request)
    {
        SchedulingJob job;
        lock (starting)
        {
            foreach (var old in jobs.Values.Where(j => j.EndedAt < DateTime.UtcNow - Kept)) jobs.TryRemove(old.Id, out _);
            if (jobs.Values.Any(j => j.SchoolId == schoolId && !j.IsOver)) return null;
            job = new SchedulingJob(schoolId, yearId, userId, request.Kind) { Adjusts = request.Mode == GenerateMode.Adjust, LimitSeconds = Math.Clamp(request.Seconds ?? Options.Seconds, 1, Options.MaxSeconds) };
            jobs[job.Id] = job;
        }
        var culture = CultureInfo.CurrentUICulture;
        _ = Task.Run(async () =>
        {
            CultureInfo.CurrentUICulture = culture;   // the findings are written in the language of the manager
            await RunAsync(job, request);
        });
        return job;
    }

    private async Task RunAsync(SchedulingJob job, GenerateRequest request)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(job.Stop.Token, application.ApplicationStopping);
        var entered = false;
        try
        {
            await one.WaitAsync(stop.Token);
            entered = true;
            await using var scope = scopes.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<SchedulingStore>();
            job.State = JobState.Reading;
            var facts = await store.ReadAsync(job.SchoolId, job.YearId, stop.Token);
            var final = request.Mode == GenerateMode.Adjust ? await TimetableAdjustment.RunAsync(job, request, store, facts, stop.Token)
                : request.Mode == GenerateMode.Smart && request.Kind == Data.SchedulingPlan.Timetable
                ? await SmartGeneration.RunAsync(job, store, facts, stop.Token)
                : request.Kind == Data.SchedulingPlan.Assignments ? await AssignAsync(job, request, store, facts, stop.Token) : await PlaceAsync(job, request, store, facts, stop.Token);
            job.EndedAt = DateTime.UtcNow;
            job.State = final;
        }
        catch (OperationCanceledException) { End(JobState.Cancelled); }
        catch (Exception ex)
        {
            log.LogError(ex, "Smart scheduling: the {Kind} job failed.", job.Kind);
            End(JobState.Failed);
        }
        finally { if (entered) one.Release(); }

        void End(JobState state) { job.EndedAt = DateTime.UtcNow; job.State = state; }
    }

    private async Task<JobState> AssignAsync(SchedulingJob job, GenerateRequest request, SchedulingStore store, SchoolFacts facts, CancellationToken ct)
    {
        List<AssignmentItem> items;
        if (request.PlanId is { } id && await store.PlanAsync(job.SchoolId, job.YearId, id, ct) is { Kind: Data.SchedulingPlan.Assignments } plan)
            // Continue from a proposal: the current figures, with the places that the manager locked in it.
            items = Continue(AssignmentPlan.Start(facts, SchedulingStore.Content<AssignmentContent>(plan).Sections, keepExisting: false), SchedulingStore.Content<AssignmentContent>(plan).Items);
        else items = AssignmentPlan.Start(facts, request.Sections, request.KeepExisting);
        if (items.Count == 0)
        {
            job.Issues = [new("NoRequirement", IssueLevel.Conflict, ServerText.Say("لا توجد حصص أسبوعية محددة للشعب المختارة. حدّدها في الإعداد أولًا.", "The chosen classes have no weekly periods yet. Set them in the setup first."))];
            return JobState.Blocked;
        }
        var proven = false;
        if (request.Mode != GenerateMode.Manual)
        {
            job.State = JobState.Searching;
            (items, proven) = AssignmentPlan.Solve(facts, items, TimeSpan.FromSeconds(Math.Min(job.LimitSeconds, 20)), Options.Threads, progress => job.Progress = progress, ct);
            job.State = JobState.Verifying;
            // The solver only fills places that are allowed. The check in ordinary code proves it before anything is stored.
            var before = AssignmentPlan.Check(facts, AssignmentPlan.Start(facts, [.. items.Select(i => i.SectionId).Distinct()], true)).Where(i => i.Level == IssueLevel.Conflict).Select(i => i.Text).ToHashSet();
            var wrong = AssignmentPlan.Check(facts, items).Where(i => i.Level == IssueLevel.Conflict && i.Code != "Rule" && !before.Contains(i.Text)).ToList();
            if (wrong.Count > 0 && request.PlanId is null) { job.Issues = wrong; return JobState.Blocked; }
        }
        job.State = JobState.Saving;
        job.PlanId = await store.AddPlanAsync(job.SchoolId, job.YearId, job.UserId, job.Kind, new AssignmentContent([.. items.Select(i => i.SectionId).Distinct()], items, proven), ct);
        return JobState.Done;
    }

    private static List<AssignmentItem> Continue(List<AssignmentItem> now, List<AssignmentItem> earlier)
    {
        var kept = earlier.Where(item => item.Locked).ToDictionary(item => (item.SectionId, item.SubjectId));
        return [.. now.Select(item => !item.Locked && kept.TryGetValue((item.SectionId, item.SubjectId), out var own) ? item with { TeacherId = own.TeacherId, Locked = true } : item)];
    }

    private async Task<JobState> PlaceAsync(SchedulingJob job, GenerateRequest request, SchedulingStore store, SchoolFacts facts, CancellationToken ct)
    {
        if (request.WeeklyOnly) facts = facts.WeeklyTimetable();
        var sections = request.Sections;
        List<Lesson> start = [];
        if (request.PlanId is { } id && await store.PlanAsync(job.SchoolId, job.YearId, id, ct) is { Kind: Data.SchedulingPlan.Timetable } plan)
        {
            var content = SchedulingStore.Content<TimetableContent>(plan);
            (sections, start) = (content.Sections, content.Lessons);
            if (request.WeeklyOnly) start = [.. start.Select(lesson => lesson with { ResourceId = null })];
        }
        else if (request.Mode != GenerateMode.New) start = Today(facts, sections);

        List<Lesson> locked = request.Mode == GenerateMode.Fill ? start : [.. start.Where(lesson => lesson.Locked)];
        var problem = TimetableProblem.Build(facts, sections, locked, request.Mode is GenerateMode.Improve or GenerateMode.Fill or GenerateMode.Manual ? start : []);
        // Lessons whose assignment has ended since then cannot be kept.
        start = [.. start.Where(lesson => problem.ById.ContainsKey(lesson.AssignmentId))];
        var today = Today(facts, [.. problem.Sections]).Where(lesson => problem.ById.ContainsKey(lesson.AssignmentId)).ToList();

        var lessons = start;
        var proven = false;
        List<string> suggestions = [];
        if (request.Mode != GenerateMode.Manual)
        {
            var readiness = TimetableReadiness.Check(problem);
            if (problem.Courses.Count == 0 || readiness.Any(i => i.Level == IssueLevel.Conflict || i.Level == IssueLevel.Incomplete && !request.AcceptIncomplete))
            {
                job.Issues = readiness;
                return JobState.Blocked;
            }
            job.State = JobState.Searching;
            var result = TimetableSolver.Solve(problem, TimeSpan.FromSeconds(job.LimitSeconds), Options.Threads, progress => job.Progress = progress, ct);
            if (!result.Found)
            {
                job.Issues = [new("NoTimetable", IssueLevel.Conflict, request.WeeklyOnly
                    ? ServerText.Say("تعذّر إنشاء الجدول. راجع الأنصبة وأيام الدوام أو اختر صفًا واحدًا.", "No timetable was found. Review the weekly periods and school days or select a single grade.")
                    : result.Proven
                    ? ServerText.Say("لا يوجد جدول يحقق الحصص المثبتة والقواعد الإلزامية معًا. ألغِ تثبيت بعض الحصص أو خفّف قاعدة.", "No timetable keeps the locked lessons and all mandatory rules. Unlock some lessons or relax a rule.")
                    : ServerText.Say("انتهى الوقت قبل إيجاد جدول. اختر وقتًا أطول أو عدد شعب أقل.", "The time ended before a timetable was found. Choose more time or fewer classes."))];
                return JobState.Blocked;
            }
            (lessons, proven) = ([.. result.Lessons], result.Proven);
            if (lessons.Count < problem.TotalPeriods || lessons.Count(l => l.ResourceId is not null) < problem.Courses.Sum(c => c.ResourcePeriods))
            {
                job.State = JobState.Explaining;
                suggestions = [.. TimetableSolver.Explain(problem, Explaining, Options.Threads, ct)];
            }
            job.State = JobState.Verifying;
            var wrong = TimetableCheck.Check(problem, lessons).Where(i => i.Level == IssueLevel.Conflict).ToList();
            if (wrong.Count > 0 || problem.Locked.Any(l => !lessons.Any(n => n.AssignmentId == l.AssignmentId && n.Slot == l.Slot)))
            {
                log.LogError("Smart scheduling: the solver's timetable did not pass the check ({Codes}).", string.Join(",", wrong.Select(i => i.Code).Distinct()));
                job.Issues = wrong;
                return JobState.Blocked;
            }
            // In "fill" the lessons were only held in place for this run.
            if (request.Mode == GenerateMode.Fill) lessons = [.. lessons.Select(l => l with { Locked = start.Any(s => s.Locked && s.AssignmentId == l.AssignmentId && s.Slot == l.Slot) })];
        }
        job.State = JobState.Saving;
        List<Guid> scope = [.. problem.Sections];
        job.PlanId = await store.AddPlanAsync(job.SchoolId, job.YearId, job.UserId, job.Kind,
            new TimetableContent(scope, lessons, today, await store.RevisionsAsync(job.SchoolId, job.YearId, scope, ct), proven, suggestions) { WeeklyOnly = request.WeeklyOnly }, ct);
        return JobState.Done;
    }

    private static List<Lesson> Today(SchoolFacts facts, IReadOnlyCollection<Guid> sections) =>
        [.. sections.Distinct().SelectMany(facts.CurrentLessons).Select(lesson => new Lesson(lesson.AssignmentId, lesson.Slot, false, lesson.ResourceId))];
}

public static class SchedulingRegistration
{
    public static IServiceCollection AddSmartScheduling(this IServiceCollection services)
    {
        services.AddOptions<SchedulingOptions>().BindConfiguration(SchedulingOptions.SectionName).Validate(o => o.IsValid(), SchedulingOptions.SectionName + " limits are out of range.").ValidateOnStart();
        services.AddScoped<SchedulingStore>();
        services.AddScoped<PlanEditor>();
        services.AddSingleton<SchedulingRunner>();
        return services;
    }
}
