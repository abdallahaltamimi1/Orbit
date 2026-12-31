using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Lab;

public sealed record LabHistoryItem(Guid Id, LabExperiment Experiment, bool Completed, int Rows, DateTimeOffset LastActivityAt);
/// <param name="Lesson">The title of the student's own lesson that led to this experiment.</param>
public sealed record LabSuggestion(LabExperiment Experiment, string Lesson);

/// <summary>
/// The saved side of the laboratory. Every method starts from the student's own id and never looks at a session of anybody else: a foreign id is "NotFound",
/// the same as an id that does not exist. The browser sends settings; the readings are calculated here.
/// </summary>
public sealed class LabSessionService(OrbitIdentityContext db, TimeProvider clock)
{
    private const int MaxText = 1000;

    public Task<bool> ReadyAsync(CancellationToken ct) => LabAvailability.IsReadyAsync(db, ct);

    /// <summary>The same view without an account: calculated from what was sent, and forgotten.</summary>
    public static LabView? Try(LabTryRequest request)
    {
        if (LabCatalog.Find(request.Experiment) is not { } experiment || request.Rows is { Count: > LabState.MaxRows }) return null;
        var rows = new List<LabRow>();
        foreach (var sent in request.Rows ?? [])
        {
            if (LabSettings.Read(experiment, sent.Settings) is not { } settings) return null;
            rows.Add(new(rows.Count + 1, settings, experiment.Measure(settings, sent.HandTime)));
        }
        if (!Known(experiment, request.Prediction)) return null;
        var state = new LabState(experiment, rows, rows.LastOrDefault()?.Settings ?? LabSettings.Read(experiment, null)!, request.Prediction, Clean(request.Observation), Clean(request.Conclusion), false);
        return (request.Finish && state.Missing().Count == 0 ? state with { Finished = true } : state).View();
    }

    // ---- One session ----------------------------------------------------------------------------------------------------------------------

