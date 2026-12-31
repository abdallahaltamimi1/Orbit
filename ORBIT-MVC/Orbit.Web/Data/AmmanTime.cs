using System.Globalization;

namespace Orbit.Web.Data;

/// <summary>The times people type and read are Amman times; the database stores UTC. This is the one place that converts between them.</summary>
public static class AmmanTime
{
    private const string Format = "yyyy-MM-dd'T'HH:mm";
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Amman");

    /// <summary>Reads the value of a datetime-local field. False for a missing, impossible or ambiguous local time.</summary>
    public static bool TryRead(string? input, out DateTimeOffset utc)
    {
        utc = default;
        if (!DateTime.TryParseExact(input, Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ||
            time.Year is < 1900 or > 9998 || Zone.IsInvalidTime(time) || Zone.IsAmbiguousTime(time)) return false;
        utc = new DateTimeOffset(time, Zone.GetUtcOffset(time)).ToUniversalTime();
        return true;
    }

    /// <summary>
    /// Reads a publication time. Empty means "now" (null). A time that already passed also means now, so a slow form never fails for a minute.
    /// False when the text is not a time, or is more than a year ahead.
    /// </summary>
    public static bool TryReadSchedule(string? input, DateTimeOffset now, out DateTimeOffset? publishAt)
    {
        publishAt = null;
        if (string.IsNullOrWhiteSpace(input)) return true;
        if (!TryRead(input, out var time) || time > now.AddYears(1)) return false;
        if (time > now) publishAt = time;
        return true;
    }

    /// <summary>The value for a datetime-local field.</summary>
    public static string Field(DateTimeOffset moment) => TimeZoneInfo.ConvertTime(moment, Zone).ToString(Format, CultureInfo.InvariantCulture);
}
