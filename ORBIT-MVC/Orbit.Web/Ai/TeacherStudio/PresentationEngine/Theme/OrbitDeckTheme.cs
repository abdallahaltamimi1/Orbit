namespace Orbit.Web.Ai.TeacherStudio.PresentationEngine.Theme;

/// <summary>
/// The one place PPTX, DOCX and the HTML preview all read branding from, so they can never drift apart the
/// way the old TeacherStudioExport theme did (it hardcoded the retired Emerald/cyan palette - see
/// docs/CREATE-LESSON-EXPORT-REDESIGN-PROPOSAL.md). Values match Orbit.Web/wwwroot/shared/orbit-tokens.css
/// and the owner-approved reference deck's own theme colors exactly.
/// </summary>
public static class OrbitDeckTheme
{
    public const string Primary = "4FA3A5";
    public const string Accent = "85CED1";
    public const string BgLight = "DCE8EB";
    public const string Navy = "121A24";
    public const string White = "FFFFFF";
    public const string PrimaryDark = "2E7577";
    public const string Slate = "4A5A66";
    public const string Coral = "E8685A";
    public const string Amber = "F2C14E";
    public const string Surface2 = "F1F6F8";
    public const string Border = "D5E2E5";

    public const string ArabicFont = "Cairo";
    public const string LatinFont = "Cairo";

    /// <summary>EMU per inch, for shape math.</summary>
    public const long EmuPerInch = 914400;
    public const int SlideWidthEmu = 12192000;  // 13.333in, true 16:9
    public const int SlideHeightEmu = 6858000;  // 7.5in
}
