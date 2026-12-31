using System.Globalization;
using Orbit.Ai.Security;
using Orbit.Ai.Text;
using Orbit.Web.Ai.Chat;

namespace Orbit.Web.Ai.Records;

/// <summary>
/// Role-Based AI: read-only answers from ORBIT's own records.
///
/// The shape of the design, in one place:
///   - A RECORD TOOL is ordinary server code: a fixed, read-only query for one role, written with the existing access services. It receives
///     the server-resolved identity (never the browser's), re-checks the person's scope in the database on every call, and returns a small
///     typed result. The AI never writes queries and never sees the database.
///   - Every count, total and figure is computed by the tool's query, not by the model.
///   - Arguments are words the person used ("class 9A", "Sara", "last week"); the tool resolves them ONLY against options it builds from the
///     person's own scope. Anything outside that scope is simply not found.
/// </summary>
public enum RecordValueKind { Text, Person, Number, Date, Status }

/// <summary>A column of a result table. Labels in both interface languages.</summary>
public sealed record RecordColumn(string Key, string LabelAr, string LabelEn, RecordValueKind Kind = RecordValueKind.Text)
{
    public string Label(string language) => language == "ar" ? LabelAr : LabelEn;
}

/// <summary>A figure computed by the backend query (a count, a total, a percentage).</summary>
public sealed record RecordFact(string Key, string LabelAr, string LabelEn, string Value, RecordValueKind Kind = RecordValueKind.Number)
{
    public string Label(string language) => language == "ar" ? LabelAr : LabelEn;
}

/// <summary>One page of a tool's result. <see cref="TotalRows"/> is the full count; rows beyond the page are never dropped silently.</summary>
public sealed record RecordResult(
    string Tool,
    string TitleAr,
    string TitleEn,
    IReadOnlyList<RecordColumn> Columns,
    IReadOnlyList<IReadOnlyDictionary<string, string>> Rows,
    IReadOnlyList<RecordFact> Facts,
    int TotalRows,
    int Page,
    int PageSize,
    IReadOnlyList<ChatLink> Links,
    string? ScopeAr = null,
    string? ScopeEn = null)
{
    /// <summary>What a reader must know to understand the figures, for example what is not counted. Already in the language of the answer.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
    public string Title(string language) => language == "ar" ? TitleAr : TitleEn;
    public string? Scope(string language) => language == "ar" ? ScopeAr : ScopeEn;
    public int FirstRow => TotalRows == 0 ? 0 : (Page - 1) * PageSize + 1;
    public int LastRow => Math.Min(TotalRows, (Page - 1) * PageSize + Rows.Count);
    public bool HasMore => LastRow < TotalRows;
    /// <summary>
    /// True when a list result has no rows (a figures-only result such as an overview is never "empty"). Decided by the backend query alone:
    /// an empty result is stated by the server, and no model is asked to word it.
    /// </summary>
    public bool IsEmpty => Columns.Count > 0 && TotalRows == 0;
    /// <summary>One sentence that answers a "who has the most" question directly, for the text above the table. Written by the server from the rows.</summary>
    public string? LeadAr { get; init; }
    public string? LeadEn { get; init; }
    public string? Lead(string language) => language == "ar" ? LeadAr : LeadEn;
}

/// <summary>What a tool call produced: a result, a question back to the person (ambiguous or missing choice), or "not in your records".</summary>
public sealed record RecordOutcome(RecordResult? Result, string? ClarificationAr = null, string? ClarificationEn = null, IReadOnlyList<string>? Options = null)
{
    public static RecordOutcome Ok(RecordResult result) => new(result);
    public static RecordOutcome Ask(string ar, string en, IReadOnlyList<string>? options = null) => new(null, ar, en, options);
}

/// <summary>A parameter a tool understands. The description is shown to the routing model (English, short).</summary>
public sealed record RecordParameter(string Name, string Description);

