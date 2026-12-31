using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Commercial;
using Orbit.Web.Commercial.Payments;
using Orbit.Web.Commercial.Payments.Jopacc;
using Orbit.Web.Data;

// JoPACC Sandbox integration verification. Runs ONLY against the isolated LocalDB catalog named in
// OrbitAuthentication.JopaccSandboxDatabaseName - never ORBIT_Development, never the Phase 4 commercial catalog.
// Seeds its own small fixture (one admin, one teacher) and then runs every check, since this is a one-off
// verification script, not something re-run incrementally like tests/CommercialFixture + CommercialSystemChecks.
// Makes REAL HTTP calls to JoPACC's own sandbox gateway (the same URL the reference project
// C:\Projects\Jopacc\WebApplication1 uses) - no real money is involved (it is JoPACC's sandbox), but this is not
// a mock: it is live evidence of how the real sandbox actually responds.
const string Database = OrbitAuthentication.ConsolidationJopaccDatabaseName;
const string Instance = @"(localdb)\ORBIT_JopaccConsolidation_20261215";
if (Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") != "AreaMigrationTest" ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__Database") != Database ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__SqlInstance") != Instance ||
    Environment.GetEnvironmentVariable("Orbit__DevelopmentDatabase") is not null)
    throw new InvalidOperationException("These checks permit only the isolated JoPACC Sandbox catalog.");
if (Environment.GetEnvironmentVariable("Orbit__Commercial__PaymentProvider") != "JopaccSandbox")
    throw new InvalidOperationException("Orbit__Commercial__PaymentProvider must be JopaccSandbox for this script.");
var password = Environment.GetEnvironmentVariable("ORBIT_UI_PASSWORD") ?? throw new InvalidOperationException("Missing fixture password.");

var builder = WebApplication.CreateBuilder();
builder.AddOrbitAuthentication();
builder.Services.AddScoped<SubscriptionEntitlements>();
builder.Services.AddScoped<PublicationClock>();
builder.Services.AddOrbitCommercialSystem(builder.Configuration, builder.Environment);
await using var app = builder.Build();
await using var scope = app.Services.CreateAsyncScope();
var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
if (db.Database.GetDbConnection().Database != Database) throw new InvalidOperationException("Wrong catalog.");
if (await db.Database.CanConnectAsync()) throw new InvalidOperationException("The consolidation Sandbox catalog already exists; refusing to replace it.");
await db.Database.MigrateAsync();

var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
foreach (var role in new[] { "Admin", "Teacher" })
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
var adminId = await AddUser("jopacc-admin", "Admin");
var teacherId = await AddUser("jopacc-teacher", "Teacher");

var now = DateTimeOffset.UtcNow;
db.Set<CommercialPlanPrice>().Add(new CommercialPlanPrice
{
    PlanId = SubscriptionCatalog.TeacherProId, MonthlyPriceCents = 2000, AnnualPriceCents = 20000,
    UpdatedByAdminId = adminId, UpdatedAt = now
});
await db.SaveChangesAsync();

int Passed = 0, Failed = 0;
void Check(bool ok, string label)
{
    if (ok) { Passed++; Console.WriteLine("  ok: " + label); return; }
    Failed++;
    Console.WriteLine("  FAILED: " + label);
}

var orders = scope.ServiceProvider.GetRequiredService<CommercialOrderService>();
var checkout = scope.ServiceProvider.GetRequiredService<CommercialCheckoutService>();
var currencyRates = scope.ServiceProvider.GetRequiredService<CommercialCurrencyRateService>();
var provider = scope.ServiceProvider.GetRequiredService<IPaymentProvider>();
var reconciler = scope.ServiceProvider.GetRequiredService<JopaccPendingPaymentReconciler>();
var refunds = scope.ServiceProvider.GetRequiredService<CommercialRefundService>();
var invoices = scope.ServiceProvider.GetRequiredService<CommercialInvoiceService>();

