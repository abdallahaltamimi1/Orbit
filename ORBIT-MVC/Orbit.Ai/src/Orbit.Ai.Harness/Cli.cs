namespace Orbit.Ai.Harness;

public sealed class Cli
{
    public string Command { get; private set; } = "";
    public List<string> Positional { get; } = new();
    private readonly Dictionary<string, string> _opts = new(StringComparer.OrdinalIgnoreCase);
    public static Cli Parse(string[] args)
    {
        var c = new Cli();
        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (a.StartsWith("--")) { var k = a[2..]; if (i + 1 < args.Length && !args[i + 1].StartsWith("--")) c._opts[k] = args[++i]; else c._opts[k] = "true"; }
            else if (c.Command == "") c.Command = a; else c.Positional.Add(a);
        }
        return c;
    }
    public string? Get(string k) => _opts.GetValueOrDefault(k);
    public bool Has(string k) => _opts.ContainsKey(k);
    public static int Usage()
    {
        Console.WriteLine("""
            Orbit.Ai.Harness — isolated verification harness for the ORBIT AI foundation (no ORBIT database is touched).
              health                         Ollama connectivity, version, installed models
              extract <pdf> [--pages a-b]    Show extracted text (checks Arabic extraction quality)
              ingest <pdf> --title T [--subject Physics --grade 9 --lang ar --source-id id --license-note "..."]
              ask "<question>" [--task answer|explain|practice|hint|summarize|plan] [--lang ar|en] [--role student|teacher]
              demo [--pdf <pdf>] [--report <md>]   Scripted end-to-end demonstration
              bench [--models a,b] [--report <md>]  Latency/quality benchmark of installed models
              hosted-eval plan|check|run|ask --config <appsettings> [--models a,b] [--out <folder>]   Manual test of hosted models with invented text
            Common: --store <sqlite file> --model <chat model> --embed-model <model> --ollama-url <url> --timeout <sec>
            """);
        return 1;
    }
}
