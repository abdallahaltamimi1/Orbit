namespace Orbit.Web.Data;

public sealed record AdminWorkspacePreferences(string Name, int PageSize)
{
    public const string NameCookie = "orbit.admin.workspace-name";
    public const string PageSizeCookie = "orbit.admin.page-size";
    public static readonly AdminWorkspacePreferences Default = new("The Learning Orbit", 20);

    public static bool TryCreate(string? name, int pageSize, out AdminWorkspacePreferences? value)
    {
        value = null;
        var clean = name?.Trim();
        if (string.IsNullOrEmpty(clean) || clean.Length > 80 || clean.Any(char.IsControl) ||
            pageSize is not (10 or 20 or 50)) return false;
        value = new(clean, pageSize);
        return true;
    }

    public static AdminWorkspacePreferences Read(string? name, string? pageSize) =>
        TryCreate(name, int.TryParse(pageSize, out var count) ? count : Default.PageSize, out var value)
            ? value! : Default;
}
