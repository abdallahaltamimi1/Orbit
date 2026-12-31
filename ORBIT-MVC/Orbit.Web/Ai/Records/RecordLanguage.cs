using System.Globalization;

namespace Orbit.Web.Ai.Records;

/// <summary>
/// Resource texts follow the language of the request. An answer follows the language of the question, so a tool that uses such texts switches for a moment:
/// <c>using var language = new RecordLanguage(context);</c>
/// </summary>
internal sealed class RecordLanguage : IDisposable
{
    private readonly CultureInfo _before = CultureInfo.CurrentUICulture;
    public RecordLanguage(RecordContext c) => CultureInfo.CurrentUICulture = new CultureInfo(c.Language);
    public void Dispose() => CultureInfo.CurrentUICulture = _before;
}
