using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Text;
using Orbit.Web.Areas.School.Models.AcademicYears;

namespace Orbit.Web.Reports.Analysis;

public sealed record AssistantFigure(string Id, string Label, string Value, string? Source);
public sealed record AssistantFilter(string Name, string Value);
/// <summary>Which report the figures came from and with which filters, so a person can open it and check.</summary>
public sealed record AssistantSource(string Key, string Title, string Scope, IReadOnlyList<AssistantFilter> Filters, ReportAvailability Availability, string? Url);
/// <summary>A sign that somebody should look, by a fixed rule. Not a judgement about the student.</summary>
public sealed record FollowUpItem(string Name, string? Class, IReadOnlyList<string> Signs, string? Url);

/// <summary>
/// One question of one signed-in person: who asks, what the page had selected, and everything the tools found. The user id and the role come from the
/// sign-in. No tool has a parameter for them, so a model cannot even express "as another user".
/// </summary>
public sealed class ReportSession(Guid userId, ReportAudience audience, string? pageReport, ReportQuery page)
{
    public Guid UserId => userId;
    public ReportAudience Audience => audience;
    public string? PageReport => pageReport;
    public ReportQuery Page => page;
    public EvidenceBook Book { get; } = new();
    public List<ReportChart> Charts { get; } = [];
    public List<string> Definitions { get; } = [];
    public List<string> Limitations { get; } = [];
    public List<AssistantSource> Sources { get; } = [];
    public List<FollowUpItem> FollowUp { get; } = [];
    /// <summary>The classes, subjects and years of the page's report, so that a model does not have to guess how they are written.</summary>
    public IReadOnlyList<ReportFilter> Choices { get; init; } = [];
    /// <summary>Who the labels in a question for an external model are ("STUDENT_A").</summary>
    public IReadOnlyDictionary<string, KnownName> Labels { get; init; } = new Dictionary<string, KnownName>();
}

/// <summary>What a tool answers. Text goes to the model; it holds no names of people or schools.</summary>
public sealed record ReportToolResult(bool Ok, string Text);

/// <summary>
/// The read-only tools of the assistant. There are three, and each one is a call of <see cref="ReportService"/> with the signed-in person, which checks
/// the access again every time. The model names a report, a class or a subject in words; the server finds it among the choices this person has.
/// An id, a user or a school the person may not see is therefore not refused by a special rule: it is simply not among the choices.
/// </summary>
public sealed class ReportTools(ReportService reports, IOptions<ReportAnalysisOptions> options)
{
    public const string RunReport = "run_report", Compare = "compare", FollowUp = "follow_up";

    // The rule of the follow-up signs. It comes from the settings, is shown to the person, and is never chosen by a model.
    private int EnoughAssignments => options.Value.FollowUp.MinimumAssignments;
    private decimal LowSubmission => options.Value.FollowUp.SubmissionRateBelow;
    private decimal HighLate => options.Value.FollowUp.LateRateFrom;
    private const int MaxFollowUp = 25, MaxFollowUpFigures = 10;

    /// <summary>A mistake in what the model asked for. The message goes back to the model so that it can correct itself.</summary>
    private sealed class ToolProblem(string message) : Exception(message);

    // ---- Definitions ------------------------------------------------------------------------------------------------------------------

    private static string[] FilterNames(ReportAudience audience) => audience switch
    {
        ReportAudience.Admin => ["school", "from", "to", "status", "role", "plan", "provider", "category", "subject"],
        ReportAudience.Teacher => ["school", "year", "from", "to", "grade", "section", "subject", "student", "status"],
        ReportAudience.Student => ["from", "to", "subject"],
        _ => ["school", "year", "from", "to", "grade", "section", "subject", "teacher", "status"]
    };

