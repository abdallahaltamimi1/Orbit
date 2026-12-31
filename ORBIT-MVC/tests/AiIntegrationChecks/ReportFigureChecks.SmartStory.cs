using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis;
using Orbit.Web.Reports.Analysis.Smart;

/// <summary>The text ORBIT writes itself when no model may write: sentences, named periods, percentages worked out by hand, missing data and zeros. Both languages, all three roles.</summary>
internal static partial class ReportFigureChecks
{
    private static readonly Type Story = typeof(SmartReports).Assembly.GetType("Orbit.Web.Reports.Analysis.Smart.SmartStory")!;
    private static readonly Type Periods = Story.Assembly.GetType("Orbit.Web.Reports.Analysis.Smart.SmartPeriods")!, Part = Story.Assembly.GetType("Orbit.Web.Reports.Analysis.Smart.SmartPart")!;

    /// <summary>A text about figures given here, so that every percentage can be checked by hand.</summary>
    private static SmartNarrative Told(bool arabic, bool platform, string part, bool compared, params ReportFact[] facts)
    {
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var context = new ReportContext(Guid.Empty, "", [], null, new ReportQuery(), DateTime.UtcNow, arabic, Platform: platform);
        (DateOnly, DateOnly)? before = compared ? (new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 28)) : null;
        var periods = Periods.GetConstructors(any).First(x => x.GetParameters().Length == 4).Invoke([new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 28), before, false]);
        var parts = Array.CreateInstance(Part, 1);
        parts.SetValue(Part.GetConstructors(any).First(x => x.GetParameters().Length == 4).Invoke([part, part, facts, 3]), 0);
        var shares = new Dictionary<string, (int, int)> { ["rate"] = (4, 13) };
        var story = Story.GetConstructors(any).Single().Invoke([context, periods, parts, Array.Empty<SmartCalculated>(), shares, new FollowUpOptions()]);
        return (SmartNarrative)Story.GetMethod("Write")!.Invoke(story, [SmartWriting.Off, ""])!;
    }
    private static string All(SmartNarrative n) => string.Join("\n", new[] { n.Summary }.Concat(new[] { n.Findings, n.Attention, n.Recommendations }.SelectMany(x => x).Select(x => x.Text)));

    public static async Task SmartStoryAsync()
    {
        Verify.Section("AI Reports: the automatic text, with changes worked out by hand");
        ReportFact New(object? now, object? before) => new("accounts", "New accounts", now, Previous: before);
        string Growth(object? now, object? before, bool arabic = false) => All(Told(arabic, true, "platform-growth", true, New(now, before)));
        void Says(string name, string text, params string[] wanted) => Verify.That(wanted.All(text.Contains), $"{name}: {text.Replace('\n', ' ')}");

        Says("both periods are named", Growth(30, 24), "1 to 28 December 2026", "1 to 28 November 2026");
        Says("(30-24)/24 = 25%", Growth(30, 24), "rose from 24 to 30, an increase of 25%");
        Says("(16-24)/24 = 33.3% down", Growth(16, 24), "fell from 24 to 16, a decrease of 33.3%");
        Says("بالعربية", Growth(16, 24, true), "1 إلى 28 تشرين الثاني 2026", "من 24 إلى 16", "33.3%", "انخفض");
        Says("from zero there is no percentage", Growth(7, 0), "from zero to 7", "cannot be calculated");
        Says("to zero", Growth(0, 8), "from 8 to 0, a decrease of 100%");
        Says("the same", Growth(8, 8), "did not change");
        Says("few before", Growth(4, 2), "an increase of 100%", "says little");
        Verify.That(!Growth(8, null).Contains("compared with the previous", StringComparison.OrdinalIgnoreCase), "without an earlier value no change is claimed");

        var school = Told(false, false, "", true, new ReportFact("rate", "Submission rate", 30.8m, ReportValueKind.Percent, "4 of 13", 41.3m), new ReportFact("completion", "Completion", null, ReportValueKind.Percent), new ReportFact("content", "Content", 5));
        Says("a rate changes by points and not by percent", All(school), "4 of the 13 submissions", "fell from 41.3% to 30.8%, a difference of 10.5 percentage points");
        Says("missing data is no zero, and a missing earlier value is said", All(school), "no data to calculate the share of recorded assessment results", "No comparison is available for the number of published learning items");
        Says("nothing at all", All(Told(false, false, "", false, new ReportFact("rate", "Submission rate", null, ReportValueKind.Percent))), "missing data, not zero", "Choose a longer period");

        Verify.Section("AI Reports: the automatic text of each role");
        var written = new StringBuilder();
        foreach (var (who, audience, texts) in new[]
                 {
                     (Manager, ReportAudience.School, new[] { "Submission rate this month compared to last month by section", "Prepare a comprehensive performance report", "Compare submissions by section from 2026-10-01 to 2026-10-31 with the previous period", "Identify students with repeated missing assignments", "أعد تقريرًا شاملًا عن أداء المدرسة هذا الشهر مقارنة بالشهر السابق", "نسبة التسليم حسب الشعبة" }),
                     (TeacherOf("T1"), ReportAudience.Teacher, new[] { "Submission rate by section", "Submission rate this month compared to last month by section", "نسبة التسليم حسب الشعبة", "قارن نسبة التسليم هذا الشهر بالشهر السابق" }),
                     (PlatformAdmin, ReportAudience.Admin, new[] { "Prepare a comprehensive platform report", "Compare the platform growth of this month with last month", "إعداد تقرير شامل عن المنصة", "قارن نمو المنصة هذا الشهر بالشهر السابق" })
                 })
            foreach (var text in texts)
            {
                var answer = await RoleAsync(smart!, who, audience, text);
                if (answer.Report is not { } report) { Verify.That(false, $"{audience}: {text}: {answer.Kind} {answer.Message} {answer.Clarification?.Question}"); continue; }
                var n = report.Narrative;
                written.AppendLine($"=== {audience}: {text} [{report.Period}] {string.Join(" | ", report.Filters.Select(f => f.Label + " " + f.Value))}").AppendLine("S " + n.Summary);
                foreach (var (mark, items) in new[] { ("F", n.Findings), ("A", n.Attention), ("R", n.Recommendations) }) foreach (var item in items) written.AppendLine($"{mark} {item.Text}");
                Verify.That(n.Summary.Length is > 40 and < 900 && n.Findings.Count > 0 && n.Recommendations.Count > 0 && !Regex.IsMatch(All(n), @"[^\d\s:]+: ?-?\d+(\.\d+)?%?[,؛;،.]") && !All(n).Contains("before:") && !All(n).Contains("  "), $"{audience}: sentences in three parts, and no list of names and values: {text}");
                var compares = report.Filters.Any(f => f.Label is "Compared with" or "مقارنة مع");
                Verify.That(compares == (n.Summary.Contains("compares it with") || n.Summary.Contains("ويقارنها")), $"{audience}: the text and the head of the report agree about the comparison: {text}");
            }
        CultureInfo.CurrentUICulture = new("en");
        if (Environment.GetEnvironmentVariable("ORBIT_SMART_FILES") is { } folder) await File.WriteAllTextAsync(Path.Combine(folder, "story.txt"), written.ToString());
    }
}
