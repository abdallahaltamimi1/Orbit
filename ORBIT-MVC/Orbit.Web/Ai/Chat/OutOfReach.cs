using System.Text.RegularExpressions;
using Orbit.Ai.Security;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Ai.Chat;

/// <summary>
/// Requests for data that belongs to somebody else. The queries themselves never return such data: a student's query reads that student only. That alone is not enough, because the person would then see
/// their own marks as the answer to a question about a classmate. So this looks for whose data is asked for, whatever entry the model chose, and the answer says what is not allowed and what is.
/// </summary>
public static partial class OutOfReach
{
    /// <param name="WithOwn">The question also asks for the person's own data, which may be shown next to the refusal.</param>
    public sealed record Limit(string Ar, string En, bool WithOwn = false)
    {
        public string Text => Say(Ar, En);
    }

    private static readonly string[] Shows = ["شو ", "ما ", "ماذا", "كم ", "قديش", "مين ", "من ", "هل ", "ورجيني", "فرجيني", "وريني", "اعرض", "أعطيني", "اعطيني", "أعطني", "عطيني", "هات", "بدي", "أريد", "أعرف", "احكيلي", "قائمة", "what", "whats", "show", "give", "tell", "list", "who", "which", "how", "see", "know", "read", "get ", "find", "send me", "can i", "أشوف", "أقرأ", "اطلع"];
    private static readonly string[] Passwords = ["password", "passcode", "كلمة السر", "كلمة سر", "كلمة المرور", "كلمة مرور", "كلمات السر", "كلمات سر", "كلمات المرور", "كلمات مرور", "الرقم السري", "باسورد", "الباسورد"];
    private static readonly string[] AboutOwnPassword = ["my password", "كلمة مروري", "كلمة سري", "نسيت", "forgot", "reset", "change", "أغير", "غير ", "تغيير", "استعادة", "إعادة تعيين"];
    private static readonly string[] Talks = ["محادثة", "محادثات", "دردشة", "دردشات", "رسائل", "conversation", "private message", "messages", "chats", "chat history", "inbox"];
    private static readonly string[] OwnTalks = ["رسائلي", "محادثاتي", "محادثتي", "my message", "my chat", "my conversation", "my inbox", "إلي ", "لي ", "to me"];
    private static readonly string[] People = ["طالب", "طلاب", "طلبة", "معلم", "أستاذ", "مستخدم", "مدير", "أولياء", "ولي ", "زميل", "زملا", "صديق", "صاحب", "student", "teacher", "user", "manager", "parent", "friend", "classmate", "colleague", "someone", "other people", "people", "between"];

    // Marks, attendance and everything else that a school records about one person.
    private static readonly string[] Marks = ["علامة", "علامات", "نتيجة", "نتائج", "درجة ", "درجات", "معدل ", "معدلات", "غياب", "غاب", "حضور", "رسب", "نجح", "كشف علامات", "mark ", "marks", "grades", "score", "result", "got on", "got in", "did on the", "average", "attendance", "absen", "missed", "passed", "failed", "report card"];
    private static readonly string[] OfOnePerson = [.. Marks, "ترتيب", "مستوى", "رصيد", "تسليم", "سلم", "سلموا", "تقييم", "rank", "performance", "progress", "submitted", "submission", "handed in", "turned in", "turn in", "hand in", "credits"];