    public static IReadOnlyList<ToolDefinition> For(ReportAudience audience, IReadOnlyList<string> reportKeys)
    {
        var filters = "{\"type\":\"object\",\"additionalProperties\":false,\"properties\":{" + string.Join(',', FilterNames(audience).Select(name => $"\"{name}\":{{\"type\":\"string\"}}")) + "}}";
        var report = $"{{\"type\":\"string\",\"enum\":{JsonSerializer.Serialize(reportKeys)}}}";
        var tools = new List<ToolDefinition>
        {
            new(RunReport, "Calculates one report and returns its figures, with one row per class, student or assignment. For two classes, subjects or periods use compare instead of running it twice. Filters are names as people write them, for example \"Grade 9 A\"; from and to are dates (yyyy-MM-dd); \"all\" removes a filter of the page. measure is the column to rank rows by.",
                "{\"type\":\"object\",\"additionalProperties\":false,\"required\":[\"report\"],\"properties\":{\"report\":" + report + ",\"filters\":" + filters +
                ",\"measure\":{\"type\":\"string\"},\"order\":{\"enum\":[\"highest\",\"lowest\",\"both\"]},\"top\":{\"type\":\"integer\"}}}"),
            new(Compare, "Runs the same report twice, for two classes, subjects or periods, and returns both figures and their difference. filters apply to both sides. For periods, first is the earlier one.",
                "{\"type\":\"object\",\"additionalProperties\":false,\"required\":[\"report\",\"first\",\"second\"],\"properties\":{\"report\":" + report + ",\"filters\":" + filters + ",\"first\":" + filters + ",\"second\":" + filters + "}}")
        };
        if (audience != ReportAudience.Admin)   // the platform admin never sees a single student
            tools.Add(new(FollowUp, audience == ReportAudience.Student ? "Lists the student's own assignments whose deadline passed without a submission." : "Lists students with few or late submissions, by a fixed rule.",
                "{\"type\":\"object\",\"additionalProperties\":false,\"properties\":{\"filters\":" + filters + "}}"));
        return tools;
    }

    // ---- Running a tool ----------------------------------------------------------------------------------------------------------------

    /// <summary>Runs a tool the model asked for. Every mistake of the model becomes an answer it can read; it never becomes an error of the page.</summary>
    public async Task<ReportToolResult> RunAsync(ReportSession session, string tool, string argumentsJson, CancellationToken ct)
    {
        if (session.Book.Items.Count >= EvidenceBook.Limit) return new(false, "Enough figures were collected. Write the answer now.");
        try
        {
            using var document = Parse(argumentsJson);
            var arguments = document.RootElement;
            return new(true, tool switch
            {
                RunReport => await ReportAsync(session, Only(arguments, "report", "filters", "measure", "order", "top"), ct),
                Compare => await CompareAsync(session, Only(arguments, "report", "filters", "first", "second"), ct),
                FollowUp when session.Audience != ReportAudience.Admin => await FollowUpAsync(session, Filters(session, Only(arguments, "filters"), "filters"), ct),
                _ => throw new ToolProblem($"There is no tool '{Short(tool)}'.")
            });
        }
        catch (ToolProblem problem) { return new(false, problem.Message); }
    }

    /// <summary>The same report without a model, for the answer that is only calculated. A grade or class named in the question narrows it.</summary>
    /// <returns>A message for the person when the question names a grade or class that is not among the choices. Then no figures are given: those of the
    /// whole school would look like the answer.</returns>
    public async Task<string?> ReportAsync(ReportSession session, string key, bool lowestFirst, string question, CancellationToken ct)
    {
        var place = new Dictionary<string, string>();
        if (ReportQuestions.PlaceOf(question) is { } named)
        {
            var year = new ReportQuery { School = session.Page.School, Year = session.Page.Year };
            var (report, _) = await reports.RunAsync(session.UserId, key, year, ct, session.Audience);
            if (report is not null && report.View.Filters.FirstOrDefault(f => f.Name == "grade") is not { })
                Limit(session, report.Context.T($"{report.View.Title}: لا يمكن حصر هذا التقرير في صف واحد، فالأرقام لا تخص الصف المذكور وحده.", $"{report.View.Title}: this report cannot be limited to one grade, so the figures are not only for the grade you named."));
            else if (report is not null)
            {
                var grade = report.View.Filters.First(f => f.Name == "grade").Options.FirstOrDefault(o => GradeNames.FindStandardLevel(o.Label) == named.Grade);
                if (grade is null) return report.Context.T("الصف المذكور في السؤال غير موجود ضمن السنة المختارة.", "The grade in your question is not part of the chosen year.");
                place["grade"] = grade.Label;
                if (named.Section is { } typed && report.View.Filters.FirstOrDefault(f => f.Name == "section") is { } sections)
                {
                    var section = sections.Options.FirstOrDefault(o => (o.Parent == grade.Value || o.Label.StartsWith(grade.Label + " ", StringComparison.Ordinal)) && Same(o.Label[Math.Min(grade.Label.Length, o.Label.Length)..].Trim(), typed));
                    if (section is not null) { place.Clear(); place["section"] = section.Label; }
                    else if (named.Sure) return report.Context.T("الشعبة المذكورة في السؤال غير موجودة في هذا الصف.", "The section in your question is not part of that grade.");
                }
            }
        }
        try { await ReportAsync(session, key, place, null, lowestFirst ? "lowest" : "both", 3, ct); }
        catch (ToolProblem) { /* the caller sees that there is no source */ }
        return null;
    }

