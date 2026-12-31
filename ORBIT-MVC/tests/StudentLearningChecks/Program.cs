using Microsoft.EntityFrameworkCore;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Areas.Student.Controllers;
using Orbit.Web.Areas.Student.Models.StudentDashboard;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;

Check(StudentLearningRules.ValidQuiz([0, 1, 0]), "valid quiz answers");
Check(!StudentLearningRules.ValidQuiz([0, 1]), "missing question rejected");
Check(!StudentLearningRules.ValidQuiz([0, 1, 3]), "out of range answer rejected");
Check(StudentLearningRules.ScoreQuiz([0, 1, 0]) == 3, "perfect score");
Check(StudentLearningRules.ScoreQuiz([2, 2, 2]) == 0, "zero score");
Check(StudentLearningRules.ScoreQuiz([0, 2, 0]) == 2, "partial score");
Check(StudentLearningRules.ValidForcesLab(2, 10), "original forces lab inputs accepted");
Check(!StudentLearningRules.ValidForcesLab(0, 10), "zero mass rejected");
Check(!StudentLearningRules.ValidForcesLab(double.NaN, 10), "invalid mass rejected");
Check(!StudentLearningRules.ValidForcesLab(2, 51), "out of range force rejected");
foreach (var topic in new[] { "forces", "energy", "waves", "circuits" })
foreach (var level in new[] { "primary", "secondary", "university" })
{
    Check(StudentLearningRules.TryAnswers($"{topic}-{level}", out var answers), $"{topic}-{level} exists");
    Check(answers.Length == (level == "primary" ? 1 : level == "university" ? 3 : 2),
        $"{topic}-{level} question count matches original");
}
Check(!StudentLearningRules.TryAnswers("fake-secondary", out _), "unknown topic rejected");
Check(StudentLearningRules.ParseCorrect("1,0,1,-2,invalid").SequenceEqual([0, 1]), "correct question deduplication");
var dashboardRoute = "/student/dashboard";
var dashboardActions = new[] { typeof(StudentController), typeof(PublicController) }
    .SelectMany(type => type.GetMethods().Select(method => (type, method)))
    .Where(item => item.method.GetCustomAttributes(typeof(HttpGetAttribute), false)
        .Cast<HttpGetAttribute>().Any(attribute => attribute.Template == dashboardRoute)).ToList();
Check(dashboardActions.Count == 1 && dashboardActions[0].type == typeof(StudentController),
    "one authoritative student dashboard route");
Check(typeof(StudentController).GetCustomAttributes(typeof(AuthorizeAttribute), true)
    .Cast<AuthorizeAttribute>().Any(attribute => attribute.Roles == "Student"),
    "dashboard requires Student role");
var emptyDashboard = new DashboardModel("Student", [], [], [], [], [], 0, 0, 0, [], null);
Check(emptyDashboard.Assignments.Count == 0 && emptyDashboard.Notifications.Count == 0 &&
    emptyDashboard.Achievements.Count == 0 && emptyDashboard.Xp == 0,
    "dashboard empty state has no fabricated records");

using var db = new OrbitIdentityContext(new DbContextOptionsBuilder<OrbitIdentityContext>()
    .UseSqlServer(@"Server=(localdb)\ORBIT_Phase6_Integrated_20261203;Database=ORBIT_Phase6_Integrated_20261203;Integrated Security=true;TrustServerCertificate=true")
    .Options);
var achievement = db.Model.FindEntityType(typeof(StudentAchievement))!;
Check(achievement.FindPrimaryKey()!.Properties.Select(x => x.Name).SequenceEqual(["UserId", "Key"]),
    "achievement identity prevents duplicate XP");
var progress = db.Model.FindEntityType(typeof(StudentLearningProgress))!;
Check(progress.FindPrimaryKey()!.Properties.Select(x => x.Name).SequenceEqual(["UserId", "TopicKey"]),
    "progress scoped to user and topic");
TutorAdaptiveChecks.Run(Check);
Check(StudyTopic.TitleMatch("الزخم", "Motion / الحركة") == 0 && StudyTopic.TitleMatch("Momentum", "الحركة") == 0, "motion alone is not momentum");
Check(StudyTopic.TitleMatch("Momentum", "الزخم") > StudyTopic.TitleMatch("Momentum", "Conservation of momentum") &&
    StudyTopic.TitleMatch("الزخم", "Conservation of momentum") > 0, "exact bilingual title outranks an explicitly related title");
Check(StudyTopic.TitleMatch("كمية الحركة", "الحركة") == 0 && StudyTopic.TitleMatch("الزخم", "كمية الحركة") > 0, "match the whole lesson, not a shared word");
Check(StudyTopic.Matches("measurement units", "وحدات القياس") && StudyTopic.Matches("الكسور", "Fractions intro"), "bilingual study topics");
Check(!StudyTopic.Matches("light", "flight") && !StudyTopic.Matches("motion", "emotion"), "topic word boundaries");
Check(StudyTopic.Experiment("physics", "القانون الثاني لنيوتن")?.Id == "newton" &&
    StudyTopic.Experiment("physics", "البندول")?.Id == "pendulum" &&
    StudyTopic.Experiment("physics", "Newton's first law") is null && StudyTopic.Experiment("english", "light") is null, "only appropriate labs");
Console.WriteLine("Student learning policy and model checks passed.");

static void Check(bool value, string label)
{
    if (!value) throw new Exception("Student learning check failed: " + label);
}
