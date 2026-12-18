using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Commercial;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SubscriptionsController(
    OrbitIdentityContext db,
    SubscriptionEntitlements entitlements,
    SchoolAccess schools,
    UserManager<OrbitUser> users,
    AiCreditLedgerService credits,
    CommercialOrderService orders,
    CommercialInvoiceService invoiceSvc,
    CommercialExtensionService extensions,
    CommercialRefundService refunds,
    CommercialSubscriptionLifecycleService lifecycle) : Controller
{
    [Authorize(Roles = "Teacher")]
    [HttpGet("/subscriptions/teacher")]
    public async Task<IActionResult> Teacher(CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();
        var now = DateTimeOffset.UtcNow;
        var entitlement = await entitlements.PersonalTeacher(userId, now, ct);
        if (entitlement is null) return Forbid();
        var affiliations = await (from teacher in db.Set<TeacherRecord>().AsNoTracking()
            join roster in db.Set<SchoolTeacher>().AsNoTracking() on teacher.Id equals roster.TeacherId
            join school in db.Set<Orbit.Web.Data.School>().AsNoTracking() on roster.SchoolId equals school.Id
            where teacher.UserId == userId && roster.Status == "Active" && school.Status == "Approved"
            orderby school.Name, school.Id
            select new SchoolSubscriptionLink(school.Id, school.Name)).ToListAsync(ct);
        var commercial = await LoadCommercialAsync("Teacher", userId, now, ct);
        var proPrice = await db.Set<CommercialPlanPrice>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.PlanId == SubscriptionCatalog.TeacherProId, ct);
        return View("Details", new SubscriptionDetails("باقتي الشخصية كمعلم", entitlement,
            affiliations.DistinctBy(x => x.SchoolId).ToList(), false, commercial,
            CommercialAdminConfigService.IsValidPlanPrice(proPrice)));
    }

    private async Task<CommercialSummary> LoadCommercialAsync(string ownerKind, Guid ownerId, DateTimeOffset now, CancellationToken ct)
    {
        var (includedRemaining, purchasedRemaining, includedPerPeriod) = await credits.BalanceAsync(ownerKind, ownerId, now, ct);
        var openOrder = await orders.OpenOrderAsync(ownerKind, ownerId, ct);
        var history = await invoiceSvc.HistoryAsync(ownerKind, ownerId, ct);
        var storage = await entitlements.StorageStatusAsync(ownerKind, ownerId, now, ct);
        var availablePackages = await extensions.AvailablePackagesAsync(ownerKind, ct);
        var activePurchases = await extensions.ActivePurchasesAsync(ownerKind, ownerId, ct);
        var creditPackages = CommercialAiCreditPurchasePolicy.Enabled
            ? await credits.ActivePackagesAsync(ct) : [];
        var autoRenew = await lifecycle.IsAutoRenewEnabledAsync(ownerKind, ownerId, ct);
        var refundRequests = await refunds.HistoryForOwnerAsync(ownerKind, ownerId, ct);
        return new CommercialSummary(includedRemaining, includedPerPeriod, purchasedRemaining, openOrder, history,
            storage, availablePackages, activePurchases, creditPackages, autoRenew, refundRequests);
    }

    [Authorize(Roles = "Teacher")]
    [HttpGet("/schools/{schoolId:guid}/teacher-subscription")]
    public async Task<IActionResult> SchoolTeacher(Guid schoolId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();
        var now = DateTimeOffset.UtcNow;
        var entitlement = await entitlements.SchoolTeacher(userId, schoolId, now, ct);
        if (entitlement is null) return Forbid();
        var schoolName = await db.Set<Orbit.Web.Data.School>().AsNoTracking()
            .Where(x => x.Id == schoolId).Select(x => x.Name).SingleAsync(ct);
        return View("Details", new SubscriptionDetails(
            $"باقتي ضمن {schoolName}", entitlement, [], true, null));
    }

    [Authorize(Roles = "School")]
    [HttpGet("/schools/{schoolId:guid}/subscription")]
    public async Task<IActionResult> School(Guid schoolId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();
        var activeSchoolAccount = await (from account in db.Users.AsNoTracking()
            join grant in db.UserRoles.AsNoTracking() on account.Id equals grant.UserId
            join role in db.Roles.AsNoTracking() on grant.RoleId equals role.Id
            where account.Id == userId && account.AccountStatus == "Active" &&
                  !account.MustChangePassword && role.NormalizedName == "SCHOOL"
            select account.Id).AnyAsync(ct);
        if (!activeSchoolAccount || !await schools.IsManagerAsync(schoolId, userId, ct)) return Forbid();
        var now = DateTimeOffset.UtcNow;
        var entitlement = await entitlements.School(schoolId, now, ct);
        if (entitlement is null) return NotFound();
        var commercial = await LoadCommercialAsync("School", schoolId, now, ct);
        var proPrice = await db.Set<CommercialPlanPrice>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.PlanId == SubscriptionCatalog.SchoolProId, ct);
        return View("Details", new SubscriptionDetails("باقة المدرسة", entitlement, [], false, commercial,
            CommercialAdminConfigService.IsValidPlanPrice(proPrice)));
    }

    [Authorize(Roles = "Student")]
    [HttpGet("/subscriptions/student")]
    public async Task<IActionResult> Student(CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();
        var now = DateTimeOffset.UtcNow;
        var (includedRemaining, purchasedRemaining, includedPerPeriod) = await credits.BalanceAsync("Student", userId, now, ct);
        var storage = await entitlements.StorageStatusAsync("Student", userId, now, ct);
        var storagePackages = (await extensions.AvailablePackagesAsync("Student", ct)).Where(x => x.Kind == "Storage").ToList();
        var creditPackages = CommercialAiCreditPurchasePolicy.Enabled
            ? await credits.ActivePackagesAsync(ct) : [];
        var history = await invoiceSvc.HistoryAsync("Student", userId, ct);
        return View(new StudentCommercialPage(includedRemaining, includedPerPeriod, purchasedRemaining,
            creditPackages, storage, storagePackages, history));
    }

    public sealed record StudentCommercialPage(int CreditsIncludedRemaining, int CreditsIncludedPerPeriod,
        int CreditsPurchasedRemaining, IReadOnlyList<AiCreditPackage> CreditPackages,
        SubscriptionEntitlements.StorageStatus Storage, IReadOnlyList<CommercialExtensionPackageDef> StoragePackages,
        IReadOnlyList<CommercialInvoice> Invoices);

    public sealed record SchoolSubscriptionLink(Guid SchoolId, string SchoolName);
    public sealed record CommercialSummary(int CreditsIncludedRemaining, int CreditsIncludedPerPeriod,
        int CreditsPurchasedRemaining, CommercialOrder? OpenOrder, IReadOnlyList<CommercialInvoice> Invoices,
        SubscriptionEntitlements.StorageStatus Storage,
        IReadOnlyList<CommercialExtensionPackageDef> AvailablePackages,
        IReadOnlyList<(CommercialPurchasedExtension Purchase, CommercialExtensionPackageDef Package)> ActivePurchases,
        IReadOnlyList<AiCreditPackage> CreditPackages, bool AutoRenewEnabled,
        IReadOnlyList<CommercialRefundRequest> RefundRequests);
    public sealed record SubscriptionDetails(string Title, SubscriptionEntitlement Entitlement,
        IReadOnlyList<SchoolSubscriptionLink> Schools, bool IsSchoolTeacher, CommercialSummary? Commercial,
        bool ProPriceAvailable = false);
}
