using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using UglyToad.PdfPig;

namespace Orbit.Web.Documents;

/// <summary>Why a CV gave no text. "Scanned" is a file without any text in it, such as a photo of a page.</summary>
public enum CvFileProblem { None, NotSupported, Damaged, TooLong, Scanned }

/// <summary>
/// Reads the plain text of a CV, line by line. It reads a PDF with PdfPig and a Word file with the Open XML library. ORBIT already uses both, so no
/// package was added. The file is only read: nothing is stored and nothing is sent anywhere.
/// </summary>
public static class CvFile
{
    public const int MaxBytes = 5_242_880;
    private const int MaxPages = 15, MaxCharacters = 60_000, MinimumText = 40;
    /// <summary>A Word file is a ZIP file. A small one can unpack to gigabytes, so the unpacked size is limited before it is opened.</summary>
    private const long MaxUnpacked = 60 * 1024 * 1024;

    /// <summary>The type is decided by the first bytes of the file, never by its name.</summary>
    public static (string Text, CvFileProblem Problem) Read(byte[] file)
    {
        try
        {
            string text;
            if (file.AsSpan().StartsWith("%PDF-"u8))
            {
                if (ReadPdf(file) is not { } pdf) return ("", CvFileProblem.TooLong);
                text = pdf;
            }
            else if (file.AsSpan().StartsWith("PK\u0003\u0004"u8))
            {
                if (!IsWord(file)) return ("", CvFileProblem.NotSupported);
                text = ReadWord(file);
            }
            else return ("", CvFileProblem.NotSupported);

            if (text.Length > MaxCharacters) return ("", CvFileProblem.TooLong);
            return text.Count(char.IsLetter) < MinimumText ? ("", CvFileProblem.Scanned) : (text, CvFileProblem.None);
        }
        // The two libraries report a damaged or protected file with many different exceptions. All of them mean the same to the teacher.
        catch (Exception error) when (error is not OutOfMemoryException) { return ("", CvFileProblem.Damaged); }
    }

    private static string? ReadPdf(byte[] file)
    {
        using var pdf = PdfDocument.Open(file);
        return pdf.NumberOfPages > MaxPages ? null : string.Join('\n', pdf.GetPages().Select(CvPage.Read));
    }

    private static bool IsWord(byte[] file)
    {
        using var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
        return zip.GetEntry("word/document.xml") is not null && zip.Entries.Sum(entry => entry.Length) <= MaxUnpacked;
    }

    private static string ReadWord(byte[] file)
    {
        using var word = WordprocessingDocument.Open(new MemoryStream(file), isEditable: false, new OpenSettings { MaxCharactersInPart = 10_000_000 });
        var main = word.MainDocumentPart!;
        var lines = new List<string>();
        foreach (var header in main.HeaderParts) if (header.Header is { } top) AddBlocks(top, lines);
        if (main.Document?.Body is { } body) AddBlocks(body, lines);
        return string.Join('\n', lines);
    }

    /// <summary>Goes through the paragraphs and tables in reading order.</summary>
    private static void AddBlocks(DocumentFormat.OpenXml.OpenXmlElement parent, List<string> lines)
    {
        foreach (var block in parent.ChildElements)
        {
            if (block is Paragraph paragraph) AddParagraph(paragraph, lines);
            else if (block is Table table) foreach (var row in table.Elements<TableRow>()) AddRow(row, lines);
            else if (block is SdtBlock or CustomXmlBlock or SdtContentBlock) AddBlocks(block, lines);
        }
    }

    /// <summary>A row of short cells is one line ("2018 | Physics | Yarmouk University"). In a table that only arranges the page, each cell has its own lines.</summary>
    private static void AddRow(TableRow row, List<string> lines)
    {
        var cells = row.Descendants<TableCell>().Where(cell => cell.Ancestors<TableRow>().First() == row).Select(cell =>
        {
            var own = new List<string>();
            AddBlocks(cell, own);
            return own;
        }).Where(cell => cell.Count > 0).ToList();
        if (cells.All(cell => cell.Count == 1)) { if (cells.Count > 0) lines.Add(string.Join(" | ", cells.Select(cell => cell[0]))); }
        else foreach (var cell in cells) lines.AddRange(cell);
    }

    private static void AddParagraph(Paragraph paragraph, List<string> lines)
    {
        var text = new StringBuilder();
        foreach (var part in paragraph.Descendants().Where(part => part.Ancestors<Paragraph>().First() == paragraph))
            if (part is Text run) text.Append(run.Text);
            else if (part is TabChar) text.Append(" | ");
            else if (part is Break or CarriageReturn) text.Append('\n');
        var bullet = paragraph.ParagraphProperties?.NumberingProperties is not null ? "• " : "";
        foreach (var line in text.ToString().Split('\n').Select(line => line.Trim(' ', '|')).Where(line => line.Length > 0)) lines.Add(bullet + line);
        // Text boxes. Word writes each one twice: the second copy (Fallback) is for old versions.
        foreach (var box in paragraph.Descendants<TextBoxContent>().Where(box => box.Ancestors<Paragraph>().First() == paragraph && !box.Ancestors<DocumentFormat.OpenXml.AlternateContentFallback>().Any()))
            AddBlocks(box, lines);
    }
}
