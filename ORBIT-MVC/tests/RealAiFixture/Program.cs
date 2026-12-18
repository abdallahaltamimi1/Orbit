using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Data;

// Task B Phase 3 fixture: builds a new, dedicated catalog used to verify ORBIT AI with the REAL local model (Ollama).
// It refuses to run anywhere else, never overwrites an existing catalog, and seeds fictional accounts
// (a platform admin, two schools with a manager each, teachers, students - including an independent teacher and student with
// no school), a Grade 9 Physics curriculum tree for two editions, and switches the four AI features on in this catalog.
// Passwords come from the environment and are never printed or stored. No book or other source is loaded here: the pilot
// book is uploaded afterwards through the real Admin workflow (see tests/real-ai/).
const string Database = OrbitAuthentication.TaskBPhase3RealAiDatabaseName;
const string Instance = @"(localdb)\ORBIT_TaskB_Phase3_RealAi_20261214";
if (Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") != "AreaMigrationTest" ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__Database") != Database ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__SqlInstance") != Instance ||
    Environment.GetEnvironmentVariable("Orbit__DevelopmentDatabase") is not null)
    throw new InvalidOperationException("This fixture permits only the isolated Task B Phase 3 real-model catalog.");
var password = Environment.GetEnvironmentVariable("ORBIT_UI_PASSWORD") ?? throw new InvalidOperationException("Missing fixture password.");
var output = Environment.GetEnvironmentVariable("ORBIT_UI_FIXTURE_OUT") ?? throw new InvalidOperationException("Missing output path.");

var builder = WebApplication.CreateBuilder(args);
builder.AddOrbitAuthentication();   // applies the exact database guard
await using var app = builder.Build();
await using var scope = app.Services.CreateAsyncScope();
var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
if (db.Database.GetDbConnection().Database != Database) throw new InvalidOperationException("Wrong catalog.");
if (await db.Database.CanConnectAsync())
    throw new InvalidOperationException("The Phase 3 catalog already exists; the fixture will not overwrite it.");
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
var teacherB = await AddUser("teacher-b", "Teacher");
var teacherIndependent = await AddUser("teacher-independent", "Teacher");
var studentA = await AddUser("student-a", "Student");
var studentA2 = await AddUser("student-a2", "Student");
var studentB = await AddUser("student-b", "Student");
var studentIndependent = await AddUser("student-independent", "Student");

School NewSchool(string name) => new() { Id = Guid.NewGuid(), Name = name, NormalizedName = name.ToUpperInvariant(), Type = "Public", Location = "Amman", Contact = "contact", Status = "Approved" };
var schoolA = NewSchool("Fictional Orbit School A");
var schoolB = NewSchool("Fictional Orbit School B");
db.Set<School>().AddRange(schoolA, schoolB);
await db.SaveChangesAsync();
SchoolMembership Manager(Guid user, Guid school) => new() { SchoolId = school, UserId = user, MembershipRole = "Manager", Status = "Active", JoinedAt = DateTime.UtcNow };
db.Set<SchoolMembership>().AddRange(Manager(managerA, schoolA.Id), Manager(managerB, schoolB.Id));

TeacherRecord NewTeacher(Guid userId, string name, School? school)
{
    var teacher = new TeacherRecord { Id = Guid.NewGuid(), UserId = userId, FullName = name };
    db.Set<TeacherRecord>().Add(teacher);
    if (school is not null) db.Set<SchoolTeacher>().Add(new SchoolTeacher { SchoolId = school.Id, TeacherId = teacher.Id, Status = "Active" });
    return teacher;
}
NewTeacher(teacherA, "Teacher A", schoolA);
NewTeacher(teacherB, "Teacher B", schoolB);
NewTeacher(teacherIndependent, "Independent Teacher", null);
var code = 1;
void NewStudent(Guid userId, string name, School? school)
{
    var student = new StudentRecord { Id = Guid.NewGuid(), UserId = userId, FullName = name };
    db.Set<StudentRecord>().Add(student);
    if (school is null) return;
    var studentCode = $"S{code++:0000}";
    db.Set<SchoolStudent>().Add(new SchoolStudent { SchoolId = school.Id, StudentId = student.Id, StudentCode = studentCode, NormalizedCode = studentCode, Status = "Enrolled" });
}
NewStudent(studentA, "Student A", schoolA);
NewStudent(studentA2, "Student A2", schoolA);
NewStudent(studentB, "Student B", schoolB);
NewStudent(studentIndependent, "Independent Student", null);
await db.SaveChangesAsync();

