namespace Orbit.Web.Models;

/// <summary>
/// A restrained accent and icon for a channel card, chosen from its subject (Arabic or English name, or catalog code).
/// School subjects have no code, so the name is the signal; an unknown subject keeps the neutral teal look.
/// Accents map to existing tokens in /school-channels/channel-list.css (math, science, arabic, english, neutral).
/// </summary>
public static class ChannelLook
{
    public static (string Accent, string Icon) For(string? subject)
    {
        var name = (subject ?? "").ToLowerInvariant();
        if (name.Contains("رياض") || name.Contains("math")) return ("math", "sigma");
        if (name.Contains("فيزياء") || name.Contains("physic")) return ("science", "atom");
        if (name.Contains("كيمياء") || name.Contains("chemi")) return ("science", "flask");
        if (name.Contains("أحياء") || name.Contains("احياء") || name.Contains("biolog")) return ("science", "leaf");
        if (name.Contains("علوم") || name.Contains("science")) return ("science", "flask");
        if (name.Contains("إنجليز") || name.Contains("انجليز") || name.Contains("english")) return ("english", "globe");
        if (name.Contains("عربي") || name.Contains("arabic")) return ("arabic", "book");
        return ("neutral", "layers");
    }
}
