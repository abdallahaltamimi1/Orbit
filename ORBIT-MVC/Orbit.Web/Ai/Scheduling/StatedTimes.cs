using System.Text.RegularExpressions;
using Orbit.Ai.Text;
using Orbit.Web.Scheduling;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Ai.Scheduling;

/// <summary>
/// The unavailable periods that a sentence states by itself, read without a model:
/// <code>"معطل من الأحد لغاية الأربعاء"  ->  Sunday to Wednesday      "بده يخلص قبل الخامسة الخميس"  ->  Thursday, 5 to 7</code>
/// It is only a check. <see cref="AvailabilityCheck"/> compares it with what the model read: when both agree the reading is used, when they differ, or when the words leave something open,
/// the manager is asked. It never replaces the reading of the model.
/// </summary>
/// <param name="Closed">The unavailable periods, or null when <paramref name="Question"/> says what is not clear.</param>
public sealed partial record StatedTimes(long? Closed, string? Question)
{
    [GeneratedRegex(@"\[[TN]\d+\]|\p{Nd}+|[\p{L}\p{M}ـ]+|[-–—:.؛;\n]")] private static partial Regex Token();
    [GeneratedRegex(@"n['’]t\b", RegexOptions.IgnoreCase)] private static partial Regex Not();

    private static readonly Dictionary<string, int> DayWords = Table("sunday sundays sun الأحد أحد الحد", "monday mondays mon الاثنين الإثنين الاتنين التنين اثنين اتنين تنين", "tuesday tuesdays tue الثلاثاء ثلاثاء الثلاثا الثلثاء التلاتا التلات التلاتاء تلاتا",
        "wednesday wednesdays wed الأربعاء أربعاء الأربعا أربعا", "thursday thursdays thu الخميس خميس");
    /// <summary>Which one: "الثالثة", "third".</summary>
    private static readonly Dictionary<string, int> Ordinals = Table("first الأولى الأول أولى أول", "second الثانية الثاني ثانية ثاني التانية التاني تانية تاني", "third الثالثة الثالث ثالثة ثالث التالتة التالت تالتة تالت", "fourth الرابعة الرابع رابعة رابع",
        "fifth الخامسة الخامس خامسة خامس", "sixth السادسة السادس سادسة سادس", "seventh السابعة السابع سابعة سابع");
    /// <summary>How many: "ثلاث حصص". Behind "period" it is one of them as well: "period three".</summary>
    private static readonly Dictionary<string, int> Counts = Table("one واحدة", "two ثنتين اثنتين تنتين", "three ثلاث ثلاثة تلات تلت تلاتة", "four أربع أربعة", "five خمس خمسة", "six ست ستة", "seven سبع سبعة");
    private static readonly HashSet<string>
        Period = Set("period lesson class حصة الحصة"), Several = Set("periods lessons classes حصص الحصص"), Pair = Set("حصتين الحصتين"), Places = Set("grade section room صف الصف للصف شعبة الشعبة للشعبة قاعة القاعة مدرسة المدرسة بمدرسة"), Another = Set("ثاني ثانية تاني تانية second"),
        Last = Set("last final آخر الأخيرة الأخير أخيرة"), LastTwo = Set("الأخيرتين أخيرتين"), FirstTwo = Set("الأوليين الأولتين الأوليتين أوليين أولتين"),
        Until = Set("until till to through thru إلى حتى لغاية لحد لعند لحتى"), Between = Set("between بين"), Before = Set("before قبل"), After = Set("after بعد"), From = Set("from من"), Onwards = Set("onwards onward وطالع فصاعدا وجاي"),
        Denial = Set("not never no without ما مش مو موش مهو مهوش مانه لا لن لم ليس ليست غير بدون بلا بلاش عدم ممنوع ممنوعة avoid لأ"), Only = Set("only solely فقط حصرا بس"), But = Set("but however لكن بس"), Except = Set("except excluding باستثناء إلا عدا ماعدا"),
        Every = Set("every each all any whole entire كل طول طوال جميع أي"), DayWord = Set("day يوم اليوم days أيام الأيام يومين"), Week = Set("week الأسبوع الأيام أيام days"), Whole = Set("كامل كاملا كاملة كله كلو كلها entirely fully"), Always = Set("everyday daily always يوميا دايما دائما"),
        Dated = Set("today tomorrow بكرا بكره"), Weekend = Set("friday fridays saturday saturdays الجمعة السبت weekend"), Vague = Set("early late earlier later morning mornings afternoon afternoons noon midday بكير مبكرا مبكر متأخر متأخرة متأخرا بدري الصبح صباحا الصباح الظهر الضهر ظهرا العصر عصرا"),
        Half = Set("half نص نصف"), Clock = Set("الساعة ساعة at am pm clock"), Free = Set("free clear فاضي فاضية فارغ متفرغ متفرغة"), Taking = Set("excuse excused exempt exempted relieve remove"), Must = Set("يجب لازم يفضل بفضل should must");
    private static readonly HashSet<string> Known = [.. DayWords.Keys, .. Ordinals.Keys, .. Period, .. Several, .. Pair, .. Last, .. LastTwo, .. FirstTwo, .. Until, .. Between, .. Before, .. After, .. From, .. Denial, .. Only, .. But, .. Vague, .. Free, .. DayWord, .. Every];
    private static readonly string[] Keeping = ["خلي", "خلو", "اترك", "اجعل", "keep", "leave", "make", "give", "must", "should", "need", "want"], TakingArabic = ["اعف", "معف", "شيل", "استثن", "خفف"];

