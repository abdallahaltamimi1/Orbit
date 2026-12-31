using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Ai.Rag;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Data;

// AI core integration step 2: the Prepare contract (keyed + legacy numbered), the educational checks, citation export, the teacher's name
// in the approved templates, and the Create Lesson regressions. No database, no AI, no network: every "answer" here is fixed text.
//   dotnet PrepareContractChecks.dll <approved-templates-dir> <samples-out-dir>
//   dotnet PrepareContractChecks.dll --capture      (print the Create instruction hashes; used once, at 2eef122)
if (args.Length > 0 && args[0] == "--capture")
{
    foreach (var (name, input) in CreateGolden.Cases) Console.WriteLine($"[\"{name}\"] = \"{CreateGolden.Hash(TeacherLessonOptions.BuildInstruction(input))}\",");
    return 0;
}
if (args.Length < 2) { Console.WriteLine("usage: <approved-templates-dir> <samples-out-dir>"); return 2; }
var failures = 0;
var passed = 0;
void Check(bool ok, string text) { Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + text); if (ok) passed++; else failures++; }

// ---- Create Lesson: request contract and parsing unchanged -----------------------------------------------------------------------
Console.WriteLine("Create Lesson regressions");
var golden = new Dictionary<string, string>
{
    ["create-en-recommend"] = "F1A9B43A0ADCF7FE5EC573DA0377C8633716F2ED8BFAE1EB971CE1A0D96F5FFA",
    ["create-ar-recommend"] = "446A0B46F10EDB1A51F2EC13444CA353CE226863719A591EAE61C2DEAA84F4A0",
    ["create-en-strategies"] = "F709414043D6FB4AEA33CE62BA121444E5B5CB3E357E657A9BB5F50F51FA023D",
    ["create-en-components"] = "A3C6407E335D09780093B60EB588667258DC6A5C804CE3B9335298B11BB9D15C",
    ["create-ar-custom"] = "8DD438618ED9743A4175801842C84DD35973528D003A254D9FCE15C33CFEEE8A",
    ["create-en-wish"] = "9FE08EC5CC75ECEA0D70E53F9F4E22B3DDA2293A2B2EC5288AAE027F8B3649D4",
    ["create-en-long-wish"] = "F9237B9E777C9837F2DAD146C9C8E6EAB977ABE55F22F5C899082258EED9E7F7",
};
foreach (var (name, input) in CreateGolden.Cases)
    Check(CreateGolden.Hash(TeacherLessonOptions.BuildInstruction(input)) == golden[name], $"Create request '{name}' is byte-identical to 2eef122");
string Body(int i) => $"Section {i} text about force and mass, long enough to be a real section body.";
string[] createNames = ["Objectives", "Introduction and prior knowledge", "Concepts", "Examples", "Activities", "Formative assessment", "Summary"];
var create = string.Join("\n", createNames.Select((n, i) => $"{i + 1}. {n}\n{Body(i + 1)} [S1]"));
var parsedCreate = TeacherStudioParser.Parse(create, "Create");
Check(parsedCreate.Count == 7 && parsedCreate.Select(x => x.Key).SequenceEqual(TeacherStudioParser.CreateKeys) && parsedCreate[1].Heading == "Introduction and prior knowledge" &&
      parsedCreate[0].Body.EndsWith("[S1]"), "a created lesson is read exactly as before: seven numbered sections, the model's headings, markers kept in the draft");
var surplusArabic = create + "\n١٠. Differentiation\nExtra text the request did not ask for, long enough.";
Check(TeacherStudioParser.Parse(surplusArabic, "Create").Count == 7,
    "an extra section numbered with Arabic-Indic digits is dropped (it used to throw FormatException in int.Parse)");
Check(TeacherStudioParser.Parse(string.Join("\n", createNames.Select((n, i) => $"{(char)('٠' + i + 1)}. {n}\n{Body(i + 1)}")), "Create").Count == 7,
    "Create headings numbered with Arabic-Indic digits are read in order");
Check(TeacherStudioParser.Parse(create, "Prepare").Count == 0, "a created lesson given to a preparation request is still refused");

