using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace Orbit.Web.Data;

public static class StudentExcelImport
{
    public const int MaxStudents = 100;
    public static readonly IReadOnlyList<string> Columns = ["Name", "Email", "Grade", "Section"];

    /// <summary>One student row as it was typed. Nothing is refused here except an unreadable file: the preview explains each row.</summary>
    public sealed record Row(int Number, string Name, string Email, string Grade, string Section)
    {
        /// <summary>The grade as a level from 1 to 12, or null when it is missing or is not a level.</summary>
        public byte? Level => byte.TryParse(Grade, out var level) && level is >= 1 and <= 12 ? level : null;
        public bool HasEmail => Email.Length is >= 3 and <= 256 && System.Net.Mail.MailAddress.TryCreate(Email, out _);
    }

    /// <summary>The rows, or why the workbook was refused: <see cref="Error"/> is a resource key suffix
    /// (School.Roster.Import&lt;Error&gt;) and <see cref="RowNumber"/> the sheet row it concerns (0 for the whole file).</summary>
    public sealed record ReadResult(IReadOnlyList<Row>? Rows, string? Error = null, int RowNumber = 0)
    {
        public static ReadResult Fail(string error, int row = 0) => new(null, error, row);
    }

    public static async Task<ReadResult> Read(IFormFile? file, CancellationToken ct, bool teachers = false)
    {
        if (file is null || !file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) ||
            file.Length is < 100 or > 1_048_576) return ReadResult.Fail("NoFile");
        await using var stream = new MemoryStream();
        await file.CopyToAsync(stream, ct);
        stream.Position = 0;
        try
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, true);
            if (archive.Entries.Count > 200 || archive.Entries.Sum(entry => entry.Length) > 5_000_000) return ReadResult.Fail("Unreadable");
            var sheet = archive.GetEntry("xl/worksheets/sheet1.xml");
            if (sheet is null || sheet.Length > 2_000_000) return ReadResult.Fail("Unreadable");
            var strings = archive.GetEntry("xl/sharedStrings.xml");
            var shared = strings is null ? [] : (await ReadXml(strings, ct))
                .Descendants().Where(element => element.Name.LocalName == "si")
                .Select(element => string.Concat(element.Descendants().Where(part => part.Name.LocalName == "t")
                    .Select(part => part.Value))).ToArray();
            var xml = await ReadXml(sheet, ct);
            var rows = xml.Descendants().Where(element => element.Name.LocalName == "row").ToList();
            if (rows.Count == 0) return ReadResult.Fail("Header");
            var header = Values(rows[0], shared);
            var count = teachers ? 2 : Columns.Count;
            for (var index = 0; index < count; index++)
            {
                var key = ((char)('A' + index)).ToString();
                if (!string.Equals(header.GetValueOrDefault(key)?.Trim(), Columns[index], StringComparison.OrdinalIgnoreCase))
                    return ReadResult.Fail("Header", 1);
            }
            if (teachers && header.Any(cell => cell.Key is not ("A" or "B") && !string.IsNullOrWhiteSpace(cell.Value)))
                return ReadResult.Fail("Header", 1);
            var result = new List<Row>();
            foreach (var element in rows.Skip(1))
            {
                var values = Values(element, shared);
                var number = int.TryParse(element.Attribute("r")?.Value, out var parsed) ? parsed : result.Count + 2;
                // Excel keeps empty or only-formatted rows (often at the end of a sheet): a row with no values is not a student.
                if (values.Values.All(string.IsNullOrWhiteSpace)) continue;
                if (teachers && values.Any(cell => cell.Key is not ("A" or "B") && !string.IsNullOrWhiteSpace(cell.Value)))
                    return ReadResult.Fail("Header", number);
                if (result.Count == MaxStudents) return ReadResult.Fail("TooMany", number);
                string Cell(string column) => values.GetValueOrDefault(column)?.Trim() ?? "";
                result.Add(new Row(number, Cell("A"), Cell("B"), Cell("C"), Cell("D")));
            }
            return result.Count == 0 ? ReadResult.Fail("Empty") : new ReadResult(result);
        }
        catch (FormulaInCell)
        {
            return ReadResult.Fail("Formula");
        }
        catch (Exception error) when (error is InvalidDataException or XmlException or ArgumentException or IOException or FormatException)
        {
            return ReadResult.Fail("Unreadable");
        }
    }

    /// <summary>Cells must hold values: a formula could compute an e-mail or grade the school did not type.</summary>
    private sealed class FormulaInCell : Exception;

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
            if (cell.Elements().Any(element => element.Name.LocalName == "f")) throw new FormulaInCell();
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