    /// <summary>One part of a day: Is (from A to B), or everything before, after, from or until A. 0 is the last period of the day and -1 the one before it.</summary>
    private enum Where { Is, Before, After, From, Until }
    private sealed record Part(Where Where, int A, int B);

    /// <summary>Words that belong together: what is said (available or not), for which days and which periods.</summary>
    private sealed class Said
    {
        public bool Off, On, Leaves, Comes, Stays, Only, Vague, EveryDay, WholeDay, Except;
        public int Days, OtherDays;
        public List<Part> Parts = [], OtherParts = [];
        public string? Problem;
        public bool HasStatus => Off || On || Leaves || Comes || Stays;
        public bool HasDays => Days != 0 || EveryDay;
        public bool HasParts => Parts.Count > 0 || WholeDay;
        public bool IsEmpty => !HasDays && !HasParts && !Except && !Vague && Problem is null;
        /// <summary>The kinds of words in the order they came, each one once: a kind that comes back begins a new statement, as in "الأحد معطل والاثنين متاح".</summary>
        public string Order = "";
    }

    public static StatedTimes Read(string text, SchoolWeek week)
    {
        var groups = Groups(text);
        if (groups.FirstOrDefault(g => g.Problem is not null) is { } unclear) return new(null, unclear.Problem);
        long closed = 0, open = 0;
        for (var at = 0; at < groups.Count; at++)
        {
            var said = groups[at];
            var status = said;
            if (!said.HasStatus)
            {
                if (groups.Take(at).LastOrDefault(g => g.HasStatus) is { } before)
                {
                    // "الأحد الحصة الأولى والاثنين": the whole Monday, or its first period?
                    if (before.HasParts != said.HasParts) return new(null, Unclear);
                    status = before;
                }
                else status = groups.Skip(at).FirstOrDefault(g => g.HasStatus) ?? said;
            }
            if (!said.HasDays && !(said.Except && said.OtherDays != 0) && groups.Any(g => g.Days != 0)) return new(null, Unclear);
            if (!said.HasDays && !said.HasParts && !said.Except) return new(null, said.Vague ? FromWhich : NoDay);
            var (mask, claims, question) = Times(said, status, week);
            if (question is not null) return new(null, question);
            closed |= mask;
            open |= claims;
        }
        if (groups.Count == 0) return new(null, NoDay);
        if ((closed & open) != 0) return new(null, Contradiction);
        // "يوصل بعد الخامسة ويطلع قبل الثالثة": nobody said that the day is off, but nothing of it is left.
        if (groups.Count > 1 && groups.All(g => g.Parts.Count > 0) && Enumerable.Range(0, WeekGrid.Days).Any(day => week.OpenOn(day).Any() && week.OpenOn(day).All(slot => WeekGrid.Has(closed, slot)))) return new(null, Contradiction);
        return closed == 0 && open != 0 ? new(null, Rest) : new(closed, null);
    }

