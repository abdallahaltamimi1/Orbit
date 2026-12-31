using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Reports;

/// <summary>Every account with its role, status and school. No e-mail address: the account page has it for the admin who needs it.</summary>
public sealed class AccountsReport(OrbitIdentityContext db) : PlatformReport(db, "accounts", ("المستخدمون والحسابات", "Users and accounts"),
    ("الحسابات حسب الدور والحالة والمدرسة وتاريخ الإنشاء.", "Accounts by role, status, school and creation date."),
    ReportFilterType.Search, ReportFilterType.School, ReportFilterType.Role, ReportFilterType.Status, ReportFilterType.DateRange)
{
    private sealed record Account(Guid Id, string Name, string Role, string Status, DateTime CreatedAt);
    private sealed record Link(Guid UserId, Guid SchoolId, string School);

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        var all = await Db.Database.SqlQuery<Account>($"""
            SELECT u.Id, u.DisplayName AS Name, role.Name AS Role, u.AccountStatus AS Status, u.CreatedAt
            FROM dbo.AspNetUsers u JOIN dbo.AspNetUserRoles r ON r.UserId = u.Id JOIN dbo.AspNetRoles role ON role.Id = r.RoleId
            """).ToListAsync(ct);
        // UNION removes duplicates, so a person counts once per school.
        var links = (await Db.Database.SqlQuery<Link>($"""
            SELECT link.UserId, link.SchoolId, s.Name AS School FROM (
                SELECT m.UserId, m.SchoolId FROM dbo.SchoolMemberships m WHERE m.Status = 'Active' AND m.MembershipRole = 'Manager'
                UNION SELECT t.UserId, r.SchoolId FROM dbo.SchoolTeachers r JOIN dbo.Teachers t ON t.Id = r.TeacherId WHERE r.Status = 'Active' AND t.UserId IS NOT NULL
                UNION SELECT p.UserId, r.SchoolId FROM dbo.SchoolStudents r JOIN dbo.Students p ON p.Id = r.StudentId WHERE r.Status = 'Enrolled' AND p.UserId IS NOT NULL
            ) link JOIN dbo.Schools s ON s.Id = link.SchoolId
            """).ToListAsync(ct)).ToLookup(l => l.UserId);
        var chosen = all.Where(a => (c.Query.Role is null || a.Role == c.Query.Role) && (c.Query.Status is null || a.Status == c.Query.Status) &&
            (c.Query.School is null || links[a.Id].Any(l => l.SchoolId == c.Query.School))).Select(a => (Account: a, Day: ReportContext.LocalDate(a.CreatedAt))).ToList();
        var rows = chosen.Where(a => c.InRange(a.Day)).OrderByDescending(a => a.Account.CreatedAt).ThenBy(a => a.Account.Id).ToList();
        string[] roles = ["Student", "Teacher", "School", "Admin"];
        var months = Months(rows.Select(a => a.Day));
        return new ReportData
        {
            Recorded = all.Count > 0,
            Statuses = Words(c, "Active", "Suspended", "Archived"),
            Choices = new Dictionary<ReportFilterType, IReadOnlyList<ReportOption>> { [ReportFilterType.Role] = Words(c, roles) },
            Columns =
            [
                new("name", c.T("الاسم", "Name"), ReportValueKind.Person), new("role", c.T("الدور", "Role")), new("status", c.T("الحالة", "Status"), ReportValueKind.Status),
                new("school", c.T("المدرسة", "School")), new("created", c.T("تاريخ الإنشاء", "Created on"), ReportValueKind.Date)
            ],
            Rows = rows.Select(a => Row($"/admin/users/{a.Account.Id}", ("name", a.Account.Name), ("role", Word(c, a.Account.Role)), ("status", Word(c, a.Account.Status)), ("statusCode", a.Account.Status),
                ("school", links[a.Account.Id].Any() ? string.Join(c.T("، ", ", "), links[a.Account.Id].Select(l => l.School).Order()) : null), ("created", a.Day))).ToList(),
            Facts =
            [
                Compared(c, "accounts", c.T("الحسابات", "Accounts"), inside => chosen.Count(a => inside(a.Day))),
                .. roles.Select(role => Compared(c, role.ToLowerInvariant(), Word(c, role), inside => chosen.Count(a => a.Account.Role == role && inside(a.Day)))),
                new("suspended", Word(c, "Suspended"), rows.Count(a => a.Account.Status == "Suspended"))
            ],
            Charts =
            [
                .. rows.Count == 0 ? [] : Chart("roles", "donut", c.T("الحسابات حسب الدور", "Accounts by role"), c.T("الدور", "Role"), c.T("الحسابات", "Accounts"), c.T("حساب", "accounts"),
                    roles.Select(role => Word(c, role)).ToList(), new ReportSeries(c.T("الحسابات", "Accounts"), roles.Select(role => (decimal?)rows.Count(a => a.Account.Role == role)).ToList())),
                .. Chart("created", "line", c.T("الحسابات الجديدة شهريًا", "New accounts per month"), c.T("الشهر", "Month"), c.T("الحسابات", "Accounts"), c.T("حساب", "accounts"),
                    months, new ReportSeries(c.T("حسابات جديدة", "New accounts"), months.Select(m => (decimal?)rows.Count(a => Month(a.Day) == m)).ToList()))
            ],
            Notes =
            [
                c.T("الحالة والمدرسة كما هما الآن، والفترة تخص تاريخ إنشاء الحساب. من لا يتبع مدرسة تبقى خانته فارغة.", "The status and school are as of now, and the period is about the day the account was created. The school is empty for a person without one."),
                PeriodNote(c)
            ]
        };
    }
}

