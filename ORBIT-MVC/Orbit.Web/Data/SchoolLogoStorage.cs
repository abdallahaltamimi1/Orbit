namespace Orbit.Web.Data;

internal static class SchoolLogoStorage
{
    private static readonly (string Type, string Extension)[] Formats =
    [
        ("image/png", ".png"), ("image/jpeg", ".jpg"), ("image/webp", ".webp")
    ];

    private static string DirectoryPath(IWebHostEnvironment environment) =>
        Path.Combine(environment.ContentRootPath, "App_Data", "school-logos");

    public static async Task<string> StoreAsync(IWebHostEnvironment environment, Guid schoolId,
        SubmissionAttachment image, CancellationToken ct)
    {
        var extension = Formats.Single(format => format.Type == image.ContentType).Extension;
        var directory = DirectoryPath(environment);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, schoolId.ToString("N") + extension);
        var created = false;
        try
        {
            await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous);
            created = true;
            await stream.WriteAsync(image.Content, ct);
            return path;
        }
        catch
        {
            if (created) File.Delete(path);
            throw;
        }
    }

    public static (FileStream Stream, string ContentType)? Open(IWebHostEnvironment environment, Guid schoolId)
    {
        foreach (var format in Formats)
        {
            var path = Path.Combine(DirectoryPath(environment), schoolId.ToString("N") + format.Extension);
            if (File.Exists(path)) return (File.OpenRead(path), format.Type);
        }
        return null;
    }
}