    /// <summary>What one statement closes, and what it calls available.</summary>
    private static (long Closed, long Open, string? Question) Times(Said said, Said status, SchoolWeek week)
    {
        var days = said.Days == 0 ? 31 : said.Days;
        var all = Slots(days, []);
        var named = Slots(days, said.Parts);
        var related = said.Parts.Count > 0 && said.Parts.All(part => part.Where != Where.Is);
        if (said.Except)
        {
            if (said.OtherDays == 0 && said.OtherParts.Count == 0) return (0, 0, Unclear);
            // "ما بيجي إلا الأحد بعد الثالثة": is Sunday the only day, or is it about Sunday?
            if (status.Off && !said.HasDays && !said.HasParts && said.OtherDays != 0 && said.OtherParts.Count > 0) return (0, 0, Unclear);
            var others = Slots(said.OtherDays == 0 ? days : said.OtherDays, said.OtherParts);
            return status.Off ? (named & ~others, 0, null) : status.On ? (others, 0, null) : (0, 0, Unclear);
        }
        if (said.Vague && said.Parts.Count == 0) return (0, 0, FromWhich);
        if (status.Off)
        {
            if (status.Leaves && said.Parts.Count > 0) return (0, 0, Unclear);
            // "ما بقدر يضل للسابعة": the seventh is too late, not everything until it.
            return (status.Stays && said.Parts is [{ Where: Where.Until } until] ? Slots(days, [until with { Where = Where.From }]) : named, 0, null);
        }
        if (status.Leaves)
            return said.Parts is [{ Where: Where.Before or Where.From } leaves] ? (Slots(days, [leaves with { Where = Where.From }]), 0, null) : said.Parts is [{ Where: Where.After }] ? (named, 0, null) : (0, 0, FromWhich);
        if (status.Comes && said.Parts.Count > 0)
            return said.Parts is [{ Where: Where.After or Where.From } comes] ? (all & ~Slots(days, [comes]), 0, null)
                : said.Parts is [{ Where: Where.Is } at] && at.A == at.B ? (Slots(days, [at with { Where = Where.Before }]), 0, null) : (0, 0, Unclear);
        if (status.On || status.Comes || status.Stays)
        {
            if (status.Only || said.Only)
                return said.Days != 0 && said.Parts.Count > 0 ? (0, 0, Rest) : (Slots(31, []) & ~named, 0, null);
            return related ? (all & ~named, 0, null) : said.HasParts || said.Days != 0 ? (0, named, null) : (0, 0, null);
        }
        // Nothing here says whether the teacher is available, so it is the model's reading. "Before" and "after" would need to know.
        return related ? (0, 0, Unclear) : (named, 0, null);

        long Slots(int wanted, IReadOnlyList<Part> parts)
        {
            long mask = 0;
            foreach (var day in Enumerable.Range(0, WeekGrid.Days).Where(day => (wanted >> day & 1) == 1))
            {
                var last = week.PeriodsPerDay[day];
                int Number(int n) => n > 0 ? n : last + n;
                bool Holds(Part part, int p) => part.Where switch
                {
                    Where.Is => p >= Number(part.A) && p <= Number(part.B), Where.Before => p < Number(part.A), Where.After => p > Number(part.A), Where.From => p >= Number(part.A), _ => p <= Number(part.A)
                };
                var periods = Enumerable.Range(1, last).ToList();
                // "بعد الثانية وقبل الخامسة" is what lies between. "قبل الثانية وبعد الخامسة" has nothing between, so it is both ends.
                var between = parts.Count > 1 && parts.All(part => part.Where != Where.Is) ? periods.Where(p => parts.All(part => Holds(part, p))).ToList() : [];
                foreach (var p in parts.Count == 0 ? periods : between.Count > 0 ? between : periods.Where(p => parts.Any(part => Holds(part, p)))) mask |= 1L << WeekGrid.Slot(day, p);
            }
            return mask & week.Open;
        }
    }

