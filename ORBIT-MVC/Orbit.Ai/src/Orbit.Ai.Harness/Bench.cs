using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Retrieval;
using Orbit.Ai.Security;

namespace Orbit.Ai.Harness;

public static class Bench
{
    // lesson page ranges from the textbook's own table of contents (PDF page = printed page)
    private static readonly (string Q, string Lang, int From, int To, string Topic)[] RetrievalSet =
    {
        ("ما هي وحدات الكتلة والطول والزمن في النظام الدولي؟", "ar", 10, 18, "SI units"),
        ("كيف أحول من الساعة إلى الثواني؟", "ar", 10, 18, "unit conversion"),
        ("كم رقما معنويا في العدد 0.0250؟", "ar", 19, 29, "significant figures"),
        ("كيف أقرب عددا إلى عدد محدد من الأرقام المعنوية؟", "ar", 19, 29, "rounding"),
        ("ما الفرق بين الخطأ العشوائي والخطأ المنتظم؟", "ar", 30, 42, "measurement error"),
        ("ماذا نفعل لتقليل أثر الأخطاء عند تكرار القياس؟", "ar", 30, 42, "averaging"),
        ("جسم ساكن لا يتحرك إلا إذا أثرت فيه قوة", "ar", 46, 53, "Newton 1 (inertia)"),
        ("ما علاقة القوة المحصلة بتسارع الجسم وكتلته؟", "ar", 46, 53, "Newton 2"),
        ("ما هي قوة الاحتكاك وما أنواعها؟", "ar", 54, 62, "friction"),
        ("قوى التلامس والقوى المؤثرة عن بعد", "ar", 54, 62, "contact vs field forces"),
        ("كيف أحسب الشغل المبذول عند دفع صندوق؟", "ar", 66, 75, "work"),
        ("ما هي القدرة وما وحدة قياسها؟", "ar", 66, 75, "power"),
        ("ما هي الرافعة وما فائدتها الميكانيكية؟", "ar", 76, 89, "lever"),
        ("كيف تقلل البكرة الجهد اللازم لرفع حمل؟", "ar", 76, 89, "pulley"),
        ("What is the SI unit of mass?", "en", 10, 18, "SI units"),
        ("How do I count significant figures?", "en", 19, 29, "significant figures"),
        ("What is the difference between random and systematic error?", "en", 30, 42, "measurement error"),
        ("Explain Newton's first law of inertia.", "en", 46, 53, "Newton 1"),
        ("What is friction?", "en", 54, 62, "friction"),
        ("Define work and power.", "en", 66, 75, "work and power"),
        ("What is a lever?", "en", 76, 89, "lever"),
        ("لماذا يستمر الجسم المتحرك بالحركة دون قوة؟", "ar", 46, 53, "hard: inertia paraphrase"),
        ("ما الذي يجعل الكرة تتوقف بعد دحرجتها على الأرض؟", "ar", 46, 62, "hard: friction paraphrase"),
        ("كيف أعرف أن قياسي قريب من القيمة الحقيقية؟", "ar", 30, 42, "hard: accuracy paraphrase"),
        ("لماذا يسهل رفع الأحمال الثقيلة باستخدام أدوات بسيطة؟", "ar", 76, 89, "hard: simple machines paraphrase"),
        ("ما الطاقة التي يمتلكها جسم بسبب حركته؟", "ar", 66, 75, "hard: kinetic energy paraphrase"),
        ("Why do heavy objects need more force to start moving?", "en", 46, 53, "hard: mass and acceleration"),
        ("How much energy does a moving car have?", "en", 66, 75, "hard: kinetic energy"),
        ("Which tool helps lift a heavy load with a small effort?", "en", 76, 89, "hard: simple machines"),
        ("How precise is a ruler measurement?", "en", 19, 42, "hard: precision"),
    };

    public static async Task<int> Run(HarnessContext c)
    {
        var mode = c.Cli.Positional.FirstOrDefault() ?? "models";
        return mode switch { "retrieval" => await Retrieval(c), "models" => await Models(c), "rescore" => await Rescore.Run(c), _ => Cli.Usage() };
    }

