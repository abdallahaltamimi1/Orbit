using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Commercial;
using Orbit.Web.Data;

// AI Phase 4, step 3 focused check: does the credit-aware AI entitlement policy actually gate and charge
// correctly? Reuses the existing, exclusively-mine isolated catalog from the JoPACC sandbox work (already has
// the full current schema, including ai.ServicePricing/ai.CreditLedgers) rather than creating a new one or
// touching any catalog Codex's own consolidation work is using. Never touches ORBIT_Development; production AI
// and real payments stay disabled (this only ever runs in AreaMigrationTest).
const string Database = OrbitAuthentication.JopaccSandboxDatabaseName;
const string Instance = @"(localdb)\ORBIT_JopaccSandbox_20261215";
if (Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") != "AreaMigrationTest" ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__Database") != Database ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__SqlInstance") != Instance ||
    Environment.GetEnvironmentVariable("Orbit__DevelopmentDatabase") is not null ||
    Environment.GetEnvironmentVariable("Orbit__Ai__Entitlement__CreditAware__Enabled") != "true" ||
    Environment.GetEnvironmentVariable("Orbit__Ai__Verification__Enabled") != "true")
    throw new InvalidOperationException("This check permits only the isolated JoPACC sandbox catalog, with credit-aware entitlement explicitly on.");
var password = Environment.GetEnvironmentVariable("ORBIT_UI_PASSWORD") ?? throw new InvalidOperationException("Missing fixture password.");

var builder = WebApplication.CreateBuilder();
builder.AddOrbitAuthentication();
builder.Services.AddOrbitCommercialSystem(builder.Configuration, builder.Environment);
builder.Services.AddOrbitAiIntegration(builder.Configuration);
// The scripted VerificationQuotaPolicy ("always yes") is the inner policy CreditAwareAiQuotaPolicy decorates
// here - proves composition really works (abuse/environment control still delegates to it), not just that
// credits work in isolation. Production still only ever wraps the real ClosedAiQuotaPolicy.
builder.Services.AddVerificationAiIfRequested(builder.Configuration, builder.Environment);
builder.Services.AddCreditAwareAiIfRequested(builder.Configuration, builder.Environment);
await using var app = builder.Build();
await using var scope = app.Services.CreateAsyncScope();
var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
if (db.Database.GetDbConnection().Database != Database) throw new InvalidOperationException("Wrong catalog.");
await db.Database.EnsureDeletedAsync();
await db.Database.MigrateAsync();

var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
foreach (var role in new[] { "Admin", "Teacher", "Student" })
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
var adminId = await AddUser("credit-admin", "Admin");
var teacherId = await AddUser("credit-teacher", "Teacher");
var studentId = await AddUser("credit-student", "Student");

var now = DateTimeOffset.UtcNow;
db.Set<AiServicePricing>().AddRange(
    new AiServicePricing { Id = Guid.NewGuid(), ServiceKey = "Chat", CreditsCost = 1, IsAvailableForPurchase = true, UpdatedByAdminId = adminId, UpdatedAt = now },
    new AiServicePricing { Id = Guid.NewGuid(), ServiceKey = "Explain", CreditsCost = 3, IsAvailableForPurchase = true, UpdatedByAdminId = adminId, UpdatedAt = now },
    new AiServicePricing { Id = Guid.NewGuid(), ServiceKey = "Practice", CreditsCost = 5, IsAvailableForPurchase = true, UpdatedByAdminId = adminId, UpdatedAt = now },
    new AiServicePricing { Id = Guid.NewGuid(), ServiceKey = "LessonPrep", CreditsCost = 15, IsAvailableForPurchase = true, UpdatedByAdminId = adminId, UpdatedAt = now });
await db.SaveChangesAsync();

int Passed = 0, Failed = 0;
void Check(bool ok, string label)
{
    if (ok) { Passed++; return; }
    Failed++;
    Console.WriteLine("  FAILED: " + label);
}

var quota = scope.ServiceProvider.GetRequiredService<IAiQuotaPolicy>();
var confirm = scope.ServiceProvider.GetRequiredService<IAiUsageConfirmation>();
var credits = scope.ServiceProvider.GetRequiredService<AiCreditLedgerService>();
Check(ReferenceEquals(quota, confirm), "IAiQuotaPolicy and IAiUsageConfirmation resolve to the SAME CreditAwareAiQuotaPolicy singleton");