    /// <summary>
    /// True when two words mean the same for a sentence about times: one day (الاتنين، الاثنين), one number (الثانية، التانية), one kind of small word (لغاية، إلى), or the same said by
    /// <see cref="SpokenWords.SaySame"/>. Any other two words are different, however alike they look.
    /// </summary>
    internal static bool SaySame(string one, string other)
    {
        (one, other) = (Digits(ArabicText.Normalize(one).ToLowerInvariant()), Digits(ArabicText.Normalize(other).ToLowerInvariant()));
        if (one == other) return true;
        if (one[0] == '[' || other[0] == '[') return false;
        if (DayOf(one, out var until) is { } day) return DayOf(other, out var end) == day && until == end;
        if (Ordinals.TryGetValue(one, out var number)) return Ordinals.TryGetValue(other, out var same) && number == same;
        if (Counts.TryGetValue(one, out number)) return Counts.TryGetValue(other, out var same) && number == same;
        return Kinds.Any(kind => kind.Contains(one) && kind.Contains(other)) || !Known.Contains(one) && !Known.Contains(other) && SpokenWords.SaySame(one, other);
    }
    private static readonly HashSet<string>[] Kinds = [Period, Several, Pair, Last, LastTwo, FirstTwo, Until, Between, Before, After, From, Denial, Whole];

    /// <summary>The words of a text without its punctuation. A label is one word.</summary>
    internal static List<string> WordsOf(string text) => PlacesOf(text).ConvertAll(match => match.Value);
    internal static List<Match> PlacesOf(string text) => [.. Token().Matches(text).Where(match => char.IsLetterOrDigit(match.Value[0]) || match.Value[0] == '[')];

    /// <summary>True when the text names a day or a period.</summary>
    public static bool HasTimes(string text) => Groups(text).Any(g => g.HasDays || g.HasParts || g.Except || g.Problem is not null);

