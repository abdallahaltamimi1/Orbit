using static Orbit.Web.ServerText;

namespace Orbit.Web.Reports.Analysis;

/// <summary>A page that can offer the assistant: the report behind it and questions that fit it.</summary>
public sealed record AssistantPage(string Key, ReportAudience Audience, string Report, IReadOnlyList<(string Ar, string En)> Questions);
public sealed record AssistantPageView(string Page, string Report, IReadOnlyList<string> Questions);

/// <summary>
/// Where the assistant helps, and with what (docs/REPORTS-STAGE-5-2026-12-24.md explains the choice). The page says only its key: which report and which
/// questions belong to it is decided here. A page that is not listed can still ask a question, without a starting report.
/// </summary>
public static class AssistantPages
{
    private static readonly AssistantPage[] All =
    [
        new("school-dashboard", ReportAudience.School, "participation-trend", [("كيف تغير تفاعل الطلاب مع الوقت؟", "How has student engagement changed over time?"), ("من الطلبة الذين يحتاجون متابعة؟", "Which students need follow-up?")]),
        new("school-reports", ReportAudience.School, "class-engagement", [("أي شعبة هي الأقل تفاعلًا؟", "Which class has the lowest engagement?"), ("ما نسبة تسليم الواجبات؟", "What is the submission rate of assignments?"), ("كيف يتوزع عبء المعلمين؟", "How is the teaching workload spread?")]),
        new("academic-monitoring", ReportAudience.School, "participation", [("ما الشعبة الأقل في نسبة تسليم الواجبات؟", "Which section has the lowest assignment submission rate?"), ("من الطلبة الذين يحتاجون متابعة؟", "Which students need follow-up?"), ("قارن مشاركة الشعب.", "Compare the engagement of the classes."),
            ("قارن نسبة تسليم الواجبات بين الشعب.", "Compare assignment submission rates between sections."), ("قارن نشاط المعلمين حسب المؤشرات المتاحة في التقارير.", "Compare teacher activity using available report metrics.")]),
        new("school-academic-year", ReportAudience.School, "classes", [("كم عدد الطلبة في كل شعبة؟", "How many students are in each class?"), ("كيف تغيرت التسجيلات؟", "How did registrations change?")]),
        new("school-students", ReportAudience.School, "students", [("كم عدد الطلاب المسجلين الآن؟", "How many students are enrolled?"), ("من الطلبة الذين يحتاجون متابعة إضافية؟", "Which students need additional follow-up?"), ("كم عدد الطلبة في كل شعبة؟", "How many students are in each class?"), ("كيف تغيرت التسجيلات؟", "How did registrations change?")]),
        new("school-teachers", ReportAudience.School, "workload", [("من هو المعلم الأعلى في عبء التدريس؟", "Which teacher has the highest teaching workload?"), ("قارن نشاط المعلمين حسب المؤشرات المتاحة في التقارير.", "Compare teacher activity using available report metrics."), ("كيف يتوزع عبء المعلمين؟", "How is the teaching workload spread?")]),
        new("school-sections", ReportAudience.School, "class-engagement", [("قارن نسبة تسليم الواجبات بين الشعب.", "Compare assignment submission rates between sections."), ("أي شعبة هي الأقل تفاعلًا؟", "Which class has the lowest engagement?"), ("كم عدد الطلبة في كل شعبة؟", "How many students are in each class?")]),
        new("school-timetables", ReportAudience.School, "timetables", [("ما حالة جداول الشعب؟", "What is the state of the class timetables?"), ("كيف يتوزع عبء المعلمين؟", "How is the teaching workload spread?")]),
        new("school-subjects", ReportAudience.School, "teaching", [("من يدرس كل مادة؟", "Who teaches each subject?")]),
        new("school-promotions", ReportAudience.School, "years", [("قارن السنوات الدراسية.", "Compare the academic years.")]),
        new("school-evaluations", ReportAudience.School, "assignments", [("أي واجب هو الأقل تسليمًا؟", "Which assignment has the lowest submission rate?"), ("من الطلبة الذين يحتاجون متابعة؟", "Which students need follow-up?")]),
        new("school-recruitment", ReportAudience.School, "recruitment", [("كم عدد طلبات التوظيف بانتظار المراجعة؟", "How many applications are awaiting review?"), ("كم متقدمًا لكل شاغر؟", "How many applicants does each vacancy have?")]),
        new("teacher-dashboard", ReportAudience.Teacher, "my-classes", [("أي شعبة من شعبي هي الأقل تسليمًا؟", "Which of my classes has the lowest submission rate?"), ("من الطلبة الذين يحتاجون متابعة؟", "Which students need follow-up?")]),
        new("teacher-reports", ReportAudience.Teacher, "my-classes", [("كيف تغير تفاعل طلابي مع الوقت؟", "How has my students' engagement changed over time?"), ("ما نتائج التقييم في شعبي؟", "What are the evaluation results of my classes?")]),
        new("teacher-assignments", ReportAudience.Teacher, "assignments", [("أي واجب هو الأقل تسليمًا؟", "Which assignment has the lowest submission rate?"), ("من الطلبة الذين يحتاجون متابعة؟", "Which students need follow-up?")]),
        new("admin-dashboard", ReportAudience.Admin, "platform-growth", [("كيف تنمو المنصة مع الوقت؟", "How is the platform growing over time?"), ("ما أكثر المدارس نشاطًا؟", "Which schools are the most active?")]),
        new("admin-reports", ReportAudience.Admin, "academic-activity", [("ما أكثر المدارس نشاطًا؟", "Which schools are the most active?"), ("كيف تتوزع حسابات المستخدمين؟", "How are the user accounts spread?")]),
        new("admin-commercial", ReportAudience.Admin, "subscriptions", [("ما حالة الاشتراكات؟", "What is the state of the subscriptions?"), ("ما حالة المدفوعات؟", "What is the state of the payments?")]),
        new("admin-schools", ReportAudience.Admin, "schools", [("ما المدارس الموجودة وحالتها؟", "Which schools are there, and what is their state?"), ("ما حالة طلبات تسجيل المدارس؟", "What is the state of the school registration requests?")]),
        new("student-dashboard", ReportAudience.Student, MyProgressReport.ReportKey, [("ما الواجبات التي لم أسلمها؟", "Which assignments have I not submitted?"), ("كيف تقدمي في كل مادة؟", "How is my progress in each subject?")]),
        new("student-assignments", ReportAudience.Student, MyProgressReport.ReportKey, [("ما الواجبات التي لم أسلمها؟", "Which assignments have I not submitted?"), ("ما نتائج تقييم واجباتي؟", "What are the evaluation results of my assignments?")])
    ];

    /// <summary>Null for an unknown page and for a page of another role.</summary>
    public static AssistantPage? Find(string? key, ReportAudience audience) => All.FirstOrDefault(p => p.Key == key && p.Audience == audience);
    public static IEnumerable<AssistantPage> For(ReportAudience audience) => All.Where(p => p.Audience == audience);
    public static AssistantPageView View(AssistantPage page) => new(page.Key, page.Report, page.Questions.Select(q => Say(q.Ar, q.En)).ToList());
}