// ---- Prepare: keyed contract ----------------------------------------------------------------------------------------------------
Console.WriteLine("Prepare contract: keyed fields, legacy numbered answers, malformed answers");
var english = new Dictionary<string, string>
{
    ["Outcomes"] = "- Calculate the net force on a cart using F = m a with correct units.\n- Explain how acceleration changes when the mass doubles.",
    ["PriorKnowledge"] = "- Students read speed and time from a motion graph.",
    ["EngagementTeacher"] = "- Push a cart gently, then strongly, and ask which push changes its motion more.",
    ["EngagementLearner"] = "- Students predict which push changes the cart's motion more.",
    ["ExplanationTeacher"] = "- Derive a = F / m from the cart example (m = 2 kg, F = 4 N).\n- Support: a worked table for struggling students.\n- Extension: compare two carts with different masses.",
    ["ExplanationLearner"] = "- Students complete the table and compute a = 2 m/s² for the cart.",
    ["ElaborationTeacher"] = "- Give pairs a new mass and force for the cart and ask for the acceleration.",
    ["ElaborationLearner"] = "- Pairs compute the cart's acceleration and check the units N, kg and m/s².",
    ["ClosingTeacher"] = "- Ask one exit question on F = m a to check understanding of the cart example.",
    ["ClosingLearner"] = "- Students answer the exit question about the cart and state the unit."
};
var arabic = new Dictionary<string, string>
{
    ["Outcomes"] = "- يحسب الطالب القوة المحصلة المؤثرة في عربة باستخدام العلاقة F = m a مع الوحدات الصحيحة.\n- يفسر الطالب تغير تسارع العربة عند مضاعفة كتلتها.",
    ["PriorKnowledge"] = "- يقرأ الطلبة السرعة والزمن من رسم بياني للحركة.",
    ["EngagementTeacher"] = "- يدفع المعلم عربة دفعة خفيفة ثم قوية ويسأل أي الدفعتين تغير حركة العربة أكثر.",
    ["EngagementLearner"] = "- يتوقع الطلبة أي الدفعتين تغير حركة العربة أكثر.",
    ["ExplanationTeacher"] = "- يشتق المعلم العلاقة a = F / m من مثال العربة (m = 2 kg، F = 4 N).\n- دعم: جدول محلول للطلبة الذين يجدون صعوبة.\n- توسع: مقارنة عربتين مختلفتين في الكتلة.",
    ["ExplanationLearner"] = "- يكمل الطلبة الجدول ويحسبون تسارع العربة a = 2 m/s².",
    ["ElaborationTeacher"] = "- يعطي المعلم الأزواج كتلة وقوة جديدتين للعربة ويطلب حساب التسارع.",
    ["ElaborationLearner"] = "- تحسب الأزواج تسارع العربة وتتحقق من الوحدات N وkg وm/s².",
    ["ClosingTeacher"] = "- يطرح المعلم سؤال خروج عن العلاقة F = m a للتحقق من فهم مثال العربة.",
    ["ClosingLearner"] = "- يجيب الطلبة عن سؤال الخروج عن العربة ويذكرون الوحدة."
};
string Keyed(Dictionary<string, string> fields, IEnumerable<string>? order = null, string evidence = "Evidence:\n- [S1] Force equals mass times acceleration.") =>
    string.Join("\n", (order ?? TeacherStudioParser.PrepareAiKeys).Select(key => $"{key}: {fields[key]}")) + "\n" + evidence;
var keyedEn = TeacherStudioParser.Parse(Keyed(english), "Prepare", "en");
var keyedAr = TeacherStudioParser.Parse(Keyed(arabic), "Prepare", "ar");
Check(keyedEn.Count == 10 && keyedEn.All(x => x.Body == english[x.Key]) && keyedEn[0].Heading == "Learning outcomes" &&
      TeacherStudioParser.PrepareShape(Keyed(english)) == "keyed", "an English keyed answer gives the ten fields, exactly as written, with the contract's English headings");
Check(keyedAr.Count == 10 && keyedAr.All(x => x.Body == arabic[x.Key]) && keyedAr[0].Heading == "النتاجات التعليمية" && keyedAr[4].Heading.StartsWith("الشرح والتفصيل"),
    "an Arabic keyed answer gives the ten fields with the approved Arabic template's own stage names");
Check(TeacherStudioParser.Parse("Here is the plan.\n" + Keyed(english, TeacherStudioParser.PrepareAiKeys.Reverse()), "Prepare", "en").Select(x => x.Key).SequenceEqual(TeacherStudioParser.PrepareAiKeys),
    "fields in any order, after a preamble, are read and stored in the contract's order");
Check(TeacherStudioParser.Parse(Keyed(english).Replace("Outcomes:", "**Outcomes:**").Replace("ClosingTeacher:", "- ClosingTeacher:"), "Prepare", "en").Count == 10,
    "markdown-decorated labels are read");
Check(keyedEn.All(x => !x.Body.Contains("Evidence") && !x.Body.Contains("[S1]")), "the evidence list is never stored inside a field");
Check(TeacherStudioParser.Parse(Keyed(english) + "\nReflection: - students enjoyed it.", "Prepare", "en").All(x => !x.Body.Contains("enjoyed")),
    "a reflection the model added anyway is dropped (it is the teacher's own field)");
var twice = Keyed(english).Replace("ExplanationLearner:", "ExplanationTeacher: - A second explanation block from the model.\nExplanationLearner:");
Check(TeacherStudioParser.Parse(twice, "Prepare", "en").Single(x => x.Key == "ExplanationTeacher").Body.Contains("second explanation block"),
    "a field written twice is merged into its one box");
Check(TeacherStudioParser.Parse(Keyed(english).Replace("ClosingLearner: " + english["ClosingLearner"], ""), "Prepare", "en").Count == 0,
    "a missing field: the answer is unreadable (refused, never saved half)");