    /// <summary>Reads the words from first to last and puts them into statements.</summary>
    private static List<Said> Groups(string text)
    {
        // "Can't" is "can not": cut at the apostrophe the negation would be lost.
        text = Not().Replace(Regex.Replace(text, @"\bcan(?:['’]t|not)\b", "can not", RegexOptions.IgnoreCase), " not");
        var tokens = Token().Matches(text).Select(match => match.Value).ToList();
        var words = tokens.Select(token => Digits(ArabicText.Normalize(token).ToLowerInvariant())).ToList();
        // "وقبل", "والأحد", "بالحصة": the small word in front is taken off when the rest is a word of this class. "And" matters behind "between".
        var and = new bool[words.Count];
        for (var i = 0; i < words.Count; i++)
        {
            if (i > 0 && words[i - 1] is "و" or "and") and[i] = true;
            if (words[i].Length < 3 || words[i] == "ولا" || !(words[i][0] is 'و' or 'ف' or 'ب') || Known.Contains(words[i]) || !Known.Contains(words[i][1..])) continue;
            and[i] |= words[i][0] == 'و';
            words[i] = words[i][1..];
        }
        string Word(int i) => i >= 0 && i < words.Count ? words[i] : "";

        var groups = new List<Said>();
        var now = new Said();
        // Where a "not" waits for its word, and whether the next words begin a new statement.
        var (denied, cut) = (false, false);
        // The day or period right in front, whether "until" stands behind it, and the "before" or "after" that waits for its period.
        var (lastDay, lastPart, joined, between, taking) = (-1, false, false, false, false);
        Where? relation = null;

        for (var at = 0; at < words.Count; at++)
        {
            var word = words[at];
            if (word[0] == '[') { Loose(); continue; }
            if (word is "." or "؛" or ";" or "\n") { Settle(); cut = true; Loose(); continue; }
            if (word is "-" or "–" or "—") { joined = lastDay >= 0 || lastPart; continue; }
            if (word is ":" or "و" or "and") continue;

            var dayNext = DayOf(Word(at + 1) == "يوم" ? Word(at + 2) : Word(at + 1), out _) is not null;
            if (tokens[at] is "ألا" || word == "الا" && Must.Contains(Word(at - 1))) { Deny(); continue; }
            if (Except.Contains(word) || tokens[at] == "سوى" || word == "غير" && dayNext || word == "other" && Word(at + 1) == "than")
            {
                Settle();
                now.Except = true;
                Loose();
                continue;
            }
            if (word == "ما" && Word(at + 1) == "عدا") continue;
            // "ولا" goes on with a list: "الأحد ولا الاثنين".
            if (word == "ولا") { if (!now.HasStatus) Deny(); continue; }
            if (Denial.Contains(word)) { Deny(); continue; }
            if (Only.Contains(word) || But.Contains(word))
            {
                var more = Enumerable.Range(at + 1, words.Count - at - 1).Any(i => DayOf(words[i], out _) is not null || Ordinals.ContainsKey(words[i]) || Denial.Contains(words[i]) || Meaning(i) is { What: not TimeMeaning.Neutral });
                if (But.Contains(word) && (!Only.Contains(word) || (now.HasDays || now.HasParts) && more)) { Settle(); cut = true; }
                else now.Only = true;
                Loose();
                continue;
            }

            // ---- Days ----
            if (Weekend.Contains(word)) { now.Problem ??= NotSchoolDay; continue; }
            if (Dated.Contains(word) || word == "اليوم" && !Every.Contains(Word(at - 1)) && !Whole.Contains(Word(at + 1)) && !dayNext) { now.Problem ??= NoDay; continue; }
            if (DayOf(word, out var until) is { } day && !(word == "الحد" && Word(at + 1) is "الاقصي" or "الادني"))
            {
                Settle();
                if (relation is Where.Before or Where.After) now.Problem ??= Unclear;
                if (lastDay >= 0 && (joined || until || between && and[at]))
                {
                    if (day < lastDay) now.Problem ??= Backwards;
                    for (var d = lastDay; d <= day; d++) AddDay(d);
                    (lastDay, between) = (-1, false);
                }
                else
                {
                    if (joined || relation == Where.Until) now.Problem ??= Backwards;
                    Begin('D');
                    AddDay(day);
                    lastDay = day;
                }
                (lastPart, joined, relation) = (false, false, null);
                continue;
            }
            if (Always.Contains(word) || Every.Contains(Word(at - 1)) && (Week.Contains(word) || word is "day" or "يوم" && Word(at - 1) is "every" or "each" or "any" or "كل" or "اي" && !dayNext)) { Settle(); Begin('D'); now.EveryDay = true; Loose(); continue; }
            if (word is "اليوم" or "day" && Every.Contains(Word(at - 1)) || Whole.Contains(word) || word is "الحصص" or "الدوام" or "periods" or "lessons" && Word(at - 1) is "كل" or "all" or "جميع") { Settle(); Begin('P'); now.WholeDay = true; Loose(); continue; }
            if (Half.Contains(word)) { now.Problem ??= FromWhich; continue; }
            if (word == "يومين") { now.Problem ??= NoDay; continue; }

            // ---- Periods ----
            if (Until.Contains(word) && (word != "to" || dayNext || IsNumber(at + 1)) || word == "للحصه" && (lastPart || now.Stays))
            {
                joined = lastDay >= 0 || lastPart;
                if (!joined) relation = Where.Until;
                continue;
            }
            if (Between.Contains(word)) { between = true; continue; }
            if (Before.Contains(word)) { relation = Where.Before; Loose(); continue; }
            if (After.Contains(word)) { relation = Where.After; Loose(); continue; }
            // "Excused from the first period" names that period and not everything from it on.
            if (From.Contains(word)) { if (!taking) relation ??= Where.From; continue; }
            if (Onwards.Contains(word) && lastPart && Here() is [.., { Where: Where.Is or Where.From } single] here && single.A == single.B) { here[^1] = single with { Where = Where.From }; continue; }
            var first = at;
            if (Number(ref at, out var ends) is { } part) { Settle(); Add(part.A, part.B, ends, and[first]); continue; }
            if (Vague.Contains(word)) now.Vague = true;
            if (Vague.Contains(word) || Period.Contains(word) || Several.Contains(word) || Pair.Contains(word) || DayWord.Contains(word) || word is "the" or "للحصه") continue;

            // ---- Available or not ----
            if (Taking.Contains(word) || TakingArabic.Any(stem => word.StartsWith(stem, StringComparison.Ordinal))) taking = true;
            if (Meaning(at) is { } meaning && (meaning.What != TimeMeaning.Neutral || meaning.Denied)) Say(meaning.What, meaning.Denied);
            Loose();
        }
        Settle();
        if (relation is Where.Before or Where.After) now.Problem ??= Unclear;
        groups.Add(now);
        // Words behind a statement that say nothing about a time ("لأنه مسافر") are only its reason.
        var many = groups.Count > 1;
        groups.RemoveAll(g => g.IsEmpty && (many || !g.HasStatus));
        return groups;

        // Another word stands between, so "to" no longer joins two days or periods.
        void Loose() => (lastDay, lastPart, joined) = (-1, false, false);
        List<Part> Here() => now.Except ? now.OtherParts : now.Parts;
        // "إلا بعد الثالثة الأحد" speaks about Sunday only.
        void AddDay(int d) { if (now.Except && (now.HasDays || now.HasParts || now.OtherParts.Count == 0)) now.OtherDays |= 1 << d; else now.Days |= 1 << d; }
        void Begin(char kind)
        {
            var again = now.Except ? kind == 'S' && now.HasStatus : now.Order.Contains(kind) && now.Order[^1] != kind;
            if ((cut || again) && (now.Order.Length > 0 || now.Except)) { groups.Add(now); now = new(); }
            cut = false;
            if (!now.Order.Contains(kind)) now.Order += kind;
        }
        void Deny() { Settle(); denied = true; Loose(); }
        // "Not" with no word of its own behind it: "ما تحطله حصص الأحد", "الاثنين لأ".
        void Settle()
        {
            if (!denied) return;
            denied = false;
            Begin('S');
            now.Off = true;
        }
        void Say(TimeMeaning what, bool no)
        {
            no |= denied;
            denied = false;
            Begin('S');
            if (what == TimeMeaning.Off ? !no : no) now.Off = true;
            else if (what is TimeMeaning.Off or TimeMeaning.On) now.On = true;
            now.Leaves |= what == TimeMeaning.Leaves;
            now.Comes |= what == TimeMeaning.Comes;
            now.Stays |= what == TimeMeaning.Stays;
        }
        (TimeMeaning What, bool Denied)? Meaning(int i)
        {
            var word = Word(i);
            // "خليه فاضي" asks for a free day. "هو فاضي" offers one.
            if (Free.Contains(word)) return (!denied && words.Take(i).Any(w => Keeping.Any(k => w.StartsWith(k, StringComparison.Ordinal))) ? TimeMeaning.Off : TimeMeaning.On, false);
            if (word == "leave" && Word(i - 1) == "on") return (TimeMeaning.Off, false);
            if (word is "leave" or "اترك" or "اتركوا" or "اتركو" && words.Skip(i).Any(Free.Contains)) return (TimeMeaning.Neutral, false);
            return SpokenWords.Meaning(word);
        }
        bool IsNumber(int i) => Word(i) is "the" or "period" || Ordinals.ContainsKey(Word(i)) || Counts.ContainsKey(Word(i)) || Last.Contains(Word(i)) || int.TryParse(Word(i), out _);

        // The period or periods that begin at this word: "الثالثة", "أول حصتين", "last two periods", "3". Moves on to their last word.
        (int A, int B)? Number(ref int i, out bool ends)
        {
            var (word, before) = (Word(i), Word(i - 1));
            // "للرابعة" is "until the fourth" behind another period or when somebody stays, otherwise "for the fourth".
            ends = word.StartsWith("لل", StringComparison.Ordinal) && word.Length > 4;
            if (ends) word = "ال" + word[2..];
            else if (word is "لاخر" or "لاول") (ends, word) = (true, word[1..]);
            ends &= lastPart || now.Stays;
            if (Places.Contains(before)) return null;   // "grade 3" is no period
            if (FirstTwo.Contains(word)) return (1, 2);
            if (LastTwo.Contains(word)) return (-1, 0);
            if (Last.Contains(word) || word is "اول" or "first")
            {
                var last = Last.Contains(word);
                if (Word(i + 1) is "day" or "يوم") { now.Problem ??= NoDay; return null; }
                if (Several.Contains(before)) { now.Problem ??= FromWhich; return null; }
                var many = 1;
                if (Pair.Contains(Word(i + 1))) { many = 2; i++; }
                else if ((Counts.TryGetValue(Word(i + 1), out many) || int.TryParse(Word(i + 1), out many)) && many is >= 1 and <= WeekGrid.Periods) i++;
                else many = 1;
                return last ? (1 - many, 0) : (1, many);
            }
            if (Ordinals.TryGetValue(word, out var number))
                // "شغل ثاني" and "مدرسة ثانية" mean another one.
                return Another.Contains(word) && !Period.Contains(before) && !Period.Contains(Word(i + 1)) && relation is null ? null : (number, number);
            var digit = int.TryParse(word, out number);
            if (digit && (Clock.Contains(before) || Clock.Contains(Word(i + 1)) || Word(i + 1) == ":" || number is < 1 or > WeekGrid.Periods)) { now.Problem ??= Hours; return null; }
            if (digit || Counts.TryGetValue(word, out number))
            {
                // "After three lessons" is after the third. "Three lessons" alone says how many and not which.
                if (Several.Contains(Word(i + 1)) || DayWord.Contains(Word(i + 1)) || word == "واحده" && Period.Contains(before))
                {
                    if (relation is Where.After && Several.Contains(Word(i + 1))) return (number, number);
                    now.Problem ??= DayWord.Contains(Word(i + 1)) ? NoDay : FromWhich;
                    return null;
                }
                return digit || Period.Contains(before) || Several.Contains(before) || lastPart || relation is not null || between ? (number, number) : null;
            }
            if (Pair.Contains(word) && !IsNumber(i + 1) && !FirstTwo.Contains(Word(i + 1)) && !LastTwo.Contains(Word(i + 1)))
            {
                if (relation is Where.After) return (2, 2);
                now.Problem ??= FromWhich;
            }
            return null;
        }
        void Add(int a, int b, bool ends, bool and)
        {
            var here = Here();
            if (lastPart && here is [.., { Where: Where.Is or Where.From } start] && start.A == start.B && (joined || ends || between && and))
            {
                // "من الثانية للرابعة"
                if (b > 0 && start.A > 0 && b < start.A) now.Problem ??= Backwards;
                here[^1] = new(Where.Is, start.A, b);
                (lastPart, joined, between, relation) = (false, false, false, null);
                return;
            }
            var where = ends || joined ? Where.Until : relation ?? Where.Is;
            Begin('P');
            Here().Add(where switch { Where.Is => new(where, a, b), Where.Before or Where.From => new(where, a, a), _ => new(where, b, b) });
            (lastDay, lastPart, joined, relation) = (-1, true, false, null);
        }
    }

