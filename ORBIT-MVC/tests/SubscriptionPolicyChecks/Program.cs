using Orbit.Web.Data;
using Orbit.Web.Models;

if (args.Contains("--lesson-workspace"))
{
    foreach (var aiEnabled in new[] { false, true })
    {
        var (_, groups) = WorkspaceNavigation.For("teacher", null, false, teacherAiEnabled: aiEnabled);
        var lessons = groups.SelectMany(group => group.Items).Where(item => item.Key == "Nav.Lessons").ToList();
        Check(lessons.Count == 1 && lessons[0].Href == "/teacher/lesson-workspace" && lessons[0].Icon == "learn",
            "one outline-book Lessons entry exists with AI on or off");
        Check(!groups.SelectMany(group => group.Items).Any(item =>
            item.Key is "Nav.CreateLesson" or "Nav.CreateLessonHub"), "separate lesson sidebar entries are removed");
        foreach (var path in new[] { "/teacher/lesson-workspace", "/teacher/lesson-workspace/preparations",
            "/teacher/lesson-workspace/studio", "/teacher/lessons/create", "/teacher/lessons/prepare",
            "/teacher/ai-studio" })
            Check(WorkspaceNavigation.Current(groups, path)?.Key == "Nav.Lessons",
                $"Lessons stays highlighted at {path}");
    }
    Console.WriteLine("16 focused lesson navigation checks passed.");
    return;
}

if (args.Contains("--navigation"))
{
    var (_, teacherGroups) = WorkspaceNavigation.For("teacher", null, false);
    var usage = teacherGroups.SelectMany(group => group.Items).Single(item => item.Key == "Nav.Plans");
    Check(usage.Href == "/subscriptions/teacher", "teacher plans navigation opens own usage page");
    Check(WorkspaceNavigation.Current(teacherGroups, "/subscriptions/teacher") == usage,
        "teacher usage route selects its sidebar item");
    var schoolId = Guid.NewGuid();
    var (_, schoolGroups) = WorkspaceNavigation.For("school", schoolId, false);
    var permissionPath = $"/schools/{schoolId}/teachers/{Guid.NewGuid()}/subscription-permissions";
    Check(WorkspaceNavigation.Current(schoolGroups, permissionPath)?.Key == "Nav.AcademicYears",
        "school-only permission route stays under academic management navigation");
    Check(!teacherGroups.SelectMany(group => group.Items).Any(item => item.Href == permissionPath),
        "teacher navigation does not expose school manager permissions");
    Console.WriteLine("4 focused navigation checks passed.");
    return;
}

var now = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
var school = new OrbitSubscription
{
    OwnerKind = "School", PlanId = SubscriptionCatalog.SchoolProId,
    ProActivatedAt = now.AddDays(-2), ProExpiresAt = now.AddMinutes(1)
};
Check(SubscriptionCatalog.Effective(school, "School", now).Id == SubscriptionCatalog.SchoolProId,
    "active Pro remains effective");
Check(SubscriptionCatalog.Effective(school, "School", now.AddMinutes(1).AddTicks(-1)).Id == SubscriptionCatalog.SchoolProId,
    "Pro remains effective immediately before expiration");
Check(SubscriptionCatalog.Effective(school, "School", now.AddMinutes(1)).Id == SubscriptionCatalog.SchoolFreeId,
    "expiration falls back at the exact boundary");
school.PlanId = SubscriptionCatalog.SchoolFreeId;
school.ProActivatedAt = null;
school.ProExpiresAt = null;
Check(SubscriptionCatalog.Effective(school, "School", now).Id == SubscriptionCatalog.SchoolFreeId,
    "admin downgrade takes effect immediately");
Check(SubscriptionCatalog.Effective(null, "Teacher", now).Id == SubscriptionCatalog.TeacherFreeId,
    "a teacher without a row uses the teacher free tier");

var denied = new SchoolTeacherSubscriptionPermission { LessonPublishing = false, Assignments = false, Labs = false };
var entitlement = new SubscriptionEntitlement(Guid.NewGuid(), "School", null,
    SubscriptionCatalog.Get(SubscriptionCatalog.SchoolProId), null, denied);
Check(!entitlement.Allows(SubscriptionFeature.LessonPublishing), "school blocks lesson publication");
Check(!entitlement.Allows(SubscriptionFeature.Assignments), "school blocks assignment publication");
Check(SubscriptionCatalog.Get(SubscriptionCatalog.SchoolFreeId).Limits.Assignments == 100 &&
    SubscriptionCatalog.Get(SubscriptionCatalog.SchoolProId).Limits.Assignments == 1000,
    "approved school assignment quotas remain unchanged");
Check(new SubscriptionEntitlement(Guid.NewGuid(), "School", null,
    SubscriptionCatalog.Get(SubscriptionCatalog.SchoolFreeId), null,
    new SchoolTeacherSubscriptionPermission()).Allows(SubscriptionFeature.Assignments),
    "school free teacher can publish assignments when permitted");
