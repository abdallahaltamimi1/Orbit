using System.Text;
using System.Text.RegularExpressions;
using Orbit.Ai.Text;
using Orbit.Web.Scheduling;

namespace Orbit.Web.Ai.Scheduling;

/// <summary>What was found in an instruction. Question: what the manager must make clear first; then nothing is sent to a model.</summary>
public sealed record NamedText(string Text, IReadOnlyDictionary<string, Guid> Labels, string? Question = null);

/// <summary>
/// Replaces the names of teachers with labels before an instruction leaves ORBIT:
/// <code>"لا تعطِ أحمد سالم الحصة السابعة"  ->  "لا تعطِ [T1] الحصة السابعة",  T1 = the id of the teacher</code>
/// The model therefore never learns who it is about. A name that fits two teachers, or none, becomes a question and is never guessed.
/// </summary>
public static partial class TeacherNames
{
    [GeneratedRegex(@"[\p{L}\p{M}ـ]+")] private static partial Regex Word();
    /// <summary>Addresses and long numbers have no place in a scheduling instruction.</summary>
    [GeneratedRegex(@"@|https?:|(?:\p{Nd}[\s-]?){7,}")] private static partial Regex Contact();

    // After these words a name follows: "Mr Ahmad", "الأستاذ أحمد". "معلم" can also be followed by a subject or an ordinary word.
    private static readonly HashSet<string> Titles = Plain("الأستاذ الأستاذة أستاذ أستاذة للأستاذ للأستاذة والأستاذ والأستاذة الدكتور الدكتورة السيد السيدة الآنسة mr mrs ms miss dr sir");
    private static readonly HashSet<string> Teacher = Plain("المعلم المعلمة للمعلم للمعلمة والمعلم والمعلمة المدرس للمدرس teacher");
    // Ordinary words of an instruction that are also names or look like one after normalisation ("على" and "علي").
    private static readonly HashSet<string> Ordinary = Plain("""
        على علي في من الى عن مع كل اي يوم ايام اول اخر ثاني ثالث رابع خامس سادس سابع حصة حصه حصص الحصة الحصص احد الاحد اثنين الاثنين ثلاثاء الثلاثاء اربعاء الاربعاء خميس الخميس جمعة الجمعة
        سعيد هو هي الذي التي نفسه نفسها الواحد الواحدة لا ما ان او ثم قبل بعد بين غير فقط اكثر اقل حسب شعبة صف مادة مواد مختبر المختبر معلم معلمة مدرسة المدرسة الشعبة الصف المادة ليس يجب يمكن يدرس تدرس يأخذ تأخذ متفرغ جديد
        the a an of in on at for to and or not no any each every all who that this one same is are has have should must can may only day days period periods class classes grade section subject lab room week april june
        """);

    /// <summary>
    /// Words of a scheduling instruction for the mask that hides everybody else (<see cref="InstructionRequest"/>). The words above that are also first names (سعيد، خميس، June) are left out, because here
    /// nothing else would stop them.
    /// </summary>
    internal static HashSet<string> Sayable(SchoolFacts facts) => Said.GetValue(facts, static facts => [.. Ordinary.Except(Plain("سعيد جمعة خميس علي april june")), .. Spoken, .. SpokenWords.All, .. Teacher, .. Titles.Except(Plain("السيد")), .. facts.Subjects.Values.SelectMany(s => WordsOf(s.Name + " " + s.StoredName)), .. facts.Grades.Values.SelectMany(WordsOf)]);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SchoolFacts, HashSet<string>> Said = [];
    private static readonly HashSet<string> Spoken = Plain("""
        نصاب نصابه أنصبة أنصبتهم أنصبته متتالية متتاليتين متتاليات متتابعة متتابعتين متفرقة متباعدة صباحية مبكرة متأخرة بالتساوي بالتناوب تناوب فجوة فجوات فراغات فارغة الفارغة تفريغ فرغ تفرغ أولوية اجعل خلي خل قلل خفف ركز وزع باعد اجمع
        تعط تعطي تعطوا تضع تجعل تكون ملعب مشغل مسرح مسبح مصلى أولى ثانية ثالثة الرابعة للرابعة بالرابعة والرابعة خامسة سادسة سابعة الحصتين حصتين الدوام مشغولة متاحة
        sunday monday tuesday wednesday thursday friday saturday consecutive consecutively evenly equally alternate alternating spread avoid back gap gaps gym workshop laboratory free earliest latest morning afternoon workload workloads quota mandatory optional preferably possible
        """);

    private static HashSet<string> Plain(string words) => [.. words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(ArabicText.Normalize)];

