using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orbit.Ai.Abstractions;

namespace Orbit.Ai.Harness;

public static class Services
{
    public static ServiceProvider Build(string storePath, Action<AiOptions> configure)
    {
        var s = new ServiceCollection();
        s.AddLogging(b => b.SetMinimumLevel(LogLevel.Error));
        s.AddOrbitAi(configure, storePath, requireAuthorizedSources: false);
        return s.BuildServiceProvider();
    }

    /// <summary>Peak/average working set of all Ollama processes, sampled in the background while a workload runs.</summary>
    public sealed class ResourceSampler : IAsyncDisposable
    {
        private readonly CancellationTokenSource _cts = new(); private readonly Task _task; private long _peak, _sum, _n;
        public ResourceSampler() { _task = Task.Run(async () => { while (!_cts.IsCancellationRequested) { Sample(); try { await Task.Delay(500, _cts.Token); } catch { } } }); }
        private void Sample()
        {
            long ws = 0;
            foreach (var p in Process.GetProcesses()) { try { if ((p.ProcessName.StartsWith("ollama", StringComparison.OrdinalIgnoreCase) || p.ProcessName.StartsWith("llama-server", StringComparison.OrdinalIgnoreCase))) ws += p.WorkingSet64; } catch { } finally { p.Dispose(); } }
            _peak = Math.Max(_peak, ws); _sum += ws; _n++;
        }
        public double PeakGb => _peak / 1073741824.0;
        public double AvgGb => _n == 0 ? 0 : _sum / (double)_n / 1073741824.0;
        public async ValueTask DisposeAsync() { _cts.Cancel(); try { await _task; } catch { } }
    }
}
