using Orbit.Ai.Text;

namespace Orbit.Web.Ai.Chat;

/// <summary>
/// Ordinary language, recognised by grammar. A list of finished words is never long enough: people write "يزودوني", "تزويدنا", "scored" and "scoring", not only the form somebody
/// thought of. So this class holds the stems of everyday words, sorted by what they are about, and builds their forms by the rules of the two languages.
///
/// It only ever says "this word is certainly ordinary". A word it does not know stays hidden, because a name that nobody foresaw must be hidden too. Where a form is ordinary AND a name
/// (فيصل is "so he arrives", شكري is "thank"), the name wins, see <see cref="AlsoNames"/>.
/// </summary>
internal static partial class OrdinaryForms
{
    // ---- Arabic verbs: past / what stands behind أ ت ن ي / the nouns of the verb. A dash means that the form is not used or is a name. ----
    private const string ArabicVerbs = """
        زود/زود/تزويد وفر/وفر/توفير قدم/قدم/تقديم أفاد/فيد/إفادة أخبر/خبر/إخبار أطلع/طلع/إطلاع أوضح/وضح/توضيح أجاب/جيب/إجابة جاوب/جاوب/جواب سأل/سأل/سؤال استفسر/ستفسر/استفسار -/رجو/- تمنى/تمنى/-
        احتاج/حتاج/احتياج لزم/لزم/لزوم حاول/حاول/محاولة شاهد/شاهد/مشاهدة نظر/نظر/نظرة لاحظ/لاحظ/ملاحظة راجع/راجع/مراجعة تابع/تابع/متابعة استعرض/ستعرض/استعراض حصل/حصل/حصول عد/عد/تعداد حسب/حسب/حساب اطلع/طلع/اطلاع
        بدأ/بدأ/بداية ابتدأ/بتدي/ابتداء انتهى/نتهي/نهاية استمر/ستمر/استمرار توقف/توقف/توقف تأخر/تأخر/تأخير تبقى/تبقى/بقية أصبح/صبح/- ظل/ظل/- -/كون/- انتظر/نتظر/انتظار استنى/ستنى/- تغيب/تغيب/تغيب
        درس/درس/دراسة درّس/درس/تدريس تعلم/تعلم/تعلم حفظ/حفظ/حفظ غاب/غيب/غياب نجح/نجح/- رسب/رسب/رسوب تفوق/تفوق/تفوق تحسن/تحسن/تحسن تراجع/تراجع/تراجع ركز/ركز/تركيز شارك/شارك/مشاركة التزم/لتزم/التزام أنجز/نجز/إنجاز
        أنهى/نهي/إنهاء أكمل/كمل/إكمال كمل/كمل/تكملة امتحن/متحن/امتحان اختبر/ختبر/اختبار صحح/صحح/تصحيح قيم/قيم/تقييم أدى/ؤدي/أداء حضر/حضر/حضور تخلف/تخلف/تخلف واظب/واظب/مواظبة قصر/قصر/تقصير
        خفض/خفض/خفض نقص/نقص/نقص ارتفع/رتفع/ارتفاع انخفض/نخفض/انخفاض تغير/تغير/تغير قارن/قارن/مقارنة صنف/صنف/تصنيف قسم/قسم/تقسيم توزع/توزع/توزع فرز/فرز/فرز لخص/لخص/تلخيص حلل/حلل/تحليل تجاوز/تجاوز/تجاوز ازداد/زداد/ازدياد هبط/هبط/هبوط
        راسل/راسل/مراسلة تواصل/تواصل/تواصل اتصل/تصل/اتصال نبه/نبه/تنبيه بلغ/بلغ/تبليغ أبلغ/بلغ/إبلاغ أعلم/علم/إعلام دعا/دعو/دعوة ناقش/ناقش/نقاش نسق/نسق/تنسيق شكا/شكو/شكوى اشتكى/شتكي/- رد/رد/رد طالب/طالب/مطالبة
        اشتغل/شتغل/شغل استخدم/ستخدم/استخدام نظم/نظم/تنظيم خطط/خطط/تخطيط أدار/دير/إدارة وظف/وظف/توظيف اختار/ختار/اختيار رشح/رشح/ترشيح غطى/غطي/تغطية صرف/صرف/صرف دفع/دفع/دفع اشترى/شتري/شراء باع/بيع/بيع استهلك/ستهلك/استهلاك
        جدد/جدد/تجديد أغلق/غلق/إغلاق سكر/سكر/تسكير أتاح/تيح/إتاحة سمح/سمح/- منع/منع/منع حدد/حدد/تحديد اختصر/ختصر/اختصار كرر/كرر/تكرار بحث/بحث/بحث فتش/فتش/تفتيش -/وجد/- لقى/لاقي/- ضيع/ضيع/ضياع تذكر/تذكر/- فكر/فكر/تفكير
        ظن/ظن/- اعتقد/عتقد/اعتقاد قرر/قرر/قرار توقع/توقع/توقع عانى/عاني/معاناة واجه/واجه/مواجهة تمكن/تمكن/تمكن استطاع/ستطيع/استطاعة أخذ/أخذ/أخذ مشى/مشي/- خرج/خرج/خروج ترك/ترك/ترك غادر/غادر/مغادرة انضم/نضم/انضمام انسحب/نسحب/انسحاب
        دخل/دخل/دخول رجع/رجع/رجوع وصل/وصل/وصول طلع/طلع/طلوع نزل/نزل/تنزيل حمل/حمل/تحميل طبع/طبع/طباعة صدر/صدر/تصدير نسخ/نسخ/نسخ شغل/شغل/تشغيل ضبط/ضبط/ضبط تأكد/تأكد/تأكد تحقق/تحقق/تحقق استلم/ستلم/استلام سلم/سلم/تسليم وقع/وقع/توقيع
        حب/حب/- كره/كره/- خاف/خاف/- تعب/تعب/تعب اهتم/هتم/اهتمام استفاد/ستفيد/استفادة تعامل/تعامل/تعامل خصص/خصص/تخصيص ألزم/لزم/إلزام استحق/ستحق/استحقاق علق/علق/تعليق ثبت/ثبت/تثبيت اقترح/قترح/اقتراح نصح/نصح/- وصى/وصي/توصية تعرض/تعرض/تعرض
        مشّى/مشي/- قعد/قعد/- وقف/وقف/وقوف سهر/سهر/- نام/نام/- لعب/لعب/لعب ركض/ركض/- سمع/سمع/- حس/حس/- حكم/حكم/- ناسب/ناسب/- ساعد/ساعد/مساعدة عاون/عاون/تعاون دعم/دعم/دعم شجع/شجع/تشجيع كافأ/كافي/مكافأة عاقب/عاقب/عقوبة أنذر/نذر/إنذار
        زاحم/زاحم/ازدحام ضغط/ضغط/ضغط تحمل/تحمل/تحمل تطلب/تطلب/متطلبات تضمن/تضمن/- شمل/شمل/- احتوى/حتوي/محتوى تعلق/تعلق/تعلق ارتبط/رتبط/ارتباط أثر/ؤثر/تأثير سبب/سبب/- أدرج/درج/إدراج أضاف/ضيف/إضافة عبأ/عبي/تعبئة استكمل/ستكمل/استكمال
        قرب/قرب/- بعد/بعد/- كبر/كبر/- صغر/صغر/- زاد/-/زيادة قل/قل/قلة كثر/كثر/كثرة زهق/زهق/- انزعج/نزعج/- انصدم/نصدم/- استعجل/ستعجل/استعجال لحق/لحق/- فات/فوت/- خسر/خسر/خسارة ربح/-/ربح كسب/كسب/كسب
        طلب/طلب/- فتح/فتح/- حذف/حذف/- أرسل/رسل/- بعت/بعت/- حجز/حجز/حجز نقل/نقل/نقل مسح/مسح/- ألغى/لغي/- نشر/نشر/نشر فهم/فهم/فهم عرف/عرف/معرفة شاف/شوف/- لقي/لاقي/- نسي/نسي/نسيان ظهر/ظهر/ظهور اختفى/ختفي/اختفاء هم/هم/- بطل/بطل/- داوم/داوم/- تساوى/تساوي/تساوي أعاد/عيد/إعادة عاد/عود/-
        نطر/نطر/- زعل/زعل/- ضحك/ضحك/- سكت/سكت/- غش/غش/- كذب/كذب/- هرب/هرب/- قلق/قلق/- تردد/تردد/تردد انتقد/نتقد/انتقاد اعترض/عترض/اعتراض تنافس/تنافس/تنافس تساءل/تساءل/تساؤل
        خلص/خلص/- صار/صير/- ضل/ضل/- انحل/نحل/انحلال تضايق/تضايق/- انبسط/نبسط/انبساط انزعج/نزعج/انزعاج جاب/جيب/- حط/حط/- بان/بين/- مرق/مرق/- زبط/زبط/- طول/طول/- زعج/زعج/إزعاج عرض/عرض/عرض شرح/شرح/شرح ربط/ربط/ربط فصل/فصل/فصل غلط/غلط/غلط حكى/حكي/حكي سوى/سوي/- عمل/عمل/عمل كتب/كتب/كتابة قرأ/قرأ/قراءة
        """;

