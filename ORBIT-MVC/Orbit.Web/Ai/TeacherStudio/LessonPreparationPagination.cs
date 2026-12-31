using System.Diagnostics;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Orbit.Web.Ai.TeacherStudio;

// Inactive until the localized export route and renderer deployment are explicitly approved.
public enum PreparationPaginationState { Ready, Overflow, VerificationUnavailable, InvalidContent, ExportFailure }

public sealed record PreparationPaginationResult(PreparationPaginationState State, int? Pages, string? Detail);

/// <summary>Checks actual DOCX pagination with an isolated LibreOffice profile and pdfinfo.</summary>
public sealed class LessonPreparationPagination(IConfiguration configuration, ILogger<LessonPreparationPagination>? log = null) : Orbit.Web.Documents.IPdfConverter
{
    private const string SofficeSetting = "Orbit:TeacherStudio:PreparationTemplate:Renderer:SofficePath";
    private static readonly SemaphoreSlim Workers = new(2, 2);

    /// <summary>Where the LibreOffice installers put the program. Fixed folders only: the PATH of the user is not searched.</summary>
    private static readonly string[] StandardSofficePaths = OperatingSystem.IsWindows()
        ? [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "LibreOffice", "program", "soffice.exe"),
           Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "LibreOffice", "program", "soffice.exe")]
        : ["/usr/bin/soffice", "/usr/lib/libreoffice/program/soffice"];

    public async Task<PreparationPaginationResult> VerifyAsync(byte[] docx, CancellationToken cancellationToken = default)
    {
        if (docx.Length is 0 or > 10_000_000) return new(PreparationPaginationState.InvalidContent, null, "Document size is invalid.");
        try
        {
            using var stream = new MemoryStream(docx);
            using var document = WordprocessingDocument.Open(stream, false);
            if (document.MainDocumentPart?.Document?.Body is null)
                return new(PreparationPaginationState.InvalidContent, null, "Word document body is missing.");
            var tags = document.MainDocumentPart.Document.Descendants<SdtElement>()
                .Select(control => control.SdtProperties?.GetFirstChild<Tag>()?.Val?.Value)
                .Where(tag => tag?.StartsWith("orbit.", StringComparison.Ordinal) == true).ToList();
            var expected = LessonPreparationTemplate.SectionFields.Concat(["Subject", "UnitTitle", "Topic", "PeriodCount",
                "GradeSection", "AttendanceSummary", "PeriodOrder", "DeliveryDate"])
                .Select(field => "orbit." + field).ToHashSet(StringComparer.Ordinal);
            if (tags.Count != expected.Count || tags.Distinct().Count() != tags.Count || !expected.SetEquals(tags!))
                return new(PreparationPaginationState.InvalidContent, null, "Preparation fields are incomplete.");
        }
        catch (Exception ex) when (ex is OpenXmlPackageException or IOException or InvalidDataException or System.IO.FileFormatException)
        { return new(PreparationPaginationState.InvalidContent, null, "Word document could not be read."); }

        var soffice = configuration["Orbit:TeacherStudio:PreparationTemplate:Renderer:SofficePath"];
        var pdfinfo = configuration["Orbit:TeacherStudio:PreparationTemplate:Renderer:PdfInfoPath"];
        if (!File.Exists(soffice) || !File.Exists(pdfinfo))
            return new(PreparationPaginationState.VerificationUnavailable, null, "Document renderer is unavailable.");

        var timeoutSeconds = ReadBoundedInt("TimeoutSeconds", 60, 5, 180);
        var tempRoot = configuration["Orbit:TeacherStudio:PreparationTemplate:Renderer:TemporaryDirectory"];
        var parent = string.IsNullOrWhiteSpace(tempRoot) ? Path.GetTempPath() : Path.GetFullPath(tempRoot);
        var root = Path.Combine(parent, "orbit-preparation-" + Guid.NewGuid().ToString("N"));
        var acquired = false;
        try
        {
            await Workers.WaitAsync(cancellationToken);
            acquired = true;
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            var output = Path.Combine(root, "output");
            var profile = Path.Combine(root, "profile");
            Directory.CreateDirectory(output);
            Directory.CreateDirectory(profile);
            var input = Path.Combine(root, "preparation.docx");
            await File.WriteAllBytesAsync(input, docx, cancellationToken);
            var args = new[] { "-env:UserInstallation=" + new Uri(profile + Path.DirectorySeparatorChar).AbsoluteUri,
                "--headless", "--convert-to", "pdf", "--outdir", output, input };
            var converted = await RunAsync(soffice!, args, timeoutCts.Token, timeoutSeconds);
            if (converted.ExitCode != 0) return new(PreparationPaginationState.ExportFailure, null, "Document conversion failed.");
            var pdf = Path.Combine(output, "preparation.pdf");
            if (!File.Exists(pdf)) return new(PreparationPaginationState.ExportFailure, null, "Document conversion produced no PDF.");
            var pdfBytes = await File.ReadAllBytesAsync(pdf, cancellationToken);
            if (pdfBytes.Length < 8 || !pdfBytes.AsSpan(0, 5).SequenceEqual("%PDF-"u8))
                return new(PreparationPaginationState.ExportFailure, null, "Rendered output is not a PDF.");
            var info = await RunAsync(pdfinfo!, [pdf], timeoutCts.Token, timeoutSeconds);
            if (info.ExitCode != 0) return new(PreparationPaginationState.ExportFailure, null, "PDF inspection failed.");
            var pages = Regex.Match(info.Output, @"(?m)^Pages:\s*(\d+)\s*$");
            var size = Regex.Match(info.Output, @"(?m)^Page size:\s*([\d.]+) x ([\d.]+) pts");
            if (!pages.Success || !int.TryParse(pages.Groups[1].Value, out var count) || count < 1 ||
                !size.Success || !double.TryParse(size.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var width) ||
                !double.TryParse(size.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture, out var height) ||
                width < 830 || width > 850 || height < 585 || height > 605)
                return new(PreparationPaginationState.ExportFailure, null, "PDF page geometry could not be verified.");
            return count == 1
                ? new(PreparationPaginationState.Ready, count, null)
                : new(PreparationPaginationState.Overflow, count, "Preparation exceeds one page. Review the content before export.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { return new(PreparationPaginationState.VerificationUnavailable, null, "Document renderer timed out."); }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        { return new(PreparationPaginationState.VerificationUnavailable, null, "Document renderer could not run."); }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { /* locked temporary files are left for an operator-managed temp sweep */ }
            if (acquired) Workers.Release();
        }
    }

    /// <summary>
    /// The Word file converted to PDF by the same isolated LibreOffice run used for pagination checks. Null when LibreOffice is not
    /// installed or the conversion fails, and the reason is then in the log as an error. Nothing is cached or kept.
    /// </summary>
    public async Task<byte[]?> ConvertToPdfAsync(byte[] docx, CancellationToken cancellationToken = default)
    {
        if (docx.Length == 0) return Failed("The Word file is empty.");
        if (FindSoffice() is not { } soffice) return null;
        var timeoutSeconds = ReadBoundedInt("TimeoutSeconds", 60, 5, 180);
        var tempRoot = configuration["Orbit:TeacherStudio:PreparationTemplate:Renderer:TemporaryDirectory"];
        var parent = string.IsNullOrWhiteSpace(tempRoot) ? Path.GetTempPath() : Path.GetFullPath(tempRoot);
        var root = Path.Combine(parent, "orbit-preparation-pdf-" + Guid.NewGuid().ToString("N"));
        var acquired = false;
        try
        {
            await Workers.WaitAsync(cancellationToken);
            acquired = true;
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            var output = Path.Combine(root, "output");
            var profile = Path.Combine(root, "profile");
            Directory.CreateDirectory(output);
            Directory.CreateDirectory(profile);
            var input = Path.Combine(root, "preparation.docx");
            await File.WriteAllBytesAsync(input, docx, cancellationToken);
            var args = new[] { "-env:UserInstallation=" + new Uri(profile + Path.DirectorySeparatorChar).AbsoluteUri,
                "--headless", "--convert-to", "pdf", "--outdir", output, input };
            var converted = await RunAsync(soffice, args, timeoutCts.Token, timeoutSeconds);
            var pdf = Path.Combine(output, "preparation.pdf");
            if (converted.ExitCode != 0 || !File.Exists(pdf))
                return Failed($"LibreOffice made no PDF. Exit code {converted.ExitCode}, output: {converted.Output.Trim()}");
            var bytes = await File.ReadAllBytesAsync(pdf, cancellationToken);
            return bytes.Length >= 8 && bytes.AsSpan(0, 5).SequenceEqual("%PDF-"u8) ? bytes : Failed("The file LibreOffice made is not a PDF.");
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested) { return Failed($"LibreOffice did not finish within {timeoutSeconds} seconds.", ex); }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException) { return Failed($"LibreOffice could not run. Program {soffice}, temporary folder {parent}", ex); }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            if (acquired) Workers.Release();
        }
    }

    /// <summary>The configured program. Without a setting, LibreOffice in its standard folder. A wrong setting is an error, not a reason to use another program.</summary>
    private string? FindSoffice()
    {
        var configured = configuration[SofficeSetting];
        var found = string.IsNullOrWhiteSpace(configured) ? StandardSofficePaths.FirstOrDefault(File.Exists) : File.Exists(configured) ? configured : null;
        if (found is null)
            Failed(string.IsNullOrWhiteSpace(configured)
                ? $"LibreOffice was not found in {string.Join(" or ", StandardSofficePaths)}. Install it, or set {SofficeSetting}."
                : $"The program in {SofficeSetting} does not exist: {configured}");
        return found;
    }

    /// <summary>Records why there is no PDF, with the trace id that the browser shows, so the two can be matched.</summary>
    private byte[]? Failed(string reason, Exception? exception = null)
    {
        log?.LogError(exception, "PDF export failed: {Reason} TraceId: {TraceId}", reason, Activity.Current?.Id);
        return null;
    }

    private int ReadBoundedInt(string name, int fallback, int min, int max)
    {
        var raw = configuration[$"Orbit:TeacherStudio:PreparationTemplate:Renderer:{name}"];
        return raw is null ? fallback : int.TryParse(raw, out var value) && value >= min && value <= max ? value : fallback;
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(string file, IEnumerable<string> args, CancellationToken cancellationToken, int timeoutSeconds)
    {
        using var process = new Process { StartInfo = new ProcessStartInfo(file) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true } };
        foreach (var arg in args) process.StartInfo.ArgumentList.Add(arg);
        process.Start();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, await stdout + await stderr);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(true);
            throw;
        }
    }
}