Check(TeacherStudioParser.Parse(Keyed(english).Replace(english["PriorKnowledge"], "- short"), "Prepare", "en").Count == 0, "an almost empty field is refused");
Check(TeacherStudioParser.Parse(Keyed(english).Replace(english["PriorKnowledge"], new string('x', TeacherStudioParser.MaxPrepareFieldLength + 1)), "Prepare", "en").Count == 0,
    $"a keyed field longer than {TeacherStudioParser.MaxPrepareFieldLength} characters is refused, never cut");
Check(TeacherStudioParser.Parse("", "Prepare").Count == 0 && TeacherStudioParser.Parse(new string('a', 30000), "Prepare").Count == 0 &&
      TeacherStudioParser.Parse("Outcomes: Evidence: Reflection:", "Prepare").Count == 0, "empty, huge and label-only answers are refused without an exception");

string Numbered(Dictionary<string, string> fields, string[] headings) =>
    string.Join("\n", TeacherStudioParser.PrepareAiKeys.Select((key, i) => $"{i + 1}. {headings[i]}\n{fields[key]}"));
string[] legacyEnglishHeadings = ["Outcomes", "Prior knowledge", "Engagement (teacher action)", "Engagement (learner action)", "Explanation (teacher action)",
    "Explanation (learner action)", "Elaboration (teacher action)", "Elaboration (learner action)", "Closing (teacher action)", "Closing (learner action)"];
var legacyEn = TeacherStudioParser.Parse(Numbered(english, legacyEnglishHeadings), "Prepare", "en");
var legacyAr = TeacherStudioParser.Parse(Numbered(arabic, TeacherStudioParser.PrepareHeadingsArabic), "Prepare", "ar");
Check(legacyEn.Count == 10 && legacyEn.Select(x => x.Key).SequenceEqual(TeacherStudioParser.PrepareAiKeys) && legacyEn[1].Heading == "Prior knowledge" &&
      TeacherStudioParser.PrepareShape(Numbered(english, legacyEnglishHeadings)) == "numbered",
    "a legacy NUMBERED English preparation is still read (backward compatibility), keeping the model's headings");
Check(legacyAr.Count == 10 && legacyAr.All(x => x.Body == arabic[x.Key]), "a legacy numbered Arabic preparation is still read");
Check(TeacherStudioParser.Parse(Numbered(english, legacyEnglishHeadings).Replace("3. Engagement", "4. Engagement"), "Prepare").Count == 0,
    "a legacy numbered answer with a missing or repeated number is refused");
var saved = legacyEn.Concat(TeacherStudioParser.PrepareDurationKeys.Select(k => new TeacherStudioSection(k, k, "5"))).Append(new TeacherStudioSection("Reflection", "Reflection", "")).ToList();
var savedLegacyShape = TeacherStudioParser.PrepareKeysLegacy.Select(k => new TeacherStudioSection(k, k, "Text of a draft saved before the redesign.")).ToList();
Check(TeacherStudioParser.Valid(saved, "Prepare") && TeacherStudioParser.Valid(savedLegacyShape, "Prepare") &&
      !TeacherStudioParser.Valid(saved.Take(14).ToList(), "Prepare"), "saved drafts: the current shape and the pre-redesign shape still load; a partial one does not");

// ---- Prepare requests --------------------------------------------------------------------------------------------------------------
Console.WriteLine("Prepare requests");
var enRequest = TeacherLessonOptions.BuildInstruction(new TeacherStudioInput { Topic = "Newton's second law", Language = "en", Workflow = "Prepare", Strategy = "coop" });
var arRequest = TeacherLessonOptions.BuildInstruction(new TeacherStudioInput { Topic = "قانون نيوتن الثاني", Language = "ar", Workflow = "Prepare", Strategy = "coop" });
Check(TeacherStudioParser.PrepareAiKeys.All(enRequest.Contains) && enRequest.Contains("Evidence:") && enRequest.Contains("no [S#] markers") &&
      enRequest.Contains("Write all field text in English") && !enRequest.Contains("1. Outcomes"), "the English request asks for the ten KEYED fields and a separate evidence list");
var arWithoutKeys = TeacherStudioParser.PrepareAiKeys.Aggregate(arRequest, (text, key) => text.Replace(key, "")).Replace("Evidence", "").Replace("SECTION_ONLY", "")
    // "Learner" and "Teacher" name the label groups ("each Learner field ...") and are machine words too.
    .Replace("Learner", "").Replace("Teacher", "");
Check(TeacherStudioParser.PrepareAiKeys.All(arRequest.Contains) && arRequest.StartsWith("تحضير درس:") &&
      !Regex.IsMatch(Regex.Replace(arWithoutKeys, @"\[S#\]|F = m a", ""), "[A-Za-z]{4,}"),
    "the Arabic request is entirely Arabic apart from the machine labels");
var longest = new TeacherStudioInput { Topic = new string('t', 200), Language = "en", Workflow = "Prepare", Strategy = "coop,brain,inq,pbl,disc,direct",
    CustomStrategy = new string('c', 100), Instructions = new string('w', 500), LessonSource = "Custom", UnitTitle = new string('u', 160) };