    // ---- Arabic nouns and adjectives. Plurals that no rule builds stand next to their singular. ----
    private const string ArabicNouns = """
        طفل أطفال ولد أولاد بنت بنات شخص أشخاص زميل زملاء زميلة رفيقي رفاقي صديق أصدقاء أهل أهالي ولي أولياء أمور أب أم أخ أخت مشرف مشرفين مشرفة موظف موظفة موظفين مسؤول مسؤولة مسؤولين مرشد مرشدة عضو أعضاء فريق فرق طاقم كادر كوادر مجموعة مجموعات لجنة لجان جهة جهات طرف أطراف ناس بشر
        رقم أرقام عدد أعداد كمية كميات حجم أحجام مقدار قيمة قيم نسبة نسب مستوى مستويات درجة درجات معدل معدلات متوسط متوسطات مجموع إجمالي حصيلة بقية باقي فائض عجز نصيب حصة حد حدود أقصى أدنى زيادة فارق فروقات تفاوت تباين ترتيب مرتبة مراتب مركز مراكز صدارة قائمة قوائم كشوف كشوفات جدول
        سجل سجلات بيان بيانات معلومة معلومات تفصيل تفاصيل تفصيلي تفصيلية خلاصة نظرة صورة لمحة عرض عروض وصف نوع أنواع شكل أشكال صنف أصناف فئة فئات جزء أجزاء بند بنود عنصر عناصر حقل خانة عمود أعمدة سطر أسطر نموذج نماذج نسخة نسخ مرفق مرفقات وثيقة وثائق ورقة أوراق دفتر دفاتر قلم حقيبة
        صف شعبة فصل مرحلة مراحل فئة قسم أقسام مختبر مختبرات قاعة قاعات ساحة مكتبة مكتب مكاتب إدارة مبنى طابق غرفة غرف باب شباك مقعد مقاعد كرسي سبورة منهاج مناهج مقرر مقررات وحدة وحدات محور محاور مفهوم مفاهيم مهارة مهارات هدف أهداف نشاط أنشطة رحلة رحلات حفلة مسابقة مسابقات بطولة دورة دورات ورشة ورشات
        وقت أوقات زمن فترة فترات مدة موعد مواعيد لحظة صباحي مسائي يومي يومية أسبوعي أسبوعية شهري شهرية سنوي سنوية مبكر مبكرة مؤخرا سابقا لاحقا دائما أحيانا غالبا عادة نادرا أبدا فورا حاليا يوميا أسبوعيا شهريا سنويا عاجل عاجلة مستعجل مستعجلة سريع سريعة سريعا بسرعة بطيء بطيئة
        حال أحوال وضع أوضاع ظرف ظروف سبب أسباب نتيجة نتائج أثر آثار تأثير مشكلة مشاكل مشكلات صعوبة صعوبات عائق تحد حل حلول خيار خيارات بديل بدائل فرصة فرص خطوة خطوات طريقة طرق أسلوب أساليب وسيلة وسائل أداة أدوات خدمة خدمات ميزة ميزات خاصية قاعدة قواعد شرط شروط نظام أنظمة قانون
        رأي آراء فكرة أفكار اقتراح اقتراحات شكوى شكاوى تعليق تعليقات سؤال رد ردود جواب أجوبة نقاش حديث كلام كلمة كلمات جملة جمل نص نصوص خبر أخبار تنبيه تنبيهات بلاغ خطاب خطابات مراسلات بريد هاتف اتصال مكالمة
        مال مالي مالية تكلفة تكاليف سعر أسعار رسوم رسم قسط أقساط ميزانية راتب رواتب أجر ربح أرباح خسارة خسائر دين ديون فاتورة فواتير حساب محاسبة مصروف مصاريف مصروفات عائد عوائد تبرع
        كبير كبيرة كبار صغير صغيرة صغار قديم قديمة قدامى حديث حديثة قريب قريبة بعيد بعيدة سهل سهلة صعب صعبة عادي عادية طبيعي طبيعية مهم مهمة ضروري ضرورية أساسي أساسية رئيسي رئيسية إضافي إضافية كامل كاملة ناقص ناقصة جاهز جاهزة واضح واضحة غامض غامضة دقيق دقيقة خاطئ خاطئة سليم سليمة مناسب مناسبة ممتاز ممتازة جيد جيدة سيء سيئة ضعيف ضعيفة
        مجتهد مجتهدة مجتهدين كسول كسولة متميز متميزة متميزين متعثر متعثرة متعثرين مشاغب ملتزم ملتزمة ملتزمين مهمل مهملة مهملين متفاعل متفاعلة متفاعلين منتظم منتظمة منتظمين غائب غائبة غائبين حاضر حاضرة حاضرين مختلف مختلفة مشابه مشابهة متساو متساوية متشابه محدد محددة معين معينة مؤهل مؤهلة مؤهلين
        مشغول مشغولة مشغولين متوفر متوفرة متاح متاحة مؤرشف مؤرشفة مؤرشفين أرشيف محذوف محذوفة ملغي ملغاة مؤجل مؤجلة مستمر مستمرة متوقف متوقفة سار سارية فعلي فعلية رسمي رسمية مسموح مسموحة ممنوع ممنوعة سري سرية شخصي شخصية مشترك مشتركة متبقية متراكم متراكمة أخير أخيرة
        زهقان زهقانة زهقانين تعبان تعبانين مكتظ مكتظة مزدحم مزدحمة طويل طويلة طوال قصير قصيرة قصار ثقيل ثقيلة خفيف خفيفة غالي رخيص رخيصة قوي قوية بسيط بسيطة معقد معقدة جديد جدد عالي عالية منخفض منخفضة مرتفع مرتفعة فردي جماعي جماعية نهائي نهائية تجريبي تجريبية
        ابن أبناء ابنة ابني ابنتي والد والدة والدين أسرة أسر عائلة عائلات اسم أسماء لقب هوية جنسية عنوان عناوين منطقة مناطق مدينة مدن محافظة قرية حي دولة خاصة حكومي حكومية أهلي
        موزع موزعة مرة مرات دور أدوار فعالية فعاليات احتفال اجتماع لقاء محاضرة محاضرات واجب بحث أبحاث مشروع مشاريع تطبيق تطبيقات عملية عمليات إجراء إجراءات سياسة سياسات قرار قرارات تعليمات توجيهات لائحة لوائح ضابط ضوابط خطة إنجاز تطور تقدم تأخر إهمال كسل نشاط انضباط سلوك سلوكيات عقوبة عقوبات
        دعم مساعدة عون إرشاد إرشادات توجيه نصيحة نصائح متطلب متطلبات إمكان إمكانية إمكانيات قدرة قدرات صلاحية صلاحيات حق حقوق مسؤولية مسؤوليات ضغط ضغوط ضغوطات عبء توازن تنوع انتشار اكتظاظ ازدحام سعة طاقة
        أمر أمور حاجة حاجات احتياج احتياجات غرض أغراض موضوع مسألة مسائل قضية قضايا جانب جوانب ناحية مجال مجالات تخصص تخصصات خبرة خبرات مؤهلات سيرة شهادة منصب مناصب عمل أعمال جهد مجهود دوام عطلة عطل إجازة إجازات استراحة فسحة زي لباس نقل باص باصات مواصلات وجبة وجبات صحة
        أعلى أسفل داخل خارج وسط بداية نهاية آخر مقابل خلف أمام حول
        مدير مديرة مدراء إداري إدارية منسق منسقة مرشدة مرشدين مدرب مدربة متدرب متدربة مدرس مدرسة محاضر محاضرة مراقب مراقبة مفتش مفتشة مربي مربية مقيم مقيمة خريج خريجة مستشار مستشارة سكرتير سكرتيرة محاسبة ممرض ممرضة سائق سائقة زائر زائرة
        متطوع متطوعة تربوي تربوية تعليمي تعليمية مدرسي مدرسية فصلية أكاديمي أكاديمية بطاقة بطاقات معيار معايير تقويم تكويني ختامي مقياس مقاييس مؤشر مؤشرات كفاءة كفايات تحصيل فجوة فجوات تدخل علاج علاجي علاجية إثرائي إثرائية دافعية
        زعلان زعلانة قلقان قلقانة تعبانة جوعان جوعانة كسلان كسلانة نعسان نعسانة خجلان خجلانة غلطان غلطانة مليان مليانة حيران حيرانة عطلان عطلانة ندمان ندمانة قلق قلقة متوتر متوترة متحمس متحمسة محبط محبطة خجول خجولة
        كسر كسور معادلة معادلات جذر جذور زاوية زوايا مثلث مثلثات ضلع أضلاع مضلع دائرة دوائر محيط مساحة احتمال احتمالات قسمة ضرب طرح جمع عشري عشرية متغير متغيرات عددي قاعدة قواعد نظرية نظريات برهان
        قوة قوى سرعة تسارع كتلة طاقة حركة ضوء صوت كهرباء مغناطيس حرارة ذرة ذرات خلية خلايا نبات نباتات كائن كائنات تجربة تجارب مركب مركبات محلول أحماض خريطة خرائط
        إعراب إملاء بلاغة نحو صرف فقرة فقرات قصيدة قصائد رواية تلاوة تجويد مفرد مثنى جمع مرادف مرادفات فاصلة همزة
        مناوبة مناوبات نوبة طابور فسحة استراحة انضباط سلوك مخالفة مخالفات إنذار إنذارات مبسوط مبسوطة مبسوطين مضايق منزعج منزعجة مرتبك مرتبكة
        مقارن مقارنة أغلبية أقلية ضعف أضعاف مرتين موازنة تفوق أسبقية تساوي
        """;

