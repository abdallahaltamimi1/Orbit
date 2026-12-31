using System.Globalization;
using System.Text.Json;

namespace Orbit.Web.Lab;

/// <summary>A sentence in both languages. The text of an experiment stands beside its physics, so a new experiment is one class and nothing else.</summary>
public sealed record LabText(string Ar, string En)
{
    public string Say() => Say(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
    public string Say(string language) => language == "en" ? En : Ar;
}

/// <summary>Something the student can change.</summary>
/// <param name="Scale">Stored values are SI; the page shows value × Scale in <paramref name="Unit"/> (0.05 kg is shown as 50 g).</param>
public sealed record LabVariable(string Key, LabText Name, double Min, double Max, double Step, double Default, string Unit, double Scale = 1, int Decimals = 0);
public sealed record LabOption(string Key, LabText Name);
public sealed record LabChoice(string Key, LabText Name, IReadOnlyList<LabOption> Options);

/// <summary>A column of the table: read from an instrument, or calculated from what was read.</summary>
public sealed record LabColumn(string Key, LabText Name, string Unit, int Decimals, double Scale = 1, bool Calculated = false);

/// <summary>A graph of two columns or variables. <paramref name="Line"/> tells what the slope of a straight line means here;
/// it is empty for a curve, where a slope would mean nothing.</summary>
public sealed record LabGraph(string Key, string X, string Y, LabText Name, LabText Line, string SlopeUnit = "")
{
    public bool IsCurve => Line.En.Length == 0;
}

/// <summary>One question before the experiment. <paramref name="Right"/> is shown only after the student has finished.</summary>
public sealed record LabPrediction(LabText Question, IReadOnlyList<LabOption> Options, string Right, LabText Why);

public enum LabFindingKind { Result, Mistake, Unexpected, Tip }
/// <param name="Reveals">The sentence gives the answer that the student should find. A hint never uses it.</param>
public sealed record LabFinding(LabFindingKind Kind, LabText Text, bool Reveals = false);

/// <summary>A straight line through the points of a graph.</summary>
public sealed record LabFit(string Graph, double Slope, double Intercept, double Fits, int Points);

/// <summary>One run: the settings, and what the instruments showed. A value is null when an instrument had nothing to show.</summary>
public sealed record LabRow(int Number, LabSettings Settings, IReadOnlyDictionary<string, double?> Values)
{
    public double? this[string key] => Values.GetValueOrDefault(key);
}

/// <summary>Checked settings of an experiment: every number is inside its range and on a step of its control.</summary>
public sealed class LabSettings
{
    private readonly Dictionary<string, double> numbers = [];
    private readonly Dictionary<string, string> choices = [];

    public double Number(string key) => numbers[key];
    public string Choice(string key) => choices[key];
    public IReadOnlyDictionary<string, object> All => numbers.Select(x => (x.Key, (object)x.Value)).Concat(choices.Select(x => (x.Key, (object)x.Value))).ToDictionary(x => x.Key, x => x.Item2);
    public int Changed(LabSettings other) => numbers.Count(x => Math.Abs(other.numbers[x.Key] - x.Value) > 1e-9) + choices.Count(x => other.choices[x.Key] != x.Value);

    /// <summary>Reads what a browser sent. Missing values get their default; a value that no control can produce makes the whole request invalid (null).</summary>
    public static LabSettings? Read(LabExperiment experiment, IReadOnlyDictionary<string, JsonElement>? sent)
    {
        sent ??= new Dictionary<string, JsonElement>();
        var settings = new LabSettings();
        foreach (var variable in experiment.Variables)
        {
            if (!sent.TryGetValue(variable.Key, out var value)) { settings.numbers[variable.Key] = variable.Default; continue; }
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var number) || number < variable.Min - 1e-9 || number > variable.Max + 1e-9) return null;
            var steps = Math.Round((number - variable.Min) / variable.Step);
            settings.numbers[variable.Key] = Math.Round(variable.Min + steps * variable.Step, 6);
        }
        foreach (var choice in experiment.Choices)
        {
            if (!sent.TryGetValue(choice.Key, out var value)) { settings.choices[choice.Key] = choice.Options[0].Key; continue; }
            if (value.ValueKind != JsonValueKind.String || choice.Options.All(o => o.Key != value.GetString())) return null;
            settings.choices[choice.Key] = value.GetString()!;
        }
        return sent.Keys.All(key => settings.numbers.ContainsKey(key) || settings.choices.ContainsKey(key)) ? settings : null;
    }
}

