using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Commercial;
using Orbit.Web.Data;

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
    Microsoft.AspNetCore.Hosting.IWebHostEnvironment env) : Controller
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

    [HttpGet("upgrade/teacher/{planId}/{interval}")]
    [Authorize(Roles = "Teacher")]
    public async Task<IActionResult> UpgradeTeacher(string planId, string interval, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();
        var order = await orderSvc.CreatePlanUpgradeOrderAsync("Teacher", userId, userId, planId, interval, DateTimeOffset.UtcNow, ct);
        return RedirectToAction(nameof(Checkout), new { orderId = order.Id });
    }

    [HttpGet("upgrade/school/{schoolId:guid}/{planId}/{interval}")]
    [Authorize(Roles = "School")]
    public async Task<IActionResult> UpgradeSchool(Guid schoolId, string planId, string interval, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId) || !await schools.IsManagerAsync(schoolId, userId, ct)) return Forbid();
        var order = await orderSvc.CreatePlanUpgradeOrderAsync("School", schoolId, userId, planId, interval, DateTimeOffset.UtcNow, ct);
        return RedirectToAction(nameof(Checkout), new { orderId = order.Id });
    }

    [HttpGet("credits/teacher/{creditPackageId:guid}")]
    [Authorize(Roles = "Teacher")]
    public async Task<IActionResult> BuyCreditsTeacher(Guid creditPackageId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();
        var order = await orderSvc.CreateAiCreditOrderAsync("Teacher", userId, userId, creditPackageId, DateTimeOffset.UtcNow, ct);
        return RedirectToAction(nameof(Checkout), new { orderId = order.Id });
    }

    [HttpGet("credits/school/{schoolId:guid}/{creditPackageId:guid}")]
    [Authorize(Roles = "School")]
    public async Task<IActionResult> BuyCreditsSchool(Guid schoolId, Guid creditPackageId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId) || !await schools.IsManagerAsync(schoolId, userId, ct)) return Forbid();
        var order = await orderSvc.CreateAiCreditOrderAsync("School", schoolId, userId, creditPackageId, DateTimeOffset.UtcNow, ct);
        return RedirectToAction(nameof(Checkout), new { orderId = order.Id });
    }

    [HttpGet("credits/student/{creditPackageId:guid}")]
    [Authorize(Roles = "Student")]
    public async Task<IActionResult> BuyCreditsStudent(Guid creditPackageId, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();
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
        var order = await orderSvc.CreateExtensionOrderAsync("Teacher", userId, userId, packageDefId, quantity, interval, DateTimeOffset.UtcNow, ct);
        return RedirectToAction(nameof(Checkout), new { orderId = order.Id });
    }

    [HttpPost("extensions/school/{schoolId:guid}/{packageDefId:guid}")]
    [Authorize(Roles = "School")]
    public async Task<IActionResult> BuyExtensionSchool(Guid schoolId, Guid packageDefId, int quantity, string interval, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId) || !await schools.IsManagerAsync(schoolId, userId, ct)) return Forbid();
        if (quantity <= 0) return BackToReferer();
        var order = await orderSvc.CreateExtensionOrderAsync("School", schoolId, userId, packageDefId, quantity, interval, DateTimeOffset.UtcNow, ct);
        return RedirectToAction(nameof(Checkout), new { orderId = order.Id });
    }

    [HttpPost("extensions/student/{packageDefId:guid}")]
    [Authorize(Roles = "Student")]
    public async Task<IActionResult> BuyExtensionStudent(Guid packageDefId, int quantity, string interval, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var userId)) return Forbid();
        if (quantity <= 0) return BackToReferer();
        var order = await orderSvc.CreateExtensionOrderAsync("Student", userId, userId, packageDefId, quantity, interval, DateTimeOffset.UtcNow, ct);
        return RedirectToAction(nameof(Checkout), new { orderId = order.Id });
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
        // The test-scenario selector below only ever renders outside Production - see CheckoutPage.ShowTestControls
        // and Checkout.cshtml. Never a visible or reachable control for a real customer in a real deployment.
        return View(new CheckoutPage(order, lines, !env.IsProduction()));
    }

    [HttpPost("checkout/{orderId:guid}/pay")]
    public async Task<IActionResult> Pay(Guid orderId, string? testScenario, CancellationToken ct)
    {
        var order = await db.Set<CommercialOrder>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == orderId, ct);
        if (order is null || !await OwnsAsync(order.OwnerKind, order.OwnerId, ct)) return Forbid();
        // testScenario is accepted only for isolated verification of every payment branch - it has no effect
        // against a real payment gateway once one exists, since this whole provider is the simulated one. The
        // Checkout page only ever renders the picker outside Production (see ShowTestControls below), but this
        // action is the actual server-side boundary: refuse the parameter itself in Production, in case anyone
        // ever posts it directly - defense in depth, not just a hidden UI control.
        await checkout.PayAsync(orderId, env.IsProduction() ? null : testScenario, DateTimeOffset.UtcNow, ct);
        return RedirectToAction(nameof(Result), new { orderId });
    }

    [HttpGet("checkout/{orderId:guid}/result")]
    public async Task<IActionResult> Result(Guid orderId, CancellationToken ct)
    {
        var order = await db.Set<CommercialOrder>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == orderId, ct);
        if (order is null || !await OwnsAsync(order.OwnerKind, order.OwnerId, ct)) return Forbid();
        var payment = await db.Set<CommercialPayment>().AsNoTracking().SingleOrDefaultAsync(x => x.OrderId == orderId, ct);
        var invoice = await db.Set<CommercialInvoice>().AsNoTracking().SingleOrDefaultAsync(x => x.OrderId == orderId, ct);
        return View(new ResultPage(order, payment, invoice));
    }

    [HttpGet("/invoices/{invoiceId:guid}")]
    public async Task<IActionResult> Invoice(Guid invoiceId, CancellationToken ct)
    {
        var invoice = await db.Set<CommercialInvoice>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == invoiceId, ct);
        if (invoice is null || !await OwnsAsync(invoice.OwnerKind, invoice.OwnerId, ct)) return Forbid();
        var lines = await invoiceSvc.LinesAsync(invoiceId, ct);
        var now = DateTimeOffset.UtcNow;
        var withinWindow = await refundSvc.IsWithinSevenDayWindowAsync(invoiceId, now, ct);
        var existingRequest = await db.Set<CommercialRefundRequest>().AsNoTracking()
            .Where(x => x.InvoiceId == invoiceId).OrderByDescending(x => x.RequestedAt).FirstOrDefaultAsync(ct);
        return View(new InvoicePage(invoice, lines, withinWindow, existingRequest, TempData["RefundError"] as string));
    }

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
            "<p>Issued: " + invoice.IssuedAt.ToString("yyyy-MM-dd") + "</p><table>" + rows +
            "<tr class=\"total\"><td>Total</td><td style=\"text-align:end\">" + invoice.Currency + " " + Money(invoice.TotalCents) + "</td></tr></table>" +
            "<p style=\"margin-top:24px;color:#666;font-size:13px\">This price reflects what was actually charged at the time of purchase.</p></body></html>";
        Response.Headers.ContentDisposition = $"attachment; filename=\"{invoice.InvoiceNumber}.html\"";
        return Content(html, "text/html");
    }

    public sealed record CheckoutPage(CommercialOrder Order, IReadOnlyList<CommercialOrderLine> Lines, bool ShowTestControls);
    public sealed record ResultPage(CommercialOrder Order, CommercialPayment? Payment, CommercialInvoice? Invoice);
    public sealed record InvoicePage(CommercialInvoice Invoice, IReadOnlyList<CommercialInvoiceLine> Lines,
        bool WithinRefundWindow, CommercialRefundRequest? ExistingRefundRequest, string? RefundError);
}
