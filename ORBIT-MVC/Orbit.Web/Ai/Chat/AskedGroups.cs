using System.Text.RegularExpressions;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Records;
using Orbit.Web.Areas.School.Models.AcademicYears;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Ai.Chat;

/// <summary>
/// Two or more groups in one question: "teachers compared to school managers", "9 A or 9 B", "this month against last month". A model often names only one of them, and the answer would then
/// leave the other one out without a word. The groups are read from the words of the question here, and each of them becomes a part of the same table (<see cref="ReadIntent.Also"/>), which
/// checks the person like every other question. A group that ORBIT has no figure for is named in the answer.
/// </summary>
public static partial class AskedGroups
{
    /// <param name="Labels">The name of each group, in the order of the parts. Empty when the question has only one.</param>
    /// <param name="Lacking">Groups of the question that no table here has, in the words of the person.</param>
    public sealed record Found(ReadIntent Intent, IReadOnlyList<string> Labels, IReadOnlyList<string> Lacking);

    private sealed record Group(string Key, string Value, string Label, int At);
    private const string Role = "role", Section = "section", Status = "status", Table = "table";

    private static readonly string[] Compares = ["قارن", "مقارن", "compar", "versus", "vs ", "against", "next to", "alongside", "مقابل", "outnumber", "than ", "between", "difference", "الفرق", "فرق ", "ولا ", "أكثر من", "أكبر من", "أقل من", "each "];
    private static readonly string[] Counts = ["كم ", "عدد", "قديش", "قديه", "how many", "number of", "count"];
    [GeneratedRegex(@"\bو?(كم|عدد|قديش|قديه|how many|number of)\b")] private static partial Regex CountWord();
    [GeneratedRegex(@"\b(versus|vs|against|مقابل|compared|مقارنه ب\w*|outnumber\w*|than|اكثر من|اكبر من|اقل من)\b")] private static partial Regex OtherSide();
    // "9 A, not 9 B": what stands behind such a word is not wanted.
    [GeneratedRegex(@"(^| )(مش|مو|ليس|ليست|غير|بدون|عدا|ماعدا|باستثناء|not|without|except|excluding|excl) (\w+ ){0,2}$")] private static partial Regex Not();

    private static readonly (string Code, Regex Words)[] Roles =
    [
        ("Admin", new(@"\b(platform|orbit) (admin|manager|administrator)s?\b|\b(ال)?(مسوول|مسوولي|مدير|مدراء) (ال)?منصه\b")),
        ("School", new(@"\bschools? (admin|manager|administrator|principal)s?\b|\bprincipals?\b|\bmanagers?\b|\b[ولب]?(ل?ال)?(مدير|مدراء|مديرين|مديرات|مديري)\b|\b[ولب]?(اداره|ادارات) (ال)?(مدرسه|مدارس)\b")),
        ("Teacher", new(@"\bteachers?\b|\b[وبل]?(ل?ال)?(معلم|معلمه|معلمين|معلمات|معلمينا|استاذ|اساتذه|مدرسين)\b")),
        ("Student", new(@"\b(students?|pupils?)\b|\b[وبل]?(ل?ال)?(طالب|طالبه|طلاب|طلبه|طالبات|طلابنا|طلبتنا)\b"))
    ];

    /// <summary>People at a school for whom ORBIT keeps no accounts and no list.</summary>
    private static readonly Regex Unknown = new(@"\b(parents?|guardians?|librarians?|drivers?|nurses?|supervisors?|counsell?ors?|accountants?|secretar(y|ies)|coordinators?|assistants?|cleaners?|guards?)\b"
        + @"|\b[وبل]?(ل?ال)?(اولياء (ال)?امور|ولي (ال)?امر|اهالي|سايق|سايقين|سواق|سواقين|شوفير|ممرض|ممرضه|ممرضين|ممرضات|مشرف|مشرفه|مشرفين|مشرفات|مرشد|مرشده|مرشدين|مرشدات|محاسب|محاسبه|محاسبين|سكرتير|سكرتيره|منسق|منسقين|حارس|حراس|عمال|امناء (ال)?مكتب\w*|امين (ال)?مكتبه)\b");

