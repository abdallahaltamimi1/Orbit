using System.Text.RegularExpressions;
using Orbit.Ai.Text;
using Orbit.Web.Scheduling;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Ai.Scheduling;

/// <param name="Away">The new unavailable periods of each teacher. Empty when something must be made clear first.</param>
/// <param name="Understood">What was understood, one sentence for each teacher.</param>
/// <param name="Questions">What the manager must make clear. Then nothing is generated, not even for the parts that are clear.</param>
public sealed record AvailabilityReading(Dictionary<Guid, long> Away, IReadOnlyList<string> Understood, IReadOnlyList<string> Questions);

/// <summary>
/// Turns the rules that a model read into unavailable periods for the solver:
/// <code>"Dalia cannot teach the first period on Monday"  ->  Avoid, Teacher, Monday, 1  ->  bit 7</code>
/// The model is not believed: the teachers, days and periods of a rule are compared with the manager's own words and with the school week. Whatever does not fit
/// becomes a question.
/// </summary>
public static partial class AvailabilityCheck
{
    [GeneratedRegex(@"\[(T\d+)\]")] private static partial Regex Label();
    /// <summary>Where the words about the next teacher begin: "…، ويجب أن ينتهي [T2]".</summary>
    [GeneratedRegex(@"[،,.؛;\n]|(?<!\S)(?:and\b|و)", RegexOptions.IgnoreCase | RegexOptions.RightToLeft)] private static partial Regex Joint();

    public static AvailabilityReading Check(string instruction, InstructionReading reading, SchoolFacts facts)
    {
        var questions = reading.Questions.Concat(reading.Unsupported.Select(part => $"{part.Source}: {part.Reason}")).ToList();
        var named = TeacherNames.Replace(instruction, facts);
        var away = new Dictionary<Guid, long>();
        var read = new Dictionary<(TargetKind, Guid?), long>();
        foreach (var rule in reading.Rules)
        {
            if (rule.Kind is not (RuleKind.Avoid or RuleKind.Only) || rule.Target is not (TargetKind.Teacher or TargetKind.SubjectTeachers or TargetKind.AllTeachers))
            {
                questions.Add(Say($"«{rule.Note}»: هنا يمكن تعديل أوقات توفر المعلمين فقط.", $"\"{rule.Note}\": only the times when teachers are available can be changed here."));
                continue;
            }
            if (!rule.Required)
            {
                questions.Add(Say($"«{rule.Note}»: هل هذا إلزامي؟ اكتب مثلًا: «غير متاح».", $"\"{rule.Note}\": is this mandatory? Write for example \"is unavailable\"."));
                continue;
            }
            // "Only on Thursday in periods 1 to 4" would close every other day too. That is rarely meant.
            if (rule is { Kind: RuleKind.Only, Days: not 0, Periods: not 0 })
            {
                questions.Add(Say($"«{rule.Note}»: هل بقية الأيام متاحة أم لا؟ اكتب الأوقات غير المتاحة.", $"\"{rule.Note}\": are the other days available or not? Write the times that are not available."));
                continue;
            }
            var closed = WeekGrid.List(facts.Week.Open).Where(slot => !rule.Allows(slot)).Aggregate(0L, (mask, slot) => mask | 1L << slot);
            var said = PlanRules.Describe(rule, facts);
            if (closed == 0) questions.Add(Say($"{said}: لا توجد هذه الحصة في أسبوع المدرسة.", $"{said}: the school week has no such period."));
            else read[(rule.Target, rule.TargetId)] = read.GetValueOrDefault((rule.Target, rule.TargetId)) | closed;
            foreach (var teacher in facts.TeachersOf(rule)!.Where(id => facts.Teachers[id].Active)) away[teacher] = away.GetValueOrDefault(teacher) | closed;
        }
        // The sentence itself is read a second time, without the model. Only what both read the same way is used.
        foreach (var (target, closed) in read)
        {
            var stated = StatedTimes.Read(Words(named, target.Item1 == TargetKind.Teacher ? target.Item2 : null, read.Count == 1, [.. reading.Rules.Where(rule => (rule.Target, rule.TargetId) == target).Select(rule => rule.Note ?? "")], facts), facts.Week);
            if (stated.Question is { } open) questions.Add(open);
            else if (stated.Closed != closed)
                questions.Add(Say($"جملتك تعني: {Times(stated.Closed!.Value, facts)}. لكن القراءة الآلية كانت: {Times(closed, facts)}. لم يتغير شيء. أعد المحاولة، أو اكتب الأيام والحصص غير المتاحة واحدًا واحدًا.",
                    $"Your sentence means: {Times(stated.Closed!.Value, facts)}. It was read as: {Times(closed, facts)}. Nothing was changed. Try again, or write the unavailable days and periods one by one."));
        }
        if (questions.Count == 0)
        {
            // Nobody may be left out without a word.
            foreach (var teacher in named.Labels.Values.Where(id => !away.ContainsKey(id)))
                questions.Add(Say($"ما المطلوب للمعلم {facts.Teachers[teacher].Name}؟ اكتب اليوم والحصة.", $"What is needed for {facts.Teachers[teacher].Name}? Write the day and the period."));
            // Nor may another request: "... وخلي سمير مكانه". An answer that reports it has already become a question above.
            if (Other(named.Text, instruction, facts) is { } other)
                questions.Add(Say($"في جملتك طلب آخر: «{other}». هنا يمكن تعديل أوقات توفر المعلمين فقط. احذفه واكتب الأوقات غير المتاحة وحدها.", $"Your sentence holds another request: \"{other}\". Only the times when teachers are available can be changed here. Remove it and write only the unavailable times."));
            if (away.Count == 0 && questions.Count == 0) questions.Add(Say("اكتب اسم المعلم واليوم والحصة.", "Write the teacher's name, the day and the period."));
        }
        return questions.Count > 0 ? new([], [], [.. questions.Distinct().Take(4)]) : new(away, [.. away.Select(row => Describe(row.Key, row.Value, facts))], []);
    }

