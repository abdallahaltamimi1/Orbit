namespace Orbit.Web.Ai.Admin;

/// <summary>
/// Subject codes in curriculum data and in the school subject catalog must mean the same thing. One real curriculum entry was typed
/// as "physcis" while the catalog says "physics". Until that data is corrected (see docs/curriculum-subject-code-correction.sql) both
/// spellings are treated as the same subject WHEN COMPARING a curriculum subject with a school subject.
///
/// Retrieval is not affected: curriculum nodes and the sources attached to them carry the same stored code, so they always match each
/// other. Only the comparison with the school's subject catalog needs this table.
/// </summary>
public static class CurriculumSubjectCodes
{
    // Known misspellings that exist in stored data, mapped to the correct catalog code. Add a pair here only for a confirmed mistake.
    private static readonly Dictionary<string, string> KnownMisspellings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["physcis"] = "physics"
    };

    /// <summary>The code in its correct, lower-case form ("physcis" gives "physics").</summary>
    public static string Canonical(string? code)
    {
        var clean = (code ?? "").Trim();
        return KnownMisspellings.TryGetValue(clean, out var fixedCode) ? fixedCode : clean.ToLowerInvariant();
    }

    /// <summary>True when both codes are the same subject (case does not matter, known misspellings are accepted).</summary>
    public static bool Same(string? a, string? b) =>
        Canonical(a).Length > 0 && Canonical(a) == Canonical(b);
}
