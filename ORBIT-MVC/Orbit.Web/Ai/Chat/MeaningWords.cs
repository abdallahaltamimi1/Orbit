using Orbit.Ai.Text;
using Orbit.Web.Reports.Analysis;

namespace Orbit.Web.Ai.Chat;

/// <summary>What a person wants to happen, as far as one verb can tell.</summary>
public enum WantedChange { None, Add, Edit, Delete }

/// <summary>
/// The words that carry the MEANING of a request: "add", "delete", "open", "not", "I meant". They say nothing about a person, so <see cref="QuestionMask"/> never hides them.
/// Without them the model cannot tell "add channels" from "list channels", because both arrive as "[N1] channels".
///
/// An Arabic verb has dozens of forms: أضف، أضيف، تضيفلي، بدنا نضيفها. Instead of a list of sentences, this class has one line for each verb and builds its forms by the
/// rules of the language: who does it (أ، ت، ن، ي), the Jordanian ب in front, "it/them" (ها، هم) and "for me/us" (لي، لنا) behind.
///
/// The rule of <see cref="QuestionMask"/> holds here too: no form may also be a name. <see cref="Names"/> holds the ones that the rules would build.
/// </summary>
internal static class MeaningWords
{
    /// <param name="Order">How somebody is told to do it: "احذف". Several spellings are separated by a space.</param>
    /// <param name="Present">What stands behind أ/ت/ن/ي: "حذف" in "أحذف", "تحذف", "بنحذف".</param>
    private sealed record Verb(string Order, string Present, WantedChange Change = WantedChange.None);

    private static readonly Verb[] Verbs =
    [
        // Make something new. "اعمل", "سوي" and "افتح" have other meanings too ("اعمل تقرير", "افتح الصفحة"), so they are not marked as a change here.
        new("أضف", "ضيف", WantedChange.Add), new("أنشئ أنشى", "نشئ نشى", WantedChange.Add),
        new("اعمل", "عمل"), new("سوي سو", "سوي سو"), new("افتح", "فتح"), new("جهز", "جهز"), new("ابن", "بني"), new("ولد", ""), new("اكتب", "كتب"), new("ارفع", "رفع"), new("نزل", "نزل"),
        new("انشر", "نشر"), new("أرسل", "رسل"), new("ابعت ابعث", "بعت بعث"), new("سجل", "سجل"), new("استورد", "ستورد"), new("احجز", "حجز"),
        // Give, share out, ask for.
        new("أعطي أعط", "عطي عط"), new("وزع", "وزع"), new("أسند", ""), new("كلف", "كلف"), new("عين", "عين"), new("خصص", "خصص"), new("انقل", "نقل"), new("اطلب", "طلب"), new("جدول", "جدول"), new("رتب", "رتب"),
        // Change something that exists.
        new("غير", "غير", WantedChange.Edit), new("عدل", "عدل", WantedChange.Edit), new("بدل", "بدل", WantedChange.Edit), new("حدث", "حدث", WantedChange.Edit), new("صلح", "صلح", WantedChange.Edit),
        new("سمي", "سمي"), new("أجل", "أجل"), new("مدد", "مدد"),
        // Take something away.
        new("احذف", "حذف", WantedChange.Delete), new("امسح", "مسح", WantedChange.Delete), new("شيل", "شيل", WantedChange.Delete), new("أزل", "زيل", WantedChange.Delete), new("امحي", "محي", WantedChange.Delete),
        // Stop, take back, agree.
        new("الغي ألغ", "لغي لغ"), new("كنسل", "كنسل"), new("وقف أوقف", "وقف"), new("تراجع", "تراجع"), new("انسى انس", "نسى"), new("أكد", "أكد"), new("وافق", "وافق"), new("ارفض", "رفض"), new("اقبل", "قبل"), new("فعل", "فعل"), new("علق", "علق"),
        // See, go, understand.
        new("اعرض", "عرض"), new("ورجي وري فرجي", "ورجي فرجي"), new("ودي", "ودي"), new("خذ خد", "وخذ وخد"), new("وصل", "وصل"), new("ادخل دخل", "دخل"), new("روح", "روح"), new("ارجع رجع", "رجع"), new("انتقل", "نتقل"), new("اذهب", "ذهب"),
        new("اعرف", "عرف"), new("افهم فهم", "فهم"), new("اشرح", "شرح"), new("وضح", "وضح"), new("ساعد", "ساعد"), new("احك احكي", "حكي"), new("اقصد", "قصد"), new("شوف", "شوف"), new("احتاج", "حتاج")
    ];

    // "ضيف" alone is also the first half of the name ضيف الله, so it is not here (see ActionReader.LeadingOrder). With "for me" or "it" behind, it is only a verb.
    private const string JordanianAdd = "ضيفلي ضيفلنا ضيفيلي ضيفولي ضيفلو ضيفله ضيفها ضيفهم ضيفهالي ضفلي ضفلنا ضيفوا ضيفوها";

    // Who does it: I, you, we, he. The Jordanian ب stands in front (بضيف, بتضيف), and ل means "so that" (لأضيف).
    private static readonly string[] Persons = ["ا", "ت", "ن", "ي", "ب", "با", "بت", "بن", "بي", "لا", "لت", "لن"];
    // To whom and what: ي/و for a woman or several people, ها/هم for the thing, لي/لنا for me and us, ني/نا for "take me". ش belongs to "don't" (ما تحذفش).
    private static readonly string[] Endings = BuildEndings();
    private static string[] BuildEndings()
    {
        string[] doer = ["", "ي", "و", "وا"], thing = ["", "ه", "ها", "هم", "ني", "نا"], whom = ["", "لي", "لنا", "لو", "له", "لها", "لهم", "لك", "ش"];
        return (from a in doer from b in thing from c in whom select a + b + c).Distinct().ToArray();
    }

