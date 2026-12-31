using System.Globalization;
using Orbit.Web.Controllers;
using Orbit.Web.Data;

namespace Orbit.Web.Models;

/// <summary>What the bell shows: the unread count and the newest notifications, all of them and only the unread ones.</summary>
public sealed record NotificationMenu(int Unread, IReadOnlyList<OrbitNotification> Recent, IReadOnlyList<OrbitNotification> RecentUnread);

/// <summary>The rows of one list. The full page also offers "mark as read" on each row and shows the exact time.</summary>
public sealed record NotificationRows(IReadOnlyList<OrbitNotification> Items, bool FullPage = false, bool UnreadOnly = false);

/// <summary>
/// How one stored notification is shown: icon, title, text in the visitor's language and age. The database keeps the event key
/// and an Arabic sentence, so the title and the icon follow from the key and nothing new has to be stored.
/// </summary>
public static class NotificationText
{
    // The longer key comes before the shorter one it starts with.
    private static readonly (string Key, string Icon, string Arabic, string English)[] Kinds =
    [
        ("security:", "lock", "أمان الحساب", "Account security"),
        ("school-application:", "school", "طلب المدرسة", "School application"),
        ("moderation:", "shield", "مراجعة المحتوى", "Content review"),
        ("assignment:", "clipboard", "واجب جديد", "New assignment"),
        ("assignment-due:", "clock", "تذكير بموعد التسليم", "Deadline reminder"),
        ("channel-lesson:", "book", "درس جديد", "New lesson"),
        ("channel-announcement:", "megaphone", "إعلان من المعلم", "Teacher announcement"),
        ("channel-video:", "video", "فيديو جديد", "New video"),
        ("school-announcement:", "megaphone", "إعلان من المدرسة", "School announcement"),
        ("meeting:", "video", "اجتماع تعليمي", "Learning meeting"),
        ("exchange:", "book", "تبادل الكتب", "Book exchange"),
        ("post-comment:", "comment", "تعليق جديد", "New comment"),
        ("post-like:", "like", "إعجاب جديد", "New like"),
        ("submission:", "file", "تسليم واجب", "Assignment submission"),
        ("evaluation:", "check", "تقييم جديد", "New evaluation"),
        ("job:", "briefcase", "فرصة تدريس", "Teaching opportunity"),
        ("application:", "briefcase", "تحديث طلب التوظيف", "Application update"),
        ("interview:", "calendar", "مقابلة توظيف", "Recruitment interview"),
        ("interviews:", "calendar", "مقابلة توظيف", "Recruitment interview")
    ];

    // The sentences that ORBIT writes (NotificationWriter and the account and school review pages).
    private static readonly Dictionary<string, string> English = new()
    {
        ["نُشر واجب دراسي متاح لك."] = "An assignment for you was published.",
        ["اقترب موعد تسليم واجب لم تسلّمه بعد."] = "The deadline of an assignment you have not submitted is near.",
        ["نُشر درس جديد في إحدى قنواتك."] = "A new lesson was published in one of your channels.",
        ["نُشر إعلان جديد في إحدى قنواتك."] = "A new announcement was published in one of your channels.",
        ["نُشر فيديو تعليمي جديد في إحدى قنواتك."] = "A new educational video was published in one of your channels.",
        ["نُشر إعلان جديد من مدرستك."] = "Your school published a new announcement.",
        ["دُعيت إلى اجتماع تعليمي جديد."] = "You are invited to a new learning meeting.",
        ["تغيّر موعد اجتماع تعليمي يخصّك."] = "The time of one of your learning meetings changed.",
        ["أُلغي اجتماع تعليمي يخصّك."] = "One of your learning meetings was cancelled.",
        ["يوجد تحديث لاجتماع تعليمي يخصّك."] = "One of your learning meetings was updated.",
        ["وصل طلب جديد على كتاب عرضته للتبادل."] = "There is a new request for a book you offered.",
        ["قُبل طلبك على أحد الكتب."] = "Your request for a book was accepted.",
        ["لم يُقبل طلبك على أحد الكتب."] = "Your request for a book was not accepted.",
        ["أضاف أحدهم تعليقًا على منشورك."] = "Someone commented on your post.",
        ["أُعجب أحدهم بمنشورك."] = "Someone liked your post.",
        ["يوجد تسليم جديد أو محدّث في قناتك."] = "There is a new or updated submission in your channel.",
        ["نُشر تقييم أو تصحيح لتسليمك."] = "An evaluation or correction of your submission was published.",
        ["نُشرت فرصة تدريس في تخصصك."] = "A teaching opportunity in your subject was published.",
        ["وصل طلب توظيف جديد لمدرستك."] = "Your school received a new job application.",
        ["تغيّرت حالة أحد طلبات التوظيف الخاصة بك."] = "The status of one of your job applications changed.",
        ["يوجد تحديث لمقابلة توظيف تخصّك."] = "One of your recruitment interviews was updated.",
        ["أُلغيت المقابلات المجدولة بعد تحديث طلبك."] = "Your scheduled interviews were cancelled after your application was updated.",
        ["نحتاج معلومات إضافية لإكمال مراجعة طلب مدرستك."] = "We need more information to finish reviewing your school application.",
        ["تمت الموافقة على طلب مدرستك. يمكنك الآن إدارتها."] = "Your school application was approved. You can manage the school now.",
        ["لم تتم الموافقة على طلب مدرستك. افتح الطلب لقراءة السبب."] = "Your school application was not approved. Open it to read the reason.",
        ["تم تغيير كلمة مرور حسابك."] = "Your account password was changed.",
        ["تمت إعادة تعيين كلمة مرور حسابك."] = "Your account password was reset.",
        ["تم تغيير البريد الإلكتروني لحسابك."] = "Your account e-mail address was changed."
    };