    // Somebody who takes over, the shape of a timetable, a class or a room.
    private static readonly HashSet<string> Others = Set("""
        بدل بداله بدالها بدله بدلها بديل بديلة مكانه مكانها محله محلها يغطي تغطي بغطي بتغطي بيغطي cover covers covering replace replaces replacing substitute substitutes instead swap
        فراغ فراغات فجوة فجوات متتالية متتاليات متتاليتين متتابعة متباعدة متفرقة gap gaps consecutive consecutively evenly
        صف الصف للصف بالصف شعبة الشعبة للشعبة قاعة القاعة مختبر المختبر grade section classroom room lab
        """), Giving = Set("خلي خلو خلوا اعطي اعطو اعطوا حط حطو حطوا let give"), Titles = Set("معلم معلمة المعلم المعلمة مدرس مدرسة المدرس المدرسة استاذ استاذة الاستاذ الاستاذة teacher");
    private static HashSet<string> Set(string words) => [.. words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(ArabicText.Normalize)];

    /// <summary>The first words of the sentence that ask for something else than a teacher's time, or null: a substitute, gaps, a class, a room, a subject ("معلم الفيزياء" only says who it is).</summary>
    private static string? Other(string text, string instruction, SchoolFacts facts)
    {
        var words = StatedTimes.WordsOf(text);
        var plain = words.ConvertAll(Plain);
        var subjects = facts.Subjects.Values.SelectMany(s => new[] { s.Name, s.StoredName }).Select(name => StatedTimes.WordsOf(name ?? "").ConvertAll(word => NoArticle(Plain(word)))).Where(name => name.Count > 0).ToList();
        for (var at = 0; at < words.Count; at++)
        {
            var forms = Forms(plain[at]);
            if (forms.Any(form => Others.Contains(form) || Others.Contains(NoArticle(form)))) return words[at];
            if (at > 0 && Titles.Contains(plain[at - 1]) || at > 1 && plain[at - 1] == "ماده" && Titles.Contains(plain[at - 2])) continue;
            foreach (var name in subjects)
            {
                var end = at + name.Count;
                if (end > words.Count || !forms.Any(form => NoArticle(form) == name[0]) || end < words.Count && plain[end] == "teacher") continue;
                if (!Enumerable.Range(1, name.Count - 1).Any(i => NoArticle(plain[at + i]) != name[i])) return string.Join(' ', words.Skip(at).Take(name.Count));
            }
        }
        // "خلي سمير يداوم": somebody who is hidden from the model gets a task.
        var sent = StatedTimes.WordsOf(InstructionRequest.Of(instruction, facts, "ar").Named.Text);
        for (var at = 1; at < sent.Count; at++) if (sent[at].StartsWith("[N", StringComparison.Ordinal) && Forms(Plain(sent[at - 1])).Any(Giving.Contains)) return sent[at - 1];
        return null;

        static string Plain(string word) => ArabicText.Normalize(word).ToLowerInvariant();
        static string NoArticle(string word) => word.Length > 4 && word.StartsWith("ال", StringComparison.Ordinal) ? word[2..] : word;
        // The word, and without "and", "in" or "for" in front: وبالفيزياء، للفيزياء.
        static List<string> Forms(string word)
        {
            var forms = new List<string> { word };
            if (word.Length > 3 && word[0] is 'و' or 'ف') forms.Add(word[1..]);
            foreach (var form in forms.ToArray()) if (form.Length > 4 && form[0] is 'ب' or 'ل') forms.Add(form.StartsWith("لل", StringComparison.Ordinal) ? form[2..] : form[1..]);
            return forms;
        }
    }

