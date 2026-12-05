using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Data;

// Phase 5.2.4 fixture: builds the dedicated, isolated catalog used to drive the School AI Workspace in a browser and over
// HTTPS. It refuses to run anywhere else, recreates ONLY that catalog from the real migration chain, and seeds two
// approved schools, a manager per school, one teacher, one student, a platform admin, a small curriculum tree and the
// switched-on "SchoolWorkspace" feature. Passwords come from the environment and are never printed or stored.
const string Database = OrbitAuthentication.Phase524SchoolAiDatabaseName;
const string Instance = @"(localdb)\ORBIT_Phase524_SchoolAi_20261205";
if (Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") != "AreaMigrationTest" ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__Database") != Database ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__SqlInstance") != Instance ||
    Environment.GetEnvironmentVariable("Orbit__DevelopmentDatabase") is not null)
    throw new InvalidOperationException("This fixture permits only the isolated Phase 5.2.4 School AI catalog.");
var password = Environment.GetEnvironmentVariable("ORBIT_UI_PASSWORD") ?? throw new InvalidOperationException("Missing fixture password.");
var output = Environment.GetEnvironmentVariable("ORBIT_UI_FIXTURE_OUT") ?? throw new InvalidOperationException("Missing output path.");

var builder = WebApplication.CreateBuilder(args);
builder.AddOrbitAuthentication();   // applies the exact database guard
await using var app = builder.Build();
await using var scope = app.Services.CreateAsyncScope();
var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
if (db.Database.GetDbConnection().Database != Database) throw new InvalidOperationException("Wrong catalog.");
await db.Database.EnsureDeletedAsync();
await db.Database.MigrateAsync();

var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
foreach (var role in new[] { "Admin", "School", "Teacher", "Student" })
    Require(await roles.CreateAsync(new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = role }));

var users = scope.ServiceProvider.GetRequiredService<UserManager<OrbitUser>>();
async Task<Guid> AddUser(string name, string role)
{
    var user = new OrbitUser { Id = Guid.NewGuid(), UserName = $"{name}@example.test", Email = $"{name}@example.test", EmailConfirmed = true, DisplayName = name };
    Require(await users.CreateAsync(user, password));
    Require(await users.AddToRoleAsync(user, role));
    return user.Id;
}
var admin = await AddUser("platform-admin", "Admin");
var managerA = await AddUser("manager-a", "School");
var managerB = await AddUser("manager-b", "School");
var teacherA = await AddUser("teacher-a", "Teacher");
var studentA = await AddUser("student-a", "Student");
var studentB = await AddUser("student-b", "Student");   // Phase 5.2.5: a student of the OTHER school

var schoolA = Guid.NewGuid();
var schoolB = Guid.NewGuid();
School NewSchool(Guid id, string name) => new() { Id = id, Name = name, NormalizedName = name.ToUpperInvariant(), Type = "Public", Location = "Amman", Contact = "contact", Status = "Approved" };
db.Set<School>().AddRange(NewSchool(schoolA, "Orbit Test School A"), NewSchool(schoolB, "Orbit Test School B"));
await db.SaveChangesAsync();

SchoolMembership Manager(Guid user, Guid school) => new() { SchoolId = school, UserId = user, MembershipRole = "Manager", Status = "Active", JoinedAt = DateTime.UtcNow };
db.Set<SchoolMembership>().AddRange(Manager(managerA, schoolA), Manager(managerB, schoolB));
var teacher = new TeacherRecord { Id = Guid.NewGuid(), UserId = teacherA, FullName = "Teacher A" };
var student = new StudentRecord { Id = Guid.NewGuid(), UserId = studentA, FullName = "Student A" };
db.Set<TeacherRecord>().Add(teacher);
db.Set<StudentRecord>().Add(student);
var otherStudent = new StudentRecord { Id = Guid.NewGuid(), UserId = studentB, FullName = "Student B" };
db.Set<StudentRecord>().Add(otherStudent);
db.Set<SchoolTeacher>().Add(new SchoolTeacher { SchoolId = schoolA, TeacherId = teacher.Id, Status = "Active" });
db.Set<SchoolStudent>().Add(new SchoolStudent { SchoolId = schoolA, StudentId = student.Id, StudentCode = "S0001", NormalizedCode = "S0001", Status = "Enrolled" });
db.Set<SchoolStudent>().Add(new SchoolStudent { SchoolId = schoolB, StudentId = otherStudent.Id, StudentCode = "S0002", NormalizedCode = "S0002", Status = "Enrolled" });
await db.SaveChangesAsync();

// A small curriculum: Jordan > National > Edition 2026 > Grade 9 > Physics > Unit 1, and a second edition (2027).
var now = DateTimeOffset.UtcNow;
AiCurriculumNode Node(Guid? parent, string kind, string code, string ar, string en) => new()
{ Id = Guid.NewGuid(), ParentId = parent, Kind = kind, Code = code, NameAr = ar, NameEn = en, IsActive = true, CreatedAt = now, UpdatedAt = now };
var country = Node(null, "Country", "JO", "الأردن", "Jordan");
var curriculum = Node(country.Id, "Curriculum", "national", "المنهاج الوطني", "National curriculum");
var edition1 = Node(curriculum.Id, "Edition", "2026", "طبعة 2026", "Edition 2026");
var grade1 = Node(edition1.Id, "Grade", "9", "الصف التاسع", "Grade 9");
var physics1 = Node(grade1.Id, "Subject", "Physics", "الفيزياء", "Physics");
var unit1 = Node(physics1.Id, "Unit", "unit-1", "الوحدة الأولى: القياس", "Unit 1: Measurement");
var edition2 = Node(curriculum.Id, "Edition", "2027", "طبعة 2027", "Edition 2027");
var grade2 = Node(edition2.Id, "Grade", "9", "الصف التاسع", "Grade 9");
var physics2 = Node(grade2.Id, "Subject", "Physics", "الفيزياء", "Physics");
db.Set<AiCurriculumNode>().AddRange(country, curriculum, edition1, grade1, physics1, unit1, edition2, grade2, physics2);
await db.SaveChangesAsync();

// The feature starts OFF everywhere; this catalog switches the school workspace on (the master switch is set in the web host's environment).
// Phase 5.2.5 also switches the Chatbot feature on in this catalog.
foreach (var feature in await db.Set<AiFeatureSwitch>().Where(x => x.Feature == "SchoolWorkspace" || x.Feature == "Chatbot").ToListAsync())
{
    feature.IsEnabled = true;
    feature.UpdatedByUserId = admin;
    feature.UpdatedAt = now;
}
await db.SaveChangesAsync();

File.WriteAllText(output, JsonSerializer.Serialize(new
{
    schoolA, schoolB, physics1 = physics1.Id, unit1 = unit1.Id, physics2 = physics2.Id, edition1 = edition1.Id, edition2 = edition2.Id,
    managerA = "manager-a@example.test", managerB = "manager-b@example.test", teacherA = "teacher-a@example.test",
    studentA = "student-a@example.test", studentB = "student-b@example.test", admin = "platform-admin@example.test"
}));
Console.WriteLine("Phase 5.2.4 UI fixture created.");

static void Require(IdentityResult result)
{
    if (!result.Succeeded) throw new InvalidOperationException(string.Join(", ", result.Errors.Select(error => error.Description)));
}