Check(TeacherLessonOptions.BuildInstruction(longest).Length <= TeacherLessonOptions.MaxRequestLength &&
      TeacherLessonOptions.BuildInstruction(new TeacherStudioInput { Topic = longest.Topic, Language = "ar", Workflow = "Prepare", Strategy = longest.Strategy,
          CustomStrategy = longest.CustomStrategy, Instructions = longest.Instructions, LessonSource = "Custom", UnitTitle = longest.UnitTitle }).Length <= TeacherLessonOptions.MaxRequestLength,
    "the longest possible preparation request stays within the engine's 2000-character limit (the wish is shortened, never the contract)");

// ---- Educational checks ------------------------------------------------------------------------------------------------------------
Console.WriteLine("Educational checks (PreparationQuality)");
List<TeacherStudioSection> Sections(Dictionary<string, string> fields) => TeacherStudioParser.PrepareAiKeys.Select(k => new TeacherStudioSection(k, k, fields[k])).ToList();
Dictionary<string, string> With(Dictionary<string, string> fields, string key, string value) => new(fields) { [key] = value };
Check(PreparationQuality.Problem(Sections(english), "en") is null && PreparationQuality.Problem(Sections(arabic), "ar") is null,
    "realistic English and Arabic preparations with formulas and SI units pass (science notation is never a language problem)");
Check(PreparationQuality.Problem(Sections(With(english, "Outcomes", "- Learn force.")), "en")?.StartsWith("outcomes") == true &&
      PreparationQuality.Problem(Sections(With(english, "Outcomes", string.Join("\n", Enumerable.Repeat("- Calculate the net force on the cart.", 4).Select((x, i) => x + i)))), "en")?.StartsWith("outcomes") == true,
    "fewer than two or more than three meaningful outcomes are refused");
Check(PreparationQuality.Problem(Sections(With(english, "ExplanationTeacher", "- Derive a = F / m from the cart example.\n- Extension: compare two carts.")), "en")?.Contains("support") == true &&
      PreparationQuality.Problem(Sections(With(arabic, "ExplanationTeacher", "- يشتق المعلم العلاقة من مثال العربة.\n- دعم: جدول محلول.")), "ar")?.Contains("extension") == true,
    "a missing support or extension step is refused, in English and Arabic");
Check(PreparationQuality.Problem(Sections(With(english, "ClosingLearner", english["ClosingTeacher"])), "en")?.Contains("copies") == true &&
      PreparationQuality.Problem(Sections(With(english, "ElaborationLearner", "- Everyone sings a song together.")), "en")?.Contains("respond") == true,
    "a learner action that copies, or ignores, its teacher action is refused");

// ---- Step 4: hardening (requests, Arabic outcomes, listening-only learners, completion) ---------------------------------------------
Console.WriteLine("Step 4 hardening");
Check(!enRequest.Contains("Stage minutes") && !Regex.IsMatch(enRequest, @"Engagement \d") && !arRequest.Contains("أزمنة المراحل") && !Regex.IsMatch(arRequest, @"التهيئة \d"),
    "the Prepare requests no longer contain stage minutes (the backend appends the durations; a model echo was refused as invented numbers)");
Check(enRequest.Contains("Outcomes: 2 or 3 separate '- ' points") && enRequest.Contains("copied word for word from that source, in the source's language") &&
      arRequest.Contains("نتاجان أو ثلاثة") && arRequest.Contains("منقولة حرفيًا"),
    "English and Arabic requests now state the same outcome and evidence rules");
// Real gemma3:4b outcome texts from the Step 3 run (Work lesson, Arabic): three outcomes joined by commas in one sentence.
var commaJoined = "سيوضح الطلاب مفهوم الشغل وقدرته، سيقيس الطلاب الشغل الناتج عن قوة في مسافة، سيقارن الطلاب بين الشغل والقدرة.";
var commaJoined2 = "سيسجل الطلاب مفهوم الشغل كمقدار القوة مضروبًا في الإزاحة، وسيفهمون العلاقة بين الشغل والقدرة، وسيكونون قادرين على حساب القدرة في سيناريوهات محددة.";
Check(PreparationQuality.Problem(Sections(With(arabic, "Outcomes", commaJoined)), "ar") is null &&
      PreparationQuality.Problem(Sections(With(arabic, "Outcomes", commaJoined2)), "ar") is null,
    "Arabic outcomes joined by commas are counted one by one (real Step 3 answers were counted as one)");
Check(PreparationQuality.Problem(Sections(With(arabic, "Outcomes", "يحسب الطالب الشغل المبذول على الصندوق، والقدرة، والزمن.")), "ar")?.StartsWith("outcomes") == true &&
      PreparationQuality.Problem(Sections(With(english, "Outcomes", "Students will calculate work and power.")), "en")?.StartsWith("outcomes") == true &&
      PreparationQuality.Problem(Sections(With(arabic, "Outcomes", "سيوضح الطلاب مفهوم الشغل وقدرته، سيقيس، سيقارن.")), "ar")?.StartsWith("outcomes") == true,
    "still refused: one outcome with a comma list of nouns, a single English outcome, and bare verbs after commas (fewer than 3 content words)");