    /// <summary>"Dalia: Monday, period 1; Thursday, all day".</summary>
    public static string Describe(Guid teacher, long mask, SchoolFacts facts) => $"{facts.Teachers.GetValueOrDefault(teacher)?.Name}: {Times(mask, facts)}";

    private static string Times(long mask, SchoolFacts facts) => string.Join(Say("؛ ", "; "),
        Enumerable.Range(0, WeekGrid.Days).Select(day => (Day: day, Open: facts.Week.OpenOn(day).ToList())).Select(row => (row.Day, row.Open, Closed: row.Open.Where(slot => WeekGrid.Has(mask, slot)).ToList()))
            .Where(row => row.Closed.Count > 0).Select(row => WeekGrid.DayName(row.Day) + (row.Closed.Count == row.Open.Count ? Say("، طوال اليوم", ", all day")
                : Say("، الحصة ", row.Closed.Count == 1 ? ", period " : ", periods ") + string.Join(Say("، ", ", "), row.Closed.Select(WeekGrid.Period)))));

    /// <summary>
    /// The words of the instruction that are about one teacher. With one teacher that is all of it. With several it is what stands behind the name, up to the words that lead to the next one:
    /// "[T1] معطل الأحد، ويجب أن ينتهي [T2] قبل الخامسة". Teachers without words of their own share the next ones: "[T1] و[T2] معطلان الأحد".
    /// </summary>
    private static string Words(NamedText named, Guid? teacher, bool alone, IReadOnlyList<string> notes, SchoolFacts facts)
    {
        var labels = Label().Matches(named.Text).ToList();
        if (alone && named.Labels.Count <= 1 || teacher is null && alone) return named.Text;
        if (teacher is null) return string.Join(". ", notes.Distinct().Select(note => TeacherNames.Replace(note, facts).Text));
        var parts = new List<(Guid Id, string Text)>();
        var from = 0;
        for (var at = 0; at < labels.Count; at++)
        {
            var (behind, next) = (labels[at].Index + labels[at].Length, at + 1 < labels.Count ? labels[at + 1].Index : named.Text.Length);
            // The last joint in front of the next name, unless a time stands behind it.
            var end = at + 1 < labels.Count && Joint().Match(named.Text[behind..next]) is { Success: true } joint && !StatedTimes.HasTimes(named.Text[(behind + joint.Index)..next]) ? behind + joint.Index : next;
            parts.Add((named.Labels[labels[at].Groups[1].Value], named.Text[from..end]));
            from = end;
        }
        var own = parts.Select((part, at) => (part.Id, Text: new[] { part }.Concat(parts.Skip(at + 1)).Concat(parts.Take(at).Reverse()).Select(p => p.Text).FirstOrDefault(StatedTimes.HasTimes)));
        return string.Join(". ", own.Where(part => part.Id == teacher && part.Text is not null).Select(part => part.Text).Distinct());
    }
}
