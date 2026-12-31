using System.Globalization;
using System.Text.RegularExpressions;
using Orbit.Ai.Security;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Records;

/// <summary>
/// The days that words such as "last week" or "هالشهر" mean. The server calculates them, so no model does calendar arithmetic. Words that name no period are never
/// ignored: the person is asked, because figures for other days would look like an answer to the question.
/// </summary>
public sealed partial record RecordPeriod(DateOnly From, DateOnly To)
{
    public const string Name = "period";
    public static readonly RecordParameter Parameter = new(Name,
        "today, yesterday, tomorrow, this_week, last_week, next_week, this_month, last_month, this_year, last_N_days, next_N_days, or yyyy-MM-dd..yyyy-MM-dd (empty when no time is named)");

    public string Text => From == To ? RecordArgs.Date(From) : $"{RecordArgs.Date(From)} – {RecordArgs.Date(To)}";
    public bool Holds(DateOnly day) => day >= From && day <= To;
    public bool Holds(DateTimeOffset moment) => Holds(LocalDay(moment.UtcDateTime));

    /// <summary>The day in Amman. A record of 00:30 local time belongs to that day, although it is still the day before in UTC.</summary>
    public static DateOnly LocalDay(DateTime utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), AmmanTime.Zone));

    /// <summary>The period a person named, null when none was named, or the question to ask when the words are unclear.</summary>
    public static (RecordPeriod? Period, RecordOutcome? Ask) Read(RecordContext c, RecordArguments a)
    {
        if (a[Name] is { } words)
            return Parse(words, LocalDay(c.UtcNow), c.Who.Role) is { } named ? (named, null) : (null, Unclear(c, words));
        if (a["from"] is null && a["to"] is null) return (null, null);
        var (from, to, problem) = RecordArgs.Dates(a["from"], a["to"], c.UtcNow);
        return problem is null ? (new(from, to), null) : (null, Unclear(c, $"{a["from"]} {a["to"]}".Trim()));
    }

    /// <summary>The days that a whole question names without doubt: "last month", "هالأسبوع", "آخر 10 أيام". Null for everything else. A school year is no such period, because every list is about one already.</summary>
    /// <remarks>"آخر شهر" means the month up to now, and "الشهر الماضي" the calendar month before.</remarks>
    internal static string? Named(string words)
    {
        if (LastFew().Match(words) is { Success: true } few)
        {
            var unit = few.Groups["unit"].Value;
            var number = few.Groups["number"].Success ? int.Parse(Digits(few.Groups["number"].Value), CultureInfo.InvariantCulture) : unit is "اسبوعين" or "شهرين" or "يومين" ? 2 : 1;
            return $"last_{number * (unit.StartsWith("week") || unit.StartsWith("اسب") || unit.StartsWith("اساب") ? 7 : unit.StartsWith("month") || unit.StartsWith("شه") || unit.StartsWith("اشه") ? 30 : 1)}_days";
        }
        return OneSpan().Match(words) is { Success: true } one ? one.Value.Trim() : null;
    }

    /// <summary>Every period of a comparison: "this month against last month", "اليوم مقابل امبارح".</summary>
    internal static IReadOnlyList<(string Words, int At)> AllNamed(string words) => OneSpan().Matches(words).Concat(Today().Matches(words)).Select(m => (m.Value.Trim(), m.Index)).ToList();
    [GeneratedRegex(@"(?<![\p{L}\d])(today|اليوم|هاليوم)(?![\p{L}\d])")] private static partial Regex Today();
    [GeneratedRegex(@"(?<![\p{L}\d])([بلو]?اخر|خلال)( (?<number>\d{1,3}))? (?<unit>يومين|ايام|يوم|اسبوعين|اسابيع|اسبوع|شهرين|شهور|اشهر|شهر)(?![\p{L}\d])|(?<![\p{L}\d])(last|past|previous) (?<number>\d{1,3}) (?<unit>days|weeks|months)(?![\p{L}\d])")] private static partial Regex LastFew();
    [GeneratedRegex(@"(?<![\p{L}\d])((last|past|previous|this|next) (week|month)|yesterday|امبارح|مبارح|هال(اسبوع|شهر)|(هذا|هاد) ال(اسبوع|شهر)|(ال|بال|لل)(اسبوع|شهر) (هذا|الماضي|الفايت|اللي فات|اللي راح|القادم|الجاي))(?![\p{L}\d])")] private static partial Regex OneSpan();

    private static RecordOutcome Unclear(RecordContext c, string words) => RecordOutcome.Ask($"لم أفهم الفترة «{words}». اختر فترة:", $"I did not understand the period \"{words}\". Choose one:",
        [c.T("هذا الأسبوع", "This week"), c.T("الأسبوع الماضي", "Last week"), c.T("هذا الشهر", "This month"), c.T("الشهر الماضي", "Last month"), c.T("آخر 30 يومًا", "Last 30 days")]);

    internal static RecordPeriod? Parse(string words, DateOnly today, AiRole role)
    {
        var days = Regex.Matches(words, @"\d{4}-\d{2}-\d{2}").Select(m => DateOnly.TryParseExact(m.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : (DateOnly?)null).ToList();
        if (days.Count is 1 or 2) return days.Any(d => d is null) ? null : new(days.Min()!.Value, days.Max()!.Value);
        var key = RecordArgs.Key(Digits(words));
        bool Is(params string[] names) => names.Any(n => key.Contains(RecordArgs.Key(n), StringComparison.Ordinal));
        if (Counted(key) is { } counted) return counted.Forward ? new(today, today.AddDays(counted.Days - 1)) : new(today.AddDays(1 - counted.Days), today);
        var past = Is("last", "previous", "الماضي", "الماضيه", "الفائت", "الفايت", "السابق", "اللي فات", "اللي راح", "المنصرم");
        var next = Is("next", "coming", "القادم", "الجاي", "المقبل");
        if (Is("yesterday", "امبارح", "مبارح", "أمس")) return new(today.AddDays(-1), today.AddDays(-1));
        if (Is("tomorrow", "بكرا", "بكره", "غدا")) return new(today.AddDays(1), today.AddDays(1));
        if (Is("week", "أسبوع"))
        {
            var sunday = today.AddDays(-(int)today.DayOfWeek + (past ? -7 : next ? 7 : 0));   // the school week begins on Sunday
            return new(sunday, sunday.AddDays(6));
        }
        if (Is("month", "شهر"))
        {
            var first = new DateOnly(today.Year, today.Month, 1).AddMonths(past ? -1 : next ? 1 : 0);
            return new(first, first.AddMonths(1).AddDays(-1));
        }
        if (Is("year", "سنة", "عام") && !next)
        {
            // In a school "this year" is the school year from September. For the platform it is the calendar year.
            var start = role == AiRole.PlatformAdmin ? new DateOnly(today.Year, 1, 1) : new DateOnly(today.Month >= 9 ? today.Year : today.Year - 1, 9, 1);
            if (past) start = start.AddYears(-1);
            return new(start, start.AddYears(1).AddDays(-1));
        }
        return Is("today", "اليوم", "هاليوم") ? new(today, today) : null;
    }

    /// <summary>"last 30 days", "آخر أسبوعين", "next_7_days". At most three years, so that a wrong number cannot read everything.</summary>
    private static (int Days, bool Forward)? Counted(string key)
    {
        var forward = key.StartsWith("next", StringComparison.Ordinal) || key.Contains("قادم", StringComparison.Ordinal) || key.Contains("الجاي", StringComparison.Ordinal);
        if (key.Contains(RecordArgs.Key("آخر أسبوعين"), StringComparison.Ordinal)) return (14, false);
        if (key.Contains(RecordArgs.Key("آخر شهرين"), StringComparison.Ordinal)) return (60, false);
        var match = Regex.Match(key, @"(\d{1,4})(day|week|month|يوم|ايام|اسبوع|اسابيع|شهر|اشهر|شهور)");
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out var number) || number == 0) return null;
        var days = number * (match.Groups[2].Value switch { "week" or "اسبوع" or "اسابيع" => 7, "month" or "شهر" or "اشهر" or "شهور" => 30, _ => 1 });
        return days > 1100 ? null : (days, forward);
    }

    private static string Digits(string text) => new(text.Select(ch => char.IsDigit(ch) ? (char)('0' + CharUnicodeInfo.GetDecimalDigitValue(ch)) : ch).ToArray());
}
