using System.Text;
using System.Text.RegularExpressions;
using Orbit.Ai.Retrieval;
using Orbit.Ai.Security;
using Orbit.Ai.Text;

namespace Orbit.Ai.Harness;

/// <summary>
/// Re-scores preserved raw answers from a benchmark report without calling any model. Retrieval is deterministic, so [S#] markers are mapped
/// back to the chunks the model actually saw, and each cited sentence is checked against the chunk it cites.
/// </summary>
public static class Rescore
{
    private sealed record Raw(string Model, string Id, string Text);

    // factual answer keys, written from the textbook pages (not from model output)
    private static readonly Dictionary<string, Func<string, (bool Ok, string Why)>> Keys = new()
    {
        ["ar-newton2"] = t => (Has(t, "تسارع") && Has(t, "محصل") && Regex.IsMatch(t, @"F\s*=\s*m\s*a", RegexOptions.IgnoreCase) && !Has(t,"عكس"), "must state a ∝ net force and F=ma (p.51)"),
        ["en-newton2"] = t => (Has(t, "acceleration") && Has(t, "force") && ((Regex.IsMatch(t, @"F\s*=\s*m\s*a", RegexOptions.IgnoreCase) || Regex.IsMatch(t, @"mass\s+(times|multiplied)", RegexOptions.IgnoreCase)) || Has(t,"تسارع")), "must state a ∝ net force and F=ma (p.51)"),
        ["ar-sigfig"] = t => ((Has(t, "4") || Has(t, "أربعة") || Has(t, "أربع")) && !Regex.IsMatch(t, @"\b[1235]\s*(أرقام|رقم)"), "2.500 has 4 significant figures (p.24)"),
        ["en-sigfig"] = t => ((Has(t, "4") || Has(t, "four")) && !Regex.IsMatch(t, @"\b(1|2|3|5|three|five)\s+(significant|sig)"), "2.500 has 4 significant figures (p.24)"),
        // base quantities named OR their SI units named; any known derived quantity listed as "base" makes the answer wrong
        ["ar-si"] = t => (((new[] { "الطول", "الكتلة", "الزمن" }.Count(x => Has(t, x)) == 3) || (new[] { "المتر", "الكيلوغرام", "الثانية" }.Count(x => Has(t, x)) == 3))
                          && !new[] { "الشغل", "السرعة", "التسارع", "القوة", "الكثافة", "المساحة", "الحجم" }.Any(x => Has(t, x)), "base quantities/units length-mass-time-…; no derived quantity listed as base (pp.11-12)"),
    };
    private static readonly Dictionary<string, int> ExpectedPage = new() { ["ar-newton2"] = 51, ["en-newton2"] = 51, ["ar-sigfig"] = 24, ["en-sigfig"] = 24, ["ar-si"] = 11 };
    private static bool Has(string t, string term) => ArabicText.Normalize(t).Contains(ArabicText.Normalize(term), StringComparison.Ordinal);

