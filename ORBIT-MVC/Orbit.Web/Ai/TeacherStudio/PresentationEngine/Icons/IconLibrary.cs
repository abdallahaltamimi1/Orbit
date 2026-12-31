using System.Buffers.Binary;
using System.Reflection;

namespace Orbit.Web.Ai.TeacherStudio.PresentationEngine.Icons;

public enum IconTint { White, Navy, Teal }

public sealed record IconAsset(byte[] Bytes, int WidthPx, int HeightPx);

/// <summary>Loads the pre-rendered Lucide icon PNGs embedded in the assembly (see Assets/Icons/LUCIDE-LICENSE.txt).</summary>
public static class IconLibrary
{
    private static readonly Assembly Assembly = typeof(IconLibrary).Assembly;
    private static readonly Dictionary<string, IconAsset> Cache = new();

    public static bool Exists(string iconName, IconTint tint) =>
        Assembly.GetManifestResourceNames().Contains(ResourceName(iconName, tint));

    public static IconAsset Get(string iconName, IconTint tint)
    {
        var key = $"{tint}:{iconName}";
        if (Cache.TryGetValue(key, out var cached)) return cached;
        var name = ResourceName(iconName, tint);
        using var stream = Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Icon '{iconName}' (tint {tint}) is not in the embedded icon library.");
        using var mem = new MemoryStream();
        stream.CopyTo(mem);
        var bytes = mem.ToArray();
        var (w, h) = ReadPngSize(bytes);
        var asset = new IconAsset(bytes, w, h);
        Cache[key] = asset;
        return asset;
    }

    private static string ResourceName(string iconName, IconTint tint) =>
        $"Orbit.Web.Ai.TeacherStudio.PresentationEngine.Assets.Icons.{tint.ToString().ToLowerInvariant()}.{iconName}.png";

    /// <summary>Reads width/height straight from the PNG IHDR chunk; no imaging library needed for this.</summary>
    private static (int Width, int Height) ReadPngSize(byte[] png)
    {
        var width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4));
        var height = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4));
        return (width, height);
    }
}
