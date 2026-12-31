using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>One teacher-editable question. Type is "mcq" (2 to 4 options, Answer = the 1-based number of the correct option),
/// "tf" (Answer = "true" or "false") or "short" (Answer = the expected answer text). Source is the title of the source a generated question came from.
/// Objective is the number of the lesson objective it checks (1 = the first line of the Objectives section), when known.
/// Check says how the key was confirmed (<see cref="QuestionCheck"/>); it is null for questions saved before it was recorded. CheckReason is the code of an open doubt.
/// Shows is the skill the question makes the student use (a name of <see cref="Orbit.Ai.Lessons.LearningSkill"/>), found by ORBIT in the question itself. Null for
/// questions saved before it was recorded.</summary>
public sealed record TeacherQuestion(string Id, string Type, string Prompt, List<string> Options, string Answer, string? Explanation = null, string? Source = null,
    int? Objective = null, string? Check = null, string? CheckReason = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Shows = null)
{
    /// <summary>
    /// Whether the question measures what an objective asks for. A question the teacher wrote or accepted is the teacher's own judgement, and an older one
    /// without a recorded skill counts as it did when it was saved.
    /// </summary>
    public bool Measures(string objective) =>
        Check == QuestionCheck.Teacher || !Enum.TryParse<Orbit.Ai.Lessons.LearningSkill>(Shows, out var shown) || Orbit.Ai.Lessons.SkillRequirement.Of(objective).MetBy(shown);
}

/// <summary>One learning activity: a short title, the minutes it takes and its steps (plain text, one step per line).</summary>
public sealed record TeacherActivity(string Id, string Title, int Minutes, string Steps);

