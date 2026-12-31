using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Data;

// Disposable, authenticated fixture for the lesson-preparation export acceptance suite.
// It owns ONE catalog on ONE dedicated LocalDB instance and refuses to touch anything else. Every check below runs
// BEFORE the first create/delete; nothing here can reach ORBIT_Development, the Phase 5.2.7 UI fixture catalog or any shared database.
const string database = "ORBIT_LessonPrepAcceptance_20261217";
const string instance = @"(localdb)\ORBIT_LessonPrepAcceptance_20261217";

// Guard 1: the name hard-coded here must be the exact name the application's own allow-list accepts (one source of truth).
if (!string.Equals(database, OrbitAuthentication.LessonPrepAcceptanceDatabaseName, StringComparison.Ordinal))
    throw new InvalidOperationException("Fixture catalog name does not match the application's allow-list entry.");
// Guard 2: never a known shared or other-fixture catalog, whatever the constants say.
foreach (var forbidden in new[] { OrbitAuthentication.DevelopmentDatabaseName, OrbitAuthentication.Phase527TeacherAiDatabaseName,
             OrbitAuthentication.AreaMigrationTestDatabaseName, OrbitAuthentication.FinalVerificationDatabaseName })
    if (string.Equals(database, forbidden, StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("Refusing a shared or foreign catalog.");
// Guard 3: the process must be pointed at exactly this catalog and instance, in the isolated environment, with no Development selector.
if (Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") != "AreaMigrationTest" ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__Database") != database ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__SqlInstance") != instance ||
    Environment.GetEnvironmentVariable("Orbit__DevelopmentDatabase") is not null)
    throw new InvalidOperationException("The acceptance fixture requires its exact isolated LocalDB catalog.");
var password = Environment.GetEnvironmentVariable("ORBIT_UI_PASSWORD") ?? throw new InvalidOperationException("Missing fixture password.");
var output = Environment.GetEnvironmentVariable("ORBIT_UI_FIXTURE_OUT") ?? throw new InvalidOperationException("Missing output path.");
// Guard 4: the dedicated instance may hold no database other than this one.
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
// Guard 5: the context the application built resolves to exactly this server and catalog.
var target = new SqlConnectionStringBuilder(db.Database.GetConnectionString());
if (!string.Equals(target.InitialCatalog, database, StringComparison.Ordinal) ||
    !string.Equals(target.DataSource, instance, StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("Wrong catalog.");
// Guard 6: if the catalog already exists, the live connection must report it as DB_NAME() before it is dropped.
if (await db.Database.CanConnectAsync())
{
    var live = await db.Database.SqlQueryRaw<string>("SELECT DB_NAME() AS [Value]").SingleAsync();
    if (!string.Equals(live, database, StringComparison.Ordinal)) throw new InvalidOperationException("Live DB_NAME() mismatch.");
}
Console.WriteLine($"Isolation guard passed: {instance} / {database}");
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
var admin = await AddUser("lp-admin", "Admin");
var teacherA = await AddUser("lp-teacher-a", "Teacher");
var teacherB = await AddUser("lp-teacher-b", "Teacher");
var school = new School { Id = Guid.NewGuid(), Name = "Synthetic Acceptance School", NormalizedName = "SYNTHETIC ACCEPTANCE SCHOOL",
    Type = "Public", Location = "Amman", Contact = "synthetic", Status = "Approved" };
db.Set<School>().Add(school);
await db.SaveChangesAsync();
var links = new Dictionary<Guid, SchoolTeacher>();
foreach (var (userId, name) in new[] { (teacherA, "Synthetic Teacher A"), (teacherB, "Synthetic Teacher B") })
{
    var teacher = new TeacherRecord { Id = Guid.NewGuid(), UserId = userId, FullName = name };
    db.Set<TeacherRecord>().Add(teacher);
    var link = new SchoolTeacher { SchoolId = school.Id, TeacherId = teacher.Id, Status = "Active" };
    db.Set<SchoolTeacher>().Add(link);
    links[userId] = link;
}
await db.SaveChangesAsync();

var now = DateTimeOffset.UtcNow;
AiCurriculumNode Node(Guid? parent, string kind, string code, string ar, string en) => new()
{ Id = Guid.NewGuid(), ParentId = parent, Kind = kind, Code = code, NameAr = ar, NameEn = en, IsActive = true, CreatedAt = now, UpdatedAt = now };
var country = Node(null, "Country", "JO", "الأردن", "Jordan");
var curriculum = Node(country.Id, "Curriculum", "national", "المنهاج الوطني", "National curriculum");
var edition = Node(curriculum.Id, "Edition", "2026", "طبعة 2026", "Edition 2026");
var grade = Node(edition.Id, "Grade", "9", "الصف التاسع", "Grade 9");
var subject = Node(grade.Id, "Subject", "Physics", "الفيزياء", "Physics");
var unit = Node(subject.Id, "Unit", "motion", "الحركة", "Motion");
var lesson = Node(unit.Id, "Lesson", "force", "القوة والتسارع", "Force and acceleration");
db.Set<AiCurriculumNode>().AddRange(country, curriculum, edition, grade, subject, unit, lesson);
await db.SaveChangesAsync();

// Synthetic, approved sources: one English and one Arabic, so both languages can be generated through the real route.
void AddSource(string id, string title, string language, params (string Heading, string Text)[] chunks)
{
    db.Set<AiKnowledgeSource>().Add(new AiKnowledgeSource { Id = id, Title = title, Subject = "Physics", GradeLevel = "9",
        Language = language, Scope = "Curriculum", Authorization = "Authorized", LicenseNote = "Synthetic verification text",
        CurriculumNodeId = subject.Id, CurriculumEditionId = edition.Id, CreatedAt = now, UpdatedAt = now });
    db.Set<AiSourceVersion>().Add(new AiSourceVersion { SourceId = id, Number = 1, ContentHash = new string(language == "ar" ? 'b' : 'a', 64),
        IngestedAt = now, IsActive = true, PageCount = chunks.Length, ApprovalStatus = "Approved", UploadedByUserId = admin,
        ReviewedByUserId = admin, ReviewedAt = now, ReviewNote = "Synthetic verification approval" });
    for (var i = 0; i < chunks.Length; i++)
        db.Set<AiKnowledgeChunk>().Add(new AiKnowledgeChunk { Id = $"{id}-{i + 1}", SourceId = id, Version = 1, Ordinal = i,
            PageStart = i + 1, PageEnd = i + 1, Heading = chunks[i].Heading, Text = chunks[i].Text });
}
AddSource("lp-acceptance-physics-en", "Synthetic Grade 9 Physics", "en",
    ("Newton's second law", "Newton's second law states that force equals mass times acceleration, written F = m a. Force is measured in newtons, mass in kilograms, and acceleration in metres per second squared. A bigger force on the same mass produces a bigger acceleration."),
    ("Worked example", "A toy car of mass 2 kilograms is pushed with a force of 6 newtons. Its acceleration is 6 newtons divided by 2 kilograms, which equals 3 metres per second squared."),
    ("Common misconception", "A common misconception is that a moving object needs a constant force just to keep moving at a steady speed. In fact a constant force causes acceleration."));
AddSource("lp-acceptance-physics-ar", "فيزياء الصف التاسع (نص تجريبي)", "ar",
    ("القوة والتسارع", "ينص قانون نيوتن الثاني على أن القوة والتسارع مرتبطان: القوة تساوي الكتلة مضروبة في التسارع، أي F = m a. تقاس القوة بوحدة النيوتن، والكتلة بالكيلوغرام، والتسارع بالمتر لكل ثانية تربيع. كلما زادت القوة المؤثرة في الكتلة نفسها زاد التسارع."),
    ("مثال محلول على القوة والتسارع", "تُدفع سيارة لعبة كتلتها 2 kg بقوة مقدارها 6 N، فيكون تسارعها 3 m/s². وإذا تضاعفت الكتلة مع بقاء القوة نفسها قلّ التسارع إلى النصف."));
foreach (var row in await db.Set<AiFeatureSwitch>().Where(x => x.Feature == "TeacherLessonStudio" || x.Feature == "Chatbot").ToListAsync())
{ row.IsEnabled = true; row.UpdatedByUserId = admin; row.UpdatedAt = now; }
await db.SaveChangesAsync();

// School structure: two sections, one teaching assignment per teacher, so each teacher can prepare only their own lesson.
var catalogSubject = new SubjectCatalogEntry { Id = Guid.NewGuid(), Code = "physics", NormalizedCode = "PHYSICS", NameEn = "Physics", NameAr = "الفيزياء", IsActive = true };
db.Set<SubjectCatalogEntry>().Add(catalogSubject);
var year = new AcademicYear { Id = Guid.NewGuid(), SchoolId = school.Id, Name = "2026", NormalizedName = "2026",
    StartDate = DateOnly.FromDateTime(now.UtcDateTime).AddMonths(-3), EndDate = DateOnly.FromDateTime(now.UtcDateTime).AddMonths(9),
    Status = "Active", ActivatedAt = now.UtcDateTime, CreatedAt = now.UtcDateTime, UpdatedAt = now.UtcDateTime };
var grade9 = new Grade { Id = Guid.NewGuid(), SchoolId = school.Id, Name = "Grade 9", NormalizedName = "GRADE 9", NumericLevel = 9,
    Status = "Active", CreatedAt = now.UtcDateTime, UpdatedAt = now.UtcDateTime };
db.Set<AcademicYear>().Add(year);
db.Set<Grade>().Add(grade9);
await db.SaveChangesAsync();
var physics = new SchoolSubject { Id = Guid.NewGuid(), SchoolId = school.Id, CatalogSubjectId = catalogSubject.Id, Name = "Physics", NameAr = "الفيزياء",
    NameEn = "Physics", NormalizedName = "PHYSICS", Status = "Active", CreatedAt = now.UtcDateTime, UpdatedAt = now.UtcDateTime };
db.Set<SchoolSubject>().Add(physics);
var assignments = new Dictionary<Guid, Guid>();
foreach (var (userId, sectionName) in new[] { (teacherA, "9A"), (teacherB, "9B") })
{
    var section = new Section { Id = Guid.NewGuid(), SchoolId = school.Id, AcademicYearId = year.Id, GradeId = grade9.Id,
        Name = sectionName, NormalizedName = sectionName, Status = "Active", CreatedAt = now.UtcDateTime, UpdatedAt = now.UtcDateTime };
    db.Set<Section>().Add(section);
    await db.SaveChangesAsync();
    var assignment = new TeachingAssignment { Id = Guid.NewGuid(), SchoolId = school.Id, AcademicYearId = year.Id, SectionId = section.Id,
        SubjectId = physics.Id, SchoolTeacherId = links[userId].Id, Status = "Active", CreatedAt = now.UtcDateTime, UpdatedAt = now.UtcDateTime };
    db.Set<TeachingAssignment>().Add(assignment);
    await db.SaveChangesAsync();
    assignments[userId] = assignment.Id;
}

// Credits: the real ledger and the real price list. LessonPrep costs 1 credit and is purchasable, so the credit-aware policy applies.
var pricing = await db.Set<AiServicePricing>().SingleOrDefaultAsync(x => x.ServiceKey == "LessonPrep");
if (pricing is null) db.Set<AiServicePricing>().Add(pricing = new AiServicePricing { Id = Guid.NewGuid(), ServiceKey = "LessonPrep" });
pricing.CreditsCost = 1; pricing.IsAvailableForPurchase = true; pricing.UpdatedByAdminId = admin; pricing.UpdatedAt = now;
var period = SubscriptionCatalog.UtcMonth(now);
// Teacher A: 2 included + 3 purchased = 5. Teacher B: 1 included + 0 purchased = 1 (enough for exactly one generation).
foreach (var (owner, included, purchased) in new[] { (teacherA, 2, 3), (teacherB, 1, 0) })
    db.Set<AiCreditLedger>().Add(new AiCreditLedger { Id = Guid.NewGuid(), OwnerKind = "Teacher", OwnerId = owner,
        IncludedPerPeriod = included, IncludedRemaining = included, IncludedPeriodStart = period, PurchasedRemaining = purchased, UpdatedAt = now });
await db.SaveChangesAsync();

Directory.CreateDirectory(Path.GetDirectoryName(output)!);
await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new {
    database, instance, lesson = lesson.Id, subjectNode = subject.Id,
    teacherA = new { email = "lp-teacher-a@example.test", id = teacherA, assignmentId = assignments[teacherA] },
    teacherB = new { email = "lp-teacher-b@example.test", id = teacherB, assignmentId = assignments[teacherB] },
    admin = "lp-admin@example.test" }));
Console.WriteLine("Lesson-preparation acceptance fixture created.");

static void Require(IdentityResult result)
{
    if (!result.Succeeded) throw new InvalidOperationException("Could not create a synthetic fixture account: " +
        string.Join("; ", result.Errors.Select(e => e.Code)));
}

