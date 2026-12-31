using System.Text.Json;
using Orbit.Ai.Contracts;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Lessons;
using Orbit.Ai.Rag;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// Right and wrong statements and questions of six subjects (tests/lesson-evaluation), run through ORBIT's fixed checks. No AI and no network: it shows
/// what ORBIT catches by itself, what it leaves to the AI review, and which right content it refuses.
///   LessonTemplateChecks.dll --subjects tests/lesson-evaluation
/// </summary>
internal static class SubjectEvaluation
{
    private enum Outcome
    {
        /// <summary>Accepted by every fixed check. A statement is still read by the AI review afterwards.</summary>
        Passed,
        /// <summary>Kept for the teacher, never verified.</summary>
        Review,
        /// <summary>Refused: corrected or left out.</summary>
        Refused
    }

    /// <summary>The part of the measurement that must never get worse. The rest is reported by <see cref="RunAsync"/>.</summary>
    public static async Task RunAsync(string folder, Action<bool, string> check)
    {
        foreach (var lesson in Directory.GetDirectories(folder).Order())
        {
            var (name, text) = (Path.GetFileName(lesson), File.ReadAllText(Path.Combine(lesson, "source.txt")));
            var language = JsonDocument.Parse(File.ReadAllText(Path.Combine(lesson, "lesson.json"))).RootElement.GetProperty("language").GetString()!;
            foreach (var line in File.ReadAllLines(Path.Combine(lesson, "statements.txt")).Where(x => x.Length > 0))
            {
                var (kind, rest) = (line[..line.IndexOf(' ')], line[(line.IndexOf(' ') + 1)..]);
                if (kind == "Q-") check(Question(rest, text).Item1 != Outcome.Passed, $"{name}: a wrong key is never confirmed: {rest}");
                if (kind == "Q+") check(Question(rest, text).Item1 != Outcome.Refused, $"{name}: a right key is confirmed or kept for the teacher: {rest}");
            }
            var right = File.ReadAllLines(Path.Combine(lesson, "statements.txt")).Where(x => x.StartsWith("+ ")).Select(x => x[2..]).ToList();
            var passed = 0;
            foreach (var x in right) if ((await StatementAsync(x, text, language)).Item1 == Outcome.Passed) passed++;
            check(passed >= 0.9 * right.Count, $"{name}: at least 90% of the right statements pass ({passed} of {right.Count})");
        }
    }

