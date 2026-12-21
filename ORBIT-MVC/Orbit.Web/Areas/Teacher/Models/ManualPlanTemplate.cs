using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.Teacher.Models.TeacherLearning;

/// <summary>
/// Places a MANUAL Lesson Planner plan (no AI) into the official Ministry lesson-preparation form: the same Word template, the same
/// content-control tags and the same filling engine as an AI "Prepare" draft (<see cref="LessonPreparationTemplate"/>), so a teacher
/// gets the official file without generating anything. Only what the teacher wrote is printed: nothing is invented, and a field the
/// plan does not have stays empty.
///
/// The planner's five stages map onto the form's four official stages:
///   Preparation -> Engagement, Explanation -> Explanation, Student activity + Assessment -> Elaboration, Closure -> Closing.
/// In a stage row, "Strategy" (and the materials/tool) is what the teacher does; "Outcomes" is what the learners achieve.
/// A plan of several sessions prints each session's text with a session label.
/// </summary>
public static class ManualPlanTemplate
{
    public static Dictionary<string, string> Values(LessonPlan plan, LessonPlanInput input, string? teacherName, bool arabic)
    {
        var sessions = Math.Clamp(input.SessionCount, 1, 4);
        var rows = input.StageRows.Where(r => r.Session >= 1 && r.Session <= sessions).ToList();
        // One stage cell: each session's lines (strategy as its readable label, materials, tool, assessment), duplicates removed; when every
        // session says the same thing it is printed once, without session labels.
        string Cell(Func<LessonStageRow, IEnumerable<string>> lines, params string[] stages)
        {
            var bySession = Enumerable.Range(1, sessions).Select(session => rows.Where(r => r.Session == session && stages.Contains(r.Stage))
                .SelectMany(lines).Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).Distinct().ToList()).ToList();
            if (bySession.All(l => l.Count == 0)) return "";
            if (sessions == 1 || bySession.All(l => l.SequenceEqual(bySession[0]))) return string.Join("\n", bySession[0]);
            return string.Join("\n", bySession.Select((l, i) => l.Count == 0 ? "" : (arabic ? $"الحصة {i + 1}: " : $"Session {i + 1}: ") + string.Join(" · ", l))
                .Where(x => x.Length > 0));
        }
        string Join(IEnumerable<string> parts) => string.Join("\n", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()));
        string Teacher(params string[] stages) => Cell(r => [Prefix(arabic ? "الاستراتيجية: " : "Strategy: ", StrategyLabel(r.Strategy, arabic)),
            Prefix(arabic ? "المواد: " : "Materials: ", r.Materials), Prefix(arabic ? "الأداة: " : "Tool: ", r.Tool), Prefix(arabic ? "التقويم: " : "Assessment: ", r.Assessment)], stages);
        string Learner(params string[] stages) => Cell(r => [r.Outcomes], stages);
        string Minutes(params string[] stages) { var m = rows.Where(r => r.Session == 1 && stages.Contains(r.Stage)).Sum(r => r.Minutes); return m > 0 ? m.ToString() : ""; }

        var values = new Dictionary<string, string>
        {
            ["Topic"] = plan.Topic, ["Subject"] = plan.Subject, ["Grade"] = plan.GradeLevel, ["GradeSection"] = plan.GradeLevel,
            ["UnitTitle"] = input.UnitTitle ?? "", ["DurationMinutes"] = plan.DurationMinutes.ToString(), ["PeriodCount"] = sessions.ToString(),
            ["PeriodOrder"] = "", ["DeliveryDate"] = "", ["AttendanceSummary"] = "", ["TeacherName"] = TeacherNameLine.Clean(teacherName) ?? "",
            ["Outcomes"] = plan.Objectives, ["PriorKnowledge"] = input.PriorLearning ?? "",
            ["EngagementTeacher"] = Fallback(Teacher("Preparation"), ""), ["EngagementLearner"] = Learner("Preparation"),
            ["ExplanationTeacher"] = Fallback(Teacher("Explanation"), plan.Strategies), ["ExplanationLearner"] = Learner("Explanation"),
            ["ElaborationTeacher"] = Teacher("StudentActivity", "Assessment"), ["ElaborationLearner"] = Fallback(Learner("StudentActivity", "Assessment"), plan.Activities),
            ["ClosingTeacher"] = Teacher("Closure"), ["ClosingLearner"] = Learner("Closure"),
            ["EngagementDuration"] = Minutes("Preparation"), ["ExplanationDuration"] = Minutes("Explanation"),
            ["ElaborationDuration"] = Minutes("StudentActivity", "Assessment"), ["ClosingDuration"] = Minutes("Closure"),
            ["Reflection"] = Join([Prefix(arabic ? "أشعر بالرضا عن: " : "Satisfied with: ", input.ReflectionSatisfied),
                Prefix(arabic ? "تحديات واجهتني: " : "Challenges: ", input.ReflectionChallenges), Prefix(arabic ? "اقتراحات للتحسين: " : "Improvements: ", input.ReflectionImprovements)])
        };
        return values;
    }

    private static readonly Dictionary<string, (string Ar, string En)> Strategies = new()
    {
        ["cooperative"] = ("التعلم التعاوني", "Cooperative learning"), ["inquiry"] = ("التعلم بالاستقصاء", "Inquiry learning"),
        ["problems"] = ("حل المشكلات", "Problem solving"), ["direct"] = ("التدريس المباشر", "Direct instruction"),
        ["flipped"] = ("الصف المقلوب", "Flipped classroom")
    };

    /// <summary>A stage strategy saved as one of the planner's codes is printed as its label; the teacher's own text is printed as written.</summary>
    private static string StrategyLabel(string? strategy, bool arabic) =>
        strategy is { } code && Strategies.TryGetValue(code.Trim(), out var label) ? (arabic ? label.Ar : label.En) : strategy ?? "";

    private static string Prefix(string label, string? text) => string.IsNullOrWhiteSpace(text) ? "" : label + text.Trim();
    private static string Fallback(string value, string? fallback) => string.IsNullOrWhiteSpace(value) ? (fallback ?? "").Trim() : value;
}