Console.WriteLine("ORBIT JoPACC Sandbox integration checks");
Check(provider.ProviderName == "JopaccSandbox", "the registered IPaymentProvider is really JopaccSandboxPaymentProvider, not Simulated");
foreach (var blockedEnvironment in new[] { "Production", "Development" })
{
    var blockedBuilder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = blockedEnvironment });
    blockedBuilder.Configuration["Orbit:Commercial:PaymentProvider"] = "JopaccSandbox";
    var refused = false;
    try { blockedBuilder.Services.AddOrbitCommercialSystem(blockedBuilder.Configuration, blockedBuilder.Environment); }
    catch (InvalidOperationException) { refused = true; }
    Check(refused, $"JoPACC Sandbox registration is refused in {blockedEnvironment}");
}
var wrongCatalogBuilder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "AreaMigrationTest" });
wrongCatalogBuilder.Configuration["Orbit:Commercial:PaymentProvider"] = "JopaccSandbox";
wrongCatalogBuilder.Configuration["Orbit:AreaMigrationTest:Database"] = OrbitAuthentication.DevelopmentDatabaseName;
wrongCatalogBuilder.Configuration["Orbit:AreaMigrationTest:SqlInstance"] = Instance;
var wrongCatalogRefused = false;
try { wrongCatalogBuilder.Services.AddOrbitCommercialSystem(wrongCatalogBuilder.Configuration, wrongCatalogBuilder.Environment); }
catch (InvalidOperationException) { wrongCatalogRefused = true; }
Check(wrongCatalogRefused, "JoPACC Sandbox registration is refused for the development catalog");

// --- 1. Charging with no exchange rate configured is refused, not silently defaulted ------------------------
var orderNoRate = await orders.CreatePlanUpgradeOrderAsync("Teacher", teacherId, teacherId, SubscriptionCatalog.TeacherProId, "Monthly", now, default);
bool refusedNoRate;
try { await checkout.PayAsync(orderNoRate.Id, null, now, default); refusedNoRate = false; }
catch (InvalidOperationException ex) { refusedNoRate = ex.Message.Contains("exchange rate"); }
Check(refusedNoRate, "charging via JoPACC before any exchange rate is configured is refused, not silently charged at an invented rate");

// --- 2. Set the admin-configurable exchange rate, exactly as an Admin would -----------------------------------
await currencyRates.SetRateAsync(adminId, "USD", "JOD", 0.708m, "Verification: set USD->JOD rate", now, default);
var rate = await currencyRates.GetRateAsync("USD", "JOD", default);
Check(rate is { Rate: 0.708m }, "the exchange rate is persisted exactly as set, via the same audited path as a plan-price change");

// --- 3. A real charge against JoPACC's own sandbox ------------------------------------------------------------
var order1 = orderNoRate; // reuse the same Draft order now that a rate exists
var payment1 = await checkout.PayAsync(order1.Id, null, now, default);
Console.WriteLine($"  [observed] JoPACC messageId/ProviderReference = '{payment1.ProviderReference}', ChargedAmount={payment1.ChargedAmount} {payment1.ChargedCurrency}, rate used={payment1.ExchangeRateApplied}");
Check(payment1.Status == "Pending", "a real JoPACC charge never resolves to Succeeded synchronously - it always starts Pending (settlement is asynchronous)");
Check(payment1.ChargedCurrency == "JOD", "the payment records that it actually charged in JOD, not USD");
Check(payment1.ChargedAmount == 14.160m, $"$20.00 at 0.708 converts to exactly 14.160 JOD, 3 decimal places (got {payment1.ChargedAmount})");
Check(!string.IsNullOrEmpty(payment1.ProviderReference), "JoPACC's own messageId was captured as the provider reference");
var orderAfterCharge = await db.Set<CommercialOrder>().AsNoTracking().SingleAsync(x => x.Id == order1.Id);
Check(orderAfterCharge.Status == "PendingPayment", "the order itself is PendingPayment while settlement is unverified");
var subWhilePending = await db.Set<OrbitSubscription>().AsNoTracking().SingleOrDefaultAsync(x => x.TeacherUserId == teacherId);
Check(SubscriptionCatalog.Effective(subWhilePending, "Teacher", now).Id == SubscriptionCatalog.TeacherFreeId,
    "the teacher is still on Free - a Pending JoPACC charge never activates anything by itself");

