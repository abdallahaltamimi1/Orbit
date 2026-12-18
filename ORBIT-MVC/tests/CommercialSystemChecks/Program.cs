using System.Data;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Commercial;
using Orbit.Web.Data;

// Phase 4 commercial system functional checks. Runs ONLY against the isolated LocalDB catalog named in
// OrbitAuthentication.Phase4CommercialDatabaseName - never ORBIT_Development, never the shared AreaMigrationTest
// instance. Reads the fixture's own output file for the accounts/ids CommercialFixture already seeded; it does
// not reseed anything itself.
const string Database = OrbitAuthentication.ConsolidationCommercialFinalDatabaseName;
const string Instance = @"(localdb)\ORBIT_Consolidation_CommercialFinal_20261215";
if (Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") != "AreaMigrationTest" ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__Database") != Database ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__SqlInstance") != Instance ||
    Environment.GetEnvironmentVariable("Orbit__DevelopmentDatabase") is not null)
    throw new InvalidOperationException("These checks permit only the isolated Phase 4 commercial catalog.");
var fixturePath = Environment.GetEnvironmentVariable("ORBIT_UI_FIXTURE_OUT") ?? throw new InvalidOperationException("Missing fixture output path.");
var fixture = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(fixturePath));
Guid Id(string name) => fixture.GetProperty(name).GetGuid();

var builder = WebApplication.CreateBuilder();
builder.AddOrbitAuthentication();
builder.Services.AddScoped<SubscriptionEntitlements>();
builder.Services.AddScoped<PublicationClock>();
builder.Services.AddOrbitCommercialSystem(builder.Configuration, builder.Environment);
await using var app = builder.Build();
await using var scope = app.Services.CreateAsyncScope();
var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
if (db.Database.GetDbConnection().Database != Database) throw new InvalidOperationException("Wrong catalog.");

var orders = scope.ServiceProvider.GetRequiredService<CommercialOrderService>();
var checkout = scope.ServiceProvider.GetRequiredService<CommercialCheckoutService>();
var credits = scope.ServiceProvider.GetRequiredService<AiCreditLedgerService>();
var extensions = scope.ServiceProvider.GetRequiredService<CommercialExtensionService>();
var invoices = scope.ServiceProvider.GetRequiredService<CommercialInvoiceService>();
var refunds = scope.ServiceProvider.GetRequiredService<CommercialRefundService>();
var adminConfig = scope.ServiceProvider.GetRequiredService<CommercialAdminConfigService>();
var entitlements = scope.ServiceProvider.GetRequiredService<SubscriptionEntitlements>();

var now = DateTimeOffset.UtcNow;
var schoolId = Id("schoolId");
var teacherUserId = await db.Users.Where(u => u.Email == "commercial-teacher@example.test").Select(u => u.Id).SingleAsync();
var adminUserId = await db.Users.Where(u => u.Email == "commercial-admin@example.test").Select(u => u.Id).SingleAsync();

if (args.Contains("--credit-purchase-closed"))
{
    var before = (Orders: await db.Set<CommercialOrder>().CountAsync(),
        Payments: await db.Set<CommercialPayment>().CountAsync(),
        Invoices: await db.Set<CommercialInvoice>().CountAsync());
    var rejected = false;
    try { await orders.CreateAiCreditOrderAsync("Teacher", teacherUserId, teacherUserId, Id("cred500"), now, default); }
    catch (InvalidOperationException) { rejected = true; }
    if (!rejected || CommercialAiCreditPurchasePolicy.Enabled ||
        !CommercialAiCreditPurchasePolicy.HasUnavailableCredit(
            [new CommercialOrderLine { Kind = "AiCreditPackage", ReferenceId = Id("cred500").ToString() }]) ||
        CommercialAiCreditPurchasePolicy.HasUnavailableCredit(
            [new CommercialOrderLine { Kind = "ExtensionPackage", ReferenceId = Id("pkgSchoolStorage").ToString() }]))
        throw new Exception("AI credit purchase guard failed or blocked storage.");
    var after = (Orders: await db.Set<CommercialOrder>().CountAsync(),
        Payments: await db.Set<CommercialPayment>().CountAsync(),
        Invoices: await db.Set<CommercialInvoice>().CountAsync());
    if (before != after) throw new Exception("Commercial history changed during the credit purchase check.");
    Console.WriteLine("AI credit purchase closure and history preservation: 4 focused checks passed.");
    return;
}