// Curriculum: Jordan > National > Edition 2026 > Grade 9 > Physics > three units, each with the lessons of the pilot book.
// A second edition (2027) with an empty Physics subject exists so that edition mixing can be tested.
var now = DateTimeOffset.UtcNow;
AiCurriculumNode Node(Guid? parent, string kind, string code, string ar, string en) => new()
{ Id = Guid.NewGuid(), ParentId = parent, Kind = kind, Code = code, NameAr = ar, NameEn = en, IsActive = true, CreatedAt = now, UpdatedAt = now };
var country = Node(null, "Country", "JO", "الأردن", "Jordan");
var curriculum = Node(country.Id, "Curriculum", "national", "المنهاج الوطني", "National curriculum");
var edition1 = Node(curriculum.Id, "Edition", "2026", "طبعة 2026", "Edition 2026");
var grade1 = Node(edition1.Id, "Grade", "9", "الصف التاسع", "Grade 9");
var physics1 = Node(grade1.Id, "Subject", "Physics", "الفيزياء", "Physics");
var unit1 = Node(physics1.Id, "Unit", "unit-1", "الوحدة الأولى: القياس", "Unit 1: Measurement");
var unit2 = Node(physics1.Id, "Unit", "unit-2", "الوحدة الثانية: القوة والحركة", "Unit 2: Force and motion");
var unit3 = Node(physics1.Id, "Unit", "unit-3", "الوحدة الثالثة: الشغل والقدرة والآلات", "Unit 3: Work, power and machines");
var lessonSi = Node(unit1.Id, "Lesson", "si-units", "النظام الدولي للوحدات", "International System of Units");
var lessonSigFig = Node(unit1.Id, "Lesson", "sig-figs", "القياس والأرقام المعنوية", "Measurement and significant figures");
var lessonNewton = Node(unit2.Id, "Lesson", "newton", "قوانين نيوتن في الحركة", "Newton's laws of motion");
var lessonForces = Node(unit2.Id, "Lesson", "forces", "تطبيقات على القوى", "Applications of forces");
var lessonWork = Node(unit3.Id, "Lesson", "work-power", "الشغل والقدرة", "Work and power");
var lessonMachines = Node(unit3.Id, "Lesson", "machines", "الآلات البسيطة", "Simple machines");
var edition2 = Node(curriculum.Id, "Edition", "2027", "طبعة 2027", "Edition 2027");
var grade2 = Node(edition2.Id, "Grade", "9", "الصف التاسع", "Grade 9");
var physics2 = Node(grade2.Id, "Subject", "Physics", "الفيزياء", "Physics");
var unit2027 = Node(physics2.Id, "Unit", "unit-1", "الوحدة الأولى (2027)", "Unit 1 (2027)");
db.Set<AiCurriculumNode>().AddRange(country, curriculum, edition1, grade1, physics1, unit1, unit2, unit3, lessonSi, lessonSigFig,
    lessonNewton, lessonForces, lessonWork, lessonMachines, edition2, grade2, physics2, unit2027);
await db.SaveChangesAsync();

// The four AI features start OFF everywhere; this catalog switches them on (the master switch is set in the web host's environment).
foreach (var feature in await db.Set<AiFeatureSwitch>().ToListAsync())
{
    feature.IsEnabled = true;
    feature.UpdatedByUserId = admin;
    feature.UpdatedAt = now;
}
await db.SaveChangesAsync();

Directory.CreateDirectory(Path.GetDirectoryName(output)!);
File.WriteAllText(output, JsonSerializer.Serialize(new
{
    schoolA = schoolA.Id, schoolB = schoolB.Id,
    physics1 = physics1.Id, physics2 = physics2.Id, edition1 = edition1.Id, edition2 = edition2.Id,
    unit1 = unit1.Id, unit2 = unit2.Id, unit3 = unit3.Id, unit2027 = unit2027.Id,
    lessons = new { si = lessonSi.Id, sigFigs = lessonSigFig.Id, newton = lessonNewton.Id, forces = lessonForces.Id, work = lessonWork.Id, machines = lessonMachines.Id },
    admin = "platform-admin@example.test", managerA = "manager-a@example.test", managerB = "manager-b@example.test",
    teacherA = "teacher-a@example.test", teacherB = "teacher-b@example.test", teacherIndependent = "teacher-independent@example.test",
    studentA = "student-a@example.test", studentA2 = "student-a2@example.test", studentB = "student-b@example.test",
    studentIndependent = "student-independent@example.test"
}));
Console.WriteLine("Task B Phase 3 real-model fixture created.");

static void Require(IdentityResult result)
{
    if (!result.Succeeded) throw new InvalidOperationException(string.Join(", ", result.Errors.Select(error => error.Description)));
}
