using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Data;

// This destructive fixture is permitted only on its exact dedicated LocalDB instance and catalog.
const string database = OrbitAuthentication.Phase527TeacherAiDatabaseName;
const string instance = @"(localdb)\ORBIT_Phase527_TeacherAi_20261205";
if (Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") != "AreaMigrationTest" ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__Database") != database ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__SqlInstance") != instance ||
    Environment.GetEnvironmentVariable("Orbit__DevelopmentDatabase") is not null)
    throw new InvalidOperationException("The teacher UI fixture requires its exact isolated LocalDB catalog.");
var password = Environment.GetEnvironmentVariable("ORBIT_UI_PASSWORD") ?? throw new InvalidOperationException("Missing fixture password.");
var output = Environment.GetEnvironmentVariable("ORBIT_UI_FIXTURE_OUT") ?? throw new InvalidOperationException("Missing output path.");
await using (var connection = new SqlConnection($"Server={instance};Database=master;Integrated Security=true;TrustServerCertificate=true"))
{
    await connection.OpenAsync();
    await using var command = connection.CreateCommand();
    command.CommandText = "SELECT COUNT(*) FROM sys.databases WHERE database_id > 4 AND name <> @own";
    command.Parameters.AddWithValue("@own", database);
    if ((int)(await command.ExecuteScalarAsync())! != 0)
        throw new InvalidOperationException("The isolated SQL instance contains an unexpected database.");
}

var builder = WebApplication.CreateBuilder(args);
builder.AddOrbitAuthentication();
await using var app = builder.Build();
await using var scope = app.Services.CreateAsyncScope();
var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
if (db.Database.GetDbConnection().Database != database) throw new InvalidOperationException("Wrong catalog.");
await db.Database.EnsureDeletedAsync();
await db.Database.MigrateAsync();

var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
foreach (var role in new[] { "Teacher", "Admin" }) Require(await roles.CreateAsync(new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = role }));
var users = scope.ServiceProvider.GetRequiredService<UserManager<OrbitUser>>();
async Task<Guid> AddUser(string name, string role)
{
    var account = new OrbitUser { Id = Guid.NewGuid(), UserName = $"{name}@example.test", Email = $"{name}@example.test",
        EmailConfirmed = true, DisplayName = name };
    Require(await users.CreateAsync(account, password));
    Require(await users.AddToRoleAsync(account, role));
    return account.Id;
}
var admin = await AddUser("studio-admin", "Admin");
var schoolTeacher = await AddUser("studio-school-teacher", "Teacher");
var independentTeacher = await AddUser("studio-independent-teacher", "Teacher");
var otherTeacher = await AddUser("studio-other-teacher", "Teacher");
var schoolA = new School { Id = Guid.NewGuid(), Name = "Fictional School A", NormalizedName = "FICTIONAL SCHOOL A",
    Type = "Public", Location = "Amman", Contact = "fictional", Status = "Approved" };
var schoolB = new School { Id = Guid.NewGuid(), Name = "Fictional School B", NormalizedName = "FICTIONAL SCHOOL B",
    Type = "Public", Location = "Amman", Contact = "fictional", Status = "Approved" };
db.Set<School>().AddRange(schoolA, schoolB);
await db.SaveChangesAsync();
foreach (var (userId, school) in new[] { (schoolTeacher, schoolA), (otherTeacher, schoolB), (independentTeacher, (School?)null) })
{
    var teacher = new TeacherRecord { Id = Guid.NewGuid(), UserId = userId, FullName = "Fictional Teacher" };
    db.Set<TeacherRecord>().Add(teacher);
    if (school is not null) db.Set<SchoolTeacher>().Add(new SchoolTeacher { SchoolId = school.Id, TeacherId = teacher.Id, Status = "Active" });
}
await db.SaveChangesAsync();

var now = DateTimeOffset.UtcNow;
AiCurriculumNode Node(Guid? parent, string kind, string code, string ar, string en) => new()
{ Id = Guid.NewGuid(), ParentId = parent, Kind = kind, Code = code, NameAr = ar, NameEn = en,
    IsActive = true, CreatedAt = now, UpdatedAt = now };
var country = Node(null, "Country", "JO", "الأردن", "Jordan");
var curriculum = Node(country.Id, "Curriculum", "national", "المنهاج الوطني", "National curriculum");
var edition = Node(curriculum.Id, "Edition", "2026", "طبعة 2026", "Edition 2026");
var grade = Node(edition.Id, "Grade", "9", "الصف التاسع", "Grade 9");
var subject = Node(grade.Id, "Subject", "Physics", "الفيزياء", "Physics");
var unit = Node(subject.Id, "Unit", "motion", "الحركة", "Motion");
var lesson = Node(unit.Id, "Lesson", "force", "القوة والتسارع", "Force and acceleration");
db.Set<AiCurriculumNode>().AddRange(country, curriculum, edition, grade, subject, unit, lesson);
await db.SaveChangesAsync();

// Fictional, approved test source. Explicit authorization and version review evidence are required by the same schema as production.
const string sourceId = "phase527-fictional-physics";
db.Set<AiKnowledgeSource>().Add(new AiKnowledgeSource { Id = sourceId, Title = "Fictional Grade 9 Physics",
    Subject = "Physics", GradeLevel = "9", Language = "en", Scope = "Curriculum", Authorization = "Authorized",
    LicenseNote = "Synthetic verification text", CurriculumNodeId = subject.Id, CurriculumEditionId = edition.Id,
    CreatedAt = now, UpdatedAt = now });
db.Set<AiSourceVersion>().Add(new AiSourceVersion { SourceId = sourceId, Number = 1, ContentHash = new string('a', 64),
    IngestedAt = now, IsActive = true, PageCount = 1, ApprovalStatus = "Approved", UploadedByUserId = admin,
    ReviewedByUserId = admin, ReviewedAt = now, ReviewNote = "Synthetic verification approval" });
db.Set<AiKnowledgeChunk>().Add(new AiKnowledgeChunk { Id = "phase527-fictional-physics-1", SourceId = sourceId,
    Version = 1, Ordinal = 0, PageStart = 1, PageEnd = 1, Heading = "Newton's second law",
    Text = "Force equals mass times acceleration. Force is measured in newtons. A classroom activity compares acceleration when mass changes under the same force." });
foreach (var row in await db.Set<AiFeatureSwitch>().Where(x => x.Feature == "TeacherLessonStudio" || x.Feature == "Chatbot").ToListAsync())
{ row.IsEnabled = true; row.UpdatedByUserId = admin; row.UpdatedAt = now; }
await db.SaveChangesAsync();

Directory.CreateDirectory(Path.GetDirectoryName(output)!);
await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new { lesson = lesson.Id,
    schoolTeacher = "studio-school-teacher@example.test", independentTeacher = "studio-independent-teacher@example.test",
    otherTeacher = "studio-other-teacher@example.test" }));
Console.WriteLine("Phase 5.2.7 isolated teacher UI fixture created.");

static void Require(IdentityResult result)
{
    if (!result.Succeeded) throw new InvalidOperationException("Could not create a fictional fixture account.");
}