    private static readonly (string Tool, (string Code, string Words)[] States)[] States =
    [
        ("platform.accounts", [("Active", "active|نشط|نشطه|فعال|فعاله"), ("Suspended", "suspended|موقوف|موقوفه|موقوفين"), ("Archived", "archived|مورشف|مورشفه")]),
        ("platform.schools", [("Approved", "approved|معتمده|مقبوله"), ("Pending", "pending|waiting|قيد المراجعه|بانتظار"), ("Rejected", "rejected|مرفوضه"), ("Suspended", "suspended|موقوفه")]),
        ("school.applicants", [("Accepted", "accepted|hired|مقبول|مقبوله|مقبولين"), ("Rejected", "rejected|مرفوض|مرفوضه|مرفوضين")]),
        ("platform.job_applications", [("Accepted", "accepted|hired|مقبول|مقبوله|مقبولين"), ("Rejected", "rejected|مرفوض|مرفوضه|مرفوضين")]),
        ("teacher.assignments", [("Draft", "drafts?|مسوده|مسودات"), ("Published", "published|منشور|منشوره"), ("Closed", "closed|مغلق|مغلقه")])
    ];

    /// <summary>The same question with a part for every group it names. Unchanged when it names one, when the model already found them, or when it wants a row for each of a kind.</summary>
    public static Found Complete(AiRole role, ReadIntent intent, IRecordTool? tool, string question)
    {
        var alone = new Found(intent, [], []);
        if (tool is null || intent.Values.ContainsKey(RecordRefine.Group) || intent.Also.Any(a => a.Id != intent.Id)) return alone;
        var words = new ChatWords(question);
        var text = words.Text;
        var compares = words.Has(Compares) || CountWord().Count(text) > 1;
        bool Accepts(string name) => tool.Parameters.Any(p => p.Name == name);

        List<Group> groups = [];
        string? name = null;
        void Try(string parameter, IEnumerable<Group> found)
        {
            if (name is not null) return;
            var wanted = found.Where(g => !Not().IsMatch(text[..g.At])).OrderBy(g => g.At).DistinctBy(g => g.Key).ToList();
            if (wanted.Count > 1) (name, groups) = (parameter, wanted);
        }
        if (Accepts(Section)) { Try(Section, Classes(text).Select(c => c with { Label = Written(question, c.Label) })); Try(Section, Grades(text)); }
        if (Accepts(Role)) Try(Role, RolesIn(text));
        if (States.FirstOrDefault(s => s.Tool == tool.Name).States is { } states && Accepts(Status)) Try(Status, StatesIn(tool.Name, states, text));
        // "Did the absences grow this month against last month"; a period next to another one without a comparison can be a range.
        if (Accepts(RecordPeriod.Name) && compares) Try(RecordPeriod.Name, RecordPeriod.AllNamed(text).Select(p => new Group(p.Words, p.Words, Written(question, p.Words), p.At)));
        if (compares && words.Has(Counts) && tool.Name is "school.teachers" or "school.students" && compares && !Classes(text).Any() && !Grades(text).Any() && AskedRows.BreaksDown(words) is null)
            Try(Table, RolesIn(text).Where(g => g.Key is "Teacher" or "Student").Select(g => g with { Value = g.Key == "Teacher" ? "school.teachers" : "school.students", Label = g.Key == "Teacher" ? Say("المعلمون", "Teachers") : Say("الطلبة", "Students") }));

        if (name is null)
        {
            // Only one side is known. The other one is named, so that the figure is not read as the whole comparison.
            var lacking = compares && (Accepts(Role) || tool.Name is "school.teachers" or "school.students") ? Lacking(question, text) : [];
            if (lacking.Count == 0) return alone;
            var known = RolesIn(text).ToList();
            var one = Accepts(Role) && known.Count == 1 ? intent with { Values = With(intent, Role, known[0].Value) } : intent;
            return new(one, known.Count == 1 ? [known[0].Label] : [], lacking);
        }
        // "How many students are in each class" wants a row for every class, and "which class is bigger, 9 A or 9 B" only these two.
        if (AskedRows.BreaksDown(words) is { } per && per != name && !(name == Section && per == "grade")) return alone;

        var id = name == Section && tool.Name == "school.students" && groups[0].Key[0] == 'g' ? "school.classes" : tool.Name;   // the list of students takes one class, and the classes have the number of each grade
        var parts = groups.Take(1 + ReadIntent.MostAlso).Select(g => name == Table
            ? new ReadIntent(g.Value, new Dictionary<string, string>()) { Operation = intent.Operation }
            : new ReadIntent(id, With(intent, name, g.Value)) { Operation = intent.Operation, Unproven = intent.Unproven.Where(u => u != name).ToHashSet() }).ToList();
        return new(parts[0] with { Also = parts.Skip(1).ToList(), Partial = intent.Partial || groups.Count > parts.Count }, groups.Take(parts.Count).Select(g => g.Label).ToList(), Accepts(Role) ? Lacking(question, text) : []);
    }