    public static NamedText Replace(string text, SchoolFacts facts)
    {
        if (Contact().IsMatch(text))
            return new(text, NoLabels, ServerText.Say("احذف الأرقام الطويلة والروابط والعناوين من التعليمات.", "Remove long numbers, links and addresses from the instruction."));
        var teachers = facts.Teachers.Values.Where(t => t.Active).Select(t => (t.Id, t.Name, Parts: Parts(t.Name))).ToList();
        var school = Vocabulary(facts);
        var known = teachers.SelectMany(t => t.Parts).ToHashSet();
        var words = Word().Matches(text).Select(m => (m.Index, m.Length, Text: ArabicText.Normalize(m.Value))).ToList();
        var labels = new Dictionary<string, Guid>();
        var result = new StringBuilder();
        var copied = 0;

        for (var at = 0; at < words.Count; at++)
        {
            // "أ. أحمد" is a title; the "أ" of "الشعبة أ" is not.
            var called = at > 0 && (Titles.Contains(words[at - 1].Text) || words[at - 1].Length == 1 && text[words[at - 1].Index + 1] == '.');
            var titled = called || at > 0 && Teacher.Contains(words[at - 1].Text);
            var first = NamePart(words[at].Text, known);
            if (first is null || !titled && (Ordinary.Contains(words[at].Text) || Ordinary.Contains(first) || school.Contains(first)))
            {
                // "الأستاذ سامر" when nobody of this name teaches here. "المعلم الذي" and "معلم الرياضيات" are not names.
                if (called && first is null && !IsOrdinary(words[at].Text, school))
                    return Ask(ServerText.Say($"لم نجد معلمًا باسم «{Shown(at, 1)}» في مدرستك. اكتب الاسم كما يظهر في قائمة المعلمين.", $"No teacher named \"{Shown(at, 1)}\" was found in your school. Write the name as the teacher list shows it."));
                continue;
            }
            // The longest run of words that all belong to the name of one teacher.
            var fitting = teachers.Where(t => t.Parts.Contains(first)).ToList();
            var end = at + 1;
            while (end < words.Count && IsGap(text, words[end - 1].Index + words[end - 1].Length, words[end].Index) && fitting.Where(t => t.Parts.Contains(words[end].Text)).ToList() is { Count: > 0 } narrower)
                (fitting, end) = (narrower, end + 1);
            // Somebody else's family name follows: "أحمد خالد" when only "أحمد سالم" teaches here.
            if (end < words.Count && known.Contains(words[end].Text) && !IsOrdinary(words[end].Text, school) && IsGap(text, words[end - 1].Index + words[end - 1].Length, words[end].Index) && !Titles.Contains(words[end].Text) && !Teacher.Contains(words[end].Text) && end - at == 1 && !words[end].Text.StartsWith('و'))
                return Ask(ServerText.Say($"لم نجد معلمًا باسم «{Shown(at, 2)}». اكتب الاسم كما يظهر في قائمة المعلمين.", $"No teacher named \"{Shown(at, 2)}\" was found. Write the name as the teacher list shows it."));
            if (fitting.Count > 1)
                return Ask(ServerText.Say($"أي معلم تقصد بـ «{Shown(at, end - at)}»؟ {string.Join("، ", fitting.Take(5).Select(t => t.Name))}. اكتب الاسم كاملًا.",
                    $"Which teacher do you mean by \"{Shown(at, end - at)}\"? {string.Join(", ", fitting.Take(5).Select(t => t.Name))}. Write the full name."));

            var label = labels.FirstOrDefault(l => l.Value == fitting[0].Id).Key ?? "T" + (labels.Count + 1);
            labels[label] = fitting[0].Id;
            // A prefix such as "لـ" (to) belongs to the sentence and stays.
            result.Append(text, copied, words[at].Index - copied).Append(words[at].Text.Length > first.Length ? words[at].Text[..^first.Length] + " " : "").Append('[').Append(label).Append(']');
            copied = words[end - 1].Index + words[end - 1].Length;
            at = end - 1;
        }
        return new(result.Append(text, copied, text.Length - copied).ToString(), labels);

        string Shown(int from, int count)
        {
            var last = words[Math.Min(words.Count, from + count) - 1];
            return text[words[from].Index..(last.Index + last.Length)];
        }
        NamedText Ask(string question) => new(text, NoLabels, question);
    }

    /// <summary>True when a text still holds a part of a teacher's name. The last look before it is sent, and for the names of classes and rooms.</summary>
    public static bool Names(string text, SchoolFacts facts)
    {
        var known = facts.Teachers.Values.SelectMany(t => Parts(t.Name)).ToHashSet();
        var school = facts.Subjects.Values.SelectMany(s => WordsOf(s.Name + " " + s.StoredName)).Concat(facts.Grades.Values.SelectMany(WordsOf)).ToHashSet();
        return WordsOf(text).Any(word => !Ordinary.Contains(word) && NamePart(word, known) is { } part && !Ordinary.Contains(part) && !school.Contains(part) && !school.Contains(word));
    }

    /// <summary>Puts the names back into a text for the manager.</summary>
    public static string Restore(string text, IReadOnlyDictionary<string, Guid> labels, SchoolFacts facts) =>
        labels.OrderByDescending(l => l.Key.Length).Aggregate(text, (now, label) => Regex.Replace(now, $@"\[{label.Key}\]|\b{label.Key}\b", facts.Teachers[label.Value].Name.Replace("$", "$$")));

    private static readonly IReadOnlyDictionary<string, Guid> NoLabels = new Dictionary<string, Guid>();
    private static List<string> WordsOf(string text) => [.. Word().Matches(text).Select(m => ArabicText.Normalize(m.Value))];
    private static HashSet<string> Parts(string name) => [.. WordsOf(name).Where(word => word.Length > 1 && !Titles.Contains(word))];
    private static HashSet<string> Vocabulary(SchoolFacts facts) =>
        [.. facts.Subjects.Values.SelectMany(s => WordsOf(s.Name + " " + s.StoredName)).Concat(facts.Grades.Values.SelectMany(WordsOf)).Concat(facts.Sections.Values.SelectMany(s => WordsOf(s.Name)))];

    private static bool IsOrdinary(string word, HashSet<string> school) =>
        word.Length < 3 || Ordinary.Contains(word) || school.Contains(word) || school.Contains("ال" + word) || word.StartsWith("ال") && (school.Contains(word[2..]) || Ordinary.Contains(word[2..]));

    /// <summary>The part of a word that is a name: "لاحمد" holds "احمد".</summary>
    private static string? NamePart(string word, HashSet<string> known) =>
        known.Contains(word) ? word : word.Length > 3 && word[0] is 'ل' or 'و' or 'ب' && known.Contains(word[1..]) ? word[1..] : null;

    private static bool IsGap(string text, int from, int to) => string.IsNullOrWhiteSpace(text[from..to]) || text[from..to].Trim() is "-";
}