    /// <summary>Words that have no other forms.</summary>
    private const string ArabicFixed = """
        أكبر أصغر أصعب أسهل أطول أقصر أسرع أبطأ أقرب أبعد أحدث أقدم أعلى أدنى أسوأ أفضل أحسن أهم أثقل أخف أرخص أغلى أوضح أدق أنشط أجمل أحلى أجدد أزحم أشطر أذكى أبسط أعقد أسبق أولى أحوج أجدر أنسب
        رد معلمي مدرسي مدراء مين هم أكثرية أقلية مجتمعين منفردين نسبيا مقارنة بالمقارنة بالمقابل مقابلهم بالعكس بالضد عكس ضد بالتساوي سواسية
        ياك ياه ياها ياهم وياك وياه ومش وما مني إلينا منك منهم منكم منا فيك فيني فينا عني عنك عنه عنها عنهم إلنا إلكم قدامي وراي معاي معنا معهم معاهم بينهم بيننا بينك حواليه لوين منوين كيفهم كيفه كيفها شلونهم وينك تكرمت تكرمتي تكرمتم سمحت زحمة أمرك بأمرك عنجد فعلا بصراحة بالمناسبة
        الواحد كلنا كلكم بعضنا حدانا غيري غيرك غيرنا لحالها لحاله وحده وحدها وحدهم ولو ولما فلما وإذا فإذا فإن وإن وأن لإن لإنه لإني كوني كونه كونها منشان عبين بينما لغاية لحتى حتى بدل عوضا فضلا علاوة نظرا وفقا بناء استنادا
        يرجى الرجاء برجاء نرجو أرجو لطفا تكرما كرما إذن إذا إلا سوى حيث حيثما بينما عندما لما لأنه لأنها لأنهم لكنه لكنها كأنه ربما لعل ليت يا أيها أيتها إياه إياها نحو عبر رغم بسبب بالتفصيل بالترتيب بالتالي أيهما أيهن كلاهما كلا كلتا بعضهم بعضها أغلب أغلبهم معظم معظمهم غالبية كافة سائر عدة شتى
        ماذا لماذا بماذا علام إلام فيما بما كما مما عما ممن لمن بمن كلما طالما أينما مهما أنه أنها أنهم أننا إنه إنها إنهم أني إني هنالك ثمة هكذا كذلك أيضا ولكن حتى سوف قط فلان
        شوية شويات هيك هيكا هلقيت هسع هسعيات لهسا لهلأ ليهلأ بعدو بعدهم لساته لساتها لساتهم لساتني كلشي اشياء هالشي هالحكي هالمرة هالكم قداش اديه اديش علشان منشان عشاني فش مفيش فشي ولاشي والله اوكيه مية مزبوط زبط بزبط بلكي يمكن اكيد طبعا مبدئيا عنجد جد زي متل لهيك فهيك وكمان وبرضو
        بلاقي بتلاقي منلاقي بعاني بنعاني مزعج صعبه تعبت تعبانة ضايع ضايعة محتار محتارة مستغرب مضغوط مضغوطة زهقان ملخبط ملخبطة مكركب ماسك ماسكة حامل واقف قاعد قاعدة ماشية رايح رايحة طالعين نازلين شايف شايفة عارف عارفة فاهم فاهمة ناسي ناسية متذكر سامع
        """;

