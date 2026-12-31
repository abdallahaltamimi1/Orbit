using Microsoft.AspNetCore.Html;

namespace Orbit.Web.Models;

/// <summary>Inline SVG icons for the design-system components (<c>o-i</c>). Names are fixed; unknown names fall back to a dot.</summary>
public static class OrbitIcons
{
    private static readonly Dictionary<string, string> Paths = new()
    {
        ["plus"] = "<path d=\"M12 5v14M5 12h14\"/>",
        ["check"] = "<path d=\"M20 6 9 17l-5-5\"/>",
        ["x"] = "<path d=\"M18 6 6 18M6 6l12 12\"/>",
        ["alert"] = "<path d=\"M12 3 2 20h20L12 3Z\"/><path d=\"M12 10v4m0 3h.01\"/>",
        ["info"] = "<circle cx=\"12\" cy=\"12\" r=\"9\"/><path d=\"M12 11v5m0-8h.01\"/>",
        ["users"] = "<path d=\"M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2m20 0v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75\"/><circle cx=\"9\" cy=\"7\" r=\"4\"/>",
        ["user"] = "<circle cx=\"12\" cy=\"8\" r=\"4\"/><path d=\"M4 21v-3a8 8 0 0 1 16 0v3\"/>",
        ["grad"] = "<path d=\"m2 9 10-5 10 5-10 5Z\"/><path d=\"M6 11v5c0 1.5 2.7 3 6 3s6-1.5 6-3v-5\"/>",
        ["globe"] = "<circle cx=\"12\" cy=\"12\" r=\"9\"/><path d=\"M3 12h18M12 3a14 14 0 0 1 0 18M12 3a14 14 0 0 0 0 18\"/>",
        ["layers"] = "<path d=\"m12 3 9 5-9 5-9-5Z\"/><path d=\"m3 13 9 5 9-5\"/>",
        ["clock"] = "<circle cx=\"12\" cy=\"12\" r=\"9\"/><path d=\"M12 7v5l3 2\"/>",
        ["calendar"] = "<rect x=\"3\" y=\"5\" width=\"18\" height=\"16\" rx=\"3\"/><path d=\"M3 10h18M8 3v4m8-4v4\"/>",
        ["book"] = "<path d=\"M4 5a2 2 0 0 1 2-2h14v16H6a2 2 0 0 0-2 2Z\"/><path d=\"M4 19V5\"/>",
        ["search"] = "<circle cx=\"11\" cy=\"11\" r=\"7\"/><path d=\"m21 21-4.3-4.3\"/>",
        ["megaphone"] = "<path d=\"M3 11v2a1 1 0 0 0 1 1h3l8 4V6L7 10H4a1 1 0 0 0-1 1Z\"/><path d=\"M19 9a4 4 0 0 1 0 6\"/>",
        ["video"] = "<rect x=\"3\" y=\"5\" width=\"14\" height=\"14\" rx=\"3\"/><path d=\"m17 10 4-3v10l-4-3\"/>",
        ["briefcase"] = "<rect x=\"3\" y=\"7\" width=\"18\" height=\"14\" rx=\"3\"/><path d=\"M9 7V3h6v4M3 13h18\"/>",
        ["down"] = "<path d=\"m6 9 6 6 6-6\"/>",
        ["edit"] = "<path d=\"M12 20h9\"/><path d=\"M16.5 3.5a2.1 2.1 0 0 1 3 3L7 19l-4 1 1-4Z\"/>",
        ["award"] = "<circle cx=\"12\" cy=\"9\" r=\"6\"/><path d=\"m8.5 14-1.5 8 5-3 5 3-1.5-8\"/>",
        ["trash"] = "<path d=\"M3 6h18M8 6V4h8v2M6 6l1 14h10l1-14M10 11v5m4-5v5\"/>",
        ["more"] = "<circle cx=\"5\" cy=\"12\" r=\"1.2\"/><circle cx=\"12\" cy=\"12\" r=\"1.2\"/><circle cx=\"19\" cy=\"12\" r=\"1.2\"/>",
        ["shield"] = "<path d=\"M12 3 4 6v6c0 5 3.4 8.5 8 9 4.6-.5 8-4 8-9V6Z\"/><path d=\"m9 12 2 2 4-4\"/>",
        ["eye"] = "<path d=\"M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12Z\"/><circle cx=\"12\" cy=\"12\" r=\"3\"/>",
        ["eyeoff"] = "<path d=\"M3 3l18 18M10.6 6.1A10 10 0 0 1 12 5c6.5 0 10 7 10 7a17 17 0 0 1-3.2 4M6.6 6.6A17 17 0 0 0 2 12s3.5 7 10 7a9.6 9.6 0 0 0 4-.9\"/>",
        ["card"] = "<rect x=\"3\" y=\"5\" width=\"18\" height=\"14\" rx=\"3\"/><path d=\"M3 10h18M7 15h3\"/>",
        ["school"] = "<path d=\"M3 21h18M5 21V10l7-5 7 5v11M9 21v-5h6v5\"/>",
        ["mail"] = "<rect x=\"3\" y=\"5\" width=\"18\" height=\"14\" rx=\"3\"/><path d=\"m3 8 9 6 9-6\"/>",
        ["download"] = "<path d=\"M12 3v12m-4-4 4 4 4-4M4 21h16\"/>",
        ["upload"] = "<path d=\"M12 17V5m-4 4 4-4 4 4M4 21h16\"/>",
        ["filter"] = "<path d=\"M3 5h18l-7 8v6l-4-2v-4Z\"/>",
        ["arrow"] = "<path d=\"M5 12h14m-6-6 6 6-6 6\"/>",
        ["settings"] = "<circle cx=\"12\" cy=\"12\" r=\"3\"/><path d=\"M10.3 3h3.4l.5 2.5 1.9 1.1 2.4-.8 1.7 2.9-1.9 1.7v2.2l1.9 1.7-1.7 2.9-2.4-.8-1.9 1.1-.5 2.5h-3.4l-.5-2.5-1.9-1.1-2.4.8-1.7-2.9 1.9-1.7v-2.2L3.8 8.7l1.7-2.9 2.4.8 1.9-1.1Z\"/>",
        ["lock"] = "<rect x=\"5\" y=\"11\" width=\"14\" height=\"10\" rx=\"2\"/><path d=\"M8 11V7a4 4 0 0 1 8 0v4\"/>",
        ["list"] = "<path d=\"M8 6h13M8 12h13M8 18h13M3 6h.01M3 12h.01M3 18h.01\"/>",
        ["chart"] = "<path d=\"M4 20V10m6 10V4m6 16v-7m4 7H2\"/>",
        ["pdf"] = "<path d=\"M14 3H6v18h12V7ZM14 3v4h4M9 17c3-2 4-6 3-8-1 3 1 6 4 6-3-.5-5 .5-7 2Z\"/>",
        ["excel"] = "<path d=\"M14 3H6v18h12V7ZM14 3v4h4M9 11h6v6H9ZM12 11v6M9 14h6\"/>",
        ["file"] = "<path d=\"M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8Z\"/><path d=\"M14 3v5h5\"/>",
        ["refresh"] = "<path d=\"M21 12a9 9 0 0 1-15.5 6.2M3 12A9 9 0 0 1 18.5 5.8M18 2v4h-4M6 22v-4h4\"/>",
        ["flag"] = "<path d=\"M5 21V4m0 0h12l-2 4 2 4H5\"/>",
        ["pin"] = "<path d=\"m15 3 6 6-3 1-4 4v5l-2 2-3-6-6-3 2-2h5l4-4Z\"/>",
        ["home"] = "<path d=\"m3 10 9-7 9 7v10H3Z\"/>",
        ["link"] = "<path d=\"M10 14a5 5 0 0 0 7 0l3-3a5 5 0 0 0-7-7l-1 1M14 10a5 5 0 0 0-7 0l-3 3a5 5 0 0 0 7 7l1-1\"/>",
        // Social-feed icons (channel posts): like, comment, send, attachment, image.
        ["like"] = "<path d=\"M7 11v9H4a1 1 0 0 1-1-1v-7a1 1 0 0 1 1-1Zm0 0 4-7a2 2 0 0 1 2 2v4h5.5a2 2 0 0 1 2 2.3l-1 6A2 2 0 0 1 17.5 20H7\"/>",
        ["comment"] = "<path d=\"M21 12a8 8 0 0 1-11.8 7L4 20l1.2-4.4A8 8 0 1 1 21 12Z\"/>",
        ["send"] = "<path d=\"m22 2-9 20-3-9-8-3Zm0 0L10 13\"/>",
        ["paperclip"] = "<path d=\"m21 11-8.5 8.5a5 5 0 0 1-7-7L14 4a3.5 3.5 0 0 1 5 5l-8.5 8.5a2 2 0 0 1-3-3L15 7\"/>",
        ["image"] = "<rect x=\"3\" y=\"4\" width=\"18\" height=\"16\" rx=\"3\"/><circle cx=\"9\" cy=\"10\" r=\"1.6\"/><path d=\"m21 16-5-5-9 9\"/>",
        // Lesson creation: presentation board, clipboard checklist, Word document and AI sparkles.
        ["presentation"] = "<path d=\"M3 4h18M5 4v10h14V4\"/><path d=\"M12 14v4m-4 3 4-3 4 3\"/><path d=\"m9 11 2-2 2 1.5 2-3\"/>",
        ["clipboard"] = "<rect x=\"5\" y=\"4\" width=\"14\" height=\"17\" rx=\"2\"/><path d=\"M9 2.5h6V6H9Z\"/><path d=\"m8.5 11 1.5 1.5 2.5-2.5M14.5 11.5H16M8.5 16.5l1.5 1.5 2.5-2.5M14.5 17H16\"/>",
        ["word"] = "<path d=\"M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8Z\"/><path d=\"M14 3v5h5\"/><path d=\"m8 12 1.2 4.5L11 13l1.8 3.5L14 12\"/>",
        ["sparkles"] = "<path d=\"m12 3 1.8 4.7 4.7 1.8-4.7 1.8L12 16l-1.8-4.7L5.5 9.5l4.7-1.8Z\"/><path d=\"m19 15 .8 2.2L22 18l-2.2.8L19 21l-.8-2.2L16 18l2.2-.8Z\"/>",
        // Subject icons (channel cards): physics, chemistry, mathematics, biology.
        ["atom"] = "<circle cx=\"12\" cy=\"12\" r=\"1.5\"/><ellipse cx=\"12\" cy=\"12\" rx=\"9\" ry=\"3.6\"/><ellipse cx=\"12\" cy=\"12\" rx=\"9\" ry=\"3.6\" transform=\"rotate(60 12 12)\"/><ellipse cx=\"12\" cy=\"12\" rx=\"9\" ry=\"3.6\" transform=\"rotate(120 12 12)\"/>",
        ["flask"] = "<path d=\"M9 3h6M10 3v6l-5.5 10a1.5 1.5 0 0 0 1.3 2.2h12.4a1.5 1.5 0 0 0 1.3-2.2L14 9V3M7.5 15h9\"/>",
        ["sigma"] = "<path d=\"M18 5H6l6 7-6 7h12\"/>",
        ["leaf"] = "<path d=\"M5 19c0-9 5-14 15-14 0 10-5 15-14 15M5 19l7-7\"/>"
    };

    /// <summary>
    /// The icon that stands for a school subject, chosen from the subject catalogue code (physics, math, ...).
    /// Subjects without a dedicated icon (and channels without a subject) get the generic book.
    /// </summary>
    public static string ForSubject(string? subjectCode) => subjectCode?.Trim().ToLowerInvariant() switch
    {
        "physics" => "atom",
        "chemistry" => "flask",
        "math" => "sigma",
        "biology" => "leaf",
        _ => "book"
    };

    /// <summary>The icon as an <c>&lt;svg class="o-i"&gt;</c>. <paramref name="size"/> is "", "sm" or "lg".</summary>
    public static IHtmlContent Svg(string name, string size = "") =>
        new HtmlString("<svg class=\"o-i" + (size.Length > 0 ? " " + size : "") + "\" viewBox=\"0 0 24 24\" aria-hidden=\"true\">" +
            (Paths.TryGetValue(name, out var path) ? path : "<circle cx=\"12\" cy=\"12\" r=\"2\"/>") + "</svg>");
}