if (args.Contains("--legacy-capacity"))
{
    var historyBefore = (Orders: await db.Set<CommercialOrder>().CountAsync(),
        Payments: await db.Set<CommercialPayment>().CountAsync(),
        Invoices: await db.Set<CommercialInvoice>().CountAsync());
    var definitions = await db.Set<CommercialExtensionPackageDef>().AsNoTracking().ToListAsync();
    if (CommercialExtensionPolicy.IsPurchasable(new CommercialExtensionPackageDef { Kind = "Sections", IsActive = true }))
        throw new Exception("Section capacity remained purchasable.");
    foreach (var kind in new[] { "Students", "Teachers" })
    {
        var package = definitions.Single(x => x.Kind == kind);
        var rejected = false;
        try { await orders.CreateExtensionOrderAsync("School", schoolId, adminUserId, package.Id, 1, "Monthly", now, default); }
        catch (InvalidOperationException) { rejected = true; }
        if (!rejected || !await checkout.HasUnavailableExtensionAsync(
            [new CommercialOrderLine { Kind = "ExtensionPackage", ReferenceId = package.Id.ToString() }], default))
            throw new Exception($"Legacy {kind} package remained purchasable.");
    }
    var available = await extensions.AvailablePackagesAsync("School", default);
    if (available.Count == 0 || available.Any(x => x.Kind != "Storage") ||
        available.Any(x => !CommercialExtensionPolicy.IsPurchasable(x)))
        throw new Exception("Only active storage extensions should be listed for purchase.");
    var storage = definitions.Single(x => x.Id == Id("pkgSchoolStorage"));
    if (await checkout.HasUnavailableExtensionAsync(
        [new CommercialOrderLine { Kind = "ExtensionPackage", ReferenceId = storage.Id.ToString() }], default))
        throw new Exception("The storage extension was incorrectly blocked.");
    var historyAfter = (Orders: await db.Set<CommercialOrder>().CountAsync(),
        Payments: await db.Set<CommercialPayment>().CountAsync(),
        Invoices: await db.Set<CommercialInvoice>().CountAsync());
    if (historyBefore != historyAfter) throw new Exception("Historical commercial records changed during the check.");
    Console.WriteLine("Legacy capacity purchase rejection, storage availability, and history preservation: 8 focused checks passed.");
    return;
}

int Passed = 0, Failed = 0;
void Check(bool ok, string label)
{
    if (ok) { Passed++; return; }
    Failed++;
    Console.WriteLine("  FAILED: " + label);
}
async Task<CommercialPayment> PayFreshOrderAsync(string plan, string interval, string? scenario)
{
    var order = await orders.CreatePlanUpgradeOrderAsync("Teacher", teacherUserId, teacherUserId, plan, interval, now, default);
    return await checkout.PayAsync(order.Id, scenario, now, default);
}

Console.WriteLine("ORBIT Phase 4 commercial system checks");

// --- 1. Schema sanity -------------------------------------------------------------------------------------------
Check(!db.Database.HasPendingModelChanges(), "the EF model matches the latest migration snapshot");
var tables = await db.Database.SqlQueryRaw<string>(
    "SELECT TABLE_NAME AS [Value] FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA='dbo' AND TABLE_NAME LIKE 'Commercial%' ORDER BY TABLE_NAME").ToListAsync();
Check(tables.Count == 12, $"12 dbo.Commercial* tables exist (found {tables.Count}: {string.Join(',', tables)})");

// --- 2. Server-side pricing + successful checkout (plan upgrade) ------------------------------------------------
var order1 = await orders.CreatePlanUpgradeOrderAsync("Teacher", teacherUserId, teacherUserId, SubscriptionCatalog.TeacherProId, "Monthly", now, default);
Check(order1.TotalCents == 2000, $"Teacher Pro monthly order totals $20.00 server-side, read from CommercialPlanPrices (got {order1.TotalCents})");
var dup = await orders.CreatePlanUpgradeOrderAsync("Teacher", teacherUserId, teacherUserId, SubscriptionCatalog.TeacherProId, "Monthly", now, default);
Check(dup.Id == order1.Id, "re-opening checkout before paying reuses the same Draft order, never creates a second one");

