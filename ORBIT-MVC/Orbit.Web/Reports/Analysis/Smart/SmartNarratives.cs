namespace Orbit.Web.Reports.Analysis.Smart;

/// <summary>
/// Prepares the figures for the text of a report, for a model. When none may write, does not answer or fails the checks, <see cref="SmartStory"/> writes
/// the text by fixed rules. The page always says which of the two it is.
/// </summary>
internal static class SmartNarratives
{
    private const int PerTable = 5;
    /// <summary>A report about the whole platform has several reports in it. The rest of the figures stays on the page.</summary>
    private const int MostFacts = 60;

    /// <summary>The figures a text may use, each with an id. People and places are numbered for the model; only the page's label has the name.</summary>
    /// <param name="inside">The keys of the facts that stay in ORBIT (<see cref="SmartPrivacy"/>).</param>
    public static EvidenceBook Evidence(ReportContext c, IReadOnlyList<ReportFact> facts, IReadOnlyList<SmartCalculated> tables, IReadOnlySet<string> inside)
    {
        var book = new EvidenceBook();
        foreach (var fact in facts)
        {
            if (book.Items.Count >= MostFacts) break;
            // The facts of ORBIT's own reports can also be a day or a word.
            if (!ReportFigures.IsFigure(fact)) continue;
            if (fact.Value is null) { book.Missing.Add(new(fact.Label, fact.Label)); continue; }
            string Text(object? value) => ReportExport.Text(value, fact.Kind);
            var number = ReportFigures.Number(fact.Value);
            var before = ReportFigures.Number(fact.Previous);
            // "Students in scope" was once read as "students who need follow-up", so the model gets clearer words.
            var asked = fact.Key == SmartSentences.Everyone ? c.T("كل الطلبة ضمن النطاق (وليس من يحتاجون شيئًا)", "All students in the scope (not those who need something)") : fact.Label;
            book.Add(fact.Label, asked, Text(fact.Value) + (fact.Note is null || c.Platform && before is not null ? "" : $" ({fact.Note})"), e => e with { Number = number, Series = fact.Key, Time = before is null ? null : 1, Inside = inside.Contains(fact.Key) });
            if (before is null) continue;
            var label = $"{fact.Label} · {c.T("الفترة السابقة", "period before")}";
            book.Add(label, label, Text(fact.Previous), e => e with { Number = before, Series = fact.Key, Time = 0, Inside = inside.Contains(fact.Key) });
        }
        // How many students a list such as "students to follow up" holds. It is the answer to the request, so it has to be among the figures.
        foreach (var (_, table, _, _) in tables.Where(t => t.Block.Only != SmartOnly.All))
            book.Add(table.Title, $"{table.Title} · {c.T("عددهم", "how many")}", ReportExport.Text(table.Total, ReportValueKind.Number), e => e with { Number = table.Total, Series = SmartSentences.Listed, Source = table.Title, Inside = SmartPrivacy.Small(table.Total) });
        foreach (var (block, table, all, shareable) in tables)
        {
            if (book.Items.Count > EvidenceBook.Limit - 4 * PerTable) break;
            // The ranking of the report assistant, over all rows and not only the shown ones.
            var view = new ReportView(table.Id, table.Title, "", c.Now, "", [], [], table.Columns, [], 1, 1, all.Count, null, null, table.Charts, [], ReportAvailability.Available);
            var result = new ReportResult(view, all, new ReportData { Columns = table.Columns, Rows = all }, c);
            var from = book.Items.Count;
            ReportFigures.Add(book, result, block.Group is SmartGroup.Month or SmartGroup.Week ? null : table.Measure, PerTable, block.Order switch { SmartOrder.Highest => "highest", SmartOrder.Lowest => "lowest", _ => "both" }, listShort: true, source: table.Title);
            // The rows of ORBIT's own school reports can be about anybody. Those of the platform are counts, so the size of the number decides.
            // A small start or end of a line also hides its change, from which the number could be worked out.
            static string? Line(EvidenceItem item) => item.Series?.Replace(":change", "");
            var small = book.Items.Skip(from).Where(e => SmartPrivacy.Small(e.Number)).Select(Line).ToHashSet();
            // The share of the total of each row, beside its figure. The model may not calculate one.
            if (table.Columns.FirstOrDefault(x => x.Key == SmartReportCalculator.Share) is { } share && table.Measure is { } measure)
                foreach (var item in book.Items.Skip(from).Where(e => e.Name is not null && e.Series == measure).ToList())
                    if (all.FirstOrDefault(r => r.Values.GetValueOrDefault("name") as string == item.Name)?.Values.GetValueOrDefault(share.Key) is { } part)
                        book.Add($"{share.Label} · {item.Name}", $"{share.Label} · {item.ModelLabel}", ReportExport.Text(part, share.Kind), e => e with { Name = item.Name, Number = ReportFigures.Number(part), Series = share.Key, Source = table.Title, Rank = item.Rank });
            if (!shareable) book.KeepInside(from, item => !c.Platform || small.Contains(Line(item)));
        }
        return book;
    }

