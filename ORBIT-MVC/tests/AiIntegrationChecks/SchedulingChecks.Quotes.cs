using System.Globalization;
using Orbit.Web.Ai.Scheduling;
using Orbit.Web.Scheduling;

internal static partial class SchedulingChecks
{
    /// <summary>The ten answers of the two live tests of 2026-12-30: the sentence, the quote, the days, the periods, and what must come of it. "=" repeats the sentence as the quote.</summary>
    private const string Recorded = """
        المعلم عبدالله يوم الأحد معطل | = | Sunday | | Su
        المعلمة داليا غير متاحة من الأحد إلى الأربعاء | = | Sunday Monday Tuesday Wednesday | | Su,Mo,Tu,We
        المعلم أحمد يوم الخميس ما بقدر يعطي من الحصة الثانية للرابعة | المعلم [T1] يوم الخميس ما يقدر يعطي من الحصة الثانية للرابعة | Thursday | 2,3,4 | Th:2-4
        المعلمة داليا بدها تخلص بكير يوم الاثنين | = | Monday | 7 | ?
        المعلم عبدالله معطل طول الأسبوع | = | Sunday Monday Tuesday Wednesday Thursday | 1,2,3,4,5,6,7 | *
        المعلمة داليا يوم الاثنين ما بتقدر تعطي الحصة الأولى | = | Monday | 1 | Mo:1
        المعلم أحمد يوم الخميس بده يخلص قبل الحصة الخامسة | = | Thursday | 5,6,7 | Th:5-7
        المعلم أحمد يوم الخميس بده يخلص قبل الحصة الخامسة | المعلم [T1] يوم الخميس [N1] يخلص قبل الحصة الخامسة | Thursday | 5,6,7 | !
        المعلمة داليا غير متاحة من الأحد إلى الأربعاء | = | Sunday Monday Tuesday Wednesday Thursday | | ?
        """;

    /// <summary>Right days and periods with a quote that is not exact: what was written, what was quoted, the right times, and whether the quote says the same.</summary>
    private const string Quotes = """
        عبدالله ما بقدر يداوم الأحد | [T1] ما يقدر يداوم الأحد | Su | yes
        عبدالله ما بقدر يعطي الأولى الأحد | [T1] ما يقدر يعطي الأولى الأحد | Su:1 | yes
        عبدالله ما بعطي أول حصة الاثنين | [T1] ما يعطي أول حصة الاثنين | Mo:1 | yes
        عبدالله معطل من الأحد لغاية الأربعاء | [T1] معطل من الأحد إلى الأربعاء | Su,Mo,Tu,We | yes
        عبدالله مش متاح يوم الاتنين | [T1] غير متاح يوم الاثنين | Mo | yes
        عبدالله غايب الأحد | [T1] معطل الأحد | Su | yes
        عبدالله بده يخلص قبل الخامسة الخميس | [T1] بدو يخلص قبل الخامسة الخميس | Th:5-7 | yes
        عبدالله معطل من الأحد - الأربعاء | [T1] معطلة من الأحد - الأربعاء | Su,Mo,Tu,We | yes
        عبدالله معطل من الأحد - الأربعاء | [T1] معطل من الأحد الأربعاء | Su,Mo,Tu,We | no
        عبدالله ما بقدر يداوم الأحد | [T1] بقدر يداوم الأحد | Su | no
        عبدالله ما بقدر يداوم الأحد | [T1] يقدر يداوم الأحد | Su | no
        عبدالله معطل الأحد | [T1] متاح الأحد | Su | no
        عبدالله معطل الأحد | [T1] غير معطل الأحد | Su | no
        عبدالله معطل الأحد | [T1] معطل الاثنين | Su | no
        عبدالله معطل الأحد | [T2] معطل الأحد | Su | no
        عبدالله معطل الأحد | الأستاذ معطل الأحد | Su | no
        عبدالله معطل الأحد | [T1] معطل كل الأحد | Su | no
        عبدالله معطل الأحد والاثنين | [T1] معطلة الأحد | Su,Mo | no
        عبدالله ما بقدر يعطي من الثانية للرابعة الأحد | [T1] ما يقدر يعطي من الثانية للخامسة الأحد | Su:2-4 | no
        عبدالله ما بقدر يعطي قبل الثالثة الأحد | [T1] ما يقدر يعطي بعد الثالثة الأحد | Su:1-2 | no
        عبدالله ما بقدر يعطي الأولى الأحد | [T1] ما يقدر يحضر الأولى الأحد | Su:1 | no
        عبدالله ما بقدر يداوم الأحد | [T1] ما يقدر يداوم الأحد لأنه مسافر | Su | no
        عبدالله ما بقدر يداوم الأحد | [T1] لا أحد يداوم | Su | no
        عبدالله ما بقدر يداوم الأحد | | Su | no
        """;

