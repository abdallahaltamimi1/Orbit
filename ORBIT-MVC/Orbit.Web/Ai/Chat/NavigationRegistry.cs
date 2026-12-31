using Orbit.Ai.Security;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Materials;
using Orbit.Web.Ai.Records;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Models;
using Orbit.Web.Reports;
using Orbit.Web.Routing;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Ai.Chat;

/// <summary>Role, school and sidebar pages come from the same trusted sources as the workspace.
/// Extra entries are GET destinations inside those pages, never card operations.</summary>
public sealed class NavigationRegistry(ChatNavigator navigator, INavigationAccess access)
{
    private static readonly Dictionary<string, string[]> Aliases = new()
    {
        ["Nav.Timetable"] = ["schedule", "my schedule", "my timetable", "timetable", "time table", "class schedule", "weekly schedule", "my class schedule", "جدولي", "جدول الحصص", "الجدول", "جدولي الدراسي", "الجدول الدراسي", "جدولي الأسبوعي", "جدول حصصي", "حصصي", "برنامجي"],
        ["Nav.SchoolTour"] = ["school journey", "جولة المدرسة", "رحلة المدرسة", "رحلتي المدرسية"],
        ["Nav.Home"] = ["dashboard", "الرئيسية", "لوحة التحكم"],
        ["Nav.Overview"] = ["home", "dashboard", "الرئيسية", "لوحة التحكم"],
        ["Nav.AcademicDashboard"] = ["home", "dashboard", "الرئيسية", "لوحة التحكم"],
        ["Nav.AdminOverview"] = ["home", "dashboard", "الرئيسية", "لوحة التحكم"],
        ["Nav.Learn"] = ["lessons", "my lessons", "الدروس", "دروسي"],
        ["Nav.Lab"] = ["physics laboratory", "physics lab", "المختبر", "مختبر الفيزياء"],
        ["Nav.MyChannels"] = ["channels", "educational channels", "القنوات", "القنوات التعليمية", "قنواتي التعليمية"],
        ["Nav.SchoolChannels"] = ["channels", "educational channels", "القنوات", "القنوات التعليمية"],
        ["Nav.EducationalChannels"] = ["channels", "my channels", "قنواتي", "القنوات", "قنواتي التعليمية"],
        ["Nav.SchoolAnnouncements"] = ["announcements", "الإعلانات"],
        ["Nav.Lessons"] = ["my lessons", "lesson workspace", "دروسي", "الدروس"],
        ["Lessons.Studio.Title"] = ["lesson creator", "ai lesson studio", "استوديو الدروس", "استديو الدروس", "إنشاء الدروس", "إنشاء درس"],
        ["Lessons.Planner.Title"] = ["lesson preparation", "إعداد الدروس", "تحضير الدروس", "إعداد درس", "تحضير درس"],
        ["Nav.Profile"] = ["profile", "ملفي", "الملف الشخصي"],
        ["Nav.TeachingOpportunities"] = ["jobs", "فرص العمل", "vacancies", "job opportunities", "فرص التوظيف", "الوظائف", "الشواغر"],
        ["Nav.JobOpportunities"] = ["jobs", "vacancies", "فرص التوظيف", "الوظائف", "الشواغر"],
        ["Nav.Roster"] = ["students", "student list", "قائمة الطلاب", "student roster", "student management", "الطلبة", "الطلاب", "قائمة الطلبة", "سجل الطلبة", "إدارة الطلاب"],
        ["Nav.TeacherList"] = ["teachers", "teacher management", "المعلمين", "المعلمون", "إدارة المعلمين"],
        ["Nav.SectionList"] = ["sections", "classes", "الشعب", "الصفوف", "الصفوف والشعب"],
        ["Nav.SmartScheduling"] = ["smart scheduling", "academic scheduling", "scheduling", "academic planning", "planning", "smart planning", "التخطيط الذكي", "الجدولة الذكية", "الجدولة", "الجدولة الأكاديمية", "الجدولة الأكاديمية الذكية", "التخطيط الأكاديمي", "التخطيط الأكاديمي الذكي",
            "smart timetable", "smart academic scheduling", "timetable generator", "generate timetable", "الجدول الذكي", "الجدول الأسبوعي الذكي", "الجداول الذكية", "إنشاء الجدول", "إنشاء الجداول", "بناء الجدول"],
        ["Nav.TeacherDistribution"] = ["teacher distribution", "distribute teachers", "teacher allocation", "teaching assignments", "assign teachers", "توزيع المعلمين على الصفوف", "توزيع المعلمين على الشعب", "توزيع المعلمين عالصفوف", "توزيع المعلمين عالشعب",
            "توزيع الأساتذة", "توزيع المدرسين", "توزيع الحصص", "توزيع الأنصبة", "تكليف المعلمين", "تكليفات المعلمين", "تكليفات التدريس", "إسناد المعلمين"],
        ["Nav.ClassTimetables"] = ["timetables", "class timetable", "timetable", "school timetable", "الجداول", "الجدول", "جدول الحصص", "جداول الحصص", "جداول الصفوف", "جدول المدرسة", "جداول المدرسة", "الجداول الدراسية"],
        ["Nav.AdminSchools"] = ["all schools", "المدارس", "كل المدارس", "قائمة المدارس"],
        ["Nav.Achievements"] = ["my achievements", "badges", "إنجازاتي", "أوسمتي"],
        ["Nav.MyResources"] = ["resources", "الموارد"],
        ["Nav.SchoolAiKnowledge"] = ["knowledge base", "قاعدة المعرفة"],
        ["Nav.Plans"] = ["subscriptions", "plans", "الباقات", "الاشتراكات"],
        ["Nav.AdminHealth"] = ["system status", "health", "حالة النظام", "صحة النظام"],
        ["Nav.AdminSettings"] = ["settings", "الإعدادات"],
        ["Nav.AdminUsers"] = ["user management", "المستخدمين", "إدارة المستخدمين"],
        ["Nav.AdminReports"] = ["reports", "التقارير"],
        ["Nav.AdminAi"] = ["ai management", "إدارة الذكاء الاصطناعي"]
    };