    public async Task<bool> FollowUpAsync(ReportSession session, CancellationToken ct)
    {
        try { await FollowUpAsync(session, [], ct); return true; }
        catch (ToolProblem) { return false; }
    }

    private Task<string> ReportAsync(ReportSession session, JsonElement a, CancellationToken ct)
    {
        var top = a.TryGetProperty("top", out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var number) ? Math.Clamp(number, 1, 5) : 3;
        var order = Word(a, "order") is "highest" or "lowest" ? Word(a, "order")! : "both";
        return ReportAsync(session, Word(a, "report") ?? throw new ToolProblem("report is missing."), Filters(session, a, "filters"), Word(a, "measure"), order, top, ct);
    }

    private async Task<string> ReportAsync(ReportSession session, string key, Dictionary<string, string> filters, string? measure, string order, int top, CancellationToken ct)
    {
        var report = await RunAsync(session, key, filters, ct);
        var numeric = report.View.Columns.Where(ColumnIsFigure).ToList();
        var column = measure is null ? report.Data.Measure : (numeric.FirstOrDefault(c => c.Key == measure) ?? numeric.FirstOrDefault(c => Same(c.Label, measure)))?.Key
            ?? throw new ToolProblem($"This report has no measure '{Short(measure)}'. It has: {string.Join(", ", numeric.Select(c => $"{c.Key} ({c.Label})"))}.");
        var from = session.Book.Items.Count;
        var missing = session.Book.Missing.Count;
        ReportFigures.Add(session.Book, report, column, top, order, listShort: true, source: report.View.Title);
        Keep(session, report, order == "lowest");
        foreach (var chart in report.View.Charts) AddChart(session, chart);
        var without = column is null ? 0 : report.AllRows.Count(row => row.Values.GetValueOrDefault(column) is null);
        if (without > 0) Limit(session, report.Context.T($"{report.View.Title}: {without} من السجلات بلا قيمة قابلة للحساب، وليست صفرًا.", $"{report.View.Title}: {without} records have no value to calculate. That is not zero."));
        var text = Head(report, order == "lowest").Append(Lines(session, from, missing));
        if (without > 0) text.AppendLine("Some rows have NO DATA for this measure and are not ranked.");
        if (numeric.Count > 0) text.AppendLine($"Other measures: {string.Join(", ", numeric.Where(c => c.Key != column).Select(c => c.Key))}");
        return text.ToString();
    }

