using TesseractOCR;
using TesseractOCR.Enums;
using TesseractOCR.Pdf.SkiaSharp;

namespace Orbit.Ai.Ingestion;

/// <summary>
/// Optional OCR adapter. The caller supplies reviewed language data and explicitly enables this
/// adapter; normal ingestion never turns on OCR or trusts its output automatically.
/// </summary>
public sealed class TesseractPdfPageOcr(string languageDataDirectory, string languages = "ara+eng") : IPdfPageOcr
{
    public IReadOnlyList<OcrReviewCandidate> Recognize(byte[] pdfBytes, IReadOnlySet<int> pages)
    {
        if (pages.Count == 0) return [];
        if (!Directory.Exists(languageDataDirectory))
            throw new DirectoryNotFoundException($"OCR language data directory does not exist: {languageDataDirectory}");

        using var engine = new Engine(languageDataDirectory, languages, EngineMode.LstmOnly);
        var results = new List<OcrReviewCandidate>();
        var pageNumber = 0;
        foreach (var image in PdfImage.RenderPages(pdfBytes, dpi: 300))
        {
            pageNumber++;
            using (image)
            {
                if (!pages.Contains(pageNumber)) continue;
                using var recognized = engine.Process(image);
                results.Add(new OcrReviewCandidate(pageNumber, recognized.Text.Trim(), recognized.MeanConfidence));
            }
        }
        return results;
    }
}
