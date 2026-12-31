namespace Orbit.Web.Ai.Chat;

/// <summary>
/// Recognises a clear question about the school itself ("What time does the school day start?") by its words, on the server.
/// Why: the hosted model that sorts questions can choose a wrong entry or be unavailable, and then the school's documents were never searched.
/// This only decides WHERE to look. Who may read a document is still decided by AiPrincipalResolver and AccessPolicy.
/// </summary>
public static class SchoolQuestions
{
    // Facts that a school writes in its own documents. A cue that ends with a space must be the whole word (see ChatWords).
    private static readonly string[] SchoolFacts = ["school day ", "school hours", "school working hours", "school timing", "school start", "school begin", "school open", "school end", "school finish", "school close",
        "school uniform", "dress code", "school rules", "school policy", "school policies", "school holiday",
        "دوام", "الطابور", "الزي المدرسي", "زي المدرسة", "تعليمات المدرسة", "التعليمات المدرسية", "قوانين المدرسة", "أنظمة المدرسة", "سياسة المدرسة", "عطلة المدرسة",
        "تبدأ المدرسة", "تفتح المدرسة", "تنتهي المدرسة", "تغلق المدرسة"];

    // The same words in a question that something else in ORBIT answers: a job's working hours, steps, an announcement, or a figure of a report.
    private static readonly string[] SomethingElse = ["part time", "full time", "دوام جزئي", "دوام كامل", "how do i", "how can i", "how to", "كيف أ", "كيف يمكن", "announcement", "إعلان", "how many", "number of", "عدد "];

    // An order ("create ...", "please add ...") has its verb among the first words.
    private const int OrderWords = 3;

    // How people ask what is permitted or what to do, whatever the subject is.
    private static readonly string[] AsksWhatIsPermitted = ["مسموح", "ممنوع", "يسمح", "allowed", "permitted", "forbidden", "prohibited"];
    private static readonly string[] AsksWhatToDo = ["بقدر ", "بنقدر ", "يجوز", "شو اعمل", "شو بعمل", "ماذا افعل", "شو لازم", "ماذا يجب", "شو بصير", "ماذا يحدث",
        "can i ", "may i ", "can we ", "should i ", "what if ", "what happens", "what should"];
    // A question about the person's own records is answered from the database, never from a document.
    private static readonly string[] OwnRecords = ["علاماتي", "علامتي", "درجاتي", "درجتي", "جدولي", "حصصي", "امتحاناتي", "واجباتي", "رصيدي", "حسابي", "طلباتي", "غيابي", "كلمة السر", "كلمة المرور",
        "my grade", "my mark", "my score", "my schedule", "my timetable", "my exam", "my assignment", "my homework", "my attendance", "my absence", "my account", "password"];
    // A request to explain or solve something of a lesson.
    private static readonly string[] Lesson = ["اشرح", "شرح", "عرف ", "تعريف", "حل ", "معادلة", "نظرية", "explain", "define", "definition", "solve", "equation", "theorem"];

    /// <summary>False when the database, a page of ORBIT or the lessons answer this, so the school's documents must not take it over.</summary>
    public static bool MayBeAboutDocuments(ChatWords words) =>
        !words.Has(OwnRecords) && !words.Has(Lesson) && !words.Has(PlatformAssistant.AboutOrbit) && !words.Has(["how many", "number of", "عدد ", "كم مرة"])
        // The order "cancel" (ألغ) also begins "الغياب" and "الغش", which are subjects and not orders.
        && !new ChatWords(words.Text.Replace("الغياب", "").Replace("الغش", "")).Take(OrderWords).Has(PlatformAssistant.Actions);

    // People and things that ORBIT keeps in its database. "مين المعلمين بالمدرسة؟" names the school, but its answer is a record, not a rule.
    private static readonly string[] Recorded = ["معلمين", "معلمون", "معلمات", "أساتذة", "طلاب", "طلبة", "طالبات", "شعب ", "صفوف", "مواد", "شواغر", "وظائف", "إعلانات",
        "teachers", "students", "classes", "sections", "subjects", "vacancies", "jobs", "announcements"];

    /// <summary>
    /// A question for the records: it names people or things that ORBIT keeps, and does not ask what is permitted or what to do.
    /// "Can students bring phones?" is a yes-or-no question about a rule. A question for the records goes on to the intent reader, which can still choose the school's documents.
    /// </summary>
    public static bool AsksForRecords(ChatWords words) => words.Has(Recorded) && !words.StartsWith(["can ", "could ", "هل "]) && !words.Has(AsksWhatIsPermitted) && !words.Has(AsksWhatToDo);

    /// <summary>"Is it allowed ...?" or a question that names the school: a school rule, even when no document turns out to cover it.</summary>
    public static bool NamesARule(ChatWords words) => words.Has(AsksWhatIsPermitted) || words.Has(["المدرسة", "عالمدرسة", "بالمدرسة", "للمدرسة", "مدرستي", "مدرستنا", "school"]);

    public static bool AsksForRule(ChatWords words) => NamesARule(words) || words.Has(AsksWhatToDo);

    public static bool IsClear(ChatWords words) =>
        words.Has(SchoolFacts) && !words.Has(SomethingElse) && !words.Has(PlatformAssistant.AboutOrbit) && !words.Take(OrderWords).Has(PlatformAssistant.Actions);
}