var teacher = new AiPrincipal(teacherId.ToString(), AiRole.Teacher, null);
var student = new AiPrincipal(studentId.ToString(), AiRole.Student, null);
var admin = new AiPrincipal(adminId.ToString(), AiRole.PlatformAdmin, null);

Console.WriteLine("AI credit-aware entitlement checks (Phase 4, step 3)");

// --- 1. A priced task is pre-checked without ever debiting --------------------------------------------------
var (includedBefore, purchasedBefore, _) = await credits.BalanceAsync("Teacher", teacherId, now, default);
Check(includedBefore == 100, $"Teacher Free's included AI credits are 100 before any use (got {includedBefore})");
Check(await quota.TryConsumeAsync(teacher, EducationalTask.Chat, default), "a teacher with enough balance may attempt Chat");
var (includedAfterCheck, _, _) = await credits.BalanceAsync("Teacher", teacherId, now, default);
Check(includedAfterCheck == 100, "TryConsumeAsync alone never debits - the balance is still 100 after the pre-check");

// --- 2. Confirming a successful use is what actually charges, exactly once -----------------------------------
await confirm.ConfirmSuccessfulUseAsync(teacher, EducationalTask.Chat, default);
var (includedAfterConfirm, _, _) = await credits.BalanceAsync("Teacher", teacherId, now, default);
Check(includedAfterConfirm == 99, $"confirming a successful Chat use debits exactly 1 credit (got {includedAfterConfirm}, expected 99)");

// --- 3. An unmapped task (no ai.ServicePricing row) is never credit-gated, in either direction ----------------
Check(await quota.TryConsumeAsync(teacher, EducationalTask.AnswerQuestion, default), "an unmapped task (AnswerQuestion) is always allowed through the credit layer");
await confirm.ConfirmSuccessfulUseAsync(teacher, EducationalTask.AnswerQuestion, default);
var (includedAfterUnmapped, _, _) = await credits.BalanceAsync("Teacher", teacherId, now, default);
Check(includedAfterUnmapped == 99, "confirming an unmapped task never touches the balance");

// --- 4. Insufficient balance refuses the pre-check, without ever going negative ------------------------------
for (var i = 0; i < 6; i++) await confirm.ConfirmSuccessfulUseAsync(teacher, EducationalTask.TeacherLessonPlan, default); // 99 - 6*15 = 9
var (includedAfterDrain, _, _) = await credits.BalanceAsync("Teacher", teacherId, now, default);
Check(includedAfterDrain == 9, $"draining 6 LessonPrep uses (cost 15 each) from 99 leaves 9 (got {includedAfterDrain})");
Check(!await quota.TryConsumeAsync(teacher, EducationalTask.TeacherLessonPlan, default), "a 7th LessonPrep attempt (cost 15, balance 9) is refused at the pre-check, not just at confirm");
await confirm.ConfirmSuccessfulUseAsync(teacher, EducationalTask.TeacherLessonPlan, default); // must never go negative even if called anyway
var (includedAfterOverdraw, _, _) = await credits.BalanceAsync("Teacher", teacherId, now, default);
Check(includedAfterOverdraw == 9, "confirming anyway (e.g. a race) never pushes the balance negative - AiCreditLedgerService's own guard holds");

// --- 5. A platform Admin is never billed, in either direction -------------------------------------------------
Check(await quota.TryConsumeAsync(admin, EducationalTask.Chat, default), "a platform Admin may always attempt Chat (never a billed owner)");
await confirm.ConfirmSuccessfulUseAsync(admin, EducationalTask.Chat, default); // must not throw, must not create a "PlatformAdmin" ledger
Check((await credits.BalanceAsync("Teacher", teacherId, now, default)).IncludedRemaining == 9, "an Admin's use never touches the Teacher's own ledger");

