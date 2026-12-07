using System.Globalization;

namespace Orbit.Web.Models;

/// <summary>Small display helpers for the channel feed (initials, file sizes, dates). Used only by views.</summary>
public static class ChannelFeedFormat
{
    // The platform shows times in Jordan time, like the meetings pages do.
    private static readonly TimeZoneInfo Amman = TimeZoneInfo.FindSystemTimeZoneById("Asia/Amman");

    /// <summary>Up to two letters for an avatar: "Huda Karim" becomes "HK". Returns "?" for an empty name.</summary>
    public static string Initials(string? name)
    {
        // Only words that start with a letter or digit count, so "Huda Karim (Demo)" gives "HK", not "H(".
        var words = (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(word => char.IsLetterOrDigit(word[0])).ToArray();
        if (words.Length == 0) return "?";
        var letters = words.Length == 1 ? words[0][..1] : words[0][..1] + words[^1][..1];
        return letters.ToUpperInvariant();
    }

    /// <summary>The real stored size of a file, for example "428 KB" or "1.3 MB". Never a placeholder.</summary>
    public static string FileSize(long bytes)
    {
        if (bytes < 1024 * 1024) return Math.Max(1, (int)Math.Round(bytes / 1024.0)).ToString(CultureInfo.InvariantCulture) + " KB";
        return (bytes / 1024.0 / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
    }

    /// <summary>Date and time such as "2026/12/03 11:00". Digits stay Latin so the same text reads well in Arabic and English.</summary>
    public static string When(DateTimeOffset moment) =>
        TimeZoneInfo.ConvertTime(moment, Amman).ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Only whole days, for the "created on" line of the About panel.</summary>
    public static string Day(DateTime utcMoment) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcMoment, DateTimeKind.Utc), Amman)
            .ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
}

/// <summary>Input of the post card partial: the whole page data plus the one post to draw.</summary>
public sealed record ChannelPostCardModel(Controllers.ChannelWorkspaceController.ChannelPage Page, Data.ChannelPost Post);
