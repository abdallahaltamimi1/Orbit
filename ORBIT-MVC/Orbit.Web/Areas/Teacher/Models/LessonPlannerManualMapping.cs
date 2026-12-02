using System.Text.Json;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.Teacher.Models.TeacherLearning;

public static class LessonPlannerManualMapping
{
    public static LessonPlanInput Read(LessonPlan row, LessonPlanInput input)
    {
        ReadFields(row.UnitTitle, row.Curriculum, row.FromDate, row.ToDate, row.Equipment,
            row.StudentNeeds, row.PriorLearning, row.VerticalIntegration, row.HorizontalIntegration,
            row.ReflectionSatisfied, row.ReflectionChallenges, row.ReflectionImprovements,
            row.StrategyCode, row.SessionCount, row.StageRowsJson, row.FollowUpsJson, input);
        return input;
    }

    public static LessonPlanInput Read(LessonPlanTemplate row, LessonPlanInput input)
    {
        ReadFields(row.UnitTitle, row.Curriculum, row.FromDate, row.ToDate, row.Equipment,
            row.StudentNeeds, row.PriorLearning, row.VerticalIntegration, row.HorizontalIntegration,
            row.ReflectionSatisfied, row.ReflectionChallenges, row.ReflectionImprovements,
            row.StrategyCode, row.SessionCount, row.StageRowsJson, row.FollowUpsJson, input);
        return input;
    }

    public static LessonPlanInput New(LessonPlanInput input)
    {
        input.StageRows = LessonPlannerManual.DefaultRows(input.DurationMinutes, input.StrategyCode, input.Materials);
        input.FollowUps = LessonPlannerManual.ReadFollowUps(null);
        return input;
    }

    private static void ReadFields(string? unit, string? curriculum, DateOnly? from, DateOnly? to,
        string? equipment, string? needs, string? prior, string? vertical, string? horizontal,
        string? satisfied, string? challenges, string? improvements, string? strategy,
        int sessions, string? stages, string? followUps, LessonPlanInput input)
    {
        input.UnitTitle = unit; input.Curriculum = curriculum; input.FromDate = from; input.ToDate = to;
        input.Equipment = equipment; input.StudentNeeds = needs; input.PriorLearning = prior;
        input.VerticalIntegration = vertical; input.HorizontalIntegration = horizontal;
        input.ReflectionSatisfied = satisfied; input.ReflectionChallenges = challenges;
        input.ReflectionImprovements = improvements; input.StrategyCode = strategy ?? "cooperative";
        input.SessionCount = sessions is >= 1 and <= 4 ? sessions : 1;
        input.StageRows = LessonPlannerManual.ReadRows(stages, input.DurationMinutes, input.StrategyCode, input.Materials);
        input.FollowUps = LessonPlannerManual.ReadFollowUps(followUps);
    }

    public static void Write(LessonPlanInput input, LessonPlan row)
    {
        row.UnitTitle = Clean(input.UnitTitle); row.Curriculum = Clean(input.Curriculum);
        row.FromDate = input.FromDate; row.ToDate = input.ToDate;
        row.Equipment = Clean(input.Equipment); row.StudentNeeds = Clean(input.StudentNeeds);
        row.PriorLearning = Clean(input.PriorLearning);
        row.VerticalIntegration = Clean(input.VerticalIntegration);
        row.HorizontalIntegration = Clean(input.HorizontalIntegration);
        row.ReflectionSatisfied = Clean(input.ReflectionSatisfied);
        row.ReflectionChallenges = Clean(input.ReflectionChallenges);
        row.ReflectionImprovements = Clean(input.ReflectionImprovements);
        row.StrategyCode = input.StrategyCode; row.SessionCount = input.SessionCount;
        row.StageRowsJson = JsonSerializer.Serialize(input.StageRows);
        row.FollowUpsJson = JsonSerializer.Serialize(input.FollowUps);
    }

    public static void Write(LessonPlanInput input, LessonPlanTemplate row)
    {
        row.UnitTitle = Clean(input.UnitTitle); row.Curriculum = Clean(input.Curriculum);
        row.FromDate = input.FromDate; row.ToDate = input.ToDate;
        row.Equipment = Clean(input.Equipment); row.StudentNeeds = Clean(input.StudentNeeds);
        row.PriorLearning = Clean(input.PriorLearning);
        row.VerticalIntegration = Clean(input.VerticalIntegration);
        row.HorizontalIntegration = Clean(input.HorizontalIntegration);
        row.ReflectionSatisfied = Clean(input.ReflectionSatisfied);
        row.ReflectionChallenges = Clean(input.ReflectionChallenges);
        row.ReflectionImprovements = Clean(input.ReflectionImprovements);
        row.StrategyCode = input.StrategyCode; row.SessionCount = input.SessionCount;
        row.StageRowsJson = JsonSerializer.Serialize(input.StageRows);
        row.FollowUpsJson = JsonSerializer.Serialize(input.FollowUps);
    }

    public static void Copy(LessonPlan source, LessonPlan target)
    {
        var input = Read(source, new LessonPlanInput { DurationMinutes = source.DurationMinutes,
            Materials = source.Materials });
        input.StageRows = input.StageRows.Take(input.SessionCount * 5).ToList();
        Write(input, target);
    }

    public static LessonPlanManualPreview Preview(LessonPlan row, bool owner) => new(
        row.UnitTitle, row.Curriculum, row.FromDate, row.ToDate, row.Equipment,
        owner ? row.StudentNeeds : null, row.PriorLearning, row.VerticalIntegration, row.HorizontalIntegration,
        owner ? row.ReflectionSatisfied : null, owner ? row.ReflectionChallenges : null,
        owner ? row.ReflectionImprovements : null, row.SessionCount is >= 1 and <= 4 ? row.SessionCount : 1,
        LessonPlannerManual.ReadRows(row.StageRowsJson, row.DurationMinutes, row.StrategyCode, row.Materials)
            .Take((row.SessionCount is >= 1 and <= 4 ? row.SessionCount : 1) * 5).ToArray(),
        owner ? LessonPlannerManual.ReadFollowUps(row.FollowUpsJson) : []);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