Check(PreparationQuality.Problem(Sections(With(arabic, "ExplanationLearner", "- يستمع الطالب لشرح المعلم حول الوحدات المركبة.\n- يستمع الطلاب إلى الأمثلة.")), "ar")?.Contains("listening") == true &&
      PreparationQuality.Problem(Sections(With(english, "EngagementLearner", "- Students listen to the teacher's question about the cart example.")), "en")?.Contains("listening") == true,
    "a learner action made only of listening is refused, in Arabic and English");
Check(PreparationQuality.Problem(Sections(With(arabic, "ExplanationLearner", "- يستمع الطالب لشرح المعلم حول نشاط الدرس على المثال.\n- يطبق الطلبة نشاط الدرس على المثال في مجموعات ثنائية.")), "ar") is null,
    "one listening point next to an active point is fine");
// Completion (Create Lesson, provider-independent text check). Endings of the 4 real Step 3 Create answers are complete.
foreach (var ending in new[] { "يطبق الطلاب مهارات حل المشكلات والأنشطة المستقبلية [S1].", "Students relate the system to other scientific fields. [S2]",
                               "ما أهمية النظام الدولي للوحدات؟", "- Review: F = m a (Newton's second law).", "**Summary complete.**" })
    Check(!LessonCompletion.UnfinishedEnding("Summary text.\n" + ending), $"complete ending accepted: \"{ending}\"");
foreach (var ending in new[] { "Students then compare their results with the textbook and", "ثم يقارن الطلاب النتائج مع", "Key terms: force, mass,",
                               "The unit of force (newton", "يلخص الطلاب «النقاط الرئيسية", "Next lesson:", "يراجع الطلاب الوحدات الأساسية و" })
    Check(LessonCompletion.UnfinishedEnding("Summary text.\n" + ending), $"unfinished ending refused: \"{ending}\"");
static AiAnswer Answer(string text, bool cut) => new(AnswerStatus.Grounded, text, [], "en", "test", TimeSpan.Zero, "x", 0,
    cut ? ["The answer reached the length limit and may be cut off."] : []);
Check(LessonCompletion.CreateProblem(Answer(create, false)) is null && LessonCompletion.CreateProblem(Answer(create, true)) is not null &&
      LessonCompletion.CreateProblem(Answer(create + "\nThen students compare the units with", false)) is not null &&
      LessonCompletion.CreateProblem(Answer("not a lesson", false)) is null && LessonCompletion.PrepareProblem(Answer(Keyed(english), true)) is not null,
    "Create: the provider's length-limit signal or an unfinished Summary is incomplete; unreadable text is left to the parser; Prepare uses the provider signal");

// ---- P4: word families in the learner/teacher pairing rule -----------------------------------------------------------------------
Console.WriteLine("P4 learner/teacher word families");
foreach (var (x, y) in new[] { ("convert", "conversion"), ("calculate", "calculation"), ("measure", "measurement"), ("discuss", "discussion"), ("observe", "observation") })
    Check(ActionTermMatching.SameWord(ArabicTextStem(x), ArabicTextStem(y)), $"same English word family: {x} / {y}");
foreach (var (x, y) in new[] { ("يحول", "تحويل"), ("يناقش", "مناقشة"), ("يقيس", "قياس"), ("يحسب", "حساب") })
    Check(ActionTermMatching.SameWord(ArabicTextStem(x), ArabicTextStem(y)), $"same Arabic word family: {x} / {y}");
foreach (var (x, y) in new[] { ("conversion", "conversation"), ("convert", "concert"), ("measure", "treasure"), ("سؤال", "مسافة"), ("يحول", "يقيس"), ("قياس", "قيادة"), ("force", "forest") })
    Check(!ActionTermMatching.SameWord(ArabicTextStem(x), ArabicTextStem(y)), $"different words stay different: {x} / {y}");
// Recorded Groq answers (Step 6 live run): responsive learner actions that were refused before P4.
Check(PreparationQuality.Problem(Sections(With(With(english, "ElaborationTeacher", "- Guide practice converting km to m using prefixes.\n- Facilitate group activity converting mg to g."),
        "ElaborationLearner", "- Perform conversion calculations in pairs.\n- Explain conversion steps to the class.")), "en") is null,
    "a recorded responsive pair (converting / conversion) now passes");
Check(PreparationQuality.Problem(Sections(With(With(arabic, "ElaborationTeacher", "- يوجه المعلم الطلبة إلى تحويل الوحدات باستخدام البادئات."),
        "ElaborationLearner", "- يحول الطلبة القياسات من الكيلومتر إلى المتر في مجموعات.")), "ar") is null,
    "Arabic: «تحويل» / «يحول» is the same activity");
Check(PreparationQuality.Problem(Sections(With(english, "ElaborationLearner", "- Everyone sings a song together.")), "en")?.Contains("respond") == true &&
      PreparationQuality.Problem(Sections(With(arabic, "ElaborationLearner", "- ينشد الطلبة نشيدا جماعيا.")), "ar")?.Contains("respond") == true,
    "unrelated learner actions are still refused (English and Arabic)");
