using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Orbit.Web.Reports.Analysis.Smart;

// The contracts of "AI Reports" (/reports/ai): what the page sends, the structured specification a request becomes, and the finished report.
// A specification can only name things of the closed lists below. That is why neither a person nor a model can ask for a table, a query or another school.

/// <summary>What each row of a table is.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SmartGroup { School, Student, Section, Grade, Subject, Teacher, Month, Week, Assignment }

/// <summary>Everything that can be measured. The definitions are in <see cref="SmartMetrics"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SmartMetric { SubmissionRate, Missing, LateRate, Evaluation, Activities, ActiveRate, Content, Assignments, Completion, AssessmentAverage }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SmartOrder { None, Highest, Lowest, Both }

/// <summary>FollowUp: the fixed follow-up rule of ORBIT (Orbit:Reports:Analysis:FollowUp). RepeatedMissing: at least two missing submissions.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SmartOnly { All, FollowUp, Missing, RepeatedMissing }

/// <summary>Count: how many records. Sum and Average need a number column.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SmartHow { Count, Sum, Average }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SmartIs { Equals, Not, Above, AtLeast, Below, AtMost }

/// <summary>A condition on one column of a report, such as status Equals Failed.</summary>
public sealed record SmartWhere(string Column, SmartIs Is, string Value);

/// <summary>A question to the rows of one of ORBIT's own reports: which rows, split by what, and what is counted. The columns come from <see cref="SmartViews"/>.</summary>
/// <param name="By">Null shows the chosen rows themselves.</param>
/// <param name="Of">The number that is added up or averaged; not used for Count.</param>
public sealed record SmartView(string? By, SmartHow How, string? Of, IReadOnlyList<SmartWhere> Where)
{
    /// <summary>More numbers of the same rows: "the students of each school, and its teachers beside them". The first one still ranks the rows.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<SmartNumber>? Also { get; init; }
    /// <summary>With Sum: the number the sum is divided by, for "students per teacher".</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Per { get; init; }
}

/// <summary>One more number of a view, calculated in the same way as its first one.</summary>
public sealed record SmartNumber(SmartHow How, string? Of);

/// <summary>"Sections below 60%": only the rows whose main figure meets this.</summary>
public sealed record SmartLimit(SmartIs Is, decimal Value);

/// <summary>Two days, both included.</summary>
public sealed record SmartDays(DateOnly From, DateOnly To);

/// <summary>One table of the report. The first metric ranks the rows and is drawn as the chart.</summary>
/// <param name="Library">The key of an existing school report (for example "registrations") that is shown as it is. The other values are then not used.</param>
public sealed record SmartBlock(SmartGroup Group, IReadOnlyList<SmartMetric> Metrics, SmartOrder Order = SmartOrder.None, int? Top = null, SmartOnly Only = SmartOnly.All, string? Library = null)
{
    /// <summary>With Library: a calculation on the rows of that report instead of the whole report.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SmartView? View { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SmartLimit? Limit { get; init; }
    /// <summary>Each row also shows its share of the total, for the first figure that can be added up.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Share { get; init; }
}

