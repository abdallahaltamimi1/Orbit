using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// Prints the authenticated teacher's name in the approved template's signature line (AI core integration step 2).
///
/// The approved Arabic and English templates (Phase 2C, 23 content controls) have NO control for the teacher's name: they print the label
/// "اسم المعلم وتوقيعه :" / "Teacher name and signature:" as plain text, followed by blank space for a handwritten signature. The template
/// files are approved and stay byte-identical, so the name is written into the EXPORTED COPY only, right after that label:
///   - Arabic: the label run is followed by spaces that position the supervisor's label; the name goes after the label and the same
///     visual width of those spaces is removed, so the line keeps its length and the other two labels keep their place;
///   - English: the label run is followed by a tab to a fixed stop; the name is inserted before the tab.
/// A template that does get an "orbit.TeacherName" content control later is filled through the normal control mapping instead
/// (<see cref="LessonPreparationTemplate.InfoFields"/>), and this class then does nothing.
/// Nothing is guessed: no name, a name that is too long for the line, or a template without the label leaves the line exactly as it was.
/// </summary>
public static class TeacherNameLine
{
    public const string ArabicLabel = "اسم المعلم وتوقيعه :";
    public const string EnglishLabel = "Teacher name and signature:";

    /// <summary>The longest name printed. A longer one (not a realistic personal name) is not shortened: the line is left blank instead.</summary>
    public const int MaxLength = 60;

    /// <summary>A name ready to print: one line, control characters removed, spaces collapsed; null when empty or longer than <see cref="MaxLength"/>.</summary>
    public static string? Clean(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var clean = string.Join(' ', new string(name.Where(c => !char.IsControl(c) && c is not ('\u2066' or '\u2067' or '\u2068' or '\u2069' or '\u202A' or '\u202B' or '\u202C' or '\u202D' or '\u202E'))
            .ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return clean.Length is 0 or > MaxLength ? null : clean;
    }

    /// <summary>
    /// Writes <paramref name="name"/> after the teacher label of the body. Returns true when it was written. The run formatting (font, size,
    /// bold, direction) is copied from the label's own run, so the name looks like the line it belongs to.
    /// </summary>
    public static bool Apply(Body body, string? name, bool rightToLeft)
    {
        name = Clean(name);
        if (name is null) return false;
        var label = rightToLeft ? ArabicLabel : EnglishLabel;
        var labelRun = body.Descendants<Run>().FirstOrDefault(run => RunText(run).TrimEnd().EndsWith(label, StringComparison.Ordinal) ||
                                                                       RunText(run).TrimStart().StartsWith(label, StringComparison.Ordinal));
        if (labelRun?.GetFirstChild<Text>() is not { } labelText) return false;
        var arabicName = name.Any(IsArabicLetter);
        // A name in the other script keeps its own direction inside the line (Unicode isolate), without changing the line's direction.
        var printed = rightToLeft
            ? (arabicName ? name : "\u2066" + name + "\u2069")
            : (arabicName ? "\u2067" + name + "\u2069" : name);
        var nameRun = new Run();
        if (labelRun.RunProperties?.CloneNode(true) is RunProperties properties) nameRun.Append(properties);
        nameRun.Append(new Text(" " + printed) { Space = SpaceProcessingModeValues.Preserve });

        if (!rightToLeft)
        {
            labelRun.InsertAfterSelf(nameRun);
            return true;
        }

        // Arabic: the label run is "label" + spaces. Keep the label, add the name, and take away about as many spaces as the name is wide
        // (an Arabic letter or a digit is roughly two spaces wide in this font), from this run and then from the blank runs after it.
        var original = labelText.Text;
        var labelEnd = original.IndexOf(label, StringComparison.Ordinal) + label.Length;
        labelText.Text = original[..labelEnd];
        labelText.Space = SpaceProcessingModeValues.Preserve;
        var spacesToRemove = 2 * name.Length + 2;
        var trailing = original[labelEnd..];
        var keep = Math.Max(1, trailing.Length - spacesToRemove);
        spacesToRemove -= trailing.Length - keep;
        labelRun.InsertAfterSelf(nameRun);
        nameRun.InsertAfterSelf(CloneWithText(labelRun, new string(' ', keep)));
        // Blank runs after the label (the template splits its spacing over several runs) give up the rest, each keeping at least one space.
        foreach (var run in nameRun.ElementsAfter().OfType<Run>().Skip(1).TakeWhile(run => RunText(run).Length > 0 && RunText(run).Trim().Length == 0).ToList())
        {
            if (spacesToRemove <= 0) break;
            var text = run.GetFirstChild<Text>()!;
            var cut = Math.Min(spacesToRemove, text.Text.Length - 1);
            text.Text = new string(' ', text.Text.Length - cut);
            text.Space = SpaceProcessingModeValues.Preserve;
            spacesToRemove -= cut;
        }
        return true;
    }

    private static Run CloneWithText(Run model, string text)
    {
        var run = new Run();
        if (model.RunProperties?.CloneNode(true) is RunProperties properties) run.Append(properties);
        run.Append(new Text(text) { Space = SpaceProcessingModeValues.Preserve });
        return run;
    }

    private static string RunText(Run run) => string.Concat(run.Elements<Text>().Select(t => t.Text));

    private static bool IsArabicLetter(char c) => char.IsLetter(c) && c is >= '\u0600' and <= '\u06FF' or >= '\u0750' and <= '\u077F' or >= '\u08A0' and <= '\u08FF';
}