    private static IEnumerable<NavItem> Pages(AiPrincipal who)
    {
        foreach (var item in ChatNavigator.PagesFor(who, includeMaterials: true)) yield return item;
        foreach (var item in Further(who)) yield return item;
    }

    /// <summary>Pages that have no sidebar entry of their own because they are a tab or a part of another page.</summary>
    private static IEnumerable<NavItem> Further(AiPrincipal who)
    {
        if (who.Role == AiRole.Student)
        {
            yield return new(AppRoutes.SchoolTour, "Nav.SchoolTour", "school");
            yield return new(AppRoutes.Achievements, "Nav.Achievements", "award");
        }
        if (who.Role == AiRole.Teacher)
        {
            yield return new("/teacher/resources", "Nav.MyResources", "learn");
            yield return new("/teacher/lessons/create", "Lessons.Studio.Title", "learn");
            yield return new("/teacher/lessons/prepare", "Lessons.Planner.Title", "learn");
        }
        if (who.Role == AiRole.SchoolAdmin && Guid.TryParse(who.SchoolId, out var school))
        {
            var years = $"/schools/{school}/academic-years";
            yield return new(years + "/roster", "Nav.Roster", "users");
            yield return new(years + "/{year}/teachers", "Nav.TeacherList", "users");
            yield return new(years + "/{year}/sections", "Nav.SectionList", "list");
            yield return new(years + "/{year}/timetables", "Nav.ClassTimetables", "calendar");
            yield return new(years + "/{year}/planning", "Nav.SmartScheduling", "sparkles");
            // Who teaches which class is set on the page of the teachers; the smart timetable only uses it.
            yield return new(years + "/{year}/teachers", "Nav.TeacherDistribution", "users");
        }
    }