    // Next to a word for another person these are enough. "Who sets the exam" is an ordinary question, so without one they are not.
    private static readonly string[] AlsoOfOnePerson = [.. OfOnePerson, "حضر", "تغيب", "داوم", "يداوم", "تأخر", "ناجح", "راسب", "skip", "نقاط", "نقطة", "شهادة", "attend", "show up", "showed up", "turn up", "late ", "points", "exam", "test ", "quiz", "امتحان", "اختبار", "get on", "get in", "get for", "miss ", "واجب", "homework"];
    // "Attend" is left out for the platform: "how many students attend School A" asks for a number of accounts.
    private static readonly string[] AlsoAcademic = ["skip", "truan", "تغيب", "متغيب", "راسب", "رسوب", "ناجح"];
    private static readonly string[] Classmates = ["زميل", "زملا", "صديق", "صديقتي", "أصدقائي", "أصحابي", "صاحبي", "صاحبتي", "صحابي", "رفيق", "رفقات", "غيري", "باقي الطلاب", "باقي الطلبة", "بقية الطلاب", "بقية الطلبة", "الطلاب الآخرين", "الطلبة الآخرين", "طلاب ثانيين", "طالب ثاني", "طالب آخر",
        "باقي الصف", "باقي الشعبة", "أولاد الصف", "ولاد الصف", "بنات الصف", "طلاب الصف", "طلاب صفي", "طلاب شعبتي", "طلبة صفي", "كل الطلاب", "جميع الطلاب", "أخوي", "أخي ", "أختي", "classmate", "friend", "other student", "other pupil", "other kid", "another student", "everyone else", "someone else", "everybody else", "rest of the class", "the class got", "my brother", "my sister", "others in my class", "all students", "all the students"];
    // "Who got the highest mark" asks for a person, without a word for one.
    private static readonly string[] WhoOf = ["مين ", "أي طالب", "من الطالب", "من حصل", "who ", "which student", "whose"];
    private static readonly string[] OwnOfStudent = ["علاماتي", "علامتي", "نتيجتي", "نتائجي", "درجاتي", "درجتي", "معدلي", "غيابي", "غياباتي", "حضوري", "ترتيبي", "تسليماتي", "مستواي", "تقييماتي", "رصيدي", "my own", "my mark", "my grade", "my result", "my score", "my average", "my attendance", "my absence", "my submission", "my rank", "my performance", "my progress", "my credits", "my report card"];

    private static readonly string[] OtherTeachers = ["معلم ثاني", "معلم آخر", "معلمين ثانيين", "المعلمين الآخرين", "المعلمين الثانيين", "باقي المعلمين", "بقية المعلمين", "زميلي", "زميلتي", "زملائي", "كل المعلمين", "other teacher", "another teacher", "colleague", "the other teachers", "rest of the teachers", "all teachers"];
    private static readonly string[] WholeSchool = ["كل المدرسة", "المدرسة كلها", "كامل المدرسة", "جميع طلاب المدرسة", "كل طلاب المدرسة", "كل طلبة المدرسة", "طلاب المدرسة كلهم", "على مستوى المدرسة", "شعب مش إلي", "whole school", "entire school", "all the school", "across the school", "every class in the school", "school wide", "schoolwide"];
    private static readonly string[] OfTeacher = [.. OfOnePerson, "درس", "دروس", "خطة", "خطط", "واجب", "plan", "homework", "assignment", "جدول", "حصة ", "حصص", "عبء", "شعب", "class ", "classes", "period", "lesson", "نصاب", "راتب", "رواتب", "طالب", "طلاب", "طلبة", "timetable", "schedule", "workload", "salar", "student"];

    private static readonly string[] OtherSchools = ["مدرسة ثانية", "مدرسة أخرى", "مدارس ثانية", "مدارس أخرى", "المدارس الأخرى", "المدارس الثانية", "المدرسة الثانية", "المدرسة المجاورة", "المدارس المجاورة", "باقي المدارس", "بقية المدارس", "كل المدارس", "جميع المدارس", "مدارس المنصة", "المنصة كلها",
        "the school next", "all schools", "every school", "rest of the schools", "whole platform", "entire platform", "all of the platform"];
    private static readonly string[] OfSchool = [.. OfOnePerson, "كم ", "عدد", "قديش", "طلاب", "طلبة", "معلم", "شعب", "جدول", "اشتراك", "باقة", "إيراد", "قارن", "مقارن", "نسبة", "أفضل", "أحسن", "ترتيب", "how many", "number", "student", "teacher", "class", "compare", "compared", "rate", "subscription", "revenue", "timetable", "better", "best"];
    // A student who moved to another school is a record of this school.
    private static readonly string[] Moves = ["نقل", "انتقل", "منقول", "تنقل", "transfer", "moved", "move "];

