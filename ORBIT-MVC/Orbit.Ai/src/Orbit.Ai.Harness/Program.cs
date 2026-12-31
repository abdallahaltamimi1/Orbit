using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orbit.Ai;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Harness;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Ai.Providers.Ollama;

Console.OutputEncoding = Encoding.UTF8;
var cli = Cli.Parse(args);
if (cli.Command is "" or "help") { Cli.Usage(); return 0; }
if (cli.Command == "hosted-eval") return await HostedEvaluation.RunAsync(cli);

var storePath = cli.Get("store") ?? Path.Combine(Path.GetTempPath(), "orbit-ai-harness.db");
var services = new ServiceCollection();
services.AddLogging(b => b.SetMinimumLevel(cli.Has("verbose") ? LogLevel.Information : LogLevel.Error).AddSimpleConsole());
services.AddOrbitAi(o =>
{
    o.Ollama.BaseUrl = cli.Get("ollama-url") ?? Environment.GetEnvironmentVariable("ORBIT_AI_OLLAMA_URL") ?? o.Ollama.BaseUrl;
    o.Ollama.ChatModel = cli.Get("model") ?? Environment.GetEnvironmentVariable("ORBIT_AI_CHAT_MODEL") ?? o.Ollama.ChatModel;
    o.Ollama.EmbeddingModel = cli.Get("embed-model") ?? Environment.GetEnvironmentVariable("ORBIT_AI_EMBED_MODEL") ?? "";
    if (cli.Has("cpu") || Environment.GetEnvironmentVariable("ORBIT_AI_CPU") == "1") o.Ollama.NumGpu = 0;
    if (cli.Get("timeout") is { } t) o.Ollama.ChatTimeout = TimeSpan.FromSeconds(double.Parse(t));
    if (cli.Get("max-tokens") is { } mt) o.Ollama.MaxOutputTokens = int.Parse(mt);
}, storePath, requireAuthorizedSources: false); // pilot harness only: textbook authorization is unverified, so the production gate is relaxed here and reported.
if (cli.Get("raw-log") is { } rawLog)
    services.AddSingleton<IChatModelProvider>(sp => new RecordingChatProvider(sp.GetRequiredService<OllamaProvider>(), rawLog));
using var sp = services.BuildServiceProvider();

var student = new AiPrincipal("harness-student", AiRole.Student, "harness-school", new[] { "9" });
var teacher = new AiPrincipal("harness-teacher", AiRole.Teacher, "harness-school");
var admin = new AiPrincipal("harness-admin", AiRole.PlatformAdmin);
var ctx = new HarnessContext(sp, student, teacher, admin, storePath, cli);

try
{
    return cli.Command switch
    {
        "health" => await Commands.Health(ctx),
        "extract" => Commands.Extract(ctx),
        "ingest" => await Commands.Ingest(ctx),
        "ask" => await Commands.Ask(ctx),
        "search" => await Commands.Search(ctx),
        "calc" => await Commands.Calculate(ctx),
        "validate" => await Commands.Validate(ctx),
        "demo" => await Demo.Run(ctx),
        "bench" => await Bench.Run(ctx),
        "tasks" => await TaskChecks.Run(ctx),
        _ => Cli.Usage()
    };
}
catch (OperationCanceledException) { Console.WriteLine("cancelled"); return 130; }
