using System.Globalization;
using System.IO.Compression;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Orbit.Web.Data;

namespace Orbit.Web.Scheduling;

public sealed class WorkloadRowException(string message) : Exception(message);

/// <summary>One worksheet per download. Only values are imported, never formulas or instructions.</summary>
public sealed class WorkloadWorkbook(bool teachers, WorkloadCatalog catalog, SchoolFacts facts, List<SchedulingRequirement> requirements)
{
    public const int MaxBytes = 2_097_152;
    private const string KeyHeader = "ORBIT ID";
    private readonly Dictionary<Guid, string> names = teachers
        ? facts.Teachers.Values.Where(t => t.Active).ToDictionary(t => t.Id, t => t.Name)
        : facts.Subjects.ToDictionary(s => s.Key, s => s.Value.Name);
    private string First => teachers ? ServerText.Say("المعلم", "Teacher") : ServerText.Say("المادة", "Subject");
    private static string Maximum => ServerText.Say("النصاب الأسبوعي", "Weekly maximum");
    private static string Error => ServerText.Say("استخدم قالب Excel لهذه المدرسة، وأدخل أعدادًا صحيحة فقط.", "Use this school's Excel template with whole numbers only.");

    public byte[] Template()
    {
        using var buffer = new MemoryStream();
        using (var book = SpreadsheetDocument.Create(buffer, SpreadsheetDocumentType.Workbook))
        {
            var part = book.AddWorkbookPart();
            var sheet = part.AddNewPart<WorksheetPart>();
            var data = new SheetData();
            var columns = new Columns();
            var headers = teachers ? new[] { Maximum } : catalog.Grades.Values.ToArray();
            uint last = (uint)headers.Length + 2;
            columns.Append(new Column { Min = 1, Max = 1, Width = 34, CustomWidth = true });
            if (last > 2) columns.Append(new Column { Min = 2, Max = last - 1, Width = 23, CustomWidth = true });
            columns.Append(new Column { Min = last, Max = last, Hidden = true });
            var view = new SheetView { WorkbookViewId = 0, RightToLeft = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" };
            view.Append(new Pane { HorizontalSplit = 1, VerticalSplit = 1, TopLeftCell = "B2", State = PaneStateValues.Frozen, ActivePane = PaneValues.BottomRight });
            sheet.Worksheet = new Worksheet(new SheetViews(view), columns, data);
            var header = new Row();
            foreach (var name in new[] { First }.Concat(headers).Append(KeyHeader)) header.Append(Label(name));
            data.Append(header);
            var defaults = requirements.Where(n => n.SectionId == null).ToDictionary(n => (n.GradeId, n.SubjectId), n => (int?)n.Periods);
            foreach (var (id, name) in names)
            {
                var row = new Row(Label(name));
                if (teachers) row.Append(Number(facts.Teachers[id].MaxPerWeek));
                else foreach (var grade in catalog.Grades.Keys) row.Append(Number(defaults.GetValueOrDefault((grade, id))));
                row.Append(Label(id.ToString()));
                data.Append(row);
            }
            part.Workbook = new Workbook(new Sheets(new Sheet { Id = part.GetIdOfPart(sheet), SheetId = 1, Name = teachers ? "Teachers" : "Subjects" }));
        }
        return buffer.ToArray();
    }

    private static Cell Label(string value) => new(new InlineString(new Text(value))) { DataType = CellValues.InlineString };
    private static Cell Number(int? value) => value is int n ? new Cell { DataType = CellValues.Number, CellValue = new CellValue(n) } : new Cell();

    public WorkloadChanges Read(Stream stream)
    {
        if (stream.Length is < 100 or > MaxBytes) throw new InvalidDataException(Error);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, true))
        {
            if (zip.Entries.Count > 150 || zip.Entries.Sum(e => e.Length) > 12_000_000 ||
                zip.Entries.Any(e => e.FullName.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException(Error);
        }
        stream.Position = 0;
        using var book = SpreadsheetDocument.Open(stream, false, new OpenSettings { MaxCharactersInPart = 10_000_000 });
        var part = book.WorkbookPart ?? throw new InvalidDataException(Error);
        var sheets = part.Workbook?.Sheets?.Elements<Sheet>().ToList();
        if (sheets?.Count != 1 || sheets[0].Id?.Value is not { } link || part.GetPartById(link) is not WorksheetPart sheet)
            throw new InvalidDataException(Error);
        var shared = part.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>().Select(s => s.InnerText).ToArray() ?? [];
        var rows = sheet.Worksheet?.GetFirstChild<SheetData>()?.Elements<Row>().ToList();
        if (rows is not { Count: > 1 and <= 10001 }) throw new InvalidDataException(Error);
        var header = Values(rows[0], shared);
        if (header.GetValueOrDefault(0) != First) throw new InvalidDataException(Error);
        var key = -1;
        var grades = new Dictionary<int, Guid>();
        foreach (var (col, name) in header.Where(h => h.Key > 0))
        {
            if (name == KeyHeader && key < 0) { key = col; continue; }
            if (teachers && col == 1 && name == Maximum) continue;
            var matched = catalog.Grades.Where(g => g.Value.Trim() == name).ToList();
            if (teachers || matched.Count != 1 || grades.ContainsValue(matched[0].Key)) throw new InvalidDataException(Error);
            grades.Add(col, matched[0].Key);
        }
        if (teachers ? header.GetValueOrDefault(1) != Maximum : grades.Count == 0) throw new InvalidDataException(Error);

        var seen = new HashSet<Guid>();
        var result = new WorkloadChanges(catalog.Version, [], []);
        var byName = names.ToLookup(n => n.Value.Trim(), n => n.Key, StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < rows.Count; i++)
        {
            var cells = Values(rows[i], shared);
            if (cells.Count == 0) continue;
            var line = rows[i].RowIndex?.Value ?? (uint)i + 1;
            var rowError = new WorkloadRowException(ServerText.Say($"تحقق من الاسم والقيم في الصف {line}.", $"Check the name and values in row {line}."));
            if (cells.Keys.Any(c => !header.ContainsKey(c)) || !cells.TryGetValue(0, out var name)) throw rowError;
            var matches = byName[name].ToList();
            Guid id;
            if (key >= 0)
            {
                if (!Guid.TryParse(cells.GetValueOrDefault(key), out id) || !matches.Contains(id)) throw rowError;
            }
            else if (matches.Count == 1) id = matches[0];
            else throw rowError;
            if (!seen.Add(id)) throw rowError;
            foreach (var (col, value) in cells.Where(c => c.Key != 0 && c.Key != key))
            {
                var numeric = string.Concat(value.Select(ch => ch switch
                {
                    >= '٠' and <= '٩' => (char)('0' + ch - '٠'),
                    >= '۰' and <= '۹' => (char)('0' + ch - '۰'),
                    _ => ch
                }));
                if (!decimal.TryParse(numeric, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ||
                    n != decimal.Truncate(n) || n < (teachers ? 1 : 0) || n > WeekGrid.Slots) throw rowError;
                if (teachers) result.Teachers.Add(new(id, (int)n));
                else result.Grades.Add(new(grades[col], id, (int)n));
            }
        }
        if (result.Grades.Count + result.Teachers.Count == 0) throw new InvalidDataException(Error);
        return result;
    }

    // Excel omits blank cells. Use their column references so a gap never shifts values into another grade.
    private static Dictionary<int, string> Values(Row row, string[] shared)
    {
        var values = new Dictionary<int, string>();
        int next = 0;
        foreach (var cell in row.Elements<Cell>())
        {
            if (cell.CellFormula != null || cell.DataType?.Value == CellValues.Error ||
                cell.DataType?.Value == CellValues.Boolean || cell.DataType?.Value == CellValues.Date)
                throw new InvalidDataException(Error);
            int col = next;
            if (cell.CellReference?.Value is string address)
            {
                int letters = 0;
                foreach (char ch in address.TakeWhile(char.IsAsciiLetterUpper))
                {
                    letters = letters * 26 + ch - 'A' + 1;
                    if (letters > 16384) throw new InvalidDataException(Error);
                }
                col = letters - 1;
                if (col < next) throw new InvalidDataException(Error);
            }
            next = col + 1;
            var value = cell.InnerText.Trim();
            if (cell.DataType?.Value == CellValues.SharedString)
            {
                if (!int.TryParse(value, out var index) || index < 0 || index >= shared.Length) throw new InvalidDataException(Error);
                value = shared[index].Trim();
            }
            if (value != "") values.Add(col, value);
        }
        return values;
    }
}

