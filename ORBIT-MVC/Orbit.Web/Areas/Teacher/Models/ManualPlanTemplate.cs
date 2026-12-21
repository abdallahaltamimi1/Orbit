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
        string Label(int session) => sessions == 1 ? "" : (arabic ? $"الحصة {session}: " : $"Session {session}: ");
        string Join(IEnumerable<string> parts) => string.Join("\n", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()));
        string Teacher(params string[] stages) => Join(rows.Where(r => stages.Contains(r.Stage)).Select(r =>
            Label(r.Session) + Join([r.Strategy, Prefix(arabic ? "المواد: " : "Materials: ", r.Materials), Prefix(arabic ? "الأداة: " : "Tool: ", r.Tool),
                Prefix(arabic ? "التقويم: " : "Assessment: ", r.Assessment)]).Replace("\n", " · ")).Where(t => t.Length > Label(1).Length || sessions == 1));
        string Learner(params string[] stages) => Join(rows.Where(r => stages.Contains(r.Stage) && !string.IsNullOrWhiteSpace(r.Outcomes))
            .Select(r => Label(r.Session) + r.Outcomes.Trim()));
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

    private static string Prefix(string label, string? text) => string.IsNullOrWhiteSpace(text) ? "" : label + text.Trim();
    private static string Fallback(string value, string? fallback) => string.IsNullOrWhiteSpace(value) ? (fallback ?? "").Trim() : value;
}
