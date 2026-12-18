using System.Diagnostics;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Microsoft.Extensions.DependencyInjection;

namespace Orbit.Ai.Harness;

public static class Commands
{
    public static async Task<int> Health(HarnessContext c)
    {
        var h = await c.Get<IChatModelProvider>().CheckHealthAsync();
        Console.WriteLine($"reachable={h.Reachable} version={h.Version} error={h.Error}");
        foreach (var m in h.Models) Console.WriteLine("  model: " + m);
        return h.Reachable ? 0 : 2;
    }

    public static int Extract(HarnessContext c)
    {
        var path = c.Cli.Positional[0]; var range = (c.Cli.Get("pages") ?? "1-3").Split('-'); var from = int.Parse(range[0]); var to = int.Parse(range[^1]);
        using var fs = File.OpenRead(path);
        var doc = new PdfTextExtractor().Extract(fs, path);
        Console.WriteLine($"pages with text: {doc.PageCount}; warnings: {string.Join(" | ", doc.Warnings)}");
        foreach (var p in doc.Pages.Where(p => p.Number >= from && p.Number <= to)) { Console.WriteLine($"=== page {p.Number} ==="); Console.WriteLine(p.Text); }
        return 0;
    }

    public static async Task<int> Ingest(HarnessContext c)
    {
        var path = c.Cli.Positional[0];
        var src = new KnowledgeSource
        {
            Id = c.Cli.Get("source-id") ?? "src-" + Path.GetFileNameWithoutExtension(path).GetHashCode().ToString("x"),
            Title = c.Cli.Get("title") ?? Path.GetFileNameWithoutExtension(path), Subject = c.Cli.Get("subject") ?? "Physics", GradeLevel = c.Cli.Get("grade") ?? "9",
            Language = c.Cli.Get("lang") ?? "ar", Publisher = c.Cli.Get("publisher"), Scope = SourceScope.Curriculum, Authorization = AuthorizationStatus.Unverified,
            LicenseNote = c.Cli.Get("license-note") ?? "UNVERIFIED: local pilot copy; authorization to be confirmed by the content owner before any production use."
        };
        var sw = Stopwatch.StartNew();
        using var fs = File.OpenRead(path);
        var res = await c.Get<IngestionService>().IngestAsync(c.Admin, src, fs, path, progress: new Progress<string>(s => Console.WriteLine("  .. " + s)));
        Console.WriteLine($"source={res.Source.Id} version={res.Version.Number} chunks={res.ChunkCount} embedded={res.EmbeddedCount} unchanged={res.Unchanged} pages={res.Version.PageCount} in {sw.Elapsed.TotalSeconds:0.0}s");
        foreach (var w in res.Warnings) Console.WriteLine("  warning: " + w);
        return 0;
    }

    public static async Task<int> Search(HarnessContext c)
    {
        var r = await c.Get<Orbit.Ai.Retrieval.HybridRetriever>().RetrieveAsync(c.Cli.Positional[0], new RetrievalFilter(c.Student), 5);
        Console.WriteLine($"mode={r.Mode} sufficient={r.Sufficient} coverage={r.TermCoverage:0.00} terms={string.Join(',', r.QueryTerms)}");
        foreach (var h in r.Chunks) Console.WriteLine($"- score={h.Score:0.000} lex={h.LexicalScore:0.000} vec={h.VectorScore:0.000} p.{h.Chunk.PageStart}-{h.Chunk.PageEnd} | {h.Chunk.Text[..Math.Min(200, h.Chunk.Text.Length)]}");
        return 0;
    }

