using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Orbit.Ai.Rag;

namespace Orbit.Web.Ai.TeacherStudio.Planning;

/// <summary>One objective of the lesson, the phases that practise it and the questions that check it. Matched by shared words, so an empty list is a hint to look, not a proof.</summary>
/// <param name="Skill">What the objective asks for: a name of <see cref="Orbit.Ai.Lessons.LearningSkill"/>, Unknown when its verb does not say it.</param>
/// <param name="Assessed">Whether one of the questions measures that skill. False with questions: they only ask for something simpler.</param>
public sealed record ObjectiveAlignment(string Objective, IReadOnlyList<int> Phases, IReadOnlyList<string> Questions, string Skill = "Unknown", bool Assessed = false);

/// <summary>
/// Fills the fields of the official preparation from a saved lesson. No model is called: every sentence comes from the verified lesson or its
/// teaching plan, so the preparation cannot contradict the lesson.
/// </summary>
public static class PreparationFromLesson
{
    private static readonly string[] Durations = TeacherStudioParser.PrepareDurationKeys;

    /// <param name="lesson">The teacher's view of the canonical lesson; the lesson must have a teaching plan.</param>
    public static IReadOnlyList<TeacherStudioSection> Build(Model.LessonDocument lesson)
    {
        var (plan, arabic, assessment) = (lesson.Lesson.Plan ?? throw new ArgumentException("The official preparation needs a teaching plan.", nameof(lesson)), lesson.Arabic, lesson.Assessment);
        string Point(string ar, string en, string text) => $"- {(arabic ? ar : en)}: {TeacherStudioService.WithoutMarkers(text)}";
        string Actions(string stage, Func<LessonPhase, string> action)
        {
            var phases = plan.Phases.Where(x => x.Stage == stage).ToList();
            return string.Join('\n', phases.Select(x => "- " + (phases.Count > 1 ? x.Name + ": " : "") + TeacherStudioService.WithoutMarkers(action(x))));
        }
        // The preparation names the practical activity in the stage where the students do it, and says when it is not from the textbook.
        string Practical(bool here) => here && lesson.Teaching.Investigation is { } work
            ? "\n" + Point("النشاط العملي", "Practical activity", work.Question + (work.Suggested ? arabic ? " (نشاط مقترح)" : " (suggested activity)" : arabic ? " (من الكتاب)" : " (from the textbook)")) : "";
        var resources = string.Join(arabic ? "؛ " : "; ", lesson.Text(LessonPlanText.Resources).Split('\n').Select(x => x.Trim().TrimStart('-', ' ')).Where(x => x.Length > 0));
        var fields = new Dictionary<string, string>
        {
            ["Outcomes"] = lesson.Text("Objectives"),
            // The form has a small box for prior learning, so it gets the first two whole lines of the introduction.
            ["PriorKnowledge"] = string.Join('\n', lesson.Text("Introduction").Split('\n').Where(x => x.Trim().Length > 0).Take(2)),
            ["EngagementTeacher"] = Actions("Engagement", x => x.Teacher) + "\n" + Point("الوسائل", "Resources", resources),
            ["ExplanationTeacher"] = Point("الاستراتيجية", "Strategy", string.Join(arabic ? "، " : ", ", plan.StrategyNames(arabic))) + "\n" +
                                     Actions("Explanation", x => x.Teacher) + Practical(plan.InvestigatesFirst) + "\n" + lesson.Text(LessonPlanText.Differentiation),
            ["ElaborationTeacher"] = Actions("Elaboration", x => x.Teacher) + Practical(!plan.InvestigatesFirst),
            ["ClosingTeacher"] = Actions("Closing", x => x.Teacher) + (plan.Check.Length > 0 ? "\n" + Point("التحقق من الفهم", "Checking understanding", plan.Check) : "") +
                                 (assessment.Questions.Count == 0 ? "" : "\n" + AssessmentLine(assessment, arabic))
        };
        foreach (var stage in LessonTeachingPlan.Stages)
        {
            fields[stage + "Learner"] = Actions(stage, x => x.Students);
            fields[stage + "Duration"] = plan.Phases.Where(x => x.Stage == stage).Sum(x => x.Minutes).ToString();
        }
        var headings = arabic ? TeacherStudioParser.PrepareHeadingsArabic : TeacherStudioParser.PrepareHeadings;
        return TeacherStudioParser.PrepareAiKeys.Select((key, i) => new TeacherStudioSection(key, headings[i], fields[key]))
            .Concat(Durations.Select(key => new TeacherStudioSection(key, key, fields[key])))
            // The reflection describes a lesson that was taught, so only the teacher writes it.
            .Append(new TeacherStudioSection("Reflection", "Reflection", "")).ToList();
    }

    /// <summary>
    /// One line in the closing stage: how many confirmed questions check which objectives. When there are none the official form says nothing, and the
    /// teacher is warned on the lesson page (AssessmentMissing).
    /// </summary>
    private static string AssessmentLine(TeacherAssessment assessment, bool arabic)
    {
        var count = assessment.Usable.Count;
        var objectives = assessment.Usable.Select(x => x.Objective).OfType<int>().Distinct().Order().ToList();
        var links = objectives.Count == 0 ? "" : arabic ? $"، للأهداف {string.Join("، ", objectives)}" : $", for objectives {string.Join(", ", objectives)}";
        return arabic ? $"- التقويم: أسئلة الدرس (العدد {count}){links}." : $"- Assessment: the lesson questions ({count}){links}.";
    }

    /// <summary>The objectives of a lesson, one per line of its section. A question's objective number is a position in this list.</summary>
    public static IReadOnlyList<string> Objectives(IReadOnlyList<TeacherStudioSection> lesson) => Lines(lesson, "Objectives");

