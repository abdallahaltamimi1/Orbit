using System.Text.Json;
using System.ComponentModel.DataAnnotations;

namespace Orbit.Web.Areas.Teacher.Models.TeacherLearning;

public sealed class LessonStageRow
{
    public int Session { get; set; }
    public string Stage { get; set; } = "";
    [DisplayFormat(ConvertEmptyStringToNull = false)] public string Outcomes { get; set; } = "";
    [DisplayFormat(ConvertEmptyStringToNull = false)] public string Materials { get; set; } = "";
    [DisplayFormat(ConvertEmptyStringToNull = false)] public string Strategy { get; set; } = "";
    [DisplayFormat(ConvertEmptyStringToNull = false)] public string Assessment { get; set; } = "";
    [DisplayFormat(ConvertEmptyStringToNull = false)] public string Tool { get; set; } = "";
    [DisplayFormat(ConvertEmptyStringToNull = false)] public string Procedures { get; set; } = "";
    public int Minutes { get; set; }
}

public sealed class LessonFollowUpRow
{
    [DisplayFormat(ConvertEmptyStringToNull = false)] public string Date { get; set; } = "";
    [DisplayFormat(ConvertEmptyStringToNull = false)] public string Section { get; set; } = "";
    [DisplayFormat(ConvertEmptyStringToNull = false)] public string Period { get; set; } = "";
    [DisplayFormat(ConvertEmptyStringToNull = false)] public string Achieved { get; set; } = "";
    [DisplayFormat(ConvertEmptyStringToNull = false)] public string Homework { get; set; } = "";
}

public static class LessonPlannerManual
{
    public static readonly string[] StageCodes =
        ["Preparation", "Explanation", "StudentActivity", "Assessment", "Closure"];
    public static readonly string[] StageLabels =
        ["التهيئة", "الشرح", "نشاط الطلاب", "التقويم", "الختام"];
    public static readonly string[] StrategyCodes =
        ["cooperative", "inquiry", "problems", "direct", "flipped"];

    public static List<LessonStageRow> DefaultRows(int duration, string? strategy, string? materials)
    {
        var rows = new List<LessonStageRow>(20);
        for (var session = 1; session <= 4; session++)
        {
            var weights = new[] { .1, .25, .35, .2 };
            var minutes = weights.Select(weight => (int)Math.Floor(duration * weight)).ToArray();
            var remainder = duration - minutes.Sum();
            for (var stage = 0; stage < StageCodes.Length; stage++)
                rows.Add(new LessonStageRow
                {
                    Session = session, Stage = StageCodes[stage],
                    Minutes = stage == 4 ? remainder : minutes[stage],
                    Materials = materials ?? "", Strategy = strategy ?? ""
                });
        }
        return rows;
    }

    public static List<LessonStageRow> ReadRows(string? json, int duration, string? strategy, string? materials)
    {
        var rows = DefaultRows(duration, strategy, materials);
        if (string.IsNullOrWhiteSpace(json)) return rows;
        try
        {
            var saved = JsonSerializer.Deserialize<List<LessonStageRow>>(json);
            if (saved is null) return rows;
            foreach (var row in saved)
            {
                if (row is null) continue;
                var position = (row.Session - 1) * 5 + Array.IndexOf(StageCodes, row.Stage);
                if (row.Session is >= 1 and <= 4 && position >= 0 && position < rows.Count &&
                    rows[position].Stage == row.Stage) rows[position] = row;
            }
        }
        catch (JsonException) { }
        return rows;
    }

    public static List<LessonFollowUpRow> ReadFollowUps(string? json)
    {
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                var saved = JsonSerializer.Deserialize<List<LessonFollowUpRow>>(json);
                if (saved is { Count: 5 } && saved.All(row => row is not null)) return saved;
            }
            catch (JsonException) { }
        }
        return Enumerable.Range(0, 5).Select(_ => new LessonFollowUpRow()).ToList();
    }

    public static bool ValidRows(IReadOnlyList<LessonStageRow> rows, int sessions, int duration) =>
        sessions is >= 1 and <= 4 && rows.Count == sessions * 5 &&
        rows.Select((row, index) => new { row, index }).All(x =>
            x.row is not null && x.row.Session == x.index / 5 + 1 && x.row.Stage == StageCodes[x.index % 5] &&
            x.row.Minutes is >= 0 and <= 240 &&
            new[] { x.row.Outcomes, x.row.Materials, x.row.Strategy, x.row.Assessment,
                x.row.Tool, x.row.Procedures }.All(value => value is not null && value.Length <= 2000)) &&
        Enumerable.Range(0, sessions).All(session => rows.Skip(session * 5).Take(5).Sum(row => row.Minutes) == duration);

    public static bool ValidFollowUps(IReadOnlyList<LessonFollowUpRow> rows) =>
        rows.Count == 5 && rows.All(row => row is not null &&
            new[] { row.Date, row.Section, row.Period, row.Achieved, row.Homework }
                .All(value => value is not null && value.Length <= 1000));
}