// --- 4. Reconciliation observes JoPACC's real status, but still does not decide Succeeded/Failed itself -------
await reconciler.ReconcileOnceAsync(now, default);
var paymentAfterReconcile = await db.Set<CommercialPayment>().AsNoTracking().SingleAsync(x => x.OrderId == order1.Id);
Console.WriteLine($"  [observed] JoPACC status-check totalResult = '{paymentAfterReconcile.LastObservedProviderStatus}'");
Check(paymentAfterReconcile.LastObservedProviderStatus is { Length: > 0 }, "the reconciler recorded what JoPACC's status endpoint actually returned");
Check(paymentAfterReconcile.Status == "Pending", "reconciliation alone never resolves the payment - it only records what was observed");

// --- 5. The only way to Succeeded: an explicit admin decision (simulates the Admin console's Confirm button) --
await checkout.ConfirmPendingAsync(order1.Id, now, default);
var subAfterConfirm = await db.Set<OrbitSubscription>().AsNoTracking().SingleAsync(x => x.TeacherUserId == teacherId);
Check(subAfterConfirm.PlanId == SubscriptionCatalog.TeacherProId, "an explicit manual confirmation activates Teacher Pro, exactly like any other payment outcome");
Check(await db.Set<CommercialInvoice>().AsNoTracking().AnyAsync(x => x.OrderId == order1.Id), "confirming issues the invoice");

// --- 6. Refund: must fail cleanly, not invent a reversal JoPACC's API was never confirmed to support ----------
var invoice1 = await db.Set<CommercialInvoice>().AsNoTracking().SingleAsync(x => x.OrderId == order1.Id);
var refundReq = await refunds.RequestAsync(invoice1.Id, teacherId, "Verification: refund attempt", "SevenDayWindow", now, default);
bool refundRefused;
string? refundMessage = null;
try { await refunds.DecideAsync(refundReq.Id, adminId, true, invoice1.TotalCents, "Verification: approve", now, default); refundRefused = false; }
catch (InvalidOperationException ex) { refundRefused = true; refundMessage = ex.Message; }
Check(refundRefused, $"approving a refund against JoPACC fails cleanly, not silently ('{refundMessage}')");
var subAfterRefundAttempt = await db.Set<OrbitSubscription>().AsNoTracking().SingleAsync(x => x.TeacherUserId == teacherId);
Check(subAfterRefundAttempt.PlanId == SubscriptionCatalog.TeacherProId, "the teacher keeps Teacher Pro - the entitlement is never reversed when the provider's own refund fails");

// --- 7. Expiry: a Pending payment that never resolves fails cleanly on its own, not forever ---------------------
var orderForExpiry = await orders.CreatePlanUpgradeOrderAsync("Teacher", teacherId, teacherId, SubscriptionCatalog.TeacherProId, "Annual", now, default);
var paymentForExpiry = await checkout.PayAsync(orderForExpiry.Id, null, now, default);
Check(paymentForExpiry.Status == "Pending", "a second JoPACC charge also starts Pending");
await reconciler.ReconcileOnceAsync(now.AddMinutes(20), default); // simulate 20 minutes passing - past the 15-minute default expiry window
var paymentAfterExpiry = await db.Set<CommercialPayment>().AsNoTracking().SingleAsync(x => x.OrderId == orderForExpiry.Id);
Check(paymentAfterExpiry.Status == "Failed" && paymentAfterExpiry.FailureReason!.StartsWith("Expired:"),
    $"a Pending JoPACC payment past the expiry window fails cleanly with a distinct 'Expired:' reason (got '{paymentAfterExpiry.FailureReason}')");
var orderAfterExpiry = await db.Set<CommercialOrder>().AsNoTracking().SingleAsync(x => x.Id == orderForExpiry.Id);
Check(orderAfterExpiry.Status == "Failed", "the order itself moves to Failed on expiry, never stays stuck");

Console.WriteLine($"\n{Passed} passed, {Failed} failed.");
Environment.Exit(Failed == 0 ? 0 : 1);

static void Require(IdentityResult result)
{
    if (!result.Succeeded) throw new InvalidOperationException(string.Join(", ", result.Errors.Select(error => error.Description)));
}
