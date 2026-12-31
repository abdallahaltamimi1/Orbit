using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Data;

// The isolated student tutor trial. It creates ONE new database with one invented student and two original physics texts (Arabic and English,
// written for this trial, not taken from any book), stored through ORBIT's own ingestion and approval. It accepts no other database and never
// changes an existing one. Run it with C:\Projects\ORBIT-tools\orbit-dev\Setup-TutorDemo.ps1.
// The same program creates the teacher lesson trial (Setup-TeacherDemo.ps1) in a second, separate database: an invented school with one teacher
// and one student (TeacherDemo.cs). The database name chooses which of the two is made.
var Database = Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__Database") == OrbitAuthentication.TeacherDemoDatabaseName
    ? OrbitAuthentication.TeacherDemoDatabaseName : OrbitAuthentication.TutorDemoDatabaseName;
var forTeacher = Database == OrbitAuthentication.TeacherDemoDatabaseName;
var prefix = forTeacher ? "lesson-demo" : "tutor-demo";
if (Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") != "AreaMigrationTest" ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__Database") != Database ||
    Environment.GetEnvironmentVariable("Orbit__DevelopmentDatabase") is not null)
    throw new InvalidOperationException("This program only creates the isolated tutor demo database.");
var password = Environment.GetEnvironmentVariable("ORBIT_TUTOR_DEMO_PASSWORD") ?? throw new InvalidOperationException("The demo password is missing.");
var output = Environment.GetEnvironmentVariable("ORBIT_TUTOR_DEMO_OUT") ?? throw new InvalidOperationException("The output path is missing.");

var builder = WebApplication.CreateBuilder(args);
builder.AddOrbitAuthentication();   // refuses every database and server except the exact approved pair
builder.Services.AddOrbitAiIntegration(builder.Configuration);
await using var app = builder.Build();
await using var scope = app.Services.CreateAsyncScope();
var services = scope.ServiceProvider;
var db = services.GetRequiredService<OrbitIdentityContext>();
if (db.Database.GetDbConnection().Database != Database) throw new InvalidOperationException("Wrong database.");
if (await db.Database.CanConnectAsync()) throw new InvalidOperationException("The demo database already exists. Nothing was changed.");

// The password is checked before anything is created, so a weak one does not leave a half-made database.
var users = services.GetRequiredService<UserManager<OrbitUser>>();
var student = new OrbitUser { Id = Guid.NewGuid(), UserName = $"{prefix}-student@example.test", Email = $"{prefix}-student@example.test", EmailConfirmed = true, DisplayName = "Demo Student" };
foreach (var validator in users.PasswordValidators) Require(await validator.ValidateAsync(users, student, password));

Console.WriteLine("Creating the database. This can take a few minutes.");
await db.Database.MigrateAsync();
var roles = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
foreach (var role in new[] { "Admin", "School", "Teacher", "Student" })
    if (!await roles.RoleExistsAsync(role)) Require(await roles.CreateAsync(new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = role }));
