using Orbit.Ai.Text;
using Orbit.Web.Ai.Chat;

namespace Orbit.Web.Ai.Scheduling;

/// <summary>What a word says about somebody's time. Neutral: an ordinary word of such a sentence that decides nothing ("بده", "تحطله", "put").</summary>
internal enum TimeMeaning { Neutral, Off, On, Leaves, Comes, Stays }

/// <summary>
/// How people speak about the working time of a teacher: "معطل", "ما بتقدر تيجي", "لا تحطلها", "بده يروح بكير". The mask of <see cref="InstructionRequest"/> hides every word that it does not
/// know, so a list of finished words loses the meaning of a sentence as soon as somebody uses another person, time or ending. This class holds the stems and builds their forms by the rules
/// of written Arabic and of the Jordanian dialect: who does it (أ ت ن ي, with ب in front), whom it is about (ه، ها، له، لها), and the negation that is joined to the word (ما...ش).
///
/// The rule of <see cref="QuestionMask"/> holds here too: a form that is also a name is left out, however useful it is ("فضيله", "عطيه", "بدري"), and a word that nobody listed stays hidden.
/// Reasons of health are not here either: why a teacher is away is nobody's business outside the school.
/// </summary>
internal static class SpokenWords
{
    // Past or order / what stands behind أ ت ن ي. A dash means that the form is not used.
    private static readonly (TimeMeaning Meaning, string Verbs)[] Verbs =
    [
        (TimeMeaning.On, "قدر/قدر استطاع/ستطيع تمكن/تمكن داوم/داوم درس/درس ناسب/ناسب نفع/نفع زبط/زبط اشتغل/شتغل"),
        (TimeMeaning.Off, "غاب/غيب سافر/سافر عطل/عطل تعطل/تعطل اعتذر/عتذر تعذر/تعذر ارتاح/رتاح ريح/ريح فرغ/فرغ تفرغ/- فضي/فضي اعفي/عفي اعف/- شيل/شيل انشغل/نشغل ارتبط/رتبط استثني/ستثني استثن/ستثن"),
        (TimeMeaning.Leaves, "راح/روح روح/روح طلع/طلع مشي/مشي خلص/خلص غادر/غادر انتهي/نتهي انهي/نهي ترك/ترك"),
        (TimeMeaning.Comes, "اجا/يجي اجا/جي وصل/وصل بدا/بدا بلش/بلش حضر/حضر"),
        (TimeMeaning.Stays, "ضل/ضل بقي/بقي استني/ستني قعد/قعد تاخر/تاخر"),
        (TimeMeaning.Neutral, "حط/حط انحط/نحط اعطي/عطي عطي/عطي خلي/خلي جيب/جيب ودي/ودي نزل/نزل -/فضل -/لزم صار/صير كان/كون اخذ/اخذ اخد/اخد وضع/وضع اسند/سند جدول/جدول برمج/برمج لغي/لغي اجل/اجل التزم/لتزم طلب/طلب حب/حب -/وجد -/سمح -/سند اضطر/ضطر خفف/خفف منع/منع")
    ];

