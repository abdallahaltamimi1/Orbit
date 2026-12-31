using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Orbit.Web.Ai.TeacherStudio;

namespace Orbit.Web.Data;

/// <summary>A question as a student sees it: no answer, no explanation and no source.</summary>
public sealed record StudentQuestion(string Id, string Type, string Prompt, IReadOnlyList<string> Options);

/// <summary>How one answer compares with the key. Correct is null for a written answer: only the teacher marks those.</summary>
public sealed record MarkedAnswer(TeacherQuestion Question, string Answer, bool? Correct);

/// <summary>
/// The questions of an assignment or a video. They use the same question type as the teacher's lessons, so a question can be taken from a lesson
/// as it is. Everything students receive goes through <see cref="ForStudents"/>.
/// </summary>
public static class AssignmentQuestions
{
    public const int MaxWritten = 2000;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    public static List<TeacherQuestion> Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<TeacherQuestion>>(json, Json) ?? []; }
        catch (JsonException) { return []; }
    }

    /// <summary>
    /// The questions a teacher's form sent, cleaned and checked. Null when one of them is not complete. The teacher sent them, so they count as the
    /// teacher's own; ids are kept only when they are well formed and unique, because answers are stored by id.
    /// </summary>
    public static List<TeacherQuestion>? FromForm(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        List<TeacherQuestion>? sent;
        try { sent = JsonSerializer.Deserialize<List<TeacherQuestion>>(json, Json); }
        catch (JsonException) { return null; }
        if (sent is null || sent.Count > TeacherAssessment.MaxQuestions) return null;
        var ids = new HashSet<string>();
        var result = new List<TeacherQuestion>();
        foreach (var question in sent)
        {
            if (question is null) return null;
            var id = question.Id is { Length: >= 1 and <= 32 } given && given.All(char.IsAsciiLetterOrDigit) && ids.Add(given) ? given : NewId(ids);
            var clean = new TeacherQuestion(id, question.Type ?? "", (question.Prompt ?? "").Trim(),
                (question.Options ?? []).Select(option => (option ?? "").Trim()).ToList(), (question.Answer ?? "").Trim(),
                string.IsNullOrWhiteSpace(question.Explanation) ? null : question.Explanation.Trim(), Check: QuestionCheck.Teacher);
            if (!TeacherAssessment.Valid(clean)) return null;
            result.Add(clean);
        }
        return result;
    }

    private static string NewId(HashSet<string> taken)
    {
        while (true)
        {
            var id = Guid.NewGuid().ToString("N")[..12];
            if (taken.Add(id)) return id;
        }
    }

    public static string Write(IReadOnlyList<TeacherQuestion> questions) => JsonSerializer.Serialize(questions, Json);

    public static IReadOnlyList<StudentQuestion> ForStudents(IReadOnlyList<TeacherQuestion> questions) =>
        questions.Select(q => new StudentQuestion(q.Id, q.Type, q.Prompt, q.Options)).ToList();

    public static Dictionary<string, string> ReadAnswers(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(json, Json) ?? []; }
        catch (JsonException) { return []; }
    }

    /// <summary>
    /// The student's answers that belong to these questions, or null when one is impossible (an option that does not exist, or a text that is too long).
    /// A question without an answer is left out.
    /// </summary>
    public static Dictionary<string, string>? AcceptAnswers(IReadOnlyList<TeacherQuestion> questions, IReadOnlyDictionary<string, string?> sent)
    {
        var accepted = new Dictionary<string, string>();
        foreach (var question in questions)
        {
            var answer = sent.GetValueOrDefault(question.Id)?.Trim();
            if (string.IsNullOrEmpty(answer)) continue;
            var possible = question.Type switch
            {
                "mcq" => int.TryParse(answer, out var number) && number >= 1 && number <= question.Options.Count,
                "tf" => answer is "true" or "false",
                _ => answer.Length <= MaxWritten
            };
            if (!possible) return null;
            accepted[question.Id] = answer;
        }
        return accepted;
    }

    public static string WriteAnswers(IReadOnlyDictionary<string, string> answers) => JsonSerializer.Serialize(answers, Json);

    /// <summary>Compares the answers with the key. A question that was not answered is wrong, unless it is a written one.</summary>
    public static IReadOnlyList<MarkedAnswer> Mark(IReadOnlyList<TeacherQuestion> questions, IReadOnlyDictionary<string, string> answers) =>
        questions.Select(q => new MarkedAnswer(q, answers.GetValueOrDefault(q.Id, ""), q.Type == "short" ? null : answers.GetValueOrDefault(q.Id) == q.Answer)).ToList();

    /// <summary>The answer in words, for example "B) Force".</summary>
    public static string AnswerInWords(TeacherQuestion question, string answer, bool arabic) =>
        answer.Length == 0 ? "" : TeacherAssessment.AnswerText(question with { Answer = answer }, arabic);

    /// <summary>The name of the question's type, as a key of TeacherPagesResource. A written question whose model answer is only a number is a numerical one.</summary>
    public static string TypeName(TeacherQuestion question) => question.Type switch
    {
        "mcq" => "Q.Mcq",
        "tf" => "Q.Tf",
        _ => IsNumber(question.Answer) ? "Q.Number" : "Q.Short"
    };

    // char.IsDigit also knows the Arabic digits, for example "٩٫٨".
    private static bool IsNumber(string answer) =>
        answer.Any(char.IsDigit) && answer.Trim().All(letter => char.IsDigit(letter) || "+-−.,٫٬".Contains(letter));

    /// <summary>
    /// The marks of one question. Only the assignment has a maximum score, so every question counts the same. The marking page suggests a score the same way.
    /// </summary>
    public static decimal ShareOf(decimal maximumScore, int questions) => questions == 0 ? 0 : Math.Round(maximumScore / questions, 2);

    /// <summary>What the student wrote in their own words: null when the stored text is only the summary <see cref="SubmissionText"/> made of the answers.</summary>
    public static string? OwnText(string stored, IReadOnlyList<TeacherQuestion> questions, IReadOnlyDictionary<string, string> answers, bool hasFiles) =>
        new[] { true, false }.Any(arabic => stored == SubmissionText(null, questions, answers, hasFiles, arabic) || stored == SubmissionText(null, [], answers, true, arabic)) ? null : stored;

    /// <summary>
    /// The text stored with a submission. The submissions table requires one, and reports read it, so it holds the student's own words first and then
    /// the answers in words. It never holds the key.
    /// </summary>
    public static string SubmissionText(string? text, IReadOnlyList<TeacherQuestion> questions, IReadOnlyDictionary<string, string> answers, bool hasFiles, bool arabic)
    {
        if (!string.IsNullOrWhiteSpace(text)) return text.Trim();
        var summary = new StringBuilder();
        for (var i = 0; i < questions.Count; i++)
            if (answers.TryGetValue(questions[i].Id, out var answer))
                summary.Append(i + 1).Append(". ").AppendLine(AnswerInWords(questions[i], answer, arabic));
        var result = summary.ToString().Trim();
        if (result.Length == 0 && hasFiles) result = arabic ? "سُلّم الواجب كملفات مرفقة." : "Submitted as attached files.";
        return result.Length <= 8000 ? result : result[..8000];
    }
}
