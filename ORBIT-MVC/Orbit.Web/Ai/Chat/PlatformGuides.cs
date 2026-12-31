using System.Text.RegularExpressions;
using Microsoft.Extensions.Localization;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Resources;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Ai.Chat;

/// <summary>How to do one thing in ORBIT.</summary>
/// <param name="Nav">The sidebar entry the steps start from. A person without that entry does not get the link.</param>
/// <param name="Path">A more exact page than the sidebar entry: "+/roster" is added to its address, anything else replaces it.</param>
/// <param name="Words">One word of every group must be in the question.</param>
/// <param name="AskAr">The question this guide answers, offered on its page.</param>
/// <param name="Ar">Short steps, one in a line. {School:Key} is the text of that button or page, so the steps always use the words on the screen.</param>
/// <param name="Needs">The feature switch the page depends on.</param>
public sealed record PlatformGuide(string Key, AiRole[] Roles, string Nav, string? Path, string[][] Words, string AskAr, string AskEn, string Ar, string En, AiFeature? Needs = null)
{
    public string Question => Say(AskAr, AskEn);
    public string Steps => Say(Ar, En);
}

/// <summary>The help texts of the assistant. They are written by hand: no model is asked how ORBIT works, so nothing can be made up.</summary>
public sealed partial class PlatformGuides(IStringLocalizerFactory localizers)
{
    private static readonly AiRole[] Student = [AiRole.Student], Teacher = [AiRole.Teacher], School = [AiRole.SchoolAdmin], Admin = [AiRole.PlatformAdmin],
        Members = [AiRole.Student, AiRole.Teacher, AiRole.SchoolAdmin];
    private static readonly string[] Create = ["create", "add ", "make ", "new ", "set up", "start ", "أنشئ", "ننشئ", "إنشاء", "أضيف", "أضف", "نضيف", "إضافة", "جديد", "أعمل", "أفتح", "ضيف", "بعمل"];
    private static readonly string[] Publish = ["publish", "send", "post ", "أنشر", "نشر", "أرسل", "إرسال"];
    private static readonly string[] Lesson = ["lesson", "درس ", "درسا ", "دروس", "درسي", "حصة ", "حصص "];
    private static readonly string[] Assignment = ["assignment", "homework", "واجب"];
    private static readonly string[] Meeting = ["meeting", "اجتماع"];
    private static readonly string[] Students = ["student", "pupil", "طالب", "طلاب", "طلبة"];
    private static readonly string[] Job = ["job", "vacanc", "opportunit", "position", "وظيف", "فرصة", "فرص ", "شاغر", "شواغر"];

