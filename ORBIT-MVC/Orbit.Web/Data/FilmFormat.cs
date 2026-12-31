using System.Buffers.Binary;
using System.Text;

namespace Orbit.Web.Data;

/// <summary>
/// Tells whether browsers can play a video. The name and the first bytes of a file only say which container it is. The picture and the sound inside
/// can still be in a format that a browser shows as a black picture or refuses, so the list of tracks is read before the file is accepted.
/// The dialog makes the same check before the upload starts (shared/videos.js). This one decides.
/// </summary>
public static class FilmFormat
{
    private const int LargestIndex = 64 * 1024 * 1024, WebMStart = 1024 * 1024;

    // H.264 profiles with 8-bit 4:2:0 pictures: Baseline, Main, Extended and High. Phones and browsers do not play the others reliably.
    private static readonly byte[] PlayedProfiles = [66, 77, 88, 100];

    public static async Task<bool> PlaysAsync(Stream film, bool webM, CancellationToken ct)
    {
        if (!webM) return await ReadIndexAsync(film, ct) is { } index && PlaysMp4(index);
        var start = new byte[Math.Min(film.Length, WebMStart)];
        await film.ReadExactlyAsync(start, ct);
        var text = Encoding.Latin1.GetString(start);
        return text.Contains("V_VP8", StringComparison.Ordinal) || text.Contains("V_VP9", StringComparison.Ordinal);
    }

    /// <summary>An MP4 is a row of boxes, each with its size and a four letter name. The box "moov" describes the tracks. It can stand before or after the film itself.</summary>
    private static async Task<byte[]?> ReadIndexAsync(Stream film, CancellationToken ct)
    {
        var head = new byte[16];
        for (long at = 0; at + 8 <= film.Length;)
        {
            film.Position = at;
            var read = await film.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, ct);
            long size = BinaryPrimitives.ReadUInt32BigEndian(head), start = 8;
            if (size == 1 && read == head.Length) (size, start) = (BinaryPrimitives.ReadInt64BigEndian(head.AsSpan(8)), 16);   // a large box has its size behind its name
            else if (size == 0) size = film.Length - at;                                                                        // the last box reaches the end of the file
            if (size < start || size > film.Length - at) return null;
            if (Name(head.AsSpan(4)) == "moov")
            {
                if (size - start > LargestIndex) return null;
                var index = new byte[size - start];
                film.Position = at + start;
                await film.ReadExactlyAsync(index, ct);
                return index;
            }
            at += size;
        }
        return null;
    }

    private static bool PlaysMp4(byte[] index)
    {
        List<bool> pictures = [], sounds = [];
        foreach (var track in Boxes(index).Where(box => box.Name == "trak"))
        {
            var media = Boxes(Find(track.Body, "mdia")).ToList();
            var handler = media.FirstOrDefault(box => box.Name == "hdlr").Body;
            var description = Find(Find(Find(track.Body, "mdia"), "minf"), "stbl");
            var entries = Find(description, "stsd");
            if (handler.Length < 12 || entries.Length < 16) continue;
            var format = Boxes(entries[8..]).FirstOrDefault();
            if (Name(handler.Span[8..]) == "vide") pictures.Add(PlaysPicture(format.Name, format.Body));
            if (Name(handler.Span[8..]) == "soun") sounds.Add(format.Name is "mp4a" or ".mp3" or "Opus" or "fLaC");
        }
        return pictures.Contains(true) && (sounds.Count == 0 || sounds.Contains(true));
    }

    private static bool PlaysPicture(string? format, ReadOnlyMemory<byte> body)
    {
        if (format == "vp09") return true;
        if (format is not ("avc1" or "avc3") || body.Length < 78) return false;
        var settings = Find(body[78..], "avcC");   // 78 bytes of fixed fields come before the boxes inside
        return settings.Length > 1 && PlayedProfiles.Contains(settings.Span[1]);
    }

    private static ReadOnlyMemory<byte> Find(ReadOnlyMemory<byte> data, string name) => Boxes(data).FirstOrDefault(box => box.Name == name).Body;

    private static IEnumerable<(string Name, ReadOnlyMemory<byte> Body)> Boxes(ReadOnlyMemory<byte> data)
    {
        while (data.Length >= 8)
        {
            var size = BinaryPrimitives.ReadUInt32BigEndian(data.Span);
            if (size < 8 || size > data.Length) yield break;
            yield return (Name(data.Span[4..]), data[8..(int)size]);
            data = data[(int)size..];
        }
    }

    private static string Name(ReadOnlySpan<byte> at) => Encoding.Latin1.GetString(at[..4]);
}
