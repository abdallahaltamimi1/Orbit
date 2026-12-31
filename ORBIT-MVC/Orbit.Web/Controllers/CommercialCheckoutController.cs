using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Commercial;
using Orbit.Web.Commercial.Payments;
using Orbit.Web.Commercial.Payments.Simulation;
using Orbit.Web.Data;
using Orbit.Web.Resources;
using Microsoft.Extensions.Localization;

namespace Orbit.Web.Controllers;

/// <summary>
/// The one checkout surface every role's "buy a plan / extension / AI credits" button leads to. Every price on
/// the resulting page was computed server-side when the order was created (CommercialOrderService) - this
/// controller never accepts a price from the request, only an orderId it then re-reads from the database.
/// </summary>
[Authorize]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("commercial")]
public sealed class CommercialCheckoutController(
    OrbitIdentityContext db, UserManager<OrbitUser> users, SchoolAccess schools,
    CommercialOrderService orderSvc, CommercialCheckoutService checkout, CommercialInvoiceService invoiceSvc,
    CommercialSubscriptionLifecycleService lifecycle, CommercialRefundService refundSvc,
    PaymentProviders providers,
    Microsoft.AspNetCore.Hosting.IWebHostEnvironment env,
    IStringLocalizer<SchoolPagesResource> text) : Controller
{
    /// <summary>Redirects back to the page a self-service purchase/toggle form was submitted from - only when
    /// that Referer is this same host (never an external site: this is not an open redirect), else a safe
    /// default. Never trusts a client-supplied "returnUrl" query/form value, which an attacker could set
    /// directly; Referer is set by the browser itself from the page that actually rendered the form.</summary>
    private IActionResult BackToReferer()
    {
        if (Request.Headers.Referer.ToString() is { Length: > 0 } referer &&
            Uri.TryCreate(referer, UriKind.Absolute, out var uri) && uri.Host == Request.Host.Host)
            return Redirect(uri.PathAndQuery);
        return Redirect("/");
    }

    private async Task<bool> OwnsAsync(string ownerKind, Guid ownerId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return false;
        if (ownerKind is "Teacher" or "Student") return userId == ownerId;
        if (ownerKind == "School") return User.IsInRole("School") && await schools.IsManagerAsync(ownerId, userId, ct);
        return false;
    }

    /// <summary>Opening one of these addresses (an old link, or coming back from sign-in) creates nothing: it leads to the
    /// plan page, whose button starts the purchase with the POST action below.</summary>
    [HttpGet("upgrade/teacher/{planId}/{interval}")]
    [Authorize(Roles = "Teacher")]
    public IActionResult UpgradeTeacherPage() => Redirect("/subscriptions/teacher");

    [HttpGet("upgrade/school/{schoolId:guid}/{planId}/{interval}")]
    [Authorize(Roles = "School")]
    public IActionResult UpgradeSchoolPage(Guid schoolId) => Redirect($"/schools/{schoolId}/subscription");

    [HttpPost("upgrade/teacher/{planId}/{interval}")]
    [Authorize(Roles = "Teacher")]
    public async Task<IActionResult> UpgradeTeacher(string planId, string interval, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();
        CommercialOrder order;
        try { order = await orderSvc.CreatePlanUpgradeOrderAsync("Teacher", userId, userId, planId, interval, DateTimeOffset.UtcNow, ct); }
        catch (InvalidOperationException) { return Conflict(text["School.Plan.PriceUnavailable"].Value); }
        return RedirectToAction(nameof(Checkout), new { orderId = order.Id });
    }

    [HttpPost("upgrade/school/{schoolId:guid}/{planId}/{interval}")]
    [Authorize(Roles = "School")]
    public async Task<IActionResult> UpgradeSchool(Guid schoolId, string planId, string interval, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId) || !await schools.IsManagerAsync(schoolId, userId, ct)) return Forbid();
        CommercialOrder order;
        try { order = await orderSvc.CreatePlanUpgradeOrderAsync("School", schoolId, userId, planId, interval, DateTimeOffset.UtcNow, ct); }
        catch (InvalidOperationException) { return Conflict(text["School.Plan.PriceUnavailable"].Value); }
        return RedirectToAction(nameof(Checkout), new { orderId = order.Id });
    }

    [HttpPost("credits/teacher/{creditPackageId:guid}")]
    [Authorize(Roles = "Teacher")]
    public async Task<IActionResult> BuyCreditsTeacher(Guid creditPackageId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();
        if (!CommercialAiCreditPurchasePolicy.Enabled) return Conflict(Orbit.Web.ServerText.Say("شراء رصيد الذكاء الاصطناعي غير متاح.", "AI credit purchasing is not available."));
        var order = await orderSvc.CreateAiCreditOrderAsync("Teacher", userId, userId, creditPackageId, DateTimeOffset.UtcNow, ct);
        return RedirectToAction(nameof(Checkout), new { orderId = order.Id });
    }

    [HttpPost("credits/school/{schoolId:guid}/{creditPackageId:guid}")]
    [Authorize(Roles = "School")]
    public async Task<IActionResult> BuyCreditsSchool(Guid schoolId, Guid creditPackageId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId) || !await schools.IsManagerAsync(schoolId, userId, ct)) return Forbid();
        if (!CommercialAiCreditPurchasePolicy.Enabled) return Conflict(Orbit.Web.ServerText.Say("شراء رصيد الذكاء الاصطناعي غير متاح.", "AI credit purchasing is not available."));
        var order = await orderSvc.CreateAiCreditOrderAsync("School", schoolId, userId, creditPackageId, DateTimeOffset.UtcNow, ct);
        return RedirectToAction(nameof(Checkout), new { orderId = order.Id });
    }

    [HttpPost("credits/student/{creditPackageId:guid}")]
    [Authorize(Roles = "Student")]
    public async Task<IActionResult> BuyCreditsStudent(Guid creditPackageId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();
        if (!CommercialAiCreditPurchasePolicy.Enabled) return Conflict(Orbit.Web.ServerText.Say("شراء رصيد الذكاء الاصطناعي غير متاح.", "AI credit purchasing is not available."));
        var order = await orderSvc.CreateAiCreditOrderAsync("Student", userId, userId, creditPackageId, DateTimeOffset.UtcNow, ct);
        return RedirectToAction(nameof(Checkout), new { orderId = order.Id });
    }

    /// <summary>Quantity 0 (the stepper's minimum) means "not buying this package" - no order is created and the
    /// customer is simply sent back to the page they were on, never an error.</summary>
    [HttpPost("extensions/teacher/{packageDefId:guid}")]
    [Authorize(Roles = "Teacher")]
    public async Task<IActionResult> BuyExtensionTeacher(Guid packageDefId, int quantity, string interval, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();
        if (quantity <= 0) return BackToReferer();
        try
        {
            var order = await orderSvc.CreateExtensionOrderAsync("Teacher", userId, userId, packageDefId, quantity, interval, DateTimeOffset.UtcNow, ct);
            return RedirectToAction(nameof(Checkout), new { orderId = order.Id });
        }
        catch (InvalidOperationException) { return Conflict(Orbit.Web.ServerText.Say("حزمة الإضافة هذه غير متاحة.", "This extension package is not available.")); }
    }

    [HttpPost("extensions/school/{schoolId:guid}/{packageDefId:guid}")]
    [Authorize(Roles = "School")]
    public async Task<IActionResult> BuyExtensionSchool(Guid schoolId, Guid packageDefId, int quantity, string interval, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId) || !await schools.IsManagerAsync(schoolId, userId, ct)) return Forbid();
        if (quantity <= 0) return BackToReferer();
        try
        {
            var order = await orderSvc.CreateExtensionOrderAsync("School", schoolId, userId, packageDefId, quantity, interval, DateTimeOffset.UtcNow, ct);
            return RedirectToAction(nameof(Checkout), new { orderId = order.Id });
        }
        catch (InvalidOperationException) { return Conflict(Orbit.Web.ServerText.Say("حزمة الإضافة هذه غير متاحة.", "This extension package is not available.")); }
    }

    [HttpPost("extensions/student/{packageDefId:guid}")]
    [Authorize(Roles = "Student")]
    public async Task<IActionResult> BuyExtensionStudent(Guid packageDefId, int quantity, string interval, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();
        if (quantity <= 0) return BackToReferer();
        try
        {
            var order = await orderSvc.CreateExtensionOrderAsync("Student", userId, userId, packageDefId, quantity, interval, DateTimeOffset.UtcNow, ct);
            return RedirectToAction(nameof(Checkout), new { orderId = order.Id });
        }
        catch (InvalidOperationException) { return Conflict(Orbit.Web.ServerText.Say("حزمة الإضافة هذه غير متاحة.", "This extension package is not available.")); }
    }

    /// <summary>The self-service "cancel automatic renewal" / "resume automatic renewal" control. Never cuts
    /// access short by itself - see CommercialSubscriptionLifecycleService.</summary>
    [HttpPost("auto-renew")]
    public async Task<IActionResult> SetAutoRenew(string ownerKind, Guid ownerId, bool autoRenew, CancellationToken ct)
    {
        if (!await OwnsAsync(ownerKind, ownerId, ct)) return Forbid();
        await lifecycle.SetAutoRenewAsync(ownerKind, ownerId, autoRenew, DateTimeOffset.UtcNow, ct);
        return BackToReferer();
    }

    /// <summary>The customer-facing "Request a refund" control on an invoice - creates the request; an Admin
    /// still has to decide it (CommercialRefundService.DecideAsync), which is the only step that actually moves
    /// money and reverses the entitlement.</summary>
    [HttpPost("invoices/{invoiceId:guid}/refund-request")]
    public async Task<IActionResult> RequestRefund(Guid invoiceId, string reason, CancellationToken ct)
    {
        var invoice = await db.Set<CommercialInvoice>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == invoiceId, ct);
        if (invoice is null || !await OwnsAsync(invoice.OwnerKind, invoice.OwnerId, ct)) return Forbid();
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();
        try
        {
            await refundSvc.RequestAsync(invoiceId, userId, reason, "SevenDayWindow", DateTimeOffset.UtcNow, ct);
        }
        catch (InvalidOperationException ex)
        {
            TempData["RefundError"] = ex.Message;
        }
        return RedirectToAction(nameof(Invoice), new { invoiceId });
    }

    [HttpGet("checkout/{orderId:guid}")]
    public async Task<IActionResult> Checkout(Guid orderId, CancellationToken ct)
    {
        var order = await db.Set<CommercialOrder>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == orderId, ct);
        if (order is null || !await OwnsAsync(order.OwnerKind, order.OwnerId, ct)) return Forbid();
        var lines = await orderSvc.LinesAsync(orderId, ct);
        if (order.Status is "Draft" or "PendingPayment" && CommercialAiCreditPurchasePolicy.HasUnavailableCredit(lines))
            return Conflict(Orbit.Web.ServerText.Say("شراء رصيد الذكاء الاصطناعي غير متاح.", "AI credit purchasing is not available."));
        if (order.Status is "Draft" or "PendingPayment" && await checkout.HasUnavailableExtensionAsync(lines, ct))
            return Conflict(Orbit.Web.ServerText.Say("لم تعد حزمة الإضافة هذه متاحة للشراء.", "This extension package is no longer purchasable."));
        // Once a payment exists there is nothing left to choose here: the result page continues, cancels or reports it.
        if (await db.Set<CommercialPayment>().AsNoTracking().AnyAsync(x => x.OrderId == orderId, ct))
            return RedirectToAction(nameof(Result), new { orderId });
        return View(PageFor(order, lines));
    }

    /// <summary>
    /// The same page for every role and every order. The test-scenario selector only renders outside Production AND only when
    /// the provider actually implements ISimulatedPaymentTestControl, which has to be chosen on purpose in Development.
    /// JoPACC is shown as coming soon and never offered, also when it is configured: older pending JoPACC payments can still be settled.
    /// </summary>
    private CheckoutPage PageFor(CommercialOrder order, IReadOnlyList<CommercialOrderLine> lines)
    {
        var options = !checkout.IsOnlinePaymentAvailable ? []
            : providers.All.Select(p => p.ProviderName).Where(name => name != PaymentProviderSelection.JopaccSandbox).ToList();
        var testControls = !env.IsProduction() && providers.Default is ISimulatedPaymentTestControl;
        return new CheckoutPage(order, lines, testControls, options,
            options.Count == 0 ? text["School.Plan.OnlinePaymentUnavailable"].Value : null);
    }

    [HttpPost("checkout/{orderId:guid}/pay")]
    public async Task<IActionResult> Pay(Guid orderId, string? testScenario, string? provider, CancellationToken ct)
    {
        var order = await db.Set<CommercialOrder>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == orderId, ct);
        if (order is null || !await OwnsAsync(order.OwnerKind, order.OwnerId, ct)) return Forbid();
        // Server-side boundary for a direct POST: a provider that is not offered on this page is refused before PayAsync,
        // so nothing is charged or activated.
        var page = PageFor(order, await orderSvc.LinesAsync(orderId, ct));
        var chosen = string.IsNullOrEmpty(provider) ? page.Options.FirstOrDefault() : page.Options.FirstOrDefault(x => x == provider);
        if (chosen is null)
        {
            Response.StatusCode = StatusCodes.Status409Conflict;
            return View("Checkout", page with { Options = [], Message = page.Message ?? text["School.Plan.OnlinePaymentUnavailable"].Value });
        }
        // testScenario only has an effect against the simulated provider. The page only renders the picker outside
        // Production, but this action is the actual boundary: the parameter itself is refused in Production.
        try { await checkout.PayAsync(orderId, env.IsProduction() ? null : testScenario, DateTimeOffset.UtcNow, ct, chosen); }
        catch (InvalidOperationException ex) when (ex.Message is
            "This extension package is no longer purchasable." or "AI credit purchasing is not available.")
        { return Conflict(ex.Message); }
        catch (PaymentProviderUnreachableException)
        {
            // Nothing was recorded or charged: the order is still an open draft and the buyer can simply try again.
            Response.StatusCode = StatusCodes.Status502BadGateway;
            return View("Checkout", page with { Message = text["School.Plan.ProviderUnreachable"].Value });
        }
        return await SettleAsync(orderId, cancel: false, openProviderPage: true, ct);
    }

    /// <summary>PayPal sends the buyer back here after approval. Nothing in the address is trusted: the stored PayPal order is
    /// looked up, captured and verified with PayPal itself, so opening this address by hand can never activate a plan.</summary>
    [HttpGet("checkout/{orderId:guid}/paypal-return")]
    public Task<IActionResult> PayPalReturn(Guid orderId, CancellationToken ct) => OwnerSettleAsync(orderId, false, false, ct);

    /// <summary>Continues a payment the buyer left open: back to PayPal's page, or straight to the result if it is already approved.</summary>
    [HttpPost("checkout/{orderId:guid}/continue")]
    public Task<IActionResult> ContinuePayment(Guid orderId, CancellationToken ct) => OwnerSettleAsync(orderId, false, true, ct);

    [HttpPost("checkout/{orderId:guid}/cancel")]
    public Task<IActionResult> CancelPayment(Guid orderId, CancellationToken ct) => OwnerSettleAsync(orderId, true, false, ct);

    private async Task<IActionResult> OwnerSettleAsync(Guid orderId, bool cancel, bool openProviderPage, CancellationToken ct)
    {
        var order = await db.Set<CommercialOrder>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == orderId, ct);
        if (order is null || !await OwnsAsync(order.OwnerKind, order.OwnerId, ct)) return Forbid();
        if (!await db.Set<CommercialPayment>().AsNoTracking().AnyAsync(x => x.OrderId == orderId, ct))
            return RedirectToAction(nameof(Checkout), new { orderId });
        return await SettleAsync(orderId, cancel, openProviderPage, ct);
    }

    private async Task<IActionResult> SettleAsync(Guid orderId, bool cancel, bool openProviderPage, CancellationToken ct)
    {
        try
        {
            var settled = await checkout.SettleRedirectAsync(orderId, cancel, DateTimeOffset.UtcNow, ct);
            if (openProviderPage && settled.ApprovalUrl is { } approval) return Redirect(approval);
        }
        catch (PaymentProviderUnreachableException) { TempData["PaymentNotice"] = text["School.Plan.ProviderUnreachable"].Value; }
        return RedirectToAction(nameof(Result), new { orderId });
    }

    [HttpGet("checkout/{orderId:guid}/result")]
    public async Task<IActionResult> Result(Guid orderId, CancellationToken ct)
    {
        var order = await db.Set<CommercialOrder>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == orderId, ct);
        if (order is null || !await OwnsAsync(order.OwnerKind, order.OwnerId, ct)) return Forbid();
        var payment = await db.Set<CommercialPayment>().AsNoTracking().SingleOrDefaultAsync(x => x.OrderId == orderId, ct);
        var invoice = await db.Set<CommercialInvoice>().AsNoTracking().SingleOrDefaultAsync(x => x.OrderId == orderId, ct);
        if (payment is null && order.Status == "Draft") return RedirectToAction(nameof(Checkout), new { orderId });
        ViewData["DemoSettle"] = DemoSettleAllowed(payment);
        ViewData["RedirectPending"] = payment is { Status: "Pending" } && providers.Find(payment.Provider) is IRedirectPaymentProvider;
        var orderLines = await orderSvc.LinesAsync(orderId, ct);
        ReceiptExperienceModel? receipt = null;
        if (invoice is not null)
        {
            receipt = new ReceiptExperienceModel(invoice, await invoiceSvc.LinesAsync(invoice.Id, ct), payment,
                await IsTestPaymentAsync(invoice.OrderId, ct), orderLines);
        }
        return View(new ResultPage(order, payment, invoice, orderLines, receipt));
    }

    /// <summary>
    /// Demo only: the owner settles their OWN pending payment of the SIMULATED provider (the "Payment pending" test scenario), so a
    /// demonstration never stays stuck in an unrecoverable pending state. Refused in Production, for any real provider, for anything
    /// but a pending simulated payment, and for anyone but the order's owner. Uses the same settle paths a real provider callback uses.
    /// </summary>
    [HttpPost("checkout/{orderId:guid}/demo-settle")]
    public async Task<IActionResult> DemoSettle(Guid orderId, string? outcome, CancellationToken ct)
    {
        if (outcome is not ("succeed" or "fail")) return BadRequest();
        var order = await db.Set<CommercialOrder>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == orderId, ct);
        if (order is null || !await OwnsAsync(order.OwnerKind, order.OwnerId, ct)) return Forbid();
        var payment = await db.Set<CommercialPayment>().AsNoTracking().SingleOrDefaultAsync(x => x.OrderId == orderId, ct);
        if (!DemoSettleAllowed(payment)) return NotFound();
        if (outcome == "succeed") await checkout.ConfirmPendingAsync(orderId, DateTimeOffset.UtcNow, ct);
        else await checkout.FailPendingAsync(orderId, "Demo payment marked as failed by its owner.", DateTimeOffset.UtcNow, ct);
        return RedirectToAction(nameof(Result), new { orderId });
    }

    private bool DemoSettleAllowed(CommercialPayment? payment) =>
        !env.IsProduction() && providers.Default is SimulatedPaymentProvider &&
        payment is { Provider: Orbit.Web.Commercial.Payments.PaymentProviderSelection.Simulated, Status: "Pending" };

    [HttpGet("/invoices/{invoiceId:guid}")]
    public async Task<IActionResult> Invoice(Guid invoiceId, CancellationToken ct)
    {
        var invoice = await db.Set<CommercialInvoice>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == invoiceId, ct);
        if (invoice is null || !await OwnsAsync(invoice.OwnerKind, invoice.OwnerId, ct)) return Forbid();
        var lines = await invoiceSvc.LinesAsync(invoiceId, ct);
        var orderLines = await orderSvc.LinesAsync(invoice.OrderId, ct);
        var payment = await db.Set<CommercialPayment>().AsNoTracking().SingleOrDefaultAsync(x => x.OrderId == invoice.OrderId, ct);
        var now = DateTimeOffset.UtcNow;
        var withinWindow = await refundSvc.IsWithinSevenDayWindowAsync(invoiceId, now, ct);
        var existingRequest = await db.Set<CommercialRefundRequest>().AsNoTracking()
            .Where(x => x.InvoiceId == invoiceId).OrderByDescending(x => x.RequestedAt).FirstOrDefaultAsync(ct);
        var isTestPayment = await IsTestPaymentAsync(invoice.OrderId, ct);
        return View(new InvoicePage(invoice, lines, withinWindow, existingRequest, TempData["RefundError"] as string)
        {
            TestPayment = isTestPayment,
            Payment = payment,
            OrderLines = orderLines
        });
    }

    /// <summary>No payment provider of ORBIT takes real money yet, so an invoice of one of these says that it was a test.</summary>
    private Task<bool> IsTestPaymentAsync(Guid orderId, CancellationToken ct) => db.Set<CommercialPayment>().AnyAsync(x => x.OrderId == orderId &&
        (x.Provider == PaymentProviderSelection.PayPalSandbox || x.Provider == PaymentProviderSelection.JopaccSandbox || x.Provider == PaymentProviderSelection.Simulated), ct);

    /// <summary>A genuinely downloadable, self-contained invoice document - not a PDF (no new dependency added
    /// for this phase), but a real file the browser saves and can print to PDF itself, never just the same page
    /// re-rendered inline.</summary>
    [HttpGet("/invoices/{invoiceId:guid}/download")]
    public async Task<IActionResult> InvoiceDownload(Guid invoiceId, CancellationToken ct)
    {
        var invoice = await db.Set<CommercialInvoice>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == invoiceId, ct);
        if (invoice is null || !await OwnsAsync(invoice.OwnerKind, invoice.OwnerId, ct)) return Forbid();
        var lines = await invoiceSvc.LinesAsync(invoiceId, ct);
        string Money(int cents) => (cents / 100m).ToString("0.00");
        var rows = string.Join("", lines.Select(line =>
            $"<tr><td>{System.Net.WebUtility.HtmlEncode(line.Description)}{(line.Quantity > 1 ? $" × {line.Quantity}" : "")}</td>" +
            $"<td style=\"text-align:end\">{invoice.Currency} {Money(line.LineTotalCents)}</td></tr>"));
        const string style = "body{font-family:Arial,sans-serif;padding:32px;color:#1a1a1a}table{width:100%;border-collapse:collapse;margin-top:16px}" +
            "td{padding:8px 4px;border-bottom:1px solid #ddd}.total{font-weight:700;border-top:2px solid #333}";
        var html = "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>" + invoice.InvoiceNumber + "</title>" +
            "<style>" + style + "</style></head><body><h1>" + invoice.InvoiceNumber + "</h1>" +
            (await IsTestPaymentAsync(invoice.OrderId, ct) ? "<p><strong>TEST PAYMENT / دفعة تجريبية. No real money was charged.</strong></p>" : "") +
            "<p>Issued: " + invoice.IssuedAt.ToString("yyyy-MM-dd") + "</p><table>" + rows +
            "<tr class=\"total\"><td>Total</td><td style=\"text-align:end\">" + invoice.Currency + " " + Money(invoice.TotalCents) + "</td></tr></table>" +
            "<p style=\"margin-top:24px;color:#666;font-size:13px\">This price reflects what was actually charged at the time of purchase.</p></body></html>";
        Response.Headers.ContentDisposition = $"attachment; filename=\"{invoice.InvoiceNumber}.html\"";
        return Content(html, "text/html");
    }

    /// <param name="Options">Names of the providers that can take this payment now.</param>
    public sealed record CheckoutPage(CommercialOrder Order, IReadOnlyList<CommercialOrderLine> Lines, bool ShowTestControls,
        IReadOnlyList<string> Options, string? Message);
    public sealed record ResultPage(CommercialOrder Order, CommercialPayment? Payment, CommercialInvoice? Invoice,
        IReadOnlyList<CommercialOrderLine> Lines, ReceiptExperienceModel? Receipt);
    public sealed record ReceiptExperienceModel(CommercialInvoice Invoice, IReadOnlyList<CommercialInvoiceLine> Lines,
        CommercialPayment? Payment, bool TestPayment, IReadOnlyList<CommercialOrderLine> OrderLines);
    public sealed record InvoicePage(CommercialInvoice Invoice, IReadOnlyList<CommercialInvoiceLine> Lines,
        bool WithinRefundWindow, CommercialRefundRequest? ExistingRefundRequest, string? RefundError)
    {
        public bool TestPayment { get; init; }
        public CommercialPayment? Payment { get; init; }
        public IReadOnlyList<CommercialOrderLine> OrderLines { get; init; } = [];
    }
}