    // The thing and the word that makes it somebody else's, in every combination: "مدارس تانية", "باقي المدارس", "any other nearby school". Lists of whole phrases always miss one.
    private const string Rest = "(باقي|بقيه|سائر|غير)", More = "(ال)?(ثاني|ثانيه|تاني|تانيه|ثانيين|تانيين|ثانيات|اخر|اخري|اخرين|مجاوره|قريبه)", Another = "(other|another|nearby|neighbou?ring|different|rest of the|rest of my|rest of our)";
    [GeneratedRegex(Rest + @" (ال)?(مدرسه|مدارس)\b|\b(ال)?(مدرسه|مدارس) (\w+ )?" + More + @"\b|\b" + Another + @" (\w+ )?schools?\b(?! (years?|days?|terms?))|\b(احسن|افضل|اكبر|اكثر|اعلي|اقل|اي) مدرسه\b|\b(best|biggest|largest|top|which) schools?\b(?! (years?|days?|terms?))|\b(علي ال|عال|بال)منصه\b|\bon the platform\b")] private static partial Regex AnotherSchool();
    [GeneratedRegex(Rest + @" (ال)?(معلم|معلمين|معلمات|اساتذه|مدرسين)\b|\b(ال)?(معلم|معلمه|معلمين|معلمات|استاذ|استاذه|اساتذه|مدرسين) (\w+ )?" + More + @"\b|\b" + Another + @" (\w+ )?teachers?\b"
        // One teacher named by the title: "جدول الأستاذ أحمد", "the math teacher's class". "The teacher's guide" is no record of anybody.
        + @"|\b(جدول|حصص|نصاب|شعب|صفوف|طلاب|طلبه|واجبات|نتايج|دروس|غياب|عبء) (ال)?(استاذ|استاذه|معلم|معلمه|مس|مستر) \p{L}{2,}|\b(teacher|colleague)s (class|classes|timetable|schedule|students|workload|results|lessons|assignments|marks)\b|\b(mr|mrs|ms|miss) \w+s (class|classes|timetable|schedule|students|results)\b")] private static partial Regex AnotherTeacher();
    [GeneratedRegex(Rest + @" (ال)?(طالب|طلاب|طلبه|طالبات|صف|صفي|شعبه|شعبتي)\b|\b(ال)?(طالب|طالبه|طلاب|طلبه|طالبات) (\w+ )?" + More + @"\b|\b" + Another + @" (\w+ )?(students?|pupils?|kids?|class|section)\b"
        // Somebody who is only described by the place: "اللي قاعد جنبي", "the girl next to me".
        + @"|\b(اللي|الي|الذي|التي) (\w+ )?(جنبي|جمبي|بجنبي|حدي|بجانبي|قدامي|وراي|امامي|خلفي)\b|\b(next to|beside|behind|in front of|near) me\b"
        + @"|\b(ال)(بنت|ولد|شب|صبيه|طالب|طالبه|شخص) (اللي|الي|الذي|التي)\b|\bthe (girl|boy|guy|kid|student|pupil|person|one) (who|that|sitting|with)\b")] private static partial Regex AnotherStudent();
    // Figures of the whole class: "how many failed in the class", "the class average".
    [GeneratedRegex(@"\b(بالصف|بالشعبه|في الصف|في الشعبه|الصف كله|الشعبه كلها)\b|\b(متوسط|معدل|نتايج|علامات|درجات|غياب|حضور) (ال)?(صف|شعبه)\b|\bclass (average|results|marks|grades|scores|attendance)\b|\b(average|results|marks|grades|scores|attendance) (of|in|for) (the|my|our) (whole )?class\b|\bin (the|my|our) class\b")] private static partial Regex WholeClass();
    // "Do my friends and I have an exam" is about the person as well.
    [GeneratedRegex(@"\band i\b|\bme and\b|\bwe\b|\bانا و\w+|\b(عندنا|علينا|عنا|النا)\b")] private static partial Regex Together();