    // ---- English ----
    private const string EnglishVerbs = """
        provide supply offer inform advise notify clarify answer reply respond request require wish prefer expect hope try attempt observe notice watch follow track monitor browse gather collect obtain receive accept reject refuse decline
        begin continue remain stay last finish complete end wait delay extend postpone happen occur appear seem become score achieve earn perform improve progress struggle revise memorize practise practice solve calculate estimate count measure rank sort filter group split divide combine
        compare differ vary exceed reach hit rise increase reduce lower climb decline shrink double communicate contact call phone text talk speak discuss mention invite remind warn alert complain comment suggest recommend confirm verify validate approve
        work hire recruit employ teach instruct guide supervise manage organise organize arrange handle cover spend cost charge earn sell purchase order renew expire archive restore store save load download print export import copy paste attach connect disconnect link lock unlock block unblock allow permit forbid prevent restrict
        find search discover lose forget remember think believe guess suppose decide choose select pick consider worry care matter concern affect depend belong contain include exclude involve represent describe summarise summarize highlight list outline
        arrive leave enter exit join quit visit attend skip return pass fail repeat retake graduate enrol enroll promote transfer withdraw sit stand walk run play eat sleep read write listen draw paint sing speak translate spell
        fix repair replace adjust adapt customise customize configure install refresh reload sync crash freeze reset click press tap scroll type drag swipe zoom hide display view preview present appear open
        keep stop fall grow slip lag catch deal plan spot rank rate top lead push force cause trigger split overlap clash miss lack own hold carry leave settle close clear clean cut drop lift raise boost gain earn benefit suffer survive succeed manage aim intend mean suit fit match
        help ask bring buy choose come do drink drive fly get give go have know let make meet pay put ride ring say see sell send set shut show steal stick take tell throw wake wear win pile stack mix guide test quiz
        hand correct outnumber outperform overtake surpass assess evaluate assign submit allocate distribute mentor coach train educate examine inspect invigilate nominate attain cheat misbehave disrupt participate engage contribute substitute scold punish praise encourage motivate
        grade mark tutor lecture supervise certify accredit resit reschedule relocate balance equal rival trail
        calm relax breathe reassure soothe argue shout complain cry laugh smile bully tease bother interrupt annoy
        look seem feel hear like dislike love hate enjoy thank apologise apologize appreciate agree disagree
        """;
    private const string EnglishNouns = """
        kid child boy girl friend mate peer colleague pupil learner graduate newcomer beginner parent guardian relative family person member staff employee supervisor principal head counsellor counselor coordinator visitor guest team crew committee department office board
        assistant administrator librarian advisor adviser inspector educator tutor trainee trainer intern instructor lecturer professor secretary accountant director headteacher schoolmaster substitute volunteer nurse driver mentor invigilator examiner assessor deputy cohort alumni sibling freshman teenager
        number figure amount quantity total sum size share portion part piece half quarter third majority minority average median range limit gap difference ratio proportion position place order list table chart graph column row record entry item field form copy sheet paper
        grade mark score result performance achievement skill concept idea topic unit chapter exercise worksheet project presentation essay activity event trip competition course workshop laboratory lab library classroom building room floor desk seat bus uniform meal break recess holiday vacation
        time moment minute hour morning evening weekend start end beginning date calendar shift slot session round phase stage
        issue problem trouble difficulty challenge reason effect impact outcome solution option choice alternative opportunity step method tool feature service rule policy condition requirement standard goal target purpose aim
        opinion feedback suggestion complaint comment word phrase sentence conversation discussion news update reminder alert letter call contact
        money budget cost fee fine salary wage profit loss debt bill receipt expense discount deal
        breakdown rundown summary overview glance insight term trimester quarter workload pressure capacity crowd overlap conflict rest remainder bunch pile load backlog queue gap streak average turnout dropout signup login visit view click session user account
        thing stuff matter case situation circumstance fact evidence sign example sample kind sort type category class level area side corner middle centre center
        application position role duty responsibility qualification certificate degree experience background career interview offer contract
        card syllabus rubric curriculum lecture tutorial seminar textbook notebook handout flashcard quiz enrolment enrollment tuition detention truancy truant plagiarism attainment punctuality probation internship apprenticeship scholarship assembly homeroom kindergarten preschool literacy numeracy vocabulary grammar arithmetic algebra geometry
        fraction equation decimal percentage triangle angle circle square root formula theorem proof geometry algebra calculus gravity velocity acceleration friction molecule atom cell organism ecosystem verb noun adjective adverb pronoun tense
        grammar vocabulary poem poet paragraph spelling punctuation synonym experiment hypothesis electricity magnet circuit acid map climate
        comparison counterpart equivalent superiority shortage surplus excess outlier benchmark baseline
        behaviour behavior habit effort attitude interest attention focus participation involvement engagement confidence progress growth
        screen button icon tab window menu field box file folder document image picture video device computer laptop phone tablet browser website site app
        """;
    private const string EnglishAdjectives = """
        big small large little high low deep wide narrow heavy light fast slow quick early late new old recent current previous former final main major minor general specific particular certain various several different similar equal same single double whole entire full empty partial complete
        good bad great poor nice fine perfect excellent terrible awful easy hard difficult simple complex clear vague correct accurate exact rough normal regular usual unusual common rare strange important necessary urgent serious useful helpful possible impossible likely unlikely available unavailable busy
        clever smart lazy careful careless responsible polite rude quiet loud active inactive present absent ready safe secure confidential personal official formal informal local global internal external digital manual automatic daily academic social financial medical
        remedial extracurricular elementary secondary primary intermediate advanced comparable corresponding respective relative collective punctual tardy diagnostic
        anxious nervous stressed hesitant afraid scared upset frustrated disappointed annoyed exhausted overwhelmed motivated ashamed curious eager
        happy sad angry tired bored confused worried lost stuck interested excited proud surprised sure unsure aware able unable
        """;
    /// <summary>Words that have no other forms, and the past forms that no rule builds.</summary>
    private const string EnglishFixed = """
        anybody anyone nobody everybody whos hows wheres whys itself apart along away off out up down over under back ahead behind onto via plus minus versus per else instead rather quite pretty fairly barely hardly nearly mostly partly largely mainly overcrowded crowded overloaded underperforming outstanding upcoming ongoing
        syllabi curricula versus against amongst respectively together altogether alike apiece mum mom dad ma pa
        the of to in at by from into onto upon toward towards through throughout despite unless whereas although though however therefore hence thus moreover besides anyway otherwise meanwhile afterwards beforehand lately nowadays sometimes often always usually seldom rarely never
        myself yourself himself herself itself ourselves yourselves themselves mine yours ours hers theirs somebody somehow sometime elsewhere everywhere nowhere whatever whenever wherever whoever whichever neither either nor
        would could should might must ought cannot cant wont couldnt shouldnt wouldnt hadnt mustnt lemme gimme gotta kinda sorta thats theres heres itll ill well youd theyre weve theyve youve hes shes
        began begun became brought built bought caught chose chosen came did done drew drawn drove eaten ate fell fallen felt found forgot forgotten froze frozen went gone grew grown had heard held hid hidden kept knew known laid led left lent let lost made meant met paid put quit read rode risen rose ran run said saw seen sold sent
        shown sat slept spoke spoken spent stood stolen struck swam taught thought threw thrown told took understood woke wore won wrote written withdrew withdrawn children men women people data criteria media staff
        """;