Check(!entitlement.Allows(SubscriptionFeature.Labs), "school blocks lab sessions");
Check(entitlement.Allows(SubscriptionFeature.Recruitment), "unrelated recruitment remains available");
Check(SubscriptionCatalog.Get(SubscriptionCatalog.TeacherFreeId).Features.Planning,
    "personal teacher planning remains available on the free tier");
var schoolPlanningDenied = new SubscriptionEntitlement(Guid.NewGuid(), "School", null,
    SubscriptionCatalog.Get(SubscriptionCatalog.SchoolFreeId), null,
    new SchoolTeacherSubscriptionPermission { Planning = false });
Check(!schoolPlanningDenied.Allows(SubscriptionFeature.Planning),
    "school-managed plan sharing respects denied school planning permission");
Check(new SubscriptionEntitlement(Guid.NewGuid(), "School", null,
    SubscriptionCatalog.Get(SubscriptionCatalog.SchoolFreeId), null,
    new SchoolTeacherSubscriptionPermission()).Allows(SubscriptionFeature.Planning),
    "school free tier permits planning when the school grants permission");
Check(!SubscriptionCatalog.Get(SubscriptionCatalog.TeacherFreeId).Features.Productivity,
    "personal free tier cannot duplicate plans");
Check(SubscriptionCatalog.Get(SubscriptionCatalog.TeacherProId).Features.Productivity,
    "personal Pro tier can duplicate plans");
Check(!new SubscriptionEntitlement(Guid.NewGuid(), "School", null,
    SubscriptionCatalog.Get(SubscriptionCatalog.SchoolProId), null,
    new SchoolTeacherSubscriptionPermission { Productivity = false }).Allows(SubscriptionFeature.Productivity),
    "school can deny plan duplication");

var bounds = SubscriptionCatalog.UtcMonthBounds(now);
Check(bounds.Start == new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero) &&
      bounds.End == new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), "UTC monthly reset");
Check(SubscriptionCatalog.UtcMonthBounds(bounds.End.AddTicks(-1)).Start == bounds.Start &&
      SubscriptionCatalog.UtcMonthBounds(bounds.End).Start == bounds.End,
    "usage period changes at the exact UTC month boundary");
Check(SubscriptionCatalog.ProExpiration(now, ProDuration.ThirtyDays) == now.AddDays(30),
    "manual activation duration");

// ---- Owner decision 2026-12-18: no commercial quantity limits on teachers, students, school classes, students per
// private channel, or lessons. Only private channels, labs, assignments, jobs and storage remain as allowances. ----
Check(typeof(SubscriptionLimits).GetProperties().Select(property => property.Name).Order().SequenceEqual(
        new[] { "Assignments", "Classes", "Jobs", "Labs", "StorageBytes" }),
    "no plan limit exists for lessons, teachers, students or students per channel (only private channels, labs, assignments, jobs, storage)");
const long gb = 1024L * 1024 * 1024;
var teacherFree = SubscriptionCatalog.Get(SubscriptionCatalog.TeacherFreeId).Limits;
var teacherPro = SubscriptionCatalog.Get(SubscriptionCatalog.TeacherProId).Limits;
var schoolFree = SubscriptionCatalog.Get(SubscriptionCatalog.SchoolFreeId).Limits;
var schoolPro = SubscriptionCatalog.Get(SubscriptionCatalog.SchoolProId).Limits;
Check(teacherFree.Classes == 1 && teacherPro.Classes == 10,
    "private channels: Teacher Free keeps 1, Teacher Pro keeps 10 (supersedes the earlier five-channel rule)");
Check(teacherFree.Labs == 10 && teacherPro.Labs == 100 && schoolFree.Labs == 200 && schoolPro.Labs == 2000 &&
      teacherFree.Assignments == 5 && teacherPro.Assignments == 50 && schoolFree.Assignments == 100 && schoolPro.Assignments == 1000,
    "lab and assignment allowances are preserved on every plan");
Check(teacherFree.Jobs is null && teacherPro.Jobs is null && schoolFree.Jobs == 3 && schoolPro.Jobs == 100,
    "job allowances are preserved");
Check(teacherFree.StorageBytes == 1 * gb && teacherPro.StorageBytes == 20 * gb &&
      schoolFree.StorageBytes == 5 * gb && schoolPro.StorageBytes == 250 * gb &&
      SubscriptionCatalog.StudentStorageBytes == 500L * 1024 * 1024,
    "storage allowances are preserved (1 GB, 20 GB, 5 GB, 250 GB; students 500 MB)");
Console.WriteLine("24 subscription policy checks passed.");

static void Check(bool result, string label)
{
    if (!result) throw new Exception("Subscription policy check failed: " + label);
}