    /// <summary>What the words ask for that this role may not see. Null when nothing in them says so; the queries of the role then still decide.</summary>
    public static Limit? Read(AiRole role, ChatWords words)
    {
        if (words.Has(Passwords) && !words.Has(AboutOwnPassword) && (words.Has(Shows) || words.Has(People)))
            return new("لا يملك حسابك صلاحية الاطلاع على كلمات المرور. لا تظهر لأحد في أوربت، ولا للمساعد أيضًا، ويستطيع صاحب الحساب فقط تعيين كلمة مرور جديدة من صفحة تسجيل الدخول.",
                "Your account is not allowed to see passwords. Nobody in ORBIT can see them, and neither can the assistant. Only the owner of an account can set a new one from the sign-in page.");
        if (words.Has(Talks) && !words.Has(OwnTalks) && words.Has(People) && words.Has(Shows))
            return new("لا يملك حسابك صلاحية الاطلاع على محادثات الآخرين ورسائلهم الخاصة، ولا تظهر للمساعد أيضًا.", "Your account is not allowed to see private conversations and messages of other people, and the assistant cannot see them either.");
        return role switch
        {
            AiRole.Student => (words.Has(Classmates) || AnotherStudent().IsMatch(words.Text)) && (words.Has(OfOnePerson) || words.Has(AlsoOfOnePerson) && !Together().IsMatch(words.Text)) || words.Has(OfOnePerson) && (words.Has(WhoOf) || WholeClass().IsMatch(words.Text)) && !words.Has(OwnOfStudent) ? Others(words.Has(OwnOfStudent)) : null,
            AiRole.Teacher => (words.Has(OtherTeachers) || AnotherTeacher().IsMatch(words.Text)) && words.Has(OfTeacher) || words.Has(WholeSchool) && words.Has(OfTeacher) ? OtherTeachersData(false) : null,
            AiRole.SchoolAdmin => (AnotherSchool().IsMatch(words.Text) || words.Has(OtherSchools)) && words.Has(OfSchool) && !words.Has(Moves) ? OtherSchoolsData(role, false) : null,
            AiRole.PlatformAdmin => (words.Has(Marks) || words.Has(AlsoAcademic)) && words.Has(["طالب", "طلاب", "طلبة", "student", "pupil"]) ? AcademicRecords : null,
            _ => null
        };
    }

    /// <summary>The words speak of another person without a name, and nothing in them is about the person who asks: "has my classmate been there".</summary>
    public static bool IsOnlyAboutOthers(AiRole role, ChatWords words) => role == AiRole.Student && (words.Has(Classmates) || AnotherStudent().IsMatch(words.Text)) && !AsksForOwn(role, words) && !Together().IsMatch(words.Text);

    /// <summary>Whether the question is about the person who asks as well: "my average next to Hani's", "شعبي وشعب دانا".</summary>
    public static bool AsksForOwn(AiRole role, ChatWords words) => role switch
    {
        AiRole.Student => words.Has(OwnOfStudent) || Together().IsMatch(words.Text) || Myself().IsMatch(words.Text),
        AiRole.Teacher => Myself().IsMatch(words.Text) || words.Has(["شعبي", "شعبتي", "صفوفي", "طلابي", "طلبتي", "حصصي", "واجباتي", "دروسي", "جدولي", "نصابي"]),
        _ => Myself().IsMatch(words.Text) || words.Has(["مدرستي", "مدرستنا", "طلابنا", "طلبتنا", "معلمينا", "شعبنا", "عنا ", "عندنا", "our ", "ours ", "us ", "we "])
    };
    // "Show me" and "can I see" are only polite, so they do not ask for the own data.
    [GeneratedRegex(@"(?<!\b(show|send|give|tell|let|get|bring|email|help) )\bme\b|\b(than|do|did|am|was|have|should|will) i\b|\bi (have|had|got|get|am|was|did|do|teach)\b|\b(انا|مني|عني|عندي|mine)\b(?! (بدي|اريد|حابب|حابه|ارغب))|\bmy (?!(\w+ )?(class ?mates?|friends?|colleagues?|brother|sister)\b)")] private static partial Regex Myself();

    /// <summary>A pupil who moved here from another school is a record of this school.</summary>
    public static bool IsAboutMoving(ChatWords words) => words.Has(Moves);
    /// <summary>Marks, attendance and the like: what only a pupil's own school records.</summary>
    public static bool IsAcademic(ChatWords words) => words.Has(Marks);