var payment1 = await checkout.PayAsync(order1.Id, null, now, default);
Check(payment1.Status == "Succeeded", "simulated payment succeeds by default");
var sub = await db.Set<OrbitSubscription>().AsNoTracking().SingleAsync(x => x.TeacherUserId == teacherUserId, default);
Check(sub.PlanId == SubscriptionCatalog.TeacherProId, "a successful payment actually activates Teacher Pro on the real Subscriptions row");
var audit = await db.Set<SubscriptionAdminAudit>().AsNoTracking().Where(x => x.SubscriptionId == sub.Id).OrderByDescending(x => x.OccurredAt).FirstAsync();
Check(audit.Reason.Contains(order1.Id.ToString()), "the activation is recorded in the SAME SubscriptionAdminAudit trail admin actions use, citing the order");
var invoice1 = await invoices.FindAsync((await db.Set<CommercialInvoice>().AsNoTracking().SingleAsync(x => x.OrderId == order1.Id)).Id, "Teacher", teacherUserId, default);
Check(invoice1 is { TotalCents: 2000 }, "a successful payment issues a real invoice with the correct frozen total");

var paymentRetry = await checkout.PayAsync(order1.Id, null, now, default);
Check(paymentRetry.Id == payment1.Id, "paying an already-paid order is idempotent - it returns the same payment, never charges twice");
var paymentRowCount = await db.Set<CommercialPayment>().AsNoTracking().CountAsync(x => x.OrderId == order1.Id);
Check(paymentRowCount == 1, "exactly one payment row ever exists per order, enforced structurally (unique index) and behaviourally");

// --- 3. Historical price preservation -----------------------------------------------------------------------
var invalidAnnualPlanRefused = false;
try { await adminConfig.SetPlanPriceAsync(adminUserId, SubscriptionCatalog.TeacherProId, 2500, 24000,
    "Verification: invalid annual discount", now, default); }
catch (ArgumentException) { invalidAnnualPlanRefused = true; }
Check(invalidAnnualPlanRefused, "annual plan prices must equal ten monthly payments");
await adminConfig.SetPlanPriceAsync(adminUserId, SubscriptionCatalog.TeacherProId, 2500, 25000, "Verification: price change", now, default);
var invoice1Line = (await invoices.LinesAsync(invoice1!.Id, default)).Single();
Check(invoice1Line.UnitPriceCents == 2000, "an already-issued invoice keeps its original price even after the admin changes the plan price");
var orderAfterPriceChange = await orders.CreatePlanUpgradeOrderAsync("School", schoolId, adminUserId, SubscriptionCatalog.SchoolProId, "Monthly", now, default);
Check(orderAfterPriceChange.TotalCents == 10000, "a NEW order still reads School Premium's own unchanged price (not affected by the Teacher Pro price edit)");

// --- 4. Failed / cancelled / pending payment outcomes -------------------------------------------------------
var paymentFailed = await checkout.PayAsync(orderAfterPriceChange.Id, "fail", now, default);
Check(paymentFailed.Status == "Failed" && paymentFailed.FailureReason is not null, "a simulated decline is recorded with a reason");
var schoolSubAfterFail = await db.Set<OrbitSubscription>().AsNoTracking().SingleOrDefaultAsync(x => x.SchoolId == schoolId, default);
Check(schoolSubAfterFail is null || schoolSubAfterFail.PlanId == SubscriptionCatalog.SchoolFreeId, "a failed payment applies no effect at all - the school stays on its free plan");
Check(!await db.Set<CommercialInvoice>().AsNoTracking().AnyAsync(x => x.OrderId == orderAfterPriceChange.Id), "a failed payment never issues an invoice");

var orderToCancel = await orders.CreatePlanUpgradeOrderAsync("School", schoolId, adminUserId, SubscriptionCatalog.SchoolProId, "Annual", now, default);
var paymentCancelled = await checkout.PayAsync(orderToCancel.Id, "cancel", now, default);
Check(paymentCancelled.Status == "Cancelled", "a cancelled checkout is recorded as Cancelled, not Failed");
Check((await db.Set<CommercialOrder>().AsNoTracking().SingleAsync(x => x.Id == orderToCancel.Id)).Status == "Cancelled", "the order itself moves to Cancelled");

