using Orbit.Web.Reports.Analysis;
using Orbit.Web.Reports.Analysis.Smart;

/// <summary>AI Reports: the sentences the real hosted model wrote on 2026-12-28, and the ones that may never be shown.</summary>
internal static partial class ReportFigureChecks
{
    private static void SmartSentenceChecks()
    {
        EvidenceItem Item(string id, string label, string value, decimal number, string series, string? name = null, EvidenceRank rank = EvidenceRank.None, int? time = null) => new(id, label, label, value) { Number = number, Series = series, Name = name, Rank = rank, Time = time };
        var known = new[]
        {
            Item("E1", "All students in the scope", "16", 16, "students"), Item("E2", "Students to follow up", "5", 5, "listed"), Item("E3", "Submission rate", "30%", 30, "rate"),
            Item("E4", "Late submission rate · Section 1", "20%", 20, "late", "Grade 9 A", EvidenceRank.Highest), Item("E5", "Late submission rate · Section 2", "0%", 0, "late", "Grade 9 B", EvidenceRank.Lowest),
            Item("E6", "نسبة التسليم · الشعبة 1", "100%", 100, "rate", "Grade 10 A", EvidenceRank.Highest), Item("E7", "نسبة التسليم · الشعبة 12", "26%", 26, "rate", "Grade 9 A", EvidenceRank.Lowest),
            Item("E8", "Missing", "18", 18, "missing", time: 1), Item("E9", "Missing · period before", "12", 12, "missing", time: 0),
            Item("E10", "Missing · Section 2", "9", 9, "missing", "Grade 10 A")
        }.ToDictionary(e => e.Id);
        // The check is internal to ORBIT.Web, so it is called by its name.
        var check = typeof(SmartReportWriter).GetMethod("Check", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        (SmartNarrative? Text, string Problem) Checked(string reply, IReadOnlyDictionary<string, EvidenceItem> figures, bool last) => ((SmartNarrative?, string))check.Invoke(null, [reply, figures, last])!;
        // One finding in a reply that is otherwise right. Null: refused.
        string Shown(string text, params string[] evidence)
        {
            var finding = System.Text.Json.JsonSerializer.Serialize(new { text, evidence });
            return Checked($$$"""{"summary":{"text":"The rate is {{E3}}.","evidence":["E3"]},"findings":[{{{finding}}}],"patterns":[],"attention":[],"recommendations":[]}""", known, true).Text?.Findings[0].Text ?? "refused";
        }
        Same("a numbered row becomes its name, in any wording", string.Join(" | ", Shown("The late submission rate for Section 1 was {{E4}}.", "E4"), Shown("نسبة التسليم في الشعبة 12 هي {{E7}}.", "E7"), Shown("النسبة للشعبة 1 هي {{E6}}.", "E6")),
            "The late submission rate for Grade 9 A was 20%. | نسبة التسليم في Grade 9 A هي 26%. | النسبة لGrade 10 A هي 100%.");
        Same("a comparison the model did not list is calculated by the server", Shown("Section 1 had a higher late submission rate than Section 2.", "E4", "E5"), "Grade 9 A had a higher late submission rate than Grade 9 B.");
        Same("the same in Arabic, with the figures", Shown("نسبة التسليم في الشعبة 1 {{E6}} أعلى من نسبة التسليم في الشعبة 12 {{E7}}.", "E6", "E7"), "نسبة التسليم في Grade 10 A 100% أعلى من نسبة التسليم في Grade 9 A 26%.");
        Same("a change over time", Shown("Missing submissions rose from {{E9}} to {{E8}}.", "E8", "E9"), "Missing submissions rose from 12 to 18.");
        Same("names and figures in the same order", Shown("Section 1 and Section 2 had {{E4}} and {{E5}}.", "E4", "E5"), "Grade 9 A and Grade 9 B had 20% and 0%.");
        Same("the number of a list with the number in scope", Shown("Of {{E1}} students, {{E2}} need follow-up.", "E1", "E2"), "Of 16 students, 5 need follow-up.");
        Same("the number in scope beside another figure", Shown("There are {{E1}} students and the late submission rate is {{E4}}.", "E1", "E4"), "There are 16 students and the late submission rate is 20%.");
        // Both were written by the live model on 2026-12-28.
        Same("two moments of one measure side by side", Shown("There were {{E8}} missing submissions, compared with {{E9}} before.", "E8", "E9"), "There were 18 missing submissions, compared with 12 before.");
        Same("never shown: two different measures side by side", Shown("The late submission rate was {{E4}}, compared with {{E8}} missing submissions.", "E4", "E8"), "refused");
        Same("never shown: the sign of a hidden word", Shown("The rate of the ninth X is {{E3}}.", "E3"), "refused");
        Same("never shown: the list of evidence inside the text", Shown("The rate is {{E3}}. Evidence: {{E3}}.", "E3"), "refused");
        foreach (var (what, text, evidence) in new[]
                 {
                     ("a comparison in the wrong direction", "Section 1 had a lower late submission rate than Section 2.", "E4,E5"), ("a change in the wrong direction", "Missing submissions fell from {{E9}} to {{E8}}.", "E8,E9"),
                     ("the figure of another row", "The late submission rate of Section 1 was {{E5}}.", "E4,E5"), ("the figure of the whole school for one class", "Section 1 had a rate of {{E3}}.", "E4,E3"),
                     ("two figures in the wrong order", "Section 1 and Section 2 had {{E5}} and {{E4}}.", "E4,E5"), ("everyone in scope as the students who need follow-up", "{{E1}} students need follow-up.", "E1"),
                     ("the same in Arabic", "يحتاج {{E1}} طالبًا إلى متابعة أكاديمية.", "E1"), ("everyone in scope as the students with missing work", "{{E1}} students have missing submissions.", "E1"),
                     ("a row number that fits two rows", "Section 2 needs a look.", "E3"), ("another measure than the figure's", "نسبة التسجيل الإجمالية هي {{E3}}.", "E3"), ("a row that does not exist", "Section 7 had {{E4}}.", "E4"), ("a number of its own", "Section 1 had 95.", "E4")
                 })
            Same($"never shown: {what}", Shown(text, evidence.Split(',')), "refused");
        const string Mixed = """{"summary":{"text":"The rate is {{E3}}.","evidence":["E3"]},"findings":[{"text":"The rate is {{E3}}.","evidence":["E3"]},{"text":"The rate is 95.","evidence":["E3"]}],"patterns":[],"attention":[],"recommendations":[]}""";
        Verify.That(Checked(Mixed, known, false) is { Text: null, Problem: var why } && why.Contains("finding 2"), "a first reply with one wrong sentence goes back with the reason");
        var nine = string.Join(",", Enumerable.Repeat("""{"text":"The rate is {{E3}}.","evidence":["E3"]}""", 9));
        Verify.That(Checked("""{"summary":{"text":"The rate is {{E3}}.","evidence":["E3"]},"findings":[""" + nine + "]}", known, false).Text is { Findings.Count: 6 }, "a list that is too long is shortened");
        Verify.That(Checked(Mixed, known, true).Text is { Findings.Count: 1 }, "of the last reply only the sentences that passed are shown");
    }
}