// --- 6. A Student's own personal ledger is independent of the Teacher's ---------------------------------------
var (studentIncludedBefore, _, _) = await credits.BalanceAsync("Student", studentId, now, default);
Check(studentIncludedBefore == 50, $"a Student's flat included allowance is 50 (got {studentIncludedBefore})");
Check(await quota.TryConsumeAsync(student, EducationalTask.PracticeQuestions, default), "a student with enough balance may attempt Practice");
await confirm.ConfirmSuccessfulUseAsync(student, EducationalTask.PracticeQuestions, default);
var (studentIncludedAfter, _, _) = await credits.BalanceAsync("Student", studentId, now, default);
Check(studentIncludedAfter == 45, $"confirming Practice (cost 5) debits the Student's OWN ledger, not the Teacher's (got {studentIncludedAfter})");
Check((await credits.BalanceAsync("Teacher", teacherId, now, default)).IncludedRemaining == 9, "the Teacher's ledger is unaffected by the Student's use");

// --- 7. Concurrent requests cannot overspend a credit balance --------------------------------------------------
var teacher2Id = await AddUser("credit-teacher-2", "Teacher");
var teacher2 = new AiPrincipal(teacher2Id.ToString(), AiRole.Teacher, null);
for (var i = 0; i < 16; i++) await confirm.ConfirmSuccessfulUseAsync(teacher2, EducationalTask.PracticeQuestions, default); // 100 - 16*5 = 20
var (teacher2Before, _, _) = await credits.BalanceAsync("Teacher", teacher2Id, now, default);
Check(teacher2Before == 20, $"teacher-2 drained to exactly 20 credits before the race (got {teacher2Before})");
// Two genuinely concurrent confirms for a cost-15 task against a balance of 20: only one can possibly fit.
// Each call opens its OWN DI scope/DbContext/connection (see CreditAwareAiQuotaPolicy), the same way two real
// concurrent HTTP requests would - this is not simulated by sharing one DbContext.
await Task.WhenAll(
    confirm.ConfirmSuccessfulUseAsync(teacher2, EducationalTask.TeacherLessonPlan, default),
    confirm.ConfirmSuccessfulUseAsync(teacher2, EducationalTask.TeacherLessonPlan, default));
var (teacher2After, _, _) = await credits.BalanceAsync("Teacher", teacher2Id, now, default);
Check(teacher2After == 5, $"exactly one of the two concurrent cost-15 confirms succeeded against a balance of 20 (got {teacher2After}, expected 5 - 20 would mean both were silently dropped, -10 would mean both charged)");

// --- 8. Purchased credits (not just included ones) are consumed correctly, included-first ---------------------
//        CommercialAiCreditPurchasePolicy.Enabled is false everywhere right now (Codex's own kill switch,
//        enforced even at the service layer - CreateAiCreditOrderAsync itself throws) - confirmed live by this
//        very run, since the controller-bypassing attempt this test originally tried threw exactly that
//        exception. Respecting that, this seeds an already-purchased balance directly (no order, no payment,
//        nothing that goes through the disabled purchase path) purely to prove CONSUMPTION drains a purchased
//        balance correctly once included credits are gone - not to exercise purchasing itself.
var teacher3Id = await AddUser("credit-teacher-3", "Teacher");
var teacher3 = new AiPrincipal(teacher3Id.ToString(), AiRole.Teacher, null);
db.Set<AiCreditLedger>().Add(new AiCreditLedger
{
    Id = Guid.NewGuid(), OwnerKind = "Teacher", OwnerId = teacher3Id,
    IncludedPerPeriod = 100, IncludedRemaining = 0, IncludedPeriodStart = SubscriptionCatalog.UtcMonth(now),
    PurchasedRemaining = 100, UpdatedAt = now
});
await db.SaveChangesAsync();
Check(await quota.TryConsumeAsync(teacher3, EducationalTask.Chat, default), "a teacher with only purchased credits left (included already 0) may still attempt Chat");
await confirm.ConfirmSuccessfulUseAsync(teacher3, EducationalTask.Chat, default);
var (includedAfterBuyUse, purchasedAfterBuyUse, _) = await credits.BalanceAsync("Teacher", teacher3Id, now, default);
Check(includedAfterBuyUse == 0 && purchasedAfterBuyUse == 99,
    $"with included already at 0, consuming 1 Chat credit correctly falls through to the purchased balance (got included={includedAfterBuyUse}, purchased={purchasedAfterBuyUse})");

Console.WriteLine($"\n{Passed} passed, {Failed} failed.");
Environment.Exit(Failed == 0 ? 0 : 1);

static void Require(IdentityResult result)
{
    if (!result.Succeeded) throw new InvalidOperationException(string.Join(", ", result.Errors.Select(error => error.Description)));
}
