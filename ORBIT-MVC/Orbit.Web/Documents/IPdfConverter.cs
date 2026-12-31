namespace Orbit.Web.Documents;

/// <summary>
/// Turns a Word file into a PDF file. A page that only needs this, such as the school reports, asks for this interface and so gets no
/// access to the AI services that live next to the converter.
/// </summary>
public interface IPdfConverter
{
    /// <summary>Null when no converter is installed on the server or the conversion failed. The reason is in the log.</summary>
    Task<byte[]?> ConvertToPdfAsync(byte[] docx, CancellationToken cancellationToken = default);
}