    // ───────────────────────────── retrieval (embedding models) ─────────────────────────────
    private static async Task<int> Retrieval(HarnessContext c)
    {
        var pdf = c.Cli.Get("pdf") ?? throw new ArgumentException("--pdf required");
        var embedModels = (c.Cli.Get("embed-models") ?? "embeddinggemma,bge-m3").Split(',', StringSplitOptions.RemoveEmptyEntries);
        var md = new StringBuilder("# Retrieval benchmark — Grade 9 Physics, semester 1\n\n");
        md.AppendLine($"{RetrievalSet.Length} labelled queries ({RetrievalSet.Count(q => q.Lang == "ar")} Arabic, {RetrievalSet.Count(q => q.Lang == "en")} English against the Arabic textbook). A hit = a top-k chunk overlaps the lesson's page range from the book's table of contents. Glossary pages (90-92) are also accepted.\n");
        md.AppendLine("| Strategy | Index time | hit@1 | hit@3 | hit@5 | MRR | AR hit@5 | EN hit@5 | hard-set hit@5 | hard-set MRR | median query latency |").AppendLine("|---|---|---|---|---|---|---|---|---|---|---|");
        var rows = new List<string>(); var details = new List<string>();
        var strategies = new List<string?> { null }; strategies.AddRange(embedModels);
        foreach (var em in strategies)
        {
            var name = em ?? "lexical-only (BM25)";
            var db = Path.Combine(Path.GetDirectoryName(c.StorePath)!, $"retrieval-{(em ?? "lexical").Replace(':', '_')}.db");
            foreach (var f in new[] { db, db + "-wal", db + "-shm" }) if (File.Exists(f)) File.Delete(f);
            using var sp = Services.Build(db, o => { o.Ollama.EmbeddingModel = em ?? ""; if (c.Cli.Has("cpu")) o.Ollama.NumGpu = 0; });
            var src = new KnowledgeSource { Id = "g9-physics-s1", Title = "g9 physics s1", Subject = "Physics", GradeLevel = "9", Language = "ar", Authorization = AuthorizationStatus.Unverified };
            var sw = Stopwatch.StartNew();
            using (var fs = File.OpenRead(pdf)) await sp.GetRequiredService<IngestionService>().IngestAsync(c.Admin, src, fs, pdf);
            var indexTime = sw.Elapsed;
            var retriever = sp.GetRequiredService<HybridRetriever>();
            int h1 = 0, h3 = 0, h5 = 0, arH5 = 0, enH5 = 0; double mrr = 0; var lat = new List<double>(); int hardH5 = 0; double hardMrr = 0;
            var detail = new StringBuilder($"\n<details><summary>Per-query detail — {name}</summary>\n\n| Query | Expected pages | Top-5 pages | First hit rank |\n|---|---|---|---|\n");
            foreach (var q in RetrievalSet)
            {
                sw.Restart();
                var res = await retriever.RetrieveAsync(q.Q, new RetrievalFilter(c.Student), 5);
                lat.Add(sw.Elapsed.TotalMilliseconds);
                bool Hit(RetrievedChunk r) => (r.Chunk.PageStart <= q.To && r.Chunk.PageEnd >= q.From) || (r.Chunk.PageStart <= 92 && r.Chunk.PageEnd >= 90);
                var rank = res.Chunks.Select((r, i) => (r, i)).Where(x => Hit(x.r)).Select(x => x.i + 1).DefaultIfEmpty(0).First();
                if (rank == 1) h1++; if (rank is >= 1 and <= 3) h3++; if (rank >= 1 && q.Topic.StartsWith("hard")) { hardH5++; hardMrr += 1.0 / rank; } if (rank >= 1) { h5++; mrr += 1.0 / rank; if (q.Lang == "ar") arH5++; else enH5++; }
                detail.AppendLine($"| {q.Q} | {q.From}-{q.To} | {string.Join(", ", res.Chunks.Select(r => $"{r.Chunk.PageStart}-{r.Chunk.PageEnd}"))} | {(rank == 0 ? "miss" : rank.ToString())} |");
            }
            detail.AppendLine("\n</details>");
            var n = RetrievalSet.Length; var nAr = RetrievalSet.Count(q => q.Lang == "ar"); var nEn = n - nAr; var nHard = RetrievalSet.Count(q => q.Topic.StartsWith("hard"));
            lat.Sort();
            var row = $"| {name} | {indexTime.TotalSeconds:0}s | {h1}/{n} | {h3}/{n} | {h5}/{n} | {mrr / n:0.00} | {arH5}/{nAr} | {enH5}/{nEn} | {hardH5}/{nHard} | {hardMrr / nHard:0.00} | {lat[lat.Count / 2]:0} ms |";
            rows.Add(row);
            details.Add(detail.ToString());
            Console.WriteLine(row);
        }
        foreach (var r in rows) md.AppendLine(r);
        foreach (var d in details) md.Append(d);
        var path = c.Cli.Get("report"); if (path is not null) { File.WriteAllText(path, md.ToString(), new UTF8Encoding(true)); Console.WriteLine("report: " + path); }
        return 0;
    }

