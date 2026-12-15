using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Orbit.Web.Commercial;
using Orbit.Web.Data;
using Orbit.Web.Resources;

namespace Orbit.Web.Areas.Admin.Controllers;

/// <summary>
/// The Admin commercial console: plan/package/AI pricing, orders, invoices, refunds and the commercial audit
/// trail. Every read here queries the real commercial tables directly (there is no separate "admin reporting"
/// service - these are plain, narrow LINQ queries); every write goes through the same services the rest of
/// Phase 4 already uses and already verified (CommercialAdminConfigService, CommercialRefundService), so this
/// controller adds no new business logic of its own - it is a thin, honest view over what already exists.
/// </summary>
[Area("Admin")]
[Authorize(Roles = "Admin")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("admin/commercial")]
public sealed class AdminCommercialController(OrbitIdentityContext db, UserManager<OrbitUser> users,
    CommercialAdminConfigService config, CommercialRefundService refundSvc,
    IStringLocalizer<CommercialAdminResource> text) : Controller
{
    /// <summary>Same "active admin" check every other Admin controller in this app uses (see
    /// AdminSubscriptionActionsController.ActiveAdmins) - reused verbatim, not reinvented.</summary>
    private IQueryable<Guid> ActiveAdmins(Guid id) =>
        from account in db.Users
        join grant in db.UserRoles on account.Id equals grant.UserId
        join role in db.Roles on grant.RoleId equals role.Id
        where account.Id == id && account.AccountStatus == "Active" &&
              !account.MustChangePassword && role.NormalizedName == "ADMIN"
        select account.Id;

    private async Task<Guid?> CurrentAdminAsync(CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var adminId) || !await ActiveAdmins(adminId).AnyAsync(ct))
            return null;
        return adminId;
    }

    /// <summary>Converts an admin-typed dollar amount to whole cents, refusing (rather than silently truncating)
    /// anything that is not a whole number of cents or is negative.</summary>
    private static bool TryDollarsToCents(decimal dollars, out int cents)
    {
        cents = 0;
        if (dollars < 0) return false;
        var exact = dollars * 100m;
        if (exact != decimal.Truncate(exact) || exact > int.MaxValue) return false;
        cents = (int)exact;
        return true;
    }

    [HttpGet("")]
    public IActionResult Index() => RedirectToAction(nameof(Overview));

    [HttpGet("overview")]
    public async Task<IActionResult> Overview(CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is null) return Forbid();
        var now = DateTimeOffset.UtcNow;
        var (monthStart, monthEnd) = SubscriptionCatalog.UtcMonthBounds(now);
        var paidOrdersThisMonth = db.Set<CommercialOrder>().AsNoTracking()
            .Where(x => x.Status == "Paid" && x.UpdatedAt >= monthStart && x.UpdatedAt < monthEnd);
        var paidCount = await paidOrdersThisMonth.CountAsync(ct);
        var revenueThisMonth = await paidOrdersThisMonth.SumAsync(x => (long)x.TotalCents, ct);
        var activeSubs = await db.Set<OrbitSubscription>().AsNoTracking()
            .CountAsync(x => (x.PlanId == SubscriptionCatalog.TeacherProId || x.PlanId == SubscriptionCatalog.SchoolProId)
                && x.ProExpiresAt != null && x.ProExpiresAt > now, ct);
        var pendingRefunds = await db.Set<CommercialRefundRequest>().AsNoTracking().CountAsync(x => x.Status == "Pending", ct);
        return View(new OverviewVm(paidCount, revenueThisMonth, activeSubs, pendingRefunds));
    }

    [HttpGet("plans")]
    public async Task<IActionResult> Plans(CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is null) return Forbid();
        var prices = (await config.PlanPricesAsync(ct)).ToDictionary(x => x.PlanId);
        var rows = SubscriptionCatalog.All
            .Where(plan => plan.Id is SubscriptionCatalog.TeacherFreeId or SubscriptionCatalog.TeacherProId
                or SubscriptionCatalog.SchoolFreeId or SubscriptionCatalog.SchoolProId)
            .Select(plan => new PlanRowVm(plan.Id, DisplayName(plan.Id, plan.Name),
                prices.TryGetValue(plan.Id, out var price) ? price : null, plan.Limits))
            .OrderBy(row => row.PlanId).ToList();
        return View(new PlansVm(rows));
    }

    /// <summary>"School Premium" is the approved customer-facing rename of the internal "school-pro" plan - the
    /// one place this name must never be a hardcoded English literal, since an Arabic-reading admin (the
    /// console's default culture) would otherwise see it in the wrong language.</summary>
    private string DisplayName(string planId, string fallback) =>
        planId == SubscriptionCatalog.SchoolProId ? text["Plans.SchoolPremiumName"].Value : fallback;

    [HttpPost("plans/{planId}")]
    public async Task<IActionResult> SavePlanPrice(string planId, decimal monthlyDollars, decimal annualDollars,
        string reason, CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is not { } adminId) return Forbid();
        // A non-numeric submission fails model binding but, on a plain (non-[ApiController]) MVC controller,
        // does not by itself stop the action from running - checked explicitly so a bad input can never silently
        // bind to 0 and zero out a real price.
        if (!ModelState.IsValid) { TempData["CommercialError"] = "Enter valid numeric prices."; return RedirectToAction(nameof(Plans)); }
        if (planId is not (SubscriptionCatalog.TeacherProId or SubscriptionCatalog.SchoolProId))
            return BadRequest("Only paid plans have an editable price.");
        if (!TryDollarsToCents(monthlyDollars, out var monthlyCents) || !TryDollarsToCents(annualDollars, out var annualCents))
        {
            TempData["CommercialError"] = "Enter a valid non-negative price in whole cents (e.g. 20.00).";
            return RedirectToAction(nameof(Plans));
        }
        try { await config.SetPlanPriceAsync(adminId, planId, monthlyCents, annualCents, reason, DateTimeOffset.UtcNow, ct); }
        catch (ArgumentException ex) { TempData["CommercialError"] = ex.Message; }
        return RedirectToAction(nameof(Plans));
    }

    [HttpGet("extensions")]
    public async Task<IActionResult> Extensions(CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is null) return Forbid();
        return View(await config.ExtensionPackagesAsync(ct));
    }

    [HttpPost("extensions/{packageDefId:guid}")]
    public async Task<IActionResult> SaveExtensionPrice(Guid packageDefId, decimal monthlyDollars, decimal annualDollars,
        string reason, CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is not { } adminId) return Forbid();
        if (!ModelState.IsValid) { TempData["CommercialError"] = "Enter valid numeric prices."; return RedirectToAction(nameof(Extensions)); }
        if (!TryDollarsToCents(monthlyDollars, out var monthlyCents) || !TryDollarsToCents(annualDollars, out var annualCents))
        {
            TempData["CommercialError"] = "Enter a valid non-negative price in whole cents (e.g. 5.00).";
            return RedirectToAction(nameof(Extensions));
        }
        try { await config.SetExtensionPackagePriceAsync(adminId, packageDefId, monthlyCents, annualCents, reason, DateTimeOffset.UtcNow, ct); }
        catch (ArgumentException ex) { TempData["CommercialError"] = ex.Message; }
        return RedirectToAction(nameof(Extensions));
    }

    private static readonly string[] KnownUnbuiltServices = ["Exam", "Presentation", "FileAnalysis"];

    [HttpGet("ai")]
    public async Task<IActionResult> Ai(CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is null) return Forbid();
        var services = await config.AllServicePricingAsync(ct);
        var packages = await config.CreditPackagesAsync(ct);
        return View(new AiVm(services, KnownUnbuiltServices, packages));
    }

    [HttpPost("ai/service/{servicePricingId:guid}")]
    public async Task<IActionResult> SaveServiceCost(Guid servicePricingId, int creditsCost, string reason, CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is not { } adminId) return Forbid();
        if (!ModelState.IsValid) { TempData["CommercialError"] = "Enter a valid whole number of credits."; return RedirectToAction(nameof(Ai)); }
        try { await config.SetServiceCreditsCostAsync(adminId, servicePricingId, creditsCost, reason, DateTimeOffset.UtcNow, ct); }
        catch (ArgumentOutOfRangeException) { TempData["CommercialError"] = "Credits cost must be a positive whole number."; }
        catch (ArgumentException ex) { TempData["CommercialError"] = ex.Message; }
        return RedirectToAction(nameof(Ai));
    }

    [HttpPost("ai/package/{packageId:guid}")]
    public async Task<IActionResult> SaveCreditPackagePrice(Guid packageId, decimal priceDollars, string reason, CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is not { } adminId) return Forbid();
        if (!ModelState.IsValid) { TempData["CommercialError"] = "Enter a valid numeric price."; return RedirectToAction(nameof(Ai)); }
        if (!TryDollarsToCents(priceDollars, out var priceCents))
        {
            TempData["CommercialError"] = "Enter a valid non-negative price in whole cents (e.g. 1.00).";
            return RedirectToAction(nameof(Ai));
        }
        try { await config.SetCreditPackagePriceAsync(adminId, packageId, priceCents, reason, DateTimeOffset.UtcNow, ct); }
        catch (ArgumentException ex) { TempData["CommercialError"] = ex.Message; }
        return RedirectToAction(nameof(Ai));
    }

    [HttpGet("orders")]
    public async Task<IActionResult> Orders(CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is null) return Forbid();
        var rows = await db.Set<CommercialOrder>().AsNoTracking()
            .OrderByDescending(x => x.CreatedAt).Take(50)
            .Select(x => new OrderRowVm(x.Id, x.OwnerKind, x.OwnerId, x.Status, x.Currency, x.TotalCents, x.CreatedAt))
            .ToListAsync(ct);
        return View(rows);
    }

    [HttpGet("invoices")]
    public async Task<IActionResult> Invoices(CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is null) return Forbid();
        var rows = await db.Set<CommercialInvoice>().AsNoTracking()
            .OrderByDescending(x => x.IssuedAt).Take(50)
            .Select(x => new InvoiceRowVm(x.Id, x.InvoiceNumber, x.OwnerKind, x.OwnerId, x.Currency, x.TotalCents, x.IssuedAt))
            .ToListAsync(ct);
        return View(rows);
    }

    [HttpGet("refunds")]
    public async Task<IActionResult> Refunds(CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is null) return Forbid();
        var pending = await (from request in db.Set<CommercialRefundRequest>().AsNoTracking()
                             join invoice in db.Set<CommercialInvoice>().AsNoTracking() on request.InvoiceId equals invoice.Id
                             where request.Status == "Pending"
                             orderby request.RequestedAt
                             select new PendingRefundVm(request.Id, invoice.InvoiceNumber, invoice.Currency,
                                 invoice.TotalCents, request.Reason, request.Kind, request.RequestedByUserId, request.RequestedAt))
            .ToListAsync(ct);
        var decided = await (from request in db.Set<CommercialRefundRequest>().AsNoTracking()
                             join invoice in db.Set<CommercialInvoice>().AsNoTracking() on request.InvoiceId equals invoice.Id
                             where request.Status != "Pending"
                             orderby request.ReviewedAt descending
                             select new DecidedRefundVm(invoice.InvoiceNumber, request.Status, request.RefundAmountCents,
                                 invoice.Currency, request.ReviewedAt))
            .Take(20).ToListAsync(ct);
        var audits = await db.Set<CommercialAdminAudit>().AsNoTracking()
            .OrderByDescending(x => x.OccurredAt).Take(50)
            .Select(x => new AuditRowVm(x.Action, x.EntityKind, x.Reason, x.OccurredAt))
            .ToListAsync(ct);
        return View(new RefundsVm(pending, decided, audits));
    }

    [HttpPost("refunds/{requestId:guid}/decide")]
    public async Task<IActionResult> DecideRefund(Guid requestId, bool approve, decimal? refundAmountDollars,
        string adminReason, CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is not { } adminId) return Forbid();
        if (!ModelState.IsValid) { TempData["CommercialError"] = "Enter a valid refund amount."; return RedirectToAction(nameof(Refunds)); }
        int? refundCents = null;
        if (approve && refundAmountDollars is { } dollars)
        {
            if (!TryDollarsToCents(dollars, out var cents))
            {
                TempData["CommercialError"] = "Enter a valid non-negative refund amount in whole cents.";
                return RedirectToAction(nameof(Refunds));
            }
            refundCents = cents;
        }
        try
        {
            await refundSvc.DecideAsync(requestId, adminId, approve, refundCents, adminReason, DateTimeOffset.UtcNow, ct);
        }
        catch (InvalidOperationException ex)
        {
            TempData["CommercialError"] = ex.Message;
        }
        return RedirectToAction(nameof(Refunds));
    }

    public sealed record OverviewVm(int PaidOrdersThisMonth, long RevenueCentsThisMonth, int ActivePaidSubscriptions, int PendingRefunds);
    public sealed record PlanRowVm(string PlanId, string DisplayName, CommercialPlanPrice? Price, SubscriptionLimits Limits);
    public sealed record PlansVm(IReadOnlyList<PlanRowVm> Rows);
    public sealed record AiVm(IReadOnlyList<AiServicePricing> Services, IReadOnlyList<string> UnbuiltServiceKeys, IReadOnlyList<AiCreditPackage> Packages);
    public sealed record OrderRowVm(Guid Id, string OwnerKind, Guid OwnerId, string Status, string Currency, int TotalCents, DateTimeOffset CreatedAt);
    public sealed record InvoiceRowVm(Guid Id, string InvoiceNumber, string OwnerKind, Guid OwnerId, string Currency, int TotalCents, DateTimeOffset IssuedAt);
    public sealed record PendingRefundVm(Guid Id, string InvoiceNumber, string Currency, int InvoiceTotalCents,
        string Reason, string Kind, Guid RequestedByUserId, DateTimeOffset RequestedAt);
    public sealed record DecidedRefundVm(string InvoiceNumber, string Status, int? RefundAmountCents, string Currency, DateTimeOffset? ReviewedAt);
    public sealed record AuditRowVm(string Action, string EntityKind, string Reason, DateTimeOffset OccurredAt);
    public sealed record RefundsVm(IReadOnlyList<PendingRefundVm> Pending, IReadOnlyList<DecidedRefundVm> Decided, IReadOnlyList<AuditRowVm> Audits);
}