/// <summary>The server-resolved caller of a tool. Built from the authenticated identity; nothing here comes from the browser.</summary>
public sealed record RecordContext(AiPrincipal Who, Guid UserId, Guid? SchoolId, string Language, DateTime UtcNow)
{
    public bool Arabic => Language == "ar";
    public string T(string ar, string en) => Arabic ? ar : en;
}

/// <summary>The arguments of one call: free words from the question, resolved by the tool inside the person's scope, plus the page.</summary>
/// <param name="Everything">Every row instead of one page, because the rows are sorted, counted or filtered first (<see cref="RecordRefine"/>).</param>
public sealed record RecordArguments(IReadOnlyDictionary<string, string> Values, int Page = 1, bool Everything = false)
{
    public static readonly RecordArguments None = new(new Dictionary<string, string>());
    public string? this[string name] => Values.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
}

/// <summary>A read-only query for one role. Implementations re-check the caller's scope in the database on every call.</summary>
public interface IRecordTool
{
    /// <summary>Stable name, e.g. "teacher.classes".</summary>
    string Name { get; }
    AiRole Role { get; }
    /// <summary>One English sentence for the routing model and the embedding fallback.</summary>
    string Purpose { get; }
    IReadOnlyList<RecordParameter> Parameters { get; }
    /// <summary>The keys of the columns that may be sorted, counted or filtered. Empty: the result has no table to do that with.</summary>
    IReadOnlyList<string> Columns => [];
    Task<RecordOutcome> RunAsync(RecordContext context, RecordArguments arguments, CancellationToken ct);
}

/// <summary>Which tools a role may use. The only place the role-to-tool mapping is decided.</summary>
public sealed class RecordToolRegistry(IEnumerable<IRecordTool> tools)
{
    private readonly IReadOnlyList<IRecordTool> _tools = tools.ToList();
    public IReadOnlyList<IRecordTool> For(AiRole role) => _tools.Where(t => t.Role == role).ToList();
    public IRecordTool? Find(AiRole role, string? name) => _tools.FirstOrDefault(t => t.Role == role && string.Equals(t.Name, name, StringComparison.Ordinal));
}

/// <summary>Options of the records feature (Orbit:Ai:Records).</summary>
public sealed class RecordOptions
{
    public const string SectionName = "Orbit:Ai:Records";
    /// <summary>Off by default. Allowed only in Development and the isolated AreaMigrationTest environment (checked at start-up).</summary>
    public bool Enabled { get; set; }
    /// <summary>Rows per page. A larger result is paged, and the reply says so.</summary>
    public int PageSize { get; set; } = 25;

    /// <summary>
    /// Let the model write the wording of a records answer (placeholders only, checked by RecordAnswerValidator, plain result when refused).
    /// Off = the server's exact plain answer is shown with no second model call; the model still routes the question. Default on.
    /// </summary>
    public bool ModelWording { get; set; } = true;
}

/// <summary>Helpers every tool uses to resolve the person's words against their OWN options, and to page results.</summary>
public static class RecordArgs
{
    /// <summary>
    /// Picks one option for the person's words: an exact match (letters only, Arabic normalized, case ignored) or the single option that
    /// contains them. Returns null with the candidates when nothing or several match. Options are always the person's own scope, so a name
    /// outside it can never be resolved.
    /// </summary>
    public static (T? Match, IReadOnlyList<T> Candidates) Resolve<T>(string? words, IReadOnlyList<T> options, Func<T, string> label) where T : class
    {
        if (string.IsNullOrWhiteSpace(words)) return (null, options);
        var key = Key(words);
        if (key.Length == 0) return (null, options);
        var exact = options.Where(o => Key(label(o)) == key).ToList();
        if (exact.Count == 1) return (exact[0], exact);
        var containing = options.Where(o => Key(label(o)).Contains(key, StringComparison.Ordinal)).ToList();
        if (containing.Count == 1) return (containing[0], containing);
        // Every word of the request appears in the option ("أحمد علي" for "أحمد محمد علي").
        var words2 = Tokens(words);
        var allWords = options.Where(o => { var t = Tokens(label(o)); return words2.All(w => t.Contains(w)); }).ToList();
        if (allWords.Count == 1) return (allWords[0], allWords);
        if (containing.Count + allWords.Count == 0)
        {
            var translated = options.Where(o => SubjectNames.Holds(label(o), words) || Chat.ClassNames.Same(label(o), words)).ToList();
            return translated.Count == 1 ? (translated[0], translated) : (null, translated);
        }
        return (null, containing.Count > 1 ? containing : allWords.Count > 1 ? allWords : []);
    }