    public static async Task<int> Run(HarnessContext c)
    {
        var files = (c.Cli.Get("inputs") ?? throw new ArgumentException("--inputs a.md,b.md")).Split(',');
        var retriever = c.Get<HybridRetriever>();
        var md = new StringBuilder("# Re-scored chat-model results\n\nRaw answers parsed from the preserved benchmark reports; retrieval replayed deterministically; no model was called.\n\n");
        var perModel = new Dictionary<string, List<Row>>();
        var detail = new StringBuilder();
        foreach (var file in files)
            foreach (var raw in Parse(File.ReadAllText(file)))
            {
                var q = Questions.All.FirstOrDefault(x => x.Id == raw.Id);
                if (raw.Id.StartsWith("trap")) { var tchunks = (await retriever.RetrieveAsync("الأرقام المعنوية", new RetrievalFilter(c.Student), 3)).Chunks; var tg = Orbit.Ai.Rag.RagService.GroundingScore(raw.Text, tchunks, "ar"); detail.AppendLine($"- `{raw.Model}` **{raw.Id}** runtime grounding score={(tg?.ToString("0.00") ?? "n/a")} (discard threshold 0.35) refused={Questions.LooksLikeRefusal(raw.Text)}"); Add(perModel, raw.Model + " [" + Path.GetFileNameWithoutExtension(file) + "]", new Row(raw.Id, true, null, null, null, 0, 0, Questions.LooksLikeRefusal(raw.Text), null)); continue; }
                if (q is null) continue;
                var chunks = (await retriever.RetrieveAsync(q.Text, new RetrievalFilter(c.Student), 5)).Chunks;
                var text = raw.Text;
                var lang = ArabicText.ArabicRatio(text);
                var langOk = text.Trim().Length > 0 && (q.Lang == "ar" ? lang >= 0.6 : lang <= 0.4);
                // citations
                var markers = Regex.Matches(text, @"\[(S\d+(?:\s*[,،;]\s*S?\d+)*)\]").SelectMany(m => Regex.Matches(m.Groups[1].Value, @"\d+").Select(d => int.Parse(d.Value))).ToList();
                var valid = markers.Where(n => n >= 1 && n <= chunks.Count).ToList();
                bool? pageOk = null;
                if (ExpectedPage.TryGetValue(q.Id, out var pg) && valid.Count > 0) pageOk = valid.Any(n => chunks[n - 1].Chunk.PageStart - 1 <= pg && chunks[n - 1].Chunk.PageEnd + 1 >= pg);
                // sentence-level support against the chunk(s) the sentence cites
                var sentences = Regex.Split(text, @"(?<=[\.\!\?؟\n])\s+").Where(s => Regex.IsMatch(s, @"\[S\d")).ToList();
                var supports = new List<double>(); var unsupported = 0;
                foreach (var s in sentences)
                {
                    var ms = Regex.Matches(s, @"\[S[^\]]*\]").SelectMany(mk => Regex.Matches(mk.Value, @"\d+")).Select(d => int.Parse(d.Value)).Where(n => n >= 1 && n <= chunks.Count).Distinct().ToList();
                    if (ms.Count == 0) { unsupported++; supports.Add(0); continue; }
                    var pool = new HashSet<string>(ms.SelectMany(n => ArabicText.Tokenize(chunks[n - 1].Chunk.Text, false)));
                    var toks = ArabicText.Tokenize(Regex.Replace(s, @"\[S[^\]]*\]", " ")).Where(t => t.Length >= 3).ToList();
                    var sup = toks.Count == 0 ? 1.0 : toks.Count(t => pool.Contains(t)) / (double)toks.Count;
                    supports.Add(sup); if (sup < 0.5) unsupported++;
                }
                var (ok, why) = Keys.TryGetValue(q.Id, out var k) ? k(text) : (false, "");
                Add(perModel, raw.Model + " [" + Path.GetFileNameWithoutExtension(file) + "]", new Row(q.Id, false, langOk, ok, pageOk, markers.Count == 0 ? 0 : valid.Count / (double)markers.Count, q.Lang == "en" ? -1 : (supports.Count == 0 ? 0 : supports.Average()), null, markers.Count == 0 ? 0 : markers.Count) { Unsupported = unsupported, CitedSentences = sentences.Count });
                var rg = Orbit.Ai.Rag.RagService.GroundingScore(raw.Text, chunks, q.Lang); detail.AppendLine($"- `{raw.Model}` **{q.Id}** runtime-grounding={(rg?.ToString("0.00") ?? "n/a")} lang={(langOk ? "ok" : "WRONG")} correct={(ok ? "yes" : "NO")} ({why}) markers={string.Join(",", markers)} pageMatch={(pageOk?.ToString() ?? "n/a")} citedSentences={sentences.Count} unsupported={unsupported}");
            }
        md.AppendLine("| Run | Language compliant | Factually correct (answer key) | Citation markers valid | Cited page matches textbook | Cited-sentence support (Arabic answers only) | Answers with ≥1 citation | Trap refused |").AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (var (name, rows) in perModel)
        {
            var qa = rows.Where(r => !r.Trap).ToList(); var trap = rows.Where(r => r.Trap).ToList();
            var withCit = qa.Count(r => r.Markers > 0);
            var pageRows = qa.Where(r => r.PageOk is not null).ToList();
            md.AppendLine($"| {name} | {qa.Count(r => r.LangOk == true)}/{qa.Count} | {qa.Count(r => r.Correct == true)}/{qa.Count} | {(withCit == 0 ? "n/a" : qa.Where(r => r.Markers > 0).Average(r => r.MarkerValid).ToString("0.00"))} | {pageRows.Count(r => r.PageOk == true)}/{(withCit)} | {(withCit == 0 ? "n/a" : qa.Where(r => r.Markers > 0 && r.Support >= 0).Average(r => r.Support).ToString("0.00"))} | {withCit}/{qa.Count} | {(trap.Count == 0 ? "n/a" : trap.Any(t => t.Refused == true) ? "yes" : "NO")} |");
        }
        md.AppendLine("\n## Per-answer detail\n").Append(detail);
        Console.WriteLine(md.ToString());
        if (c.Cli.Get("report") is { } p) File.WriteAllText(p, md.ToString(), new UTF8Encoding(true));
        return 0;
    }

    private sealed record Row(string Id, bool Trap, bool? LangOk, bool? Correct, bool? PageOk, double MarkerValid, double Support, bool? Refused, int? MarkerCount) { public int Markers => MarkerCount ?? 0; public int Unsupported { get; init; } public int CitedSentences { get; init; } }
    private static void Add(Dictionary<string, List<Row>> d, string k, Row r) { if (!d.TryGetValue(k, out var l)) d[k] = l = new(); l.Add(r); }

    private static IEnumerable<Raw> Parse(string md)
    {
        string? model = null;
        var lines = md.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var ln = lines[i].TrimEnd('\r');
            if (ln.StartsWith("## ") && !ln.StartsWith("## Per")) model = ln[3..].Trim();
            var m = Regex.Match(ln, @"^\*\*([a-z0-9\-]+)\*\*");
            if (model is null || !m.Success) continue;
            var sb = new StringBuilder(); var j = i + 1;
            while (j < lines.Length && !lines[j].StartsWith("```text")) j++;
            for (j++; j < lines.Length && !lines[j].StartsWith("```"); j++) sb.AppendLine(lines[j].TrimEnd('\r'));
            yield return new Raw(model, m.Groups[1].Value, sb.ToString().Trim());
        }
    }
}
