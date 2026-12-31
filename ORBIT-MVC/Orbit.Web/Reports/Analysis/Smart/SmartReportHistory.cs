using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Web.Data;

namespace Orbit.Web.Reports.Analysis.Smart;

/// <summary>"Orbit:Reports:History": how long the reports of a manager are kept, and how many.</summary>
public sealed class SmartHistoryOptions
{
    public const string SectionName = "Orbit:Reports:History";
    /// <summary>Older reports are deleted for good. A shorter period also applies to reports that are already kept.</summary>
    [Range(1, 1825)] public int RetentionDays { get; set; } = 90;
    /// <summary>With more reports than this in one school, the oldest one of the person is deleted.</summary>
    [Range(1, 1000)] public int MaxPerPerson { get; set; } = 200;
}

/// <summary>One line of the history.</summary>
public sealed record SmartKept(Guid Id, Guid SchoolId, string Title, string Request, DateTimeOffset GeneratedAt, bool WrittenByAi, bool Temporary)
{
    /// <summary>For whom the report was made, and the classes in it (<see cref="SmartSpec.Taught"/>). The caller shows only what fits the role and classes of now.</summary>
    public ReportAudience Audience { get; init; } = ReportAudience.School;
    public IReadOnlyList<string> Taught { get; init; } = [];
}

/// <summary>
/// Where finished reports are kept: in the table ai.SmartReports, or in the memory of the server (<see cref="SmartReportStore"/>) while the table does not exist
/// or could not be written. It finds only reports of the given person; whether that person may still open the school is decided by <see cref="SmartReports"/>
/// before a report is read.
/// </summary>
public sealed class SmartReportHistory(OrbitIdentityContext db, SmartReportStore memory, IOptions<SmartHistoryOptions> options, TimeProvider clock, ILogger<SmartReportHistory> log)
{
    /// <summary>An identical request within this time shows the same report again, without new queries and without another AI call.</summary>
    private static readonly TimeSpan Same = TimeSpan.FromMinutes(5);

    public int RetentionDays => options.Value.RetentionDays;
    public Task<bool> PermanentAsync(CancellationToken ct) => SavedSmartReportAvailability.IsReadyAsync(db, ct);

    /// <summary>A report that is too old is not shown, also when the daily deletion has not run yet.</summary>
    private DateTimeOffset Oldest => clock.GetUtcNow().AddDays(-options.Value.RetentionDays);
    private IQueryable<SavedSmartReport> Of(Guid user) { var oldest = Oldest; return db.Set<SavedSmartReport>().AsNoTracking().Where(r => r.OwnerUserId == user && r.CreatedAt >= oldest); }

    /// <returns>False: the report is kept in memory only, and the page says so.</returns>
    public async Task<bool> AddAsync(SmartStored item, CancellationToken ct)
    {
        // The table belongs to schools. A report about the whole platform has none and stays in the memory of the server.
        if (item.SchoolId != Guid.Empty && await PermanentAsync(ct))
        {
            SavedSmartReport? row = null;
            var done = false;
            try
            {
                var saved = SmartSnapshot.Write(item.Report, item.Spec, await PeopleAsync(item.SchoolId, null, ct));
                db.Add(row = Row(item, saved));
                await db.SaveChangesAsync(ct);
                done = true;
                await ShortenAsync(item.UserId, item.SchoolId, ct);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // The report itself is finished and correct, so it is shown. At worst it is only not permanent.
                log.LogError(error, "AI report {Report}: the history could not be written. Saved: {Saved}.", item.Report.Id, done);
            }
            finally { if (row is not null) db.Entry(row).State = EntityState.Detached; }
            if (done) return true;
        }
        memory.Add(item);
        return false;
    }

    private static SavedSmartReport Row(SmartStored item, SmartSaved saved) => new()
    {
        Id = item.Report.Id, OwnerUserId = item.UserId, SchoolId = item.SchoolId, Title = Short(saved.Title, 400), RequestText = Short(saved.Request, 4000), Language = item.Report.Arabic ? "ar" : "en",
        SpecificationJson = saved.Specification, SnapshotJson = saved.Snapshot, Fingerprint = item.Fingerprint, WrittenByAi = item.Report.Narrative.Writing == SmartWriting.Written, CreatedAt = item.Report.GeneratedAt
    };