    /// <summary>Sentences with a second request that an answer may pass over.</summary>
    private const string TwoRequests = """
        عبدالله معطل الأحد وخلي سمير الخطيب مكانه
        عبدالله معطل الأحد وخلي سمير يداوم
        عبدالله معطل الأحد وداليا بداله
        عبدالله معطل الأحد وقلل الفراغات
        عبدالله معطل الأحد وما في حصص متتالية
        عبدالله ما بقدر يعطي الصف الرابع الأحد
        عبدالله ما بقدر يعطي فيزياء الأحد
        عبدالله ما بقدر يعطي بالفيزياء الأحد
        عبدالله ما بقدر يعطي لغة عربية الأحد
        عبدالله ما بقدر يعطي بالمختبر الأحد
        Abdallah is off on Sunday and Samer Haddad covers for him
        Abdallah is off on Sunday, reduce the gaps
        """;

    private static void QuotesOfModels()
    {
        Verify.Section("Change by instruction: quotes that are not exact, and the recorded answers of both live tests");
        var culture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new("en");
        SchoolFacts School(string first, string second, string third) => new School().Teacher(31, first, 20, Math).Teacher(32, second, 20, Physics).Teacher(33, third, 20, Math).Need(11, Math, 5).Need(11, Physics, 4).Facts();
        var (arabic, english) = (School("عبدالله ناصر", "داليا حداد", "أحمد صالح"), School("Abdallah Nasser", "Dalia Haddad", "Ahmad Saleh"));
        // The first attempt, so an answer that is refused here would cost a second request.
        (InstructionReading? Value, AvailabilityReading? Final) First(string text, string rules, string unsupported = "")
        {
            var request = InstructionRequest.Of(text, text[0] < 128 ? english : arabic, "ar");
            var value = InstructionCheck.Check("{\"rules\":[" + rules + "],\"unsupported\":[" + unsupported + "],\"questions\":[]}", request, false).Value;
            return (value, value is null ? null : AvailabilityCheck.Check(text, value, request.Facts));
        }
        string Sent(string text) => InstructionRequest.Of(text, text[0] < 128 ? english : arabic, "ar").Named.Text;
        static string Quoted(string words) => string.Join(",", words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(word => $"\"{word}\""));

        foreach (var row in Recorded.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('|', StringSplitOptions.TrimEntries)))
        {
            var (value, final) = First(row[0], Rule(row[1] == "=" ? Sent(row[0]) : row[1], "Avoid", "Teacher", "T1", days: Quoted(row[2]), periods: row[3]));
            var good = row[4] switch { "!" => value is null, "?" => final is { Questions.Count: > 0, Away.Count: 0 }, var meant => final is { Questions.Count: 0, Away.Count: 1 } && final.Away.Values.Single() == Meant(meant) };
            Verify.That(good, $"recorded: {row[0]} -> {(value is null ? "refused, asked again" : string.Join(" ", final!.Understood.Concat(final.Questions)))}");
        }
        Verify.That(First("المعلم عبدالله يوم الأحد معطل", "", "{\"source\":\"المعلم [T1] يوم الأحد [N1]\",\"reason\":\"لا يوجد فعل أو تقييد واضح\"}").Final is { Questions.Count: > 0, Away.Count: 0 }, "recorded: an answer without a rule is a question");

