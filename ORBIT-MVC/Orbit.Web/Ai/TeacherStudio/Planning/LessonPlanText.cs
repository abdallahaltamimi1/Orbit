using System.Text;
using System.Text.RegularExpressions;

namespace Orbit.Web.Ai.TeacherStudio.Planning;

/// <summary>
/// The texts around a teaching plan: what the model is asked to write, how its answer is read into the phases, and how the plan is written
/// into the lesson's sections. The model writes labelled lines ("TeacherA: ..."); ORBIT writes phase names and minutes itself, so
/// the model can never change the time.
/// </summary>
public static partial class LessonPlanText
{
    public const string Activities = "Activities", Resources = "Resources", Differentiation = "Differentiation";

    [GeneratedRegex(@"(?m)^[\s>*#_\-•]*(?<label>Teacher|Students|Resources|Support|Extension|Check)[ \t]?(?<letter>[A-J])?\**[ \t]*[:：][ \t]*\**[ \t]*", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Label();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    // Words about the answer itself that a model sometimes adds after its last line ("Output: ..."), and everything after them.
    [GeneratedRegex(@"(?:(?<=\n)[ \t>*#_\-•]*|(?<=[.!?؟][ \t]*))\**(?:Output|Final answer|Note|Format|Response|Explanation)\**[ \t]*[:：][\s\S]*$", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OtherLabel();
    [GeneratedRegex(@"^(?:المرحلة|Phase)\s*\d+\s*[:：]\s*(?<name>.+?)\s*\((?<minutes>\d{1,3})\s*(?:min|دقيقة|دقائق)\)$", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PhaseLine();
    [GeneratedRegex(@"^\s*(?:[-*•–]|\d{1,2}[.)])\s+")] private static partial Regex ListMark();

    /// <summary>Whether a line starts with a label of the timed activities ("TeacherA:", "Resources:").</summary>
    internal static bool HasLabel(string line) => Label().IsMatch(line);

    private static string OneLine(string text) => Spaces().Replace(text.Replace("**", ""), " ").Trim();
    private static char Letter(int index) => (char)('A' + index);
    private static string Quoted(string text) => "\"" + text.Replace('"', '\'') + "\"";

    // ---- What the model is asked -------------------------------------------------------------------------------------------------------

    /// <summary>The request for a whole lesson. It starts with "CREATE lesson", so the engine keeps its seven numbered sections and its checks.</summary>
    public static string LessonRequest(TeacherStudioInput input, LessonTeachingPlan plan)
    {
        var text = new StringBuilder($"CREATE lesson: {input.Topic.Trim()}. Duration {input.DurationMinutes} minutes. ");
        if (input.LessonSource == "Custom" && !string.IsNullOrWhiteSpace(input.UnitTitle)) text.Append($"Unit (teacher's wording): {Quoted(input.UnitTitle)}. ");
        text.Append(input.LessonSource == "Custom"
            ? "This is a CUSTOM lesson title typed by the teacher, not an official curriculum lesson. Use only source passages that really cover this title, " +
              "and never present the lesson as aligned with the official curriculum. If the sources do not cover this title, answer with the no-answer marker. "
            : "Use the selected curriculum lesson and only the cited, authorized sources. ");
        text.Append("Do not invent facts, citations, standards or ministry requirements. Reuse the sources' own terms and wording. ");
        text.Append("Format: plain text without markdown; each section heading on its own line as a number and a name, for example '1. Objectives'. " +
                    "Objectives, Introduction, Formative assessment and Summary: at most four brief points each. ");
        text.Append("Objectives: 2 to 4 measurable objectives, one per line, each with an action verb. Every objective is practised in the activities and has its own question in Formative assessment. ");
        text.Append("Introduction: two or three facts the students already know for this topic, stated as facts. ");
        text.Append("Define a quantity by what it is, never as another quantity (work is not a force), and state a rule with the condition the source gives. ");
        text.Append("Section 3 (Concepts): ").Append(LessonTeachingText.ConceptsRequest);
        text.Append("Section 4 (Examples): ").Append(LessonTeachingText.ExamplesRequest);
        AppendComponents(text, input.Components);
        AppendPhases(text, plan, input.Language, "In section 5 (Activities)");
        if (TeacherLessonOptions.Wish(input) is { } wish) text.Append($"The teacher also asks (style and emphasis only; never go beyond the sources): {Quoted(wish)}");
        return text.ToString();
    }

    /// <summary>The request that rewrites only the activities of a saved lesson, for its current phases.</summary>
    public static string ActivitiesRequest(string topic, int duration, string language, LessonTeachingPlan plan, string objectives)
    {
        var text = new StringBuilder($"SECTION_ONLY for {topic}: rewrite the Activities section only. Duration: {duration} minutes. ");
        text.Append("Keep it grounded in the selected curriculum sources; at least one line states a fact from a source with its marker. ");
        var line = OneLine(TeacherStudioService.WithoutMarkers(objectives));
        text.Append("The lesson objectives are: ").Append(Quoted(line.Length > 700 ? line[..700] : line)).Append(". ");
        AppendPhases(text, plan, language, "In your answer");
        return text.ToString().Trim();
    }

    private static void AppendPhases(StringBuilder text, LessonTeachingPlan plan, string language, string where)
    {
        text.Append("Teaching strategies: ").Append(string.Join(", ", plan.StrategyNames(arabic: false))).Append(". The lesson has these phases: ");
        for (var i = 0; i < plan.Phases.Count; i++)
        {
            var phase = plan.Phases[i];
            text.Append(Letter(i)).Append(" = ").Append(phase.Name).Append(" (").Append(phase.Minutes).Append(" minutes); ");
        }
        text.Append(where).Append(" write only labelled lines. First these, each once, each on its own line: ");
        text.Append(string.Join(", ", plan.Phases.SelectMany((_, i) => new[] { $"Teacher{Letter(i)}:", $"Students{Letter(i)}:" })));
        text.Append(", Resources:, Support:, Extension:, Check:. Keep these labels in English and write the text after them in ")
            .Append(language == "ar" ? "Arabic" : "English").Append(". ");
        if (language == "ar") text.Append("Apart from these labels, symbols, formulas and units, write no English word. ");
        text.Append(plan.InvestigatesFirst
            ? "The students investigate before anything is explained: no line of a phase before or during the investigation states the rule, the definition or the answer; the explanation follows the students' own conclusion. "
            : plan.LeadStrategy == "direct" ? "The teacher explains and models the idea first; the students practise it only after that explanation. " : "");
        text.Append("TeacherA is what the teacher does in phase A and StudentsA what the students do in answer to it, about the content of this lesson and in the way of the strategy; " +
                    "each begins with the verb of that action (a fact alone is not an action), the two are never the same text, one or two short sentences, under 25 words. Do not repeat the phase names or minutes. ");
        text.Append("Resources: the materials this lesson needs, separated by semicolons");
        text.Append(string.IsNullOrWhiteSpace(plan.AvailableResources) ? ". " : $"; use only what is available: {Quoted(plan.AvailableResources)} and the textbook. ");
        text.Append("Support: one step for students who find it difficult. Extension: one step for advanced students, within the source content. " +
                    "Check: how the teacher checks understanding during the lesson. ");
        text.Append(LessonTeachingText.InvestigationRequest(plan));
    }

    private static void AppendComponents(StringBuilder text, IReadOnlyList<string> picked)
    {
        if (picked.Count == 0) return;
        if (picked.Contains("visuals")) text.Append("In Concepts add a line 'Illustrations:' that describes in words two pictures or diagrams the teacher can draw. ");
        if (picked.Contains("homework")) text.Append("End the Summary with a line 'Homework:' and two short tasks. ");
    }

    // ---- Reading the model's activities ------------------------------------------------------------------------------------------------

    /// <summary>The labelled lines of an Activities answer. A phase the model left out, or wrote too long, is simply missing here.</summary>
    public sealed record ModelActivities(IReadOnlyDictionary<int, string> Teacher, IReadOnlyDictionary<int, string> Students,
        string? Resources, string? Support, string? Extension, string? Check)
    {
        public bool HasPhases => Teacher.Count + Students.Count > 0;
    }

    public static ModelActivities Read(string body)
    {
        var teacher = new Dictionary<int, string>();
        var students = new Dictionary<int, string>();
        var others = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var labels = Label().Matches(body);
        for (var i = 0; i < labels.Count; i++)
        {
            var start = labels[i].Index + labels[i].Length;
            // A label has its text on its own line. An unlabelled line after it is not part of it, unless the label stands alone above a list.
            var lines = OtherLabel().Replace(body[start..(i + 1 < labels.Count ? labels[i + 1].Index : body.Length)], "").Split('\n', StringSplitOptions.TrimEntries);
            var value = OneLine(lines[0].Length > 0 ? lines[0] : string.Join(labels[i].Groups["label"].Value.Equals("Resources", StringComparison.OrdinalIgnoreCase) ? "; " : " ",
                lines.Where(x => x.Length > 0).Select(x => ListMark().Replace(x, ""))));
            if (LessonTeachingText.SaysMissing(value)) continue;
            // Never cut: a line that is too long is not used, and the general text of the strategy stays.
            if (value.Length is < 8 or > LessonTeachingPlan.MaxAction) continue;
            var name = labels[i].Groups["label"].Value;
            if (!name.Equals("Teacher", StringComparison.OrdinalIgnoreCase) && !name.Equals("Students", StringComparison.OrdinalIgnoreCase)) { others.TryAdd(name, value); continue; }
            if (!labels[i].Groups["letter"].Success) continue;
            var phase = char.ToUpperInvariant(labels[i].Groups["letter"].Value[0]) - 'A';
            (name.Equals("Teacher", StringComparison.OrdinalIgnoreCase) ? teacher : students).TryAdd(phase, value);
        }
        return new(teacher, students, others.GetValueOrDefault("Resources"), others.GetValueOrDefault("Support"), others.GetValueOrDefault("Extension"),
            others.GetValueOrDefault("Check") is { Length: <= LessonTeachingPlan.MaxCheck } check ? check : null);
    }

    /// <summary>
    /// Puts the model's activities into the phases. When it wrote plain activities without labels, they are kept in order as what the students
    /// do in the middle phases, so nothing verified is lost.
    /// </summary>
    /// <param name="facts">Lines of the lesson that state facts. A role that is only one of them, or the same text for both roles, says nobody's action, so the strategy's own wording stays.</param>
    public static void Fill(LessonTeachingPlan plan, string body, ModelActivities written, IReadOnlyList<string>? facts = null)
    {
        static string Letters(string text) => new(TeacherStudioService.WithoutMarkers(text).Where(char.IsLetterOrDigit).ToArray());
        var stated = (facts ?? []).Select(Letters).Where(x => x.Length > 10).ToHashSet();
        if (written.HasPhases)
            for (var i = 0; i < plan.Phases.Count; i++)
            {
                var teacher = written.Teacher.GetValueOrDefault(i);
                var students = written.Students.GetValueOrDefault(i);
                if (teacher is not null && students is not null && Letters(teacher) == Letters(students)) (teacher, students) = (null, null);
                if (teacher is not null && stated.Contains(Letters(teacher))) teacher = null;
                if (students is not null && stated.Contains(Letters(students))) students = null;
                if (teacher is null && students is null) continue;
                plan.Phases[i] = plan.Phases[i] with { Teacher = teacher ?? plan.Phases[i].Teacher, Students = students ?? plan.Phases[i].Students, General = teacher is null || students is null };
            }
        else FillPlainLines(plan, body);
        if (written.Check is not null) plan.Check = written.Check;
    }

    public static void FillPlainLines(LessonTeachingPlan plan, string body)
    {
        var lines = body.Split('\n').Select(line => OneLine(ListMark().Replace(line, ""))).Where(line => line.Length >= 8).ToList();
        var middle = Enumerable.Range(0, plan.Phases.Count).Where(i => plan.Phases[i].Stage is "Explanation" or "Elaboration").ToList();
        if (lines.Count == 0 || middle.Count == 0) return;
        foreach (var group in lines.Select((line, i) => (line, Phase: middle[i * middle.Count / Math.Max(lines.Count, middle.Count)])).GroupBy(x => x.Phase, x => x.line))
        {
            var text = string.Join(" ", group);
            if (text.Length <= LessonTeachingPlan.MaxAction) plan.Phases[group.Key] = plan.Phases[group.Key] with { Students = text };
        }
    }

    // ---- Writing the plan into the lesson ----------------------------------------------------------------------------------------------

    private static string Minutes(int value, bool arabic) => arabic ? $"{value} {(value is >= 3 and <= 10 ? "دقائق" : "دقيقة")}" : $"{value} min";

    /// <summary>The Activities section: every phase with its time and both roles. <paramref name="forStudents"/> leaves out the teacher's lines.</summary>
    public static string Write(LessonTeachingPlan plan, bool arabic, bool forStudents = false)
    {
        var text = new StringBuilder();
        for (var i = 0; i < plan.Phases.Count; i++)
        {
            var phase = plan.Phases[i];
            text.Append(arabic ? "المرحلة " : "Phase ").Append(i + 1).Append(": ").Append(phase.Name).Append(" (").Append(Minutes(phase.Minutes, arabic)).Append(")\n");
            if (!forStudents) text.Append(arabic ? "- دور المعلم: " : "- Teacher: ").Append(phase.Teacher).Append('\n');
            text.Append(forStudents ? "- " : arabic ? "- دور الطلبة: " : "- Students: ").Append(phase.Students).Append('\n');
        }
        if (!forStudents && plan.Check.Length > 0) text.Append(arabic ? "- التحقق من الفهم: " : "- Checking understanding: ").Append(plan.Check);
        return text.ToString().Trim();
    }

    /// <summary>
    /// Reads an Activities section that a teacher edited in the ordinary lesson editor back into phases. Null when its lines no longer have the
    /// written form; the caller then asks for the plan editor instead of guessing.
    /// </summary>
    public static LessonTeachingPlan? ReadEdited(string body, LessonTeachingPlan plan)
    {
        var phases = new List<LessonPhase>();
        var check = "";
        foreach (var line in body.Split('\n').Select(OneLine).Where(line => line.Length > 0))
        {
            if (PhaseLine().Match(line) is { Success: true } head)
            {
                if (phases.Count == plan.Phases.Count) return null;
                var old = plan.Phases[phases.Count];
                phases.Add(old with { Name = head.Groups["name"].Value, Minutes = int.Parse(head.Groups["minutes"].Value), Teacher = "", Students = "" });
                continue;
            }
            var colon = line.IndexOf(':');
            if (phases.Count == 0 || colon < 0) return null;
            var value = line[(colon + 1)..].Trim();
            switch (line[..colon].TrimStart('-', '•', ' ').Trim())
            {
                case "دور المعلم" or "Teacher": phases[^1] = phases[^1] with { Teacher = value }; break;
                case "دور الطلبة" or "Students": phases[^1] = phases[^1] with { Students = value }; break;
                case "التحقق من الفهم" or "Checking understanding": check = value; break;
                default: return null;
            }
        }
        if (phases.Count != plan.Phases.Count) return null;
        for (var i = 0; i < phases.Count; i++)
            if (phases[i] with { General = false } != plan.Phases[i] with { General = false }) phases[i] = phases[i] with { General = false };
        return Copy(plan, phases, check);
    }

    public static LessonTeachingPlan Copy(LessonTeachingPlan plan, List<LessonPhase> phases, string check) => new()
    {
        Strategies = [.. plan.Strategies], CustomStrategy = plan.CustomStrategy, ChosenBy = plan.ChosenBy, Reason = plan.Reason, AvailableResources = plan.AvailableResources,
        Phases = phases, Check = check, Outputs = [.. plan.Outputs], OutputErrors = new(plan.OutputErrors), PreparationId = plan.PreparationId,
        PreparationLessonHash = plan.PreparationLessonHash, PreparationHash = plan.PreparationHash
    };

    /// <summary>The lesson's sections with the plan written into them: Activities, then Resources and Differentiation, before Assessment.</summary>
    public static IReadOnlyList<TeacherStudioSection> WithPlan(IReadOnlyList<TeacherStudioSection> sections, LessonTeachingPlan plan, bool arabic,
        string? resources, string? support, string? extension, string? investigation = null)
    {
        string Body(string key) => sections.FirstOrDefault(x => x.Key == key)?.Body ?? "";
        var list = sections.Where(x => x.Key is not (Activities or LessonTeachingText.Investigation or Resources or Differentiation)).ToList();
        resources = resources is null ? Body(Resources) : ResourceLines(resources);
        // The textbook is certain, because the lesson is written from it. Anything else comes from the teacher or the model.
        if (resources.Length == 0) resources = ResourceLines((arabic ? "الكتاب المدرسي" : "Textbook") + "; " + plan.AvailableResources);
        var levels = support is null && extension is null ? Body(Differentiation) : "";
        if (levels.Length == 0)
            levels = arabic
                ? $"- دعم: {support ?? "تجزئة المهمة إلى خطوات قصيرة مع مثال محلول من الكتاب."}\n- توسع: {extension ?? "شرح الفكرة لزميل وكتابة سؤال جديد عنها من محتوى الدرس."}"
                : $"- Support: {support ?? "Split the task into short steps with a worked example from the textbook."}\n- Extension: {extension ?? "Explain the idea to a classmate and write a new question about it from the lesson content."}";
        var at = list.FindIndex(x => x.Key == "Assessment");
        if (at < 0) at = list.FindIndex(x => x.Key == "Summary");
        if (at < 0) at = list.Count;
        var heading = sections.FirstOrDefault(x => x.Key == Activities)?.Heading ?? (arabic ? "الأنشطة" : "Activities");
        list.InsertRange(at, [
            new(Activities, heading, Write(plan, arabic)),
            new(Resources, arabic ? "المصادر والوسائل المطلوبة" : "Required resources", resources),
            new(Differentiation, arabic ? "مراعاة مستويات الطلبة" : "Differentiated activities", levels)
        ]);
        // A lesson without a practical activity simply has no such section.
        investigation ??= Body(LessonTeachingText.Investigation);
        if (investigation.Length > 0) list.Insert(at + 1, new(LessonTeachingText.Investigation, arabic ? "النشاط العملي" : "Practical activity", investigation));
        // The same order as the phases and the slides: an inquiry lesson investigates first, every other lesson explains first.
        string[] order = plan.InvestigatesFirst
            ? ["Objectives", "Introduction", Activities, LessonTeachingText.Investigation, "Concepts", "Examples", Resources, Differentiation, "Assessment", "Summary"]
            : ["Objectives", "Introduction", "Concepts", "Examples", Activities, LessonTeachingText.Investigation, Resources, Differentiation, "Assessment", "Summary"];
        return list.OrderBy(x => Array.IndexOf(order, x.Key)).ToList();
    }

    /// <summary>What students receive: their own tasks per phase, without the teacher's role and without the notes on student levels.</summary>
    public static IReadOnlyList<TeacherStudioSection> ForStudents(IReadOnlyList<TeacherStudioSection> sections, LessonTeachingPlan? plan, bool arabic) =>
        plan is null ? sections : sections.Where(x => x.Key != Differentiation && !LessonTeachingText.IsTeacherNote(x)).Select(x => x.Key == Activities ? x with { Body = Write(plan, arabic, forStudents: true) } : x).ToList();

    private static string ResourceLines(string text) =>
        string.Join('\n', text.Split([';', '؛', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(x => OneLine(ListMark().Replace(x, "")).TrimEnd('.')).Where(x => x.Length > 1)
            .Distinct().Select(x => "- " + x));
}