    /// <summary>
    /// Forms that the rules above build, or that stand in the lists, although they are also a name or a part of one. The name wins. The check of the names (--report-figures --assistant)
    /// tries several hundred first and family names, alone and with a letter joined to them, and fails as soon as one of them passes.
    /// </summary>
    private static readonly HashSet<string> AlsoNames = Split("""
        شكري فكري نظمي رسمي وجدي قدري تركي علمي عملي فيصل اشرف شرف كمال كامل كاملة سليم سليمة حاضر ثابت فراس باهي ناهي نهى نهي بشرى يزيد زايد زيدي جمعة جمعي عوني رفعت بهجت عزت حكمت نشأت مرعي ناصح نصوح صديق وصال وصلي حصري درسي راجي رجاء رجائي
        رشيد مرشد مرشدي نظيم فريقي وفريق مناف شاهد شاهدي سامي سماح سموح مطلع بيان بيانه بيان نبيه نبيهة سامح ساري سارية سار ساره حملي حامل طبعي وقعي خلف خلفي شمال شمالي غربي شرقي وسيم وسطي يمين يمينة ولدان بشر بشري بشرية اهلي رفيقي رفاقي دار داري
        حبي حبيب حبيبة ليث منيع مناع مانع دفعي عمالي حسبي حسيب سعري مبروك فهيم صالح نجيب سالم حافظ محفوظ حفظي راجح رابح ربحي ربيح عادي عادل غالب حديث حديثي فاتح ثروة مهدي هادي هداية هدايه نجاح انتصار كفاح نضال اعتماد إخلاص خلصي اخلاص
        hunter parker mark bill bills sterling love loves rose rosie grant faith grace joy hope hopes will may june april august summer dawn chase drew carol art gene dean frank major miles wade lane cliff sue pat rob bob nick jack max guy cash penny young long short price prince king duke
        مثنى برهان ساعد
        سليمان عدلي فادي دينا حلا مجالي هنا نجيبة عايد عايدة وردة وردان أمين أيهم رسمية فاخر فاخرة مالك بهية نظلة بلينا دين تمام
        باسم باسمة ضيف عيد ملك حسين عودة عمري حسني تحسين عمران عون غالية لؤلؤ مدني فتحي فهمي فهمية عرفه عرفات نقلي عهود معيد عيدي عيده تعيدي عودي بعيني همام فتحية نشرة سعيد
        ساهر ساهرة كاسب واصل حاكم حاكمة ناظم ناظمة لاحق ظاهر ظافر عارف معروف شاكر شاكرة ذاكر راضي ناجي قادر قادرة خالص عالم نافع نافعة ناصر ناصرة قاسم قاسمة معاني شامل شاملة وافر ناظر نابه واصي ناسق راغب راغبة واثق واثقة صابر صابرة نادر نادرة صادق صادقة ماهر ماهرة عاطف زاهر باهر داعي باني رابي شارف ثابتة
        منتظر منتصر معتصم مختار مختارة مهتدي مسلم مسلمة منذر مخلص مفيد مفيدة مجيب منير محسن ملهم مصلح مقبل مقدام مناضل مجاهد محارب مبارك مشرق فرحان شعبان رمضان عثمان عدنان غسان مروان عفان حنان جنان ريان سفيان نعمان سلطان عريفة عريف كارم راشد وارد وافي
        browning golding harding manning keating fielding fleming flemming dowling downing gosling banning cushing hastings rawlings billings rollings bowling golding spalding goulding dunning channing
        banks waters winters brooks woods rivers stones parsons hayes hicks bowers powers stevens saunders sanders withers masters nichols childs fields holmes wells mills hills reeves graves groves meadows burns cooks days peoples
        hunt chance porter carter cooper baker mason taylor turner walker potter fisher miller tanner cook marshall spencer harper archer foster lester chester
        لينا ليان دانا رزان سلمى صبحي صبحية ردينة ندى بندى بنهى نظمية وضحى سليمان أمل
        """);

