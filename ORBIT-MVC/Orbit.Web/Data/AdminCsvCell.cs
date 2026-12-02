namespace Orbit.Web.Data;

public static class AdminCsvCell
{
    public static string Escape(string? value)
    {
        var text = value ?? "";
        var first = text.TrimStart();
        if (text.Length > 0 && (char.IsControl(text[0]) || first.Length > 0 && "=+-@".Contains(first[0])))
            text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"").Replace("\r", " ").Replace("\n", " ") + "\"";
    }
}
