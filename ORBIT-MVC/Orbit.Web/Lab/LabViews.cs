using System.Text.Json;

namespace Orbit.Web.Lab;

// What the page receives. Texts are already in the language of the page.

public sealed record LabRowView(int Number, IReadOnlyDictionary<string, object> Settings, IReadOnlyDictionary<string, double?> Values);
public sealed record LabFindingView(string Kind, string Text);
public sealed record LabFitView(string Graph, double Slope, double Intercept, double Fits, string Meaning);
public sealed record LabOutcome(bool Right, string Chosen, string Correct, string Why, string Law);

/// <param name="Id">Null while nothing is saved (a visitor, a teacher, or a database without the tables).</param>
/// <param name="Missing">What is left before the experiment can be finished: "Prediction", "Rows", "Conclusion".</param>
/// <param name="Outcome">Only after the student has finished: whether the prediction was right, and why.</param>
public sealed record LabView(Guid? Id, string Experiment, string Status, IReadOnlyDictionary<string, object> Settings, IReadOnlyList<LabRowView> Rows, IReadOnlyList<LabFindingView> Findings,
    IReadOnlyList<LabFitView> Fits, string? Prediction, string Observation, string Conclusion, IReadOnlyList<string> Missing, LabOutcome? Outcome, string? Feedback, bool TutorAgreed);

/// <summary>What the page needs to know about an experiment before it starts. The right prediction and the law are not in it: they arrive with the outcome.</summary>
public static class LabDefinition
{
    public static object Of(LabExperiment experiment) => new
    {
        experiment.Id, Title = experiment.Title.Say(), Aim = experiment.Aim.Say(), HowTo = experiment.HowTo.Say(), experiment.MinimumRows, experiment.HandTimed, LabState.MaxRows,
        Variables = experiment.Variables.Select(v => new { v.Key, Name = v.Name.Say(), v.Min, v.Max, v.Step, v.Default, v.Unit, v.Scale, v.Decimals }),
        Choices = experiment.Choices.Select(c => new { c.Key, Name = c.Name.Say(), Options = Options(c.Options) }),
        Columns = experiment.Columns.Select(c => new { c.Key, Name = c.Name.Say(), c.Unit, c.Decimals, c.Scale, c.Calculated }),
        Graphs = experiment.Graphs.Select(g => new { g.Key, g.X, g.Y, Name = g.Name.Say(), Line = g.Line.Say(), g.SlopeUnit }),
        Prediction = new { Question = experiment.Prediction.Question.Say(), Options = Options(experiment.Prediction.Options) },
        Hints = experiment.Hints.Select(h => h.Say()), Questions = experiment.Questions.Select(q => q.Say())
    };

    private static IEnumerable<object> Options(IReadOnlyList<LabOption> options) => options.Select(o => new { o.Key, Name = o.Name.Say() });
}

// What the page sends. Never a reading: only settings, and the time on the student's own stopwatch.

public sealed record LabReadingRequest(Dictionary<string, JsonElement>? Settings, double? HandTime);
public sealed record LabTryRequest(string? Experiment, List<LabReadingRequest>? Rows, string? Prediction, string? Observation, string? Conclusion, bool Finish = false);
public sealed record LabNotes(Dictionary<string, JsonElement>? Settings, string? Prediction, string? Observation, string? Conclusion);

/// <summary>Everything about one attempt, whether it is saved or not. The tutor and the report read it too.</summary>
public sealed record LabState(LabExperiment Experiment, IReadOnlyList<LabRow> Rows, LabSettings Settings, string? Prediction, string? Observation, string? Conclusion, bool Finished)
{
    public const int MaxRows = 40;

    public IReadOnlyList<string> Missing()
    {
        var missing = new List<string>();
        if (Prediction is null) missing.Add("Prediction");
        if (Rows.Count < Experiment.MinimumRows) missing.Add("Rows");
        if (string.IsNullOrWhiteSpace(Conclusion)) missing.Add("Conclusion");
        return missing;
    }

    /// <summary>Findings that give the answer wait until the student has enough readings to see it in the table.</summary>
    public IReadOnlyList<LabFinding> Findings(bool all = false) => [.. Experiment.Findings(Rows).Where(f => all || Finished || !f.Reveals || Rows.Count >= Experiment.MinimumRows)];

    public IReadOnlyList<(LabGraph Graph, LabFit Fit)> Fits() => [.. Experiment.Graphs.Select(g => (g, Experiment.Fit(g, Rows))).Where(x => x.Item2 is not null).Select(x => (x.g, x.Item2!))];

    public LabOutcome? Outcome()
    {
        if (!Finished || Prediction is null) return null;
        var question = Experiment.Prediction;
        string Name(string key) => question.Options.First(o => o.Key == key).Name.Say();
        return new(Prediction == question.Right, Name(Prediction), Name(question.Right), question.Why.Say(), Experiment.Law.Say());
    }

    public LabView View(Guid? id = null, string? feedback = null, bool agreed = false) => new(id, Experiment.Id, Finished ? "Completed" : "Active", Settings.All, [.. Rows.Select(r => new LabRowView(r.Number, r.Settings.All, r.Values))],
        [.. Findings().Select(f => new LabFindingView(f.Kind.ToString(), f.Text.Say()))], [.. Fits().Select(x => new LabFitView(x.Fit.Graph, x.Fit.Slope, x.Fit.Intercept, x.Fit.Fits, x.Graph.Line.Say()))],
        Prediction, Observation ?? "", Conclusion ?? "", Missing(), Outcome(), feedback, agreed);
}