/// <summary>How the platform grows and how many people really use it, month by month.</summary>
public sealed class PlatformGrowthReport(OrbitIdentityContext db) : PlatformReport(db, "platform-growth", ("نمو المنصة والتفاعل", "Platform growth and engagement"),
    ("الحسابات والمدارس الجديدة شهريًا، وعدد الطلبة والمعلمين الذين لهم نشاط مسجل.", "New accounts and schools per month, and how many students and teachers have recorded activity."),
    ReportFilterType.DateRange)
{
    private sealed record Joined(string Role, DateTime CreatedAt);
    // One line per person and hour: Jordan's clock is whole hours from UTC, so an hour never belongs to two local days.
    private sealed record Active(Guid UserId, string Role, DateTime Hour);

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        var accounts = (await Db.Database.SqlQuery<Joined>($"""
            SELECT role.Name AS Role, u.CreatedAt FROM dbo.AspNetUsers u JOIN dbo.AspNetUserRoles r ON r.UserId = u.Id JOIN dbo.AspNetRoles role ON role.Id = r.RoleId
            """).ToListAsync(ct)).Select(a => (a.Role, Day: ReportContext.LocalDate(a.CreatedAt))).ToList();
        var schools = (await Db.Set<Data.School>().AsNoTracking().Select(s => s.CreatedAt).ToListAsync(ct)).Select(at => ReportContext.LocalDate(at)).ToList();
        var active = (await Db.Database.SqlQuery<Active>($"""
            SELECT DISTINCT used.UserId, used.Role, DATEADD(hour, DATEDIFF(hour, '20000101', CONVERT(datetime2, SWITCHOFFSET(used.At, '+00:00'))), '20000101') AS [Hour] FROM (
                SELECT p.UserId, 'Student' AS Role, x.SubmittedAt AS At FROM dbo.AssignmentSubmissions x JOIN dbo.Students p ON p.Id = x.StudentId WHERE p.UserId IS NOT NULL
                UNION ALL SELECT p.UserId, 'Student', x.CreatedAt FROM dbo.ChannelComments x JOIN dbo.Students p ON p.UserId = x.AuthorId WHERE x.DeletedAt IS NULL
                UNION ALL SELECT t.UserId, 'Teacher', x.CreatedAt FROM dbo.ChannelComments x JOIN dbo.Teachers t ON t.UserId = x.AuthorId WHERE x.DeletedAt IS NULL
                UNION ALL SELECT t.UserId, 'Teacher', x.PublishedAt FROM dbo.EducationalAssignments x JOIN dbo.Teachers t ON t.UserId = x.CreatedById WHERE x.PublishedAt IS NOT NULL
                UNION ALL SELECT t.UserId, 'Teacher', x.CreatedAt FROM dbo.LessonPlans x JOIN dbo.Teachers t ON t.UserId = x.TeacherId WHERE x.DeletedAt IS NULL
                UNION ALL SELECT t.UserId, 'Teacher', x.SharedAt FROM dbo.LessonPlanShares x JOIN dbo.Teachers t ON t.UserId = x.SharedById
                UNION ALL SELECT t.UserId, 'Teacher', x.CreatedAt FROM dbo.ChannelPosts x JOIN dbo.Teachers t ON t.UserId = x.AuthorId WHERE x.DeletedAt IS NULL
            ) used
            """).ToListAsync(ct)).Select(a => (a.UserId, a.Role, Day: ReportContext.LocalDate(a.Hour))).ToList();
        int People(string role, Func<DateOnly, bool> inside) => active.Where(a => a.Role == role && inside(a.Day)).Select(a => a.UserId).Distinct().Count();

        var today = ReportContext.LocalDate(c.UtcNow);
        var first = accounts.Select(a => a.Day).Concat(schools).DefaultIfEmpty(today).Min();
        // From the first account to today: a month without any new account is a real zero and stays in the table.
        var (start, end) = (c.Query.From is { } from && from > first ? from : first, c.Query.To is { } to && to < today ? to : today);
        var months = accounts.Count == 0 || start > end ? [] : Months([start, end]);
        var rows = months.Select(month =>
        {
            bool Inside(DateOnly day) => Month(day) == month && c.InRange(day);
            int New(string role) => accounts.Count(a => a.Role == role && Inside(a.Day));
            return (Month: month, Students: New("Student"), Teachers: New("Teacher"), Managers: New("School"), Accounts: accounts.Count(a => Inside(a.Day)), Schools: schools.Count(Inside),
                Total: accounts.Count(a => a.Day <= end && string.CompareOrdinal(Month(a.Day), month) <= 0), ActiveStudents: People("Student", Inside), ActiveTeachers: People("Teacher", Inside));
        }).ToList();
        return new ReportData
        {
            Recorded = accounts.Count > 0,
            Columns =
            [
                new("month", c.T("الشهر", "Month")), new("accounts", c.T("حسابات جديدة", "New accounts"), ReportValueKind.Number), new("students", c.T("طلبة جدد", "New students"), ReportValueKind.Number),
                new("teachers", c.T("معلمون جدد", "New teachers"), ReportValueKind.Number), new("managers", c.T("حسابات مدارس جديدة", "New school accounts"), ReportValueKind.Number),
                new("schools", c.T("مدارس جديدة", "New schools"), ReportValueKind.Number), new("total", c.T("مجموع الحسابات", "Accounts in total"), ReportValueKind.Number),
                new("activeStudents", c.T("طلبة نشطون", "Active students"), ReportValueKind.Number), new("activeTeachers", c.T("معلمون نشطون", "Active teachers"), ReportValueKind.Number)
            ],
            Rows = rows.OrderByDescending(r => r.Month, StringComparer.Ordinal).Select(r => Row(null, ("month", r.Month), ("accounts", r.Accounts), ("students", r.Students), ("teachers", r.Teachers), ("managers", r.Managers),
                ("schools", r.Schools), ("total", r.Total), ("activeStudents", r.ActiveStudents), ("activeTeachers", r.ActiveTeachers))).ToList(),
            Facts =
            [
                Compared(c, "accounts", c.T("حسابات جديدة", "New accounts"), inside => accounts.Count(a => inside(a.Day))),
                Compared(c, "students", c.T("طلبة جدد", "New students"), inside => accounts.Count(a => a.Role == "Student" && inside(a.Day))),
                Compared(c, "teachers", c.T("معلمون جدد", "New teachers"), inside => accounts.Count(a => a.Role == "Teacher" && inside(a.Day))),
                Compared(c, "schools", c.T("مدارس جديدة", "New schools"), inside => schools.Count(inside)),
                Compared(c, "activeStudents", c.T("طلبة نشطون", "Active students"), inside => People("Student", inside)),
                Compared(c, "activeTeachers", c.T("معلمون نشطون", "Active teachers"), inside => People("Teacher", inside))
            ],
            Charts =
            [
                .. Chart("growth", "line", c.T("الحسابات الجديدة شهريًا", "New accounts per month"), c.T("الشهر", "Month"), c.T("الحسابات", "Accounts"), c.T("حساب", "accounts"), months,
                    new ReportSeries(c.T("طلبة", "Students"), rows.Select(r => (decimal?)r.Students).ToList()), new ReportSeries(c.T("معلمون", "Teachers"), rows.Select(r => (decimal?)r.Teachers).ToList())),
                .. Chart("active", "line", c.T("المستخدمون النشطون شهريًا", "Active people per month"), c.T("الشهر", "Month"), c.T("أشخاص", "People"), c.T("شخص", "people"), months,
                    new ReportSeries(c.T("طلبة", "Students"), rows.Select(r => (decimal?)r.ActiveStudents).ToList()), new ReportSeries(c.T("معلمون", "Teachers"), rows.Select(r => (decimal?)r.ActiveTeachers).ToList()))
            ],
            Notes =
            [
                c.T("الطالب النشط سلّم واجبًا أو كتب تعليقًا في قناة. المعلم النشط نشر واجبًا أو أنشأ خطة درس أو شارك درسًا أو كتب منشورًا أو تعليقًا. لا يسجل ORBIT مرات الدخول، واستخدام المعلم الذكي خاص ولا يُحسب.",
                    "An active student submitted an assignment or wrote a channel comment. An active teacher published an assignment, created a lesson plan, shared a lesson, or wrote a post or comment. ORBIT does not record sign-ins, and use of the AI tutor is private and not counted."),
                PeriodNote(c)
            ]
        };
    }
}

