namespace Orbit.Web.Ai.Chat;

/// <summary>One kind of thing a person talks about in ORBIT.</summary>
/// <param name="Words">What people call it. A word that ends with a space must be the whole word. The first one completes a sentence that leaves the thing out ("add a new one").</param>
/// <param name="Pages">Where it is managed. Each role gets the first page that it has.</param>
/// <param name="Actions">The actions of the assistant that make or change it, for every role.</param>
public sealed record ChatSubject(string Key, string[] Words, string[] Pages, params string[] Actions)
{
    /// <summary>Actions that make the place where such things are put: lessons are shared in a channel.</summary>
    public string[] PlaceActions { get; init; } = [];
}

/// <summary>
/// What a message is about, read from its own words. "Add a new one" names nothing, so the conversation before it decides. Both steps of the assistant (what is wanted, and which
/// action does it) get the same subject from here, so the second step cannot quietly change channels into lessons.
/// </summary>
public static class ChatSubjects
{
    private static readonly string[] ChannelActions = ["teacher.channel", "teacher.public_channel", "school.channel", "student.join"];
    private static readonly string[] ChannelPages = ["Nav.EducationalChannels", "Nav.SchoolChannels", "Nav.MyChannels"];
    private static readonly string[] NewChannel = ["teacher.channel", "teacher.public_channel"];

    public static readonly IReadOnlyList<ChatSubject> All =
    [
        new("channel", ["channel", "قناة", "قناتي", "قنوات"], ChannelPages, ChannelActions),
        new("assignment", ["assignment", "homework", "واجب"], ChannelPages, "teacher.assignment") { PlaceActions = NewChannel },
        new("post", ["post ", "posts ", "منشور"], ChannelPages, "teacher.post") { PlaceActions = NewChannel },
        new("announcement", ["announcement", "إعلان"], ["Nav.SchoolAnnouncements", .. ChannelPages], "school.announcement", "teacher.post"),
        new("lesson", ["lesson", "درس ", "درسا ", "دروس"], ["Nav.Lessons", "Nav.Learn", "Lessons.Studio.Title", "Lessons.Planner.Title"], "teacher.lesson", "student.lesson", "student.session") { PlaceActions = NewChannel },
        new("meeting", ["meeting", "اجتماع"], ["Nav.Meetings"], "teacher.meeting", "school.meeting"),
        new("timetable", ["timetable", "schedule ", "period ", "periods ", "جدول", "جداول", "حصة ", "حصص"], ["Nav.ClassTimetables", "Nav.Timetable"]),
        new("student", ["student", "pupil", "طالب", "طلاب", "طلبة"], ["Nav.Roster"], "school.student", "school.import"),
        new("teacher", ["teacher", "معلم", "أستاذ"], ["Nav.TeacherList", "Nav.TeacherDistribution"], "school.teacher"),
        new("section", ["section", "class ", "classes", "شعبة", "شعب ", "شعبتين", "صف ", "صفوف"], ["Nav.SectionList"], "school.sections", "school.grades"),
        new("school", ["school ", "schools ", "مدرسة", "مدارس"], ["Nav.AdminSchools"], "admin.information"),
        new("account", ["account", "user", "حساب", "مستخدم"], ["Nav.AdminUsers", "Nav.Profile"]),
        new("notification", ["notification", "إشعار"], [], "student.notifications")
    ];

    /// <summary>"Another one": the thing itself is not named. "وحدة" is also a unit of a book, so it only counts when the conversation already has a subject.</summary>
    private static readonly HashSet<string> Another = ChatWords.Clean("مثلها مثله مثل زيها زيه زي نفسها نفسه مرة one ones another like same again").Split(' ').ToHashSet();

    /// <summary>Words that stand between an order and its thing without saying anything about it: "add for me a new ... channel".</summary>
    private static readonly HashSet<string> Fillers = ChatWords.Clean("""
        لي لنا إلي إلنا جديد جديدة جداد كمان برضه واحد وحدة وحده واحدة واحده ثاني ثانية تاني تانية آخر أخرى عام عامة خاص خاصة مستقلة تعليمي تعليمية
        أن في أرغب نرغب أود نود نريد إضافة إنشاء
        غيرها غيره
        بدي بدنا أريد اريد لا لأ قصدي أقصد مش هيك هاي هذه هذا هاد هيه إياها إياه ها بس طيب يلا هلأ الآن
        add create make another
        a an the my our for me us new one more some no not i we want to need would like meant mean please now public private educational independent it this that
        """).Split(' ').ToHashSet();
    /// <summary>What may follow an English thing without making it a part of another one: "a channel for grade 9", but not "channel reports".</summary>
    private static readonly HashSet<string> Behind = "for in on to of at with called named about and please now again too as by from under inside".Split(' ').ToHashSet();

