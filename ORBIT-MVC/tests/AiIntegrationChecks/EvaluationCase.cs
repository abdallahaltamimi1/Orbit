using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

/// <summary>
/// One lesson of the evaluation: a folder with lesson.json, source.txt and statements.txt (see tests/lesson-evaluation/README.md). All texts were written for
/// the evaluation. Nothing here knows a subject, so a new lesson is a new folder and no new code.
/// </summary>
internal sealed record EvaluationCase(string Subject, string SubjectArabic, string Grade, string Language, string Unit, string Topic, string Strategy, int Minutes, string Source, IReadOnlyList<string> Questions)
{
    public static readonly EvaluationCase Hooke = new("Physics", "الفيزياء", "9", "ar", "المرونة", "قانون هوك", "inq", 45, HookeSource, ["بأي وحدة تقاس القوة؟ | | النيوتن (N) | النيوتن (N) [S1]"]);

    public string SubjectName => Language == "ar" ? SubjectArabic : Subject;
    public string GradeName => Language == "ar" ? "الصف " + Grade : "Grade " + Grade;

    public static EvaluationCase Read(string folder)
    {
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "lesson.json")))!;
        string Text(string name) => json[name]!.ToString();
        return new(Text("subject"), Text("subjectArabic"), Text("grade"), Text("language"), Text("unit"), Text("topic"), Text("strategy"), int.Parse(Text("minutes")), File.ReadAllText(Path.Combine(folder, "source.txt")),
            File.ReadAllLines(Path.Combine(folder, "statements.txt")).Where(x => x.StartsWith("Q+ ")).Select(x => x[3..]).ToList());
    }

    // ---- The rehearsal: a small lesson from the first sentences of the source, without a model ------------------------------------------------

    private List<string> Sentences => Source.Split('\n').Skip(1).SelectMany(x => Regex.Split(x.Trim(), @"(?<=[.؟?!])\s+")).Where(x => x.Length is > 25 and < 200 && x[^1] == '.').ToList();

    /// <summary>The scripted answer to a request. One rule is wrong on purpose, so that the rehearsal passes through the correction.</summary>
    public string Rehearsed(JsonNode body)
    {
        var (kind, asked) = (HostedLessonEvaluation.Kind(body), HostedLessonEvaluation.Last(body));
        JsonObject From(string text) => new() { ["source"] = 1, ["quote"] = text };
        JsonObject Item(string text) => new() { ["text"] = text, ["objectives"] = new JsonArray("O1"), ["source"] = From(text) };
        var sentences = Sentences;
        if (kind == "correction")
        {
            var rule = Item(sentences[3]);
            rule["id"] = "rule-1";
            return HostedLessonEvaluation.Completion(new JsonObject { ["rules"] = new JsonArray(rule) }.ToJsonString(Plain));
        }
        if (kind == "review") return HostedLessonEvaluation.Completion("NONE");
        if (kind == "questions") return HostedLessonEvaluation.Completion("NO");
        if (kind != "generation") return HostedLessonEvaluation.Completion(Questions.Select(x => x.Split('|', StringSplitOptions.TrimEntries)).FirstOrDefault(x => asked.Contains(x[0], StringComparison.Ordinal))?[3] ?? "NO");

        var wrong = Item("15 km = 3 kg.");
        var questions = new JsonArray();
        foreach (var parts in Questions.Take(5).Select(x => x.Split('|', StringSplitOptions.TrimEntries)))
        {
            var options = parts[1].Split(" / ", StringSplitOptions.RemoveEmptyEntries);
            questions.Add(new JsonObject { ["kind"] = options.Length > 0 ? "MC" : "SHORT", ["objective"] = "O1", ["prompt"] = parts[0], ["options"] = new JsonArray(options.Select(x => (JsonNode)x).ToArray()), ["answer"] = parts[2], ["hint"] = "", ["source"] = From("") });
        }
        var lesson = new JsonObject
        {
            ["sourcesCoverTopic"] = true, ["objectives"] = new JsonArray(new JsonObject { ["key"] = "O1", ["text"] = Language == "ar" ? $"يشرح الطالب {Topic}." : $"Explain {Topic}." }),
            ["priorKnowledge"] = new JsonArray(Item(sentences[0])), ["explanations"] = new JsonArray(Item(sentences[1]), Item(sentences[2]), Item(sentences[4])), ["rules"] = new JsonArray(wrong), ["questions"] = questions
        };
        foreach (var list in new[] { "definitions", "formulas", "examples", "misconceptions", "applications", "diagrams", "activities", "phases", "support", "summary" }) lesson[list] = new JsonArray();
        return HostedLessonEvaluation.Completion(lesson.ToJsonString(Plain));
    }
    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // Written for this evaluation. It is from no book and names nobody.
    private const string HookeSource = """
        المرونة والنابض
        المرونة هي قدرة الجسم على العودة إلى شكله وطوله الأصليين بعد زوال القوة المؤثرة فيه. النابض جسم مرن. إذا علقنا ثقلًا بالنابض ازداد طوله، وإذا أزلنا الثقل عاد النابض إلى طوله الأصلي.

        الاستطالة
        الاستطالة هي الزيادة في طول النابض عن طوله الأصلي. نحسب الاستطالة بطرح الطول الأصلي للنابض من طوله بعد تعليق الثقل. تقاس الاستطالة بوحدة المتر (m).

        قانون هوك
        ينص قانون هوك على أن استطالة النابض تتناسب طرديًا مع القوة المؤثرة فيه ما لم يتجاوز النابض حد المرونة. يعبر عن قانون هوك بالعلاقة F = k x، حيث F القوة وk ثابت النابض وx الاستطالة. تقاس القوة بوحدة النيوتن (N)، ويقاس ثابت النابض بوحدة نيوتن لكل متر (N/m).

        ثابت النابض
        ثابت النابض مقياس لصلابة النابض. كلما كان ثابت النابض أكبر احتاج النابض إلى قوة أكبر ليستطيل المقدار نفسه.

        حد المرونة
        حد المرونة هو أكبر قوة يعود النابض بعد زوالها إلى طوله الأصلي. إذا تجاوزت القوة حد المرونة بقي النابض مستطيلًا بعد زوال القوة، ولا ينطبق عليه قانون هوك.

        مثال محلول
        أثرت قوة مقدارها 6 N في نابض فاستطال 0.03 m. نستخدم العلاقة k = F / x لحساب ثابت النابض. ثابت النابض يساوي 6 N ÷ 0.03 m = 200 N/m.

        تجربة
        لدراسة العلاقة بين القوة والاستطالة نعلق النابض بحامل ونقيس طوله الأصلي بمسطرة. نعلق بالنابض أثقالًا مختلفة واحدًا بعد الآخر، ونقيس طول النابض بعد تعليق كل ثقل، ثم نحسب الاستطالة. نستخدم النابض نفسه في جميع المحاولات. تزداد استطالة النابض كلما ازدادت القوة المؤثرة فيه.

        خطأ شائع
        يظن بعض الطلبة أن النابض يعود إلى طوله الأصلي مهما كبرت القوة. الصواب أن النابض لا يعود إلى طوله الأصلي إذا تجاوزت القوة حد المرونة.

        في الحياة اليومية
        يستخدم الميزان النابضي استطالة النابض لقياس القوة. تستخدم النوابض في السيارات لتقليل أثر الاهتزازات على الركاب.
        """;

}