    /// <summary>The pages the intent reader may choose from. LinkAsync still checks each one when it is used.</summary>
    public IReadOnlyList<string> Keys(AiPrincipal who) => navigator.Keys(who).Concat(Further(who).Select(p => p.Key)).Distinct().ToList();
    public string EnglishName(string key) => navigator.LabelIn(key, "en");

    /// <summary>The page behind an address that ORBIT itself showed, so that "open the page" can mean it. Null for anything that is not a page of this person.</summary>
    public string? KeyOf(AiPrincipal who, string href) => Pages(who).FirstOrDefault(p => p.Href == href ||
        p.Href.Split("{year}") is [var start, var end] && href.StartsWith(start, StringComparison.Ordinal) && href.EndsWith(end, StringComparison.Ordinal) && Guid.TryParse(href[start.Length..^end.Length], out _))?.Key;

    internal static IEnumerable<string> AliasesFor(string key) => Aliases.GetValueOrDefault(key, []);

    private IEnumerable<string> Names(string key)
    {
        yield return ChatWords.Clean(navigator.LabelIn(key, "en"));
        yield return ChatWords.Clean(navigator.LabelIn(key, "ar"));
        foreach (var name in AliasesFor(key)) yield return ChatWords.Clean(name);
    }

    /// <summary>"القنوات التعليمية" and "قنوات تعليمية", or "my schedule" and "the schedule", name the same page.</summary>
    private static string Core(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(word => word is not ("the" or "my"))
            .Select(word => word.StartsWith("ال", StringComparison.Ordinal) && word.Length > 4 ? word[2..] : word);
        return string.Join(' ', words);
    }

    /// <summary>The pages with this name. An exact name wins; then the same name without articles; then without a letter joined to it ("لجدولي", "عقنواتي").</summary>
    private static List<(string Key, string[] Names)> Named(IReadOnlyList<(string Key, string[] Names)> pages, string target)
    {
        var found = pages.Where(p => p.Names.Contains(target)).ToList();
        if (found.Count > 0) return found;
        found = pages.Where(p => p.Names.Any(name => Core(name) == Core(target))).ToList();
        return found.Count > 0 || target.Length < 5 || target[0] is not ('ل' or 'ع' or 'ب') ? found : pages.Where(p => p.Names.Any(name => Core(name) == Core(target[1..]))).ToList();
    }

    /// <summary>True for the name of a page that some role has. It only decides that the message is about a page; it never opens or names one.</summary>
    private bool NamesAnyPage(string target)
    {
        var keys = new[] { "student", "teacher", "school", "admin" }
            .SelectMany(role => WorkspaceNavigation.For(role, Guid.Empty, schoolAiEnabled: true, learningMaterials: true).Groups)
            .SelectMany(group => group.Items).Select(item => item.Key).Concat(Aliases.Keys).Distinct();
        return Named(keys.Select(key => (key, Names(key).ToArray())).ToList(), target).Count > 0;
    }

    // Resolve the key again, even for a structured suggestion from the existing intent reader.
    public async Task<ChatLink?> LinkAsync(AiPrincipal who, string key, CancellationToken ct)
    {
        var page = Pages(who).FirstOrDefault(p => p.Key == key);
        if (page is null || !Guid.TryParse(who.UserId, out _) || !await access.AllowsAsync(who, key, ct)) return null;
        var href = page.Href;
        if (href.Contains("{year}"))
        {
            var year = await access.ActiveYearAsync(who, ct);
            if (year is null) return null;
            href = href.Replace("{year}", year.Value.ToString());
        }
        if (!href.StartsWith('/') || href.StartsWith("//") || href.Contains('\\') || href.Any(char.IsControl)) return null;
        return new(navigator.LabelIn(key, Say("ar", "en")), href);
    }

    // "The page", "it" and "there" name no page. They mean the one the conversation was about.
    private static readonly HashSet<string> Same = "الصفحه|هاي الصفحه|هذه الصفحه|هذي الصفحه|هالصفحه|نفس الصفحه|الصفحه هاي|هاي|هناك|لهناك|عليها|اليها|فيها|page|this page|that page|same page|it|there".Split('|').ToHashSet();
    private static readonly string[] New = ["new ", "جديد ", "جديدة ", "جدد "];

