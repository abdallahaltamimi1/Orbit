using System.Globalization;
using Orbit.Web.Ai.Scheduling;
using Orbit.Web.Scheduling;

/// <summary>How managers write: Arabic, Jordanian and English sentences about the time of a teacher, with the periods that they mean. No model is asked.</summary>
internal static partial class SchedulingChecks
{
    /// <summary>
    /// A sentence and the unavailable periods it states: "Su,Mo" are whole days, "Th:5-7" are periods of a day, "*" is every day. "?" is a sentence that is ambiguous, contradictory or incomplete,
    /// where every reading of a model must become a question.
    /// </summary>
    private const string Sentences = """
        عبدالله يوم الأحد معطل | Su
        عبدالله معطّل الأحد | Su
        عبدالله عنده عطلة يوم الاثنين | Mo
        عبدالله مش مداوم الأحد | Su
        عبدالله ما بداوم الأحد والثلاثاء | Su,Tu
        عبدالله مبقدرش الأربعاء | We
        عبدالله ماعندوش وقت الاثنين | Mo
        عبدالله ما بتقدر تيجي الاثنين | Mo
        عبدالله عنده ظرف يوم الاثنين | Mo
        عبدالله عندها موعد الأربعاء الحصة الثالثة | We:3
        عبدالله بده إجازة الخميس | Th
        عبدالله ما بدها حصص يوم الأحد | Su
        عبدالله بده يخلص قبل الخامسة الخميس | Th:5-7
        عبدالله يخلص الخميس قبل الحصة الخامسة | Th:5-7
        عبدالله لازم يطلع بعد الرابعة الثلاثاء | Tu:5-7
        عبدالله بده يروح بكير يوم الخميس بعد الحصة الرابعة | Th:5-7
        عبدالله بده يروح بكير يوم الخميس | ?
        عبدالله ما تعطيه أول حصة | *:1
        عبدالله ما تحطله آخر حصة | *:7
        عبدالله ما بده أول حصة الأحد | Su:1
        عبدالله لا تحطوله آخر حصتين الاثنين | Mo:6-7
        عبدالله الحصتين الأخيرتين الخميس مش متاح | Th:6-7
        عبدالله أول حصتين الأحد مش فاضي | Su:1-2
        عبدالله معطل من الأحد للأربعاء | Su,Mo,Tu,We
        عبدالله معطل من الأحد لغاية الأربعاء | Su,Mo,Tu,We
        عبدالله غير متاح من الأحد إلى الأربعاء | Su,Mo,Tu,We
        عبدالله مش موجود من الاثنين لحد الأربعاء | Mo,Tu,We
        عبدالله من يوم الأحد حتى يوم الثلاثاء مش مداوم | Su,Mo,Tu
        عبدالله مش متاح الأحد - الثلاثاء | Su,Mo,Tu
        عبدالله مش متاح بين الأحد والثلاثاء | Su,Mo,Tu
        عبدالله من الأربعاء للأحد معطل | ?
        عبدالله مش متاح من الحصة الثانية للرابعة يوم الأحد | Su:2-4
        عبدالله مش متاح الأحد من الحصة الثانية للحصة الرابعة | Su:2-4
        عبدالله بين الثانية والرابعة الأحد مش فاضي | Su:2-4
        عبدالله مش متاح الأحد الحصص 2-4 | Su:2-4
        عبدالله ما بقدر الاثنين الأولى والثالثة | Mo:1,3
        عبدالله ما بقدر بعد الرابعة الأحد | Su:5-7
        عبدالله ما بقدر يضل بعد الرابعة الخميس | Th:5-7
        عبدالله ما بقدر يضل للسابعة | *:7
        عبدالله ما بقدر يوصل قبل الثالثة الأحد | Su:1-2
        عبدالله بيوصل بعد الثانية يوم الأحد | Su:1-2
        عبدالله بيبدأ من الحصة الثالثة الاثنين | Mo:1-2
        عبدالله ما بيجي إلا بعد الثالثة الأحد | Su:1-3
        عبدالله متاح الأحد لغاية الرابعة | Su:5-7
        عبدالله كل الأيام إلا الثلاثاء معطل | Su,Mo,We,Th
        عبدالله متاح كل الأيام إلا الثلاثاء | Tu
        عبدالله ما عدا الأحد متاح | Su
        عبدالله ما بداوم غير الأحد والاثنين | Tu,We,Th
        عبدالله متاح بس الأحد والاثنين | Tu,We,Th
        عبدالله متاح طول الأسبوع بس الأحد معطل | Su
        عبدالله متاح الأحد | ?
        عبدالله مش معطل الأحد | ?
        عبدالله معطل الأحد ومتاح الأحد | ?
        عبدالله الأحد متاح والاثنين معطل | Mo
        عبدالله معطل الأحد كله والاثنين الحصة الأولى | Su;Mo:1
        عبدالله الأحد الحصة الأولى والاثنين الحصة الثانية مش متاح | Su:1;Mo:2
        عبدالله ما بقدر أول حصة الأحد ولا آخر حصة الاثنين | Su:1;Mo:7
        عبدالله الأحد الحصة الأولى والاثنين معطل | Su:1;Mo
        عبدالله بوصل بعد الخامسة الأحد وبطلع قبل الثالثة الأحد | ?
        عبدالله معطل الجمعة | ?
        عبدالله معطل بكرا | ?
        عبدالله مش متاح الأحد الساعة 10 | ?
        عبدالله نص يوم الأحد معطل | ?
        عبدالله معطل يومين | ?
        عبدالله معطل | ?
        عبدالله ما تعطيه أكثر من ثلاث حصص الأحد | ?
        عبدالله اعفوه من الحصة الأولى | *:1
        عبدالله شيلوا عنه أول حصة الأحد | Su:1
        عبدالله خليه فاضي يوم الاثنين | Mo
        عبدالله فاضي يوم الاثنين | ?
        عبدالله معفي من الحصة السابعة | *:7
        عبدالله لا تجدولوه الأربعا | We
        عبدالله الأحد عندو دوام بمدرسة ثانية | Su
        عبدالله معطل الأحد لأنه مسافر | Su
        عبدالله معطل كل أحد | Su
        عبدالله الصبح ما بقدر | ?
        عبدالله معطل طول الأسبوع | *
        عبدالله مش متاح الأحد الحصص ٢ و٣ | Su:2,3
        عبدالله يفضل ألا يدرس الأولى | *:1
        Abdallah is unavailable on Sunday | Su
        Abdallah is off on Sunday | Su
        Abdallah is away from Sunday to Wednesday | Su,Mo,Tu,We
        Abdallah is unable to teach Mondays through Wednesdays | Mo,Tu,We
        Abdallah is unable to teach on Sunday and Wednesday | Su,We
        Abdallah has a day off on Monday | Mo
        Abdallah can't come before period three on Tuesday | Tu:1-2
        Abdallah cannot stay after period 4 on Thursday | Th:5-7
        Abdallah won't be in on Monday | Mo
        Abdallah leaves early on Thursday | ?
        Abdallah has to leave after the fourth period on Sunday | Su:5-7
        Abdallah has an appointment on Tuesday, periods 2 to 4 | Tu:2-4
        Abdallah is busy between periods two and four on Monday | Mo:2-4
        Abdallah shouldn't be scheduled for the last two periods | *:6-7
        Don't put Abdallah in the first period | *:1
        Keep Abdallah free on Sunday | Su
        Abdallah is free on Sunday | ?
        Please don't schedule Abdallah on Wednesdays | We
        Abdallah is on leave every Monday | Mo
        Abdallah arrives late on Sunday, after period 2 | Su:1-2
        Abdallah isn't working on Sunday | Su
        Abdallah is only available on Monday and Tuesday | Su,We,Th
        Abdallah is available every day except Thursday | Th
        Abdallah is unavailable every day except Thursday | Su,Mo,Tu,We
        Abdallah must finish before period five on Thursday | Th:5-7
        Abdallah cannot teach periods 5 onwards on Monday | Mo:5-7
        Abdallah is unavailable for the first two periods on Sunday | Su:1-2
        Abdallah is unavailable until period 3 on Monday | Mo:1-3
        Abdallah is unavailable on Sunday but available on Sunday afternoon | ?
        Abdallah needs Monday off | Mo
        Abdallah is unavailable from Thursday to Sunday | ?
        Abdallah is off on Saturday | ?
        Abdallah cannot teach at 10 on Sunday | ?
        Abdallah teaches at most 3 lessons on Sunday | ?
        Abdallah is not off on Sunday | ?
        No lessons for Abdallah on Sunday or Monday | Su,Mo
        عبدالله ما بيجي إلا الأحد بعد الثالثة | ?
        عبدالله ما بقدر يجي الأحد، عنده موعد | Su
        عبدالله عنده موعد يوم الخميس ولازم يطلع بعد الرابعة | ?
        عبدالله لازم يغادر الخميس الحصة الخامسة | ?
        عبدالله ممنوع ينحط الحصة الأولى يوم الأحد | Su:1
        عبدالله بلاش تعطيه السابعة | *:7
        عبدالله بلاش حصص الأحد والاثنين والثلاثاء | Su,Mo,Tu
        عبدالله الأحد والاثنين إجازة، والخميس ما بقدر بعد الثالثة | Su,Mo;Th:4-7
        عبدالله مش متاح قبل الثانية وبعد الخامسة يوم الأحد | Su:1,6,7
        عبدالله مش متاح بعد الثانية وقبل الخامسة يوم الأحد | Su:3-4
        عبدالله مسافر من الثلاثاء إلى الخميس | Tu,We,Th
        عبدالله غير متفرغ الأربعاء بعد الحصة الثالثة | We:4-7
        عبدالله ما رح يكون موجود يوم الاثنين | Mo
        عبدالله لن يتمكن من التدريس يوم الأحد | Su
        عبدالله لا يستطيع التدريس بعد الحصة الخامسة | *:6-7
        عبدالله يرجى عدم إسناد حصص له الأحد | Su
        عبدالله لا يناسبه الحصة الأولى ولا الثانية الأحد | Su:1-2
        عبدالله مشغول الأحد أول ثلاث حصص | Su:1-3
        عبدالله مشغول الأحد بعد أول حصتين | Su:3-7
        عبدالله مشغول قبل آخر حصة الأحد | Su:1-6
        عبدالله إجازة كل يوم خميس | Th
        عبدالله مش متاح يوم الأحد إلا الحصة الأولى | Su:2-7
        عبدالله متاح الأحد إلا الحصة الأولى | Su:1
        عبدالله من الأحد للثلاثاء ما بقدر أول حصة | Su,Mo,Tu:1
        عبدالله الاثنين لأ | Mo
        عبدالله الأحد من الحصة الخامسة وطالع مشغول | Su:5-7
        عبدالله مابدوش يداوم الأربعاء | We
        عبدالله بقدر يداوم الأحد بس بعد الثالثة | ?
        عبدالله ما تعطوه الحصة الأولى والأخيرة | *:1,7
        عبدالله الحصتين الأولى والثانية الاثنين مش متاح | Mo:1-2
        عبدالله لازم يغادر المدرسة قبل الحصة السادسة الأحد | Su:6-7
        عبدالله بشتغل بمدرسة ثانية يوم الثلاثاء | ?
        عبدالله الأسبوع الجاي معطل | ?
        عبدالله معطل بعد بكرا | ?
        عبدالله معطل نهار الأحد | Su
        Abdallah can only teach on Monday | Su,Tu,We,Th
        Abdallah is not available on Monday or Tuesday mornings | ?
        Abdallah has training on Tuesday from period 3 to period 5 | Tu:3-5
        Abdallah has training on Tuesday from period 3 | Tu:3-7
        Abdallah starts at period 3 on Monday | Mo:1-2
        Abdallah must leave before period 6 on Sunday and Tuesday | Su,Tu:6-7
        Abdallah can't make it on Sunday | Su
        Abdallah is out of school on Wednesday | We
        Abdallah is unavailable Monday to Wednesday, periods 1-2 | Mo,Tu,We:1-2
        Abdallah is unavailable on Monday; he is also busy on Thursday after period 5 | Mo;Th:6-7
        Abdallah is excused from the first period | *:1
        Abdallah will be absent on Sunday | Su
        Abdallah is unavailable on Sunday and must finish before period 4 on Monday | Su;Mo:4-7
        Abdallah should not have the last period on Thursday | Th:7
        Avoid the last lesson for Abdallah | *:7
        Abdallah is available from Sunday to Tuesday only | We,Th
        Abdallah cannot teach on the last day | ?
        Abdallah is off for two days | ?
        Abdallah has to go home early | ?
        Abdallah is unavailable at 9:30 on Monday | ?
        Abdallah cannot teach grade 3 on Monday | ?
        """;

