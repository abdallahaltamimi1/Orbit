using System.Text.RegularExpressions;
using Orbit.Ai.Text;
using Orbit.Web.Reports.Analysis;

namespace Orbit.Web.Ai.Chat;

/// <summary>
/// Hides everything in a question that could be personal before a model outside ORBIT reads it. A word stays only when it is on a list of ordinary words.
/// Every other word (a name, a class, a title, an address, a long number) becomes a label such as [N1]. So a name that nobody foresaw is hidden too; a list of
/// names could not promise that. The words that say what the person WANTS (add, delete, open, not, I meant) always stay, see <see cref="MeaningWords"/>, and so do the forms of
/// everyday words that grammar proves to be ordinary, see <see cref="OrdinaryForms"/>. The words behind the labels stay in this object, on the server, and are put back when the model returns a label.
/// One object serves the question and the earlier questions of the conversation, so the same words always have the same label.
/// </summary>
/// <param name="more">Further ordinary words that this use needs, already unified. The same rule holds for them: none may also be a name.</param>
public sealed partial class QuestionMask(IReadOnlySet<string>? more = null)
{
    // An address, a link and a telephone number are one piece: their parts ("com", "79") would say something about the person as well.
    [GeneratedRegex(@"^(do|does|did|is|are|was|were|has|have|had|ca|could|would|should|must|need|wo)n['’]t\b|^(?-i:will|may) (not|be|have|need|leave|come|arrive|finish|start|attend|teach|work|only|stay)\b", RegexOptions.IgnoreCase)] private static partial Regex Negated();
    [GeneratedRegex(@"[^\s@]+@[^\s@]+|(?:https?://|www\.)\S+|\+?\p{Nd}[\p{Nd}\-() ]{6,}\p{Nd}|[\p{L}\p{M}]+|\p{Nd}+", RegexOptions.IgnoreCase)] private static partial Regex Token();
    [GeneratedRegex(@"(\p{L})\1+")] private static partial Regex Repeated();
    [GeneratedRegex(@"\[?N(\d{1,3})\]?")] private static partial Regex Labels();

