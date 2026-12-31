namespace Orbit.Web.Ai.TeacherStudio.PresentationEngine.Theme;

/// <summary>
/// The one place for the colours of exported files: PowerPoint, Word, the HTML preview and the lesson video.
/// They are the approved ORBIT identity, Aqua Horizon (the same colours as wwwroot/shared/orbit-tokens.css).
/// Change them here and every export follows. tests/design-architecture-guard.cjs fails if another export file
/// writes its own colour, or if these drift from the web palette.
/// </summary>
public static class OrbitDeckTheme
{
    public const string Primary = "006B73";
    public const string Accent = "20D5CF";
    public const string BgLight = "F3F9FA";
    public const string Navy = "062F3B";
    public const string White = "FFFFFF";
    public const string PrimaryDark = "005961";
    public const string Slate = "54707A";
    public const string Coral = "E8685A";
    public const string Amber = "F2C14E";
    public const string Surface2 = "DDF5F4";
    public const string Border = "D3E7E9";

    /// <summary>Softer text on a navy background.</summary>
    public const string TextOnNavy = "C4E2E6";

    /// <summary>Neutral table lines in printed Word reports.</summary>
    public const string PrintBorder = "999999";

    public const string ArabicFont = "Cairo";
    public const string LatinFont = "Cairo";

    /// <summary>EMU per inch, for shape math.</summary>
    public const long EmuPerInch = 914400;
    public const int SlideWidthEmu = 12192000;  // 13.333in, true 16:9
    public const int SlideHeightEmu = 6858000;  // 7.5in
}
