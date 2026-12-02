namespace Orbit.Web.Data;

public sealed record LessonWorksheetAssignmentDraft(string Title, string Instructions)
{
    public static LessonWorksheetAssignmentDraft? FromPlan(LessonPlan plan)
    {
        if (string.IsNullOrWhiteSpace(plan.Worksheet)) return null;
        const string prefix = "ورقة عمل: ";
        var title = prefix + plan.Topic.Trim();
        return new(title[..Math.Min(title.Length, 160)], plan.Worksheet.Trim());
    }
}
