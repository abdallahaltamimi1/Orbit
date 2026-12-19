using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Providers.Ollama;
using Orbit.Ai.Security;

namespace Orbit.Ai.Tests;

/// <summary>Provider locality: protected data only goes to this machine or an explicitly trusted https host, and never through a redirect.</summary>
public class ProviderLocalityTests
{
    [Theory]
    [InlineData("http://localhost:11434")]
    [InlineData("http://LOCALHOST:11434")]
    [InlineData("http://127.0.0.1:11434")]
    [InlineData("http://127.10.20.30:11434")]
    [InlineData("http://[::1]:11434")]
    [InlineData("http://[::ffff:127.0.0.1]:11434")]
    public void This_machine_is_trusted(string url) => Assert.True(ProviderLocality.IsTrustedLocal(url, []));

    [Theory]
    [InlineData("http://10.0.0.5:11434")]                 // private addresses are not safe by themselves
    [InlineData("http://192.168.1.20:11434")]
    [InlineData("http://172.16.0.9:11434")]
    [InlineData("http://[fe80::1]:11434")]
    [InlineData("http://localhost.example.com:11434")]    // look-alike names
    [InlineData("http://127.0.0.1.nip.io:11434")]
    [InlineData("https://ollama.example.com")]
    [InlineData("http://user:pass@localhost:11434")]      // credentials in the address
    [InlineData("ftp://localhost:11434")]
    [InlineData("not a url")]
    [InlineData(null)]
    public void Everything_else_is_untrusted_by_default(string? url) => Assert.False(ProviderLocality.IsTrustedLocal(url, []));

    [Fact] public void An_explicitly_trusted_host_is_trusted_only_over_https_and_only_exactly()
    {
        string[] trusted = ["ai.school.local", "10.0.0.5"];
        Assert.True(ProviderLocality.IsTrustedLocal("https://ai.school.local:11434", trusted));
        Assert.True(ProviderLocality.IsTrustedLocal("https://10.0.0.5", trusted));
        Assert.True(ProviderLocality.IsTrustedLocal("https://AI.SCHOOL.LOCAL", trusted));
        Assert.False(ProviderLocality.IsTrustedLocal("http://ai.school.local:11434", trusted));     // not encrypted
        Assert.False(ProviderLocality.IsTrustedLocal("https://evil.ai.school.local", trusted));      // no suffix matching
        Assert.False(ProviderLocality.IsTrustedLocal("https://ai.school.local.evil.com", trusted));
        Assert.False(ProviderLocality.IsTrustedLocal("https://10.0.0.6", trusted));
    }

    [Theory]
    [InlineData("ai.school.local", true)]
    [InlineData("10.0.0.5", true)]
    [InlineData("https://ai.school.local", false)]
    [InlineData("ai.school.local/path", false)]
    [InlineData("*.school.local", false)]
    [InlineData("user@ai.school.local", false)]
    [InlineData(" ", false)]
    public void Trusted_host_entries_are_bare_hosts(string entry, bool valid) => Assert.Equal(valid, ProviderLocality.EntryProblem(entry) is null);

    private static OllamaProvider Ollama(Action<OllamaOptions> configure)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddOrbitAi(o => { o.Ollama.EmbeddingModel = "m"; configure(o.Ollama); });
        return services.BuildServiceProvider().GetRequiredService<OllamaProvider>();
    }

    [Fact] public void Ollama_locality_follows_the_configured_address()
    {
        Assert.True(Ollama(o => o.BaseUrl = "http://localhost:11434").IsLocal);
        var lan = Ollama(o => o.BaseUrl = "http://192.168.1.20:11434");
        Assert.False(lan.IsLocal);
        Assert.False(lan.Capabilities.IsLocal);
        // The embedding rule follows: school material is never embedded by an untrusted Ollama.
        Assert.False(EmbeddingPrivacy.MayEmbed(lan, [SourceScope.School]));
        Assert.True(EmbeddingPrivacy.MayEmbed(lan, [SourceScope.Curriculum]));
        Assert.True(Ollama(o => { o.BaseUrl = "https://ai.school.local"; o.TrustedLocalHosts = ["ai.school.local"]; }).IsLocal);
    }

    [Fact] public async Task A_redirect_from_the_local_endpoint_is_never_followed()
    {
        // Endpoint B records any request; endpoint A (this machine, trusted) answers every request with a redirect to B.
        using var target = new TcpListener(IPAddress.Loopback, 0);
        target.Start();
        var targetPort = ((IPEndPoint)target.LocalEndpoint).Port;
        var reachedTarget = false;
        _ = Task.Run(async () => { try { using var c = await target.AcceptTcpClientAsync(); reachedTarget = true; } catch { } });

        using var redirector = new TcpListener(IPAddress.Loopback, 0);
        redirector.Start();
        var port = ((IPEndPoint)redirector.LocalEndpoint).Port;
        _ = Task.Run(async () =>
        {
            while (true)
            {
                TcpClient client;
                try { client = await redirector.AcceptTcpClientAsync(); } catch { return; }
                using (client)
                {
                    var stream = client.GetStream();
                    var buffer = new byte[8192];
                    await stream.ReadAsync(buffer);
                    var reply = $"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{targetPort}/api/embed\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(reply));
                }
            }
        });

        var provider = Ollama(o => { o.BaseUrl = $"http://127.0.0.1:{port}"; o.MaxRetries = 0; });
        Assert.True(provider.IsLocal);
        await Assert.ThrowsAnyAsync<Exception>(() => provider.EmbedAsync(["private school text"], "m"));
        await Task.Delay(200);
        Assert.False(reachedTarget);
        redirector.Stop();
        target.Stop();
    }
}
