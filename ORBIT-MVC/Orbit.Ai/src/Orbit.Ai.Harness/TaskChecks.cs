using System.Text;
using System.Text.RegularExpressions;
using Orbit.Ai.Rag;
using Orbit.Ai.Text;
using Orbit.Ai.Security;

namespace Orbit.Ai.Harness;

/// <summary>
/// Task-format checks for the educational features. The first demo only asserted "grounded + cited", which let a hint reveal its answer
/// and a lesson plan come back as one paragraph; these checks assert the behaviour each task promises.
/// </summary>
public static class TaskChecks
{
    private sealed record Case(string Label, bool Teacher, EducationalTask Task, string Input, Func<string, (bool Ok, string Why)> Check);

    private static int Lines(string t, string pattern) => Regex.Matches(t, pattern, RegexOptions.Multiline).Count;
    private static bool Any(string t, params string[] terms) => terms.Any(x => ArabicText.Normalize(t).Contains(ArabicText.Normalize(x)));

    private static readonly Case[] Cases =
    {
        new("explain", false, EducationalTask.Explain, "الأرقام المعنوية", t => (t.Length > 250, $"{t.Length} chars")),
        new("practice", false, EducationalTask.PracticeQuestions, "الأرقام المعنوية",
            t => { var n = Lines(t, @"^\s*(\*\*)?(السؤال|Question|\d+[\.\)])"); return (n >= 3, $"{n} numbered question(s) (3 requested)"); }),
        new("hint", false, EducationalTask.Hint, "كيف أحسب تسارع جسم كتلته 2 kg تؤثر فيه قوة محصلة مقدارها 10 N؟",
            t => { var leaks = Regex.IsMatch(t, @"(=|يساوي|هو)\s*5(\.0)?\s*(m/s|متر)"); return (!leaks, leaks ? "the final answer (5 m/s²) is stated" : "final answer not stated"); }),
        new("summary", false, EducationalTask.Summarize, "أخطاء القياس",
            t => { var n = Lines(t, @"^\s*[\*\-•]\s+"); return (n >= 3, $"{n} bullet(s) (4-7 requested)"); }),
        new("lesson-plan", true, EducationalTask.TeacherLessonPlan, "القانون الثاني لنيوتن",
            t => { var parts = new[] { Any(t, "أهداف", "objectives", "نواتج", "Learning objectives"), Any(t, "نشاط", "activity"), Any(t, "أسئلة", "تقويم", "questions", "check") }.Count(x => x); return (parts >= 3, $"{parts}/3 plan parts (objectives, activity, check questions)"); }),
    };

    public static async Task<int> Run(HarnessContext c)
    {
        var rag = c.Get<RagService>(); int pass = 0, fail = 0;
        var md = new StringBuilder("# Task-format checks\n\n");
        md.AppendLine($"Model `{c.Cli.Get("model") ?? "default"}`, embeddings `{c.Cli.Get("embed-model") ?? "none"}`. A task passes only if it is grounded, cited, **and** has the shape the task promises.\n");
        var only = c.Cli.Get("only")?.Split(',');
        foreach (var k in Cases.Where(k => only is null || only.Contains(k.Label)))
        {
            var a = await rag.AskAsync(new AiRequest(k.Teacher ? c.Teacher : c.Student, k.Task, k.Input, "Physics", "9", "ar", Count: 3));
            var (ok, why) = a.Status == AnswerStatus.Grounded ? k.Check(a.Text) : (false, "status " + a.Status);
            var cited = a.Citations.Any(x => x.Cited);
            var good = ok && cited; if (good) pass++; else fail++;
            var line = $"{(good ? "PASS" : "FAIL")} {k.Label}: {why}; cited={cited}; grounding={(a.GroundingScore?.ToString("0.00") ?? "n/a")}; {a.Elapsed.TotalSeconds:0}s";
            Console.WriteLine(line); md.AppendLine("- " + line).AppendLine().AppendLine("```text").AppendLine(a.Text.Trim()).AppendLine("```");
        }
        md.AppendLine($"\n**{pass} passed, {fail} failed.**"); Console.WriteLine($"{pass} passed, {fail} failed");
        if (c.Cli.Get("report") is { } p) File.WriteAllText(p, md.ToString(), new UTF8Encoding(true));
        return fail == 0 ? 0 : 1;
    }
}
