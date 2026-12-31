using Orbit.Web.Ai.Chat;

/// <summary>
/// Common first and family names, Arabic and English. None of them may be sent to a model as an ordinary word, however many everyday words the mask learns.
/// Left out are the few that are first of all words of a school, such as "طلب", "Marks" and "Page": the mask cannot tell them apart without the words around them.
/// </summary>
internal static partial class ReportFigureChecks
{
    internal static readonly string[] ManyNames = """
        أحمد محمد محمود خالد عمر علي حسن حسين إبراهيم يوسف عبدالله سعيد سعد سالم سليم سليمان كريم كمال كامل جمال جميل جهاد زيد زين زياد ياسر ياسين يزن يحيى
        ليث لؤي ماهر مازن معاذ منصور مهند موسى نادر ناصر نبيل نضال هاني هيثم وائل وسام وليد بلال بشار بدر بهاء باسل باسم تامر تمام ثائر حازم حاتم حمزة رائد
        رامي رعد زكريا سامر سامي سيف شادي صالح صلاح طارق طلال عادل عامر عدنان عدلي عصام عماد غسان غيث فادي فارس فراس فهد فيصل قاسم قيس كنان لطفي مجد مراد مسلم
        مصطفى معتز نزار فاطمة عائشة مريم زينب سارة ليلى لينا لين لمى لمار لانا ليان رنا ريم رهف روان رؤى رغد دانا دينا ديما دعاء هبة هديل هدى هلا هند هالة نور
        نورا نوال نادية ناديا منى مها ميس مي مرام ملك آلاء إسراء أسماء أمل أماني إيمان بتول بسمة بيان تالا تقى جنى حلا حنين خديجة رزان سجى سلمى سمر سمية سندس
        شهد شيماء صباح ضحى عبير غادة غدير فرح كوثر لبنى نجاح نداء نسرين هيا وفاء ولاء وعد ياسمين العمري التميمي الخطيب المصري الزعبي الشريف الحسن العبادي حمد
        الطراونة المجالي الرواشدة القضاة الخالدي النجار الحداد عبيدات الشمري خميس جمعة رجب شعبان رمضان ربيع نيسان رجاء عوض هنا هناء عدل وصفي فهمي فهيم رفعت
        رفيق رفاه عرفات عرفة معروف شكري شاكر مشاري نزيه نزيهة وديع وديعة وداد ودود رجائي راجي راجح صبحي صبحية صبري صابر صابرين فتحي فتحية فتاح مفتاح عبدالفتاح
        فتوح نبيه نبيهة نجيب نجيبة نجلاء نجوى ناجي ناجح منجد سامح سماح سميح سميحة سموح مسعود مسعدة سعاد سعدية سعيدة أسعد إسعاد سعود سلطان سلطانة سند سنابل
        سناء ثناء وسيم وسن وئام وفيق وفية توفيق موفق منيف منيرة منير منار نوار نورة نواف نايف نائل نائلة نبراس نهى نهاد نهلة نوف نسيم نسيمة نعيم نعمة نعمان
        عطا عطية عطاالله عاطف عاطفة عواطف معطي عاكف عاهد عهد عياد عيد عيسى عيشة عايش عايد عايدة عودة عواد عويس عيون واصف واصل وجدان وجدي وجيه وحيد وردة وردان
        ولادة خولة خليل خليفة خلف مخلص مخلد خلدون خلود خضر خيري خيرية خير خيرالله خالدة حذيفة حافظ حفيظ حفصة محفوظ حسام حسنين حسنية حسني محسن إحسان حسان حسناء
        حسيب حسبي حليم حلمي حليمة حكمت حكيم حنان حنا حيدر حابس حاكم حامد حميد حميدة حمدي حمدان حمود محمدين مأمون أمين أمينة أمينه آمنة مؤمن مؤيد مؤنس أنس أنيس
        أنيسة إياد إيهاب أيهم أيوب أيمن أشرف شرف أدهم أديب أدب أروى أريج أسامة أسيل أصالة إخلاص اعتدال اعتماد افتخار ابتسام ابتهال انتصار انتظار إنعام إكرام
        أكرم إلهام إيناس إيلاف ألفت إقبال تحسين تيسير تسنيم تغريد تهاني توجان تركي توحيد ثروت ثريا ثامر جابر جبر جعفر جلال جليل جميلة جواد جود جودي جوري جيهان
        جاد جاسم جوهرة حربي حرب رابح رابعة راشد راشدة رشيد رشدي رشاد رشا راضي رضا رضوان رضية راكان رفقي رفيقة ركان رمزي رمزية رسمي رسمية رياض ريان ريما روحي
        روحية رولا ربا ربى ربحي ربحية ردينة رندة رائدة رافع رافت رأفت رؤوف زاهر زاهي زهير زهرة زهراء زكي زكية زايد زيدان زيدون ساري سارية ساهر سائد سائدة سوسن
        سهير سهيل سهى سهام سيرين سفيان شاهر شاهين شاهد شهاب شهيرة شريف شريفة شروق شفيق شفيقة شوقي شكرية شمس شهيناز شهلا شيرين صادق صدقي صديق صدام صقر صهيب
        صفوان صفاء صفية صافي ضياء ضاحي ضرار ضيف طه طاهر طلعت طيبة ظافر ظاهر عاصم عامرة عابد عاكفة عباس عبد عبدالكريم عبدالرحمن عثمان عزام عزت عزيز عزيزة عزمي
        عفاف عقل عقيل عكرمة علاء عليان عليا عمار عمران عنان عنود عوني عون عناد غازي غالب غالية غانم غفران غياث غيداء فاتن فاتح فاخر فاخرة فايز فايزة فائز فائق
        فاروق فاضل فداء فخري فرج فرحان فرات فريد فريدة فضل فضيلة فكري فلاح فواز فوزي فوزية فؤاد فيروز فيحاء فلك فردوس قادر قدري قتيبة قحطان قصي قمر كاظم كاملة
        كايد كرم كريمة كفاح كلثوم كوكب كندة لجين لمياء لميس لورين لؤلؤ ليالي ماجد ماجدة ماهرة مالك مبارك مبروك متعب مثنى مجاهد مجدي مجدولين محارب محمدية مرعي
        مروان مروة مرح مرشد مرزوق مسلمة مشعل مشهور مصعب مصلح مطيع مطلق معاوية معين معالي ممدوح ملاك منال منذر منتصر مهدي مهيب ميرفت ميسون ميساء ميسر ميار مياس
        ميلاد مؤمنة منية منيع مناع مناف ناهد ناهي نادين نبال ندى ندين نرمين نشأت نصر نصار نصري نصوح نظمي نظمية نظيم نعمات نمر نهاية نوري نورس نوفل نايفة هادي
        هاجر هارون هاشم هشام هلال همام هيام هيفاء هزاع هايل هداية وضاح وضحى وجيهة وصال ياقوت يارا يزيد يعقوب يعرب يمان يمنى يونس يسرى يسار يقين يافا وهيب وهبي
        وهبة حداد نجار خطيب مصري شامي حلبي نابلسي مقدسي غزاوي خليلي كركي معاني عقباوي تكريتي بغدادي حوراني عجلوني إربد زعبي بطاينة روسان حجازي شطناوي ملكاوي
        خصاونة عتوم غرايبة هنداوي طعاني جراح عمايرة ردايدة طوالبة بني قضاة مومني ربابعة شوابكة عدوان عبادي حديد فايزي بلقاوي مجالي طراونة معايطة صرايرة ضمور
        حباشنة مبيضين ذنيبات قطاونة سحيمات عضايلة رواشدة نوايسة بطوش هلسة قسوس زيادين حجازين عكشة مدانات بقاعين صناع رفوع حويطات نعيمات ذيابات عمارين كساسبة
        خلايلة زيود خوالدة حراحشة مشاقبة سرحان عموش خزاعلة شديفات دغمي سردية صخر خريشا جازي ابوتايه سعودي عواملة نسور عربيات حياري خرابشة حمارنة دبابنة حدادين
        عازر سماوي قندح مرجي فاخوري كيالي طوقان عبدالهادي نمري صباغ دباس حوامدة عطيات صوالحة عجارمة دعجة لوزي قاضي بخيت حنيطي زبن جبور خضير شويكة ازرق اسمر
        ابيض اشقر اخرس صايغ خياط لحام بيطار عطار قباني طباع سمان زيات عساف جزار حلاق ساعاتي كاتب مدني شرباتي حصري قطان طحان دقاق فران نحاس ابتهاج احلام ازهار
        اشواق امتياز امجاد اميرة امير انوار اوس ايات بثينة بدور بدرية براء براءة بركات برهان بسام بشرى بشير بلقيس بهجت بهية جنان جهينة جوان جمانة حسنى دلال
        دلع دنيا رباب رحاب رحمة رقية رونق ريتال رتيبة زمزم زهور سحر سلوى سماء سوار سيلا شام شذى شذا شيخة صبا صابرة ضي عبلة عتاب عروب عزة غرام غزل فاتنة فنن
        قطر كارمن كاميليا لارا لطيفة لطيف ماريا مادلين محاسن مسك مشاعل مزن نبأ نغم نقاء نهاوند هنادي هيلين وجنات ورد يسر يمامة نيرمين نظلة نعمت باهي باهر بهيج
        سليمة عنبر عوف مطر وقاص جنات ريناد ريتاج تولين جوانا ميرا ميرال سيلين تاليا Ahmad Mohammad Omar Khaled Sara Lina Layla Noor Hala Rami Zaid Yousef
        Fatima Basma Nabil Dana Mark Will Hope Grace May June April Rose Bill Smith Tamimi Haddad James John Robert Michael William David Richard Joseph
        Thomas Charles Christopher Daniel Matthew Anthony Donald Steven Paul Andrew Joshua Kenneth Kevin Brian George Edward Ronald Timothy Jason Jeffrey Ryan
        Jacob Gary Nicholas Eric Jonathan Stephen Larry Justin Scott Brandon Benjamin Samuel Gregory Frank Alexander Raymond Patrick Jack Dennis Jerry Tyler
        Aaron Jose Henry Adam Douglas Nathan Peter Zachary Kyle Walter Harold Jeremy Ethan Carl Keith Roger Gerald Christian Terry Sean Arthur Austin Noah
        Lawrence Jesse Joe Bryan Billy Jordan Albert Dylan Bruce Willie Gabriel Alan Juan Logan Wayne Ralph Roy Eugene Randy Vincent Russell Louis Philip
        Bobby Johnny Bradley Mary Patricia Jennifer Linda Elizabeth Barbara Susan Jessica Sarah Karen Lisa Nancy Betty Sandra Margaret Ashley Kimberly Emily
        Donna Michelle Carol Amanda Melissa Deborah Stephanie Rebecca Laura Sharon Cynthia Dorothy Amy Kathleen Angela Shirley Brenda Emma Anna Pamela Nicole
        Samantha Katherine Christine Helen Debra Rachel Carolyn Janet Maria Catherine Heather Diane Olivia Julie Joyce Victoria Ruth Virginia Lauren Kelly
        Christina Joan Evelyn Judith Andrea Hannah Megan Cheryl Jacqueline Martha Madison Teresa Gloria Janice Ann Abigail Sophia Frances Jean Alice Judy
        Isabella Julia Amber Denise Danielle Marilyn Beverly Charlotte Natalie Theresa Diana Brittany Doris Kayla Alexis Lori Faith Joy Ivy Lily Daisy Violet
        Ruby Pearl Crystal Jade Gemma Penny Eve Dawn Summer Johnson Williams Brown Jones Garcia Miller Davis Rodriguez Martinez Wilson Anderson Taylor Moore
        Jackson Martin Lee Thompson White Harris Clark Lewis Robinson Walker Young Allen King Wright Hill Flores Green Adams Nelson Baker Hall Rivera Campbell
        Mitchell Carter Roberts Parker Turner Phillips Evans Edwards Collins Stewart Morris Rogers Reed Cook Morgan Bell Murphy Bailey Cooper Richardson Cox
        Howard Ward Peterson Gray Watson Brooks Sanders Price Bennett Wood Barnes Ross Henderson Coleman Jenkins Perry Powell Long Patterson Hughes Washington
        Butler Simmons Foster Bryant Griffin Hayes Myers Ford Hamilton Graham Sullivan Wallace Woods Cole West Owens Reynolds Fisher Ellis Harrison Gibson
        Mason Marshall Hunter Porter Fields Banks Grant Lane Stone Rich Short Wade Chase Drew Dean Gene Sue Pat Rob Bob Nick Max Guy Miles Cliff Major
        Sterling Prince Earl Duke Bishop Pope Love Noble Savage Bloom Sage Olive Sharp Frost Snow Winter Rice Bond Cash Case Knight Little Small Swift Chance
        Skip Sunny Buddy
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static void ManyNamesStayHidden()
    {
        var sent = ManyNames.Where(n => (" " + new QuestionMask().Hide((n[0] > 'z' ? "كم واجب عند " : "how many tasks has ") + n) + " ").Contains(" " + n + " ")).ToList();
        Verify.That(sent.Count == 0, $"none of {ManyNames.Length} common names passes the mask as an ordinary word " + string.Join(" ", sent));
    }
}
