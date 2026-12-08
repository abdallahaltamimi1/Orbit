using System.Text;
using System.Text.RegularExpressions;
using Orbit.Ai.Text;

namespace Orbit.Web.Ai.Admin;

/// <summary>
/// The pure, database-free part of curriculum extraction: find the table of contents inside a stored textbook, read it, and check
/// what a language model proposed against the printed text. Nothing here talks to a database or a model, so every rule can be tested
/// with plain strings.
///
/// The important rule is "never invent": a unit or lesson is only kept when its title really appears in the table of contents text.
/// </summary>
public static partial class CurriculumTocReader
{
    private const int MaxTocChars = 12000;
    // A contents page is near the front of a book. Dotted lines in exercises further on are never mistaken for it.
    private const int MaxFrontPage = 25;

    // A run of dots is how printed contents pages draw the line between a title and its page number.
    [GeneratedRegex(@"\.{6,}")] private static partial Regex LeaderRun();
    [GeneratedRegex(@"\s*\.{4,}\s*")] private static partial Regex LeaderSplit();
    // "Title 46" (a title that ends in a non-digit, then its page). "مسرد المصطلحات90" has no space and still works.
    [GeneratedRegex(@"^(?<title>.*?\D)\s*(?<page>\d{1,4})$")] private static partial Regex TitleAndPage();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"[^\p{L}\p{Nd}\s]+")] private static partial Regex Punctuation();
    // Words that start a unit or a lesson title. The check is on the normalised title (ة and ه are the same letter there).
    [GeneratedRegex(@"^(?:الوحده|unit|chapter|module)(?!\p{L})")] private static partial Regex UnitMarker();
    [GeneratedRegex(@"^(?:الدرس|lesson)(?!\p{L})")] private static partial Regex LessonMarker();

    // ---- 1. Find the table of contents ---------------------------------------------------------------------

    /// <summary>
    /// The table of contents of a book: the first run of front-of-book chunks that contain dotted leader lines. Returns null when the
    /// book has none (then the admin adds units by hand; nothing is guessed).
    /// </summary>
    public static TocText? FindTableOfContents(IReadOnlyList<BookChunk> chunks)
    {
        var withLeaders = chunks.Where(chunk => chunk.PageStart <= MaxFrontPage && LeaderRun().IsMatch(chunk.Text))
            .OrderBy(chunk => chunk.Ordinal).ToList();
        if (withLeaders.Count == 0) return null;

        // Keep the first group of neighbouring chunks (a contents list spans several chunks, with at most one chunk in between).
        var lastOrdinal = withLeaders[0].Ordinal;
        foreach (var next in withLeaders.Skip(1))
        {
            if (next.Ordinal - lastOrdinal > 2) break;
            lastOrdinal = next.Ordinal;
        }
        var parts = chunks.Where(chunk => chunk.Ordinal >= withLeaders[0].Ordinal && chunk.Ordinal <= lastOrdinal)
            .OrderBy(chunk => chunk.Ordinal).ToList();

        var text = ToWesternDigits(JoinOverlapping(parts.Select(part => part.Text)));
        if (text.Length > MaxTocChars) text = text[..MaxTocChars];
        return new TocText(text, parts.Min(part => part.PageStart), parts.Max(part => part.PageEnd));
    }

    /// <summary>
    /// Chunks overlap on purpose (the end of one is repeated at the start of the next, so a sentence is never cut). Joining them back
    /// into one text needs that repeated part removed, otherwise the same contents line would appear twice.
    /// </summary>
    public static string JoinOverlapping(IEnumerable<string> parts)
    {
        var joined = new StringBuilder();
        foreach (var part in parts)
        {
            if (joined.Length == 0) { joined.Append(part); continue; }
            var overlap = LongestOverlap(joined.ToString(), part);
            joined.Append(overlap > 0 ? part[overlap..] : " " + part);
        }
        return joined.ToString();
    }

    private static int LongestOverlap(string text, string next)
    {
        var longest = Math.Min(Math.Min(text.Length, next.Length), 600);
        for (var length = longest; length >= 25; length--)
            if (string.CompareOrdinal(text, text.Length - length, next, 0, length) == 0) return length;
        return 0;
    }

    /// <summary>Arabic-Indic digits (٠-٩) become 0-9, so page numbers can be compared. Letters are left untouched.</summary>
    public static string ToWesternDigits(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var ch in text)
            result.Append(ch is >= '٠' and <= '٩' ? (char)('0' + (ch - '٠')) : ch is >= '۰' and <= '۹' ? (char)('0' + (ch - '۰')) : ch);
        return result.ToString();
    }

    // ---- 2. Read it with a fixed pattern (used when the model is unavailable, and as a cross-check) ----------

    /// <summary>
    /// Every "title … page" pair of the contents, in printed order. Page markers include entries that are neither units nor lessons
    /// (an introduction, a glossary), because they tell where a lesson ends.
    /// </summary>
    public static IReadOnlyList<(string Title, int Page)> ReadLines(string tocText)
    {
        var lines = new List<(string, int)>();
        foreach (var raw in LeaderSplit().Split(tocText))
        {
            var segment = Spaces().Replace(raw.Trim(), " ");
            var match = TitleAndPage().Match(segment);
            if (!match.Success) continue;
            var title = match.Groups["title"].Value.Trim().TrimEnd(':', '-', '–', ' ');
            if (title.Length >= 2 && int.TryParse(match.Groups["page"].Value, out var page)) lines.Add((title, page));
        }
        return lines;
    }

    /// <summary>The units and lessons of a contents list, found by their words ("الوحدة", "الدرس", "Unit", "Lesson"). Anything else is left out.</summary>
    public static IReadOnlyList<TocEntry> ParseWithPattern(string tocText)
    {
        var entries = new List<TocEntry>();
        foreach (var (title, page) in ReadLines(tocText))
        {
            var kind = KindOf(title);
            if (kind is not null) entries.Add(new TocEntry(kind.Value, title, page));
        }
        return entries;
    }

    private static TocKind? KindOf(string title)
    {
        var normalized = ArabicText.Normalize(title).Trim();
        if (UnitMarker().IsMatch(normalized)) return TocKind.Unit;
        if (LessonMarker().IsMatch(normalized)) return TocKind.Lesson;
        return null;
    }

    // ---- 3. Let the model label the printed lines (it never writes a title) -----------------------------------

    /// <summary>The printed lines of a contents list, numbered from 1 in printed order. The model is shown these and labels them.</summary>
    public static IReadOnlyList<TocLine> NumberedLines(string tocText) =>
        ReadLines(tocText).Select((line, index) => new TocLine(index + 1, line.Title, line.Page)).ToList();

    // The model answers with a label per line number, for example {"1":"X","2":"U","3":"L"}. The pattern also accepts "2: U" and similar,
    // because small models vary the punctuation. Anything that is not "number, then U/L/X" is ignored.
    [GeneratedRegex(@"[""']?(?<n>\d{1,3})[""']?\s*[:=]\s*[""']?(?<role>[ULXulx])(?![\p{L}\p{Nd}])")] private static partial Regex RoleLabel();

    /// <summary>The labels found in the model's answer (line number to role), or null when the answer has none.</summary>
    public static IReadOnlyDictionary<int, TocRole>? ParseRoles(string reply)
    {
        var roles = new Dictionary<int, TocRole>();
        foreach (Match match in RoleLabel().Matches(reply))
        {
            var number = int.Parse(match.Groups["n"].Value);
            var role = char.ToUpperInvariant(match.Groups["role"].Value[0]) switch { 'U' => TocRole.Unit, 'L' => TocRole.Lesson, _ => TocRole.Skip };
            roles.TryAdd(number, role);   // the first label of a line wins
        }
        return roles.Count == 0 ? null : roles;
    }

    /// <summary>The units and lessons chosen from the lines, plus how many lines the printed words and the model disagreed about.</summary>
    public sealed record Classified(IReadOnlyList<TocEntry> Entries, int Disagreements);

    /// <summary>
    /// Decides what each printed line is. Because the titles come straight from the book's own lines, nothing can be invented: the
    /// model only chooses WHICH printed lines are units and lessons. A line that starts with an explicit word ("الوحدة", "الدرس",
    /// "Unit", "Lesson") is what that word says, even if the model said otherwise (those cases are counted so the reviewer is told).
    /// A line without such a word follows the model's label. Without any model labels only the explicit words are used.
    /// </summary>
    public static Classified Classify(IReadOnlyList<TocLine> lines, IReadOnlyDictionary<int, TocRole>? modelRoles)
    {
        var entries = new List<TocEntry>();
        var disagreements = 0;
        foreach (var line in lines)
        {
            TocRole? model = modelRoles is not null && modelRoles.TryGetValue(line.Number, out var labelled) ? labelled : null;
            var printed = KindOf(line.Title);
            var role = printed is not null ? (printed == TocKind.Unit ? TocRole.Unit : TocRole.Lesson) : model ?? TocRole.Skip;
            if (printed is not null && model is not null && model != role) disagreements++;
            if (role == TocRole.Skip) continue;
            entries.Add(new TocEntry(role == TocRole.Unit ? TocKind.Unit : TocKind.Lesson, line.Title, line.Page));
        }
        return new Classified(entries, disagreements);
    }

    // ---- 4. Build the hierarchy -----------------------------------------------------------------------------

    /// <summary>
    /// Turns a flat list (units, each followed by its lessons) into the proposal the admin reviews. Printed titles are kept exactly;
    /// the book's language decides which of the two title fields holds the original, and the other starts as a copy of it
    /// (the admin may add a translation; a translation is never made up here). A lesson before any unit is dropped.
    /// </summary>
    public static ExtractedCurriculum BuildHierarchy(IReadOnlyList<TocEntry> entries, string tocText, string bookLanguage)
    {
        var pageMarkers = ReadLines(tocText).Select(line => line.Page).Distinct().Order().ToList();
        var curriculum = new ExtractedCurriculum();
        ExtractedUnit? unit = null;
        foreach (var entry in entries)
        {
            var pageEnd = entry.Page is { } page ? PageBefore(pageMarkers, page) : null;
            if (entry.Kind == TocKind.Unit)
            {
                if (curriculum.Units.Any(existing => SameTitle(existing.TitleAr, entry.Title) || SameTitle(existing.TitleEn, entry.Title))) { unit = null; continue; }
                unit = new ExtractedUnit { Key = NewKey(), TitleAr = entry.Title, TitleEn = entry.Title, PageStart = entry.Page, PageEnd = pageEnd };
                curriculum.Units.Add(unit);
            }
            else if (unit is not null && !unit.Lessons.Any(existing => SameTitle(existing.TitleAr, entry.Title)))
            {
                unit.Lessons.Add(new ExtractedLesson { Key = NewKey(), TitleAr = entry.Title, TitleEn = entry.Title, PageStart = entry.Page, PageEnd = pageEnd });
            }
        }
        // A unit runs until its last lesson ends.
        foreach (var each in curriculum.Units.Where(each => each.Lessons.Count > 0 && each.Lessons[^1].PageEnd is not null))
            each.PageEnd = each.Lessons[^1].PageEnd;
        return curriculum;
    }

    /// <summary>The last page before the next printed page marker (so a lesson ends where the next contents entry begins).</summary>
    private static int? PageBefore(IReadOnlyList<int> markers, int page)
    {
        foreach (var marker in markers)
            if (marker > page) return marker - 1;
        return null;
    }

    private static string NewKey() => Guid.NewGuid().ToString("N")[..12];

    // ---- 5. Comparing titles (duplicate prevention) ----------------------------------------------------------

    /// <summary>Lower-cases, folds Arabic letter variants, drops punctuation and extra spaces. "الدرس الأول: القياس" and "الدرس الاول - القياس" match.</summary>
    public static string TitleKey(string title) =>
        Collapse(Punctuation().Replace(ArabicText.Normalize(title), " "));

    /// <summary>
    /// The part of a printed title after its numbering words ("الوحدة الأولى: القياس" gives "القياس"). A hand-typed node named just
    /// "القياس" then counts as the same unit, so extraction does not add a second copy.
    /// </summary>
    public static string CoreTitleKey(string title)
    {
        var colon = title.IndexOf(':');
        var core = colon > 0 && colon < title.Length - 1 && KindOf(title) is not null ? title[(colon + 1)..] : title;
        return TitleKey(core);
    }

    /// <summary>True when two titles are the same book entry (full titles match, or their cores match).</summary>
    public static bool SameTitle(string a, string b)
    {
        var fullA = TitleKey(a);
        var fullB = TitleKey(b);
        if (fullA.Length == 0 || fullB.Length == 0) return false;
        if (fullA == fullB) return true;
        var coreA = CoreTitleKey(a);
        var coreB = CoreTitleKey(b);
        return coreA.Length > 0 && (coreA == coreB || coreA == fullB || fullA == coreB);
    }

    private static string Collapse(string text) => Spaces().Replace(text, " ").Trim();
}