    // Everyday words, with the Jordanian ones. No word here may also be a common name: that is why زين، هلا، نور، شادي and لينا are missing.
    private static readonly HashSet<string> Everyday = """
        شو شوف شوفلي شوفي ايش إيش وش ليش لشو كيفك قديش قديه أديش كمان برضه برضو هسا هسه هلأ لسا لسه بعدني بدي بدك بدنا بدهم حابب حابة عندك عندكم عندهم عنده عندها إلي إلك إلنا إلهم إله إلها معي معك فيه فيها فيهم فيني فيش مافي مافيش مش مو موش مين منو لمين
        وين فين وينها وينه وينهم إيمتى امتى إمتى متى هاد هاي هاظ هاظا هذول هدول هدا هديك هذاك هيك هيه هياه هون هناك هالأسبوع هالشهر هاليوم هالسنة هالفصل هالقناة هالواجب هالشعبة بكرا بكره بكير مبارح امبارح إمبارح الليلة الصبح المسا
        احكيلي احكي قولي قلي قل خبرني خبريني جيبلي جيب هاتلي هات اعطيني عطيني أعطيني ورجيني فرجيني ورجي طلعلي طلع بين بينلي افحص افحصلي اتأكد تأكد تأكدلي دورلي دور ابحث ابحثلي لاقي بلاقي ألاقي احسب احسبلي عدد فهمني ساعدني بقدر بتقدر أقدر نقدر ممكن
        إذا لو يعني طيب أوكي ماشي بس فقط كل كلهم كلها كلياتهم جميع حدا أحد واحد وحدة ثنتين اثنين ثلاث ثلاثة أربع أربعة خمس خمسة ست ستة سبع سبعة ثمان ثمانية تسع تسعة عشر عشرة شي شيء أشياء إشي أي لا نعم آه أيوا أيوه لأ ليس ليست لم لن قد لقد رح راح عم صار صاروا ضل ضايل ضايلي
        بقي متبقي ناقص ناقصة ناقصني لازم ضروري بدون بلا فاضي فاضية فارغ فارغة خالي خالية يوجد توجد موجود موجودة موجودين آخر أول أولى الأولى الأول الثانية الثاني الثالثة الأخيرة الأخير نفس غيره غيرها غيرهم أكتر أكثر أقل كثير كتير قليل شوي
        أنا إحنا احنا انت انتو هم همه هو هي نحن حالي حالتي لحالي نفسي تبعي تبعت تبعتي تبعون خاص خاصة خاصتي
        ناشر ناشرة نشرت نشر منشور منشورة منشورات أنشر بنشر تنشر ينشر نزلت نزل منزل منزلة منزلين بنزل حاطط حاط حاطة حطيت محطوط عامل عاملة عملت عمل معمول مضيف ضفت أضفت كتبت أنشأت منشئ مسودة مسودات مغلق مغلقة مفتوح مفتوحة منتهي منتهية انتهى خلص خلصت خلصوا
        قناة قنوات قناتي قنواتي قنواتنا واجب واجبات واجباتي واجبي وظيفة وظائف مهمة مهام فرض فروض سلم سلموا سلمت سلمه سلمها سلموه سلموها يسلم يسلموا يسلمه أسلم تسليم تسليمات متأخر متأخرة متأخرين تأخر تأخروا موعد مواعيد موعده موعدها
        صحح صححت أصحح تصحيح مصحح مصححة أقيم تقييم قيمت مقيم مراجعة مراجعتها أراجع راجعت بانتظار تنتظر ينتظر
        طالب طالبة طلاب طلابي طلبة طلبتي الطلبة شعبة شعب شعبي شعبتي صف صفوف صفي صفوفي معلم معلمين معلمة معلمات أستاذ أساتذة مدير مديرة مدرسة مدارس مدرستي مدرستنا مادة مواد موادي حصة حصص حصصي حصتي جدول جدولي جداول برنامج دوام
        اجتماع اجتماعات اجتماعي اجتماعاتي ميتنج لقاء لقاءات قادم قادمة جاي جاية جايين القادم الجاي
        توظيف طلب طلبات طلباتي طلبي متقدم متقدمين تقدمت قدمت مقدم شاغر شواغر مقابلة مقابلات مرشح مرشحين قبول رفض مقبول مقبولة مرفوض مرفوضة انقبلت انرفضت
        تقرير تقارير تقريري إحصائية إحصائيات تحليل حلل تفاعل مشاركة أداء مقارنة قارن نسبة معدل سبب أسباب نصيحة توصيات
        رصيد رصيدي رصيدنا باقة باقتي باقتنا اشتراك اشتراكي كريدت كردت كريدتس ذكاء اصطناعي الاصطناعي استهلاك استهلكت استخدمت مستخدم استخدام
        درس دروس دروسي تحضير تحضيراتي خطة خطط خططي مواد ملف ملفات كتاب كتب مصدر مصادر سنة سنوات فصل أسبوع أسبوعي يوم يومي أيام شهر شهري تاريخ وقت ساعة دقيقة
        الأحد الاثنين الثلاثاء الأربعاء الخميس الجمعة السبت صفحة رابط موقع منصة أوربت حساب حسابي حسابات إعدادات إشعار إشعارات إعلان إعلانات رسالة رسائل شكاوى بلاغ بلاغات
        اشرح اشرحلي شرح عرف تعريف قانون معادلة مسألة حل احل سؤال أسئلة اختبار اختبارات امتحان امتحانات علامة علاماتي علامات نتيجة نتائج نتائجي حضور غياب درجة درجات ملخص لخص مثال أمثلة تمرين تمارين نظرية فكرة معنى موضوع
        got gotten did didnt dont doesnt isnt arent wasnt havent hasnt im ive id youre whats wheres whos hows lets please pls plz thanks ok okay yes no maybe any anything something everything nothing nobody everybody everyone someone who whom whose am been being
        channel channels assignment assignments homework homeworks hw task tasks post posted posting posts published publish unpublished draft drafts closed open due deadline overdue late submitted submit submission submissions missing pending graded grade marking marked reviewed review
        student students pupil pupils class classes section sections teacher teachers school schools subject subjects lesson lessons plan plans planner material materials timetable schedule period periods meeting meetings upcoming scheduled interview interviews invitation
        vacancy vacancies job jobs apply applied application applications applicant applicants candidate candidates hired accepted rejected status credit credits balance subscription subscriptions remaining left used usage buy ai report reports analysis analyse analyze compare trend why because cause causes
        page pages link links find where open show tell check see look view list names name named title titled called first last second third next previous another others rest same each both without within already yet still ever again also too just only really actually currently
        account accounts user users settings notification notifications announcement announcements message messages password platform orbit dashboard profile admin manager
        explain define definition solve equation formula law theory example examples question questions quiz exam exams test tests marks result results score scores attendance absent present summary summarize meaning
        مستوى مستواي مستواه مستواها مستواهم معدلي معدله معدلها معدلهم معدلات أضعف ضعيف ضعيفة ضعاف أقوى قوي قوية متفوق متفوقين راسب راسبين رسب رسبت رسبوا ناجحين نجحت نجحوا كشف شهادة شهادتي شهادات تقديري علامته علامتي علامتها علاماته علاماتها علاماتهم نتيجتي نتيجته
        غبت غاب غابوا غابت غايب غايبة غايبين غيابي غيابه غيابها غيابهم غيابات غياباتي حضوري حضوره حضورهم حضر حضروا متغيب متغيبين تأخرت تأخري
        طب وريني اللي طلعت بعطينا يعطينا بتغيب بيغيب بغيب يغيب بأي اعتمد اعتمدوا معتمد معتمدة عليه عليها عليهم علينا أعرف نعرف وزع توزيع سجلت حركة فشل فشلت متوقع مطلوب مطلوبة نقل تحويل
        تحت مشاكل أوصل لأوصل حصته حصتها ستين سبعين ثمانين تسعين خمسين أربعين فتح يفتح feature features cost costs
        one two three four five six seven eight nine ten far miss missed misses classmate classmates giving away parent parents handed hand worksheet worksheets reply replied replies response share shares shared sharing broken signed sign people lose losing quarter quarterly finished finish started start asked ask answered waiting
        عنا الصف معلمها معلمه معلمهم معلمتها معلمتهم المزيد موافقة منيح منيحة استخدمنا استخدمناها نشرنا نشرناه نشرناها منخفض منخفضة مرتفع مرتفعة أخذت أخدت جبت علق علقت معلق معلقة xp entry entries drop drops
        إنجاز إنجازات إنجازاتي انسحب انسحبت انسحبوا منسحب منسحبين انسحاب تسجيلات انتقل انتقلوا نقطة نقاط نقاطي أوسمة أوسمتي شارة شارات شاراتي تحدي تحديات ترتيبي ترتيب تجربة تجارب تجاربي تبادل كتبي استعارة استعرت أعرت عرضت معروض معروضة
        مقابلتي مقابلاتي مقابلتك مرشحينا متقدمينا طلباتنا شواغرنا وظائفنا ناشرين معلمينا معلمينها معلميني أساتذتي طلابنا طلابها طلابه طلبتنا شعبنا صفوفنا مدارسنا فعال فعالة فعالين نشيط نشيطة نشيطين خامل خاملة خاملين فراغ فراغات فراغي فاضيين
        إيراد إيرادات إيراداتنا إيراداتها دفعة دفعات مدفوع مدفوعة مدفوعات مدفوعاتنا استرداد مبلغ مبالغ دينار اشتراكنا اشتراكهم اشتراكها اشتراكات ينتهي بنتهي بينتهي بتنتهي تنتهي بينتهوا سينتهي ستنتهي انتهت انتهاء مجاني مجانية معلق معلقة معلقين موقوف موقوفة موقوفين
        سجل سجلات تدقيق مراقبة مراقب مخالفة مخالفات محتوى صحة الأنظمة النظام خادم أعطال عطل خطأ أخطاء شغال شغالة بطيء مسجلة نمو زيادة زاد نقص نقصان ارتفاع انخفاض مجموع إجمالي متوسط بالمئة بالمية مئة الثلث الربع النصف فرق الفرق
        نازل نازلة طالع طالعة بتراجع بتراجعوا بتتراجع تحسنت تحسن بتحسن يومين أسبوعين شهرين ساعتين سنتين الماضي الماضية الفائت الجاري الحالي الحالية فات بعده قبله آخرها أكثرهم أقلهم أعلاهم منهن اللي هدولا هدولي هؤلاء كلياتها
        مرة مرات مرتين حصل حصلت حصلنا وصل وصلت كلف كلفت بلغ يبلغ تجاوز ضمن خارج داخل حول تقريبا تماما بالضبط أصلا يكون تكون صارت بصير لحد لحالهم سوا مشان عشان لأن بخصوص بالنسبة وضعي وضع وضعه وضعها وضعهم حالته حالتها حالتهم تفاصيل معلومات ملاحظة ملاحظات توزيع
        فيزياء رياضيات كيمياء أحياء علوم جغرافيا حاسوب إنجليزي إنجليزية أفكار تجريبي نهائي شهرين فصلي
        achievement achievements badge badges point points rank ranking level levels weak weaker weakest strong stronger strongest fail failed fails failing pass passed passing average averages gpa grades semester annual final midterm absence absences absents attend attended skipped
        revenue revenues income refund refunds refunded paid unpaid payment payments invoice invoices expire expires expired expiring renew renewed active inactive suspended pending registered registration registrations registrants signup signups joined
        audit log logs logged system systems health healthy error errors failure failures reported moderation flagged violation violations review reviews reviewed content free latest newest oldest recent recently ratio ratios percent percentage share experiment experiments exchange exchanges book books borrowed lent
        compare compared comparing comparison versus between difference increase increased decrease decreased dropped dropping rising grew growth highest lowest most least best worst top bottom greater fewer less more than above below under over total sum add together per
        physics math maths mathematics chemistry biology science sciences geography english
        heaviest lightest largest biggest smallest busiest longest shortest hardest easiest once twice times amount enough almost about around roughly exactly give gives given gave take takes took taken need needs needed want wants help details detail information overview situation regarding who's
        he here near nearby somewhere anywhere else except perhaps might shall kindly soon across along behind beside onto down put pull turn turned sent looking reviewing phone email
        أرغب نرغب أود أستطيع نستطيع إطلاقا الاطلاع اطلاع الانتقال الحصول الذهاب مشاهدة استعراض معرفة قيد ينتظرون يستنى تستنى بستنى بتستنى حط حطلي حطيلي جنب فوق كذا مثلها مثله زيها زيه هاتف هاتفه هاتفها رقمه رقمها
        لدينا ولدينا بعملي بنشره وشو قارنلي قارنيلي أفضل أحسن انقبل انقبلوا انرفض انرفضوا قبلنا رفضنا موقوف موقوفة موقوفين
        week weeks month months year years day days today yesterday tomorrow term semesters since until during daily weekly monthly overall busiest busy doing going done got them those these their theirs his her him
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(ArabicText.Normalize).ToHashSet();
    // "الاعتماد" (the approval) is ordinary. Without "ال" it is also a first name, so only the forms with it are here.
    private static readonly HashSet<string> Approval = "approval approvals approve approves approved approving unapproved awaiting await الاعتماد للاعتماد بالاعتماد اعتمادها اعتمادهم الموافقات للموافقة"
        .Split(' ').Select(ArabicText.Normalize).ToHashSet();

    // "ضايل علي واجبات": here "علي" means "on me". It may only be read that way behind a word of owing and when no hidden word follows, because "ضايل علي محمود" can be a person.
    private static readonly HashSet<string> Owed = "ضايل ضايله ضل ظل باقي متبقي مطلوب مطلوبه مستحق لازم فرض تراكم تراكمت انحسب محسوب".Split(' ').Select(ArabicText.Normalize).ToHashSet();
    private static readonly HashSet<string> AskWhat = "شو ايش وش ما ماذا كم قديش اديش في فيه".Split(' ').Select(ArabicText.Normalize).ToHashSet();
    private static readonly HashSet<string> Work = "واجب واجبات وظيفه وظايف وظائف مهمه مهام فروض تسليم تسليمات امتحان امتحانات اختبار اختبارات اشي شي".Split(' ').Select(ArabicText.Normalize).ToHashSet();

    // "على" (on) and the name "علي" have the same letters once they are unified, so this one is decided by its spelling.
    private const string On = "على", OnOrName = "علي";
    // The same for "هلا" (now is written هلأ), "آية" (which is written أية), "لانا", which would pass as ل and أنا, and "وصفي", which would pass as و and صفي, "منى", which is written like "مني" (from me), and "وفية", which is written like "وفيه".
    private static readonly string[] Names = ["هلا", "آية", "لانا", "وصفي", "منى", "وفية"];

    /// <summary>A word behind one of these is most likely a name, so it is never taken for a misspelled ordinary word.</summary>
    private static readonly HashSet<string> BeforeNames = "طالب الطالب طالبة الطالبة معلم المعلم معلمة المعلمة أستاذ الأستاذ مدير المدير اسم اسمه اسمها مدرسة المدرسة student teacher school named called name mr mrs".Split(' ').Select(ArabicText.Normalize).ToHashSet();
    /// <summary>Words that a person follows, although they are no title: "عند", "مع", "وين".</summary>
    private static readonly HashSet<string> WithSomebody = "عند مع وين فين وضع كيف احكيلي عن ل".Split(' ').Select(ArabicText.Normalize).ToHashSet();
    /// <summary>Things that people give a name.</summary>
    private static readonly HashSet<string> Titled = "قناة بقناة لقناة وقناة مدرسة بمدرسة لمدرسة ومدرسة".Split(' ').Select(ArabicText.Normalize).ToHashSet();
    private const int ShortestCorrected = 6, ShortestStem = 4;
    private static readonly string[] Pronouns = ["هم", "ها", "هن", "كم", "نا"];

    private readonly List<string> _hidden = [];

    /// <summary>For a text that is about people, such as "خلي ناجح يداوم": a word that is also a name is only read as a word when the caller lists it. The chat does not set this.</summary>
    public bool AboutPeople { get; init; }

    /// <summary>The question as a model may read it. Signs are left out: only ordinary words, short numbers and labels remain.</summary>
    public string Hide(string question)
    {
        var parts = new List<string>();
        var open = new List<string>();
        void Close()
        {
            if (open.Count == 0) return;
            parts.Add(Label(string.Join(' ', open)));
            open.Clear();
        }
        var before = "";
        // "don't" is one word with a meaning of its own. Cut at the apostrophe it would lose exactly the negation.
        question = question.Replace("n't", "nt", StringComparison.OrdinalIgnoreCase).Replace("n’t", "nt", StringComparison.OrdinalIgnoreCase);
        var tokens = Token().Matches(question);
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            var word = Sendable(tokens, i, before, open);
            before = ArabicText.Normalize(token.Value);
            if (word is null) { open.Add(token.Value); continue; }
            Close();
            parts.Add(word);
        }
        Close();
        return string.Join(' ', parts);
    }

    /// <summary>
    /// The same for a text that must keep its form, such as an instruction whose words the model quotes: only the hidden words are replaced, and signs stay where they are.
    /// A label that already stands in the text ("[T1]") is no word and stays too.
    /// </summary>
    public string HideInPlace(string text)
    {
        var (result, open, tokens, before, copied) = (new System.Text.StringBuilder(), new List<string>(), Token().Matches(text), "", 0);
        for (var i = 0; i < tokens.Count; i++)
        {
            // "Don't": cut at the apostrophe it would look like the name Don, and the sentence would lose exactly its negation. "will be" is no Will, and "يوم خميس" is a day.
            var word = Negated().IsMatch(text[tokens[i].Index..]) || before is "يوم" or "كل" && tokens[i].Value is "خميس" or "جمعة" ? tokens[i].Value : Sendable(tokens, i, before, open);
            before = ArabicText.Normalize(tokens[i].Value);
            if (word == tokens[i].Value) { open.Clear(); continue; }
            var last = i;
            if (word is null)
            {
                // A first and a family name are one person, so they get one label.
                open.Add(tokens[i].Value);
                while (last + 1 < tokens.Count && string.IsNullOrWhiteSpace(text[(tokens[last].Index + tokens[last].Length)..tokens[last + 1].Index]) && Sendable(tokens, last + 1, ArabicText.Normalize(tokens[last].Value), open) is null) open.Add(tokens[++last].Value);
                before = ArabicText.Normalize(tokens[last].Value);
            }
            var end = tokens[last].Index + tokens[last].Length;
            result.Append(text, copied, tokens[i].Index - copied).Append(word ?? Label(text[tokens[i].Index..end]));
            (copied, i) = (end, last);
        }
        return result.Append(text, copied, text.Length - copied).ToString();
    }

    /// <summary>The word as it may be sent, corrected when it is a slip of an ordinary word, or null when it must be hidden.</summary>
    /// <param name="open">The hidden words right in front of it.</param>
    private string? Sendable(MatchCollection tokens, int i, string before, List<string> open)
    {
        var token = tokens[i];
        return IsOrdinary(token.Value, more) && !LooksLikeName(tokens, i, open) && MeansTheWord(tokens, i, before, open) || token.Value == OnOrName && open.Count == 0 && MeansOnMe(before, i + 1 < tokens.Count ? tokens[i + 1].Value : null) || MeansDuration(before, token.Value) && open.Count == 0 ? token.Value : open.Count == 0 && !BeforeNames.Contains(before) ? Corrected(token.Value) : null;
    }

    /// <summary>
    /// English writes a name with a capital letter, so in the middle of a sentence "Small" is a person and "small" is not. That decides about the words that only grammar calls ordinary
    /// (<see cref="OrdinaryForms"/>), and about every word right behind a hidden name: "Sarah Best". A subject is no name ("Physics"), and in a message that writes every word with a
    /// capital the letter says nothing.
    /// </summary>
    private bool LooksLikeName(MatchCollection tokens, int at, List<string> open)
    {
        static bool Capital(string word) => word.Length > 1 && word[0] is >= 'A' and <= 'Z' && word.Skip(1).All(char.IsLower);
        var word = tokens[at].Value;
        // In an instruction the first word in front of "is" or "teaches" is who it is about: "Case is off on Sunday".
        if (AboutPeople && more is not null && at == 0 && Capital(word) && tokens.Count > 1 && tokens[1].Value is "is" or "has" or "was" or "will" or "can" or "cannot" or "must" or "should" or "teaches" or "takes" or "covers" or "works" or "leaves" or "comes" or "needs" or "wants")
            return !more.Contains(ArabicText.Normalize(word)) && !Records.SubjectNames.Others(word).Any();
        // An English word with a capital letter between Arabic ones: "خلي Case يداوم", "وCase".
        if (AboutPeople && more is not null && word[0] > 'z' && word.SkipWhile(ch => ch > 'z').ToArray() is { Length: > 1 } behind && Capital(new(behind))) return !more.Contains(ArabicText.Normalize(new(behind)));
        if (AboutPeople && more is not null && Capital(word) && (at > 0 && tokens[at - 1].Value[0] > 'z' || at + 1 < tokens.Count && tokens[at + 1].Value[0] > 'z')) return !more.Contains(ArabicText.Normalize(word)) && !Records.SubjectNames.Others(word).Any();
        if (at == 0 || !Capital(word) || Records.SubjectNames.Others(word).Any() || !tokens.Any(t => char.IsLower(t.Value[0]))) return false;
        return open.Count > 0 && Capital(open[^1]) || !IsListed(ArabicText.Normalize(word));
    }

    /// <summary>
    /// A word that is also a name (<see cref="OrdinaryForms.IsDoubtful"/>) is only read as the word when nothing speaks for a person: something it belongs to stands behind it ("نهاية الفصل", "بدور على"),
    /// or no hidden word is next to it and the word before does not lead to a person ("الطالبة", "عند").
    /// </summary>
    private bool MeansTheWord(MatchCollection tokens, int at, string before, List<string> open)
    {
        var word = ArabicText.Normalize(tokens[at].Value);
        // What follows "channel" or "school" with an article is what somebody called it: "قناة المختبر".
        if (Titled.Contains(before) && word.StartsWith("ال", StringComparison.Ordinal) && !IsListed(word)) return false;
        if (!OrdinaryForms.IsDoubtful(word)) return true;
        var next = at + 1 < tokens.Count ? tokens[at + 1].Value : null;
        if (open.Count == 0 && next is not null && (next.StartsWith("ال", StringComparison.Ordinal) || next is On or "عن" or "ع") && IsOrdinary(next, more)) return true;
        // Names are what an instruction is about ("خلي ناجح يداوم"), so there only the words that a use lists itself are read this way.
        return (!AboutPeople || more?.Contains(word) == true) && open.Count == 0 && !OrdinaryForms.IsMostlyName(word) && !BeforeNames.Contains(before) && !WithSomebody.Contains(before) && (next is null || IsOrdinary(next, more));
    }

    /// <summary>"How long" and "too long" ask for a time. Anywhere else "Long" can be a family name.</summary>
    private static bool MeansDuration(string before, string token) => token is "long" && before is "how" or "too" or "so" or "as" or "very";

    private bool MeansOnMe(string before, string? next) =>
        Owed.Contains(before) && (next is null || IsOrdinary(next, more)) || AskWhat.Contains(before) && next is not null && Work.Contains(ArabicText.Normalize(next));

    /// <summary>
    /// The ordinary word somebody meant: "شووو" is "شو", "طالبب" is "طالب" and "assignmets" is "assignments". Only that word of the list is sent, never what was typed. Null when it is not clear:
    /// several words are equally near, the word is short, or it is written like an English name.
    /// </summary>
    internal static string? Corrected(string token)
    {
        var word = ArabicText.Normalize(token);
        if (OrdinaryForms.IsName(word)) return null;
        if (word.Length < 3 || !word.All(char.IsLetter) || char.IsUpper(token[0]) && token.Skip(1).Any(char.IsLower)) return null;
        var single = Repeated().Replace(word, "$1");
        if (single != word && single.Length > 1 && IsOrdinary(single)) return single;
        if (word.Length < ShortestCorrected) return null;
        var near = Everyday.Where(w => w.Length >= ShortestCorrected - 1 && w[0] == word[0] && OneApart(w, word)).Take(3).ToList();
        // A letter that was left out is the most frequent slip, so the longer word decides between two.
        if (near.Count == 2 && near.Count(w => w.Length > word.Length) == 1) return near.First(w => w.Length > word.Length);
        return near.Count == 1 ? near[0] : null;
    }

    /// <summary>One letter more, less, different or changed places.</summary>
    private static bool OneApart(string a, string b)
    {
        if (a.Length < b.Length) (a, b) = (b, a);
        if (a.Length - b.Length > 1 || a == b) return false;
        var at = 0;
        while (at < b.Length && a[at] == b[at]) at++;
        if (a.Length > b.Length) return a[(at + 1)..] == b[at..];
        return a[(at + 1)..] == b[(at + 1)..] || at + 1 < a.Length && a[at] == b[at + 1] && a[at + 1] == b[at] && a[(at + 2)..] == b[(at + 2)..];
    }

    /// <summary>Hides these words as a whole and returns the label that stands for them. An e-mail address or a quoted title stays in one piece this way.</summary>
    public string Label(string words)
    {
        var at = _hidden.FindIndex(h => ArabicText.Normalize(h) == ArabicText.Normalize(words));
        if (at < 0) { _hidden.Add(words); at = _hidden.Count - 1; }
        return $"[N{at + 1}]";
    }

    /// <summary>The person's own words again, wherever the model returned a label. An unknown label becomes nothing.</summary>
    public string Reveal(string text) => Labels().Replace(text, m => int.Parse(m.Groups[1].Value) is var n && n >= 1 && n <= _hidden.Count ? _hidden[n - 1] : "").Trim();

    /// <summary>Whether anything was hidden at all.</summary>
    public bool HidesNothing => _hidden.Count == 0;
    /// <summary>Whether a value of the model holds a label. The word behind it is not proven to be the name of anything in ORBIT.</summary>
    public static bool HasLabel(string text) => Labels().Matches(text).Any(m => m.Value.Contains('['));

    /// <summary>Whether a value of the model holds a label that stands for nothing here. Such a limit is lost, so the reply cannot be used.</summary>
    public bool Lost(string text) => Labels().Matches(text).Any(m => text.Contains('[') && (int.Parse(m.Groups[1].Value) is var n && (n < 1 || n > _hidden.Count)));

    /// <summary>Whether hidden words may be a name: English words with a capital letter, and any Arabic word when the caller must not take the risk. Used for a remark to the person, never to decide what is hidden.</summary>
    public static bool LooksLikeName(string hidden, bool arabicToo) => hidden.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Any(w => w[0] is >= 'A' and <= 'Z' ? w.Length > 2 && w.Skip(1).All(char.IsLower) : arabicToo && w[0] > 'z' && w.Length > 2);

    /// <summary>Whether this word may be sent as it is.</summary>
    /// <remarks>Without the words around it, a word that can also be a name counts as one.</remarks>
    public static bool IsOrdinary(string token) => !OrdinaryForms.IsDoubtful(ArabicText.Normalize(token)) && IsOrdinary(token, null);

    /// <summary>Whether the word itself stands in one of the lists, so that nobody had to build it by a rule.</summary>
    private bool IsListed(string word) => QuestionPrivacy.IsOrdinary(word, Everyday) || MeaningWords.Has(word) || more is not null && QuestionPrivacy.IsOrdinary(word, more);

    private static bool IsOrdinary(string token, IReadOnlySet<string>? more)
    {
        var word = ArabicText.Normalize(token);
        if (word.Length <= 1) return true;
        if (char.IsDigit(word[0])) return word.Length <= 2;   // a grade or a count, never a phone or student number
        if (word == OnOrName) return token == On;
        if (Names.Any(name => token.EndsWith(name, StringComparison.Ordinal) && token.Length - name.Length <= 2)) return false;
        if (Approval.Contains(word)) return true;
        if (OrdinaryForms.IsName(word) && !Everyday.Contains(word)) return false;
        bool Listed(string w) => (Everyday.Contains(w) || MeaningWords.Has(w) || QuestionPrivacy.IsOrdinary(w, Everyday)) && !OrdinaryForms.IsName(w);
        bool Known(string w) => QuestionPrivacy.IsOrdinary(w, Everyday) || MeaningWords.Has(w) || more is not null && QuestionPrivacy.IsOrdinary(w, more) || QuestionPrivacy.IsOrdinary(w, OrdinaryForms.All);
        // Jordanians join "to the" and "this" to the next word: "عالصفوف" is "على الصفوف" and "هالقناة" is "هذه القناة". What follows must be ordinary by itself.
        if ((word.StartsWith("عال", StringComparison.Ordinal) || word.StartsWith("هال", StringComparison.Ordinal)) && word.Length >= 6 && Known(word[3..])) return true;
        // Two of something, or several people of a listed kind: "مادتين", "managers". The rest must be a listed word, and a name still wins, see OrdinaryForms.IsName above.
        if (OrdinaryForms.Singulars(word).Any(Listed) || OrdinaryForms.HasOrdinaryForm(token, word)) return true;
        // "تسليمهم" is the ordinary "تسليم" with "their", and "نسبتهم" is "نسبة". A short rest is not enough: it could be a part of a name.
        return Known(word) || Pronouns.Any(p => word.Length - p.Length >= ShortestStem && word.EndsWith(p, StringComparison.Ordinal) && word[..^p.Length] is var stem
            && (Known(stem) || stem[^1] == 'ت' && Known(ArabicText.Normalize(stem[..^1] + "ة"))));
    }
}
