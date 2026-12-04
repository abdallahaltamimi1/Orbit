using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace Orbit.Web.Data;

public static class StudentExcelImport
{
    public sealed record Row(int Number, string Name, string Email, byte Grade, string Section);

    public static async Task<IReadOnlyList<Row>?> Read(IFormFile? file, CancellationToken ct)
    {
        if (file is null || !file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) ||
            file.Length is < 100 or > 1_048_576) return null;
        await using var stream = new MemoryStream();
        await file.CopyToAsync(stream, ct);
        stream.Position = 0;
        try
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, true);
            if (archive.Entries.Count > 200 || archive.Entries.Sum(entry => entry.Length) > 5_000_000) return null;
            var sheet = archive.GetEntry("xl/worksheets/sheet1.xml");
            if (sheet is null || sheet.Length > 2_000_000) return null;
            var strings = archive.GetEntry("xl/sharedStrings.xml");
            var shared = strings is null ? [] : (await ReadXml(strings, ct))
                .Descendants().Where(element => element.Name.LocalName == "si")
                .Select(element => string.Concat(element.Descendants().Where(part => part.Name.LocalName == "t")
                    .Select(part => part.Value))).ToArray();
            var xml = await ReadXml(sheet, ct);
            var rows = xml.Descendants().Where(element => element.Name.LocalName == "row").ToList();
            if (rows.Count is < 2 or > 101) return null;
            var header = Values(rows[0], shared);
            if (header.GetValueOrDefault("A")?.Trim() != "Name" ||
                header.GetValueOrDefault("B")?.Trim() != "Email" ||
                header.GetValueOrDefault("C")?.Trim() != "Grade" ||
                header.GetValueOrDefault("D")?.Trim() != "Section") return null;
            var result = new List<Row>();
            foreach (var element in rows.Skip(1))
            {
                var values = Values(element, shared);
                var number = int.TryParse(element.Attribute("r")?.Value, out var parsed) ? parsed : result.Count + 2;
                var name = values.GetValueOrDefault("A")?.Trim() ?? "";
                var email = values.GetValueOrDefault("B")?.Trim() ?? "";
                var gradeText = values.GetValueOrDefault("C")?.Trim() ?? "";
                var section = values.GetValueOrDefault("D")?.Trim().ToUpperInvariant() ?? "";
                if (name.Length is < 2 or > 160 || email.Length is < 3 or > 256 ||
                    !System.Net.Mail.MailAddress.TryCreate(email, out _) ||
                    !byte.TryParse(gradeText, out var grade) || grade is < 1 or > 12 ||
                    section.Length != 1 || section[0] is < 'A' or > 'Z') return null;
                result.Add(new Row(number, name, email, grade, section));
            }
            return result.Count == 0 ? null : result;
        }
        catch (Exception error) when (error is InvalidDataException or XmlException or ArgumentException or IOException or FormatException)
        {
            return null;
        }
    }

    private static async Task<XDocument> ReadXml(ZipArchiveEntry entry, CancellationToken ct)
    {
        await using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 5_000_000, Async = true
        });
        return await XDocument.LoadAsync(reader, LoadOptions.None, ct);
    }

    private static Dictionary<string, string> Values(XElement row, string[] shared)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cell in row.Elements().Where(element => element.Name.LocalName == "c"))
        {
            if (cell.Elements().Any(element => element.Name.LocalName == "f")) throw new InvalidDataException();
            var column = new string((cell.Attribute("r")?.Value ?? "").TakeWhile(char.IsLetter).ToArray());
            if (column is not ("A" or "B" or "C" or "D")) continue;
            var raw = cell.Elements().FirstOrDefault(element => element.Name.LocalName == "v")?.Value ??
                string.Concat(cell.Descendants().Where(element => element.Name.LocalName == "t").Select(element => element.Value));
            if (cell.Attribute("t")?.Value == "s")
            {
                if (!int.TryParse(raw, out var index) || index < 0 || index >= shared.Length) throw new InvalidDataException();
                raw = shared[index];
            }
            result[column] = raw;
        }
        return result;
    }
}
