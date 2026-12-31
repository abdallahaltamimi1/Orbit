using Orbit.Ai.Text;
using Orbit.Web.Lab.Experiments;

namespace Orbit.Web.Lab;

/// <summary>Every experiment of the laboratory. REGISTRY: the pages, the API, the tutor and the reports ask here and know no experiment by name.</summary>
public static class LabCatalog
{
    public static readonly IReadOnlyList<LabExperiment> All = [new NewtonSecondLaw(), new FreeFall(), new OhmsLaw(), new SimplePendulum(), new LightRays()];

    public static LabExperiment? Find(string? id) => All.FirstOrDefault(x => x.Id == id);

    /// <summary>The experiment for the title of a lesson, or null. The first experiment with the longest matching word wins, so "نيوتن الثاني" beats "حركة".</summary>
    public static LabExperiment? For(string? topic)
    {
        if (string.IsNullOrWhiteSpace(topic)) return null;
        var title = " " + ArabicText.Normalize(topic).ToLowerInvariant() + " ";
        return All.SelectMany(x => x.Topics.Select(word => (Experiment: x, Word: ArabicText.Normalize(word).ToLowerInvariant()))).Where(x => title.Contains(x.Word, StringComparison.Ordinal))
            .OrderByDescending(x => x.Word.Length).Select(x => x.Experiment).FirstOrDefault();
    }
}