var orderPending = await orders.CreatePlanUpgradeOrderAsync("School", schoolId, adminUserId, SubscriptionCatalog.SchoolProId, "Annual", now, default);
var paymentPending = await checkout.PayAsync(orderPending.Id, "pending", now, default);
Check(paymentPending.Status == "Pending", "a bank-transfer-style payment starts Pending");
Check(!await db.Set<CommercialInvoice>().AsNoTracking().AnyAsync(x => x.OrderId == orderPending.Id), "nothing is invoiced while a payment is still pending");
var schoolRowWhilePending = await db.Set<OrbitSubscription>().AsNoTracking().SingleOrDefaultAsync(x => x.SchoolId == schoolId, default);
Check(SubscriptionCatalog.Effective(schoolRowWhilePending, "School", now).Id == SubscriptionCatalog.SchoolFreeId,
    "the school is still on its free plan while the payment is pending - nothing activates early");
// A copied or mislabelled Sandbox payment in another catalog must never activate a real subscription.
var pendingRow = await db.Set<CommercialPayment>().SingleAsync(x => x.OrderId == orderPending.Id);
pendingRow.Provider = "JopaccSandbox";
await db.SaveChangesAsync();
var crossCatalogConfirmationRefused = false;
try { await checkout.ConfirmPendingAsync(orderPending.Id, now, default); }
catch (InvalidOperationException) { crossCatalogConfirmationRefused = true; }
Check(crossCatalogConfirmationRefused &&
    !await db.Set<CommercialInvoice>().AsNoTracking().AnyAsync(x => x.OrderId == orderPending.Id),
    "manual JoPACC Sandbox confirmation cannot activate a subscription in the commercial catalog");
pendingRow.Provider = "Simulated";
await db.SaveChangesAsync();
await checkout.ConfirmPendingAsync(orderPending.Id, now, default);
Check((await db.Set<OrbitSubscription>().AsNoTracking().SingleAsync(x => x.SchoolId == schoolId, default)).PlanId == SubscriptionCatalog.SchoolProId,
    "confirming a pending payment applies the exact same effect a direct success would have");
Check(await db.Set<CommercialInvoice>().AsNoTracking().AnyAsync(x => x.OrderId == orderPending.Id), "confirming a pending payment issues its invoice");

// --- 5. Storage extensions remain purchasable; school growth is independent of them ---------------------------
var beforeExtra = await extensions.ExtraCapacityAsync("School", schoolId, "Storage", default);
Check(beforeExtra == 0, "no extension purchased yet means zero extra storage capacity");
var pkgOrder = await orders.CreateExtensionOrderAsync("School", schoolId, adminUserId, Id("pkgSchoolStorage"), 2, "Monthly", now, default);
Check(pkgOrder.TotalCents == 1000, "2 packages of +50 GB storage at $5/mo each total $10.00, computed server-side");
await checkout.PayAsync(pkgOrder.Id, null, now, default);
var afterExtra = await extensions.ExtraCapacityAsync("School", schoolId, "Storage", default);
Check(afterExtra == 100, "buying 2 packages of +50 GB raises extra storage capacity to 100 GB");
Check(await entitlements.CanAddTeacher(schoolId, default), "school teacher growth is available independently of storage purchases");

// --- 6. AI credits: balance, consumption order, and the unbuilt-feature guardrail -----------------------------
var (included0, purchased0, _) = await credits.BalanceAsync("Teacher", teacherUserId, now, default);
Check(included0 == 1000, $"Teacher Pro's included AI credits are 1,000 (got {included0})");
Check(!await credits.IsPurchasableAsync("Exam", default), "an AI service with no seeded ai.ServicePricing row (Exam generation) is never purchasable");
Check(!await credits.IsPurchasableAsync("Presentation", default), "Presentation generation is likewise never purchasable - it was never seeded");
Check(await credits.IsPurchasableAsync("Chat", default), "Chat is purchasable - it is a real, seeded, implemented service");

