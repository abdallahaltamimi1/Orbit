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
foreach (var role in new[] { "Teacher", "Admin", "Student" }) Require(await roles.CreateAsync(new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = role }));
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
// Stage 3 (sharing): a student placed in the teacher's class 9A, and a student who is in no class.
var classStudent = await AddUser("studio-class-student", "Student");
var outsideStudent = await AddUser("studio-outside-student", "Student");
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
    IngestedAt = now, IsActive = true, PageCount = 6, ApprovalStatus = "Approved", UploadedByUserId = admin,
    ReviewedByUserId = admin, ReviewedAt = now, ReviewNote = "Synthetic verification approval" });
// Several short passages, not one, so a real-model Prepare generation (11 grounded sections) has enough genuine
// source material for each stage instead of having to invent content past what one paragraph supports.
db.Set<AiKnowledgeChunk>().AddRange(
    new AiKnowledgeChunk { Id = "phase527-fictional-physics-1", SourceId = sourceId, Version = 1, Ordinal = 0,
        PageStart = 1, PageEnd = 1, Heading = "Newton's second law",
        Text = "Newton's second law states that force equals mass times acceleration, written F = m a. Force is measured in newtons, mass in kilograms, and acceleration in metres per second squared. A bigger force on the same mass produces a bigger acceleration, and the same force on a bigger mass produces a smaller acceleration." },
    new AiKnowledgeChunk { Id = "phase527-fictional-physics-2", SourceId = sourceId, Version = 1, Ordinal = 1,
        PageStart = 2, PageEnd = 2, Heading = "Everyday hook: pushing a trolley",
        Text = "Pushing an empty shopping trolley and a full shopping trolley with the same push shows the law directly: the empty trolley speeds up faster. Students can predict which trolley accelerates more before the push, then discuss why the result matched or surprised them." },
    new AiKnowledgeChunk { Id = "phase527-fictional-physics-3", SourceId = sourceId, Version = 1, Ordinal = 2,
        PageStart = 3, PageEnd = 3, Heading = "Worked example",
        Text = "A toy car of mass 2 kilograms is pushed with a force of 6 newtons. Its acceleration is 6 newtons divided by 2 kilograms, which equals 3 metres per second squared. Doubling the mass to 4 kilograms with the same 6 newton push halves the acceleration to 1.5 metres per second squared." },
    new AiKnowledgeChunk { Id = "phase527-fictional-physics-4", SourceId = sourceId, Version = 1, Ordinal = 3,
        PageStart = 4, PageEnd = 4, Heading = "Classroom activity: mass and acceleration",
        Text = "In groups, students release toy cars of different masses down the same ramp and time how long each takes to reach the bottom, then compare the timings to the mass of each car. The activity lets students compare acceleration when mass changes under the same force, the ramp's gravity, and record their results in a table." },
    new AiKnowledgeChunk { Id = "phase527-fictional-physics-5", SourceId = sourceId, Version = 1, Ordinal = 4,
        PageStart = 5, PageEnd = 5, Heading = "Common misconception",
        Text = "A common misconception is that a moving object needs a constant force just to keep moving at a steady speed. In fact a constant force changes speed (it causes acceleration); an object moving at a steady speed in a straight line has a zero net force acting on it." },
    new AiKnowledgeChunk { Id = "phase527-fictional-physics-6", SourceId = sourceId, Version = 1, Ordinal = 5,
        PageStart = 6, PageEnd = 6, Heading = "Closing check and self-reflection prompts",
        Text = "To close the lesson, ask students to calculate the acceleration of a 5 kilogram object pushed with a 10 newton force, and to explain in their own words why a heavier object accelerates less under the same force. Teachers can reflect afterward on whether students could link force, mass and acceleration confidently or still confused the three quantities." });
foreach (var row in await db.Set<AiFeatureSwitch>().Where(x => x.Feature == "TeacherLessonStudio" || x.Feature == "Chatbot" || x.Feature == "StudentLearning").ToListAsync())
{ row.IsEnabled = true; row.UpdatedByUserId = admin; row.UpdatedAt = now; }
await db.SaveChangesAsync();