/// <summary>Registration requests of schools and how long a decision took. The applicant, license number and documents stay on the review page.</summary>
public sealed class SchoolRequestsReport(OrbitIdentityContext db) : PlatformReport(db, "school-requests", ("طلبات تسجيل المدارس", "School registration requests"),
    ("طلبات التسجيل والموافقة وحالتها ومدة القرار.", "Registration and approval requests, their status and how long the decision took."),
    ReportFilterType.Search, ReportFilterType.Status, ReportFilterType.DateRange)
{
    private sealed record Request(Guid Id, string School, string Type, string Location, string Status, DateTime CreatedAt, DateTime? DecidedAt, int Questions, int Unanswered);

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        var all = (await Db.Database.SqlQuery<Request>($"""
            SELECT r.Id, s.Name AS School, s.Type, s.Location, r.Status, r.CreatedAt, r.DecidedAt,
                   (SELECT COUNT(*) FROM dbo.SchoolInformationRequests q WHERE q.ReviewId = r.Id) AS Questions,
                   (SELECT COUNT(*) FROM dbo.SchoolInformationRequests q WHERE q.ReviewId = r.Id AND q.AnsweredAt IS NULL) AS Unanswered
            FROM dbo.SchoolRegistrationReviews r JOIN dbo.Schools s ON s.Id = r.SchoolId
            """).ToListAsync(ct)).Select(r => (Request: r, Day: ReportContext.LocalDate(r.CreatedAt),
                Days: r.DecidedAt is { } decided ? ReportContext.LocalDate(decided).DayNumber - ReportContext.LocalDate(r.CreatedAt).DayNumber : (int?)null)).ToList();
        var chosen = all.Where(r => c.Query.Status is null || r.Request.Status == c.Query.Status).ToList();
        var rows = chosen.Where(r => c.InRange(r.Day)).OrderByDescending(r => r.Request.CreatedAt).ThenBy(r => r.Request.Id).ToList();
        string[] statuses = ["Pending", "Approved", "Rejected"];
        var months = Months(rows.Select(r => r.Day));
        return new ReportData
        {
            Recorded = all.Count > 0,
            Statuses = Words(c, statuses),
            Columns =
            [
                new("school", c.T("المدرسة", "School")), new("type", c.T("النوع", "Type")), new("location", c.T("الموقع", "Location")), new("status", c.T("الحالة", "Status"), ReportValueKind.Status),
                new("requested", c.T("تاريخ الطلب", "Requested on"), ReportValueKind.Date), new("decided", c.T("تاريخ القرار", "Decided on"), ReportValueKind.Date),
                new("days", c.T("أيام حتى القرار", "Days until the decision"), ReportValueKind.Number), new("questions", c.T("طلبات معلومات", "Information requests"), ReportValueKind.Number),
                new("unanswered", c.T("بانتظار رد المدرسة", "Waiting for the school"), ReportValueKind.Number)
            ],
            Rows = rows.Select(r => Row($"/admin/school-reviews/{r.Request.Id}", ("school", r.Request.School), ("type", Word(c, r.Request.Type)), ("location", r.Request.Location), ("status", Word(c, r.Request.Status)),
                ("statusCode", r.Request.Status), ("requested", r.Day), ("decided", r.Request.DecidedAt is { } at ? ReportContext.LocalDate(at) : null), ("days", r.Days),
                ("questions", r.Request.Questions), ("unanswered", r.Request.Unanswered))).ToList(),
            Facts =
            [
                Compared(c, "requests", c.T("الطلبات", "Requests"), inside => chosen.Count(r => inside(r.Day))),
                .. statuses.Select(status => Compared(c, status.ToLowerInvariant(), Word(c, status), inside => chosen.Count(r => r.Request.Status == status && inside(r.Day)))),
                Compared(c, "averageDays", c.T("متوسط الأيام حتى القرار", "Average days until the decision"), inside => { var done = chosen.Where(r => r.Days is not null && inside(r.Day)).ToList(); return Average(done.Sum(r => r.Days!.Value), done.Count); })
            ],
            Charts = [.. Chart("requests", "bar", c.T("الطلبات شهريًا", "Requests per month"), c.T("الشهر", "Month"), c.T("الطلبات", "Requests"), c.T("طلب", "requests"), months,
                statuses.Select(status => new ReportSeries(Word(c, status), months.Select(m => (decimal?)rows.Count(r => r.Request.Status == status && Month(r.Day) == m)).ToList())).ToArray())],
            Notes = [c.T("الشهر والفترة حسب تاريخ الطلب. قد يكون للمدرسة أكثر من طلب إذا أعادت التقديم.", "Months and the period follow the day of the request. A school that applied again has more than one."), PeriodNote(c)]
        };
    }
}
