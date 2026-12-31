using System.Data;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Commercial.Payments;
using Orbit.Web.Commercial.Payments.Simulation;
using Orbit.Web.Data;

namespace Orbit.Web.Commercial;

/// <summary>
/// The one place an order is ever charged and its effect (plan activation, an extension package, or AI credits)
/// is ever applied. Everything happens inside a single Serializable transaction with the order row locked first,
/// so a double-submitted "Pay" click can never charge twice or apply an effect twice - the unique index on
/// CommercialPayments.OrderId is the hard backstop if two requests somehow race past the lock.
///
/// Depends only on the provider-neutral <see cref="IPaymentProvider"/>. testScenario is an application-level
/// verification affordance, not part of that interface: it only has any effect when the resolved provider also
/// happens to implement <see cref="ISimulatedPaymentTestControl"/> (today, only SimulatedPaymentProvider does).
/// A real gateway implementation never implements that interface, so testScenario is silently inert against
/// it - there is no code path by which a production payment could be steered by this parameter.
/// </summary>
public sealed class CommercialCheckoutService(OrbitIdentityContext db, PaymentProviders providers,
    SubscriptionActivationService activation, AiCreditLedgerService credits, CommercialInvoiceService invoices,
    ILogger<CommercialCheckoutService> logger)
{
    public Task<bool> HasUnavailableExtensionAsync(IReadOnlyList<CommercialOrderLine> lines, CancellationToken ct) =>
        CommercialExtensionPolicy.HasUnavailableExtensionAsync(db, lines, ct);

    /// <summary>Shown (and thrown) when no real payment provider is configured outside development.</summary>
    public const string OnlinePaymentUnavailableMessage = "Online payment is not available.";

    /// <summary>True when a payment can actually be taken. False only for <see cref="UnavailablePaymentProvider"/>,
    /// which is what production gets until a real gateway is configured (see PaymentProviderSelection).</summary>
    public bool IsOnlinePaymentAvailable => providers.Default is not UnavailablePaymentProvider;

    /// <param name="providerName">The buyer's choice among the configured providers; null means the default one.</param>
    public async Task<CommercialPayment> PayAsync(Guid orderId, string? testScenario, DateTimeOffset now, CancellationToken ct,
        string? providerName = null)
    {
        // Fail closed first, before any transaction, lock or row: with no real provider configured, nothing is
        // charged, recorded, activated or invoiced.
        if (!IsOnlinePaymentAvailable)
            throw new InvalidOperationException(OnlinePaymentUnavailableMessage);
        var provider = providerName is null ? providers.Default : providers.Find(providerName)
            ?? throw new InvalidOperationException(OnlinePaymentUnavailableMessage);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        await db.Database.SqlQuery<int>(
            $"SELECT 1 AS [Value] FROM dbo.CommercialOrders WITH (UPDLOCK,HOLDLOCK) WHERE Id={orderId}").ToListAsync(ct);

        var existingPayment = await db.Set<CommercialPayment>().AsNoTracking().SingleOrDefaultAsync(x => x.OrderId == orderId, ct);
        if (existingPayment is not null)
        {
            // Idempotent: a retry of an already-processed order (succeeded, failed or cancelled) just returns
            // what already happened - it never charges or applies the effect a second time.
            await tx.CommitAsync(ct);
            return existingPayment;
        }

        var order = await db.Set<CommercialOrder>().SingleOrDefaultAsync(x => x.Id == orderId, ct)
            ?? throw new InvalidOperationException("Order not found.");
        if (order.Status is not ("Draft" or "PendingPayment"))
            throw new InvalidOperationException("Order is not payable.");
        var lines = await db.Set<CommercialOrderLine>().AsNoTracking().Where(x => x.OrderId == orderId).ToListAsync(ct);
        if (CommercialAiCreditPurchasePolicy.HasUnavailableCredit(lines))
            throw new InvalidOperationException("AI credit purchasing is not available.");
        if (await HasUnavailableExtensionAsync(lines, ct))
            throw new InvalidOperationException("This extension package is no longer purchasable.");

        if (!string.IsNullOrEmpty(testScenario) && provider is ISimulatedPaymentTestControl sim)
            sim.ForceNextOutcome(orderId, testScenario);
        var charge = await provider.ChargeAsync(orderId, order.TotalCents, order.Currency, ct);
        var payment = new CommercialPayment
        {
            Id = Guid.NewGuid(), OrderId = orderId, Provider = provider.ProviderName,
            ProviderReference = charge.ProviderReference, FailureReason = charge.FailureReason, CreatedAt = now,
            ChargedAmount = charge.ChargedAmount, ChargedCurrency = charge.ChargedCurrency,
            ExchangeRateApplied = charge.ExchangeRateApplied
        };
        db.Add(payment);

        switch (charge.Outcome)
        {
            case PaymentOutcome.Succeeded:
                payment.Status = "Succeeded";
                payment.CompletedAt = now;
                order.Status = "Paid";
                await ApplyEffectAsync(order, lines, now, ct);
                var invoice = await invoices.IssueAsync(order, lines, now, ct);
                _ = invoice;
                break;
            case PaymentOutcome.Pending:
                payment.Status = "Pending";
                order.Status = "PendingPayment";
                break;
            case PaymentOutcome.Failed:
                payment.Status = "Failed";
                payment.CompletedAt = now;
                order.Status = "Failed";
                break;
            default: // Cancelled
                payment.Status = "Cancelled";
                payment.CompletedAt = now;
                order.Status = "Cancelled";
                break;
        }
        order.UpdatedAt = now;

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return payment;
    }

    /// <summary>For the Pending case only: a later confirmation (e.g. a bank transfer clearing) completes the
    /// same effect-application path a Succeeded charge would have taken. Kept separate from PayAsync so a second
    /// "Pay" click on a pending order cannot be confused with confirming it.</summary>
    public async Task<CommercialPayment> ConfirmPendingAsync(Guid orderId, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await db.Database.SqlQuery<int>(
            $"SELECT 1 AS [Value] FROM dbo.CommercialOrders WITH (UPDLOCK,HOLDLOCK) WHERE Id={orderId}").ToListAsync(ct);
        var payment = await db.Set<CommercialPayment>().SingleOrDefaultAsync(x => x.OrderId == orderId, ct)
            ?? throw new InvalidOperationException("No payment found for this order.");
        var provider = providers.Find(payment.Provider);
        if (payment.Provider == PaymentProviderSelection.JopaccSandbox &&
            (provider is null || !OrbitAuthentication.IsJopaccSandboxDatabase(
                 db.Database.GetDbConnection().Database, db.Database.GetDbConnection().DataSource)))
            throw new InvalidOperationException("JoPACC Sandbox confirmation is restricted to the approved sandbox databases.");
        // PayPal answers for itself: only SettleRedirectAsync, which checks the capture with PayPal, may complete one.
        if (payment.Provider == PaymentProviderSelection.PayPalSandbox)
            throw new InvalidOperationException("A PayPal payment is completed only by its verified capture.");
        // A simulated payment may only ever be confirmed where the simulated provider itself is running, so a
        // simulated record copied into another environment can never activate a paid plan there.
        if (payment.Provider == PaymentProviderSelection.Simulated && provider is not SimulatedPaymentProvider)
            throw new InvalidOperationException("A simulated payment cannot be confirmed in this environment.");
        if (payment.Status != "Pending")
        {
            await tx.CommitAsync(ct);
            return payment;
        }
        var order = await db.Set<CommercialOrder>().SingleAsync(x => x.Id == orderId, ct);
        var lines = await db.Set<CommercialOrderLine>().AsNoTracking().Where(x => x.OrderId == orderId).ToListAsync(ct);
        if (CommercialAiCreditPurchasePolicy.HasUnavailableCredit(lines))
            throw new InvalidOperationException("AI credit purchasing is not available.");
        if (await HasUnavailableExtensionAsync(lines, ct))
            throw new InvalidOperationException("This extension package is no longer purchasable.");
        await CompleteAsync(payment, order, lines, now, ct);
        await tx.CommitAsync(ct);
        return payment;
    }

    private async Task CompleteAsync(CommercialPayment payment, CommercialOrder order, IReadOnlyList<CommercialOrderLine> lines,
        DateTimeOffset now, CancellationToken ct)
    {
        payment.Status = "Succeeded";
        payment.CompletedAt = now;
        order.Status = "Paid";
        order.UpdatedAt = now;
        await ApplyEffectAsync(order, lines, now, ct);
        await invoices.IssueAsync(order, lines, now, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The payment as it stands now, and PayPal's approval page when the buyer still has something to do there.</summary>
    public sealed record RedirectSettlement(CommercialPayment Payment, string? ApprovalUrl);

    /// <summary>
    /// Brings a pending redirect payment (PayPal) up to date: captures it if the buyer approved, then activates the plan
    /// only when the provider itself reports a completed capture for exactly this order, amount and currency.
    /// Safe to repeat: the order row stays locked throughout, a settled payment is returned untouched, and if ORBIT
    /// stopped right after a capture the next call finds the completed capture and finishes the activation.
    /// <paramref name="cancel"/> closes the payment instead, unless money was already captured.
    /// </summary>
    public async Task<RedirectSettlement> SettleRedirectAsync(Guid orderId, bool cancel, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await db.Database.SqlQuery<int>(
            $"SELECT 1 AS [Value] FROM dbo.CommercialOrders WITH (UPDLOCK,HOLDLOCK) WHERE Id={orderId}").ToListAsync(ct);
        var payment = await db.Set<CommercialPayment>().SingleOrDefaultAsync(x => x.OrderId == orderId, ct)
            ?? throw new InvalidOperationException("No payment found for this order.");
        if (payment.Status != "Pending" || providers.Find(payment.Provider) is not IRedirectPaymentProvider provider)
        {
            await tx.CommitAsync(ct);
            return new RedirectSettlement(payment, null);
        }
        var order = await db.Set<CommercialOrder>().SingleAsync(x => x.Id == orderId, ct);

        var state = await provider.GetStateAsync(payment.ProviderReference, ct);
        if (state.Stage == RedirectPaymentStage.Approved && !cancel)
        {
            // From here money may move, so a closed browser tab must no longer interrupt the capture and its record.
            ct = CancellationToken.None;
            state = await provider.CaptureAsync(payment.ProviderReference, ct);
        }
        payment.LastObservedProviderStatus = state.RawStatus;
        payment.LastObservedAt = now;

        string? approvalUrl = null;
        switch (state.Stage)
        {
            case RedirectPaymentStage.Captured when
                state.CaptureId is { Length: > 0 and <= 64 } captureId && state.CapturedAmount == order.TotalCents / 100m &&
                state.CapturedCurrency == order.Currency && Guid.TryParse(state.OrderReference, out var paidFor) && paidFor == order.Id:
                // The capture id replaces the provider's order id: it is what a refund needs.
                payment.LastObservedProviderStatus = $"{state.RawStatus}, {payment.Provider} order {payment.ProviderReference}";
                payment.ProviderReference = captureId;
                payment.ChargedAmount = state.CapturedAmount;
                payment.ChargedCurrency = state.CapturedCurrency;
                var lines = await db.Set<CommercialOrderLine>().AsNoTracking().Where(x => x.OrderId == orderId).ToListAsync(ct);
                await CompleteAsync(payment, order, lines, now, ct);
                break;
            case RedirectPaymentStage.Captured:
                logger.LogError("Order {OrderId}: the captured payment does not match the order. Nothing was activated.", orderId);
                payment.LastObservedProviderStatus = $"MISMATCH {state.RawStatus} {state.CapturedAmount} {state.CapturedCurrency}, capture {state.CaptureId}";
                break;
            case RedirectPaymentStage.CapturePending:
                break; // money may already be on its way: neither cancel nor activate
            case RedirectPaymentStage.Declined:
                Close("Failed", "The payment was declined by the payment provider.");
                break;
            case RedirectPaymentStage.Expired:
                Close("Failed", "The payment was not approved in time.");
                break;
            default:
                if (cancel) Close("Cancelled", null);
                else approvalUrl = state.ApprovalUrl;
                break;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new RedirectSettlement(payment, approvalUrl);

        void Close(string status, string? reason)
        {
            payment.Status = status;
            payment.FailureReason = reason;
            payment.CompletedAt = now;
            order.Status = status;
            order.UpdatedAt = now;
        }
    }

    /// <summary>The Pending counterpart of ConfirmPendingAsync: a later provider callback that says the pending
    /// charge did not, after all, succeed. A future real-gateway webhook calls this (never applies any effect,
    /// never issues an invoice) exactly as it calls ConfirmPendingAsync for the success case.</summary>
    public async Task<CommercialPayment> FailPendingAsync(Guid orderId, string failureReason, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await db.Database.SqlQuery<int>(
            $"SELECT 1 AS [Value] FROM dbo.CommercialOrders WITH (UPDLOCK,HOLDLOCK) WHERE Id={orderId}").ToListAsync(ct);
        var payment = await db.Set<CommercialPayment>().SingleOrDefaultAsync(x => x.OrderId == orderId, ct)
            ?? throw new InvalidOperationException("No payment found for this order.");
        if (payment.Status != "Pending")
        {
            await tx.CommitAsync(ct);
            return payment;
        }
        var order = await db.Set<CommercialOrder>().SingleAsync(x => x.Id == orderId, ct);
        payment.Status = "Failed";
        payment.CompletedAt = now;
        payment.FailureReason = failureReason;
        order.Status = "Failed";
        order.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return payment;
    }

    private async Task ApplyEffectAsync(CommercialOrder order, IReadOnlyList<CommercialOrderLine> lines, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var line in lines)
        {
            switch (line.Kind)
            {
                case "PlanUpgrade":
                {
                    var duration = line.BillingInterval == "Annual" ? ProDuration.OneYear : ProDuration.ThirtyDays;
                    var result = await activation.ActivateOrExtendAsync(order.OwnerKind, order.OwnerId, duration, now, ct);
                    db.Add(new SubscriptionAdminAudit
                    {
                        Id = Guid.NewGuid(), SubscriptionId = result.Row.Id, AdminId = order.CreatedByUserId,
                        Action = result.Action, Reason = $"Self-service checkout, order {order.Id}",
                        PreviousPlanId = result.PreviousPlanId, NewPlanId = result.Row.PlanId,
                        PreviousProExpiresAt = result.PreviousExpiry, NewProExpiresAt = result.Row.ProExpiresAt, OccurredAt = now
                    });
                    break;
                }
                case "ExtensionPackage":
                {
                    db.Add(new CommercialPurchasedExtension
                    {
                        Id = Guid.NewGuid(), OwnerKind = order.OwnerKind, OwnerId = order.OwnerId,
                        PackageDefId = Guid.Parse(line.ReferenceId), OrderId = order.Id, QuantityPurchased = line.Quantity,
                        BillingInterval = line.BillingInterval, PurchasedAt = now, AutoRenew = true
                    });
                    break;
                }
                case "AiCreditPackage":
                {
                    var package = await db.Set<AiCreditPackage>().AsNoTracking()
                        .SingleAsync(x => x.Id == Guid.Parse(line.ReferenceId), ct);
                    await credits.GrantPurchasedAsync(order.OwnerKind, order.OwnerId, package.Credits, order.Id, now, ct);
                    break;
                }
            }
        }
    }

    /// <summary>The mirror of <see cref="ApplyEffectAsync"/>, run by CommercialRefundService once a refund is
    /// approved and the provider's RefundAsync has actually succeeded - never before. Reverses exactly what this
    /// order granted: downgrades a plan upgrade immediately to Free (a refunded purchase must not keep its paid
    /// benefit), cancels the exact CommercialPurchasedExtension this order created (matched by OrderId, never a
    /// different purchase of the same package), and claws back any still-unspent purchased AI credits this order
    /// granted. Known simplification: if a PlanUpgrade order extended an already-active Pro period, the immediate
    /// downgrade also forfeits time that was not part of this order - acceptable for the 7-day-window/duplicate-
    /// payment refund cases this phase supports, and called out in the completion report.
    /// Caller must already hold the order row locked inside a Serializable transaction, exactly like PayAsync.
    /// </summary>
    public async Task RevertEffectForRefundAsync(CommercialOrder order, IReadOnlyList<CommercialOrderLine> lines,
        Guid adminId, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var line in lines)
        {
            switch (line.Kind)
            {
                case "PlanUpgrade":
                {
                    var result = await activation.DowngradeAsync(order.OwnerKind, order.OwnerId, now, ct);
                    if (result is null) break;
                    db.Add(new SubscriptionAdminAudit
                    {
                        Id = Guid.NewGuid(), SubscriptionId = result.Row.Id, AdminId = adminId,
                        Action = result.Action, Reason = $"Refund approved for order {order.Id}",
                        PreviousPlanId = result.PreviousPlanId, NewPlanId = result.Row.PlanId,
                        PreviousProExpiresAt = result.PreviousExpiry, NewProExpiresAt = result.Row.ProExpiresAt, OccurredAt = now
                    });
                    break;
                }
                case "ExtensionPackage":
                {
                    var purchased = await db.Set<CommercialPurchasedExtension>()
                        .SingleOrDefaultAsync(x => x.OrderId == order.Id, ct);
                    if (purchased is { CancelledAt: null }) purchased.CancelledAt = now;
                    break;
                }
                case "AiCreditPackage":
                {
                    var package = await db.Set<AiCreditPackage>().AsNoTracking()
                        .SingleAsync(x => x.Id == Guid.Parse(line.ReferenceId), ct);
                    await credits.RevokePurchasedAsync(order.OwnerKind, order.OwnerId, package.Credits, order.Id, now, ct);
                    break;
                }
            }
        }
    }
}