Require(await users.CreateAsync(student, password));
Require(await users.AddToRoleAsync(student, "Student"));
db.Set<StudentRecord>().Add(new StudentRecord { Id = Guid.NewGuid(), UserId = student.Id, FullName = "Demo Student", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
// The approval record needs a reviewer. This account has no password, so nobody can sign in with it.
var reviewer = new OrbitUser { Id = Guid.NewGuid(), UserName = $"{prefix}-reviewer@example.test", Email = $"{prefix}-reviewer@example.test", EmailConfirmed = true, DisplayName = "Demo reviewer (no sign-in)" };
Require(await users.CreateAsync(reviewer));
Require(await users.AddToRoleAsync(reviewer, "Admin"));

// One edition per language, so an answer never mixes Arabic and English passages.
var now = DateTimeOffset.UtcNow;
AiCurriculumNode Node(Guid? parent, string kind, string code, string ar, string en)
{
    var node = new AiCurriculumNode { Id = Guid.NewGuid(), ParentId = parent, Kind = kind, Code = code, NameAr = ar, NameEn = en, IsActive = true, CreatedAt = now, UpdatedAt = now };
    db.Set<AiCurriculumNode>().Add(node);
    return node;
}
var country = Node(null, "Country", "DEMO", "تجربة المعلم الذكي", "Tutor trial");
var curriculum = Node(country.Id, "Curriculum", "synthetic", "محتوى أصلي للتجربة", "Original trial content");
(string Code, string Ar, string En)[] units = [("measurement", "القياس", "Measurement"), ("motion", "القوة والحركة", "Force and motion"), ("work", "الشغل والقدرة والآلات", "Work, power and machines")];
(string Unit, string Code, string Ar, string En)[] lessons =
[
    ("measurement", "units", "الكميات والوحدات", "Quantities and units"), ("measurement", "figures", "القياس والأرقام المعنوية", "Measurement and significant figures"),
    ("motion", "speed", "السرعة والتسارع", "Speed and acceleration"), ("motion", "newton-1", "القانون الأول لنيوتن والقصور الذاتي", "Newton's first law and inertia"),
    ("motion", "newton-2", "القانون الثاني لنيوتن", "Newton's second law"), ("motion", "newton-3", "القانون الثالث لنيوتن", "Newton's third law"),
    ("motion", "friction", "الوزن وقوة الاحتكاك", "Weight and friction"),
    ("work", "work", "الشغل", "Work"), ("work", "power", "القدرة", "Power"), ("work", "machines", "الآلات البسيطة", "Simple machines")
];
// A class is matched to one curriculum grade, so the teacher trial gives each language its own grade: Arabic 9, English 10.
string GradeOf(string language) => forTeacher && language == "en" ? "10" : "9";
var subjects = new Dictionary<string, (Guid Edition, Guid Subject)>();
foreach (var language in new[] { "ar", "en" })
{
    var edition = Node(curriculum.Id, "Edition", "demo-" + language, language == "ar" ? "النسخة العربية" : "النسخة الإنجليزية", language == "ar" ? "Arabic edition" : "English edition");
    var grade = GradeOf(language) == "9" ? Node(edition.Id, "Grade", "9", "الصف التاسع", "Grade 9") : Node(edition.Id, "Grade", "10", "الصف العاشر", "Grade 10");
    var subject = Node(grade.Id, "Subject", "physics", "الفيزياء", "Physics");
    foreach (var unit in units)
    {
        var unitNode = Node(subject.Id, "Unit", unit.Code, unit.Ar, unit.En);
        foreach (var lesson in lessons.Where(l => l.Unit == unit.Code)) Node(unitNode.Id, "Lesson", lesson.Code, lesson.Ar, lesson.En);
    }
    subjects[language] = (edition.Id, subject.Id);
}
foreach (var feature in await db.Set<AiFeatureSwitch>().Where(x => x.Feature == (forTeacher ? "TeacherLessonStudio" : "StudentLearning")).ToListAsync())
{ feature.IsEnabled = true; feature.UpdatedByUserId = reviewer.Id; feature.UpdatedAt = now; }
await db.SaveChangesAsync();

// The normal route of every source: ingestion, then an explicit approval of the version.
const string License = "Original text written for the ORBIT tutor trial on 2026-12-22. Not copied from a textbook. May be sent to the experimental hosted model.";
var actor = new AiPrincipal(reviewer.Id.ToString(), AiRole.PlatformAdmin);
foreach (var (language, place) in subjects)
{
    var id = "tutor-demo-physics-" + language;
    var text = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "content", $"physics-{language}.txt"));
    var result = await services.GetRequiredService<IngestionService>().IngestAsync(actor, new KnowledgeSource
    {
        Id = id, Title = language == "ar" ? "فيزياء تجريبية: نص أصلي" : "Trial physics: original text", Subject = "physics", GradeLevel = GradeOf(language), Language = language,
        Scope = SourceScope.Curriculum, CurriculumEditionId = place.Edition.ToString(), LicenseNote = License
    }, new MemoryStream(Encoding.UTF8.GetBytes(text.Replace("=== page ===", "\f"))), $"physics-{language}.txt");
    await db.Set<AiKnowledgeSource>().Where(x => x.Id == id).ExecuteUpdateAsync(set => set.SetProperty(x => x.CurriculumNodeId, place.Subject));
    var approved = await services.GetRequiredService<AiSourceAdminService>().ApproveVersionAsync(reviewer.Id, id, result.Version.Number, License, default, "Owned");
    if (!approved.Ok) throw new InvalidOperationException($"The source {id} could not be approved.");
    Console.WriteLine($"{id}: {result.ChunkCount} passages, {result.EmbeddedCount} with vectors. {string.Join(" ", result.Warnings)}");
}

var teacher = forTeacher ? await TeacherDemo.CreateAsync(db, users, student.Id, reviewer.Id, password) : null;
var hostedUser = teacher ?? student;
// Read by Start-TutorDemo.ps1 or Start-TeacherDemo.ps1: exactly this account may use the hosted model. The texts follow from their approval above. No password is written.
await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new { email = hostedUser.Email, testUserIds = new[] { hostedUser.Id } }, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"The {(forTeacher ? "teacher" : "tutor")} demo is ready.");

static void Require(IdentityResult result)
{
    if (!result.Succeeded) throw new InvalidOperationException(string.Join(" ", result.Errors.Select(error => error.Description)));
}