    /// <summary>More ways to say it. Only the mask is tested with them: no word may be hidden.</summary>
    private const string Sayings = """
        عبدالله عنده عطلة يوم الأحد
        عبدالله ما بداوم الأحد
        عبدالله مو مداوم يوم الاثنين
        عبدالله ما بده أول حصة
        عبدالله ما بقدر يعطي الأحد
        عبدالله مش متاح الثلاثاء
        عبدالله مش فاضي الأربعاء
        عبدالله عنده مشوار الخميس
        عبدالله عنده دورة تدريبية يوم الثلاثاء
        عبدالله لازم يخلص قبل الحصة الخامسة
        عبدالله لا تحطلها الحصة السابعة
        عبدالله لا تحطوله حصص الأحد
        عبدالله لا تعطوه حصص بعد الرابعة
        عبدالله ما تعطيها حصص الاثنين
        عبدالله لا تجيبه يوم الأحد
        عبدالله معطلة من الأحد لغاية الأربعاء
        عبدالله غير متاح من الأحد لحد الثلاثاء
        عبدالله مش موجود من الاثنين لعند الأربعاء
        عبدالله من الأحد حتى الثلاثاء مش مداوم
        عبدالله إجازة يوم الأحد
        عبدالله بإجازة الأحد
        عبدالله مجاز يوم الاثنين
        عبدالله ماخذ إجازة يوم الاثنين
        عبدالله ماخدة عطلة الثلاثاء
        عبدالله غايب يوم الأحد
        عبدالله بغيب كل أحد
        عبدالله ما بيجي الأحد
        عبدالله ما بييجي يوم الاثنين
        عبدالله ما بتيجي الخميس
        عبدالله بيجي متأخر الأحد
        عبدالله بوصل بعد الحصة الثانية
        عبدالله ببلش من الثالثة يوم الاثنين
        عبدالله بدو يبلش من الحصة الثالثة
        عبدالله بدو يمشي بعد الحصة الرابعة الخميس
        عبدالله بيمشي قبل السادسة
        عبدالله بطلع قبل الخامسة يوم الأحد
        عبدالله لازم يطلع بعد الرابعة
        عبدالله بيغادر بعد الرابعة الثلاثاء
        عبدالله ما بيضل بعد الرابعة
        عبدالله ما بيقدر يستنى للأخيرة
        عبدالله مشغول الأحد
        عبدالله مشغولة الاثنين كل اليوم
        عبدالله مرتبط يوم الثلاثاء
        عبدالله عنده ارتباط الأربعاء
        عبدالله عنده التزام الخميس الحصتين الأخيرتين
        عبدالله ملتزم بشغل ثاني يوم الأحد
        عبدالله فرغله يوم الأحد
        عبدالله خليه يرتاح يوم الأحد
        عبدالله ريحوه يوم الخميس
        عبدالله بلاش حصص الأحد
        عبدالله شيل عنه حصص الأحد
        عبدالله شيلوا عنها أول حصة الأحد
        عبدالله معفاة من أول حصة
        عبدالله ممنوع ينحط الحصة الأولى
        عبدالله ما ينحطله حصص الاثنين
        عبدالله ما بدنا نحطه الأحد
        عبدالله ما في مجال يداوم الأحد
        عبدالله مافي يداوم الثلاثاء
        عبدالله مالوش حصص الأحد
        عبدالله مابقدر الأربعاء
        عبدالله ما بناسبه الحصة الأولى
        عبدالله ما بناسبها يوم الخميس
        عبدالله ما بزبط معه الأحد
        عبدالله ما بتزبط معها أول حصة
        عبدالله مسافر يوم الخميس
        عبدالله سفره يوم الخميس
        عبدالله الاتنين مش موجود
        عبدالله التنين معطل
        عبدالله الحد معطل
        عبدالله التلاتا مش فاضي
        عبدالله الثلاثا مش فاضي
        عبدالله الأربعا غير متفرغ
        عبدالله طول الأسبوع ما بقدر الأولى
        عبدالله اول حصتين الأحد مش متاح
        عبدالله آخر حصتين الخميس لأ
        عبدالله من الحصة الثانية للرابعة الأحد مش متاح
        عبدالله بين الثانية والرابعة مش فاضي
        عبدالله بعد الظهر ما بقدر
        عبدالله يتعذر عليه الحضور الأحد
        عبدالله يعتذر عن يوم الأحد
        عبدالله لا يستطيع الدوام يوم الاثنين
        عبدالله يرجى تفريغه يوم الثلاثاء
        عبدالله الرجاء عدم وضع حصص يوم الأحد
        Abdallah has to leave after the fourth period
        Keep Abdallah free on Sunday mornings
        Abdallah is not around on Tuesday
        عبدالله رح يكون معطل الأحد
        عبدالله حابب يروح بكير الخميس
        عبدالله بنفعش يداوم الأحد
        عبدالله لا يناسبه يوم الأحد
        عبدالله اعطوه عطلة الأحد
        عبدالله خلوه معطل الأحد
        عبدالله بدنا نعطله الأحد
        عبدالله بدنا نريحه يوم الأحد
        عبدالله بكون برا الأحد
        عبدالله ما إله حصص الأحد
        عبدالله ما عنده حصص يوم الأحد
        عبدالله ما بقدر يكون موجود الأحد
        عبدالله ما بقدر يوصل قبل الثالثة
        عبدالله ما بقدر يتأخر بعد الرابعة
        عبدالله بضطر يغادر قبل السادسة
        عبدالله مضطر يمشي قبل السادسة
        عبدالله دوامه بخلص الحصة الرابعة
        عبدالله تنتهي حصصه قبل الخامسة
        عبدالله يرجى إعفاؤه من الأولى
        عبدالله استثنوه من يوم الأحد
        عبدالله احسبوه غايب الأحد
        عبدالله اتركوا يوم الأحد فاضي
        عبدالله خفف عنه يوم الأحد
        عبدالله منعطيش حصص الأحد
        عبدالله ما بينفع معه الأحد
        عبدالله وقته ما بسمح الاثنين
        عبدالله صعب عليه الأولى
        عبدالله الأحد كله لأ
        عبدالله نص يوم الأحد
        عبدالله لا تجدولوه الأحد
        عبدالله متعود يوصل متأخر
        عبدالله عنده مناوبة الأحد
        عبدالله عنده شغل ثاني
        Abdallah will not attend on Tuesday
        Abdallah may leave after period four
        Please keep Sundays clear for Abdallah
        Abdallah has other commitments Monday
        Give Abdallah Monday off
        Abdallah wants to go home early on Thursday
        Block Sunday for Abdallah
        Abdallah must be done by period four
        Remove Abdallah from Sunday lessons
        """;

