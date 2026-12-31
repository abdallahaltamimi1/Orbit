using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using S = DocumentFormat.OpenXml.Spreadsheet;

namespace Orbit.Web.Data;

/// <summary>
/// The ready-to-fill workbook for the student import. The first sheet has exactly the columns <see cref="StudentExcelImport"/> reads.
/// A hidden second sheet keeps the year's grades and sections, so Grade is a list and Section offers only the sections of that grade.
/// </summary>
public static class StudentImportTemplate
{
    // Inline text keeps names and credentials literal, including values beginning with a formula character.
    public static byte[] Accounts(bool teachers, IEnumerable<(string Name, string Login, string Password)>? results = null)
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook, true))
        {
            var book = document.AddWorkbookPart();
            book.Workbook = new S.Workbook();
            book.AddNewPart<WorkbookStylesPart>().Stylesheet = Styles();
            var part = book.AddNewPart<WorksheetPart>();
            var data = new S.SheetData();
            var columns = new S.Columns(Column(1, 32, 2), Column(2, 48, 2));
            if (results is null) AddRow(1, "Name", "Email");
            else
            {
                columns.Append(Column(3, 60, 2));
                AddRow(1, "Name", "Login", "TemporaryPassword");
                foreach (var row in results) AddRow(2, row.Name, row.Login, row.Password);
            }
            part.Worksheet = new S.Worksheet(columns, data);
            book.Workbook.Append(new S.Sheets(new S.Sheet
            {
                Id = book.GetIdOfPart(part), SheetId = 1U, Name = teachers ? "Teachers" : "Students"
            }));
            book.Workbook.Save();

            void AddRow(uint style, params string[] values)
            {
                var index = (uint)data.ChildElements.Count + 1;
                var row = new S.Row { RowIndex = index };
                for (var i = 0; i < values.Length; i++)
                {
                    var cell = TextCell(values[i], style);
                    cell.CellReference = $"{(char)('A' + i)}{index}";
                    row.Append(cell);
                }
                data.Append(row);
            }
        }
        return stream.ToArray();
    }


    public sealed record Placement(byte Grade, string Section);

    public static byte[] Create(IReadOnlyCollection<Placement> placements, bool arabic)
    {
        var grades = placements.GroupBy(item => item.Grade).OrderBy(group => group.Key)
            .Select(group => (Level: group.Key, Sections: group.Select(item => item.Section).Distinct().Order(StringComparer.Ordinal).ToList())).ToList();
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook, true))
        {
            var workbook = document.AddWorkbookPart();
            workbook.Workbook = new S.Workbook();
            workbook.AddNewPart<WorkbookStylesPart>().Stylesheet = Styles();

            var students = workbook.AddNewPart<WorksheetPart>("rId101");
            var header = new S.Row(StudentExcelImport.Columns.Select((name, column) =>
            {
                // The importer finds a cell by its address, so the headings carry theirs before Excel ever saved the file.
                var cell = TextCell(name, 1U);
                cell.CellReference = $"{(char)('A' + column)}1";
                return cell;
            })) { RowIndex = 1U };
            var lastRow = StudentExcelImport.MaxStudents + 1;
            students.Worksheet = new S.Worksheet(
                new S.SheetViews(new S.SheetView(new S.Pane { VerticalSplit = 1D, TopLeftCell = "A2", ActivePane = S.PaneValues.BottomLeft, State = S.PaneStateValues.Frozen }) { WorkbookViewId = 0U }),
                // Style 2 is text, so a name or e-mail stays exactly as it was typed.
                new S.Columns(Column(1, 32, 2U), Column(2, 34, 2U), Column(3, 12, 0U), Column(4, 14, 2U)),
                new S.SheetData(header),
                new S.DataValidations(
                    List($"C2:C{lastRow}", $"Lists!$A$1:$A${Math.Max(1, grades.Count)}", arabic ? "اختر الصف من القائمة." : "Choose the grade from the list."),
                    // INDIRECT turns the grade in column C into the name of that grade's list, for example Grade_5.
                    List($"D2:D{lastRow}", "INDIRECT(\"Grade_\"&$C2)", arabic ? "اختر الصف أولًا، ثم الشعبة من القائمة." : "Choose the grade first, then its section."))
                { Count = 2U });

            var lists = workbook.AddNewPart<WorksheetPart>("rId102");
            var rows = Math.Max(grades.Count, grades.Select(grade => grade.Sections.Count).DefaultIfEmpty(0).Max());
            lists.Worksheet = new S.Worksheet(new S.SheetData(Enumerable.Range(0, rows).Select(row => new S.Row(ListCells(row)) { RowIndex = (uint)row + 1U })));
            IEnumerable<S.Cell> ListCells(int row)
            {
                if (row < grades.Count) yield return new S.Cell(new S.CellValue(grades[row].Level.ToString(CultureInfo.InvariantCulture))) { CellReference = $"A{row + 1}" };
                for (var column = 0; column < grades.Count; column++)
                    if (row < grades[column].Sections.Count)
                    {
                        var cell = TextCell(grades[column].Sections[row], 0U);
                        cell.CellReference = $"{Letter(column)}{row + 1}";
                        yield return cell;
                    }
            }

            workbook.Workbook.Append(
                new S.Sheets(
                    new S.Sheet { Id = "rId101", SheetId = 1U, Name = "Students" },
                    new S.Sheet { Id = "rId102", SheetId = 2U, Name = "Lists", State = S.SheetStateValues.Hidden }),
                new S.DefinedNames(grades.Select((grade, column) =>
                    new S.DefinedName($"Lists!${Letter(column)}$1:${Letter(column)}${grade.Sections.Count}") { Name = $"Grade_{grade.Level}" })));
            workbook.Workbook.Save();
        }
        return stream.ToArray();
    }

    /// <summary>Column A holds the grades, so the sections start at B. There are at most 12 grades (B to M).</summary>
    private static char Letter(int column) => (char)('B' + column);

    private static S.Column Column(uint number, double width, uint style) => new() { Min = number, Max = number, Width = width, CustomWidth = true, Style = style };

    private static S.Cell TextCell(string text, uint style) =>
        new(new S.InlineString(new S.Text(text))) { DataType = S.CellValues.InlineString, StyleIndex = style };

    private static S.DataValidation List(string cells, string formula, string hint) => new(new S.Formula1(formula))
    {
        Type = S.DataValidationValues.List, AllowBlank = true, ShowErrorMessage = true, ShowInputMessage = true, Prompt = hint, Error = hint,
        SequenceOfReferences = new ListValue<StringValue> { InnerText = cells }
    };

    private static S.Stylesheet Styles() => new(
        new S.Fonts(new S.Font(), new S.Font(new S.Bold())) { Count = 2U },
        new S.Fills(new S.Fill(new S.PatternFill { PatternType = S.PatternValues.None }), new S.Fill(new S.PatternFill { PatternType = S.PatternValues.Gray125 })) { Count = 2U },
        new S.Borders(new S.Border()) { Count = 1U },
        new S.CellStyleFormats(new S.CellFormat()) { Count = 1U },
        new S.CellFormats(new S.CellFormat(), new S.CellFormat { FontId = 1U, ApplyFont = true }, new S.CellFormat { NumberFormatId = 49U, ApplyNumberFormat = true }) { Count = 3U });
}