    public static async Task<int> Calculate(HarnessContext c)
    {
        var question = c.Cli.Positional[0];
        var retrieved = await c.Get<Orbit.Ai.Retrieval.HybridRetriever>().RetrieveAsync(question,
            new RetrievalFilter(c.Student, c.Cli.Get("subject"), c.Cli.Get("grade")), 5);
        if (SourceWorkPowerSolver.IsQuestion(question))
        {
            var formulas = await c.Get<Orbit.Ai.Retrieval.HybridRetriever>().RetrieveAsync(
                "WF = F d P = WF / Δt الشغل يساوي التغير في الطاقة الحركية",
                new RetrievalFilter(c.Student, c.Cli.Get("subject"), c.Cli.Get("grade")), 5);
            var proofSources = retrieved.Chunks.Concat(formulas.Chunks).DistinctBy(chunk => chunk.Chunk.Id).ToList();
            if (SourceWorkPowerSolver.TrySolve(question, proofSources, out var work))
            {
                Console.WriteLine($"work={work!.Work} J power={work.Power} W deltaKE={work.Work} J " +
                    $"sources=S{work.WorkNumber},S{work.PowerNumber},S{work.EnergyNumber}");
                return 0;
            }
        }
        if (SourceSpeedSolver.TrySolve(question, retrieved.Chunks, out var speed))
        {
            Console.WriteLine($"speed={speed!.Speed} m/s from {speed.DistanceMetres} m / {speed.TimeInputs} " +
                $"problem=S{speed.ProblemNumber} formula=S{speed.FormulaNumber}");
            return 0;
        }
        if (!retrieved.Sufficient || !SourceConversionSolver.TrySolve(question, retrieved.Chunks, out var solution))
        { Console.WriteLine("no source-verified conversion"); return 3; }
        Console.WriteLine($"{solution!.Input} {solution.From} = {solution.Result.Value} {solution.To} [S{solution.SourceNumber}] p.{solution.Source.Chunk.PageStart}-{solution.Source.Chunk.PageEnd}");
        Console.WriteLine("evidence: " + solution.Evidence);
        return 0;
    }

    public static async Task<int> Validate(HarnessContext c)
    {
        var question = c.Cli.Positional[0];
        var answer = File.ReadAllText(c.Cli.Get("answer-file") ?? throw new ArgumentException("--answer-file required"));
        var retrieved = await c.Get<Orbit.Ai.Retrieval.HybridRetriever>().RetrieveAsync(question,
            new RetrievalFilter(c.Student, c.Cli.Get("subject"), c.Cli.Get("grade")), 5);
        var supported = ClaimSupport.HasSupportedClaims(answer, question, retrieved.Chunks);
        Console.WriteLine($"supported={supported} sufficient={retrieved.Sufficient}");
        foreach (var sentence in System.Text.RegularExpressions.Regex.Split(answer, @"(?<=[.!?؟])\s+|\r?\n+")
            .Where(sentence => !string.IsNullOrWhiteSpace(sentence)))
            Console.WriteLine($"  claim={ClaimSupport.HasSupportedClaims(sentence, question, retrieved.Chunks)} {sentence}");
        foreach (var chunk in retrieved.Chunks.Select((item, index) => (item, index)))
        {
            Console.WriteLine($"S{chunk.index + 1}: p.{chunk.item.Chunk.PageStart}-{chunk.item.Chunk.PageEnd}");
            if (c.Cli.Has("verbose") && !string.IsNullOrWhiteSpace(chunk.item.Chunk.RegionMetadata))
            {
                using var metadata = System.Text.Json.JsonDocument.Parse(chunk.item.Chunk.RegionMetadata);
                foreach (var region in metadata.RootElement.EnumerateArray())
                {
                    var start = region.GetProperty("TextStart").GetInt32();
                    var length = region.GetProperty("TextLength").GetInt32();
                    Console.WriteLine("    " + chunk.item.Chunk.Text.Substring(start, length));
                }
            }
        }
        return supported ? 0 : 3;
    }

    public static async Task<int> Ask(HarnessContext c)
    {
        var task = (c.Cli.Get("task") ?? "answer") switch { "explain" => EducationalTask.Explain, "practice" => EducationalTask.PracticeQuestions, "hint" => EducationalTask.Hint, "summarize" => EducationalTask.Summarize, "plan" => EducationalTask.TeacherLessonPlan, _ => EducationalTask.AnswerQuestion };
        var who = c.Cli.Get("role") == "teacher" ? c.Teacher : c.Student;
        var ans = await c.Get<RagService>().AskAsync(new AiRequest(who, task, c.Cli.Positional[0], c.Cli.Get("subject"), c.Cli.Get("grade"), c.Cli.Get("lang")));
        Print(ans);
        return ans.IsSuccess ? 0 : 3;
    }

    public static void Print(AiAnswer a)
    {
        Console.WriteLine($"[{a.Status}] lang={a.Language} model={a.Model} retrieval={a.RetrievalMode} coverage={a.TermCoverage:0.00} {a.Elapsed.TotalSeconds:0.0}s");
        Console.WriteLine(a.Text);
        foreach (var ci in a.Citations) Console.WriteLine($"   [{ci.Marker}] {ci.SourceTitle} v{ci.Version} p.{ci.PageStart}{(ci.PageEnd != ci.PageStart ? "-" + ci.PageEnd : "")}{(ci.Heading is null ? "" : " — " + ci.Heading)}{(ci.Cited ? "" : " (related)")}");
        foreach (var w in a.Warnings) Console.WriteLine("   ! " + w);
    }
}