/// <summary>
/// One experiment. TEMPLATE METHOD pattern: this class owns what is the same for every experiment (checking for enough readings, for changing one thing at a
/// time, fitting lines), and each experiment fills in its own variables, formula and explanations. To add an experiment, also of another subject, write one such
/// class, add it to <see cref="LabCatalog"/>, and give it a scene with the same id in wwwroot/physics-lab/src/experiments.
/// </summary>
public abstract class LabExperiment
{
    public abstract string Id { get; }
    public virtual string Subject => "physics";
    public abstract LabText Title { get; }
    public abstract LabText Aim { get; }
    /// <summary>What to do, in the order of <see cref="LabProgress"/>.</summary>
    public abstract LabText HowTo { get; }
    public abstract IReadOnlyList<LabVariable> Variables { get; }
    public virtual IReadOnlyList<LabChoice> Choices => [];
    public abstract IReadOnlyList<LabColumn> Columns { get; }
    public abstract IReadOnlyList<LabGraph> Graphs { get; }
    public abstract LabPrediction Prediction { get; }
    /// <summary>From a small push to a clear direction, but never the answer itself.</summary>
    public abstract IReadOnlyList<LabText> Hints { get; }
    /// <summary>Questions that make the student think about the setup in front of them.</summary>
    public abstract IReadOnlyList<LabText> Questions { get; }
    /// <summary>The physics in words, for the end of the experiment and as the source of the tutor.</summary>
    public abstract LabText Law { get; }
    /// <summary>Words in the title of a lesson that this experiment belongs to.</summary>
    public abstract IReadOnlyList<string> Topics { get; }
    public virtual int MinimumRows => 4;
    /// <summary>The student may time this experiment with a stopwatch in the hand as well.</summary>
    public virtual bool HandTimed => false;

    /// <summary>What the instruments show for these settings, and what follows from it.</summary>
    public IReadOnlyDictionary<string, double?> Measure(LabSettings settings, double? handTime = null)
    {
        var values = new Dictionary<string, double?>();
        Read(settings, values);
        if (HandTimed) values["hand"] = handTime is > 0 and < 600 ? LabPhysics.Reading(handTime.Value, 0.01) : null;
        return values;
    }

    /// <summary>Fills in the instruments first, then the calculated columns from those readings, as a student does on paper.</summary>
    protected abstract void Read(LabSettings settings, Dictionary<string, double?> values);

    /// <summary>What the readings show, and what went wrong. Always calculated from the readings themselves.</summary>
    public IReadOnlyList<LabFinding> Findings(IReadOnlyList<LabRow> rows)
    {
        var found = new List<LabFinding>();
        if (rows.Count == 0) return found;
        for (var i = 1; i < rows.Count; i++)
            if (rows[i].Settings.Changed(rows[i - 1].Settings) > 1)
            {
                found.Add(new(LabFindingKind.Mistake, new($"بين القراءتين {i} و{i + 1} تغيّر أكثر من شيء واحد. غيّر عاملًا واحدًا في كل مرة لتعرف أثره.", $"Between readings {i} and {i + 1} more than one thing changed. Change one thing at a time to see its effect.")));
                break;
            }
        found.AddRange(Explain(rows));
        return found;
    }

    protected abstract IEnumerable<LabFinding> Explain(IReadOnlyList<LabRow> rows);

    /// <summary>The line of a graph, or null while there are fewer than three different points or the points should not be on one line.</summary>
    public LabFit? Fit(LabGraph graph, IReadOnlyList<LabRow> rows)
    {
        if (graph.IsCurve) return null;
        var points = Comparable(graph, rows).Select(r => (X: Value(r, graph.X), Y: Value(r, graph.Y))).Where(p => p is { X: not null, Y: not null }).Select(p => (X: p.X!.Value, Y: p.Y!.Value)).Distinct().ToList();
        if (points.Select(p => p.X).Distinct().Count() < 3) return null;
        var (mx, my) = (points.Average(p => p.X), points.Average(p => p.Y));
        var (sxx, sxy, syy) = (points.Sum(p => (p.X - mx) * (p.X - mx)), points.Sum(p => (p.X - mx) * (p.Y - my)), points.Sum(p => (p.Y - my) * (p.Y - my)));
        var slope = sxy / sxx;
        return new(graph.Key, slope, my - slope * mx, syy < 1e-15 ? 1 : sxy * sxy / (sxx * syy), points.Count);
    }

    /// <summary>The rows that may share one line: by default those with the same choices as the last one.</summary>
    protected virtual IEnumerable<LabRow> Comparable(LabGraph graph, IReadOnlyList<LabRow> rows) => rows.Count == 0 ? [] : rows.Where(r => Choices.All(c => r.Settings.Choice(c.Key) == rows[^1].Settings.Choice(c.Key)));

    public double? Value(LabRow row, string key) => row.Values.TryGetValue(key, out var value) ? value : Variables.Any(v => v.Key == key) ? row.Settings.Number(key) : null;

    protected static LabFinding Result(string ar, string en) => new(LabFindingKind.Result, new(ar, en), Reveals: true);
    protected static LabFinding Mistake(string ar, string en) => new(LabFindingKind.Mistake, new(ar, en));
    protected static LabFinding Unexpected(string ar, string en) => new(LabFindingKind.Unexpected, new(ar, en), Reveals: true);
    protected static LabFinding Tip(string ar, string en) => new(LabFindingKind.Tip, new(ar, en));
    /// <summary>A number for a sentence: always with a point and Latin digits, as on the instruments.</summary>
    protected static string N(double value, int decimals) => value.ToString("F" + decimals, CultureInfo.InvariantCulture);
}