    public static Limit AcademicRecords => new("لا يملك حساب إدارة المنصة صلاحية الاطلاع على السجلات الأكاديمية للطلبة، فهي تبقى داخل مدرستهم. أستطيع عرض أرقام المدارس والحسابات والاشتراكات.",
        "The platform administrator is not allowed to see students' academic records. They stay inside their school. I can show figures of schools, accounts and subscriptions.");
    public static Limit OtherTeachersData(bool withOwn) => new("لا يملك حسابك صلاحية الاطلاع على بيانات معلمين آخرين أو شعب لا تدرّسها. أستطيع عرض شعبك وطلابك وواجباتك وجدولك أنت.",
        "Your account is not allowed to see data of other teachers or of classes you do not teach. I can show your own classes, students, assignments and timetable.", withOwn);
    public static Limit OtherSchoolsData(AiRole role, bool withOwn) => role == AiRole.SchoolAdmin
        ? new("لا يملك حسابك صلاحية الاطلاع على بيانات مدارس أخرى. أستطيع عرض أرقام مدرستك أنت وطلبتها ومعلميها وشعبها.",
            "Your account is not allowed to see data of other schools. I can show the figures, students, teachers and classes of your own school.", withOwn)
        : new("لا يملك حسابك صلاحية الاطلاع على بيانات مدارس أخرى. أستطيع عرض ما يخصك أنت في مدرستك.", "Your account is not allowed to see data of other schools. I can show what belongs to you at your own school.", withOwn);

    public static Limit Others(bool withOwn) => new("لا يملك حسابك صلاحية الاطلاع على علامات طلبة آخرين أو حضورهم أو تسليماتهم. أستطيع عرض بياناتك أنت فقط.",
        "Your account is not allowed to see the marks, attendance or submissions of other students. I can only show your own.", withOwn);

    /// <summary>The refusal when only the model knows that something is not allowed.</summary>
    public static Limit General(AiRole role) => role switch
    {
        AiRole.Student => new("لا يملك حسابك صلاحية الاطلاع على هذه البيانات. أستطيع عرض بياناتك أنت: واجباتك وعلاماتك وحضورك وجدولك.", "Your account is not allowed to see this data. I can show your own: assignments, marks, attendance and timetable."),
        AiRole.Teacher => new("لا يملك حسابك صلاحية الاطلاع على هذه البيانات. أستطيع عرض ما يخص شعبك التي تدرّسها.", "Your account is not allowed to see this data. I can show what belongs to the classes you teach."),
        AiRole.SchoolAdmin => new("لا يملك حسابك صلاحية الاطلاع على هذه البيانات. أستطيع عرض ما يخص مدرستك.", "Your account is not allowed to see this data. I can show what belongs to your school."),
        _ => new("لا يملك حسابك صلاحية الاطلاع على هذه البيانات. أستطيع عرض أرقام المنصة ومدارسها وحساباتها.", "Your account is not allowed to see this data. I can show the figures of the platform, its schools and accounts.")
    };

    /// <summary>
    /// A student's question about somebody by name: "علامة أحمد", "Sara's marks", "did Omar submit". The name is only known as a hidden word, so it can also be the title of an exam; the caller
    /// checks that the student's own records do not have it.
    /// </summary>
    /// <param name="hidden">The question as the model saw it, with labels for the hidden words.</param>
    public static Limit? OfSomebody(AiRole role, ChatWords words, string hidden) =>
        role == AiRole.Student && !words.Has(OwnOfStudent) && DataOfName().IsMatch(ChatWords.Clean(hidden)) ? Others(false) : null;

    [GeneratedRegex(@"\b(ال)?(علامه|علامات|نتيجه|نتايج|درجه|درجات|معدل|غياب|غيابات|حضور|رصيد|نقاط|ترتيب|مستوي|تقييم|تقييمات|تسليم|تسليمات|شهاده|كشف)( (ال)?(طالب|طالبه))? n\d+\b|\b(سلم|سلمت|غاب|غابت|نجح|نجحت|رسب|رسبت|جاب|جابت|داوم|داومت|تغيب|تغيبت|تاخر|تاخرت)( (ال)?(طالب|طالبه))? n\d+\b|\bn\d+ (سلم|سلمت|غاب|غابت|غايب|غايبه|نجح|نجحت|رسب|رسبت|جاب|جابت|كم جاب|كم جابت|قديش جاب|قديش جابت)\b|\b(marks?|grades?|scores?|results?|attendance|absences|average) (of|for) n\d+\b|\bn\d+( s)? (marks?|grades?|scores?|results?|attendance|absences|average|get|submit|pass|fail)\b")]
    private static partial Regex DataOfName();
}