    private async Task<string> CompareAsync(ReportSession session, JsonElement a, CancellationToken ct)
    {
        var key = Word(a, "report") ?? throw new ToolProblem("report is missing.");
        var common = Filters(session, a, "filters");
        Dictionary<string, string> Side(string name)
        {
            var side = new Dictionary<string, string>(common);
            foreach (var (filter, value) in Filters(session, a, name)) side[filter] = value;
            return side;
        }
        var (left, right) = (await RunAsync(session, key, Side("first"), ct), await RunAsync(session, key, Side("second"), ct));
        var (one, two) = (Applied(left), Applied(right));
        var different = one.Concat(two).Select(f => f.Filter.Name).Distinct().Where(name => one.FirstOrDefault(f => f.Filter.Name == name).Shown != two.FirstOrDefault(f => f.Filter.Name == name).Shown).ToList();
        if (different.Count == 0) throw new ToolProblem("Both sides are the same. first and second need different filters.");
        var c = left.Context;
        string Name(List<(ReportFilter Filter, string Shown)> side) => string.Join(" - ", different.Select(name => side.FirstOrDefault(f => f.Filter.Name == name).Shown ?? c.T("الكل", "all")));
        var (nameOne, nameTwo) = (Name(one), Name(two));
        // A change over time exists only between two periods that follow each other, for the same class and subject.
        var periods = different.All(name => name is "from" or "to" or "year") && Start(left) is { } s1 && Start(right) is { } s2 && s1 != s2 ? (s1 < s2 ? 1 : -1) : 0;
        var from = session.Book.Items.Count;
        var missing = session.Book.Missing.Count;
        var rates = new List<(string Label, decimal? One, decimal? Two)>();
        foreach (var fact in left.View.Facts.Where(ReportFigures.IsFigure))
        {
            if (right.View.Facts.FirstOrDefault(f => f.Key == fact.Key) is not { } other) continue;
            var (x, y) = (ReportFigures.Number(fact.Value), ReportFigures.Number(other.Value));
            if (fact.Kind == ReportValueKind.Percent && (x ?? y) is not null) rates.Add((fact.Label, x, y));
            foreach (var (value, item, name, code, time) in new[] { (x, fact, nameOne, "first", periods == 1 ? 0 : 1), (y, other, nameTwo, "second", periods == 1 ? 1 : 0) })
                if (value is null) session.Book.Missing.Add(new($"{fact.Label} · {name}", $"{fact.Label} · {code}"));
                else session.Book.Add($"{fact.Label} · {name}", $"{fact.Label} · {code}", ReportExport.Text(item.Value, item.Kind) + (item.Note is null ? "" : $" ({item.Note})"),
                    e => e with { Name = name, Number = value, Series = $"{key}:{fact.Key}", Time = periods == 0 ? null : time, Source = left.View.Title });
            if (x is { } first && y is { } second)
                session.Book.Add($"{fact.Label} · {c.T("الفرق", "Difference")} ({nameTwo} - {nameOne})", $"{fact.Label} · difference, second minus first",
                    ReportFigures.Signed(second - first) + (fact.Kind == ReportValueKind.Percent ? c.T(" نقطة مئوية", " percentage points") : ""),
                    e => e with { Number = second - first, Series = $"{key}:{fact.Key}:difference", Source = left.View.Title });
        }
        Keep(session, left, false);
        Keep(session, right, false);
        if (rates.Count > 0)
            AddChart(session, new ReportChart($"compare-{session.Charts.Count + 1}", $"{left.View.Title}: {nameOne} / {nameTwo}", "bar", c.T("المؤشر", "Measure"), c.T("النسبة", "Rate"), "%", rates.Select(r => r.Label).ToList(),
                [new ReportSeries(nameOne, rates.Select(r => r.One).ToList()), new ReportSeries(nameTwo, rates.Select(r => r.Two).ToList())]));
        return Head(left, false).AppendLine("The filters of first are shown above. {{E1.name}} gives the name of a side.").Append(Lines(session, from, missing)).ToString();
    }

    private static DateOnly? Start(ReportResult report) => report.Context.Query.From ?? (report.Context.Query.To is null ? report.Context.Year?.StartDate : null);