    /// <summary>The comparison key of a label: normalized Arabic, lower-case Latin, letters and digits only.</summary>
    public static string Key(string text) => new(ArabicText.Normalize(text).Where(char.IsLetterOrDigit).ToArray());

    private static HashSet<string> Tokens(string text) =>
        System.Text.RegularExpressions.Regex.Matches(ArabicText.Normalize(text), @"[\p{L}\p{N}]+").Select(m => m.Value).ToHashSet(StringComparer.Ordinal);

    /// <summary>A date range from "yyyy-MM-dd" words, defaulting to the last <paramref name="defaultDays"/> days; at most one year.</summary>
    public static (DateOnly From, DateOnly To, string? Problem) Dates(string? from, string? to, DateTime utcNow, int defaultDays = 30)
    {
        var today = DateOnly.FromDateTime(utcNow);
        DateOnly? Parse(string? s) => DateOnly.TryParseExact((s ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        var end = Parse(to) ?? today;
        var start = Parse(from) ?? end.AddDays(-(defaultDays - 1));
        if ((from is not null && Parse(from) is null) || (to is not null && Parse(to) is null)) return (start, end, "date");
        if (start > end) (start, end) = (end, start);
        if (end.DayNumber - start.DayNumber > 366) start = end.AddDays(-366);
        return (start, end, null);
    }

    public static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static string Date(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    public static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>One page of an already-ordered list (the backend computed <paramref name="all"/>); never silently truncated: the total is kept.</summary>
    public static (IReadOnlyList<T> Page, int Total, int PageNumber) Page<T>(IReadOnlyList<T> all, int page, int size)
    {
        var pages = Math.Max(1, (int)Math.Ceiling(all.Count / (double)size));
        var p = Math.Clamp(page, 1, pages);
        return (all.Skip((p - 1) * size).Take(size).ToList(), all.Count, p);
    }

    /// <summary>One page, or every row when the caller still has to sort, count or filter them.</summary>
    public static (IReadOnlyList<T> Page, int Total, int PageNumber) Page<T>(IReadOnlyList<T> all, RecordArguments arguments, int size) =>
        arguments.Everything ? (all, all.Count, 1) : Page(all, arguments.Page, size);

    private const int MaxOptions = 15;

    /// <summary>The "which one?" question for an ambiguous or missing choice.</summary>
    /// <param name="whatAr">With the article, for example "الشعبة".</param>
    /// <param name="unknown">What the person wrote when nothing has that name. The answer says so, before it offers what there is.</param>
    public static RecordOutcome AskChoice(RecordContext c, string whatAr, string whatEn, IEnumerable<string> candidates, string? unknown = null)
    {
        var all = candidates.Distinct().ToList();
        if (all.Count == 0) return RecordOutcome.Ask($"لم أجد {whatAr} بهذا الاسم ضمن سجلاتك.", $"I could not find that {whatEn} in your records.");
        var (ar, en) = unknown is null ? ("", "") : ($"لم أجد «{unknown}» ضمن سجلاتك. ", $"I could not find \"{unknown}\" in your records. ");
        var more = all.Count > MaxOptions ? (Ar: $" هذه أول {MaxOptions} من {all.Count}، ويمكنك كتابة الاسم.", En: $" These are the first {MaxOptions} of {all.Count}. You can also write the name.") : (Ar: "", En: "");
        return RecordOutcome.Ask($"{ar}اختر {whatAr}:{more.Ar}", $"{en}Which {whatEn} do you mean?{more.En}", all.Take(MaxOptions).ToList());
    }
}