    /// <summary>Nouns and descriptions. "ة" also gives the forms with an ending: تفريغها.</summary>
    private static readonly (TimeMeaning Meaning, string Words)[] Nouns =
    [
        (TimeMeaning.Off, """
            معطل معطلة معطلين تعطيل عطلة عطله عطل اجازة اجازه اجازات مجاز مجازة مجازين مسافر مسافرة مسافرين سفر غايب غايبة غائب غائبة غايبين غياب متغيب متغيبة مشغول مشغولة مشغولين انشغال مرتبط مرتبطة مرتبطين ارتباط ارتباطات التزام التزامات
            معفي معفية معفاة معفيين اعفاء استثناء تفريغ مفرغ مفرغة ظرف ظروف موعد مواعيد مشوار مشاوير راحة استراحة دورة تدريب مؤتمر مناسبة اعتذار متعذر بلاش ممنوع ممنوعة برا غيابه غيابها مكلف مكلفة مكلفين مناوبة مناوبات اعفاؤه اعفاؤها اعفائه اعفائها استثناؤه استثناؤها
            unavailable unable impossible remove removed block out away off absent busy excused exempt exempted excuse relieve vacation holiday appointment appointments engaged commitment commitments training travelling traveling avoid
            """),
        (TimeMeaning.On, "متاح متاحة متاحين متوفر متوفرة متوفرين مداوم مداومة مداومين فاضي فاضية متفرغ متفرغة موجود موجودة موجودين available can could able works working teaches around"),
        (TimeMeaning.Leaves, "رايح رايحة مروح مروحة طالع طالعة ماشي ماشية leave leaves leaving finish finishes finished finishing done go goes ends"),
        (TimeMeaning.Comes, "جاي جاية جايين واصل واصلة come comes coming arrive arrives arriving start starts starting begin begins"),
        (TimeMeaning.Stays, "stay stays staying remain remains"),
        (TimeMeaning.Neutral, """
            دوام حضور work teach teaching ماخذ ماخذة ماخد ماخدة آخذ آخذة تدريبي تدريبية بكير مبكرا متاخرا متاخر متاخرة عدم حاطط حاططين محطوط محطوطة مجال وقت وقته وقتها ثاني ثانية تاني تانية غيرها باقي بقية نص نصف نهار نهاره صبحية ضهر الضهر الظهر ظهرا العصر صباحا مساء
            كله كلها كلو نص ونص مضطر مضطرة مضطرين متعود متعودة مهمة رسميا عدا ماعدا باستثناء سوى ليوم بيوم ويوم لعند لحد لحتي لغاية للحصة بالحصة موش مو مهو مهوش مانه مش لن لم لا ما ولا بلا رح راح حيكون سيكون
            حصتين الحصتين حصته حصتها اخيرتين الاخيرتين اوليين الاوليين اولتين الاولتين اخيره وحده واحدة اثنتين ثنتين تنتين تلات تلاتة تلت ثلاث اربع خمس ست سبع
            put schedule scheduled scheduling assign assigned give keep place day days off weekly week weeks daily weekend clear home meeting meetings lesson lessons slot slots except excluding other than half noon midday home early earlier late later soon
            sundays mondays tuesdays wednesdays thursdays first second third fourth fifth sixth seventh last two three four five six seven st nd rd th until till through thru between from before after onwards onward
            the has have having had will would shall should must may might not never no nor only just but and or is are be been being was were does do did it he she they him her his their them out in due because who which what there nobody everybody everyone somebody someone this that these those one
            """)
    ];

    // The days as they are said: الحد، التنين، التلاتا، الأربعا. "خميس" and "جمعة" without "ال" are names.
    private const string Days = "الحد التنين الاتنين اتنين تنين التلاتا تلاتا التلات التلاتاء الثلاثا ثلاثا الاربعا اربعا الثلثاء";

    private static readonly string[] Persons = ["ا", "ت", "ن", "ي"], Moods = ["", "ل", "س"];
    private static readonly string[] Doers = ["", "ي", "و", "وا", "ون"], PastDoers = ["", "ت", "ي", "و", "وا", "نا", "تو"];
    private static readonly string[] Things = ["", "ه", "ها", "هم", "و", "ني", "نا", "لي", "لك", "له", "لها", "لهم", "لو", "لنا"];
    // بده، عنده، معه، له، إله، عنه، منه، فيه، عليه and the same with "not": ما عندوش، مالوش.
    private static readonly string[] Holders = ["بد", "عند", "مع", "ل", "ال", "عن", "من", "في", "علي"], Owners = ["ي", "ك", "كم", "نا", "ه", "ها", "هم", "هن", "و"];
    private const int ShortestForm = 3;
    /// <summary>Built by the rules above, but also a name or a part of one that <see cref="OrdinaryForms"/> does not need to know.</summary>
    private static readonly HashSet<string> AlsoNames = [.. Pieces("فضيله فضيلها عطيه عطيها روحي روحيه اضل خليله خليلي خليلو").Select(ArabicText.Normalize)];

    private static readonly Dictionary<string, (TimeMeaning What, bool Denied, string? Verb)> Forms = Build();

    /// <summary>Every form that may be sent as it is, already unified.</summary>
    public static IEnumerable<string> All => Forms.Keys;

    /// <summary>What a unified word says, and whether the negation is a part of it (مبقدرش). Also with "and" or "so" joined to it. Null for a word that is not listed.</summary>
    public static (TimeMeaning What, bool Denied)? Meaning(string word) => Find(word) is { } form ? (form.What, form.Denied) : null;