    /// <summary>The most specific guide of a role comes first.</summary>
    public static readonly IReadOnlyList<PlatformGuide> All =
    [
        // ---- Students
        new("submit", Student, "Nav.MyChannels", null, [["submit", "hand in", "upload", "send", "turn in", "أسلم", "تسليم", "أرفع", "أرسل", "أقدم", "تقديم"], [.. Assignment, "work ", "حل "]],
            "كيف أسلّم واجبًا؟", "How do I submit an assignment?",
            "1. افتح القناة من {Shared:Nav.MyChannels} ثم اختر {Teacher:Assignment.Title}.\n2. افتح الواجب واكتب إجابتك أو أرفق ملفًا.\n3. اضغط {Teacher:Assignment.Submit}.",
            "1. Open the channel from {Shared:Nav.MyChannels}, then choose {Teacher:Assignment.Title}.\n2. Open the assignment and write your answer or attach a file.\n3. Press {Teacher:Assignment.Submit}."),
        new("join-channel", Student, "Nav.MyChannels", null, [["join", "enter", "code", "أنضم", "انضمام", "أدخل", "كود", "رمز"], ["channel", "قناة", "قنوات"]],
            "كيف أنضم إلى قناة؟", "How do I join a channel?",
            "1. افتح {Shared:Nav.MyChannels}.\n2. اضغط {Work:Channels.JoinButton}.\n3. أدخل معرّف القناة وكود الدعوة من معلمك.",
            "1. Open {Shared:Nav.MyChannels}.\n2. Press {Work:Channels.JoinButton}.\n3. Enter the channel ID and the invite code from your teacher."),
        new("ai-learning", Student, "Nav.Learn", "/student/ai-learning", [["start", "use ", "learn", "study", "open", "practi", "take", "أبدأ", "أستخدم", "أتعلم", "أدرس", "أتدرب", "أفتح", "أحل"], ["ai ", "tutor", "session", "quiz", "lesson", "ذكاء", "ذكي", "جلسة", "اختبار", "درس ", "درسا ", "درسي", "دروس"]],
            "كيف أبدأ جلسة تعلّم بالذكاء الاصطناعي؟", "How do I start an AI learning session?",
            "1. افتح {Student:Title} واختر المادة والدرس.\n2. اضغط {Student:NewSession}.\n3. اقرأ الشرح، ثم اسأل عمّا لم تفهمه أو تدرّب على أسئلة الدرس.",
            "1. Open {Student:Title} and choose the subject and the lesson.\n2. Press {Student:NewSession}.\n3. Read the explanation, then ask about what is unclear or practise with questions.", AiFeature.StudentLearning),
        new("exchange", Student, "Nav.Exchange", null, [["book", "كتاب", "كتب "], ["list", "add ", "give", "exchange", "offer", "sell", "أعرض", "أضيف", "أتبرع", "أبادل", "تبادل", "إعلان"]],
            "كيف أعرض كتابًا للتبادل؟", "How do I offer a book for exchange?",
            "1. افتح {Shared:Nav.Exchange}.\n2. اضغط {Work:Exchange.AddListing}.\n3. أدخل بيانات الكتاب وحالته ثم احفظ الإعلان.",
            "1. Open {Shared:Nav.Exchange}.\n2. Press {Work:Exchange.AddListing}.\n3. Enter the book and its condition, then save the listing."),

        // ---- Teachers
        new("grade", Teacher, "Nav.EducationalChannels", null, [["grade ", "evaluate", "mark ", "review", "correct", "أقيم", "تقييم", "أصحح", "تصحيح", "أراجع"], [.. Assignment, "submission", "تسليم"]],
            "كيف أقيّم تسليمات الطلبة؟", "How do I evaluate student submissions?",
            "1. افتح القناة من {Shared:Nav.EducationalChannels} ثم {Teacher:Assignment.Title}.\n2. افتح الواجب ثم تسليم الطالب.\n3. اكتب التقييم والملاحظات واحفظ.",
            "1. Open the channel from {Shared:Nav.EducationalChannels}, then {Teacher:Assignment.Title}.\n2. Open the assignment, then the student's submission.\n3. Write the evaluation and feedback, and save."),
        new("assignment", Teacher, "Nav.EducationalChannels", null, [[.. Create, .. Publish, "give"], Assignment],
            "كيف أنشئ واجبًا؟", "How do I create an assignment?",
            "1. افتح القناة من {Shared:Nav.EducationalChannels} ثم {Teacher:Assignment.Title}.\n2. اختر {Teacher:Assignment.NewDraft} واملأ البيانات والموعد.\n3. راجع المسودة ثم اضغط {Teacher:Assignment.Publish}.",
            "1. Open the channel from {Shared:Nav.EducationalChannels}, then {Teacher:Assignment.Title}.\n2. Choose {Teacher:Assignment.NewDraft} and fill in the details and the due date.\n3. Check the draft, then press {Teacher:Assignment.Publish}."),
        new("share-lesson", Teacher, "Nav.Lessons", null, [["share", .. Publish, "أشارك", "مشاركة"], Lesson],
            "كيف أشارك درسًا مع الطلبة؟", "How do I share a lesson with students?",
            "1. افتح الدرس المحفوظ من {Shared:Nav.Lessons}.\n2. راجعه، ثم انتقل إلى {TeacherAi:Lesson.Share.Title}.\n3. اختر الأجزاء والصف ثم أكّد المشاركة.",
            "1. Open the saved lesson from {Shared:Nav.Lessons}.\n2. Review it, then go to {TeacherAi:Lesson.Share.Title}.\n3. Choose the parts and the class, then confirm."),
        new("prepare-lesson", Teacher, "Nav.Lessons", null, [["prepar", "plan ", "planner", "تحضير", "أحضر", "أحضّر", "خطة"], Lesson],
            "كيف أحضّر درسًا؟", "How do I prepare a lesson?",
            "1. افتح {Shared:Nav.Lessons} ثم اضغط {Shared:Lessons.Planner.New}.\n2. اختر الدرس من المنهاج واملأ بيانات الحصة.\n3. راجع التحضير واحفظه، ثم نزّله إن احتجت.",
            "1. Open {Shared:Nav.Lessons}, then press {Shared:Lessons.Planner.New}.\n2. Choose the lesson from the curriculum and fill in the lesson details.\n3. Review and save the preparation, then download it if you need it."),
        new("create-lesson", Teacher, "Nav.Lessons", null, [[.. Create, "generat", "توليد", "أولد"], Lesson],
            "كيف أنشئ درسًا؟", "How do I create a lesson?",
            "1. افتح {Shared:Nav.Lessons} ثم اضغط {Shared:Lessons.Studio.New}.\n2. اختر الدرس من المنهاج والمحتوى الذي تريده.\n3. راجع المسودة وعدّلها قبل مشاركتها.",
            "1. Open {Shared:Nav.Lessons}, then press {Shared:Lessons.Studio.New}.\n2. Choose the lesson from the curriculum and the content you want.\n3. Review and edit the draft before you share it."),
        new("join-channel-teacher", Teacher, "Nav.EducationalChannels", null, [["join", "code", "أنضم", "انضمام", "كود", "رمز"], ["channel", "قناة", "قنوات"]],
            "كيف أنضم إلى قناة معلم آخر؟", "How do I join another teacher's channel?",
            "1. افتح {Shared:Nav.EducationalChannels}.\n2. اضغط {Teacher:ChannelHub.JoinByCode}.\n3. أدخل كود الدعوة.",
            "1. Open {Shared:Nav.EducationalChannels}.\n2. Press {Teacher:ChannelHub.JoinByCode}.\n3. Enter the invitation code."),
        new("channel", Teacher, "Nav.EducationalChannels", null, [Create, ["channel", "قناة", "قنوات"]],
            "كيف أنشئ قناة؟", "How do I create a channel?",
            "1. افتح {Shared:Nav.EducationalChannels}.\n2. اضغط {Teacher:ChannelList.Create} لشعبك، أو {Teacher:ChannelHub.CreateIndependent} لقناة خاصة بك.\n3. أدخل البيانات ثم اضغط {Teacher:ChannelList.CreateAction}.",
            "1. Open {Shared:Nav.EducationalChannels}.\n2. Press {Teacher:ChannelList.Create} for your classes, or {Teacher:ChannelHub.CreateIndependent} for a channel of your own.\n3. Fill in the details, then press {Teacher:ChannelList.CreateAction}."),
        new("apply", Teacher, "Nav.TeachingOpportunities", null, [["apply", "أتقدم", "أقدم", "تقديم", "تقدم"], [.. Job, "school", "مدرسة"]],
            "كيف أتقدم إلى وظيفة؟", "How do I apply for a job?",
            "1. افتح {Shared:Nav.TeachingOpportunities} واختر {Public:Jobs.Details}.\n2. راجع ملفك المهني واكتب رسالتك ثم اضغط {Public:Jobs.Apply}.\n3. تابع الحالة في {Shared:Nav.MyApplications}.",
            "1. Open {Shared:Nav.TeachingOpportunities} and choose {Public:Jobs.Details}.\n2. Check your profile, write your message, then press {Public:Jobs.Apply}.\n3. Follow the status in {Shared:Nav.MyApplications}."),

        // ---- School managers
        new("promote", School, "Nav.Promotions", null, [["promot", "graduat", "أرفع الطلبة", "أرفع الطلاب", "أرفع طالب", "ترفيع", "ترقية", "أرقي", "تخريج"], Students],
            "كيف أرفّع الطلبة إلى السنة التالية؟", "How do I promote students to the next year?",
            "1. افتح {Shared:Nav.Promotions} واختر الشعبة والسنة التالية.\n2. حدّد قرار كل طالب ثم اضغط {School:School.Promo.PreviewBatch}.\n3. راجع المعاينة قبل التنفيذ.",
            "1. Open {Shared:Nav.Promotions} and choose the class and the next year.\n2. Set a decision for each student, then press {School:School.Promo.PreviewBatch}.\n3. Check the preview before you run it."),
        new("import-students", School, "Nav.AcademicYears", "+/roster", [["import", "excel", "upload", "bulk", "أستورد", "استيراد", "إكسل", "اكسل", "أرفع"], [.. Students, "roster", "excel", "إكسل"]],
            "كيف أستورد الطلبة من ملف Excel؟", "How do I import students from Excel?",
            "1. افتح {School:School.Years.Roster} من {Shared:Nav.AcademicYears} ثم اضغط {School:School.Roster.Import}.\n2. نزّل النموذج واملأه ثم ارفعه.\n3. راجع القائمة قبل تأكيد إنشاء الحسابات.",
            "1. Open {School:School.Years.Roster} from {Shared:Nav.AcademicYears}, then press {School:School.Roster.Import}.\n2. Download the template, fill it in and upload it.\n3. Check the list before you confirm the accounts."),
        new("add-student", School, "Nav.AcademicYears", "+/roster", [[.. Create, "enrol", "register", "أسجل", "تسجيل"], Students],
            "كيف أضيف طالبًا؟", "How do I add a student?",
            "1. افتح {School:School.Years.Roster} من {Shared:Nav.AcademicYears}.\n2. اضغط {School:School.Roster.AddStudent} وأدخل بياناته واختر شعبته.\n3. سلّم الطالب كلمة المرور المؤقتة.",
            "1. Open {School:School.Years.Roster} from {Shared:Nav.AcademicYears}.\n2. Press {School:School.Roster.AddStudent}, enter the details and choose the section.\n3. Give the student the temporary password."),
        // A period of a timetable is "حصة" too, so the smart pages come first and need their own words.
        new("distribute-teachers", School, "Nav.TeacherDistribution", null, [["distribut", "allocate", "assign", "أوزع", "نوزع", "بوزع", "وزع", "توزيع", "أسند", "إسناد", "أكلف", "تكليف"], ["teachers", "teaching", "معلمين", "المعلمون", "أساتذة", "مدرسين"]],
            "كيف أوزع المعلمين على الصفوف؟", "How do I distribute teachers among classes?",
            "1. افتح السنة من {Shared:Nav.AcademicYears} ثم {School:School.Years.Teachers}.\n2. افتح {School:School.Common.Details} للمعلم واضغط {School:School.Teacher.AddAssignment}، ثم اختر المادة والشعبة.\n3. يستخدم {School:School.Years.Planning} هذه التكليفات عند إنشاء الجدول.",
            "1. Open the year from {Shared:Nav.AcademicYears}, then {School:School.Years.Teachers}.\n2. Open {School:School.Common.Details} of the teacher, press {School:School.Teacher.AddAssignment} and choose the subject and the section.\n3. {School:School.Years.Planning} uses these assignments when it builds the timetable."),
        new("smart-timetable", School, "Nav.SmartScheduling", null, [["smart", "generate", "automatic", "ذكي", "تلقائي", "أولد", "توليد"], ["timetable", "schedul", "جدول", "جداول"]],
            "كيف أنشئ جدولًا ذكيًا؟", "How do I generate a smart timetable?",
            "1. افتح السنة من {Shared:Nav.AcademicYears} ثم {School:School.Years.Planning}، وأدخل حصص المواد في {Scheduling:Tab.Setup}.\n2. اضغط {Scheduling:Time.Generate}. يبقى الجدول مقترحًا حتى تنشره.\n3. راجعه في {Scheduling:Tab.Review} ثم اضغط {Scheduling:Review.Publish}.",
            "1. Open the year from {Shared:Nav.AcademicYears}, then {School:School.Years.Planning}, and enter the periods of the subjects in {Scheduling:Tab.Setup}.\n2. Press {Scheduling:Time.Generate}. The timetable stays a proposal until you publish it.\n3. Check it in {Scheduling:Tab.Review}, then press {Scheduling:Review.Publish}."),
        new("timetable", School, "Nav.AcademicYears", null, [[.. Create, .. Publish, "build", "edit", "prepare", "أعد ", "إعداد", "أعدل", "أرتب"], ["timetable", "schedule", "جدول", "جداول"]],
            "كيف أنشر جدول شعبة؟", "How do I publish a class timetable?",
            "1. افتح السنة من {Shared:Nav.AcademicYears} ثم {School:School.Years.Timetables} واختر الشعبة.\n2. حدّد الفترات واضغط {School:School.Timetable.Allocate}، ثم {School:School.Timetable.SaveDraft}.\n3. اضغط {School:School.Timetable.Publish} ليظهر للطلبة والمعلمين.",
            "1. Open the year from {Shared:Nav.AcademicYears}, then {School:School.Years.Timetables}, and choose the class.\n2. Select periods, press {School:School.Timetable.Allocate}, then {School:School.Timetable.SaveDraft}.\n3. Press {School:School.Timetable.Publish} to show it to students and teachers."),
        new("applications", School, "Nav.JobOpportunities", null, [["review", "accept", "approve", "reject", "decide", "اقبل", "ارفض", "أرفض", "interview", "invite", "أراجع", "مراجعة", "أقبل", "أقابل", "مقابلة"], ["applica", "candidate", "interview", "متقدم", "طلبات التوظيف", "طلب توظيف", "طلبات", "مرشح", "مقابلة"]],
            "كيف أراجع طلبات المتقدمين؟", "How do I review applications?",
            "1. افتح {Shared:Nav.JobOpportunities} ثم {Public:Jobs.Details} للفرصة.\n2. اختر {Public:Jobs.ReviewCandidate} عند المتقدم.\n3. استخدم {Teacher:Career.Schedule} أو {School:School.Recruit.Decision}.",
            "1. Open {Shared:Nav.JobOpportunities}, then {Public:Jobs.Details} of the vacancy.\n2. Choose {Public:Jobs.ReviewCandidate} beside the applicant.\n3. Use {Teacher:Career.Schedule} or {School:School.Recruit.Decision}."),
        new("vacancy", School, "Nav.JobOpportunities", null, [[.. Create, .. Publish, "أعلن"], Job],
            "كيف أنشر فرصة تدريس؟", "How do I publish a teaching vacancy?",
            "1. افتح {Shared:Nav.JobOpportunities} ثم اضغط {School:School.Recruit.New}.\n2. املأ البيانات واضغط {Public:Jobs.Form.SaveDraft}.\n3. راجع المسودة ثم اضغط {Public:Jobs.Publish}.",
            "1. Open {Shared:Nav.JobOpportunities}, then press {School:School.Recruit.New}.\n2. Fill in the details and press {Public:Jobs.Form.SaveDraft}.\n3. Check the draft, then press {Public:Jobs.Publish}."),
        new("add-teacher", School, "Nav.AcademicYears", null, [[.. Create, "invite", "link ", "أدعو", "دعوة", "أربط"], ["teacher", "معلم"]],
            "كيف أضيف معلمًا؟", "How do I add a teacher?",
            "1. افتح السنة من {Shared:Nav.AcademicYears} ثم {School:School.Years.Teachers}.\n2. اختر {School:School.Directory.AddTeacher} أو {School:School.Directory.ImportTeachers}.\n3. افتح {School:School.Common.Details} لإدارة تكليفات التدريس.",
            "1. Open the year from {Shared:Nav.AcademicYears}, then {School:School.Years.Teachers}.\n2. Choose {School:School.Directory.AddTeacher} or {School:School.Directory.ImportTeachers}.\n3. Open {School:School.Common.Details} to manage teaching assignments."),
        new("subject", School, "Nav.Subjects", null, [Create, ["subject", "مادة ", "مواد"]],
            "كيف أضيف مادة؟", "How do I add a subject?",
            "1. افتح {Shared:Nav.Subjects}.\n2. اضغط {School:School.Subjects.AddMany}.\n3. اختر من المواد الجاهزة أو أنشئ مادة مخصصة.",
            "1. Open {Shared:Nav.Subjects}.\n2. Press {School:School.Subjects.AddMany}.\n3. Choose from the predefined subjects or create a custom one."),
        new("year", School, "Nav.AcademicYears", null, [Create, ["year", "سنة ", "سنوات", "عام دراسي"]],
            "كيف أنشئ سنة دراسية؟", "How do I create an academic year?",
            "1. افتح {Shared:Nav.AcademicYears}.\n2. اضغط {School:School.Years.New} وأدخل الاسم والتاريخين.\n3. أضف الصفوف والشعب قبل تفعيل السنة.",
            "1. Open {Shared:Nav.AcademicYears}.\n2. Press {School:School.Years.New} and enter the name and the two dates.\n3. Add grades and sections before you activate it."),
        new("classes", School, "Nav.AcademicYears", null, [Create, ["class ", "classes", "section", "grade", "شعبة", "شعب ", "صف ", "صفوف"]],
            "كيف أضيف الصفوف والشعب؟", "How do I add grades and sections?",
            "1. افتح السنة من {Shared:Nav.AcademicYears} ثم {School:School.Years.Sections}.\n2. اضغط {School:School.Grades.AddGrades}.\n3. اضغط {School:School.Grades.AddSections} وحدّد عددها لكل صف.",
            "1. Open the year from {Shared:Nav.AcademicYears}, then {School:School.Years.Sections}.\n2. Press {School:School.Grades.AddGrades}.\n3. Press {School:School.Grades.AddSections} and choose how many each grade has."),
        new("announcement", [AiRole.SchoolAdmin], "Nav.SchoolAnnouncements", null, [[.. Create, .. Publish], ["announcement", "إعلان"]],
            "كيف أنشر إعلانًا؟", "How do I publish an announcement?",
            "1. افتح {Shared:Nav.SchoolAnnouncements} ثم اضغط {School:Announcements.Create}.\n2. اكتب الإعلان واختر المستهدفين.\n3. اضغط {School:Announcements.PublishAnnouncement}.",
            "1. Open {Shared:Nav.SchoolAnnouncements}, then press {School:Announcements.Create}.\n2. Write the announcement and choose who sees it.\n3. Press {School:Announcements.PublishAnnouncement}."),

        // ---- The platform administrator
        new("school-review", Admin, "Nav.AdminSchoolReviews", null, [["review", "approve", "reject", "accept", "أراجع", "مراجعة", "أعتمد", "اعتماد", "أرفض", "أوافق"], ["school", "مدرسة", "مدارس"]],
            "كيف أراجع طلب مدرسة؟", "How do I review a school request?",
            "1. افتح {Shared:Nav.AdminSchoolReviews} ثم اضغط {Admin:Reviews.Open}.\n2. راجع البيانات والوثائق.\n3. اختر {Admin:Reviews.Approve} أو {Admin:Reviews.Reject}.",
            "1. Open {Shared:Nav.AdminSchoolReviews}, then press {Admin:Reviews.Open}.\n2. Check the details and the documents.\n3. Choose {Admin:Reviews.Approve} or {Admin:Reviews.Reject}."),
        new("sources", Admin, "Nav.AdminAi", "/admin/ai/sources", [[.. Create, "upload", "approve", "أرفع", "رفع", "أعتمد", "اعتماد"], ["source", "textbook", "book", "knowledge", "كتاب", "كتب", "مصدر", "مصادر"]],
            "كيف أضيف كتابًا إلى مصادر المعرفة؟", "How do I add a textbook to the knowledge sources?",
            "1. افتح {AiAdmin:Tabs.Sources} من {Shared:Nav.AdminAi} ثم اضغط {AiAdmin:Sources.Add}.\n2. ارفع الملف وانتظر انتهاء المعالجة.\n3. راجع النسخة ثم اضغط {AiAdmin:Details.Approve}.",
            "1. Open {AiAdmin:Tabs.Sources} from {Shared:Nav.AdminAi}, then press {AiAdmin:Sources.Add}.\n2. Upload the file and wait until it is processed.\n3. Check the version, then press {AiAdmin:Details.Approve}."),
        new("quotas", Admin, "Nav.AdminAi", "/admin/ai/quotas", [["set ", "change", "limit", "manage", "أحدد", "أغير", "أضبط", "أدير"], ["quota", "usage limit", "حصص الاستخدام", "حصة الاستخدام", "حصص الذكاء", "حصة الذكاء", "كوتا", "حد الاستخدام", "حدود الاستخدام"]],
            "كيف أحدد حصص الاستخدام؟", "How do I set usage quotas?",
            "1. افتح {Shared:Nav.AdminAi} ثم {AiAdmin:Tabs.Quotas}.\n2. اختر الميزة والدور والحد المطلوب.\n3. احفظ القاعدة. تسري من الطلب التالي.",
            "1. Open {Shared:Nav.AdminAi}, then {AiAdmin:Tabs.Quotas}.\n2. Choose the feature, the role and the limit.\n3. Save the rule. It applies from the next request."),
        new("account", Admin, "Nav.AdminUsers", null, [["suspend", "deactivate", "block", "manage", "find", "أعلق", "تعليق", "أوقف", "أدير", "أبحث"], ["user", "account", "مستخدم", "حساب"]],
            "كيف أعلّق حسابًا؟", "How do I suspend an account?",
            "1. ابحث عن الحساب في {Shared:Nav.AdminUsers} وافتحه.\n2. اضغط {Admin:Users.Suspend} واكتب السبب.\n3. أكّد الإجراء. يُسجَّل في سجل التدقيق.",
            "1. Find the account in {Shared:Nav.AdminUsers} and open it.\n2. Press {Admin:Users.Suspend} and write the reason.\n3. Confirm. The action is kept in the audit history."),
        new("activate-plan", Admin, "Nav.AdminSubscriptions", null, [["activat", "upgrade", "change", "أفعل", "تفعيل", "أرقي", "أغير"], ["subscription", "plan ", "pro ", "اشتراك", "باقة", "خطة"]],
            "كيف أفعّل اشتراكًا؟", "How do I activate a subscription?",
            "1. افتح {Shared:Nav.AdminSubscriptions} وابحث عن الحساب أو المدرسة.\n2. اضغط {Admin:Subs.Activate}.\n3. راجع المدة ثم أكّد.",
            "1. Open {Shared:Nav.AdminSubscriptions} and find the account or the school.\n2. Press {Admin:Subs.Activate}.\n3. Check the period, then confirm."),
        new("moderate", Admin, "Nav.AdminModeration", null, [["hide", "moderat", "review", "handle", "أخفي", "إخفاء", "أتعامل", "أراجع", "مراجعة"], ["post", "complaint", "reported", "منشور", "بلاغ"]],
            "كيف أتعامل مع بلاغ؟", "How do I handle a reported post?",
            "1. افتح البلاغ من {Shared:Nav.AdminModeration}.\n2. راجع المنشور وسبب البلاغ.\n3. اختر {Admin:Mod.HideTitle} أو ارفض البلاغ.",
            "1. Open the report from {Shared:Nav.AdminModeration}.\n2. Check the post and the reason.\n3. Choose {Admin:Mod.HideTitle} or dismiss the report."),

        // ---- Shared by several roles
        new("join-meeting", [AiRole.Student, AiRole.Teacher], "Nav.Meetings", null, [["join", "attend", "enter", "أنضم", "انضمام", "أدخل", "أحضر", "حضور"], Meeting],
            "كيف أنضم إلى اجتماع؟", "How do I join a meeting?",
            "1. افتح {Shared:Nav.Meetings}.\n2. اضغط {Shared:Meetings.JoinShort} بجانب الاجتماع.",
            "1. Open {Shared:Nav.Meetings}.\n2. Press {Shared:Meetings.JoinShort} beside the meeting."),
        new("meeting", [AiRole.Teacher, AiRole.SchoolAdmin], "Nav.Meetings", "/meetings/learning", [[.. Create, "schedule", "plan ", "arrange", "أحدد", "أرتب", "جدولة"], Meeting],
            "كيف أنشئ اجتماعًا؟", "How do I schedule a meeting?",
            "1. افتح {Shared:Meetings.Title} ثم اضغط {Shared:Meetings.Create}.\n2. اختر المشاركين والموعد وأضف رابط الاجتماع.\n3. اضغط {Shared:Meetings.Save}. يصل إشعار إلى المشاركين.",
            "1. Open {Shared:Meetings.Title}, then press {Shared:Meetings.Create}.\n2. Choose the participants and the time, and add the meeting link.\n3. Press {Shared:Meetings.Save}. The participants are notified."),
        new("credits", [AiRole.Teacher, AiRole.SchoolAdmin], "Nav.Plans", null, [["buy", "more", "upgrade", "subscribe", "renew", "أشتري", "شراء", "أرقي", "ترقية", "أشترك", "أجدد", "أزيد"], ["credit", "plan ", "subscri", "storage", "pro ", "رصيد", "باقة", "باقتي", "اشتراك", "أشترك", "خطة", "تخزين"]],
            "كيف أشتري رصيدًا إضافيًا؟", "How do I buy more credits?",
            "1. افتح {Shared:Nav.Plans}.\n2. راجع باقتك ورصيدك، ثم اختر الباقة أو الإضافة التي تريدها.\n3. راجع المبلغ قبل الدفع. الدفع يتم منك فقط.",
            "1. Open {Shared:Nav.Plans}.\n2. Check your plan and credits, then choose the plan or the extra you want.\n3. Check the amount before you pay. Only you can make the payment."),
        new("student-credits", Student, "Nav.Profile", "/subscriptions/student", [["buy", "more", "أشتري", "شراء", "أزيد"], ["credit", "storage", "رصيد", "تخزين"]],
            "كيف أشتري رصيدًا إضافيًا؟", "How do I buy more credits?",
            "1. افتح {Shared:Nav.Profile} ثم {Work:Profile.MyCredits}.\n2. اختر الإضافة التي تريدها.\n3. راجع المبلغ قبل الدفع. الدفع يتم منك فقط.",
            "1. Open {Shared:Nav.Profile}, then {Work:Profile.MyCredits}.\n2. Choose the extra you want.\n3. Check the amount before you pay. Only you can make the payment."),
        new("password", Members, "Nav.Settings", "/account/change-password", PasswordWords, "كيف أغيّر كلمة المرور؟", "How do I change my password?",
            "1. افتح {Shared:Nav.Settings}.\n2. اضغط {Work:Settings.ChangePassword}.\n3. أدخل كلمة المرور الحالية ثم الجديدة. لا تكتبها هنا أبدًا.",
            "1. Open {Shared:Nav.Settings}.\n2. Press {Work:Settings.ChangePassword}.\n3. Enter the current password, then the new one. Never type it here."),
        new("password-admin", Admin, "Nav.AdminProfile", "/account/change-password", PasswordWords, "كيف أغيّر كلمة المرور؟", "How do I change my password?",
            "1. افتح {Shared:Nav.AdminProfile}.\n2. اضغط {Work:Profile.ChangePassword}.\n3. أدخل كلمة المرور الحالية ثم الجديدة. لا تكتبها هنا أبدًا.",
            "1. Open {Shared:Nav.AdminProfile}.\n2. Press {Work:Profile.ChangePassword}.\n3. Enter the current password, then the new one. Never type it here."),
        new("reports", [AiRole.Teacher, AiRole.SchoolAdmin], "Nav.Reports", null, ReportWords, "كيف أنزّل تقريرًا؟", "How do I download a report?", ReportStepsAr, ReportStepsEn),
        new("reports-admin", Admin, "Nav.AdminReports", null, ReportWords, "كيف أنزّل تقريرًا؟", "How do I download a report?", ReportStepsAr, ReportStepsEn)
    ];

