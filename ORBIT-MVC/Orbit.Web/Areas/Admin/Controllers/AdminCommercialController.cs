using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Localization;
using Orbit.Web.Commercial;
using Orbit.Web.Commercial.Payments.Jopacc;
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
    CommercialCurrencyRateService currencyRates, CommercialCheckoutService checkout,
    IServiceProvider serviceProvider, IStringLocalizer<CommercialAdminResource> text,
    IStringLocalizer<PublicPagesResource> planText) : Controller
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

    private static bool TryDollarsToCents(string? value, out int cents)
    {
        cents = 0;
        return decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                   CultureInfo.InvariantCulture, out var dollars) && TryDollarsToCents(dollars, out cents);
    }

    private static bool TryInvariantDecimal(string? value, out decimal parsed) =>
        decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out parsed);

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

    /// <summary>Plan names are English internally ("school-pro" is shown as "School Premium"), so an Arabic-reading
    /// admin (the console's default culture) would see them in the wrong language. Every plan name goes through the
    /// shared <see cref="PlanNames"/> helper, the same one the customer-facing pages use.</summary>
    private string DisplayName(string planId, string fallback) => PlanNames.Display(planText, planId, fallback);

    [HttpPost("plans/{planId}")]
    public async Task<IActionResult> SavePlanPrice(string planId, string? monthlyDollars, string? annualDollars,
        string reason, CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is not { } adminId) return Forbid();
        // A non-numeric submission fails model binding but, on a plain (non-[ApiController]) MVC controller,
        // does not by itself stop the action from running - checked explicitly so a bad input can never silently
        // bind to 0 and zero out a real price.
        if (!ModelState.IsValid) { TempData["CommercialError"] = "Enter valid numeric prices."; return RedirectToAction(nameof(Plans)); }
        if (planId is not (SubscriptionCatalog.TeacherProId or SubscriptionCatalog.SchoolProId))
            return BadRequest(Orbit.Web.ServerText.Say("سعر الخطط المدفوعة فقط قابل للتعديل.", "Only paid plans have an editable price."));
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
        var packages = await config.ExtensionPackagesAsync(ct);
        var purchasedIds = await db.Set<CommercialPurchasedExtension>().AsNoTracking()
            .Select(x => x.PackageDefId).Distinct().ToListAsync(ct);
        var purchased = purchasedIds.ToHashSet();
        return View(new ExtensionsVm(packages.Select(x => new ExtensionRowVm(x, purchased.Contains(x.Id))).ToList()));
    }

    [HttpPost("extensions")]
    public async Task<IActionResult> CreateStorageExtension(string appliesToOwnerKind, int quantityGb, int maxPerOwner,
        string? monthlyDollars, string? annualDollars, string reason, CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is not { } adminId) return Forbid();
        if (!TryDollarsToCents(monthlyDollars, out var monthlyCents) ||
            !TryDollarsToCents(annualDollars, out var annualCents))
        {
            TempData["CommercialError"] = text["Extensions.InvalidPrice"].Value;
            return RedirectToAction(nameof(Extensions));
        }
        try
        {
            await config.CreateStorageExtensionPackageAsync(adminId, appliesToOwnerKind, quantityGb,
                maxPerOwner, monthlyCents, annualCents, reason, DateTimeOffset.UtcNow, ct);
        }
        catch (ArgumentException) { TempData["CommercialError"] = text["Extensions.ValidationError"].Value; }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql && sql.Number is 2601 or 2627)
        { TempData["CommercialError"] = text["Extensions.Duplicate"].Value; }
        return RedirectToAction(nameof(Extensions));
    }

    [HttpPost("extensions/{packageDefId:guid}")]
    public async Task<IActionResult> SaveExtension(Guid packageDefId, string appliesToOwnerKind, int quantityGb,
        int maxPerOwner, string? monthlyDollars, string? annualDollars, bool isActive, string reason, CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is not { } adminId) return Forbid();
        if (!ModelState.IsValid) { TempData["CommercialError"] = "Enter valid numeric prices."; return RedirectToAction(nameof(Extensions)); }
        if (!TryDollarsToCents(monthlyDollars, out var monthlyCents) || !TryDollarsToCents(annualDollars, out var annualCents))
        {
            TempData["CommercialError"] = "Enter a valid non-negative price in whole cents (e.g. 5.00).";
            return RedirectToAction(nameof(Extensions));
        }
        try
        {
            await config.UpdateExtensionPackageAsync(adminId, packageDefId, appliesToOwnerKind,
                quantityGb, maxPerOwner, monthlyCents, annualCents, isActive, reason, DateTimeOffset.UtcNow, ct);
        }
        catch (ArgumentException) { TempData["CommercialError"] = text["Extensions.ValidationError"].Value; }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql && sql.Number is 2601 or 2627)
        { TempData["CommercialError"] = text["Extensions.Duplicate"].Value; }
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
    public async Task<IActionResult> SaveCreditPackagePrice(Guid packageId, string? priceDollars, string reason, CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is not { } adminId) return Forbid();
        if (!ModelState.IsValid) { TempData["CommercialError"] = "Enter a valid numeric price."; return RedirectToAction(nameof(Ai)); }
        // The price arrives as text (the browser always sends "1.00" for a number input) and is parsed invariantly,
        // exactly like the plan and extension price actions. A decimal parameter would be parsed with the Arabic
        // culture and silently misread the value.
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

    // --- JoPACC Sandbox payment provider: the admin-configurable USD->JOD rate, and manual settlement review
    // for payments the provider itself can only ever leave Pending - see JopaccPendingPaymentReconciler and
    // JopaccSandboxPaymentProvider's class docs for why this has to be a human decision, not automatic logic.

    [HttpGet("payments")]
    public async Task<IActionResult> Payments(CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is null) return Forbid();
        var rate = await currencyRates.GetRateAsync("USD", "JOD", ct);
        var pending = await db.Set<CommercialPayment>().AsNoTracking()
            .Where(x => x.Provider == "JopaccSandbox" && x.Status == "Pending")
            .OrderBy(x => x.CreatedAt)
            .Select(x => new PendingJopaccPaymentVm(x.OrderId, x.ChargedAmount, x.ChargedCurrency,
                x.LastObservedProviderStatus, x.LastObservedAt, x.CreatedAt))
            .ToListAsync(ct);
        return View(new PaymentsVm(rate, pending));
    }

    [HttpPost("payments/currency-rate")]
    public async Task<IActionResult> SaveCurrencyRate(string? rate, string reason, CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is not { } adminId) return Forbid();
        if (!ModelState.IsValid || !TryInvariantDecimal(rate, out var parsedRate) || parsedRate <= 0 ||
            parsedRate > 999999999999.999999m || decimal.Round(parsedRate, 6) != parsedRate)
        { TempData["CommercialError"] = text["Payments.CurrencyRate.Invalid"].Value; return RedirectToAction(nameof(Payments)); }
        try { await currencyRates.SetRateAsync(adminId, "USD", "JOD", parsedRate, reason, DateTimeOffset.UtcNow, ct); }
        catch (ArgumentException) { TempData["CommercialError"] = text["Payments.CurrencyRate.Invalid"].Value; }
        return RedirectToAction(nameof(Payments));
    }

    /// <summary>Asks JoPACC's status endpoint again right now, for one payment, and records what it said - it
    /// never decides Succeeded/Failed by itself, exactly like the background reconciler. Does nothing (and
    /// explains why) if the JoPACC provider is not the one currently registered.</summary>
    [HttpPost("payments/{orderId:guid}/check")]
    public async Task<IActionResult> CheckJopaccStatus(Guid orderId, CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is null) return Forbid();
        var api = serviceProvider.GetService<JopaccApiClient>();
        if (api is null) { TempData["CommercialError"] = "The JoPACC provider is not currently active."; return RedirectToAction(nameof(Payments)); }
        var payment = await db.Set<CommercialPayment>().SingleOrDefaultAsync(x => x.OrderId == orderId && x.Provider == "JopaccSandbox", ct);
        if (payment is null) return RedirectToAction(nameof(Payments));
        try
        {
            var status = await api.GetStatusAsync(payment.ProviderReference, ct);
            payment.LastObservedProviderStatus = status.TotalResult ?? "(JoPACC's response had no totalResult field)";
            payment.LastObservedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is JopaccApiException or HttpRequestException || ex is TaskCanceledException && !ct.IsCancellationRequested)
        { TempData["CommercialError"] = $"Could not reach JoPACC: {ex.Message}"; }
        return RedirectToAction(nameof(Payments));
    }

    /// <summary>The only way a JoPACC payment ever becomes Succeeded: an Admin states, by clicking this after
    /// actually checking JoPACC's own records, that settlement is verified. Nothing in this codebase infers
    /// that from a status string automatically - see docs/JOPACC-PAYMENT-INTEGRATION-PLAN-2026-12-15.md.</summary>
    [HttpPost("payments/{orderId:guid}/confirm")]
    public async Task<IActionResult> ConfirmJopaccPayment(Guid orderId, CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is not { } adminId) return Forbid();
        if (serviceProvider.GetRequiredService<Orbit.Web.Commercial.Payments.PaymentProviders>().Find("JopaccSandbox") is null ||
            !OrbitAuthentication.IsJopaccSandboxDatabase(
                db.Database.GetDbConnection().Database, db.Database.GetDbConnection().DataSource) ||
            !await db.Set<CommercialPayment>().AnyAsync(x => x.OrderId == orderId &&
                x.Provider == "JopaccSandbox" && x.Status == "Pending", ct)) return NotFound();
        await checkout.ConfirmPendingAsync(orderId, DateTimeOffset.UtcNow, ct);
        db.Add(new CommercialAdminAudit { Id = Guid.NewGuid(), AdminId = adminId, Action = "ConfirmJopaccPayment",
            EntityKind = "CommercialPayment", EntityId = orderId.ToString(),
            Reason = "Admin manually verified JoPACC settlement and confirmed the payment.", OccurredAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(ct);
        return RedirectToAction(nameof(Payments));
    }

    [HttpPost("payments/{orderId:guid}/fail")]
    public async Task<IActionResult> FailJopaccPayment(Guid orderId, string? reason, CancellationToken ct)
    {
        if (await CurrentAdminAsync(ct) is not { } adminId) return Forbid();
        // Only a pending JoPACC payment is decided by hand; a PayPal payment answers for itself.
        if (!await db.Set<CommercialPayment>().AnyAsync(x => x.OrderId == orderId &&
                x.Provider == "JopaccSandbox" && x.Status == "Pending", ct)) return NotFound();
        var finalReason = string.IsNullOrWhiteSpace(reason) ? "Marked failed by admin after manual review." : reason.Trim();
        await checkout.FailPendingAsync(orderId, finalReason, DateTimeOffset.UtcNow, ct);
        db.Add(new CommercialAdminAudit { Id = Guid.NewGuid(), AdminId = adminId, Action = "FailJopaccPayment",
            EntityKind = "CommercialPayment", EntityId = orderId.ToString(), Reason = finalReason, OccurredAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(ct);
        return RedirectToAction(nameof(Payments));
    }

    public sealed record OverviewVm(int PaidOrdersThisMonth, long RevenueCentsThisMonth, int ActivePaidSubscriptions, int PendingRefunds);
    public sealed record PlanRowVm(string PlanId, string DisplayName, CommercialPlanPrice? Price, SubscriptionLimits Limits);
    public sealed record PlansVm(IReadOnlyList<PlanRowVm> Rows);
    public sealed record ExtensionsVm(IReadOnlyList<ExtensionRowVm> Rows);
    public sealed record ExtensionRowVm(CommercialExtensionPackageDef Package, bool HasPurchases);
    public sealed record AiVm(IReadOnlyList<AiServicePricing> Services, IReadOnlyList<string> UnbuiltServiceKeys, IReadOnlyList<AiCreditPackage> Packages);
    public sealed record OrderRowVm(Guid Id, string OwnerKind, Guid OwnerId, string Status, string Currency, int TotalCents, DateTimeOffset CreatedAt);
    public sealed record InvoiceRowVm(Guid Id, string InvoiceNumber, string OwnerKind, Guid OwnerId, string Currency, int TotalCents, DateTimeOffset IssuedAt);
    public sealed record PendingRefundVm(Guid Id, string InvoiceNumber, string Currency, int InvoiceTotalCents,
        string Reason, string Kind, Guid RequestedByUserId, DateTimeOffset RequestedAt);
    public sealed record DecidedRefundVm(string InvoiceNumber, string Status, int? RefundAmountCents, string Currency, DateTimeOffset? ReviewedAt);
    public sealed record AuditRowVm(string Action, string EntityKind, string Reason, DateTimeOffset OccurredAt);
    public sealed record RefundsVm(IReadOnlyList<PendingRefundVm> Pending, IReadOnlyList<DecidedRefundVm> Decided, IReadOnlyList<AuditRowVm> Audits);
    public sealed record PendingJopaccPaymentVm(Guid OrderId, decimal? ChargedAmount, string? ChargedCurrency,
        string? LastObservedProviderStatus, DateTimeOffset? LastObservedAt, DateTimeOffset CreatedAt);
    public sealed record PaymentsVm(CommercialCurrencyRate? Rate, IReadOnlyList<PendingJopaccPaymentVm> Pending);
}