    /// <summary>A sentence with somebody or something private in it, and the words that must not leave ORBIT.</summary>
    private const string Private = """
        عبدالله معطل الأحد وبدله سمير الخطيب | سمير الخطيب
        خلي شادي ياخذ حصص عبدالله يوم الأحد | شادي
        عبدالله معطل الأحد لأن ابنه كريم مريض بالمستشفى | كريم مريض مستشفى
        عبدالله عنده موعد يوم الأحد عند الدكتور زياد | زياد
        عبدالله مش مداوم الأحد، احكوا مع ناجح | ناجح
        عبدالله معطل الأحد وفضيلة بتاخذ مكانه | فضيلة
        عبدالله معطل الأحد وخليلي بداوم عنه | خليلي
        عبدالله معطل الأحد وعطية متاح | عطية
        رابعة بتغطي عن عبدالله يوم الأحد | رابعة
        عبدالله معطل الأحد عشان عرس أخوه يزن بإربد | يزن إربد
        عبدالله معطل الأحد وبسكن بشفا بدران | شفا بدران
        Abdallah is off on Sunday, Samer Haddad covers for him | Samer Haddad
        Abdallah is off on Sunday, ask Will about it | Will
        Don Smith teaches for Abdallah on Sunday | Don Smith
        Abdallah is off on Sunday because his daughter Lina has asthma | Lina asthma
        Abdallah is off on Sunday, he lives in Irbid | Irbid
        """;

