using System.Globalization;
using Orbit.Web.Data;

namespace Orbit.Web.Reports;

/// <summary>
/// The shared part of the platform admin reports: period comparison, months and wording. They count for the whole platform and never show a
/// named student's work, a message or anything from the AI tutor. E-mail addresses and payment references are not read at all.
/// </summary>
public abstract class PlatformReport(OrbitIdentityContext db, string key, (string Ar, string En) title, (string Ar, string En) description, params ReportFilterType[] filters)
    : SchoolReport(db, key, title, description, filters)
{
    public sealed override ReportAudience Audience => ReportAudience.Admin;

    /// <summary>
    /// The days just before the chosen period, equally many. A period that is still running is compared up to today only, so the 24 days of this
    /// December are not measured against a whole November. Null without a start date.
    /// </summary>
    protected static (DateOnly From, DateOnly To)? Before(ReportContext c)
    {
        if (c.Query.ComparedWith is { } asked) return asked;
        if (c.Query.From is not { } from) return null;
        var today = ReportContext.LocalDate(c.UtcNow);
        var to = c.Query.To is { } chosen && chosen < today ? chosen : today;
        var days = to.DayNumber - from.DayNumber + 1;
        return days < 1 || days > from.DayNumber ? null : (from.AddDays(-days), from.AddDays(-1));
    }

    /// <summary>A figure with the one of the period before it. Both come from the same function, so they cannot follow different rules.</summary>
    /// <param name="figure">Calculates the figure from the days it is given.</param>
    protected static ReportFact Compared(ReportContext c, string key, string label, Func<Func<DateOnly, bool>, object?> figure, ReportValueKind kind = ReportValueKind.Number)
    {
        var now = figure(c.InRange);
        if (Before(c) is not { } before) return new(key, label, now, kind);
        var previous = figure(day => day >= before.From && day <= before.To);
        var text = ReportExport.Text(previous, kind);
        return new(key, label, now, kind, c.T($"قبلها: {text}", $"before: {text}"), previous);
    }

    protected static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    protected static string Month(DateOnly date) => date.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>Every month from the first to the last day in the list, also the months in which nothing happened.</summary>
    protected static List<string> Months(IEnumerable<DateOnly> days)
    {
        var sorted = days.Distinct().Order().ToList();
        var months = new List<string>();
        if (sorted.Count == 0) return months;
        for (var month = new DateOnly(sorted[0].Year, sorted[0].Month, 1); month <= sorted[^1]; month = month.AddMonths(1)) months.Add(Month(month));
        return months;
    }

    /// <summary>Names the days of the comparison once, instead of beside every figure.</summary>
    protected static string PeriodNote(ReportContext c) => Before(c) is { } before
        ? c.T($"المقارنة مع الفترة السابقة{(c.Query.ComparedWith is null ? " بعدد الأيام نفسه" : "")}: من {Day(before.From)} إلى {Day(before.To)}. الأيام حسب توقيت عمّان.", $"Compared with the {(c.Query.ComparedWith is null ? "equally long " : "")}period before: {Day(before.From)} to {Day(before.To)}. Days follow Amman time.")
        : c.T("اختر تاريخ بداية لمقارنة الأرقام بالفترة التي سبقتها. الأيام حسب توقيت عمّان.", "Choose a start date to compare the figures with the period before it. Days follow Amman time.");

    protected static ReportOption[] Words(ReportContext c, params IEnumerable<string> codes) => [.. codes.Select(code => new ReportOption(code, Word(c, code)))];

    protected static string Word(ReportContext c, string code) => code switch
    {
        "Admin" => c.T("مدير المنصة", "Platform admin"),
        "School" => c.T("مدرسة", "School"),
        "Teacher" => c.T("معلم", "Teacher"),
        "Student" => c.T("طالب", "Student"),
        "Suspended" => c.T("موقوف", "Suspended"),
        "Approved" => c.T("مقبول", "Approved"),
        "Public" => c.T("حكومية", "Public"),
        "Private" => c.T("خاصة", "Private"),
        "International" => c.T("دولية", "International"),
        "Free" => c.T("مجانية", "Free"),
        "Paid" => c.T("مدفوعة فعالة", "Paid and active"),
        "Expiring" => c.T("تنتهي خلال 30 يومًا", "Ends within 30 days"),
        "Expired" => c.T("انتهت", "Expired"),
        "Succeeded" => c.T("ناجحة", "Succeeded"),
        "Failed" => c.T("فشلت", "Failed"),
        "Simulated" => c.T("دفع تجريبي داخلي", "Simulated"),
        "JopaccSandbox" => c.T("جوباك (تجريبي)", "JoPACC (sandbox)"),
        "PayPalSandbox" => c.T("باي بال (تجريبي)", "PayPal (sandbox)"),
        "PlanUpgrade" => c.T("ترقية باقة", "Plan upgrade"),
        "ExtensionPackage" => c.T("مساحة إضافية", "Extension package"),
        "AiCreditPackage" => c.T("رصيد ذكاء اصطناعي", "AI credits"),
        "Account" => c.T("الحسابات", "Accounts"),
        "Moderation" => c.T("الإشراف على المحتوى", "Moderation"),
        "Subscription" => c.T("الاشتراكات", "Subscriptions"),
        "Commercial" => c.T("الأسعار والمدفوعات", "Prices and payments"),
        "Ai" => c.T("إدارة الذكاء الاصطناعي", "AI administration"),
        "Suspend" => c.T("إيقاف", "Suspend"),
        "Reactivate" => c.T("إعادة تفعيل", "Reactivate"),
        "Archive" => c.T("أرشفة", "Archive"),
        "ProfileEdit" => c.T("تعديل بيانات الحساب", "Edit account details"),
        "Hide" => c.T("إخفاء", "Hide"),
        "Restore" => c.T("استعادة", "Restore"),
        "Dismiss" => c.T("رد البلاغ", "Dismiss report"),
        "Activate" => c.T("تفعيل", "Activate"),
        "Extend" => c.T("تمديد", "Extend"),
        "Downgrade" => c.T("إعادة إلى المجانية", "Downgrade to free"),
        "ApproveRefund" => c.T("قبول استرداد", "Approve refund"),
        "DenyRefund" => c.T("رفض استرداد", "Deny refund"),
        "SetPlanPrice" => c.T("تغيير سعر باقة", "Set plan price"),
        "SetCurrencyRate" => c.T("تغيير سعر صرف", "Set currency rate"),
        _ => Label(c, code)
    };
}