    private static List<string> Lines(IReadOnlyList<TeacherStudioSection> lesson, string key) =>
        TeacherStudioService.WithoutMarkers(lesson.FirstOrDefault(x => x.Key == key)?.Body ?? "").Split('\n')
            .Select(x => ListMark.Replace(x, "").Trim()).Where(x => x.Length > 3).ToList();
    private static readonly System.Text.RegularExpressions.Regex ListMark = new(@"^\s*(?:[-*•–]+|\d{1,2}[.)])\s*");

    /// <summary>The numbers of the objectives that no question measures. A question that only asks to recall something does not measure "calculate" or "compare".</summary>
    public static IReadOnlyList<int> WithoutQuestion(IReadOnlyList<string> objectives, TeacherAssessment assessment) =>
        Enumerable.Range(1, objectives.Count).Where(x => !IsMeasured(objectives, x, assessment.Usable)).ToList();

    public static bool IsMeasured(IReadOnlyList<string> objectives, int number, IEnumerable<TeacherQuestion> usable) => usable.Any(q => q.Objective == number && q.Measures(objectives[number - 1]));

    /// <summary>
    /// The open objectives a new question can still help: one that a question can measure, or one without any question. "Design an experiment" keeps its first
    /// supporting question and then waits for the teacher, because asking the model again could never close it.
    /// </summary>
    public static IReadOnlyList<int> ToAskFor(IReadOnlyList<string> objectives, IReadOnlyList<TeacherQuestion> usable) =>
        Enumerable.Range(1, objectives.Count).Where(x => !IsMeasured(objectives, x, usable) && (Orbit.Ai.Lessons.SkillRequirement.Of(objectives[x - 1]).Assessable || usable.All(q => q.Objective != x))).ToList();

    /// <summary>The objective whose own words appear most in a text, or null. Used only when the model did not say which objective it meant.</summary>
    public static int? ObjectiveOf(IReadOnlyList<string> objectives, string topic, string text)
    {
        var other = SourceSupport.ContentTerms(text);
        var best = objectives.Select((x, i) => (Number: i + 1, Shared: OwnWords(x, topic).Count(word => other.Any(y => SourceSupport.StemsMatch(y, word))))).OrderByDescending(x => x.Shared).FirstOrDefault();
        return best.Shared > 0 ? best.Number : null;
    }

    /// <summary>
    /// The objective a question belongs to. The model's own number is not trusted: a question that has none of the words of its objective, but words of another
    /// one, says nothing about the first. A question that shows the demanding skill of its objective stays, because a calculation often uses other words.
    /// </summary>
    public static int BelongsTo(IReadOnlyList<string> objectives, string topic, int claimed, StudentLearning.LearningQuestion question, IReadOnlyList<string> passages)
    {
        var answer = question.Kind == "MC" && int.TryParse(question.CorrectAnswer, out var right) ? question.Options.ElementAtOrDefault(right - 1) ?? "" : question.CorrectAnswer;
        var need = Orbit.Ai.Lessons.SkillRequirement.Of(objectives[claimed - 1]);
        if (need.Skill >= Orbit.Ai.Lessons.LearningSkill.Apply && need.MetBy(Orbit.Ai.Lessons.QuestionSkill.Of(question.Prompt, answer, passages))) return claimed;
        var text = question.Prompt + " " + string.Join(' ', question.Options) + " " + answer;
        return ObjectiveOf([objectives[claimed - 1]], topic, text) is null && ObjectiveOf(objectives, topic, text) is { } other ? other : claimed;
    }

    /// <summary>The words of an objective that are not only the topic's words (an objective made only of those keeps them).</summary>
    private static List<string> OwnWords(string objective, string topic)
    {
        var topicWords = SourceSupport.ContentTerms(topic);
        var words = SourceSupport.ContentTerms(objective).Where(x => !topicWords.Any(t => SourceSupport.StemsMatch(t, x))).ToList();
        return words.Count > 0 ? words : [.. SourceSupport.ContentTerms(objective)];
    }

    /// <summary>A fingerprint of a document's text, without the teacher's own reflection.</summary>
    public static string Fingerprint(IReadOnlyList<TeacherStudioSection> sections) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(sections.Where(x => x.Key != "Reflection")
            .OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new[] { x.Key, x.Body.Replace("\r", "").Trim() })))));

    public static IReadOnlyList<ObjectiveAlignment> Alignment(IReadOnlyList<TeacherStudioSection> lesson, LessonTeachingPlan plan, string topic,
        TeacherAssessment? assessment = null)
    {
        bool Shares(string objective, string text)
        {
            var other = SourceSupport.ContentTerms(text);
            return OwnWords(objective, topic).Any(word => other.Any(x => SourceSupport.StemsMatch(x, word)));
        }
        // Confirmed questions carry their own link; the words are only compared for a lesson without them.
        var stored = assessment?.Usable is { Count: > 0 } confirmed ? confirmed : null;
        var questions = Lines(lesson, "Assessment");
        var objectives = Objectives(lesson);
        return objectives.Select((objective, at) => (Objective: objective, At: at, Questions: stored is not null
            ? stored.Where(x => x.Objective == at + 1).Select(x => x.Prompt).ToList() : questions.Where(x => Shares(objective, x)).ToList())).Select(x => new ObjectiveAlignment(x.Objective,
            plan.Phases.Select((x, i) => (Text: x.Teacher + " " + x.Students, Number: i + 1)).Where(y => Shares(x.Objective, y.Text)).Select(y => y.Number).ToList(), x.Questions, Orbit.Ai.Lessons.SkillRequirement.Of(x.Objective).Skill.ToString(),
            stored is not null ? IsMeasured(objectives, x.At + 1, stored) : x.Questions.Count > 0)).ToList();
    }
}