    /// <summary>
    /// A request to go somewhere. It is final only when the destination is certain: the name of exactly one page, the page the conversation was just about, or a page that only another role has.
    /// Null: not a move at all. A <see cref="ChatReply.Tentative"/> reply is the best the words can do; where a model is available it may know better.
    /// </summary>
    /// <param name="lastPage">The page of the last replies, for "open the page".</param>
    /// <param name="canAsk">True when a model can still be asked. Without one, nothing is tentative.</param>
    public async Task<ChatReply?> ResolveAsync(AiPrincipal who, string conversation, string message, CancellationToken ct, string? lastPage = null, bool canAsk = false)
    {
        var request = PageRequest.Read(message);
        if (request is null) return null;
        if (request.Target.Length == 0)
            return new ChatReply(conversation, ChatStatus.Answered, Say("اكتب اسم الصفحة بدلًا من الرابط.", "Please use a page name instead of a URL."), [], [], ChatKinds.Navigation);
        if (Same.Contains(request.Target))
        {
            if (lastPage is not null && await LinkAsync(who, lastPage, ct) is { } same) return Reply(conversation, [same], request.Open);
            var main = new List<ChatLink>();
            foreach (var key in navigator.Keys(who).Take(MostChoices)) if (await LinkAsync(who, key, ct) is { } link) main.Add(link);
            return Reply(conversation, main, false) with { Text = Say("أي صفحة تقصد؟ اكتب اسمها، أو اختر واحدة من هذه:", "Which page do you mean? Write its name, or choose one of these:"), Tentative = canAsk };
        }
        var pages = Pages(who).Select(p => (p.Key, Names: Names(p.Key).ToArray())).ToList();
        var matches = Named(pages, request.Target);
        // Two entries can lead to one address: "Schools" and "School Management" of the administrator.
        var exact = matches.Count > 0 && matches.Select(m => Pages(who).First(p => p.Key == m.Key).Href).Distinct().Count() == 1;
        if (exact) matches = matches.Take(1).ToList();
        var tentative = false;
        if (matches.Count == 0)
        {
            // "افتح قناة جديدة" opens nothing that exists: it asks for a new channel.
            if (new ChatWords(request.Target).Has(New)) return null;
            // A compound request offers choices. A records question like "show me my lessons today"
            // stays with the normal assistant. Partial matches never trigger automatic navigation.
            var alternatives = request.Target.Split([" or ", " and ", " او ", " و "], StringSplitOptions.RemoveEmptyEntries);
            if (alternatives.Length > 1)
                matches = pages.Where(p => p.Names.Intersect(alternatives).Any()).ToList();
            if (matches.Count == 0 && request.Target is "studio" or "استوديو" or "lesson" or "درس")
                matches = pages.Where(p => p.Key.StartsWith("Lessons.")).ToList();
            // "ادخل على حالة النظام" from a student is about a page they do not have. "أدخل علامة الطالب" is not about a page at all.
            var move = request.Explicit || request.Open && NamesAnyPage(request.Target);
            if (matches.Count == 0 && (!move || new ChatWords(message).StartsWith(["show me ", "اعرض لي ", "ورجيني ", "فرجيني ", "وريني "]))) return null;
            // Nobody has a page of this name, so the words do not know what is meant. A page of another role is certain: this account does not have it.
            tentative = matches.Count == 0 && canAsk && !NamesAnyPage(request.Target);
            // "افتح جدول الحصص تبعي" is close to one page: offer it as a link. Only an exact name opens a page by itself.
            if (matches.Count == 0)
            {
                var near = navigator.Match(who, request.Target).Select(link => link.Href).ToHashSet();
                var keys = Pages(who).Where(p => near.Contains(p.Href)).Select(p => p.Key).ToHashSet();
                matches = pages.Where(p => keys.Contains(p.Key)).ToList();
            }
        }

        var links = new List<ChatLink>();
        foreach (var match in matches.Take(MostChoices))
            if (await LinkAsync(who, match.Key, ct) is { } link) links.Add(link);
        // The page exists, but it belongs to a year and the school has no active one.
        if (exact && links.Count == 0 && Pages(who).First(p => p.Key == matches[0].Key).Href.Contains("{year}") && await LinkAsync(who, "Nav.AcademicYears", ct) is { } yearsPage)
            return Reply(conversation, [yearsPage], false) with { Text = Say("هذه الصفحة تابعة للسنة الدراسية النشطة، ولا توجد سنة نشطة الآن. فعّل سنة من هنا أولًا:", "This page belongs to the active academic year, and there is none now. Activate a year here first:") };
        return Reply(conversation, links, request.Open && exact) with { Tentative = tentative };
    }

