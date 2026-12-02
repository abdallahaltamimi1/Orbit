using System.Security.Cryptography;

namespace Orbit.Web.Data;

// The database owns school identity; this service owns the filesystem lifecycle.
public sealed class SchoolLogoStorage(IWebHostEnvironment environment, IConfiguration configuration, ILogger<SchoolLogoStorage> logger)
{
    private static readonly (string Type, string Extension)[] Formats =
    [
        ("image/png", ".png"), ("image/jpeg", ".jpg"), ("image/webp", ".webp")
    ];

    private string LegacyDirectory => Path.Combine(environment.ContentRootPath, "App_Data", "school-logos");
    private string? ConfiguredDirectory => configuration["Orbit:SchoolLogos:Directory"];
    private string DirectoryPath => string.IsNullOrWhiteSpace(ConfiguredDirectory)
        ? LegacyDirectory : Path.GetFullPath(ConfiguredDirectory);

    public void ValidateAndImportLegacy()
    {
        var configured = ConfiguredDirectory;
        if (string.IsNullOrWhiteSpace(configured))
        {
            if (!environment.IsDevelopment() && !environment.IsEnvironment("AreaMigrationTest"))
                throw new InvalidOperationException("Persistent school logo storage must be configured.");
        }
        else if (!Path.IsPathFullyQualified(configured))
            throw new InvalidOperationException("School logo storage path must be absolute.");

        var target = DirectoryPath;
        var rootPath = Path.GetFullPath(environment.ContentRootPath).TrimEnd(Path.DirectorySeparatorChar);
        var webRootPath = Path.GetFullPath(environment.WebRootPath).TrimEnd(Path.DirectorySeparatorChar);
        var root = rootPath + Path.DirectorySeparatorChar;
        var webRoot = webRootPath + Path.DirectorySeparatorChar;
        if (target.Equals(webRootPath, StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith(webRoot, StringComparison.OrdinalIgnoreCase) ||
            (!environment.IsDevelopment() && !environment.IsEnvironment("AreaMigrationTest") &&
             (target.Equals(rootPath, StringComparison.OrdinalIgnoreCase) || target.StartsWith(root, StringComparison.OrdinalIgnoreCase))))
            throw new InvalidOperationException("School logo storage must be outside public and deployment directories.");

        Directory.CreateDirectory(target);
        var probe = Path.Combine(target, ".probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var file = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None)) file.WriteByte(1);
            File.Delete(probe);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("School logo storage is not writable.", error);
        }

        // A crash can leave an unfinished upload. Quarantine only old temporary files;
        // never delete a final logo or infer its owner from a filename alone.
        var quarantine = Path.Combine(target, ".quarantine");
        foreach (var temp in Directory.EnumerateFiles(target, "*.tmp-*"))
        {
            if (File.GetLastWriteTimeUtc(temp) > DateTime.UtcNow.AddDays(-1)) continue;
            Directory.CreateDirectory(quarantine);
            File.Move(temp, Path.Combine(quarantine, Path.GetFileName(temp)), overwrite: false);
            logger.LogWarning("Quarantined an interrupted school logo upload.");
        }

        if (string.Equals(target, LegacyDirectory, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(LegacyDirectory)) return;
        foreach (var source in Directory.EnumerateFiles(LegacyDirectory))
        {
            var name = Path.GetFileName(source);
            if (!IsLogoFile(name)) continue;
            var destination = Path.Combine(target, name);
            if (File.Exists(destination))
            {
                if (!SHA256.HashData(File.ReadAllBytes(source)).SequenceEqual(SHA256.HashData(File.ReadAllBytes(destination))))
                    throw new InvalidOperationException("A legacy school logo conflicts with persistent storage.");
                continue;
            }
            var temp = destination + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.Copy(source, temp, overwrite: false);
                if (!SHA256.HashData(File.ReadAllBytes(source)).SequenceEqual(SHA256.HashData(File.ReadAllBytes(temp))))
                    throw new IOException("Legacy school logo copy failed verification.");
                File.Move(temp, destination, overwrite: false);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            logger.LogInformation("Imported legacy school logo {FileName} into persistent storage.", name);
        }
    }

    private static bool IsLogoFile(string name) =>
        name.Length >= 34 && Guid.TryParseExact(name[..32], "N", out _) &&
        Formats.Any(format => string.Equals(name[32..], format.Extension, StringComparison.OrdinalIgnoreCase));

    public async Task<string> StoreAsync(Guid schoolId, SubmissionAttachment image, CancellationToken ct)
    {
        var extension = Formats.Single(format => format.Type == image.ContentType).Extension;
        var final = Path.Combine(DirectoryPath, schoolId.ToString("N") + extension);
        var temp = final + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous | FileOptions.WriteThrough))
                await stream.WriteAsync(image.Content, ct);
            File.Move(temp, final, overwrite: false);
            return final;
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    public void RemoveFailedRegistration(string path)
    {
        try { File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogError(error, "Could not remove an uncommitted school logo; it remains inaccessible without an approved school record.");
        }
    }

    public (FileStream Stream, string ContentType)? Open(Guid schoolId)
    {
        foreach (var directory in new[] { DirectoryPath, LegacyDirectory }.Distinct(StringComparer.OrdinalIgnoreCase))
        foreach (var format in Formats)
        {
            var path = Path.Combine(directory, schoolId.ToString("N") + format.Extension);
            try { return (File.OpenRead(path), format.Type); }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return null;
    }
}