    private async Task<string> FollowUpAsync(ReportSession session, Dictionary<string, string> filters, CancellationToken ct)
    {
        var own = session.Audience == ReportAudience.Student;
        var report = await RunAsync(session, own ? MyProgressReport.ReportKey : "participation", filters, ct);
        var c = report.Context;
        var found = new List<(FollowUpItem Item, decimal? Rate, string? Counts)>();
        var unknown = 0;
        foreach (var row in report.AllRows)
        {
            string Text(string key) => row.Values.GetValueOrDefault(key) as string ?? "-";
            if (own)
            {
                if (Text("statusCode") == "Missing") found.Add((new(Text("title"), null, [c.T($"انتهى موعده في {ReportExport.Text(row.Values["due"], ReportValueKind.Date)} ولم يُسلّم", $"Due on {ReportExport.Text(row.Values["due"], ReportValueKind.Date)}, not submitted")], null), null, null));
                continue;
            }
            // A student who left the school cannot be followed up, but stays in the figures of the report.
            if (Text("statusCode") != "Enrolled") continue;
            var (expected, submitted, late) = (Count(row, "expected"), Count(row, "submitted"), Count(row, "late"));
            if (expected == 0) { unknown++; continue; }
            var (rate, lateRate) = (ReportFigures.Number(row.Values["rate"]), ReportFigures.Number(row.Values["lateRate"]));
            var signs = new List<string>();
            if (expected >= EnoughAssignments && rate < LowSubmission) signs.Add(c.T($"سلّم {submitted} من {expected} واجبات انتهى موعدها", $"Submitted {submitted} of {expected} assignments that were due"));
            if (submitted >= EnoughAssignments && lateRate >= HighLate) signs.Add(c.T($"{late} من {submitted} تسليمات كانت متأخرة", $"{late} of {submitted} submissions were late"));
            if (signs.Count > 0) found.Add((new(Text("name"), Text("class"), signs, row.Url), rate, $"{submitted}/{expected}"));
        }
        found = found.OrderBy(f => f.Rate ?? -1).ToList();
        var from = session.Book.Items.Count;
        var label = own ? c.T("واجبات انتهى موعدها ولم تُسلّم", "Overdue assignments not submitted") : c.T("طلبة يحتاجون متابعة", "Students to follow up");
        session.Book.Add(label, label, ReportExport.Text(found.Count, ReportValueKind.Number), e => e with { Number = found.Count, Series = "follow-up", Source = report.View.Title });
        if (!own)
            foreach (var (item, rate, counts) in found.Where(f => f.Rate is not null).Take(MaxFollowUpFigures))
            {
                var place = session.Book.Items.Count - from;
                var measure = c.T("نسبة التسليم", "Submission rate");
                session.Book.Add($"{measure} · {item.Name}", $"{measure} · student {place}", $"{ReportExport.Text(rate, ReportValueKind.Percent)} ({counts})", e => e with { Name = item.Name, Number = rate, Series = "rate", Source = report.View.Title });
            }
        session.FollowUp.Clear();
        session.FollowUp.AddRange(found.Take(MaxFollowUp).Select(f => f.Item));
        Keep(session, report, true);
        if (!own)
        {
            Define(session, c.T($"مؤشر المتابعة الأكاديمية: انتهى موعد {EnoughAssignments} واجبات على الأقل وسُلّم أقل من {LowSubmission:0}% منها، أو {HighLate:0}% من التسليمات على الأقل متأخرة ({EnoughAssignments} تسليمات على الأقل). ليس تشخيصًا لصعوبات تعلم، ولا يفسر السبب ولا يقيس التحصيل.",
                $"Academic follow-up indicator: at least {EnoughAssignments} assignments were due and less than {LowSubmission:0}% were submitted, or at least {HighLate:0}% of at least {EnoughAssignments} submissions were late. It is not a diagnosis of learning difficulties, explains no cause and does not measure achievement."));
            if (unknown > 0) Limit(session, c.T($"{unknown} من الطلبة لم يكن لديهم واجب انتهى موعده، فلا يمكن معرفة شيء عنهم من التسليم.", $"{unknown} students had no assignment that was due, so nothing can be said about them from submissions."));
        }
        if (found.Count > MaxFollowUp) Limit(session, c.T($"تُعرض أول {MaxFollowUp} فقط.", $"Only the first {MaxFollowUp} are listed."));
        return Head(report, true).Append(Lines(session, from, session.Book.Missing.Count)).AppendLine("The page lists the names beside your answer.").ToString();
    }

    // ---- From the words of the model to a checked query -----------------------------------------------------------------------------------

    // Each filter limits the ones after it, so they are chosen in this order.
    private static readonly string[] Order = ["school", "year", "from", "to", "grade", "section", "subject", "teacher", "student", "status", "role", "plan", "provider", "category"];