Check(PreparationQuality.Problem(Sections(With(With(english, "EngagementTeacher", "- Show a short video of scientists using SI worldwide."),
        "EngagementLearner", "- Discuss why a common measurement system is useful.")), "en")?.Contains("respond") == true,
    "a pair related only in meaning (SI / measurement system) is still refused: P4 is morphology, not similarity");

// ---- Citation export ---------------------------------------------------------------------------------------------------------------
Console.WriteLine("Citations in exports");
TeacherStudioSource Src(string marker, int page) => new("book", 1, "Physics 9", page, page + 1, marker);
var stable = new[] { Src("S1", 10), Src("S2", 20) };
var legacySources = stable.Select(s => s with { Marker = null }).ToList();
Check(LessonCitations.HasStableMarkers(stable) && !LessonCitations.HasStableMarkers(legacySources) && !LessonCitations.HasStableMarkers([Src("S2", 10)]) &&
      !LessonCitations.HasStableMarkers([]), "only a list whose markers are S1, S2, ... in order counts as stable");
Check(LessonCitations.ForCitedExport("* Force is in newtons [S1][S2].\nMass [S9] is in kg (S1, S3).\n**F = m a** [S2, S5]", stable) ==
      "- Force is in newtons [S1][S2].\nMass is in kg [S1].\nF = m a [S2]",
    "a Word export keeps exactly the markers that name a listed source and removes any other (never invents one)");
Check(LessonCitations.ForCitedExport("Force is in newtons [S2]. Mass [S١] is in kg.", legacySources) == "Force is in newtons. Mass is in kg.",
    "a legacy draft (no stored markers): every marker is removed rather than re-pointed by position");
Check(LessonCitations.SourceLine(stable[1], true) == "[S2] Physics 9 · v1 · pp. 20–21" && LessonCitations.SourceLine(stable[1], false) == "Physics 9 · v1 · pp. 20–21",
    "source lines carry their marker only when the markers are stable");
Check(LessonCitations.ForExport("- v = 3 m/s [S1], E = 2.5 × 10³ J; a = F / m.\n- الطاقة E = mgh [S2] (S1).") == "- v = 3 m/s, E = 2.5 × 10³ J; a = F / m.\n- الطاقة E = mgh.",
    "the official-template text has no markers, and formulas, units, exponents and punctuation are unchanged");