await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, default))
{
    var refusedExam = await credits.TryConsumeAsync("Teacher", teacherUserId, "Exam", now, default);
    Check(!refusedExam, "consuming credits for an unbuilt service is refused outright, not just hidden in the UI");
    var consumedChat = await credits.TryConsumeAsync("Teacher", teacherUserId, "Chat", now, default);
    Check(consumedChat, "consuming 1 credit for a real Chat call succeeds");
    await db.SaveChangesAsync(default);
    await tx.CommitAsync(default);
}
var (included1, purchased1, _) = await credits.BalanceAsync("Teacher", teacherUserId, now, default);
Check(included1 == 999 && purchased1 == 0, $"the chat call spent 1 INCLUDED credit, not a purchased one (included={included1}, purchased={purchased1})");

CommercialOrder? creditOrder = null;
if (CommercialAiCreditPurchasePolicy.Enabled)
{
    creditOrder = await orders.CreateAiCreditOrderAsync("Teacher", teacherUserId, teacherUserId, Id("cred100"), now, default);
    Check(creditOrder.TotalCents == 100, "100 AI credits cost exactly $1.00 (100 cents), server-side");
    await checkout.PayAsync(creditOrder.Id, null, now, default);
    var (included2, purchased2, _) = await credits.BalanceAsync("Teacher", teacherUserId, now, default);
    Check(purchased2 == 100, "buying 100 credits really adds 100 to the purchased balance");

    await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, default))
    {
        for (var i = 0; i < 999; i++) await credits.TryConsumeAsync("Teacher", teacherUserId, "Chat", now, default);
        await db.SaveChangesAsync(default);
        await tx.CommitAsync(default);
    }
    var (included3, purchased3, _) = await credits.BalanceAsync("Teacher", teacherUserId, now, default);
    Check(included3 == 0 && purchased3 == 100, $"included credits are drained to zero before purchased credits are ever touched (included={included3}, purchased={purchased3})");
    await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, default))
    {
        var spillover = await credits.TryConsumeAsync("Teacher", teacherUserId, "Chat", now, default);
        Check(spillover, "once included credits are exhausted, consumption correctly spills over into purchased credits");
        await db.SaveChangesAsync(default);
        await tx.CommitAsync(default);
    }
    var (included4, purchased4, _) = await credits.BalanceAsync("Teacher", teacherUserId, now, default);
    Check(included4 == 0 && purchased4 == 99, $"the spillover charge came out of purchased credits (purchased={purchased4})");
}
else
{
    Check(purchased0 == 0 && purchased1 == 0, "credit purchases stay closed while included credits remain usable");
}

// --- 7. Refunds: seven-day window and admin approval ----------------------------------------------------------
Check(await refunds.IsWithinSevenDayWindowAsync(invoice1!.Id, now, default), "a same-day invoice is within the seven-day refund window");
var oldInvoice = new CommercialInvoice { Id = Guid.NewGuid(), OrderId = Guid.NewGuid(), OwnerKind = "Teacher", OwnerId = teacherUserId,
    InvoiceNumber = "INV-TEST-OLD", IssuedAt = now.AddDays(-10), Currency = "USD", TotalCents = 100 };
// An invoice referencing a non-existent order would violate the FK, so insert a throw-away order first.
db.Set<CommercialOrder>().Add(new CommercialOrder { Id = oldInvoice.OrderId, OwnerKind = "Teacher", OwnerId = teacherUserId,
    CreatedByUserId = teacherUserId, Status = "Paid", Currency = "USD", TotalCents = 100, CreatedAt = now.AddDays(-10), UpdatedAt = now.AddDays(-10) });
db.Set<CommercialInvoice>().Add(oldInvoice);
await db.SaveChangesAsync(default);
Check(!await refunds.IsWithinSevenDayWindowAsync(oldInvoice.Id, now, default), "a 10-day-old invoice is correctly outside the seven-day window");
bool refusedOldRefund;
try { await refunds.RequestAsync(oldInvoice.Id, teacherUserId, "too late", "SevenDayWindow", now, default); refusedOldRefund = false; }
catch (InvalidOperationException) { refusedOldRefund = true; }
Check(refusedOldRefund, "requesting a seven-day-window refund outside the window is refused");