    private const int MostChoices = 3;

    private static ChatReply Reply(string conversation, IReadOnlyList<ChatLink> links, bool mayOpen)
    {
        var open = mayOpen && links.Count == 1;
        var text = links.Count switch
        {
            0 => Say("لم أجد صفحة متاحة بهذا الاسم في حسابك.", "I couldn’t find an available page by that name in your workspace."),
            > 1 => Say("أي صفحة تقصد؟", "Which page would you like?"),
            _ when open => Say($"سأفتح لك «{links[0].Label}».", $"Opening {links[0].Label}."),
            _ => Say($"يمكنك الوصول إلى «{links[0].Label}» من هنا.", $"You can open {links[0].Label} here.")
        };
        return new ChatReply(conversation, ChatStatus.Answered, text, [], links, ChatKinds.Navigation) { OpenPage = open };
    }

    /// <summary>The page a model understood. The person must have asked to travel ("وديني", "open") in their own words; otherwise the page is offered as a link and nothing moves.</summary>
    public static ChatReply? Understood(string conversation, string message, IReadOnlyList<ChatLink> links) =>
        links.Count == 1 && PageRequest.Read(message) is { Open: true } ? Reply(conversation, links, true) : null;
}

public interface INavigationAccess
{
    Task<bool> AllowsAsync(AiPrincipal who, string key, CancellationToken ct);
    Task<Guid?> ActiveYearAsync(AiPrincipal who, CancellationToken ct);
}

/// <summary>The principal already contains the active account's one approved school. Reuse the
/// workspace's extra checks for gated pages. No school or year is read from the chat message.</summary>
public sealed class NavigationAccess(AiFeatureService features, MaterialLibrary materials,
    TeacherStudioAccess studio, IHttpContextAccessor http, RecordScopes scopes, ReportService? reports = null) : INavigationAccess
{
    public async Task<bool> AllowsAsync(AiPrincipal who, string key, CancellationToken ct)
    {
        if (!Guid.TryParse(who.UserId, out var user)) return false;
        switch (key)
        {
            case "Lessons.Studio.Title":
            case "Lessons.Planner.Title":
                return http.HttpContext is { } context && (await studio.EnterAsync(context.User, ct))?.UserId == who.UserId;
            case "Nav.SchoolAiKnowledge": return await features.IsEnabledAsync(AiFeature.SchoolWorkspace, ct);
            case "Nav.LearningMaterials":
                return await features.IsEnabledAsync(AiFeature.SchoolWorkspace, ct) && await materials.AnyAsync(who, ct);
            case "Nav.Reports" when who.Role == AiRole.Teacher: return reports is not null && await reports.TeacherCanOpenReportsAsync(user, ct);
            default: return true; // Role-only pages were already filtered by Pages.
        }
    }

    public async Task<Guid?> ActiveYearAsync(AiPrincipal who, CancellationToken ct)
    {
        if (!Guid.TryParse(who.SchoolId, out var school) || !Guid.TryParse(who.UserId, out var user)) return null;
        var context = new RecordContext(who, user, school, Say("ar", "en"), DateTime.UtcNow);
        return (await scopes.ManagerAsync(context, ct))?.YearId;
    }
}