    private static readonly string[] ShortDays = ["Su", "Mo", "Tu", "We", "Th"];

    private static void SentencesOfManagers()
    {
        Verify.Section("Change by instruction: how managers write, with prepared replies");
        SchoolFacts School(string first, string second) => new School().Teacher(31, first, 20, Math).Teacher(32, second, 20, Physics).Need(11, Math, 5).Need(11, Physics, 4).Facts();
        var (arabic, english) = (School("عبدالله ناصر", "داليا حداد"), School("Abdallah Nasser", "Dalia Haddad"));
        static (string Text, string Meant)[] Rows(string table) => [.. table.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(line => line.Split('|', StringSplitOptions.TrimEntries)).Select(row => (row[0], row.Length > 1 ? row[1] : ""))];
        static bool IsEnglish(string text) => text.Any(ch => ch is >= 'a' and <= 'z');
        static long Mask(string meant) => meant.Split(';').Select(part => part.Trim().Split(':')).Aggregate(0L, (mask, part) => mask | (from day in part[0] == "*" ? ShortDays : part[0].Split(',')
            from period in part.Length == 1 ? Enumerable.Range(1, 7) : part[1].Split(',').SelectMany(p => Enumerable.Range(p[0] - '0', p[^1] - p[0] + 1)) select 1L << WeekGrid.Slot(Array.IndexOf(ShortDays, day), period)).Aggregate(0L, (all, bit) => all | bit));
        // What a model would answer for these periods: one rule for each day.
        static string Rules(long mask, string source, string id = "T1") => string.Join(",", Enumerable.Range(0, 5).Select(day => (day, periods: Enumerable.Range(1, 7).Where(p => WeekGrid.Has(mask, WeekGrid.Slot(day, p))).ToList())).Where(row => row.periods.Count > 0)
            .Select(row => Rule(source, "Avoid", "Teacher", id, days: $"\"{WeekDays[row.day]}\"", periods: row.periods.Count == 7 ? "" : string.Join(",", row.periods))));
        InstructionRequest Sent(string text) => InstructionRequest.Of(text, IsEnglish(text) ? english : arabic, IsEnglish(text) ? "en" : "ar");
        AvailabilityReading Answer(string text, Func<string, string> rules)
        {
            var request = Sent(text);
            if (request.Named.Question is { } question) return new([], [], [question]);
            var source = request.Named.Text.Replace("\"", "");
            return InstructionCheck.Check(Reply(rules(source)), request, true).Value is { } reading ? AvailabilityCheck.Check(text, reading, request.Facts) : new([], [], ["refused"]);
        }

        var culture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new("en");
        var (sentences, lost, wrong, believed, guessed, names) = (Rows(Sentences), new List<string>(), new List<string>(), new List<string>(), new List<string>(), new List<string>());
        foreach (var (text, meant) in sentences.Concat(Rows(Sayings)))
        {
            var request = Sent(text);
            if (request.Named.Question is not null || request.Named.Text.Contains("[N")) lost.Add(request.Named.Text);
            if (request.Messages.Count == 0 || new[] { "عبدالله", "ناصر", "Abdallah", "Nasser", "داليا", "Dalia" }.Any(request.Messages[1].Content.Contains) || !request.Named.Text.Contains("[T1]")) names.Add(text);
        }
        Verify.That(lost.Count == 0, $"no word of {sentences.Length + Rows(Sayings).Length} sentences is hidden " + string.Join(" / ", lost));
        Verify.That(names.Count == 0, "and none of them carries the teacher's name " + string.Join(" / ", names));

        foreach (var (text, meant) in sentences.Where(row => row.Meant != "?"))
        {
            var mask = Mask(meant);
            var reading = Answer(text, source => Rules(mask, source));
            if (reading.Questions.Count > 0 || reading.Away.Count != 1 || reading.Away.GetValueOrDefault(G(31)) != mask) wrong.Add($"{text} -> {string.Join(" ", reading.Understood.Concat(reading.Questions))}");
            // A day too many, a day too few or another day, one period more, one less, and exactly the opposite.
            var all = (1L << 35) - 1;
            var (sunday, lowest) = (Mask("Su"), mask & -mask);
            foreach (var other in new[] { mask | sunday, mask | Mask("Th"), mask & ~sunday, mask & ~Mask("We"), mask >> 7, mask << 7 & all, mask ^ lowest, mask | mask << 1 & all, mask | mask >> 1, all & ~mask }.Distinct().Where(other => other != mask && other != 0))
                if (Answer(text, source => Rules(other, source)) is { Questions.Count: 0 } taken) believed.Add($"{text} -> {string.Join(" ", taken.Understood)}");
        }
        Verify.That(wrong.Count == 0, $"{sentences.Count(row => row.Meant != "?")} clear sentences: the right reading is used " + string.Join(" / ", wrong));
        Verify.That(believed.Count == 0, "and no wrong reading of them is used " + string.Join(" / ", believed));
        foreach (var (text, _) in sentences.Where(row => row.Meant == "?"))
            foreach (var guess in new[] { "Su", "Mo", "Th", "Th:5-7", "Th:6-7", "Su:1-3", "Su:4-7", "*:1", "Su,Mo", "Mo,Tu,We,Th", "Su,Mo,Tu,We,Th", "Tu", "Su:4", "Mo:1-3" })
                if (Answer(text, source => Rules(Mask(guess), source)) is { Questions.Count: 0 }) guessed.Add($"{text} -> {guess}");
        Verify.That(guessed.Count == 0, $"{sentences.Count(row => row.Meant == "?")} ambiguous, contradictory or incomplete sentences: every guess becomes a question " + string.Join(" / ", guessed));
        CultureInfo.CurrentUICulture = new("ar");
        Console.WriteLine("         " + Answer("عبدالله غير متاح من الأحد إلى الأربعاء", source => Rules(Mask("*"), source)).Questions[0]);
        foreach (var text in new[] { "عبدالله بده يروح بكير يوم الخميس", "عبدالله معطل الأحد ومتاح الأحد", "عبدالله متاح الأحد", "عبدالله من الأربعاء للأحد معطل" }) Console.WriteLine($"         {text}: {Answer(text, source => Rules(Mask("Su"), source)).Questions[0]}");

        // Two teachers in one sentence. The third part is what belongs to the second one.
        foreach (var (text, first, second) in new[]
        {
            ("عبدالله معطل الأحد وداليا ما بتقدر أول حصة الاثنين", "Su", "Mo:1"), ("عبدالله معطل الأحد، ويجب أن تنتهي داليا قبل الحصة الخامسة يوم الخميس", "Su", "Th:5-7"), ("عبدالله وداليا معطلين من الأحد للثلاثاء", "Su,Mo,Tu", "Su,Mo,Tu"),
            ("لا تعطوا عبدالله الحصة الأولى ولا تعطوا داليا الحصة السابعة", "*:1", "*:7"), ("Abdallah is off on Sunday and Dalia is off on Monday", "Su", "Mo"), ("Abdallah must finish before period 5 on Thursday, and Dalia cannot come before period 3 on Sunday", "Th:5-7", "Su:1-2")
        })
        {
            var right = Answer(text, source => Rules(Mask(first), source) + "," + Rules(Mask(second), source, "T2"));
            var swapped = first == second ? null : Answer(text, source => Rules(Mask(second), source) + "," + Rules(Mask(first), source, "T2"));
            var missing = Answer(text, source => Rules(Mask(first), source));
            Verify.That(right.Questions.Count == 0 && right.Away.GetValueOrDefault(G(31)) == Mask(first) && right.Away.GetValueOrDefault(G(32)) == Mask(second) && swapped is not { Questions.Count: 0 } && missing.Questions.Count > 0,
                $"two teachers, neither exchanged nor left out: {text} -> {string.Join(" | ", right.Understood.Concat(right.Questions))}");
        }

        foreach (var (text, secret) in Rows(Private))
        {
            var request = Sent(text);
            var body = request.Messages.Count > 1 ? request.Messages[1].Content : "";
            Verify.That(secret.Split(' ').Append(IsEnglish(text) ? "Abdallah" : "عبدالله").All(word => !body.Contains(word)), "stays here: " + (request.Named.Question ?? request.Named.Text));
        }
        foreach (var text in new[] { "عبدالله معطل الأحد رقمه 0791234567", "عبدالله معطل الأحد abd@example.test", "Abdallah is off on Sunday, see https://example.test/a", "الأستاذ سامر معطل الأحد" })
            Verify.That(Sent(text).Named.Question is not null && Sent(text).Messages.Count == 0, "nothing is sent at all: " + text);
        CultureInfo.CurrentUICulture = culture;
        // Every common name in the place where an instruction has one.
        foreach (var form in new[] { "خلي {0} يداوم الأحد", "بدل عبدالله {0} يوم الأحد", "{0} معطل الأحد", "عبدالله متاح لأنه و{0} مسافرين", "tell {0} about Sunday", "{0} is off on Sunday" })
        {
            var known = ReportFigureChecks.ManyNames.Distinct().Where(name => name[0] < 128 || form[0] > 128).ToList();
            var seen = known.Where(name => Sent(string.Format(form, name)) is { Named.Question: null } request && (" " + request.Named.Text + " ").Contains((form.Contains("و{0}") ? " و" : " ") + name + " ")).ToList();
            Verify.That(seen.Count == 0, $"none of {known.Count} common names is sent in \"{form}\" " + string.Join(" ", seen));
        }
    }

    private static readonly string[] WeekDays = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday"];
}
