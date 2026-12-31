using Orbit.Ai.Text;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Lab;

namespace Orbit.Web.Data;

/// <summary>Conservative topic matching when local embeddings are unavailable. A phrase never matches part of a word.</summary>
public static class StudyTopic
{
    private static readonly string[][] Names =
    [
        ["momentum", "الزخم", "كمية الحركة"],
        ["linear momentum", "الزخم الخطي", "كمية الحركة الخطية"],
        ["angular momentum", "الزخم الزاوي", "كمية الحركة الزاوية"],
        ["conservation of momentum", "حفظ الزخم", "حفظ كمية الحركة"],
        ["fractions", "fraction", "الكسور", "كسر"],
        ["motion", "الحركة"], ["measurement units", "units of measurement", "وحدات القياس"],
        ["international system of units", "si units", "النظام الدولي للوحدات"],
        ["newton", "نيوتن", "قوانين نيوتن", "newton's laws", "newton laws"], ["energy", "الطاقة"], ["waves", "الموجات", "الأمواج"],
        ["electric circuits", "electric circuit", "الدوائر الكهربائية", "الدارات الكهربائية"],
        ["newton's second law", "newton second law", "قانون نيوتن الثاني", "القانون الثاني لنيوتن"],
        ["free fall", "السقوط الحر"], ["pendulum", "البندول", "بندول", "النواس"],
        ["ohm's law", "ohm law", "قانون أوم"], ["refraction", "انكسار الضوء"], ["reflection of light", "انعكاس الضوء"]
    ];

    private static string Phrase(string text) => " " + string.Join(' ', ArabicText.Tokenize(text, dropStopWords: false)) + " ";

    // A match must be in a title or an explicit lesson field. Shared unit names,
    // tags, the explanation and incidental references in a post are not enough.
    public static int TitleMatch(string topic, string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return 0;
        var wanted = Phrase(topic);
        var actual = Phrase(title);
        if (wanted.Length < 4 || actual.Length < 4) return 0;
        if (actual == wanted) return 2;
        var aliases = Names.FirstOrDefault(group => group.Any(name => Phrase(name) == wanted));
        if (aliases is not null && aliases.Any(name => Phrase(name) == actual)) return 2;
        return actual.Contains(wanted, StringComparison.Ordinal) ||
            aliases?.Any(name => actual.Contains(Phrase(name), StringComparison.Ordinal)) == true ? 1 : 0;
    }

    public static bool Matches(string topic, string title) => TitleMatch(topic, title) > 0;

    public static LabExperiment? Experiment(string subject, string topic)
    {
        if (!CurriculumSubjectCodes.Same(subject, "physics")) return null;
        var text = Phrase(topic);
        if (Matches("pendulum", topic)) return LabCatalog.Find("pendulum");
        if (Matches("newton", topic))
            return Matches("Newton's second law", topic) ? LabCatalog.Find("newton") : null;
        return LabCatalog.All.SelectMany(lab => lab.Topics.Select(word => (lab, term: Phrase(word))))
            .Where(x => x.term.Length > 3 && text.Contains(x.term, StringComparison.Ordinal))
            .OrderByDescending(x => x.term.Length).Select(x => x.lab).FirstOrDefault();
    }
}