    public static string Icon(OrbitNotification item) => Kind(item).Icon;
    public static string Title(OrbitNotification item) => ServerText.Say(Kind(item).Arabic, Kind(item).English);

    /// <summary>A sentence without a translation, such as one with a reviewer's own words, is shown as it was written.</summary>
    public static string Message(OrbitNotification item) =>
        ServerText.Say(item.Message, English.GetValueOrDefault(item.Message, item.Message));

    private static (string Icon, string Arabic, string English) Kind(OrbitNotification item)
    {
        if (item.EventKey.StartsWith("application:", StringComparison.Ordinal) && item.EventKey.EndsWith(":created", StringComparison.Ordinal))
            return ("briefcase", "طلب توظيف جديد", "New job application");
        foreach (var kind in Kinds)
            if (item.EventKey.StartsWith(kind.Key, StringComparison.Ordinal)) return (kind.Icon, kind.Arabic, kind.English);
        return item.Category switch
        {
            "Academic" => ("grad", "إشعار دراسي", "Academic notification"),
            "Recruitment" => ("briefcase", "إشعار توظيف", "Recruitment notification"),
            "Interviews" => ("calendar", "إشعار مقابلة", "Interview notification"),
            "Security" => ("shield", "إشعار الحساب", "Account notification"),
            _ => ("info", "إشعار", "Notification")
        };
    }

    /// <summary>"5 minutes ago", "yesterday", and the date itself after a week. Days follow the calendar in Amman.</summary>
    public static string Age(DateTimeOffset at, DateTimeOffset now)
    {
        var passed = now - at;
        if (passed.TotalMinutes < 1) return ServerText.Say("الآن", "Just now");
        if (passed.TotalHours < 1) return Ago((int)passed.TotalMinutes, "minute", "دقيقة", "دقيقتين", "دقائق");
        if (passed.TotalHours < 24) return Ago((int)passed.TotalHours, "hour", "ساعة", "ساعتين", "ساعات");
        var days = Day(now).DayNumber - Day(at).DayNumber;
        if (days == 1) return ServerText.Say("أمس", "Yesterday");
        return days < 7 ? Ago(days, "day", "يوم", "يومين", "أيام") : Exact(at)[..10];
    }

    /// <summary>The date and time in Amman.</summary>
    public static string Exact(DateTimeOffset at) => EducationalAssignmentsController.LocalDeadline(at).Replace('T', ' ');

    private static DateOnly Day(DateTimeOffset at) => DateOnly.ParseExact(Exact(at)[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture);

    // Arabic has its own form for one, for two, and for three to ten.
    private static string Ago(int count, string english, string one, string two, string few) => ServerText.Say(
        "منذ " + count switch { 1 => one, 2 => two, <= 10 => $"{count} {few}", _ => $"{count} {one}" },
        count == 1 ? $"1 {english} ago" : $"{count} {english}s ago");
}
