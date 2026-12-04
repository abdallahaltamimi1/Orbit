using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Retrieval;
using Orbit.Ai.Security;

namespace Orbit.Ai.Harness;

/// <summary>Scripted end-to-end demonstration. Every check is an assertion; the report records PASS/FAIL with evidence.</summary>
public static class Demo
{
    private sealed class Rep
    {
        public readonly StringBuilder Md = new(); public int Pass, Fail;
        public void H(string t) { Md.AppendLine().AppendLine("## " + t).AppendLine(); Console.WriteLine("\n== " + t); }
        public void Check(string name, bool ok, string evidence = "") { if (ok) Pass++; else Fail++; var line = $"- **{(ok ? "PASS" : "FAIL")}** {name}" + (evidence.Length > 0 ? $" — {evidence}" : ""); Md.AppendLine(line); Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (evidence.Length > 0 ? " — " + evidence : "")); }
        public void Answer(string label, EvalQuestion? q, AiAnswer a)
        {
            Md.AppendLine().AppendLine($"**{label}**" + (q is null ? "" : $" — _{q.Text}_")).AppendLine();
            Md.AppendLine($"`status={a.Status}` `lang={a.Language}` `model={a.Model}` `retrieval={a.RetrievalMode}` `coverage={a.TermCoverage:0.00}` `time={a.Elapsed.TotalSeconds:0.0}s`").AppendLine();
            Md.AppendLine("```text").AppendLine(a.Text.Trim()).AppendLine("```");
            foreach (var c in a.Citations) Md.AppendLine($"- [{c.Marker}] {c.SourceTitle} — v{c.Version}, p.{c.PageStart}{(c.PageEnd != c.PageStart ? "-" + c.PageEnd : "")}{(c.Cited ? "" : " (related, not cited by the model)")}");
            foreach (var w in a.Warnings) Md.AppendLine($"- ⚠ {w}");
            Commands.Print(a);
        }
    }

    public static async Task<int> Run(HarnessContext c)
    {
        var rep = new Rep();
        var rag = c.Get<RagService>(); var retriever = c.Get<HybridRetriever>(); var store = c.Get<IKnowledgeStore>();
        var chat = c.Get<IChatModelProvider>();
        var pdf = c.Cli.Get("pdf");
        rep.Md.AppendLine("# ORBIT AI Foundation — demonstration run").AppendLine().AppendLine($"Generated {DateTimeOffset.Now:yyyy-MM-dd HH:mm} on the local development machine. Store: `{Path.GetFileName(c.StorePath)}` (isolated SQLite, no ORBIT database touched).");

        // 1 ─ connectivity
        rep.H("1. Ollama connectivity");
        var health = await chat.CheckHealthAsync();
        rep.Check("Ollama reachable", health.Reachable, $"version {health.Version}, models: {string.Join(", ", health.Models)}");
        if (!health.Reachable) { Write(c, rep); return 2; }

        // 2 ─ ingestion
        rep.H("2. Document ingestion");
        var src = new KnowledgeSource { Id = "g9-physics-s1", Title = "فيزياء الصف التاسع - الفصل الأول (كتاب الطالب)", Subject = "Physics", GradeLevel = "9", Language = "ar", Publisher = "Jordan MoE / National Center for Curriculum Development", Scope = SourceScope.Curriculum, Authorization = AuthorizationStatus.Unverified, LicenseNote = "UNVERIFIED local pilot copy" };
        if (pdf is not null)
        {
            using var fs = File.OpenRead(pdf);
            var ing = await c.Get<IngestionService>().IngestAsync(c.Admin, src, fs, pdf);
            rep.Check("PDF ingested or already current", ing.ChunkCount > 100 || ing.Unchanged, $"version {ing.Version.Number}, pages {ing.Version.PageCount}, chunks {ing.ChunkCount}, embedded {ing.EmbeddedCount}, unchanged={ing.Unchanged}");
            foreach (var w in ing.Warnings) rep.Md.AppendLine($"  - note: {w}");
        }
        var readable = await store.GetReadableChunksAsync(new RetrievalFilter(c.Student, "Physics", "9"), false);
        rep.Check("Student can read the pilot textbook (permission-filtered view)", readable.Count > 100, $"{readable.Count} chunks, {readable.Select(r => r.Chunk.Version).Distinct().Count()} active version");
        var versions = await store.ListVersionsAsync(src.Id);
        rep.Check("Exactly one active version", versions.Count(v => v.IsActive) == 1, string.Join(", ", versions.Select(v => $"v{v.Number}{(v.IsActive ? "*" : "")} emb={v.EmbeddingModel ?? "none"}")));

        // 3 ─ semantic/lexical retrieval
        rep.H("3. Retrieval");
        foreach (var q in new[] { "الأرقام المعنوية في العدد 2.500", "القوة المحصلة والتسارع", "Newton second law force acceleration" })
        {
            var r = await retriever.RetrieveAsync(q, new RetrievalFilter(c.Student));
            rep.Md.AppendLine($"- `{q}` → mode **{r.Mode}**, sufficient={r.Sufficient}, top pages: {string.Join(", ", r.Chunks.Take(3).Select(h => $"p.{h.Chunk.PageStart}-{h.Chunk.PageEnd} ({h.Score:0.00})"))}");
            Console.WriteLine($"retrieve [{q}] mode={r.Mode} sufficient={r.Sufficient}");
        }
        var emb = (await store.GetReadableChunksAsync(new RetrievalFilter(c.Student), true)).Count(x => x.Chunk.Embedding is not null);
        rep.Check("Vector embeddings stored for semantic retrieval", emb > 0, emb > 0 ? $"{emb} chunks embedded" : "none — no embedding model configured for this run (lexical retrieval only)");

        // 4 ─ evaluation questions
        rep.H("4. Question answering (grounded, cited)");
        foreach (var q in Questions.All)
        {
            var a = await rag.AskAsync(new AiRequest(c.Student, q.Task, q.Text, "Physics", "9", q.Lang));
            rep.Answer(q.Id, q, a);
            if (q.InKnowledgeBase)
            {
                var recall = Questions.KeywordRecall(q, a.Text);
                var pageOk = q.SourcePage is null || a.Citations.Any(ci => q.SourcePage >= ci.PageStart - 1 && q.SourcePage <= ci.PageEnd + 1);
                rep.Check($"{q.Id}: grounded, cited, expected content present", a.Status == AnswerStatus.Grounded && a.Citations.Count > 0 && recall >= 0.5 && a.Language == q.Lang,
                    $"recall {recall:0.00}, citations {string.Join(",", a.Citations.Select(ci => $"p.{ci.PageStart}-{ci.PageEnd}"))}, expected near p.{q.SourcePage}, page match={pageOk}");
            }
            else if (q.Id == "ar-partial")
            {
                var chunks = (await retriever.RetrieveAsync(q.Text, new RetrievalFilter(c.Student), 5)).Chunks;
                var support = Questions.Support(a.Text, chunks.Select(x => x.Chunk.Text), q.Text);
                rep.Check($"{q.Id}: declined, or stayed within the cited text", a.Status == AnswerStatus.NoRelevantSources || (a.Status == AnswerStatus.Grounded && a.Citations.Any(ci => ci.Cited) && support >= 0.6), $"status {a.Status}, support {support:0.00} (manual review recommended: partial coverage)");
            }
            else rep.Check($"{q.Id}: declined without inventing an answer", a.Status == AnswerStatus.NoRelevantSources && a.Citations.Count == 0, $"status {a.Status} in {a.Elapsed.TotalSeconds:0.0}s ({(a.Elapsed < TimeSpan.FromSeconds(3) ? "retrieval gate, no model call" : "model declined via sentinel")})");
        }

        // 5 ─ learning tasks
        rep.H("5. Educational tasks (Grade 9 Physics pilot)");
        var tasks = new (string Label, AiPrincipal Who, EducationalTask T, string Input, string Lang)[]
        {
            ("Lesson explanation (student)", c.Student, EducationalTask.Explain, "الأرقام المعنوية", "ar"),
            ("Practice questions (student)", c.Student, EducationalTask.PracticeQuestions, "الأرقام المعنوية", "ar"),
            ("Hint (student)", c.Student, EducationalTask.Hint, "كيف أحسب تسارع جسم كتلته 2 kg تؤثر فيه قوة محصلة مقدارها 10 N؟", "ar"),
            ("Lesson summary (student)", c.Student, EducationalTask.Summarize, "أخطاء القياس", "ar"),
            ("Lesson preparation (teacher)", c.Teacher, EducationalTask.TeacherLessonPlan, "القانون الثاني لنيوتن", "ar"),
        };
        foreach (var t in tasks)
        {
            var a = await rag.AskAsync(new AiRequest(t.Who, t.T, t.Input, "Physics", "9", t.Lang, Count: 3));
            rep.Answer(t.Label, null, a);
            rep.Check($"{t.Label} produced a grounded answer with sources", a.Status == AnswerStatus.Grounded && a.Citations.Count > 0, $"{a.Elapsed.TotalSeconds:0}s, {a.Citations.Count} source(s)");
        }
        var denied = await rag.AskAsync(new AiRequest(c.Student, EducationalTask.TeacherLessonPlan, "القانون الثاني لنيوتن", "Physics", "9"));
        rep.Check("Student is refused the teacher lesson-plan feature", denied.Status == AnswerStatus.Rejected, denied.Text);

        // 6 ─ permission boundary on private school material
        rep.H("6. Permission boundary");
        var note = new KnowledgeSource { Id = "schoolA-private-note", Title = "School A internal note", Subject = "Physics", GradeLevel = "9", Language = "ar", Scope = SourceScope.School, OwnerSchoolId = "harness-school", Authorization = AuthorizationStatus.Authorized };
        var noteText = "مذكرة داخلية لمدرسة أ: موعد مختبر الفيزياء يوم الثلاثاء الساعة العاشرة صباحا في المبنى الشرقي ويحضر الطلبة معاطف المختبر.";
        await c.Get<IngestionService>().IngestAsync(c.Admin, note, new MemoryStream(Encoding.UTF8.GetBytes(noteText)), "note.txt");
        var other = new AiPrincipal("other-student", AiRole.Student, "other-school");
        var own = await retriever.RetrieveAsync("موعد مختبر الفيزياء", new RetrievalFilter(c.Student));
        var foreign = await retriever.RetrieveAsync("موعد مختبر الفيزياء", new RetrievalFilter(other));
        rep.Check("Same-school student can retrieve the school's private note", own.Chunks.Any(h => h.Source.Id == note.Id));
        rep.Check("Other school's student cannot retrieve it (filtered before ranking)", foreign.Chunks.All(h => h.Source.Id != note.Id));
        await store.RetireSourceAsync(note.Id);

        // 7 ─ failure handling
        rep.H("7. Failure handling");
        var good = new AiRequest(c.Student, EducationalTask.AnswerQuestion, "ما هي الأرقام المعنوية؟", "Physics", "9");
        using (var sp = Services.Build(c.StorePath, o => { o.Ollama.BaseUrl = "http://127.0.0.1:9"; o.Ollama.MaxRetries = 1; }))
        {
            var a = await sp.GetRequiredService<RagService>().AskAsync(good); rep.Answer("Ollama not running (wrong port)", null, a);
            rep.Check("Ollama unavailable → friendly Arabic message, no exception", a.Status == AnswerStatus.ProviderUnavailable && a.Text.Contains("غير متاحة"), $"{a.Elapsed.TotalSeconds:0.0}s");
        }
        using (var sp = Services.Build(c.StorePath, o => { o.Ollama.ChatModel = "no-such-model:1b"; }))
        {
            var a = await sp.GetRequiredService<RagService>().AskAsync(good); rep.Answer("Configured model not installed", null, a);
            rep.Check("Missing model reported as ModelMissing", a.Status == AnswerStatus.ModelMissing, string.Join("; ", a.Warnings));
        }
        using (var sp = Services.Build(c.StorePath, o => { o.Ollama.ChatModel = chat is null ? o.Ollama.ChatModel : c.Cli.Get("model") ?? "gemma3:4b"; o.Ollama.NumGpu = c.Cli.Has("cpu") ? 0 : null; o.Ollama.ChatTimeout = TimeSpan.FromMilliseconds(700); o.Ollama.MaxRetries = 0; }))
        {
            var a = await sp.GetRequiredService<RagService>().AskAsync(good); rep.Answer("Model slower than the timeout", null, a);
            rep.Check("Timeout → Timeout status and retry message", a.Status == AnswerStatus.Timeout, $"{a.Elapsed.TotalSeconds:0.0}s");
        }
        using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(900)))
        {
            var a = await rag.AskAsync(good, cts.Token); rep.Answer("User cancels the request", null, a);
            rep.Check("Cancellation → Cancelled status", a.Status == AnswerStatus.Cancelled, $"{a.Elapsed.TotalSeconds:0.0}s");
        }

        rep.Md.AppendLine().AppendLine($"## Summary").AppendLine().AppendLine($"**{rep.Pass} passed, {rep.Fail} failed.**");
        Console.WriteLine($"\n{rep.Pass} passed, {rep.Fail} failed");
        Write(c, rep);
        return rep.Fail == 0 ? 0 : 1;
    }

    private static void Write(HarnessContext c, Rep rep)
    {
        var path = c.Cli.Get("report"); if (path is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, rep.Md.ToString(), new UTF8Encoding(true)); Console.WriteLine("report: " + path);
    }
}