    private static string[][] PasswordWords => [["change", "reset", "update", "forgot", "أغير", "تغيير", "غير ", "نسيت"], ["password", "كلمة المرور", "كلمة السر"]];
    private static string[][] ReportWords => [["see ", "view", "open", "export", "download", "print", "أشاهد", "أفتح", "أرى", "أصدر", "تصدير", "أنزل", "تنزيل", "أطبع"], ["report", "تقرير", "تقارير"]];
    private const string ReportStepsAr = "1. افتح {Shared:Nav.Reports} واختر التقرير.\n2. حدّد الخيارات التي تريدها.\n3. نزّله بصيغة Excel أو PDF من أعلى التقرير.";
    private const string ReportStepsEn = "1. Open {Shared:Nav.Reports} and choose the report.\n2. Set the filters you need.\n3. Download it as Excel or PDF from the top of the report.";

    public static IEnumerable<PlatformGuide> For(AiRole role) => All.Where(guide => guide.Roles.Contains(role));
    public static PlatformGuide? Find(AiRole role, ChatWords words) => For(role).FirstOrDefault(guide => words.HasAll(guide.Words));

    /// <summary>The steps with the names of the pages and buttons as they are on the screen.</summary>
    public string StepsOf(PlatformGuide guide) => Name().Replace(guide.Steps, match => Say("«{0}»", "\"{0}\"").Replace("{0}", Label(match.Groups[1].Value, match.Groups[2].Value).Value));

    /// <summary>The names a guide uses, for a check that all of them exist.</summary>
    public IEnumerable<LocalizedString> Labels(PlatformGuide guide) => Name().Matches(guide.Steps).Select(match => Label(match.Groups[1].Value, match.Groups[2].Value));

    private LocalizedString Label(string file, string key) => localizers.Create(file switch
    {
        "School" => typeof(SchoolPagesResource), "Teacher" => typeof(TeacherPagesResource), "Work" => typeof(WorkspaceResource), "Shared" => typeof(SharedResource), "Public" => typeof(PublicPagesResource),
        "Admin" => typeof(AdminPagesResource), "AiAdmin" => typeof(AiAdminResource), "Student" => typeof(StudentAiResource), "TeacherAi" => typeof(TeacherAiResource), "Scheduling" => typeof(SchedulingResource), _ => throw new InvalidOperationException($"No text file '{file}'.")
    })[key];

    [GeneratedRegex(@"\{([A-Za-z]+):([A-Za-z.]+)\}")] private static partial Regex Name();
}