// ---- The approved templates: values, teacher name, direction, notation ----------------------------------------------------------
Console.WriteLine("Approved templates: export (" + args[0] + ")");
var templatesDir = args[0];
var samplesDir = args[1];
Directory.CreateDirectory(samplesDir);
var root = Path.Combine(Path.GetTempPath(), "orbit-prepare-contract-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(Path.Combine(root, "App_Data", "lesson-templates"));
var hashesBefore = new Dictionary<string, string>();
foreach (var language in new[] { "ar", "en" })
{
    var source = Path.Combine(templatesDir, $"lesson-preparation-{language}.docx");
    hashesBefore[language] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source)));
    File.Copy(source, Path.Combine(root, "App_Data", "lesson-templates", $"lesson-preparation-{language}.docx"));
}
try
{
    var templates = new LocalizedPreparationTemplates(new ConfigurationBuilder().Build(), new FakeEnvironment(root), NullLogger<LessonPreparationTemplate>.Instance);
    TeacherStudioPage Page(Dictionary<string, string> fields, string language, string topic, string? cite = null)
    {
        var sections = TeacherStudioParser.PrepareAiKeys.Select(k => new TeacherStudioSection(k, k, fields[k] + (k == "Outcomes" && cite is not null ? " " + cite : "")))
            .Concat(TeacherStudioParser.PrepareDurationKeys.Select((k, i) => new TeacherStudioSection(k, k, new[] { "5", "20", "15", "5" }[i])))
            .Append(new TeacherStudioSection("Reflection", "Reflection", "")).ToList();
        var draft = new TeacherAiDraft { Id = Guid.NewGuid(), Topic = topic, Language = language, Workflow = "Prepare", DurationMinutes = 45, GradeCode = "9", SubjectCode = "physics" };
        return new TeacherStudioPage(draft, sections, stable, true, null);
    }
    byte[] Export(TeacherStudioPage page, string? teacher) => templates.Fill(LessonPreparationTemplate.Values(page,
        page.Draft.Language == "ar" ? "الفيزياء" : "Physics", page.Draft.Language == "ar" ? "التاسع" : "Grade 9",
        page.Draft.Language == "ar" ? "الحركة والقوة" : "Motion and force", page.Draft.Language == "ar" ? "أ" : "A", teacherName: teacher), page.Draft.Language)!;
    string Save(string name, byte[] bytes) { var path = Path.Combine(samplesDir, name + ".docx"); File.WriteAllBytes(path, bytes); return path; }
    static string Plain(string text) => Regex.Replace(text, "[\u2066-\u2069]", "");
    Paragraph? LabelParagraph(byte[] bytes, string label)
    {
        using var document = WordprocessingDocument.Open(new MemoryStream(bytes), false);
        return document.MainDocumentPart!.Document!.Body!.Descendants<Paragraph>().FirstOrDefault(p => p.InnerText.Contains(label))?.CloneNode(true) as Paragraph;
    }
    string FieldText(byte[] bytes, string key)
    {
        using var document = WordprocessingDocument.Open(new MemoryStream(bytes), false);
        var control = document.MainDocumentPart!.Document!.Body!.Descendants<SdtElement>().First(c => c.SdtProperties?.GetFirstChild<Tag>()?.Val?.Value == "orbit." + key);
        // The Arabic notation step marks equation runs with U+200E; read the text back without the marks ORBIT injected (Phase 2C helper).
        var paragraphs = control.Descendants<Paragraph>().ToList();
        // A block or cell control holds paragraphs; an inline control (prior knowledge) holds runs only.
        return paragraphs.Count == 0 ? ArabicNotationRuns.TextWithoutInjectedMarks(control) : string.Join("\n", paragraphs.Select(ArabicNotationRuns.TextWithoutInjectedMarks));
    }
    List<string> NotationRuns(byte[] bytes, string key)
    {
        using var document = WordprocessingDocument.Open(new MemoryStream(bytes), false);
        var control = document.MainDocumentPart!.Document!.Body!.Descendants<SdtElement>().First(c => c.SdtProperties?.GetFirstChild<Tag>()?.Val?.Value == "orbit." + key);
        return control.Descendants<Run>().Where(ArabicNotationRuns.IsNotationRun).Select(r => r.InnerText).ToList();
    }
    (bool AllRtl, bool AnyRtl) Direction(byte[] bytes)
    {
        using var document = WordprocessingDocument.Open(new MemoryStream(bytes), false);
        var runs = document.MainDocumentPart!.Document!.Body!.Descendants<SdtElement>()
            .Where(c => TeacherStudioParser.PrepareAiKeys.Contains(c.SdtProperties?.GetFirstChild<Tag>()?.Val?.Value?.Replace("orbit.", "")))
            .SelectMany(c => c.Descendants<Run>()).Where(r => r.InnerText.Length > 0).ToList();
        return (runs.All(r => r.RunProperties?.GetFirstChild<RightToLeftText>() is not null), runs.Any(r => r.RunProperties?.GetFirstChild<RightToLeftText>() is not null));
    }

    var arPage = Page(arabic, "ar", "قانون نيوتن الثاني", "[S1]");
    var enPage = Page(english, "en", "Newton's second law", "[S1]");
    var arBytes = Export(arPage, "أحمد محمود التميمي");
    var enBytes = Export(enPage, "Sarah Johnson");
    Save("ar-realistic", arBytes); Save("en-realistic", enBytes);
    Check(TeacherStudioParser.PrepareAiKeys.All(k => Plain(FieldText(arBytes, k)) == LessonCitations.ForExport(arPage.Sections.First(x => x.Key == k).Body)) &&
          TeacherStudioParser.PrepareAiKeys.All(k => FieldText(enBytes, k) == LessonCitations.ForExport(enPage.Sections.First(x => x.Key == k).Body)),
        "every field is exported in full (nothing cut), without markers; formulas and units such as F = m a, m/s², kg, N are unchanged");
    Check(Direction(arBytes).AllRtl && !Direction(enBytes).AnyRtl, "Arabic fields are right-to-left runs; English fields have no right-to-left run");
    var arLine = LabelParagraph(arBytes, TeacherNameLine.ArabicLabel)!.InnerText;
    var enLine = LabelParagraph(enBytes, TeacherNameLine.EnglishLabel)!.InnerText;
    Check(arLine.Contains(TeacherNameLine.ArabicLabel + " أحمد محمود التميمي") && arLine.Contains("توقيع المشرف التربوي") && arLine.Contains("مدير المدرسة"),
        "Arabic: the teacher's name follows the template's own label; the supervisor and principal labels stay on the line");
    Check(enLine.StartsWith(TeacherNameLine.EnglishLabel + " Sarah Johnson") && enLine.Contains("Educational supervisor signature:") && enLine.Contains("School principal:"),
        "English: the teacher's name follows the template's own label; the other labels stay");
    var arLatin = Export(arPage, "Sarah Johnson");
    var enArabic = Export(enPage, "أحمد التميمي");
    Save("ar-latin-name", arLatin); Save("en-arabic-name", enArabic);
    Check(LabelParagraph(arLatin, TeacherNameLine.ArabicLabel)!.InnerText.Contains("\u2066Sarah Johnson\u2069") &&
          LabelParagraph(enArabic, TeacherNameLine.EnglishLabel)!.InnerText.Contains("\u2067أحمد التميمي\u2069"),
        "a name in the other script keeps its own direction (Unicode isolate) without changing the line's direction");
    foreach (var language in new[] { "ar", "en" })
    {
        var page = language == "ar" ? arPage : enPage;
        var label = language == "ar" ? TeacherNameLine.ArabicLabel : TeacherNameLine.EnglishLabel;
        using var template = WordprocessingDocument.Open(Path.Combine(templatesDir, $"lesson-preparation-{language}.docx"), false);
        var original = template.MainDocumentPart!.Document!.Body!.Descendants<Paragraph>().First(p => p.InnerText.Contains(label)).OuterXml;
        var blank = Export(page, null);
        var tooLong = Export(page, new string('ن', TeacherNameLine.MaxLength + 1));
        Check(LabelParagraph(blank, label)!.OuterXml == original && LabelParagraph(tooLong, label)!.OuterXml == original,
            $"{language}: with no known name (or an unrealistic one) the signature line is exactly the template's - nothing guessed or cut");
        Save($"{language}-no-name", blank);
        Save($"{language}-long-name", Export(page, language == "ar" ? "عبد الرحمن بن عبد العزيز بن محمد آل الشيخ" : "Alexandra Catherine Montgomery-Fitzgerald"));
    }
    // Mixed-script science, and the densest answer the keyed contract accepts (to check that it is never cut; it may need two pages).
    var arMixed = With(arabic, "ExplanationTeacher", "- يشتق المعلم العلاقة E = 2.5 × 10³ J ويقارنها بالقيمة 2.5 kJ (Energy).\n- دعم: جدول محلول لحساب v = d / t بوحدة m/s.\n- توسع: مقارنة P = W / Δt لعربتين.");
    var enMixed = With(english, "ExplanationTeacher", "- Derive E = 2.5 × 10³ J and compare it with 2.5 kJ; Δt = 0.5 s.\n- Support: a worked table for v = d / t in m/s.\n- Extension: compare P = W / Δt for two carts (القدرة).");
    var arMixedBytes = Export(Page(arMixed, "ar", "الشغل والقدرة"), "أحمد محمود التميمي");
    var enMixedBytes = Export(Page(enMixed, "en", "Work and power"), "Sarah Johnson");
    Save("ar-mixed-script", arMixedBytes); Save("en-mixed-script", enMixedBytes);
    Check(Plain(FieldText(arMixedBytes, "ExplanationTeacher")) == arMixed["ExplanationTeacher"] && FieldText(enMixedBytes, "ExplanationTeacher") == enMixed["ExplanationTeacher"] &&
          NotationRuns(arMixedBytes, "ExplanationTeacher").Any(r => r.Contains("E = 2.5 × 10³ J")) && NotationRuns(arMixedBytes, "ExplanationTeacher").Any(r => r.Contains("v = d / t")),
        "mixed-script scientific content is exported exactly; in Arabic each equation is its own left-to-right run (Phase 2C notation step), on every line");
    var dense = TeacherStudioParser.PrepareAiKeys.ToDictionary(k => k, k => string.Join("\n", Enumerable.Range(1, 3).Select(i =>
        $"- Point {i} of {k}: students measure force F in newtons and mass m in kilograms, then compute a = F / m for the cart in m/s² carefully.")));
    var arDense = TeacherStudioParser.PrepareAiKeys.ToDictionary(k => k, k => string.Join("\n", Enumerable.Range(1, 3).Select(i =>
        $"- النقطة {i}: يقيس الطلبة القوة F بالنيوتن والكتلة m بالكيلوغرام ثم يحسبون التسارع a = F / m للعربة بوحدة m/s² مع مناقشة النتائج والوحدات.")));
    Check(dense.Values.All(v => v.Length <= TeacherStudioParser.MaxPrepareFieldLength) && arDense.Values.All(v => v.Length <= TeacherStudioParser.MaxPrepareFieldLength),
        "the dense samples are the largest answers the keyed contract accepts (every field within the limit)");
    var enDenseBytes = Export(Page(dense, "en", "Dense sample"), "Sarah Johnson");
    var arDenseBytes = Export(Page(arDense, "ar", "عينة كثيفة"), "أحمد محمود التميمي");
    Save("en-dense-max", enDenseBytes); Save("ar-dense-max", arDenseBytes);
    Check(TeacherStudioParser.PrepareAiKeys.All(k => FieldText(enDenseBytes, k) == dense[k]) && TeacherStudioParser.PrepareAiKeys.All(k => Plain(FieldText(arDenseBytes, k)) == arDense[k]),
        "the densest accepted content is exported in full - never truncated to force one page");
    foreach (var language in new[] { "ar", "en" })
        Check(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(templatesDir, $"lesson-preparation-{language}.docx")))) == hashesBefore[language],
            $"{language}: the approved template file is unchanged by exporting");
}
finally { Directory.Delete(root, true); }

Console.WriteLine(failures == 0 ? $"ALL {passed} CHECKS PASSED" : $"{failures} CHECK(S) FAILED, {passed} passed");
return failures == 0 ? 0 : 1;

static string ArabicTextStem(string word) => Orbit.Ai.Text.ArabicText.Tokenize(word, dropStopWords: false).Single();

sealed class FakeEnvironment(string root) : IWebHostEnvironment
{
    public string WebRootPath { get; set; } = root;
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    public string ApplicationName { get; set; } = "Orbit.Web";
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    public string ContentRootPath { get; set; } = root;
    public string EnvironmentName { get; set; } = "Test";
}