var refundReq = await refunds.RequestAsync(invoice1.Id, teacherUserId, "Changed my mind", "SevenDayWindow", now, default);
Check(refundReq.Status == "Pending", "a valid refund request starts Pending");
bool refusedDuplicateRequest;
try { await refunds.RequestAsync(invoice1.Id, teacherUserId, "Trying again", "SevenDayWindow", now, default); refusedDuplicateRequest = false; }
catch (InvalidOperationException) { refusedDuplicateRequest = true; }
Check(refusedDuplicateRequest, "a second refund request for an invoice that already has a live (Pending) request is refused, not allowed to pile up");
var decided = await refunds.DecideAsync(refundReq.Id, adminUserId, true, 2000, "Verification: approved", now, default);
Check(decided.Status == "Approved" && decided.RefundAmountCents == 2000, "an admin can approve a refund with an amount, recorded exactly");
Check(await db.Set<CommercialAdminAudit>().AsNoTracking().AnyAsync(x => x.EntityId == refundReq.Id.ToString() && x.Action == "ApproveRefund"),
    "the refund decision is itself audited");
Check(!string.IsNullOrEmpty(decided.RefundProviderReference) && decided.RefundExecutedAt is not null,
    "approving a refund actually executes it against the payment provider and records the provider's own reference");
var teacherSubAfterRefund = await db.Set<OrbitSubscription>().AsNoTracking().SingleAsync(x => x.TeacherUserId == teacherUserId);
Check(SubscriptionCatalog.Effective(teacherSubAfterRefund, "Teacher", now).Id == SubscriptionCatalog.TeacherFreeId,
    "refunding the Teacher Pro purchase immediately reverses the entitlement it granted - the teacher is back on Free, not still Pro with money refunded");

// --- 7b. Refund execution reverses an extension-package purchase, and separately an AI-credit purchase --------
var extInvoice = await db.Set<CommercialInvoice>().AsNoTracking().SingleAsync(x => x.OrderId == pkgOrder.Id);
var extRefundReq = await refunds.RequestAsync(extInvoice.Id, adminUserId, "Verification: extension refund", "SevenDayWindow", now, default);
await refunds.DecideAsync(extRefundReq.Id, adminUserId, true, extInvoice.TotalCents, "Verification: approved", now, default);
var extraAfterRefund = await extensions.ExtraCapacityAsync("School", schoolId, "Storage", default);
Check(extraAfterRefund == 0, $"refunding the +50 GB x2 purchase cancels exactly that grant - extra capacity is back to 0 (got {extraAfterRefund})");
Check(await entitlements.CanAddTeacher(schoolId, default),
    "school teacher growth remains available after a storage extension refund");

if (creditOrder is not null)
{
    var creditInvoice = await db.Set<CommercialInvoice>().AsNoTracking().SingleAsync(x => x.OrderId == creditOrder.Id);
    var (_, purchasedBeforeCreditRefund, _) = await credits.BalanceAsync("Teacher", teacherUserId, now, default);
    var creditRefundReq = await refunds.RequestAsync(creditInvoice.Id, adminUserId, "Verification: credit refund", "SevenDayWindow", now, default);
    await refunds.DecideAsync(creditRefundReq.Id, adminUserId, true, creditInvoice.TotalCents, "Verification: approved", now, default);
    var (_, purchasedAfterCreditRefund, _) = await credits.BalanceAsync("Teacher", teacherUserId, now, default);
    Check(purchasedAfterCreditRefund == Math.Max(0, purchasedBeforeCreditRefund - 100),
        $"refunding the 100-credit purchase claws back purchased credits, clamped to what is actually left (before={purchasedBeforeCreditRefund}, after={purchasedAfterCreditRefund})");
}

// --- 7c. Real storage usage metering and quota enforcement ------------------------------------------------------
var storageBefore = await entitlements.StorageStatusAsync("Teacher", teacherUserId, now, default);
Check(storageBefore.Allowed && storageBefore.UsedBytes == 0, $"a brand-new teacher has used 0 real storage bytes (got {storageBefore.UsedBytes})");
Check(storageBefore.LimitBytes == SubscriptionCatalog.Get(SubscriptionCatalog.TeacherFreeId).Limits.StorageBytes,
    "after the plan refund above, the teacher is back on Free, so their storage limit is Free's 1 GB, not Pro's 20 GB");
var storagePkgOrder = await orders.CreateExtensionOrderAsync("Teacher", teacherUserId, teacherUserId, Id("pkgIndividualStorage"), 1, "Monthly", now, default);
await checkout.PayAsync(storagePkgOrder.Id, null, now, default);
var storageAfterPurchase = await entitlements.StorageStatusAsync("Teacher", teacherUserId, now, default);
Check(storageAfterPurchase.LimitBytes == storageBefore.LimitBytes + 10L * 1024 * 1024 * 1024,
    $"buying +10GB individual storage really raises the enforced limit by exactly 10 GB (before={storageBefore.LimitBytes}, after={storageAfterPurchase.LimitBytes})");
