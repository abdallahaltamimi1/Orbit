// TEST STAND-IN for Poppler pdfinfo (Poppler is not installed on this machine). It prints only the two lines
// LessonPreparationPagination parses, read with the Windows PDF engine (Windows.Data.Pdf):
//   Pages:          N
//   Page size:      W x H pts      (first page; DIPs * 72/96)
// It is NOT Poppler and is used only by the isolated acceptance host. Real Poppler remains a deployment prerequisite.
using Windows.Data.Pdf;
using Windows.Storage;
if (args.Length != 1 || !File.Exists(args[0])) { Console.Error.WriteLine("usage: pdfinfo <file.pdf>"); return 1; }
try
{
    var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(args[0]));
    var pdf = await PdfDocument.LoadFromFileAsync(file);
    using var page = pdf.GetPage(0);
    var w = page.Size.Width * 72.0 / 96.0; var h = page.Size.Height * 72.0 / 96.0;
    Console.WriteLine("Producer:       pdfinfo-standin (Windows.Data.Pdf)");
    Console.WriteLine($"Pages:          {pdf.PageCount}");
    Console.WriteLine(FormattableString.Invariant($"Page size:      {w:0.##} x {h:0.##} pts"));
    return 0;
}
catch (Exception ex) { Console.Error.WriteLine("Syntax Error: " + ex.Message); return 1; }
