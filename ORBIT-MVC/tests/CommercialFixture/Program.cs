using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Data;

// Phase 4 commercial system fixture: builds the dedicated, isolated catalog used to verify the commercial system
// end to end. It refuses to run anywhere else, recreates ONLY that catalog from the real migration chain, and
// seeds one admin, one teacher (Teacher Free by default), one school + manager (School Free by default), one
// student, plus the approved commercial configuration: plan prices, extension packages, AI credit packages and
// the AI service price list (only for implemented services - unfinished ones are never inserted at all).
const string Database = OrbitAuthentication.ConsolidationCommercialFinalDatabaseName;
const string Instance = @"(localdb)\ORBIT_Consolidation_CommercialFinal_20261215";
if (Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") != "AreaMigrationTest" ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__Database") != Database ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__SqlInstance") != Instance ||
    Environment.GetEnvironmentVariable("Orbit__DevelopmentDatabase") is not null)
    throw new InvalidOperationException("This fixture permits only the isolated Phase 4 commercial catalog.");
var password = Environment.GetEnvironmentVariable("ORBIT_UI_PASSWORD") ?? throw new InvalidOperationException("Missing fixture password.");
var output = Environment.GetEnvironmentVariable("ORBIT_UI_FIXTURE_OUT") ?? throw new InvalidOperationException("Missing output path.");

var builder = WebApplication.CreateBuilder(args);
builder.AddOrbitAuthentication();
await using var app = builder.Build();
await using var scope = app.Services.CreateAsyncScope();
var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
if (db.Database.GetDbConnection().Database != Database) throw new InvalidOperationException("Wrong catalog.");
if (await db.Database.CanConnectAsync()) throw new InvalidOperationException("The consolidation catalog already exists; refusing to replace it.");
await db.Database.MigrateAsync();

var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
foreach (var role in new[] { "Admin", "School", "Teacher", "Student" })
    Require(await roles.CreateAsync(new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = role }));

var users = scope.ServiceProvider.GetRequiredService<UserManager<OrbitUser>>();
async Task<Guid> AddUser(string name, string role)
{
    var user = new OrbitUser { Id = Guid.NewGuid(), UserName = $"{name}@example.test", Email = $"{name}@example.test",
        EmailConfirmed = true, DisplayName = name };
    Require(await users.CreateAsync(user, password));
    Require(await users.AddToRoleAsync(user, role));
    return user.Id;
}
var admin = await AddUser("commercial-admin", "Admin");
var manager = await AddUser("commercial-manager", "School");
var teacher = await AddUser("commercial-teacher", "Teacher");
var student = await AddUser("commercial-student", "Student");

var schoolId = Guid.NewGuid();
db.Set<School>().Add(new School { Id = schoolId, Name = "Fictional Commercial School", NormalizedName = "FICTIONAL COMMERCIAL SCHOOL",
    Type = "Public", Location = "Amman", Contact = "fictional", Status = "Approved" });
await db.SaveChangesAsync();
db.Set<SchoolMembership>().Add(new SchoolMembership { SchoolId = schoolId, UserId = manager, MembershipRole = "Manager",
    Status = "Active", JoinedAt = DateTime.UtcNow });
var teacherRecord = new TeacherRecord { Id = Guid.NewGuid(), UserId = teacher, FullName = "Commercial Teacher" };
db.Set<TeacherRecord>().Add(teacherRecord);
var studentRecord = new StudentRecord { Id = Guid.NewGuid(), UserId = student, FullName = "Commercial Student" };
db.Set<StudentRecord>().Add(studentRecord);
db.Set<SchoolTeacher>().Add(new SchoolTeacher { SchoolId = schoolId, TeacherId = teacherRecord.Id, Status = "Active" });
db.Set<SchoolStudent>().Add(new SchoolStudent { SchoolId = schoolId, StudentId = studentRecord.Id,
    StudentCode = "C0001", NormalizedCode = "C0001", Status = "Enrolled" });
await db.SaveChangesAsync();

var now = DateTimeOffset.UtcNow;

// Approved commercial configuration (business rules doc, 2026-12-14) - seeded exactly, nothing invented here.
db.Set<CommercialPlanPrice>().AddRange(
    new CommercialPlanPrice { PlanId = SubscriptionCatalog.TeacherProId, MonthlyPriceCents = 2000, AnnualPriceCents = 20000, UpdatedByAdminId = admin, UpdatedAt = now },
    new CommercialPlanPrice { PlanId = SubscriptionCatalog.SchoolProId, MonthlyPriceCents = 10000, AnnualPriceCents = 100000, UpdatedByAdminId = admin, UpdatedAt = now });