    /// <summary>
    /// Ordinary words that some people are also called. Neither list can decide about them, so the words around them do, see QuestionMask.MeansTheWord:
    /// "علامات نهاية الفصل" is the end of the term and "الطالبة نهاية" is a girl.
    /// </summary>
    private static readonly HashSet<string> Doubtful = Split("مني نهاية انتظار معين طلعت فصلي عامل خلاص بدور يسار جديد سعر ناجح كاتب عالية سابق مساعد");
    /// <summary>"أسماء" is first of all a name. It only means "names" in front of the people it belongs to: "أسماء الطلبة".</summary>
    public static bool IsMostlyName(string word) => word is "اسماء" || word.Length > 4 && word[1..] is "اسماء";
    /// <summary>"Waiting for" is always written like this, and a person is never called so.</summary>
    private static readonly HashSet<string> OnlyWords = Split("بانتظار وبانتظار");
    public static bool IsDoubtful(string word) => !OnlyWords.Contains(word) && (IsMostlyName(word) || IsAlsoName(word));
    private static bool IsAlsoName(string word) => Doubtful.Contains(word) || word.Length > 4 && word[0] is 'و' or 'ل' or 'ب' or 'ف' && Doubtful.Contains(word[1..]);

    // Who does it: I, you, we, he. ب is the Jordanian present, س the future, ل "so that".
    private static readonly string[] Persons = [.. from mood in new[] { "", "ب", "س", "ل" } from person in new[] { "ا", "ت", "ن", "ي" } select mood + person, "ب"];
    private static readonly string[] Objects = ["", "ني", "ه", "ها", "هم", "ك", "كم", "نا", "لي", "لنا", "لك", "لكم", "لهم", "ش"];
    private static readonly string[] PastDoers = ["", "ت", "تي", "و", "وا", "نا", "تم", "تو"], PresentDoers = ["", "ي", "و", "وا", "ون", "ين"];
    // Mine, yours, his, hers, theirs, ours; two of them; several of them; "as a ...".
    private static readonly string[] Owners = ["", "ي", "ك", "ه", "ها", "هم", "هن", "كم", "نا", "ا"];
    private const int ShortestForm = 3, ShortestPresent = 4, ShortestPlural = 6, ShortestSingular = 4;