    /// <summary>
    /// Starts with what the page had selected, puts the model's filters over it and runs the report. A choice is looked up among the options the report
    /// service offers this person, and the service checks the final query once more.
    /// </summary>
    private async Task<ReportResult> RunAsync(ReportSession session, string key, Dictionary<string, string> wanted, CancellationToken ct)
    {
        var query = Copy(session.Page);
        // A new choice makes the ones below it meaningless: another grade has other sections.
        if (wanted.ContainsKey("school")) query = new ReportQuery { From = query.From, To = query.To };
        if (wanted.ContainsKey("year")) (query.Year, query.Grade, query.Section, query.Subject, query.Teacher, query.Student) = (null, null, null, null, null, null);
        if (wanted.ContainsKey("grade")) (query.Grade, query.Section, query.Student) = (null, null, null);
        if (wanted.ContainsKey("section")) (query.Grade, query.Section, query.Student) = (null, null, null);
        foreach (var name in wanted.Keys) Set(query, name, null);
        var (report, failure) = await reports.RunAsync(session.UserId, key, Copy(query), ct, session.Audience);
        if (failure is ReportFailure.InvalidFilter or ReportFailure.NotFound && key != session.PageReport)
        {
            // The page's class or subject may not exist in another report. The school stays, and the source shows which filters were used.
            query = new ReportQuery { School = query.School };
            (report, failure) = await reports.RunAsync(session.UserId, key, Copy(query), ct, session.Audience);
        }
        if (report is null) throw new ToolProblem(failure == ReportFailure.NotFound ? $"There is no report '{Short(key)}' here." : "This report is not available with these filters.");
        foreach (var name in Order.Where(wanted.ContainsKey))
        {
            var value = wanted[name];
            if (Same(value, "all") || Same(value, "الكل")) continue;
            if (report.View.Filters.FirstOrDefault(f => f.Name == name) is not { } filter)
                throw new ToolProblem($"This report cannot be narrowed by {name}. It offers: {string.Join(", ", report.View.Filters.Where(f => f.Type != ReportFilterType.Search).Select(f => f.Name))}.");
            if (filter.Type == ReportFilterType.DateRange)
            {
                if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) throw new ToolProblem($"{name} must be a date like 2026-10-01.");
                Set(query, name, value);
                if (query.From > query.To) throw new ToolProblem("from is after to.");
            }
            else if (name == "grade" && !wanted.ContainsKey("section") && report.View.Filters.FirstOrDefault(f => f.Name == "section") is { } sections &&
                     filter.Options.All(o => !Same(o.Label, value)) && sections.Options.Where(o => Same(o.Label, value)).ToList() is { Count: 1 } asClass)
                query.Section = Guid.Parse(asClass[0].Value);   // "Grade 9 A" written as a grade: people say it like that, and it can only mean the class
            else
            {
                // "A" is clear once the grade is known.
                var fitting = name == "section" && query.Grade is { } grade ? filter with { Options = filter.Options.Where(o => o.Parent == grade.ToString()).ToList() } : filter;
                Set(query, name, Choose(session, fitting, value));
            }
            (report, failure) = await reports.RunAsync(session.UserId, key, Copy(query), ct, session.Audience);
            if (report is null) throw new ToolProblem($"{name} does not fit the other filters.");
        }
        if (report.View.Filters.FirstOrDefault(f => f.Required && f.Value is null) is { } needed) throw new ToolProblem($"This report needs the filter {needed.Name}.");
        // A filter of the page that this report does not have must not disappear silently: the figures would look narrower than they are.
        var unused = Order.Where(name => Get(session.Page, name) is not null && !wanted.ContainsKey(name) && Get(query, name) is null || Get(query, name) is not null && report.View.Filters.All(f => f.Name != name)).ToList();
        if (unused.Count > 0) Limit(session, report.Context.T($"{report.View.Title}: لا تنطبق عليه كل خيارات الصفحة. الخيارات المستخدمة مذكورة مع المصدر.", $"{report.View.Title}: not every filter of the page applies to it. The filters that were used are listed with the source."));
        return report;
    }

    /// <summary>Finds the choice the words mean. Only labels are compared, so an id written by the model matches nothing.</summary>
    private static string Choose(ReportSession session, ReportFilter filter, string value)
    {
        if (session.Labels.TryGetValue(value.Trim('[', ']', ' '), out var who))
            return who.Kind == filter.Type && filter.Options.Any(o => o.Value == who.Id) ? who.Id! : throw new ToolProblem($"{value} is not a {filter.Name} of this report.");
        var wanted = Normal(value);
        var code = filter.Type is ReportFilterType.Status or ReportFilterType.Role or ReportFilterType.Plan or ReportFilterType.Provider or ReportFilterType.Category;
        var matches = filter.Options.Where(o => Normal(o.Label) == wanted || code && Normal(o.Value) == wanted).ToList();
        if (matches.Count == 0 && wanted.Length > 0) matches = filter.Options.Where(o => $" {Normal(o.Label)} ".Contains($" {wanted} ", StringComparison.Ordinal)).ToList();
        if (matches.Count == 1) return matches[0].Value;
        // The names of people and schools are not listed for the model.
        var offered = Private(filter.Type) ? "" : $" Choices: {string.Join(", ", filter.Options.Take(40).Select(o => o.Label))}.";
        throw new ToolProblem(matches.Count == 0 ? $"No {filter.Name} '{Short(value)}' is available.{offered}" : $"More than one {filter.Name} fits '{Short(value)}'. Ask for the full name.{offered}");
    }

    internal static bool Private(ReportFilterType type) => type is ReportFilterType.School or ReportFilterType.Teacher or ReportFilterType.Student;

    private static object? Get(ReportQuery q, string name) => name switch
    {
        "school" => q.School, "year" => q.Year, "from" => q.From, "to" => q.To, "grade" => q.Grade, "section" => q.Section, "subject" => q.Subject, "teacher" => q.Teacher, "student" => q.Student,
        "status" => q.Status, "role" => q.Role, "plan" => q.Plan, "provider" => q.Provider, "category" => q.Category, _ => null
    };

    private static void Set(ReportQuery q, string name, string? value)
    {
        Guid? Id() => value is null ? null : Guid.Parse(value);
        DateOnly? Day() => value is null ? null : DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        switch (name)
        {
            case "school": q.School = Id(); break;
            case "year": q.Year = Id(); break;
            case "from": q.From = Day(); break;
            case "to": q.To = Day(); break;
            case "grade": q.Grade = Id(); break;
            case "section": q.Section = Id(); break;
            case "subject": q.Subject = Id(); break;
            case "teacher": q.Teacher = Id(); break;
            case "student": q.Student = Id(); break;
            case "status": q.Status = value; break;
            case "role": q.Role = value; break;
            case "plan": q.Plan = value; break;
            case "provider": q.Provider = value; break;
            case "category": q.Category = value; break;
        }
    }

    /// <summary>The filters of the page without its search, sorting and paging: those belong to the table, not to the figures. The service changes the query it gets, so each run has its own.</summary>
    internal static ReportQuery Copy(ReportQuery q) => new()
    {
        School = q.School, Year = q.Year, From = q.From, To = q.To, Grade = q.Grade, Section = q.Section, Subject = q.Subject, Teacher = q.Teacher, Student = q.Student,
        Status = q.Status, Role = q.Role, Plan = q.Plan, Provider = q.Provider, Category = q.Category
    };

    // ---- Reading the arguments ---------------------------------------------------------------------------------------------------------------

    private static JsonDocument Parse(string json)
    {
        try
        {
            var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            if (document.RootElement.ValueKind == JsonValueKind.Object) return document;
            document.Dispose();
        }
        catch (JsonException) { }
        throw new ToolProblem("The arguments must be one JSON object.");
    }

    /// <summary>An argument that does not exist is an error, not ignored: a "userId" must not look as if it had worked.</summary>
    private static JsonElement Only(JsonElement a, params string[] names)
    {
        foreach (var property in a.EnumerateObject())
            if (!names.Contains(property.Name)) throw new ToolProblem($"There is no argument '{Short(property.Name)}'. Allowed: {string.Join(", ", names)}.");
        return a;
    }

    private static string? Word(JsonElement a, string name) => a.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 and <= 100 } text ? text.Trim() : null;

    private static Dictionary<string, string> Filters(ReportSession session, JsonElement a, string name)
    {
        var filters = new Dictionary<string, string>();
        if (!a.TryGetProperty(name, out var given) || given.ValueKind == JsonValueKind.Null) return filters;
        if (given.ValueKind != JsonValueKind.Object) throw new ToolProblem($"{name} must be an object.");
        Only(given, FilterNames(session.Audience));
        foreach (var property in given.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.Null || property.Value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(property.Value.GetString())) continue;
            filters[property.Name] = Word(given, property.Name) ?? throw new ToolProblem($"{property.Name} must be a short text.");
        }
        return filters;
    }

    // ---- What is kept for the page and what the model reads -------------------------------------------------------------------------------------

    private static List<(ReportFilter Filter, string Shown)> Applied(ReportResult report) => report.View.Filters.Where(f => f.Value is not null && f.Type != ReportFilterType.Search)
        .Select(f => (f, f.Type == ReportFilterType.DateRange ? f.Value! : f.Options.FirstOrDefault(o => o.Value == f.Value)?.Label ?? f.Value!)).ToList();

    private static void Keep(ReportSession session, ReportResult report, bool lowestFirst)
    {
        var folder = session.Audience switch { ReportAudience.Teacher => "/teacher", ReportAudience.Admin => "/admin", _ => "" };
        // A student has no report page to open.
        var url = session.Audience == ReportAudience.Student ? null : ReportAnalysisService.Url(folder, report.View.Key, report.Context.Query, report, lowestFirst);
        session.Sources.Add(new(report.View.Key, report.View.Title, report.View.Scope, Applied(report).Select(f => new AssistantFilter(f.Filter.Name, f.Shown)).ToList(), report.View.Availability, url));
        foreach (var note in report.View.Notes) Define(session, note);
    }

    private static void Define(ReportSession session, string text) { if (!session.Definitions.Contains(text)) session.Definitions.Add(text); }
    private static void Limit(ReportSession session, string text) { if (!session.Limitations.Contains(text)) session.Limitations.Add(text); }
    private static void AddChart(ReportSession session, ReportChart chart) { if (session.Charts.Count < 6 && session.Charts.All(c => c.Title != chart.Title)) session.Charts.Add(chart); }

    private static StringBuilder Head(ReportResult report, bool lowestFirst)
    {
        var text = new StringBuilder().AppendLine($"Report: {report.View.Title}{(lowestFirst ? " (lowest first)" : "")}");
        foreach (var (filter, shown) in Applied(report)) text.AppendLine($"Filter {filter.Name}: {(Private(filter.Type) ? "one chosen" : shown)}");
        if (report.View.Availability == ReportAvailability.Empty) text.AppendLine("NO RECORDS for these filters.");
        if (report.View.Availability == ReportAvailability.NotRecorded) text.AppendLine("ORBIT holds NO DATA of this kind here. This is not zero.");
        return text;
    }

    private static StringBuilder Lines(ReportSession session, int from, int missing)
    {
        var text = new StringBuilder();
        foreach (var item in session.Book.Items.Skip(from)) text.AppendLine($"{item.Id} | {item.ModelLabel} | {item.Value}{(item.Rank == EvidenceRank.None ? "" : $" | {item.Rank}")}{(item.Name is null ? "" : " | has a name")}");
        foreach (var item in session.Book.Missing.Skip(missing)) text.AppendLine($"NO DATA (not zero) | {item.ModelLabel}");
        return text;
    }

    private static bool ColumnIsFigure(ReportColumn column) => column.Kind is ReportValueKind.Number or ReportValueKind.Percent;
    private static int Count(ReportRow row, string key) => row.Values.GetValueOrDefault(key) is { } value ? Convert.ToInt32(value, CultureInfo.InvariantCulture) : 0;
    private static string Normal(string text) => string.Join(' ', ArabicText.Normalize(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    private static bool Same(string a, string b) => Normal(a) == Normal(b);
    private static string Short(string text) => new(text.Where(ch => !char.IsControl(ch)).Take(60).ToArray());
}