    private static Dictionary<string, string> With(ReadIntent intent, string name, string value)
    {
        // A date that the model calculated belongs to one of the periods, and a searched word for a role is that role.
        var kept = intent.Values.Where(v => v.Key != name && !(name == RecordPeriod.Name && v.Key is "from" or "to")).ToDictionary();
        kept[name] = value;
        return kept;
    }

    private static IEnumerable<Group> RolesIn(string text)
    {
        // "School managers" also holds "managers", and "platform managers" is another role, so what one role took is gone for the next.
        foreach (var (code, words) in Roles)
        {
            if (words.Match(text) is not { Success: true } at) continue;
            text = words.Replace(text, m => new string('_', m.Length));
            var label = Admin.Label(code);
            yield return new(code, code, label, at.Index);
        }
    }
    private static class Admin { public static string Label(string code) => AdminLabels.Show(AdminLabels.Roles, code, Say("ar", "en") == "ar"); }

    private static IEnumerable<Group> StatesIn(string tool, (string Code, string Words)[] states, string text) => states
        .Select(s => (s.Code, At: Regex.Match(text, @"(?<!\w)[وبل]?(ل?ال)?(" + s.Words + @")(?!\w)"))).Where(s => s.At.Success)
        .Select(s => new Group(s.Code, s.Code, tool switch
        {
            "platform.accounts" => AdminLabels.Show(AdminLabels.AccountStatuses, s.Code, Say("ar", "en") == "ar"),
            "platform.schools" => AdminLabels.Show(AdminLabels.SchoolStatuses, s.Code, Say("ar", "en") == "ar"),
            _ => s.At.Value
        }, s.At.Index));

    private static IEnumerable<Group> Classes(string text) => ClassNames.In(text).Select(c => (c.At, Key: $"c{c.Level}{c.Letter}", Name: char.IsDigit(c.Words[0]) ? c.Level + " " + char.ToUpperInvariant(c.Words[^1]) : c.Words))
        .Select(c => new Group(c.Key, c.Name, c.Name, c.At));

    /// <summary>"Grade 9 or 10", "الصف التاسع ولا العاشر". The word for a grade must stand in front of the first one, because "first" and "الأول" also count other things.</summary>
    private static IEnumerable<Group> Grades(string text)
    {
        var (tokens, at, open) = (text.Split(' '), 0, false);
        var linked = false;
        foreach (var token in tokens)
        {
            var start = at;
            at += token.Length + 1;
            if (GradeWord().IsMatch(token)) { open = true; linked = true; continue; }
            var plain = Joined().Replace(token, "");
            if (open && (linked || plain != token) && Level(plain) is { } level) { yield return new("g" + level, GradeNames.StandardName(level, false), GradeNames.StandardName(level, Say("ar", "en") == "ar"), start); linked = false; }
            else linked = LinkWords.Contains(token);
        }
    }
    private static byte? Level(string word) => GradeNames.FindStandardLevel(word) ?? (word.StartsWith("ال", StringComparison.Ordinal) ? null : GradeNames.FindStandardLevel("ال" + word));
    private static readonly HashSet<string> LinkWords = ChatWords.Clean("or and than vs versus with against the to و ولا أو او مع مقابل من عن على").Split(' ').ToHashSet();
    [GeneratedRegex(@"^[وبل]?(ل?ال)?(صف|صفوف)$|^grades?$")] private static partial Regex GradeWord();
    [GeneratedRegex(@"^(و|ب|ل)(?=ال)|^لل")] private static partial Regex Joined();

    private static List<string> Lacking(string question, string text) => Unknown.Matches(text).Select(m => Written(question, m.Value)).Distinct().ToList();

    /// <summary>The words as the person wrote them: the search works on unified letters.</summary>
    private static string Written(string question, string words)
    {
        var (said, wanted) = (question.Split([' ', ',', '،', '?', '؟', '.', '!'], StringSplitOptions.RemoveEmptyEntries), words.Split(' '));
        for (var i = 0; i + wanted.Length <= said.Length; i++)
        {
            // "وعاشر أ" is "and tenth A", and only the name of the class is shown.
            var first = said[i].Length > 3 && ChatWords.Clean(said[i][1..]) == wanted[0] ? said[i][1..] : said[i];
            if (Enumerable.Range(0, wanted.Length).All(n => ChatWords.Clean(n == 0 ? first : said[i + n]) == wanted[n])) return string.Join(' ', said.Skip(i + 1).Take(wanted.Length - 1).Prepend(first));
        }
        return words;
    }