    private static readonly HashSet<string> Forms = Build();

    private static HashSet<string> Build()
    {
        var forms = new HashSet<string>();
        void Keep(string word, int shortest = ShortestForm) { word = ArabicText.Normalize(word); if (word.Length >= shortest && !AlsoNames.Contains(word)) forms.Add(word); }

        foreach (var verb in Pieces(ArabicVerbs).Select(v => v.Split('/')))
        {
            var (past, present, noun) = (verb[0], verb[1], verb[2]);
            if (past != "-") foreach (var doer in PastDoers) foreach (var thing in Objects) Keep(past + doer + thing);
            // "She told" is حكت and "they told" حكوا: the weak letter at the end of حكى is gone.
            if (past.Length > 2 && past[^1] is 'ى' or 'ا') foreach (var doer in new[] { "ت", "و", "وا" }) foreach (var thing in Objects) Keep(past[..^1] + doer + thing);
            if (present != "-") foreach (var person in Persons) foreach (var doer in PresentDoers) foreach (var thing in Objects) Keep(person + present + doer + thing, ShortestPresent);
            if (noun != "-") Noun(noun);
        }
        var nouns = Split(ArabicNouns);
        foreach (var noun in Pieces(ArabicNouns))
        {
            Noun(noun);
            // Several women of a kind that is also listed for a man: مشرف, مشرفة and so مشرفات.
            if (noun.EndsWith('ة') && nouns.Contains(ArabicText.Normalize(noun[..^1]))) Keep(noun[..^1] + "ات", ShortestPlural);
        }
        foreach (var verb in Pieces(ArabicVerbs).Select(v => v.Split('/')))
            foreach (var doer in Doers(ArabicText.Normalize(verb[0]), ArabicText.Normalize(verb[1])))
            {
                // Several people at once are never one name. One person is: ساهر is awake and also a man, so there the names win, for the woman as well.
                foreach (var several in new[] { "ين", "ات" }) Keep(doer + several, ShortestPlural);
                if (AlsoNames.Contains(doer) || AlsoNames.Contains(doer + "ه")) continue;
                Keep(doer);
                Keep(doer + "ة");
            }
        void Noun(string noun)
        {
            // "نسبة" becomes "نسبت" in front of an ending: نسبتهم, نسبتين.
            var stem = noun.EndsWith('ة') ? noun[..^1] + "ت" : noun;
            Keep(noun);
            // "أبناء" is written "أبنائي" in front of an ending.
            if (noun.EndsWith("اء", StringComparison.Ordinal)) stem = noun[..^1] + "ئ";
            foreach (var owner in Owners) Keep(stem + owner);
            foreach (var two in new[] { "ين", "ان" }) Keep(stem + two);
        }
        foreach (var word in Pieces(ArabicFixed).Concat(Pieces(EnglishFixed))) Keep(word, 2);

        foreach (var verb in Pieces(EnglishVerbs)) { Keep(verb); Keep(Plural(verb)); Keep(Past(verb)); Keep(Running(verb)); }
        foreach (var noun in Pieces(EnglishNouns)) { Keep(noun); Keep(Plural(noun)); }
        foreach (var word in Pieces(EnglishAdjectives))
        {
            Keep(word);
            Keep(word.EndsWith('y') ? word[..^1] + "ily" : word.EndsWith("le", StringComparison.Ordinal) ? word[..^1] + "y" : word + "ly");
            if (word.Length > 6) continue;   // "more difficult", not "difficulter"
            var stem = word.EndsWith('e') ? word[..^1] : word.EndsWith('y') ? word[..^1] + "i" : Doubles(word) ? word + word[^1] : word;
            Keep(stem + "er");
            Keep(stem + "est");
        }
        return forms;
    }

