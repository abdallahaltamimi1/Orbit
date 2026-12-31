using System.Globalization;
using Microsoft.Extensions.Localization;
using Orbit.Ai.Security;
using Orbit.Ai.Text;
using Orbit.Web.Models;
using Orbit.Web.Resources;

namespace Orbit.Web.Ai.Chat;

/// <summary>
/// Turns "where can I find my timetable?" into a link to the real page. The chatbot never invents a URL: it can only point to
/// an entry of the person's own sidebar (<see cref="WorkspaceNavigation"/>, the single list of existing routes for each role).
/// Matching is deliberately simple and predictable: the words of a page's name (in Arabic or English, or another common name of it) must appear in the question.
/// The destination page still checks permissions itself, so a link grants nothing.
/// </summary>
public sealed class ChatNavigator(IStringLocalizer<SharedResource> labels)
{
    private const int MaxLinks = 3;
    private const int MinWordLength = 3;
    /// <summary>Share of a page name's words that must appear in the question ("Academic years" needs both words).</summary>
    private const double MinWordShare = 0.6;

    private static readonly string[] Cultures = ["ar", "en"];

    /// <summary>
    /// Other names people use for a page. The sidebar has one name per language ("My Schedule"), but the same page is also asked for as "timetable".
    /// These names only help to find the page; the link still shows the sidebar's name.
    /// </summary>
    private static IEnumerable<string> OtherNames(string key) =>
        key == "Nav.Timetable" ? NavigationRegistry.AliasesFor(key) : [];

    /// <summary>Up to three links for pages that match the question; empty when nothing matches.</summary>
    public IReadOnlyList<ChatLink> Match(AiPrincipal who, string question)
    {
        var questionWords = ArabicText.Tokenize(question).ToHashSet();
        if (questionWords.Count == 0) return [];

        var matches = new List<(ChatLink Link, double Share, int Hits)>();
        foreach (var item in PagesFor(who))
        {
            var best = Cultures.Select(culture => LabelIn(item.Key, culture)).Concat(OtherNames(item.Key))
                .Select(name => Score(name, questionWords)).MaxBy(score => score.Share);
            if (best.Hits > 0 && best.Share >= MinWordShare)
                matches.Add((new ChatLink(LabelIn(item.Key, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName), item.Href), best.Share, best.Hits));
        }
        return matches.OrderByDescending(m => m.Share).ThenByDescending(m => m.Hits)
            .Select(m => m.Link).DistinctBy(link => link.Href).Take(MaxLinks).ToList();
    }

    /// <summary>One page of the person's own sidebar by its key; null when this person does not have it.</summary>
    public ChatLink? Link(AiPrincipal who, string key) =>
        PagesFor(who).FirstOrDefault(item => item.Key == key) is { } item ? new ChatLink(labels[item.Key].Value, item.Href) : null;

    /// <summary>The keys of the person's own sidebar.</summary>
    public IReadOnlyList<string> Keys(AiPrincipal who) => PagesFor(who).Select(item => item.Key).Distinct().ToList();

    /// <summary>The key of the sidebar entry an address belongs to. The address comes from the browser and only chooses among the person's own entries.</summary>
    public static string? KeyOf(AiPrincipal who, string? path) => string.IsNullOrEmpty(path) || path.Length > 300 ? null
        : WorkspaceNavigation.Current([new NavGroup(null, PagesFor(who).ToList())], path)?.Key;

    /// <summary>The pages of the person's own sidebar. The school id comes from the server-side identity, never from the browser.</summary>
    internal static IEnumerable<NavItem> PagesFor(AiPrincipal who, bool includeMaterials = false)
    {
        var role = who.Role switch
        {
            AiRole.Student => "student",
            AiRole.Teacher => "teacher",
            AiRole.SchoolAdmin => "school",
            AiRole.PlatformAdmin => "admin",
            _ => null
        };
        if (role is null) return [];
        Guid? schoolId = Guid.TryParse(who.SchoolId, out var id) ? id : null;
        // Students linked to one school see the school pages; school admins with one clear school see the school AI page.
        // A teacher without a school has no reports, so the assistant does not suggest that page either.
        var (_, groups) = WorkspaceNavigation.For(role, schoolId, schoolAiEnabled: who.Role == AiRole.SchoolAdmin && schoolId is not null,
            learningMaterials: includeMaterials && schoolId is not null, teacherReports: schoolId is not null);
        var pages = groups.SelectMany(group => group.Items);
        return who.Role == AiRole.Student && schoolId is not null ? pages.Concat(WorkspaceNavigation.EnrolledStudentPages) : pages;
    }

    private static (double Share, int Hits) Score(string label, HashSet<string> questionWords)
    {
        var words = ArabicText.Tokenize(label).Where(word => word.Length >= MinWordLength).Distinct().ToList();
        if (words.Count == 0) return (0, 0);
        var hits = words.Count(word => questionWords.Any(question => SameWord(question, word)));
        return ((double)hits / words.Count, hits);
    }

    /// <summary>The same word, or the same word with a different ending ("manage" and "management", "plan" and "planner").</summary>
    private static bool SameWord(string question, string label) =>
        question == label || (question.Length >= 4 && label.Length >= 4 && (question.StartsWith(label) || label.StartsWith(question)));

    /// <summary>The page name in one language. The localizer follows the current culture, so it is switched for a moment.</summary>
    internal string LabelIn(string key, string culture)
    {
        var original = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo(culture);
            return labels[key].Value;
        }
        finally { CultureInfo.CurrentUICulture = original; }
    }
}