    /// <summary>Whether a model outside ORBIT gets the rows of a table. Without them it cannot know what the table says.</summary>
    public static bool Seen(EvidenceBook book, SmartTable table) => book.Items.Any(e => !e.Inside && e.Number is not null && e.Source == table.Title);

    /// <summary>
    /// Puts the checked text of a model and the findings of the server together. The server read every row, so what the model could not see or did not mention is added,
    /// and the advice that names rows and figures comes first. Nothing the model wrote is changed.
    /// </summary>
    /// <param name="own">The complete text by the rules of ORBIT.</param>
    /// <param name="unseen">The tables that were not given to the model.</param>
    public static SmartNarrative Complete(ReportContext c, SmartNarrative written, SmartNarrative own, IReadOnlyList<SmartCalculated> tables, IReadOnlyCollection<string> unseen)
    {
        const int Findings = 7, Advice = 4;
        var words = string.Join(" ", written.Findings.Concat(written.Patterns).Concat(written.Attention).Select(s => s.Text).Prepend(written.Summary));
        // A table counts as told when the text names one of its rows.
        var untold = tables.Where(t => unseen.Contains(t.Table.Title) || !t.All.Any(r => r.Values.GetValueOrDefault("name") is string { Length: > 0 } name && words.Contains(name, StringComparison.Ordinal))).Select(t => t.Table.Title).ToHashSet();
        bool Needed(SmartStatement s) => s.Evidence.Any(untold.Contains);
        List<SmartStatement> Both(IEnumerable<SmartStatement> first, IEnumerable<SmartStatement> second, int most) => first.Concat(second).DistinctBy(s => s.Text).Take(most).ToList();
        // General advice of the model stays only when there is nothing better: "talk with the teachers" helps less than the name of the class.
        var specific = own.Recommendations.Where(a => a.Evidence.Count > 0).ToList();
        var advice = specific.Count == 0 ? Both(written.Recommendations, [], Advice) : Both(specific.Take(Advice - 1), written.Recommendations.Where(a => a.Evidence.Count > 0), Advice);
        return written with
        {
            Findings = Both(written.Findings.Take(Findings - 2), own.Findings.Where(Needed), Findings), Attention = Both(own.Attention.Where(Needed), written.Attention, 4), Recommendations = advice.Count > 0 ? advice : own.Recommendations,
            Message = unseen.Count == 0 ? "" : c.T("كتب الذكاء الاصطناعي عن أرقام المجموعات الكبيرة فقط. وأضافت قواعد أوربت النتائج التي تخص أشخاصًا أو مجموعات صغيرة، لأن أرقامها لم تُرسل إليه.",
                "The AI wrote only about the figures of larger groups. ORBIT's own rules added the findings about single people and small groups, because those figures were not sent to it.")
        };
    }

