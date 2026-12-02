namespace Orbit.Web.Data;

public sealed class SubmissionUploadLimits
{
    public const int MaxRequestBytes = 25 * 1024 * 1024;
    public int FileCount { get; set; } = 4;
    public int FileBytes { get; set; } = 5 * 1024 * 1024;
    public int RequestBytes { get; set; } = 17 * 1024 * 1024;
    public int TotalBytes { get; set; } = 16 * 1024 * 1024;
}

internal static class SubmissionUploads
{
    public static async Task<SubmissionAttachment?> Read(IFormFile file, SubmissionUploadLimits limits, CancellationToken ct)
    {
        if (file.Length <= 0 || file.Length > limits.FileBytes) return null;
        var original = file.FileName.Replace('\\', '/').Split('/')[^1];
        var extension = Path.GetExtension(original).ToLowerInvariant();
        var type = extension switch
        {
            ".pdf" => "application/pdf",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => null
        };
        if (type is null || !string.Equals(file.ContentType, type, StringComparison.OrdinalIgnoreCase)) return null;

        var content = new byte[(int)file.Length];
        await using var stream = file.OpenReadStream();
        await stream.ReadExactlyAsync(content, ct);
        if (!HasSignature(content, type)) return null;

        // Strip control and bidirectional formatting characters before displaying the filename.
        var stem = string.Concat(Path.GetFileNameWithoutExtension(original)
            .Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.').Take(150)).Trim(' ', '.');
        return new SubmissionAttachment
        {
            Id = Guid.NewGuid(), DisplayName = (stem.Length == 0 ? "attachment" : stem) + extension,
            ContentType = type, Size = content.Length, Content = content
        };
    }

    internal static bool HasSignature(ReadOnlySpan<byte> data, string type) => type switch
    {
        "application/pdf" => data.StartsWith("%PDF-"u8) && data.LastIndexOf("%%EOF"u8) >= Math.Max(5, data.Length - 1024),
        "image/jpeg" => data.StartsWith(new byte[] { 0xff, 0xd8, 0xff }) && data.EndsWith(new byte[] { 0xff, 0xd9 }),
        "image/png" => data.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) &&
            data.Length >= 45 && data.Slice(12, 4).SequenceEqual("IHDR"u8) && data[^8..^4].SequenceEqual("IEND"u8),
        "image/webp" => data.Length >= 20 && data.StartsWith("RIFF"u8) && data.Slice(8, 4).SequenceEqual("WEBP"u8) &&
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4, 4)) == data.Length - 8 &&
            (data.Slice(12, 4).SequenceEqual("VP8 "u8) || data.Slice(12, 4).SequenceEqual("VP8L"u8) || data.Slice(12, 4).SequenceEqual("VP8X"u8)),
        _ => false
    };
}