/// <summary>
/// The teacher approved the content of a lesson. Hash is the fingerprint of exactly that content (<see cref="TeacherStudioService.ContentHash"/>), so any later
/// change takes the approval back by itself: nothing has to remember to clear it.
/// </summary>
public sealed record ContentApproval(string Hash, DateTimeOffset At);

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
    // Letters of every language are stored as they are: escaped, an Arabic letter takes six characters of the column's limit.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    public List<TeacherQuestion> Questions { get; set; } = [];
    public List<TeacherActivity> Activities { get; set; } = [];
    /// <summary>The lesson's teaching plan (null for lessons made before plans existed, and for preparations). It is teacher-only, like the answer key.</summary>
    public Planning.LessonTeachingPlan? Plan { get; set; }

    /// <summary>The open points of the lesson's own text (null for lessons made before they were recorded). Teacher-only, like the answer key.</summary>
    public LessonVerification? Verification { get; set; }

    /// <summary>
    /// The canonical lesson as stored (null for lessons saved before it existed, and for preparations). It is kept as raw JSON and read by
    /// <see cref="Model.LessonRevision.Of"/>, so a lesson model that cannot be read never costs the questions or the plan.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public JsonElement? Lesson { get; set; }

    /// <summary>True from the moment a new lesson is saved until its questions were written, so an interrupted job knows what is still to do. Absent in older lessons.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool QuestionsPending { get; set; }

    /// <summary>The models that wrote this lesson, as the provider reported them. Absent in lessons made before it was recorded.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? Models { get; set; }

    /// <summary>The lesson was written from its title and objectives, without a textbook (<see cref="TeacherStudio.General.GeneralLesson"/>). Only the server sets it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool General { get; set; }

    /// <summary>The teacher saved text of this lesson. Its lines are then read exactly as they were saved, and no automatic cleaning drops one of them.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Edited { get; set; }

    /// <summary>The parts the teacher leaves out of the documents (<see cref="Content.LessonParts"/>). They stay in the lesson. Null for none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? Hidden { get; set; }

    /// <summary>Where the school's material behind this lesson and ORBIT's curriculum say different things. Teacher-only. Null when nothing was found.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<Materials.SourceDifference>? Differences { get; set; }

    /// <summary>The teacher's approval of the content. Null until it is given for the first time.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ContentApproval? Approval { get; set; }

    /// <summary>The questions documents and counts use: all but those whose key still waits for the teacher.</summary>
    [JsonIgnore] public IReadOnlyList<TeacherQuestion> Usable => Questions.Where(x => x.Check != QuestionCheck.Review).ToList();

    /// <summary>
    /// Whether a question may be sent to students: its key was confirmed by the current rules, or a teacher wrote or accepted it. A generated question of
    /// an older lesson has no recorded check, so the teacher accepts it once before it is sent.
    /// </summary>
    public static bool MayReachStudents(TeacherQuestion q) => q.Check is QuestionCheck.Confirmed or QuestionCheck.Teacher || (q.Check is null && q.Source is null);

    /// <summary>The set without questions that wait for the teacher.</summary>
    public TeacherAssessment Confirmed() => new() { Questions = [.. Usable], Activities = Activities, Plan = Plan, Verification = Verification };

    /// <summary>The set that may be sent to students: no unconfirmed question, and no activity that repeats a doubted line of the lesson.</summary>
    public TeacherAssessment ForStudents() => new()
    {
        Questions = Questions.Where(MayReachStudents).ToList(), Plan = Plan, Verification = Verification,
        Activities = Activities.Where(x => Verification is null || Verification.Open([x.Title, x.Steps]).Count == 0).ToList()
    };

    /// <summary>No questions and no activities. A plan does not count: it is not part of a worksheet.</summary>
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
    /// <param name="showObjectives">Names the objective each question checks, in the words of the lesson's Assessment section.</param>
    public string StudentWorksheet(bool arabic, bool includeActivities = true, bool showObjectives = false)
    {
        var text = new StringBuilder();
        for (var i = 0; i < Questions.Count; i++)
        {
            var q = Questions[i];
            var tag = q.Type == "tf" ? (arabic ? " (صح أم خطأ)" : " (True or false)") : "";
            text.Append(i + 1).Append(". ").Append(q.Prompt.Trim()).Append(tag).AppendLine(showObjectives ? ObjectiveTag(q, arabic) : "");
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

    /// <summary>The Assessment section of a lesson: its questions and options with the objective each one checks, never an answer.</summary>
    public string LessonSection(bool arabic, int maxLength)
    {
        var text = new StringBuilder();
        for (var i = 0; i < Questions.Count; i++)
        {
            var q = Questions[i];
            var line = $"{i + 1}. {q.Prompt.Trim()}" + (q.Type == "tf" ? (arabic ? " (صح أم خطأ)" : " (True or false)") : "") +
                ObjectiveTag(q, arabic) + "\n" +
                (q.Type == "mcq" ? "   " + string.Join("   ", OptionLines(q, arabic)) + "\n" : "");
            if (text.Length + line.Length > maxLength) break;
            text.Append(line);
        }
        return text.ToString().Trim();
    }

    private static string ObjectiveTag(TeacherQuestion q, bool arabic) => q.Objective is { } objective ? arabic ? $" [الهدف {objective}]" : $" [Objective {objective}]" : "";

    /// <summary>"أ) ..." or "A) ..." for each option of a question.</summary>
    public static IReadOnlyList<string> OptionLines(TeacherQuestion q, bool arabic) => q.Options.Select((option, i) => $"{Letter(i, arabic)}) {option.Trim()}").ToList();

    /// <summary>The correct answer of one question in words, for the teacher.</summary>
    public static string AnswerText(TeacherQuestion q, bool arabic) => q.Type switch
    {
        "mcq" when int.TryParse(q.Answer, out var n) && n >= 1 && n <= q.Options.Count => $"{Letter(n - 1, arabic)}) {q.Options[n - 1].Trim()}",
        "tf" => q.Answer == "true" ? (arabic ? "صح" : "True") : (arabic ? "خطأ" : "False"),
        _ => q.Answer.Trim()
    };

    /// <summary>The teacher-only answer key: each question's correct answer and, when present, its explanation.</summary>
    public string AnswerKey(bool arabic)
    {
        var text = new StringBuilder();
        for (var i = 0; i < Questions.Count; i++)
        {
            var q = Questions[i];
            text.Append(i + 1).Append(". ").AppendLine(AnswerText(q, arabic));
            if (!string.IsNullOrWhiteSpace(q.Explanation)) text.Append("   ").AppendLine(q.Explanation.Trim());
        }
        return text.ToString().Trim();
    }
}
