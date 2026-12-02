using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Areas.Teacher.Models.TeacherLearning;
using System.ComponentModel.DataAnnotations;

using var db = new OrbitIdentityContext(new DbContextOptionsBuilder<OrbitIdentityContext>()
    .UseSqlServer(@"Server=(localdb)\ORBIT_Phase6_Integrated_20261203;Database=ORBIT_Phase6_Integrated_20261203;Integrated Security=true;TrustServerCertificate=true")
    .Options);

var request = db.Model.FindEntityType(typeof(ExchangeRequest))!;
Check(request.GetIndexes().Any(index => index.IsUnique &&
    index.Properties.Select(p => p.Name).SequenceEqual(["ListingId", "RequesterId"])),
    "a student can request each listing only once");
Check(request.FindProperty(nameof(ExchangeRequest.Version))!.IsConcurrencyToken,
    "request decisions use a concurrency token");
Check(db.Model.FindEntityType(typeof(ExchangeListing))!
    .FindProperty(nameof(ExchangeListing.Version))!.IsConcurrencyToken,
    "listing edits use a concurrency token");

var share = db.Model.FindEntityType(typeof(LessonPlanShare))!;
Check(share.GetIndexes().Any(index => index.IsUnique &&
    index.Properties.Select(p => p.Name).SequenceEqual(["LessonPlanId", "ChannelId"]) &&
    index.GetFilter()?.Contains("RevokedAt") == true),
    "only one active share exists per plan and channel");
Check(db.Model.FindEntityType(typeof(LessonPlan))!
    .FindProperty(nameof(LessonPlan.Version))!.IsConcurrencyToken,
    "plan edits use a concurrency token");
Check(db.Model.FindEntityType(typeof(LessonPlanResource))!.GetForeignKeys()
    .Any(key => key.PrincipalEntityType.ClrType == typeof(LessonPlan)),
    "private resources belong to a plan");
var validLink = LessonPlannerManualMapping.New(new LessonPlanInput { VideoLinks = "https://example.test/video" });
validLink.StageRows = validLink.StageRows.Take(5).ToList();
Check(!validLink
    .Validate(new ValidationContext(new object())).Any(), "HTTPS video link accepted");
var invalidLink = LessonPlannerManualMapping.New(new LessonPlanInput { VideoLinks = "http://example.test/video" });
invalidLink.StageRows = invalidLink.StageRows.Take(5).ToList();
Check(invalidLink
    .Validate(new ValidationContext(new object())).Any(), "insecure video link rejected");
var manual = LessonPlannerManualMapping.New(new LessonPlanInput());
Check(manual.StageRows.Count == 20 && manual.FollowUps.Count == 5, "manual planner rows initialized");
Check(LessonPlannerManual.ValidRows(manual.StageRows.Take(5).ToList(), 1, 45), "default stage timing valid");
manual.StageRows[0].Minutes++;
Check(!LessonPlannerManual.ValidRows(manual.StageRows.Take(5).ToList(), 1, 45), "invalid stage timing rejected");
var plan = new LessonPlan { DurationMinutes = 45, SessionCount = 1,
    ReflectionSatisfied = "private", StudentNeeds = "private", FollowUpsJson = "[]" };
var shared = LessonPlannerManualMapping.Preview(plan, false);
Check(shared.ReflectionSatisfied is null && shared.StudentNeeds is null && shared.FollowUps.Count == 0,
    "private planner fields excluded from shared preview");
var input = LessonPlannerManualMapping.New(new LessonPlanInput { DurationMinutes = 45,
    UnitTitle = "Unit", Curriculum = "Jordan", ReflectionChallenges = "private" });
input.StageRows = input.StageRows.Take(5).ToList();
input.FollowUps[0].Homework = "Read";
LessonPlannerManualMapping.Write(input, plan);
var roundTrip = LessonPlannerManualMapping.Read(plan, new LessonPlanInput { DurationMinutes = 45 });
Check(roundTrip.UnitTitle == "Unit" && roundTrip.Curriculum == "Jordan" &&
    roundTrip.ReflectionChallenges == "private" && roundTrip.FollowUps[0].Homework == "Read" &&
    roundTrip.StageRows[0].Minutes == input.StageRows[0].Minutes,
    "manual planner fields survive model round trip");
plan.Topic = "Fractions";
plan.Worksheet = "  Solve the problems.  ";
plan.AnswerKey = "Never share this";
var assignmentDraft = LessonWorksheetAssignmentDraft.FromPlan(plan)!;
Check(assignmentDraft.Title == "ورقة عمل: Fractions" &&
    assignmentDraft.Instructions == "Solve the problems." &&
    !assignmentDraft.Instructions.Contains(plan.AnswerKey), "worksheet maps to assignment without answer key");
plan.Topic = new string('T', 160);
plan.Worksheet = new string('W', 8000);
assignmentDraft = LessonWorksheetAssignmentDraft.FromPlan(plan)!;
Check(assignmentDraft.Title.Length == 160 && assignmentDraft.Instructions.Length == 8000,
    "full worksheet maps without exceeding assignment limits");
plan.Worksheet = " ";
Check(LessonWorksheetAssignmentDraft.FromPlan(plan) is null, "blank worksheet cannot prepare assignment");
Check(db.Model.FindEntityType(typeof(EducationalAssignment))!
    .FindProperty(nameof(EducationalAssignment.Instructions))!.GetMaxLength() == 8000,
    "assignment supports the full worksheet length");
Check(db.Model.FindEntityType(typeof(SubscriptionUsageEvent))!.GetIndexes().Any(index =>
    index.IsUnique && index.Properties.Select(property => property.Name)
        .SequenceEqual([nameof(SubscriptionUsageEvent.ResourceKind), nameof(SubscriptionUsageEvent.ResourceId)])),
    "publication usage is unique per assignment resource");
Console.WriteLine("Phase 4 model checks passed.");

static void Check(bool value, string label)
{
    if (!value) throw new Exception("Phase 4 model check failed: " + label);
}