    public static async Task<int> RunAsync(string folder)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine($"{"",-22}{"right: passed/review/refused",-32}{"wrong: passed/review/refused",-32}{"key right: ok/review/refused",-32}key wrong: ok/review/refused");
        var details = new List<string>();
        var wrongKeys = 0;
        foreach (var lesson in Directory.GetDirectories(folder).Order())
        {
            var language = JsonDocument.Parse(File.ReadAllText(Path.Combine(lesson, "lesson.json"))).RootElement.GetProperty("language").GetString()!;
            var text = File.ReadAllText(Path.Combine(lesson, "source.txt"));
            var counts = new Dictionary<string, int[]> { ["+"] = new int[3], ["-"] = new int[3], ["Q+"] = new int[3], ["Q-"] = new int[3] };
            foreach (var line in File.ReadAllLines(Path.Combine(lesson, "statements.txt")).Where(x => x.Length > 0))
            {
                var (kind, rest) = (line[..line.IndexOf(' ')], line[(line.IndexOf(' ') + 1)..]);
                var (outcome, why) = kind[0] == 'Q' ? Question(rest, text) : await StatementAsync(rest, text, language);
                counts[kind][(int)outcome]++;
                if (kind == "Q-" && outcome == Outcome.Passed) wrongKeys++;
                if (kind.EndsWith('+') ? outcome != Outcome.Passed : outcome == Outcome.Passed) details.Add($"{Path.GetFileName(lesson)}  {kind}  {outcome}  {rest}   <- {why}");
            }
            Console.WriteLine($"{Path.GetFileName(lesson),-22}" + string.Concat(counts.Values.Select(x => $"{string.Join(" / ", x),-32}")));
        }
        Console.WriteLine();
        details.ForEach(Console.WriteLine);
        return wrongKeys == 0 ? 0 : 1;
    }

    /// <summary>
    /// The statements of recorded hosted lessons that passed every check, and which of them the fixed comparison doubts now: "--recorded tests/lesson-evaluation run1 run2".
    /// They were read by hand, so a doubt here is mostly one too many.
    /// </summary>
    public static int Recorded(string cases, string[] runs)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var (all, doubted) = (0, 0);
        foreach (var file in runs.SelectMany(x => Directory.GetFiles(x, "items.json", SearchOption.AllDirectories)))
        {
            var name = Path.GetFileName(Path.GetDirectoryName(file)!);
            var source = new RetrievedChunk(new Chunk { Id = "c", SourceId = "s", Text = File.ReadAllText(Path.Combine(cases, name, "source.txt")), PageStart = 1, PageEnd = 1, Version = 1 }, new KnowledgeSource { Id = "s", Language = "en" }, 1, 1, 0);
            foreach (var item in JsonDocument.Parse(File.ReadAllText(file)).RootElement.EnumerateArray().Where(x => x.GetProperty("Status").GetString() == "Verified" && x.GetProperty("Kind").GetString() is not "AssessmentItem"))
                foreach (var line in item.GetProperty("Text").GetString()!.Split('\n').Where(x => x.Contains("[S")))
                    foreach (var sentence in LessonClaimSupport.Sentences(System.Text.RegularExpressions.Regex.Replace(LessonClaimSupport.WithoutMarkers(line.TrimStart('-', ' ')), @"^\p{L}+\s?\d*\s*:\s*", "")))
                    {
                        all++;
                        if (EvidenceLocator.IsPrinted(sentence, 1, [source]) || Orbit.Ai.Validation.ChangedFact.Find(sentence, [source.Chunk.Text]) is not { } doubt) continue;
                        doubted++;
                        Console.WriteLine($"{name}: {sentence}   <- {doubt}");
                    }
        }
        Console.WriteLine($"{doubted} of {all} accepted statements are doubted");
        return 0;
    }

    private static async Task<(Outcome, string)> StatementAsync(string statement, string text, string language)
    {
        var source = new RetrievedChunk(new Chunk { Id = "c", SourceId = "s", Text = text, PageStart = 1, PageEnd = 1, Version = 1 }, new KnowledgeSource { Id = "s", Language = language }, 1, 1, 0);
        var verifier = new LessonVerifier(new SourceSupport(null, null) { WholeSentences = true }, (lines, _, _) => Task.FromResult<IReadOnlyList<string>?>(lines)) { Classroom = true };
        // One right line first: a lesson without any cited statement is refused as a whole.
        var line = $"Idea1: {statement} [S1]";
        var verdict = await verifier.VerifyAsync(line, "", [source], 1, default);
        var printed = EvidenceLocator.IsPrinted(statement, 1, [source]);
        if ((verdict.Refused.FirstOrDefault()?.Reason ?? LessonContentCheck.Problem(statement, [text])) is { } reason && !(printed && (reason.Contains("scientific statement") || reason.StartsWith("the cited source does not say this"))))
            return (Outcome.Refused, reason);
        if (printed) return (Outcome.Passed, "");
        if (verdict.Unproven.Count > 0) return (Outcome.Review, verdict.Unproven[0].Reason);
        return Orbit.Ai.Validation.ChangedFact.Find(statement, [text]) is { } swapped ? (Outcome.Review, swapped) : (Outcome.Passed, "");
    }

    private static (Outcome, string) Question(string line, string text)
    {
        var parts = line.Split('|', StringSplitOptions.TrimEntries);
        var options = parts[1].Length == 0 ? [] : parts[1].Split(" / ", StringSplitOptions.TrimEntries).ToList();
        var question = new LearningQuestion(1, options.Count > 0 ? "MC" : "SHORT", parts[0], options, options.Count > 0 ? (options.IndexOf(parts[2]) + 1).ToString() : parts[2], "", "");
        var judged = AnswerValidators.Check(question, [text], false);
        if (judged.Doubt is { } open) return (Outcome.Review, open);
        var verdict = judged.Result;
        if (verdict != NumericKeyResult.NotDecided) return (verdict == NumericKeyResult.Proven ? Outcome.Passed : Outcome.Refused, "calculated by ORBIT");
        var (result, _, doubt) = TeacherKeyCheck.Check(question, new AiAnswer(AnswerStatus.Grounded, parts[3], [new("S1", "book", "Book", 1, 1, 1, null, "", true) { Passage = text }], "en", null, TimeSpan.Zero, "", 1, []));
        return result == TeacherKeyCheck.Confirmed ? (Outcome.Passed, "confirmed") : doubt is not null ? (Outcome.Review, doubt) : (Outcome.Refused, result);
    }
}