/// <summary>Which records count. Every id was found among the choices of the signed-in person: the own school, a teacher's own classes, or for an admin the schools.</summary>
public sealed record SmartScope
{
    public Guid? School { get; init; }
    public Guid? Year { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    /// <summary>1 or 2. Only school assessments carry a semester in ORBIT.</summary>
    public int? Semester { get; init; }
    public IReadOnlyList<Guid> Grades { get; init; } = [];
    public IReadOnlyList<Guid> Sections { get; init; } = [];
    public IReadOnlyList<Guid> Subjects { get; init; } = [];
    public Guid? Teacher { get; init; }
    /// <summary>Single students the request names.</summary>
    public IReadOnlyList<Guid> Students { get; init; } = [];
}

/// <summary>A checked request: the only thing that decides what is read and calculated.</summary>
/// <param name="Compare">Every figure is also calculated for the period before the chosen one.</param>
/// <param name="Notes">What was asked and could not be used, for the limitations of the report. Nothing is left out silently.</param>
public sealed record SmartSpec(IReadOnlyList<SmartBlock> Blocks, SmartScope Scope, bool Compare = false, bool Comprehensive = false)
{
    /// <summary>The role the report was made for. A report opens only for the same role again.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))] public ReportAudience Audience { get; init; } = ReportAudience.School;
    /// <summary>For a teacher: "class subject" for everything the report could show. It opens only while the teacher still teaches all of it.</summary>
    public IReadOnlyList<string> Taught { get; init; } = [];
    public IReadOnlyList<string> Notes { get; init; } = [];
    /// <summary>A model chose the tables, and the first one is the main answer.</summary>
    public bool Planned { get; init; }
    /// <summary>The days to compare with, when the request names them. Null means the period just before.</summary>
    public SmartDays? Against { get; init; }
    /// <summary>The reader asks whether the data is enough to rely on. The text then says how many records are behind each figure.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Evidence { get; init; }
    /// <summary>Parts of the request that are not in the report, each with the reason. The page shows them above everything else.</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];
}

/// <summary>What the page sends. There is no user, role or school name in it: they come from the sign-in.</summary>
public sealed class SmartReportRequest
{
    [Required, StringLength(600, MinimumLength = 3)] public string Text { get; set; } = "";
    public Guid? School { get; set; }
    public Guid? Year { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    [Range(1, 2)] public int? Semester { get; set; }
    public Guid? Grade { get; set; }
    public Guid? Section { get; set; }
    public Guid? Subject { get; set; }
    public Guid? Teacher { get; set; }
    /// <summary>The report this request changes ("only Grade 7"). Its specification is read from the server, never from the page.</summary>
    public Guid? Refines { get; set; }
    /// <summary>The answers to earlier clarification questions, by the key of the question.</summary>
    [MaxLength(8)] public Dictionary<string, string>? Answers { get; set; }
}

public sealed record SmartOption(string Value, string Label);
/// <summary>A question back to the person. The page shows the options as buttons and sends the chosen value with the same request.</summary>
public sealed record SmartClarification(string Key, string Question, IReadOnlyList<SmartOption> Options);

/// <summary>The steps of the work, sent to the page when each one really begins.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SmartStage { Understanding, Retrieving, Calculating, Analyzing, Verifying, Preparing }

/// <summary>A step of the work that begins now. It is sent when it really begins, and a step that is not needed is not sent.</summary>
/// <param name="Found">What the step before it found, for example how many assignments were read. Counts and names of measures only, never a person.</param>
public sealed record SmartStep(SmartStage Stage, string? Found = null)
{
    public static implicit operator SmartStep(SmartStage stage) => new(stage);
}

/// <summary>Written: a model wrote the text and it passed every check. Every other value means that the text comes from ORBIT's own rules.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SmartWriting { Written, Off, Unavailable, NotVerified, Limit, Busy, NoData, Private }

/// <param name="Evidence">The calculated figures the sentence rests on.</param>
public sealed record SmartStatement(string Text, IReadOnlyList<string> Evidence);

/// <param name="Findings">Facts.</param>
/// <param name="Patterns">Interpretation of the facts, marked as such on the page.</param>
/// <param name="Recommendations">Suggestions to consider. Nothing is carried out.</param>
public sealed record SmartNarrative(SmartWriting Writing, string Message, string Summary, IReadOnlyList<SmartStatement> Findings, IReadOnlyList<SmartStatement> Patterns,
    IReadOnlyList<SmartStatement> Attention, IReadOnlyList<SmartStatement> Recommendations);

/// <param name="Measure">The key of the column that ranks the rows.</param>
/// <param name="Total">Rows before the "first five" of the request.</param>
public sealed record SmartTable(string Id, string Title, IReadOnlyList<ReportColumn> Columns, IReadOnlyList<ReportRow> Rows, IReadOnlyList<ReportChart> Charts, IReadOnlyList<string> Notes,
    string? Measure, int Total);

public sealed record SmartLine(string Label, string Value);

/// <summary>A finished report. The page, the PDF and the Excel file all show this one object, so their figures cannot differ.</summary>
public sealed record SmartReport(Guid Id, string Title, string Request, DateTimeOffset GeneratedAt, string School, bool Arabic, string Period, IReadOnlyList<SmartLine> Filters, string Coverage,
    IReadOnlyList<ReportFact> Facts, IReadOnlyList<SmartTable> Tables, SmartNarrative Narrative, IReadOnlyList<SmartLine> Definitions, IReadOnlyList<string> Sources, IReadOnlyList<string> Limitations)
{
    /// <summary>True when an identical request was answered moments ago and that report is shown again.</summary>
    public bool Reused { get; init; }
    /// <summary>A model planned the report, so the page shows the tables in its order.</summary>
    public bool Planned { get; init; }
    /// <summary>What was asked and is not in the report, with the reason.</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];
}

/// <param name="Temporary">Kept in the memory of the server only: a few hours, and gone after a restart.</param>
public sealed record SmartHistoryItem(Guid Id, string Title, string Request, DateTimeOffset GeneratedAt, bool WrittenByAi, bool Temporary);
/// <param name="Permanent">False while the table of the history does not exist.</param>
public sealed record SmartHistoryPage(bool Permanent, int RetentionDays, IReadOnlyList<SmartHistoryItem> Items);

/// <summary>One line of the answer while it is being made: a stage, or exactly one ending.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SmartEventKind { Stage, Report, Clarify, NotAvailable, Failed }

public sealed record SmartEvent(SmartEventKind Kind)
{
    public SmartStage? Stage { get; init; }
    /// <summary>With a stage: what the step before it found.</summary>
    public string? Found { get; init; }
    public SmartReport? Report { get; init; }
    public SmartClarification? Clarification { get; init; }
    public string? Message { get; init; }
    /// <summary>Another page of ORBIT that does answer the request.</summary>
    public string? Url { get; init; }
    /// <summary>For the chat only: what the next question may change. It never leaves the server.</summary>
    [JsonIgnore] public SmartStored? Stored { get; init; }
}