    /// <summary>Goes on with the open attempt of this experiment, or starts one. <paramref name="again"/> starts a new attempt after a finished one.</summary>
    public async Task<LabView?> OpenAsync(Guid student, string? experimentId, bool again, CancellationToken ct)
    {
        if (LabCatalog.Find(experimentId) is not { } experiment) return null;
        var last = await Own(student).Where(x => x.ExperimentId == experiment.Id).OrderByDescending(x => x.Status == LabSessionStatus.Active).ThenByDescending(x => x.LastActivityAt).FirstOrDefaultAsync(ct);
        if (last is not null && (last.Status == LabSessionStatus.Active || !again)) return View(last);
        var now = clock.GetUtcNow();
        var session = new LabExperimentSession { Id = Guid.NewGuid(), StudentUserId = student, ExperimentId = experiment.Id, Subject = experiment.Subject, SettingsJson = Json(LabSettings.Read(experiment, null)!), CreatedAt = now, LastActivityAt = now };
        db.Add(session);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            // Another tab started the same experiment at the same moment; the unique index let only one of them in.
            db.ChangeTracker.Clear();
            return await Own(student).Where(x => x.ExperimentId == experiment.Id && x.Status == LabSessionStatus.Active).FirstOrDefaultAsync(ct) is { } other ? View(other) : null;
        }
        return View(session);
    }

    public async Task<LabView?> ReadAsync(Guid student, Guid id, CancellationToken ct) => await FindAsync(student, id, ct) is { } session ? View(session) : null;

    /// <summary>For the tutor and the report: the calculated state of the student's own session.</summary>
    public async Task<(LabState State, LabExperimentSession Session)?> StateAsync(Guid student, Guid id, CancellationToken ct) => await FindAsync(student, id, ct) is { } session ? (State(session), session) : null;

    public Task<(string Status, LabView? View)> SaveNotesAsync(Guid student, Guid id, LabNotes notes, CancellationToken ct) => ChangeAsync(student, id, (session, experiment) =>
    {
        if (notes.Settings is not null)
        {
            if (LabSettings.Read(experiment, notes.Settings) is not { } settings) return "Invalid";
            session.SettingsJson = Json(settings);
        }
        if (!Known(experiment, notes.Prediction)) return "Invalid";
        // A prediction is made before the measurement. Afterwards it would only be a result.
        if (notes.Prediction is not null && notes.Prediction != session.Prediction)
        {
            if (session.Measurements.Count > 0 && session.Prediction is not null) return "PredictionClosed";
            session.Prediction = notes.Prediction;
        }
        if (notes.Observation is not null) session.Observation = Clean(notes.Observation);
        if (notes.Conclusion is not null) session.Conclusion = Clean(notes.Conclusion);
        return "Ok";
    }, ct);

    public Task<(string Status, LabView? View)> MeasureAsync(Guid student, Guid id, LabReadingRequest reading, CancellationToken ct) => ChangeAsync(student, id, (session, experiment) =>
    {
        if (LabSettings.Read(experiment, reading.Settings) is not { } settings) return "Invalid";
        if (session.Measurements.Count >= LabState.MaxRows) return "Full";
        var row = new LabMeasurement { Id = Guid.NewGuid(), SessionId = session.Id, Number = session.Measurements.Count == 0 ? 1 : session.Measurements.Max(x => x.Number) + 1, SettingsJson = Json(settings), HandTime = experiment.Measure(settings, reading.HandTime).GetValueOrDefault("hand"), TakenAt = clock.GetUtcNow() };
        db.Add(row);
        if (!session.Measurements.Contains(row)) session.Measurements.Add(row);
        session.SettingsJson = row.SettingsJson;
        return "Ok";
    }, ct);

    public Task<(string Status, LabView? View)> RemoveAsync(Guid student, Guid id, int number, CancellationToken ct) => ChangeAsync(student, id, (session, _) =>
    {
        // The page counts rows 1, 2, 3; the stored numbers may have gaps after an earlier removal.
        var row = session.Measurements.OrderBy(x => x.Number).ElementAtOrDefault(number - 1);
        if (row is null) return "Invalid";
        session.Measurements.Remove(row);
        db.Remove(row);
        return "Ok";
    }, ct);

    public Task<(string Status, LabView? View)> FinishAsync(Guid student, Guid id, CancellationToken ct) => ChangeAsync(student, id, (session, _) =>
    {
        if (State(session).Missing().Count > 0) return "Incomplete";
        session.Status = LabSessionStatus.Completed;
        session.CompletedAt = clock.GetUtcNow();
        return "Ok";
    }, ct);

    public async Task AgreeAsync(LabExperimentSession session, CancellationToken ct) { session.TutorAgreed = true; await db.SaveChangesAsync(ct); }
    public async Task SaveFeedbackAsync(LabExperimentSession session, string text, CancellationToken ct) { session.Feedback = text; await db.SaveChangesAsync(ct); }

    // ---- Progress ----------------------------------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<LabHistoryItem>> HistoryAsync(Guid student, CancellationToken ct)
    {
        var rows = await db.Set<LabExperimentSession>().AsNoTracking().Where(x => x.StudentUserId == student).OrderByDescending(x => x.LastActivityAt).Take(50)
            .Select(x => new { x.Id, x.ExperimentId, x.Status, x.LastActivityAt, Rows = x.Measurements.Count }).ToListAsync(ct);
        // An experiment that a later version no longer has is left out instead of breaking the page.
        return [.. rows.Select(x => (x, Experiment: LabCatalog.Find(x.ExperimentId))).Where(x => x.Experiment is not null).Select(x => new LabHistoryItem(x.x.Id, x.Experiment!, x.x.Status == LabSessionStatus.Completed, x.x.Rows, x.x.LastActivityAt))];
    }

    /// <summary>Experiments that belong to the student's own recent lessons, the newest lesson first. A rule, not a guess of a model.</summary>
    public async Task<IReadOnlyList<LabSuggestion>> SuggestionsAsync(Guid student, IReadOnlyList<LabHistoryItem> history, CancellationToken ct)
    {
        var topics = await db.Set<AiLearningSession>().AsNoTracking().Where(x => x.StudentUserId == student).OrderByDescending(x => x.LastActivityAt).Take(12).Select(x => x.Topic).ToListAsync(ct);
        var done = history.Where(x => x.Completed).Select(x => x.Experiment.Id).ToHashSet();
        return [.. topics.Select(topic => (Topic: topic, Experiment: LabCatalog.For(topic))).Where(x => x.Experiment is not null && !done.Contains(x.Experiment.Id)).DistinctBy(x => x.Experiment!.Id).Take(2).Select(x => new LabSuggestion(x.Experiment!, x.Topic))];
    }

    // ---- Shared steps ------------------------------------------------------------------------------------------------------------------------

    private IQueryable<LabExperimentSession> Own(Guid student) => db.Set<LabExperimentSession>().Include(x => x.Measurements).Where(x => x.StudentUserId == student);
    private Task<LabExperimentSession?> FindAsync(Guid student, Guid id, CancellationToken ct) => Own(student).FirstOrDefaultAsync(x => x.Id == id, ct);

    private async Task<(string Status, LabView? View)> ChangeAsync(Guid student, Guid id, Func<LabExperimentSession, LabExperiment, string> change, CancellationToken ct)
    {
        if (await FindAsync(student, id, ct) is not { } session || LabCatalog.Find(session.ExperimentId) is not { } experiment) return ("NotFound", null);
        if (session.Status == LabSessionStatus.Completed) return ("Finished", View(session));
        if (change(session, experiment) is var status && status != "Ok") return (status, View(session));
        session.LastActivityAt = clock.GetUtcNow();
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)   // the row version, or the unique number of a reading
        {
            db.ChangeTracker.Clear();
            return ("Busy", await ReadAsync(student, id, ct));
        }
        return ("Ok", View(session));
    }

    private static LabState State(LabExperimentSession session)
    {
        var experiment = LabCatalog.Find(session.ExperimentId)!;
        var rows = session.Measurements.OrderBy(x => x.Number).Select((x, i) => (Row: x, Number: i + 1, Settings: Stored(experiment, x.SettingsJson)))
            .Select(x => new LabRow(x.Number, x.Settings, experiment.Measure(x.Settings, x.Row.HandTime))).ToList();
        return new(experiment, rows, Stored(experiment, session.SettingsJson), session.Prediction, session.Observation, session.Conclusion, session.Status == LabSessionStatus.Completed);
    }

    private static LabView? View(LabExperimentSession session) => LabCatalog.Find(session.ExperimentId) is null ? null : State(session).View(session.Id, session.Feedback, session.TutorAgreed);

    // Settings that were valid when they were saved; if a range was made smaller since then, the defaults are used.
    private static LabSettings Stored(LabExperiment experiment, string json) => LabSettings.Read(experiment, JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)) ?? LabSettings.Read(experiment, null)!;
    private static string Json(LabSettings settings) => JsonSerializer.Serialize(settings.All);
    private static bool Known(LabExperiment experiment, string? prediction) => prediction is null || experiment.Prediction.Options.Any(o => o.Key == prediction);
    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim() is var t && t.Length > MaxText ? t[..MaxText] : text.Trim();
}