    /// <summary>
    /// One line with every group and its figure, in front of the tables: "Teacher: 8 · School admin: 5". A group without a figure is named with the reason, so nothing of the question is left
    /// out silently.
    /// </summary>
    public static string Heading(AiRole role, Found found, IReadOnlyList<PlatformAnswer?> parts, ChatWords words)
    {
        var lines = new List<string>();
        var figures = found.Labels.Zip(parts).Select(x => (Label: x.First, Figure: Figure(x.Second, words))).ToList();
        if (figures.Any(f => f.Figure is not null)) lines.Add((role == AiRole.PlatformAdmin && parts[0]?.Records is { Title: { Length: > 0 } title } ? title + " · " : "") + string.Join(" · ", figures.Where(f => f.Figure is not null).Select(f => $"{f.Label}: {f.Figure}")));
        if (figures.Where(f => f.Figure is null).Select(f => $"«{f.Label}»").ToList() is { Count: > 0 } none)
            lines.Add(role == AiRole.Teacher
                ? Say($"لا أستطيع عرض {string.Join("، ", none)}: ليست ضمن شعبك التي تدرّسها أو لا توجد أرقام لها.", $"I cannot show {string.Join(", ", none)}: it is not among the classes you teach, or there are no figures for it.")
                : Say($"لا توجد أرقام متاحة لحسابك عن {string.Join("، ", none)}.", $"There are no figures available to your account for {string.Join(", ", none)}."));
        if (found.Lacking.Count > 0)
            lines.Add(Say($"لا يسجّل أوربت أرقامًا عن {string.Join("، ", found.Lacking.Select(l => $"«{l}»"))}، لذلك لا تكتمل المقارنة.", $"ORBIT keeps no figures for {string.Join(", ", found.Lacking.Select(l => $"\"{l}\""))}, so the comparison is not complete."));
        return string.Join('\n', lines);
    }

    /// <summary>A question that names two sides, answered with a limit to one of them. The words of the other side are unknown, so only this can be said.</summary>
    public static string? OneSideOnly(ReadIntent intent, ChatWords words) => intent.Also.Count == 0 && !intent.Partial && !intent.Values.ContainsKey(RecordRefine.Group) && OtherSide().IsMatch(words.Text) && AskedRows.Ranking(words) is null
        && !Regex.IsMatch(words.Text, @"(than|من) (\w+ )?\d") && new[] { Role, Section, Status, RecordPeriod.Name }.Any(intent.Values.ContainsKey) && AskedRows.PerWhat(words) is null
        ? Say("هذه أرقام جهة واحدة فقط من المقارنة، ولم أستطع تحديد الجهة الأخرى.", "These figures are only one side of the comparison. I could not tell what the other side is.") : null;

    private static readonly (string[] Words, string[] Labels)[] Measures =
    [
        (["غياب", "غاب", "غايب", "absen", "missed"], ["غياب", "absent"]), (["تأخر", "متأخر", "late "], ["تأخر", "late"]), (["حضور", "حضر", "دوام", "attend", "present"], ["نسبة الحضور", "attendance rate"]),
        (["طالب", "طلاب", "طلبة", "طلابنا", "ولاد", "أولاد", "student", "pupil", "kids", "children", "bigger", "larger", "smaller", "size", "أكبر", "أصغر"], ["الطلبة", "students"])
    ];

    /// <summary>"Classes: 1" about one class only says that it is there.</summary>
    private static readonly string[] Itself = [ChatWords.Clean("الشعب"), "classes"];

    private static string? Figure(PlatformAnswer? answer, ChatWords words)
    {
        if (answer?.Records is not { } records || records.Title.Length == 0) return null;
        var labels = Measures.Where(m => words.Has(m.Words)).SelectMany(m => m.Labels).Select(ChatWords.Clean).ToList();
        var fact = labels.Select(l => records.Facts.FirstOrDefault(f => ChatWords.Clean(f.Label).Contains(l, StringComparison.Ordinal))).FirstOrDefault(f => f is not null) ?? records.Facts.Where(f => Itself.All(i => ChatWords.Clean(f.Label) != i)).Concat(records.Facts).FirstOrDefault(f => f.Value.All(ch => char.IsDigit(ch) || ch is '.' or ',' or '%'));
        // Nothing was recorded in this period, and a rate of nothing is no 0 either.
        if (records.Rows.Count == 0 && records.Facts.Any(f => f.Value == "-")) return null;
        // A class that is not there has no rows, which is not the same as a class with nobody in it.
        return records.Rows.Count == 0 && fact is null or { Value: "0" } && records.Facts.Count == 0 ? null : fact?.Value;
    }
}