    /// <summary>The day a word names, from 0 for Sunday. "للأربعاء" can also be the end of a range.</summary>
    private static int? DayOf(string word, out bool until)
    {
        until = false;
        if (DayWords.TryGetValue(word, out var day)) return day - 1;
        until = word.StartsWith("لل", StringComparison.Ordinal);
        return until && DayWords.TryGetValue("ال" + word[2..], out day) ? day - 1 : null;
    }

    private static string Digits(string word) => char.IsDigit(word[0]) ? string.Concat(word.Select(ch => (char)('0' + (int)char.GetNumericValue(ch)))) : word;

    private static string FromWhich => Say("من أي حصة؟ اكتب أرقام الحصص غير المتاحة، مثل: «بعد الحصة الرابعة».", "From which period? Write the numbers of the unavailable periods, for example \"after period four\".");
    private static string NoDay => Say("اكتب اسم اليوم غير المتاح، من الأحد إلى الخميس، أو رقم الحصة.", "Write the unavailable day, from Sunday to Thursday, or the number of the period.");
    private static string Unclear => Say("لم تتضح الأيام والحصص غير المتاحة. اكتب كل يوم مع حصصه في جملة منفصلة.", "The unavailable days and periods are not clear. Write each day with its periods in a separate sentence.");
    private static string Contradiction => Say("في الجملة تعارض: الوقت نفسه مكتوب متاحًا وغير متاح، أو لا تبقى أي حصة. اكتب الأوقات غير المتاحة فقط.", "The sentence contradicts itself: the same time is available and unavailable, or no period is left. Write only the unavailable times.");
    private static string Rest => Say("هذه أوقات متاحة. هل بقية الأوقات غير متاحة؟ اكتب الأوقات غير المتاحة.", "These are available times. Are the other times unavailable? Write the times that are not available.");
    private static string NotSchoolDay => Say("الجمعة والسبت ليسا من أيام الدوام. اكتب يومًا من الأحد إلى الخميس.", "Friday and Saturday are no school days. Write a day from Sunday to Thursday.");
    private static string Backwards => Say("بداية الفترة أو نهايتها غير واضحة. اكتب الأيام أو الحصص واحدًا واحدًا.", "The start or the end of the range is not clear. Write the days or periods one by one.");
    private static string Hours => Say("اكتب أرقام الحصص من 1 إلى 7 وليس الساعة.", "Write the numbers of the periods, from 1 to 7, and not the time.");

    private static HashSet<string> Set(string words) => [.. words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(ArabicText.Normalize)];
    private static Dictionary<string, int> Table(params string[] rows) => rows.SelectMany((row, at) => Set(row).Select(word => (word, at))).ToDictionary(x => x.word, x => x.at + 1);
}