Check(await entitlements.CanUploadFile("Teacher", teacherUserId, storageAfterPurchase.LimitBytes + 1, now, default) == false,
    "a hypothetical upload that would exceed the real quota by even 1 byte is refused, never allowed through");
Check(await entitlements.CanUploadFile("Teacher", teacherUserId, storageAfterPurchase.LimitBytes, now, default),
    "an upload that exactly fills the remaining real headroom (not beyond it) is allowed");
Check(await entitlements.CanUploadFile("Teacher", teacherUserId, 0, now, default), "a zero-byte (or shrinking) upload is never blocked by quota");

// --- 8. Append-only enforcement on commercial history ---------------------------------------------------------
bool blockedEdit;
var toEdit = await db.Set<CommercialInvoice>().SingleAsync(x => x.Id == invoice1.Id);
try
{
    toEdit.TotalCents = 1;
    await db.SaveChangesAsync(default);
    blockedEdit = false;
}
catch (InvalidOperationException) { blockedEdit = true; }
finally
{
    // The append-only guard throws before ever calling the base SaveChanges, so EF never reverts this entry's
    // state on its own - left Modified, it would silently re-attempt (and re-fail) on every later SaveChanges
    // call for the rest of this process, against whatever shared DbContext instance ran this check.
    db.Entry(toEdit).State = EntityState.Unchanged;
}
Check(blockedEdit, "a commercial invoice cannot be edited after issuance - append-only is enforced by the DbContext, not just convention");

// --- 9. Every remaining admin-config write actually succeeds and is correctly audited --------------------------
// (SetExtensionPackagePriceAsync/SetServiceCreditsCostAsync/SetCreditPackagePriceAsync were never exercised by
// this suite before a live browser click found "SetServiceCreditsCost" (21 chars) truncated against a 20-char
// CommercialAdminAudits.Action column - fixed by widening the column to 40. Run last, since each mutates shared
// pricing config that earlier sections above assume is unchanged.
// Legacy student-capacity packages are intentionally blocked from sales; exercise the admin price-edit path on
// the active storage package instead of attempting to make an obsolete capacity package purchasable.
var extDefForPriceEdit = Id("pkgSchoolStorage");
var configAuditRun = "CommercialSystemChecks:" + Guid.NewGuid().ToString("N");
await adminConfig.SetExtensionPackagePriceAsync(adminUserId, extDefForPriceEdit, 1600, 16000, $"{configAuditRun}: extension price edit", now, default);
Check((await adminConfig.ExtensionPackagesAsync(default)).Single(x => x.Id == extDefForPriceEdit).MonthlyPriceCents == 1600,
    "SetExtensionPackagePriceAsync actually persists the new price");
var lessonPrepPricingId = (await credits.ServicePricingAsync("LessonPrep", default))!.Id;
await adminConfig.SetServiceCreditsCostAsync(adminUserId, lessonPrepPricingId, 16, $"{configAuditRun}: service cost edit", now, default);
Check((await credits.ServicePricingAsync("LessonPrep", default))!.CreditsCost == 16, "SetServiceCreditsCostAsync actually persists the new cost");
await adminConfig.SetCreditPackagePriceAsync(adminUserId, Id("cred5000"), 5100, $"{configAuditRun}: credit package price edit", now, default);
Check((await adminConfig.CreditPackagesAsync(default)).Single(x => x.Id == Id("cred5000")).PriceCents == 5100,
    "SetCreditPackagePriceAsync actually persists the new price");
Check(await db.Set<CommercialAdminAudit>().AsNoTracking().CountAsync(x =>
    x.Reason.StartsWith(configAuditRun) &&
    (x.Action == "UpdateExtensionPackage" || x.Action == "SetServiceCreditsCost" || x.Action == "SetCreditPackagePrice"), default) == 3,
    "this run's three admin-config writes land correctly named, untruncated audit rows without counting earlier runs");

Console.WriteLine($"\n{Passed} passed, {Failed} failed.");
Environment.Exit(Failed == 0 ? 0 : 1);