    /// <summary>
    /// True when two unified words say the same: two forms of one verb (بقدر، يقدر), or two words with the same meaning for somebody's time (معطل، غايب). Letters are never compared, so a word
    /// that only looks alike is another word.
    /// </summary>
    public static bool SaySame(string one, string other) =>
        Find(one) is { } a && Find(other) is { } b && a.What == b.What && a.Denied == b.Denied && (a.What != TimeMeaning.Neutral || a.Verb is not null && a.Verb == b.Verb);

    private static (TimeMeaning What, bool Denied, string? Verb)? Find(string word) =>
        Forms.TryGetValue(word, out var meaning) || word.Length > 3 && word[0] is 'و' or 'ف' or 'ب' && Forms.TryGetValue(word[1..], out meaning) || word.Length > 4 && word.StartsWith("ال", StringComparison.Ordinal) && Forms.TryGetValue(word[2..], out meaning) ? meaning : null;

    private static Dictionary<string, (TimeMeaning, bool, string?)> Build()
    {
        var forms = new Dictionary<string, (TimeMeaning, bool, string?)>();
        void Keep(string word, TimeMeaning meaning, int shortest = ShortestForm, bool denied = false, string? of = null)
        {
            word = ArabicText.Normalize(word.Replace(" ", ""));
            if (word.Length >= shortest && !AlsoNames.Contains(word) && !OrdinaryForms.IsName(word) && !OrdinaryForms.IsDoubtful(word)) forms.TryAdd(word, (meaning, denied, of));
        }
        // The finished words first: a noun decides more clearly than a form that only looks like it.
        foreach (var (meaning, words) in Nouns) foreach (var word in Pieces(words))
            {
                Keep(word, meaning, 2);
                if (word[0] > 'z' && word.Length > 2) foreach (var owner in new[] { "ه", "ها", "هم" }) Keep((word[^1] is 'ة' or 'ه' ? word[..^1] + "ت" : word) + owner, meaning, 4);
            }
        foreach (var day in Pieces(Days)) Keep(day, TimeMeaning.Neutral);
        foreach (var holder in Holders)
            foreach (var owner in Owners)
            {
                Keep(holder + owner, TimeMeaning.Neutral, 2, of: holder);
                if (holder is "بد" or "عند" or "مع" or "ل" or "ال") foreach (var not in new[] { "ما", "م", "" }) foreach (var end in new[] { "", "ش" }) if (not + end != "") Keep(not + holder + owner + end, TimeMeaning.Neutral, 4, true, holder);
            }
        foreach (var (meaning, verbs) in Verbs)
            foreach (var verb in Pieces(verbs).Select(v => v.Split('/')))
                foreach (var thing in Things)
                {
                    var of = verb[1] == "-" ? verb[0] : verb[1];
                    if (verb[0] != "-") foreach (var doer in PastDoers) Keep(verb[0] + doer + thing, meaning, of: of);
                    // "خلي" loses its last letter for several people: خلوه، اعطوها.
                    if (verb[0][^1] == 'ي') Keep(verb[0][..^1] + "و" + thing, meaning, 4, of: of);
                    if (verb[1] == "-") continue;
                    foreach (var doer in Doers)
                    {
                        foreach (var person in Persons) foreach (var mood in Moods) Keep(mood + person + verb[1] + doer + thing, meaning, of: of);
                        if (verb[1][^1] == 'ي' && doer == "و") foreach (var person in Persons) foreach (var mood in Moods) Keep(mood + person + verb[1][..^1] + doer + thing, meaning, 4, of: of);
                        // "I can" is only ب and the verb: بقدر. "Not" is joined in front and ش behind: مبقدرش، مابتقدر.
                        foreach (var who in new[] { "ب", "بت", "بن", "بي", "من" })
                            foreach (var not in new[] { "", "م", "ما" }) foreach (var end in new[] { "", "ش" }) if (not + end == "" || doer is "" or "و" && thing is "" or "له" or "لها" or "لو" or "ه" or "ها") Keep(not + who + verb[1] + doer + thing + end, meaning, 4, not + end != "", of);
                    }
                }
        return forms;
    }

    private static string[] Pieces(string words) => words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
}