// Richer context for a full manual Teacher Studio walkthrough (assignment -> timetable -> delivery -> attendance):
// a real section, a real teaching assignment for studio-school-teacher, a published timetable slot, and one real
// attendance record for a fictional student in that section. Nothing here is attendance/delivery data itself -
// the attendance Classification and the lesson's real DeliveredAt are only ever produced by the app's own code
// (MonitoringRecord here is the "session already recorded" precondition ResolveAttendanceAsync requires, not a
// faked result), and DeliveredAt is left unset for the tester to set live by clicking "Mark as delivered".
var catalogSubject = new SubjectCatalogEntry
{ Id = Guid.NewGuid(), Code = "physics", NormalizedCode = "PHYSICS", NameEn = "Physics", NameAr = "الفيزياء", IsActive = true };
db.Set<SubjectCatalogEntry>().Add(catalogSubject);
var academicYear = new AcademicYear
{ Id = Guid.NewGuid(), SchoolId = schoolA.Id, Name = "2026", NormalizedName = "2026",
    StartDate = DateOnly.FromDateTime(now.UtcDateTime).AddMonths(-3), EndDate = DateOnly.FromDateTime(now.UtcDateTime).AddMonths(9),
    Status = "Active", ActivatedAt = now.UtcDateTime, CreatedAt = now.UtcDateTime, UpdatedAt = now.UtcDateTime };
var grade9 = new Grade
{ Id = Guid.NewGuid(), SchoolId = schoolA.Id, Name = "Grade 9", NormalizedName = "GRADE 9", NumericLevel = 9,
    Status = "Active", CreatedAt = now.UtcDateTime, UpdatedAt = now.UtcDateTime };
db.Set<AcademicYear>().AddRange(academicYear);
db.Set<Grade>().Add(grade9);
await db.SaveChangesAsync();

var section9A = new Section
{ Id = Guid.NewGuid(), SchoolId = schoolA.Id, AcademicYearId = academicYear.Id, GradeId = grade9.Id,
    Name = "9A", NormalizedName = "9A", Status = "Active", CreatedAt = now.UtcDateTime, UpdatedAt = now.UtcDateTime };
var physicsSubject = new SchoolSubject
{ Id = Guid.NewGuid(), SchoolId = schoolA.Id, CatalogSubjectId = catalogSubject.Id, Name = "Physics", NameAr = "الفيزياء",
    NameEn = "Physics", NormalizedName = "PHYSICS", Status = "Active", CreatedAt = now.UtcDateTime, UpdatedAt = now.UtcDateTime };
db.Set<Section>().Add(section9A);
db.Set<SchoolSubject>().Add(physicsSubject);
await db.SaveChangesAsync();

var schoolTeacherLink = await db.Set<SchoolTeacher>().SingleAsync(x => x.SchoolId == schoolA.Id);
var assignment = new TeachingAssignment
{ Id = Guid.NewGuid(), SchoolId = schoolA.Id, AcademicYearId = academicYear.Id, SectionId = section9A.Id,
    SubjectId = physicsSubject.Id, SchoolTeacherId = schoolTeacherLink.Id, Status = "Active",
    CreatedAt = now.UtcDateTime, UpdatedAt = now.UtcDateTime };
db.Set<TeachingAssignment>().Add(assignment);
await db.SaveChangesAsync();

var revision = new TimetableRevision
{ Id = Guid.NewGuid(), SchoolId = schoolA.Id, AcademicYearId = academicYear.Id, SectionId = section9A.Id,
    SavedById = admin, SavedAt = now.UtcDateTime, Published = true, Current = true };
db.Set<TimetableRevision>().Add(revision);
await db.SaveChangesAsync();
var cell = new TimetableCell
{ Id = Guid.NewGuid(), SchoolId = schoolA.Id, AcademicYearId = academicYear.Id, SectionId = section9A.Id,
    RevisionId = revision.Id, AssignmentId = assignment.Id, SubjectId = physicsSubject.Id, SchoolTeacherId = schoolTeacherLink.Id,
    DayNumber = 2, PeriodNumber = 3, SubjectName = "Physics", TeacherName = "Fictional Teacher" };
db.Set<TimetableCell>().Add(cell);
await db.SaveChangesAsync();

