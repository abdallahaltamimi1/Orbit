using System.Text.Json;
using Orbit.Ai.Abstractions;

namespace Orbit.Ai.Harness;

/// <summary>Harness-only raw generation evidence. The caller chooses a path outside Git.</summary>
public sealed class RecordingChatProvider(IChatModelProvider inner, string path) : IChatModelProvider
{
    private static readonly object FileGate = new();
    public string Name => inner.Name;
    public bool IsLocal => inner.IsLocal;

    public async Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        var started = DateTimeOffset.UtcNow;
        try
        {
            var response = await inner.ChatAsync(request, cancellationToken);
            Write(new { started, request, response });
            return response;
        }
        catch (Exception ex)
        {
            Write(new { started, request, error = ex.GetType().Name, message = ex.Message });
            throw;
        }
    }

    public IAsyncEnumerable<string> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default)
        => inner.StreamAsync(request, cancellationToken);

    public Task<ProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default)
        => inner.CheckHealthAsync(cancellationToken);

    private void Write(object record)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path));
        if (folder is not null) Directory.CreateDirectory(folder);
        lock (FileGate) File.AppendAllText(path, JsonSerializer.Serialize(record) + Environment.NewLine);
    }
}