    public static string Message(ReportContext c, SmartWriting state)
    {
        var text = Words(c, state);
        // The same words for every role; only whose data it is differs.
        return c.Platform ? text.Replace("من بيانات مدرستك", "من بيانات المنصة").Replace("your school's data", "the platform's data") : c.Teacher is not null ? text.Replace("من بيانات مدرستك", "من بيانات شعبك").Replace("your school's data", "the data of your classes") : text;
    }

    private static string Words(ReportContext c, SmartWriting state) => state switch
    {
        SmartWriting.Written => "",
        SmartWriting.NoData => c.T("لا توجد سجلات كافية للتحليل ضمن هذا النطاق. هذا لا يعني صفرًا.", "There are not enough records to analyze in this scope. That does not mean zero."),
        SmartWriting.Off => c.T("التحليل بالذكاء الاصطناعي غير مفعّل لهذا الحساب. الأرقام محسوبة من بيانات مدرستك، والنص ملخص تلقائي بقواعد ثابتة.", "AI analysis is not turned on for this account. The figures are calculated from your school's data, and the text is an automatic summary by fixed rules."),
        SmartWriting.Private => c.T("تخص الأرقام أشخاصًا محددين أو مجموعات صغيرة جدًا، لذلك لم تُرسل إلى خدمة ذكاء اصطناعي خارجية. الأرقام كاملة، والنص ملخص تلقائي بقواعد ثابتة.", "The figures are about single people or very small groups, so they were not sent to an external AI service. The figures are complete, and the text is an automatic summary by fixed rules."),
        SmartWriting.Limit => c.T("وصلت إلى الحد المسموح من التحليل بالذكاء الاصطناعي. الأرقام كاملة، والنص ملخص تلقائي بقواعد ثابتة.", "You have reached the limit for AI analysis. The figures are complete, and the text is an automatic summary by fixed rules."),
        SmartWriting.NotVerified => c.T("لم يجتز نص التحليل فحص الأرقام، لذلك لم يُعرض. الأرقام محسوبة من بيانات مدرستك، والنص ملخص تلقائي بقواعد ثابتة.", "The AI text did not pass the check against the figures, so it is not shown. The figures are calculated from your school's data, and the text is an automatic summary by fixed rules."),
        _ => c.T("خدمة التحليل بالذكاء الاصطناعي غير متاحة الآن. الأرقام محسوبة من بيانات مدرستك، والنص ملخص تلقائي بقواعد ثابتة.", "The AI analysis service is not available right now. The figures are calculated from your school's data, and the text is an automatic summary by fixed rules.")
    };

    /// <summary>
    /// Adds what a good text needs beside the figures: the names of the two periods, and the size of each change. The model may not calculate or write a date, so both
    /// are ready to be used. They come last, so the ids of the figures stay as they are.
    /// </summary>
    public static void AddComparison(ReportContext c, EvidenceBook book, IReadOnlyList<ReportFact> facts, SmartPeriods periods, IReadOnlySet<string> inside)
    {
        if (book.Items.Count == 0) return;
        foreach (var change in facts.Select(f => SmartChange.Of("", f)).OfType<SmartChange>().Where(x => x.Weight > 0 && x.Size is not null).OrderByDescending(x => x.Weight).Take(8))
        {
            var size = change.Size!.Value;
            book.Add($"{change.Fact.Label} · {c.T("مقدار التغير", "size of the change")}", $"{change.Fact.Label} · size of the {(change.Now > change.Before ? "increase" : "decrease")}", change.IsRate ? c.T($"{size:0.##} نقطة مئوية", $"{size:0.##} percentage points") : $"{size:0.##}%",
                e => e with { Number = size, Series = change.Fact.Key + ":change", Inside = inside.Contains(change.Fact.Key) });
        }
        if (periods.From is { } from) book.Add(c.T("الفترة الحالية", "Current period"), "Current period (dates)", SmartStory.Days(c, from, periods.To));
        if (periods.Before is { } before) book.Add(c.T("الفترة السابقة", "Previous period"), "Previous period (dates)", SmartStory.Days(c, before.From, before.To));
    }
}