var pkgStudents = new CommercialExtensionPackageDef { Id = Guid.NewGuid(), Kind = "Students", AppliesToOwnerKind = "School",
    Quantity = 100, MonthlyPriceCents = 1500, AnnualPriceCents = 15000, MaxPerOwner = 20, IsActive = true, UpdatedByAdminId = admin, UpdatedAt = now };
var pkgTeachers = new CommercialExtensionPackageDef { Id = Guid.NewGuid(), Kind = "Teachers", AppliesToOwnerKind = "School",
    Quantity = 10, MonthlyPriceCents = 1000, AnnualPriceCents = 10000, MaxPerOwner = 20, IsActive = true, UpdatedByAdminId = admin, UpdatedAt = now };
var pkgSchoolStorage = new CommercialExtensionPackageDef { Id = Guid.NewGuid(), Kind = "Storage", AppliesToOwnerKind = "School",
    Quantity = 50, MonthlyPriceCents = 500, AnnualPriceCents = 5000, MaxPerOwner = 20, IsActive = true, UpdatedByAdminId = admin, UpdatedAt = now };
var pkgIndividualStorage = new CommercialExtensionPackageDef { Id = Guid.NewGuid(), Kind = "Storage", AppliesToOwnerKind = "Any",
    Quantity = 10, MonthlyPriceCents = 200, AnnualPriceCents = 2000, MaxPerOwner = 20, IsActive = true, UpdatedByAdminId = admin, UpdatedAt = now };
db.Set<CommercialExtensionPackageDef>().AddRange(pkgStudents, pkgTeachers, pkgSchoolStorage, pkgIndividualStorage);

var cred100 = new AiCreditPackage { Id = Guid.NewGuid(), Credits = 100, PriceCents = 100, IsActive = true, UpdatedByAdminId = admin, UpdatedAt = now };
var cred500 = new AiCreditPackage { Id = Guid.NewGuid(), Credits = 500, PriceCents = 500, IsActive = true, UpdatedByAdminId = admin, UpdatedAt = now };
var cred1000 = new AiCreditPackage { Id = Guid.NewGuid(), Credits = 1000, PriceCents = 1000, IsActive = true, UpdatedByAdminId = admin, UpdatedAt = now };
var cred5000 = new AiCreditPackage { Id = Guid.NewGuid(), Credits = 5000, PriceCents = 5000, IsActive = true, UpdatedByAdminId = admin, UpdatedAt = now };
db.Set<AiCreditPackage>().AddRange(cred100, cred500, cred1000, cred5000);

// Only the four services that are actually implemented today get a row - Exam/Presentation/File-analysis
// generation are deliberately NOT seeded at all, so AiCreditLedgerService.IsPurchasableAsync refuses them by
// construction (no row = never purchasable), not by a flag someone could flip by mistake.
db.Set<AiServicePricing>().AddRange(
    new AiServicePricing { Id = Guid.NewGuid(), ServiceKey = "Chat", CreditsCost = 1, IsAvailableForPurchase = true, UpdatedByAdminId = admin, UpdatedAt = now },
    new AiServicePricing { Id = Guid.NewGuid(), ServiceKey = "Explain", CreditsCost = 3, IsAvailableForPurchase = true, UpdatedByAdminId = admin, UpdatedAt = now },
    new AiServicePricing { Id = Guid.NewGuid(), ServiceKey = "Practice", CreditsCost = 5, IsAvailableForPurchase = true, UpdatedByAdminId = admin, UpdatedAt = now },
    new AiServicePricing { Id = Guid.NewGuid(), ServiceKey = "LessonPrep", CreditsCost = 15, IsAvailableForPurchase = true, UpdatedByAdminId = admin, UpdatedAt = now });

await db.SaveChangesAsync();

File.WriteAllText(output, JsonSerializer.Serialize(new
{
    schoolId, teacherRecordId = teacherRecord.Id, studentRecordId = studentRecord.Id,
    pkgStudents = pkgStudents.Id, pkgTeachers = pkgTeachers.Id, pkgSchoolStorage = pkgSchoolStorage.Id, pkgIndividualStorage = pkgIndividualStorage.Id,
    cred100 = cred100.Id, cred500 = cred500.Id, cred1000 = cred1000.Id, cred5000 = cred5000.Id,
    admin = "commercial-admin@example.test", manager = "commercial-manager@example.test",
    teacher = "commercial-teacher@example.test", student = "commercial-student@example.test"
}));
Console.WriteLine("Phase 4 commercial fixture created.");

static void Require(IdentityResult result)
{
    if (!result.Succeeded) throw new InvalidOperationException(string.Join(", ", result.Errors.Select(error => error.Description)));
}