var studentRecord = new StudentRecord
{ Id = Guid.NewGuid(), UserId = classStudent, FullName = "Fictional Student", CreatedAt = now.UtcDateTime, UpdatedAt = now.UtcDateTime };
db.Set<StudentRecord>().Add(studentRecord);
await db.SaveChangesAsync();
var schoolStudent = new SchoolStudent
{ Id = Guid.NewGuid(), SchoolId = schoolA.Id, StudentId = studentRecord.Id, StudentCode = "S-0001", NormalizedCode = "S-0001",
    Status = "Enrolled", CreatedAt = now.UtcDateTime, UpdatedAt = now.UtcDateTime };
db.Set<SchoolStudent>().Add(schoolStudent);
await db.SaveChangesAsync();
var enrollment = new StudentEnrollment
{ Id = Guid.NewGuid(), SchoolId = schoolA.Id, AcademicYearId = academicYear.Id, SchoolStudentId = schoolStudent.Id,
    StudentId = studentRecord.Id, Status = "Enrolled", EnrolledAt = now.UtcDateTime, CreatedAt = now.UtcDateTime, UpdatedAt = now.UtcDateTime };
db.Set<StudentEnrollment>().Add(enrollment);
await db.SaveChangesAsync();
var placement = new EnrollmentPlacement
{ Id = Guid.NewGuid(), SchoolId = schoolA.Id, AcademicYearId = academicYear.Id, EnrollmentId = enrollment.Id,
    SectionId = section9A.Id, EffectiveFrom = now.UtcDateTime.AddDays(-30), GradeNameSnapshot = grade9.Name,
    SectionNameSnapshot = section9A.Name, ActorId = admin, CreatedAt = now.UtcDateTime };
db.Set<EnrollmentPlacement>().Add(placement);
await db.SaveChangesAsync();
// Dated "now" (not a fixed past date): ResolveAttendanceAsync matches this record's CreatedAt against the
// draft's real DeliveredAt by calendar day, which the tester sets live during the walkthrough, today.
var attendance = new MonitoringRecord
{ Id = Guid.NewGuid(), SchoolId = schoolA.Id, AcademicYearId = academicYear.Id, EnrollmentId = enrollment.Id,
    PlacementId = placement.Id, SectionId = section9A.Id, SubjectId = physicsSubject.Id, CreatedById = admin,
    Kind = "Attendance", Classification = "Present", Notes = "", CreatedAt = now, UpdatedAt = now };
db.Set<MonitoringRecord>().Add(attendance);
await db.SaveChangesAsync();

// The teacher's own class channel for 9A (physics), the place a reviewed AI lesson is shared to and assignments are published in.
db.Set<StudentRecord>().Add(new StudentRecord { Id = Guid.NewGuid(), UserId = outsideStudent, FullName = "Fictional Outside Student",
    CreatedAt = now.UtcDateTime, UpdatedAt = now.UtcDateTime });
var classChannel = new EducationalChannel
{ Id = Guid.NewGuid(), SchoolId = schoolA.Id, AcademicYearId = academicYear.Id, SubjectId = physicsSubject.Id, OwnerUserId = schoolTeacher,
    Kind = "School", NameEn = "Physics 9A", NameAr = "فيزياء ٩أ", IsPrivate = true, Status = "Active",
    SchoolTargetKey = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Guid.NewGuid().ToString()))),
    CreatedAt = now.UtcDateTime, UpdatedAt = now.UtcDateTime };
db.Set<EducationalChannel>().Add(classChannel);
await db.SaveChangesAsync();
db.Set<ChannelSection>().Add(new ChannelSection { ChannelId = classChannel.Id, SchoolId = schoolA.Id, AcademicYearId = academicYear.Id,
    SectionId = section9A.Id, SubjectId = physicsSubject.Id });
await db.SaveChangesAsync();

Directory.CreateDirectory(Path.GetDirectoryName(output)!);
await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new { lesson = lesson.Id,
    schoolTeacher = "studio-school-teacher@example.test", independentTeacher = "studio-independent-teacher@example.test",
    otherTeacher = "studio-other-teacher@example.test", assignmentId = assignment.Id, sectionId = section9A.Id,
    academicYearId = academicYear.Id, subjectId = physicsSubject.Id, channelId = classChannel.Id,
    classStudent = "studio-class-student@example.test", outsideStudent = "studio-outside-student@example.test" }));
Console.WriteLine("Phase 5.2.7 isolated teacher UI fixture created.");

static void Require(IdentityResult result)
{
    if (!result.Succeeded) throw new InvalidOperationException("Could not create a fictional fixture account.");
}