    /// <summary>
    /// The word for somebody who does it: كاتب from كتب, خايف and خائف from خاف, ناسي from نسي, and محتاج, متردد from the longer verbs. A short verb with a doubled letter (درّس, مدرس)
    /// looks the same as another one here, so its words stand in the list of nouns.
    /// </summary>
    private static IEnumerable<string> Doers(string past, string present)
    {
        if (past.Length == 3 && past[0] != 'ا' && past[2] != 'ا')
        {
            if (past[1] == 'ا') yield return $"{past[0]}اي{past[2]}";
            else if (past[1] != past[2]) yield return $"{past[0]}ا{past[1..]}";
        }
        if (present.Length >= 4) yield return "م" + present;
    }

    /// <summary>
    /// Words whose form alone says that they are no name. Arabic: متضايق, متعاونين, the pattern of "doing it with each other". English in small letters: "completion", "photosynthesis",
    /// "biology". A name that is built the same way stands in <see cref="AlsoNames"/>.
    /// </summary>
    public static bool HasOrdinaryForm(string token, string word) => !AlsoNames.Contains(word) && (Mutual().IsMatch(word) || word.Length >= 7 && token.All(ch => ch is >= 'a' and <= 'z') && Learned().IsMatch(word));
    [System.Text.RegularExpressions.GeneratedRegex("^(ال)?مت[^ا]ا[^ا]{2}(ه|ين|ات)?$")] private static partial System.Text.RegularExpressions.Regex Mutual();
    [System.Text.RegularExpressions.GeneratedRegex("(tion|sion|thesis|ology|graphy|metry)s?$")] private static partial System.Text.RegularExpressions.Regex Learned();

    /// <summary>
    /// What a plural or a dual can be made of: "managers" of "manager", "مادتين" of "مادة", "handing" of "handed". Only for words that are long enough to be no name by accident; the caller
    /// checks that the result is listed.
    /// </summary>
    public static IEnumerable<string> Singulars(string word)
    {
        if (word[0] is >= 'a' and <= 'z')
        {
            if (word.Length > ShortestSingular && word.EndsWith("ies", StringComparison.Ordinal)) yield return word[..^3] + "y";
            if (word.Length > ShortestSingular && word[^1] == 's' && word[^2] != 's') yield return word[..^1];
            // An adjective has no past form, so "harding" and "manning" are not made of "hard" and "man".
            if (word.Length > ShortestSingular + 2 && word.EndsWith("ing", StringComparison.Ordinal)) yield return word[..^3] + "ed";
            yield break;
        }
        if (word.Length > ShortestSingular && word.EndsWith("تين", StringComparison.Ordinal)) yield return word[..^3] + "ه";
        if (word.Length > ShortestSingular + 1 && word.EndsWith("ين", StringComparison.Ordinal)) yield return word[..^2];
    }

    private static string Plural(string word) => word.EndsWith('y') && !IsVowel(word[^2]) ? word[..^1] + "ies" : word.EndsWith('s') || word.EndsWith('x') || word.EndsWith("ch", StringComparison.Ordinal) || word.EndsWith("sh", StringComparison.Ordinal) ? word + "es" : word + "s";
    private static string Past(string word) => word.EndsWith('e') ? word + "d" : word.EndsWith('y') && !IsVowel(word[^2]) ? word[..^1] + "ied" : Doubles(word) ? word + word[^1] + "ed" : word + "ed";
    private static string Running(string word) => word.EndsWith('e') && !word.EndsWith("ee", StringComparison.Ordinal) ? word[..^1] + "ing" : Doubles(word) ? word + word[^1] + "ing" : word + "ing";
    /// <summary>"skip" becomes "skipped": a short word whose last three letters are consonant, vowel, consonant.</summary>
    private static bool Doubles(string word) => word.Length is 3 or 4 && !IsVowel(word[^1]) && word[^1] is not ('w' or 'x' or 'y') && IsVowel(word[^2]) && !IsVowel(word[^3]);
    private static bool IsVowel(char letter) => "aeiou".Contains(letter);

    private static string[] Pieces(string words) => words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    private static HashSet<string> Split(string words) => Pieces(words).Select(ArabicText.Normalize).ToHashSet();

    /// <summary>Every form that may be sent as it is, already unified.</summary>
    public static IReadOnlySet<string> All => Forms;

    /// <summary>Whether the word is a name in the first place, also with one letter joined to it: "لفيصل", "وشكري".</summary>
    public static bool IsName(string word) => AlsoNames.Contains(word) || word.Length > 3 && word[0] is 'و' or 'ل' or 'ب' or 'ف' && AlsoNames.Contains(word[1..]);
}