    /// <summary>Titles and requests only. The reports themselves are not read for a list.</summary>
    public async Task<IReadOnlyList<SmartKept>> ListAsync(Guid user, IReadOnlyCollection<Guid> schools, CancellationToken ct)
    {
        var items = memory.List(user).Where(r => schools.Contains(r.SchoolId))
            .Select(r => new SmartKept(r.Report.Id, r.SchoolId, r.Report.Title, r.Report.Request, r.Report.GeneratedAt, r.Report.Narrative.Writing == SmartWriting.Written, true) { Audience = r.Spec.Audience, Taught = r.Spec.Taught }).ToList();
        if (schools.Count > 0 && await PermanentAsync(ct))
        {
            var ids = schools.ToList();
            var rows = await Of(user).Where(r => ids.Contains(r.SchoolId)).OrderByDescending(r => r.CreatedAt).Take(options.Value.MaxPerPerson)
                .Select(r => new { r.Id, r.SchoolId, r.Title, r.RequestText, r.Language, r.CreatedAt, r.WrittenByAi, r.SpecificationJson }).ToListAsync(ct);
            foreach (var school in rows.GroupBy(r => r.SchoolId))
            {
                var people = await PeopleAsync(school.Key, SmartSnapshot.People(school.SelectMany(r => new[] { r.Title, r.RequestText })), ct);
                items.AddRange(school.Select(r => new SmartKept(r.Id, r.SchoolId, SmartSnapshot.Named(r.Title, people, r.Language == "ar"), SmartSnapshot.Named(r.RequestText, people, r.Language == "ar"), r.CreatedAt, r.WrittenByAi, false)
                { Audience = SmartSnapshot.For(r.SpecificationJson).Audience, Taught = SmartSnapshot.For(r.SpecificationJson).Taught }));
            }
        }
        return items.OrderByDescending(i => i.GeneratedAt).ToList();
    }

    /// <summary>The schools this person has reports of. The caller checks the right to each one.</summary>
    public async Task<IReadOnlyCollection<Guid>> SchoolsAsync(Guid user, CancellationToken ct)
    {
        var schools = memory.List(user).Select(r => r.SchoolId).ToHashSet();
        if (await PermanentAsync(ct)) schools.UnionWith(await Of(user).Select(r => r.SchoolId).Distinct().ToListAsync(ct));
        return schools;
    }

    /// <summary>The school of one report of this person, or null. It is asked for first, so that nothing of a report is read before the right is checked.</summary>
    public async Task<Guid?> SchoolOfAsync(Guid user, Guid id, CancellationToken ct) =>
        memory.Find(user, id)?.SchoolId ?? (await PermanentAsync(ct) ? await Of(user).Where(r => r.Id == id).Select(r => (Guid?)r.SchoolId).SingleOrDefaultAsync(ct) : null);

    public async Task<SmartStored?> FindAsync(Guid user, Guid school, Guid id, CancellationToken ct)
    {
        if (memory.Find(user, id) is { } kept) return kept.SchoolId == school ? kept : null;
        return await PermanentAsync(ct) ? await OpenAsync(await Of(user).SingleOrDefaultAsync(r => r.Id == id && r.SchoolId == school, ct), ct) : null;
    }

    public async Task<SmartStored?> FindSameAsync(Guid user, Guid school, string fingerprint, CancellationToken ct)
    {
        if (memory.FindSame(user, fingerprint) is { } kept) return kept;
        if (!await PermanentAsync(ct)) return null;
        var since = clock.GetUtcNow() - Same;
        return await OpenAsync(await Of(user).Where(r => r.SchoolId == school && r.Fingerprint == fingerprint && r.CreatedAt >= since).OrderByDescending(r => r.CreatedAt).FirstOrDefaultAsync(ct), ct);
    }

    /// <summary>Deletes the row itself. A deleted report cannot be brought back.</summary>
    public async Task<bool> RemoveAsync(Guid user, Guid school, Guid id, CancellationToken ct) =>
        memory.Remove(user, id) || await PermanentAsync(ct) && await db.Set<SavedSmartReport>().Where(r => r.Id == id && r.OwnerUserId == user && r.SchoolId == school).ExecuteDeleteAsync(ct) > 0;