        foreach (var row in Quotes.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('|', StringSplitOptions.TrimEntries)))
        {
            string Rules(long mask) => PerDay(mask, row[1]);
            var (mask, wanted) = (Meant(row[2]), row[3] == "yes");
            var (value, final) = First(row[0], Rules(mask));
            Verify.That(wanted ? final is { Questions.Count: 0 } && final.Away.GetValueOrDefault(G(31)) == mask && value!.Rules.All(rule => rule.Note == InstructionRequest.Of(row[0], arabic, "ar").Restore(Sent(row[0]))) : value is null,
                $"{(wanted ? "the same, and the manager's words are kept" : "not the same")}: {row[0]} / {row[1]}");
            if (!wanted) continue;
            // The same quote never carries another reading.
            var all = (1L << 35) - 1;
            var others = new[] { mask | Meant("We"), mask | Meant("Th"), mask & (mask - 1), mask >> 7, mask << 7 & all, all & ~mask, mask | mask << 1 & all }.Where(other => other != mask && other != 0).ToList();
            Verify.That(others.All(other => First(row[0], Rules(other)).Value is null), $"and with {others.Count} wrong readings it is refused");
            var right = Rules(mask);
            Verify.That(First(row[0], right.Replace("\"T1\"", "\"T2\"")).Value is null && First(row[0], right.Replace("\"Avoid\"", "\"Only\"")).Value is null && First(row[0], right.Replace("\"required\":true", "\"required\":false")).Value is null
                && First(row[0], right + "," + Rule(Sent(row[0]), "FewerGaps", "AllTeachers", required: false)).Value is null && First(row[0], right, "{\"source\":\"x\",\"reason\":\"y\"}").Value is null,
                "nor with another teacher, the opposite rule, a wish, a rule more or an unsupported part");
        }

        // Every clear sentence, with one word taken out of the quote, one put in, or the "not" taken away.
        var (tried, taken) = (0, new List<string>());
        foreach (var (text, meant) in Sentences.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(line => line.Split('|', StringSplitOptions.TrimEntries)).Where(row => row.Length > 1 && row[1] != "?").Select(row => (row[0], row[1])))
        {
            var words = Sent(text).Replace("\"", "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var changed = Enumerable.Range(1, System.Math.Max(0, words.Length - 2)).Select(at => string.Join(' ', words.Where((_, i) => i != at))).Append(string.Join(' ', words.Append("[N9]"))).Append(string.Join(' ', words.Append("Thursday"))).Append("not " + string.Join(' ', words));
            foreach (var quote in changed.Where(quote => !Sent(text).Contains(quote)))
            {
                tried++;
                if (First(text, PerDay(Meant(meant), quote)).Value is not null) taken.Add($"{text} / {quote}");
            }
        }
        Verify.That(taken.Count == 0, $"{tried} quotes with a word missing or added are refused " + string.Join(" // ", taken.Take(8)));

        foreach (var text in TwoRequests.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var final = First(text, PerDay(Meant("Su"), Sent(text).Replace("\"", ""))).Final;
            Verify.That(final is { Questions.Count: > 0, Away.Count: 0 }, $"a request that the answer passed over: {text} -> {string.Join(" ", final?.Questions ?? [])}");
        }
        foreach (var text in new[] { "معلم الفيزياء عبدالله معطل الأحد", "عبدالله أستاذ مادة الرياضيات معطل الأحد", "عبدالله معطل الأحد لأن ابنه كريم مريض", "The Physics teacher Abdallah is off on Sunday", "Abdallah is off on Sunday because his daughter Lina is ill" })
            Verify.That(First(text, PerDay(Meant("Su"), Sent(text).Replace("\"", ""))).Final is { Questions.Count: 0 }, "who it is and why is no other request: " + text);
        CultureInfo.CurrentUICulture = culture;
    }

    /// <summary>"Su,Mo:1-3;Th" as periods of the week.</summary>
    private static long Meant(string meant)
    {
        long mask = 0;
        foreach (var part in meant.Split(';'))
        {
            var halves = part.Trim().Split(':');
            foreach (var day in halves[0] == "*" ? ShortDays : halves[0].Split(','))
                foreach (var run in halves.Length == 1 ? ["1-7"] : halves[1].Split(','))
                    for (var period = run[0] - '0'; period <= run[^1] - '0'; period++) mask |= 1L << WeekGrid.Slot(Array.IndexOf(ShortDays, day), period);
        }
        return mask;
    }

    /// <summary>What a model would answer for these periods: one rule for each day.</summary>
    private static string PerDay(long mask, string source)
    {
        var rules = new List<string>();
        for (var day = 0; day < 5; day++)
        {
            var periods = new List<int>();
            for (var period = 1; period <= 7; period++) if (WeekGrid.Has(mask, WeekGrid.Slot(day, period))) periods.Add(period);
            if (periods.Count > 0) rules.Add(Rule(source, "Avoid", "Teacher", "T1", days: "\"" + WeekDays[day] + "\"", periods: periods.Count == 7 ? "" : string.Join(",", periods)));
        }
        return string.Join(",", rules);
    }
}