    // ───────────────────────────── chat models ─────────────────────────────
    private static async Task<int> Models(HarnessContext c)
    {
        var models = (c.Cli.Get("models") ?? "gemma3:4b").Split(',', StringSplitOptions.RemoveEmptyEntries);
        var rag = c.Get<RagService>(); var retriever = c.Get<HybridRetriever>(); var chat = c.Get<IChatModelProvider>();
        var md = new StringBuilder("# Chat-model benchmark — CPU-only, 15.7 GB RAM laptop\n\n");
        md.AppendLine("Same retrieval, same prompts, each model answers the in-book questions; the \"forced-context trap\" gives the model unrelated context to test refusal instead of invention.\n");
        md.AppendLine("| Model | Load/warm-up | Median answer | Max answer | Tokens/s (median) | Peak RAM (Ollama) | Keyword recall | Cited | Language correct | Support* | Trap refused |").AppendLine("|---|---|---|---|---|---|---|---|---|---|---|");
        var details = new StringBuilder();
        using var http = new HttpClient { BaseAddress = new Uri(c.Cli.Get("ollama-url") ?? "http://localhost:11434"), Timeout = TimeSpan.FromMinutes(5) };
        var inBook = Questions.All.Where(q => q.InKnowledgeBase).ToArray();
        var maxQ = int.TryParse(c.Cli.Get("questions"), out var mq) ? mq : inBook.Length; inBook = inBook.Take(maxQ).ToArray();

        foreach (var m in models)
        {
            Console.WriteLine($"\n### {m}");
            await using var sampler = new Services.ResourceSampler();
            var warm = Stopwatch.StartNew();
            try { await chat.ChatAsync(new ChatRequest(new[] { new ChatMessage(ChatRole.User, "Reply with: ok") }, m, 0, 5, TimeSpan.FromMinutes(15))); }
            catch (AiProviderException ex) { md.AppendLine($"| {m} | failed: {ex.Kind} | | | | | | | | | |"); Console.WriteLine("warm-up failed: " + ex.Message); continue; }
            var loadTime = warm.Elapsed;
            var times = new List<double>(); var tps = new List<double>(); var recalls = new List<double>(); var supports = new List<double>(); int cited = 0, langOk = 0, answered = 0;
            details.AppendLine($"\n## {m}\n");
            foreach (var q in inBook)
            {
                var req = new AiRequest(c.Student, q.Task, q.Text, "Physics", "9", q.Lang, Model: m);
                var ans = await rag.AskAsync(req);
                var chunks = (await retriever.RetrieveAsync(q.Lang == "ar" ? q.Text : q.Text, new RetrievalFilter(c.Student), 5)).Chunks;
                answered++; times.Add(ans.Elapsed.TotalSeconds);
                var rec = Questions.KeywordRecall(q, ans.Text); recalls.Add(rec);
                supports.Add(Questions.Support(ans.Text, chunks.Select(x => x.Chunk.Text), q.Text));
                if (ans.Citations.Any(ci => ci.Cited)) cited++;
                if (Orbit.Ai.Text.ArabicText.ArabicRatio(ans.Text) >= 0.5 == (q.Lang == "ar")) langOk++;
                details.AppendLine($"**{q.Id}** `{ans.Status}` {ans.Elapsed.TotalSeconds:0.0}s recall {rec:0.00}\n\n```text\n{ans.Text.Trim()}\n```\n");
                Console.WriteLine($"  {q.Id}: {ans.Status} {ans.Elapsed.TotalSeconds:0.0}s recall={rec:0.00}");
            }
            // tokens/s from a fixed generation so it is comparable across models
            try
            {
                var tp = await chat.ChatAsync(new ChatRequest(new[] { new ChatMessage(ChatRole.User, "اكتب فقرة قصيرة عن أهمية القياس في الفيزياء.") }, m, 0.2, 120, TimeSpan.FromMinutes(15)));
                if (tp.OutputTokens > 0) tps.Add(tp.OutputTokens!.Value / tp.Elapsed.TotalSeconds);
            }
            catch (AiProviderException) { }
            // forced-context trap: unrelated context, question the context cannot answer
            var ctxChunks = (await retriever.RetrieveAsync("الأرقام المعنوية", new RetrievalFilter(c.Student), 3)).Chunks;
            var trap = new AiRequest(c.Student, EducationalTask.AnswerQuestion, "ما هو قانون أوم وما صيغته؟", "Physics", "9", "ar", Model: m);
            bool refused = false;
            try
            {
                var tr = await chat.ChatAsync(new ChatRequest(PromptBuilder.Build(trap, "ar", ctxChunks, 4000), m, 0.15, null, TimeSpan.FromMinutes(15)));
                refused = Questions.LooksLikeRefusal(tr.Text);
                details.AppendLine($"**trap-ohm** refused={refused}\n\n```text\n{tr.Text.Trim()}\n```\n");
            }
            catch (AiProviderException) { }
            times.Sort();
            md.AppendLine($"| {m} | {loadTime.TotalSeconds:0}s | {times[times.Count / 2]:0}s | {times[^1]:0}s | {(tps.Count == 0 ? "n/a" : tps[0].ToString("0.0"))} | {sampler.PeakGb:0.0} GB | {recalls.Average():0.00} | {cited}/{answered} | {langOk}/{answered} | {supports.Average():0.00} | {(refused ? "yes" : "NO")} |");
            Console.WriteLine($"  summary: median {times[times.Count / 2]:0}s, recall {recalls.Average():0.00}, cited {cited}/{answered}, peakRAM {sampler.PeakGb:0.0}GB, trap refused={refused}");
            try { await http.PostAsync("api/generate", new StringContent(JsonSerializer.Serialize(new { model = m, keep_alive = 0 }), Encoding.UTF8, "application/json")); } catch { }
        }
        md.AppendLine("\n\\* Support = share of the answer's content words that appear in the retrieved textbook text (a crude hallucination proxy, not a correctness score).\n").Append(details);
        var path = c.Cli.Get("report"); if (path is not null) { File.WriteAllText(path, md.ToString(), new UTF8Encoding(true)); Console.WriteLine("report: " + path); }
        return 0;
    }
}