    // Built by the rules above, but also a name or a part of one: عدلي، شيلي، وصفي ...
    private static readonly HashSet<string> Names = Split("""
        ضيف ضيفي عدل عدلي عدله اسمي وضحي ودينا فتحي فتحيه عطيه بني بدلي وصلي فهمي فهميه رجعي روحي روحيه وفيه نقلي سموه سمي سميه سمين عين عيني عينه يمن علقم صلحي صلحه صلحو جهزي ودي وديه وريه وري وريد ورينا انسي انسه انس
        قبلان قبلي قبله لعين لعيني عرفه عرفات عرفي عرفو عرفو بعين نعيم حكيم حكم وليد ولدي ولديه رتبي ليلي لينا لانا بلال لبني يحيي تسنيم
        """);

    /// <summary>Small words that turn a sentence round, connect it with the one before, or show that somebody speaks to a friend.</summary>
    private static readonly HashSet<string> Particles = Split("""
        لا لأ مش مو موش ما مابدي بديش مابديش بلاش بلا بدون ولا بل مافي معلش خلص خلاص بطلت بطلنا كفى توقف إلغاء حذف إضافة تعديل تغيير إنشاء إزالة عرض فتح تبديل تحديث إضافات
        قصدي بقصد أقصد قصدك مقصدي مقصودي أعني عنيت غلط غلطت غلطان بالغلط خطأ صحيح بالعكس بدال بدلا وإنما إنما لكن بس هيك هيكا تصحيح صححلي
        خلينا خليني خلي خليها خليه خلونا تعال يلا يالله يا زلمة زلمه خوي أخوي معلم أستاذ لو سمحت سمحتي سمحتوا من فضلك فضلكم عفوا شكرا مشكور يسلمو يعطيك العافية
        ودي حابب حابه حاب محتاج محتاجة محتاجين احتاج بحاجة أبغى ابغى أبغا أريد اريد نريد نبغى نفسنا بدناش لازمني لازمنا يلزمني
        لي لنا إلي إلنا عليها عليه إليها إليه منها منه فيها هناك هون لهناك لهون لهون هاي هذي هاذي هذه هذا هاد ذلك تلك هديك
        مكان محل طريقة كيفية وين شلون ليه قائمة لائحة تعليمي تعليمية تعليميات عام عامة خاص خاصة مستقل مستقلة ثاني ثانية ثانيه تاني تانية آخر أخرى واحد وحدة
        يحلوا يحل يحلو تحل نحل ينحل يعملوا يدرسوا الأسبوع الجاي يعني إشي اشي شغلة شغلات شغله الموافقة الشاشة شاشة القائمة قسم الذكي ذكي تخطيط التخطيط أكاديمي الأكاديمي الأكاديمية
        add create make build generate delete remove erase edit modify rename update change cancel cancelled undo stop abort revert drop open close go navigate take bring move assign distribute allocate
        not no dont never nevermind mind forget wrong mistake correct correction meant mean instead rather actually sorry oops nope yeah yep sure wait hold
        want wanted wanna gonna would like could should must new another other public independent educational place smart scheduling distribution back again screen section menu way
        """);

    private static readonly Dictionary<string, WantedChange> Forms = Build();
    private static Dictionary<string, WantedChange> Build()
    {
        var forms = new Dictionary<string, WantedChange>();
        void Keep(string word, WantedChange change)
        {
            word = ArabicText.Normalize(word);
            // "بفتحي" is a form of "open", but it also reads "with Fathi".
            var behindLetter = "بلوفك".Contains(word[0]) && Names.Contains(word[1..]);
            if (word.Length >= 3 && !Names.Contains(word) && !behindLetter) forms.TryAdd(word, change);
        }
        foreach (var verb in Verbs)
        {
            foreach (var order in verb.Order.Split(' '))
                foreach (var ending in Endings) Keep(order + ending, verb.Change);
            foreach (var present in verb.Present.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                foreach (var person in Persons)
                    foreach (var ending in Endings) Keep(person + present + ending, verb.Change);
        }
        foreach (var add in JordanianAdd.Split(' ')) Keep(add, WantedChange.Add);
        return forms;
    }

    private static HashSet<string> Split(string words) => words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(ArabicText.Normalize).ToHashSet();

    private static readonly HashSet<string> All = [.. Forms.Keys, .. Particles];

    /// <summary>Whether this word, already unified, belongs to the meaning of a request, also with "and" or "the" joined to it.</summary>
    public static bool Has(string word) => QuestionPrivacy.IsOrdinary(word, All) || word.Contains('ظ') && QuestionPrivacy.IsOrdinary(word.Replace('ظ', 'ض'), All);

    /// <summary>The change this word asks for: "احذفلي" is a deletion, "اعمل" is not certain, so it is none.</summary>
    public static WantedChange Of(string word) => Find(word) ?? WantedChange.None;

    /// <summary>Whether the word is a form of one of the verbs above, so it can never be the name of a thing.</summary>
    public static bool IsVerb(string word) => Find(word) is not null;

    /// <summary>The same message with every form of "add" written as "أضف". The rules by words then need only that one.</summary>
    public static ChatWords WithPlainAdd(ChatWords words) => new(string.Join(' ', words.Text.Split(' ').Select(word => Of(word) == WantedChange.Add ? "أضف" : word)));

    // Many people write ظ for ض: "ظيفلي".
    private static WantedChange? Find(string word) => Forms.TryGetValue(word, out var change) || Forms.TryGetValue(word.Replace('ظ', 'ض'), out change) ? change : null;
}
