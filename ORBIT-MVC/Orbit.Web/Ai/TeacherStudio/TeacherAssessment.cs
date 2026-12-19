using System.Text;
using System.Text.Json;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>One teacher-editable question. Type is "mcq" (2 to 4 options, Answer = the 1-based number of the correct option),
/// "tf" (Answer = "true" or "false") or "short" (Answer = the expected answer text). Source is the title of the source a generated question came from.</summary>
public sealed record TeacherQuestion(string Id, string Type, string Prompt, List<string> Options, string Answer, string? Explanation = null, string? Source = null);

/// <summary>One learning activity: a short title, the minutes it takes and its steps (plain text, one step per line).</summary>
public sealed record TeacherActivity(string Id, string Title, int Minutes, string Steps);

/// <summary>
/// The questions (with their answer key) and the learning activities stored with a teacher's draft (TeacherAiDraft.AssessmentJson).
/// The answer key and explanations exist only here and in the teacher's own lesson plan (LessonPlan.AnswerKey); everything produced for
/// students (<see cref="StudentWorksheet"/>, the shared lesson, the assignment instructions) is built without them.
/// </summary>
public sealed class TeacherAssessment
{
    public const int MaxQuestions = 30, MaxActivities = 10, MaxPrompt = 500, MaxOption = 200, MaxAnswer = 300, MaxExplanation = 500,
        MaxTitle = 160, MaxSteps = 1500, MaxText = 8000;
    public static readonly string[] Types = ["mcq", "tf", "short"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public List<TeacherQuestion> Questions { get; set; } = [];
    public List<TeacherActivity> Activities { get; set; } = [];

    public bool IsEmpty => Questions.Count == 0 && Activities.Count == 0;

    public static TeacherAssessment Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try { return JsonSerializer.Deserialize<TeacherAssessment>(json, Json) ?? new(); }
        catch (JsonException) { return new(); }
    }

    public string Write() => JsonSerializer.Serialize(this, Json);

    /// <summary>A question the server can store: known type, bounded text, a well-formed answer for its type.</summary>
    public static bool Valid(TeacherQuestion q)
    {
        if (!Types.Contains(q.Type) || string.IsNullOrWhiteSpace(q.Prompt) || q.Prompt.Length > MaxPrompt ||
            (q.Explanation?.Length ?? 0) > MaxExplanation || string.IsNullOrWhiteSpace(q.Answer) || q.Answer.Length > MaxAnswer) return false;
        return q.Type switch
        {
            "mcq" => q.Options.Count is >= 2 and <= 4 && q.Options.All(o => !string.IsNullOrWhiteSpace(o) && o.Length <= MaxOption) &&
                     q.Options.Select(o => o.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() == q.Options.Count &&
                     int.TryParse(q.Answer, out var n) && n >= 1 && n <= q.Options.Count,
            "tf" => q.Options.Count == 0 && q.Answer is "true" or "false",
            _ => q.Options.Count == 0
        };
    }

    public static bool Valid(TeacherActivity a) =>
        !string.IsNullOrWhiteSpace(a.Title) && a.Title.Length <= MaxTitle && a.Minutes is >= 1 and <= 240 &&
        !string.IsNullOrWhiteSpace(a.Steps) && a.Steps.Length <= MaxSteps;

    public bool Valid() => Questions.Count <= MaxQuestions && Activities.Count <= MaxActivities &&
        Questions.All(Valid) && Activities.All(Valid) &&
        Questions.Select(q => q.Id).Concat(Activities.Select(a => a.Id)).Distinct().Count() == Questions.Count + Activities.Count;

    private static string Letter(int index, bool arabic) => arabic ? "أبجد"[index].ToString() : ((char)('A' + index)).ToString();

    /// <summary>The worksheet students receive: the questions (options included) and the activities, never an answer or explanation.</summary>
    public string StudentWorksheet(bool arabic, bool includeActivities = true)
    {
        var text = new StringBuilder();
        for (var i = 0; i < Questions.Count; i++)
        {
            var q = Questions[i];
            var tag = q.Type == "tf" ? (arabic ? " (صح أم خطأ)" : " (True or false)") : "";
            text.Append(i + 1).Append(". ").Append(q.Prompt.Trim()).AppendLine(tag);
            if (q.Type == "mcq")
                for (var o = 0; o < q.Options.Count; o++) text.Append("   ").Append(Letter(o, arabic)).Append(") ").AppendLine(q.Options[o].Trim());
            if (q.Type == "short") text.AppendLine("   ________________________");
            text.AppendLine();
        }
        if (includeActivities && Activities.Count > 0)
        {
            text.AppendLine(arabic ? "أنشطة التعلم" : "Learning activities");
            foreach (var a in Activities)
            {
                text.Append("- ").Append(a.Title.Trim()).Append(" (").Append(a.Minutes).AppendLine(arabic ? " دقيقة)" : " min)");
                foreach (var step in a.Steps.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    text.Append("  • ").AppendLine(step);
            }
        }
        return text.ToString().Trim();
    }

    /// <summary>The teacher-only answer key: each question's correct answer and, when present, its explanation.</summary>
    public string AnswerKey(bool arabic)
    {
        var text = new StringBuilder();
        for (var i = 0; i < Questions.Count; i++)
        {
            var q = Questions[i];
            var answer = q.Type switch
            {
                "mcq" when int.TryParse(q.Answer, out var n) && n >= 1 && n <= q.Options.Count => $"{Letter(n - 1, arabic)}) {q.Options[n - 1].Trim()}",
                "tf" => q.Answer == "true" ? (arabic ? "صح" : "True") : (arabic ? "خطأ" : "False"),
                _ => q.Answer.Trim()
            };
            text.Append(i + 1).Append(". ").AppendLine(answer);
            if (!string.IsNullOrWhiteSpace(q.Explanation)) text.Append("   ").AppendLine(q.Explanation.Trim());
        }
        return text.ToString().Trim();
    }
}