    /// <summary>Deletes every report that is older than the retention period, in small portions so that no long lock stands in anybody's way.</summary>
    public async Task<int> CleanAsync(CancellationToken ct)
    {
        if (!await PermanentAsync(ct)) return 0;
        const int Portion = 500;
        var (all, oldest) = (0, Oldest);
        for (var deleted = Portion; deleted == Portion; all += deleted)
            deleted = await db.Set<SavedSmartReport>().Where(r => r.CreatedAt < oldest).OrderBy(r => r.CreatedAt).Take(Portion).ExecuteDeleteAsync(ct);
        return all;
    }

    private async Task ShortenAsync(Guid user, Guid school, CancellationToken ct)
    {
        var extra = await db.Set<SavedSmartReport>().Where(r => r.OwnerUserId == user && r.SchoolId == school).OrderByDescending(r => r.CreatedAt).Skip(options.Value.MaxPerPerson).Select(r => r.Id).ToListAsync(ct);
        if (extra.Count > 0) await db.Set<SavedSmartReport>().Where(r => extra.Contains(r.Id)).ExecuteDeleteAsync(ct);
    }

    private async Task<SmartStored?> OpenAsync(SavedSmartReport? row, CancellationToken ct)
    {
        if (row is null) return null;
        var people = await PeopleAsync(row.SchoolId, SmartSnapshot.People(row.SnapshotJson, row.SpecificationJson), ct);
        var (report, spec) = SmartSnapshot.Read(new(row.Title, row.RequestText, row.SpecificationJson, row.SnapshotJson), people, row.Language == "ar");
        return new SmartStored(report, spec, row.OwnerUserId, row.SchoolId, row.Fingerprint);
    }

    /// <summary>Students and teachers of this one school, also those who left. A reference to anybody else finds no name.</summary>
    /// <param name="only">Null for everybody.</param>
    private async Task<IReadOnlyList<SmartPerson>> PeopleAsync(Guid school, IReadOnlyList<(char Kind, Guid Id)>? only, CancellationToken ct)
    {
        if (only is { Count: 0 }) return [];
        List<Guid> Ids(char kind) => only?.Where(p => p.Kind == kind).Select(p => p.Id).ToList() ?? [];
        var (all, studentIds, teacherIds) = (only is null, Ids('S'), Ids('T'));
        var students = await (from member in db.Set<SchoolStudent>()
                              join student in db.Set<StudentRecord>() on member.StudentId equals student.Id
                              where member.SchoolId == school && (all || studentIds.Contains(student.Id))
                              select new { student.Id, student.FullName, member.StudentCode }).AsNoTracking().ToListAsync(ct);
        var teachers = await (from member in db.Set<SchoolTeacher>()
                              join teacher in db.Set<TeacherRecord>() on member.TeacherId equals teacher.Id
                              where member.SchoolId == school && (all || teacherIds.Contains(teacher.Id))
                              select new { teacher.Id, teacher.FullName }).AsNoTracking().ToListAsync(ct);
        return [.. students.Select(s => new SmartPerson('S', s.Id, s.FullName, s.StudentCode)), .. teachers.Select(t => new SmartPerson('T', t.Id, t.FullName, null))];
    }

    /// <summary>For the list only; the snapshot has the whole text. A reference to a person is never cut in two.</summary>
    private static string Short(string text, int length)
    {
        if (text.Length <= length) return text;
        var cut = text[..(length - 1)];
        if (cut.LastIndexOf('⟦') is var open && open > cut.LastIndexOf('⟧')) cut = cut[..open];
        return cut + "…";
    }
}

/// <summary>Deletes reports that are older than the retention period: soon after the start, and then once a day.</summary>
public sealed class SmartReportCleaner(IServiceScopeFactory scopes, ILogger<SmartReportCleaner> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromDays(1));
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);   // the start of the application comes first
            do
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    var deleted = await scope.ServiceProvider.GetRequiredService<SmartReportHistory>().CleanAsync(stoppingToken);
                    if (deleted > 0) log.LogInformation("{Count} AI reports were older than the retention period and were deleted.", deleted);
                }
                catch (Exception error) when (error is not OperationCanceledException) { log.LogError(error, "Old AI reports could not be deleted. The next try is tomorrow."); }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