    /// <summary>The things a message names, the first one first. In English the last word of a pair is the thing itself: "a class channel" is a channel.</summary>
    public static IReadOnlyList<ChatSubject> In(ChatWords words)
    {
        var found = new List<ChatSubject>();
        var pair = 0;   // where the pair of English words began
        foreach (var word in words.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (Named(word) is not { } subject) { pair = found.Count; continue; }
            found.Insert(word[0] <= 'z' ? pair : found.Count, subject);
            if (word[0] > 'z') pair = found.Count;
        }
        return found.Distinct().ToList();
    }

    /// <summary>"عالقنوات" is "على القنوات" in one word.</summary>
    private static ChatSubject? Named(string word)
    {
        var one = new ChatWords(word.StartsWith("عال", StringComparison.Ordinal) && word.Length > 5 ? word[1..] : word);
        return All.FirstOrDefault(s => one.Has(s.Words));
    }

    public static ChatSubject? OfAction(string action) => All.FirstOrDefault(s => s.Actions.Contains(action));
    public static ChatSubject? OfPage(string page) => All.FirstOrDefault(s => s.Pages.Contains(page));

    /// <summary>Whether the message asks for "another one" or only for an order ("no, I meant add") without naming the thing.</summary>
    /// <remarks>Every word counts: "اعمل امتحان ثاني" names an exam, although ORBIT has no such subject, so it is not about the subject before it.</remarks>
    public static bool LeavesOut(ChatWords words) => In(words).Count == 0
        && words.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).TakeWhile(w => !Details.Contains(w)).ToList() is { Count: > 0 } order && order.All(w => IsOrderWord(w) || Another.Contains(w));
    // From here on a message says HOW the thing should be: "وحدة اسمها ...", "another one for ...".
    private static readonly HashSet<string> Details = ChatWords.Clean("اسمها اسمه بعنوان باسم عن حول لمادة لمادتي called named titled about for with").Split(' ').ToHashSet();

    /// <summary>An order, a wish or a filler: a word that is never the name of anything.</summary>
    public static bool IsOrderWord(string word) => Fillers.Contains(word) || MeaningWords.IsVerb(word);

    // The Arabic verbs are in MeaningWords, except for "عدل", which is also a name. Nothing is hidden or shown because of this list, so it may stand here.
    private static readonly HashSet<string> EditVerbs = ChatWords.Clean("change edit modify rename update reschedule postpone عدل").Split(' ').ToHashSet(), DeleteVerbs = "delete remove erase".Split(' ').ToHashSet();
    private static WantedChange? Change(string word) => EditVerbs.Contains(word) ? WantedChange.Edit : DeleteVerbs.Contains(word) ? WantedChange.Delete : MeaningWords.IsVerb(word) ? MeaningWords.Of(word) : null;

    /// <summary>"I need a place for my lessons": what is put there is named, and not what the person wants to have.</summary>
    public static bool NeedsAPlace(ChatWords words) => words.Has(PlaceWords);
    private static readonly string[] PlaceWords = ["place", "somewhere", "space ", "spot ", "مكان", "محل ", "مساحة"];

    /// <summary>
    /// The things somebody needs without saying what should happen: "I need a place for my lessons", "محتاج إشي أجمع فيه واجبات الصف". The answer then offers the actions that make such a thing.
    /// Empty for a question, for "take me there" and for a wish to see something, because each of these says what is wanted.
    /// </summary>
    public static IReadOnlyList<ChatSubject> Needed(string question)
    {
        var words = new ChatWords(question);
        if (Routing.PageRequest.Read(question) is not null || question.Contains('?') || question.Contains('؟') || words.Has(AsksOrSees)) return [];
        if (words.StartsWith(QuestionWords) || !NeedsAPlace(words) && !words.Has(Needs)) return [];
        // "Announcements for the students": the students receive it. They are what is needed only when nothing else is named.
        var wanted = Wanted(words);
        return wanted.Where(s => s.Key is not ("student" or "teacher" or "section" or "school")).ToList() is { Count: > 0 } things ? things : wanted;
    }
    private static readonly string[] Needs = ["محتاج", "بحاجة", "أحتاج", "بحتاج", "نحتاج", "بنحتاج", "لازم", "ناقصني", "ناقصنا", "ينقصني", "ينقصنا", "i need", "we need", "i could use", "could do with", "in need of", "i am missing", "im missing", "lacking", "would help to have", "it would be nice to have"];
    private static readonly string[] QuestionWords = ["كيف", "وين", "أين", "متى", "إيمتى", "ليش", "لماذا", "شو ", "مين ", "how ", "where", "when", "why", "who ", "which", "what"];
    // Somebody who needs to see something needs nothing new.
    private static readonly string[] AsksOrSees = ["كم ", "قديش", "أشوف", "نشوف", "أعرف", "نعرف", "أطلع", "أرى", "أتابع", "أفهم", "عرض ", "قائمة", "أسماء", "تقرير", "عدد", "بيانات", "معلومات", "نتائج",
        "see ", "know ", "find out", "look at", "check", "view", "understand", "list ", "report", "number", "figures", "data", "information", "results"];

    /// <summary>What is wanted when the message also says what is not: "not the students, the teachers". Without a "not" these are all things it names.</summary>
    public static IReadOnlyList<ChatSubject> Wanted(ChatWords words)
    {
        var all = In(words);
        if (all.Count < 2) return all;
        var said = words.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var refused = said.Select((word, i) => i > 0 && Nots.Contains(said[i - 1]) || i > 1 && Nots.Contains(said[i - 2]) && Fillers.Contains(said[i - 1]) ? Named(word) : null).OfType<ChatSubject>().ToHashSet();
        return all.Where(s => !refused.Contains(s)).ToList() is { Count: > 0 } left ? left : all;
    }
    private static readonly HashSet<string> Nots = ChatWords.Clean("مش مو ليس ليست لست بدل بدلا غير not instead rather than without").Split(' ').ToHashSet();

    /// <summary>What a follow-up such as "the biggest one" is about. "The number of students in each class" has classes as its rows, so "one" means a class.</summary>
    public static ChatSubject? Talked(ChatWords words) => AskedRows.PerWhat(words) is { } rows && All.FirstOrDefault(s => s.Key == (rows == "grade" ? "section" : rows)) is { } subject ? subject : Wanted(words).FirstOrDefault();

    /// <summary>The thing a request is about. "Give the students an assignment" names the people first, but it is about the assignment.</summary>
    public static ChatSubject? Main(IReadOnlyList<ChatSubject> about) => about.FirstOrDefault(s => s.Key is not ("student" or "teacher" or "section")) ?? about.FirstOrDefault();

    /// <summary>What the first verb of an order does: "غير موعد الاجتماع" and "بدي أعدل القناة" change something that exists.</summary>
    public static WantedChange FirstChange(ChatWords order) => order.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .TakeWhile(w => Change(w) is not null || IsOrderWord(w)).Where(w => !Fillers.Contains(w)).Select(Change).FirstOrDefault(c => c is not null) ?? WantedChange.None;

    /// <summary>Whether the text holds nothing but the order itself and its thing: "وحدة جديدة", "بدي قناة عامة". Such words are never a title.</summary>
    public static bool IsOnlyTheOrder(ChatWords words) => words.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } all && all.All(w => IsOrderWord(w) || Named(w) is not null);

    /// <summary>
    /// Whether the thing stands right behind the order. "سجل طالب جديد" registers a student; in "سجل حضور الطالب" the student is not what the order is about.
    /// </summary>
    public static bool Follows(ChatWords order, ChatSubject subject)
    {
        var words = order.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).ToList();
        var at = words.FindIndex(w => !IsOrderWord(w));
        if (at < 0) return false;
        if (words[at][0] > 'z') return Named(words[at]) == subject;
        // "a class channel": the last word of the English pair.
        while (at + 1 < words.Count && Named(words[at + 1]) is not null) at++;
        return Named(words[at]) == subject && (at + 1 == words.Count || Behind.Contains(words[at + 1]) || char.IsDigit(words[at + 1][0]) || words[at + 1][0] > 'z');
    }
}
