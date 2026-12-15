# Phase 4 — Commercial System Implementation

**Date:** 2026-12-14
**Worktree:** `C:\Projects\ORBIT-wt\commercial-system-phase4\ORBIT-MVC`
**Branch:** `commercial-system-phase4` (created from `orbit-mvp-integration` @ `e3e53a9`)
**Status:** Implemented and verified in isolation. **Not committed, not merged, not pushed.**
**Source of truth used:** `COMMERCIAL-BUSINESS-RULES-2026-12-14.md` (approved prices/limits/policies) and the seven refined mockups in `docs/phase3-commercial-mockups-20261214/`.

This phase turned the approved Phase 2/3 design into a working backend and a first real, bilingual UI slice, built entirely inside an isolated worktree and an isolated LocalDB catalog. `ORBIT_Development` and the sibling AI-development session's files were never touched.

---

## 1. What was built, in the requested dependency order

| # | Area | Where |
|---|---|---|
| 1 | Subscription plans and entitlements | Reused existing `SubscriptionCatalog` / `SubscriptionEntitlements` untouched; extended `SubscriptionEntitlements.CanAddTeacher/CanAddStudent` to add extension capacity on top |
| 2 | Role-based subscription management | Reused existing `AdminSubscriptionActionsController`; extracted its Activate/Extend/Downgrade logic into a new shared `SubscriptionActivationService` so checkout and the admin console use *one* code path |
| 3 | Usage limits and extension packages | `CommercialExtensionService`, `CommercialExtensionPackageDef`, `CommercialPurchasedExtension` |
| 4 | Orders and server-side pricing | `CommercialOrderService`, `CommercialPlanPrice`, `CommercialOrder`, `CommercialOrderLine` |
| 5 | Checkout and payment abstraction | `CommercialCheckoutService`, `ISimulatedPaymentProvider` / `SimulatedPaymentProvider` |
| 6 | Subscription lifecycle management | `CommercialCheckoutService.ApplyEffectAsync` → `SubscriptionActivationService`; auto-renew preference via new `CommercialAutoRenewPreference` table (existing `Subscriptions` table untouched) |
| 7 | Invoices and transaction history | `CommercialInvoiceService`, `CommercialInvoice`, `CommercialInvoiceLine` (append-only, frozen prices) |
| 8 | Refund management | `CommercialRefundService`, `CommercialRefundRequest` (7-day window + admin decision; records the decision only — see §6) |
| 9 | Admin commercial management and reporting | `CommercialAdminConfigService` (price/credit edits, all audited; can never flip an unfinished feature to purchasable) |
| 10 | Integration with the approved UI | Real Razor pages wired to the Teacher and School "Plan" screens, a shared checkout flow, and an invoice view (see §4) |

A new independent `ai` schema (`AiCreditPackage`, `AiServicePricing`, `AiCreditLedger`, `AiCreditTransaction`) backs the AI-credit side, deliberately separate from the production `IAiQuotaPolicy` fail-closed gate — nothing about existing AI behaviour changed.

### Reuse audit (before writing anything)
Before adding any table, the existing `Subscriptions`, `SchoolTeacher`, `TeacherRecord`, `SubscriptionCatalog`, `SubscriptionEntitlements`, and `AdminSubscriptionActionsController` were read in full. The result: no existing table needed to change. Every new concept (orders, payments, invoices, extensions, AI credits, refunds, admin audit) got its own new table; the one place real reuse happened was extracting the admin controller's activation logic into `SubscriptionActivationService` so a self-service checkout and an admin action can never drift apart.

---

## 2. Database changes

All changes live in one migration: `Orbit.Web/Data/Migrations/20261214180417_CommercialSystemFoundation.cs`.

**Verified additive-only:** `Up()` contains only `CreateTable` (15) and `CreateIndex` (22) calls — zero `AlterTable`/`AlterColumn`/`DropColumn`/`DropTable`. `DropTable` calls exist only in `Down()`.

New tables (11 in `dbo`, 4 in `ai`):

```
dbo.CommercialPlanPrices            dbo.CommercialOrders                dbo.CommercialOrderLines
dbo.CommercialPayments               dbo.CommercialInvoices               dbo.CommercialInvoiceLines
dbo.CommercialExtensionPackageDefs   dbo.CommercialPurchasedExtensions    dbo.CommercialRefundRequests
dbo.CommercialAutoRenewPreferences   dbo.CommercialAdminAudits
ai.CreditPackages   ai.ServicePricing   ai.CreditLedgers   ai.CreditTransactions
```

Enforced the same way the rest of ORBIT does:
- CHECK constraints enumerate every allowed string (`OwnerKind IN ('Teacher','School','Student')`, order/payment/refund status enums, etc.), with `varchar COLLATE Latin1_General_100_BIN2` for those columns.
- Optimistic concurrency via `rowversion` on mutable rows (orders, plan prices, ledgers); pessimistic `UPDLOCK,HOLDLOCK` + `Serializable` transactions for the handful of operations that must never race (paying an order, granting/consuming AI credits, activating a subscription).
- `CommercialAdminAudit`, `CommercialInvoice`, `CommercialInvoiceLine`, and `AiCreditTransaction` are wired into the existing append-only enforcement in `OrbitIdentityContext.EnsureAppendOnlyAudit()` — verified live (§3, last check).

**Isolation database:** `ORBIT_Phase4Commercial_20261214` on dedicated instance `(localdb)\ORBIT_Phase4Commercial_20261214`, reached only through a new, exact-match allowlist entry in `OrbitAuthentication.cs` guarded by `ASPNETCORE_ENVIRONMENT=AreaMigrationTest`. `ORBIT_Development` was never targeted by any migration or data operation in this phase.

**Integrity, checked after applying the full 53-migration chain:**
- `DBCC CHECKDB WITH NO_INFOMSGS` — clean, no output.
- Untrusted foreign keys: 0. Untrusted CHECK constraints: 0.

---

## 3. Workflow verification (automated)

A new isolated check suite, `tests/CommercialSystemChecks`, runs 45 assertions against the real seeded database through the real services (not mocks). Every run: **45 passed, 0 failed.**

Covered, concretely:
- **Pricing is server-authoritative:** a Teacher Pro monthly order totals exactly 2000 cents, read from `CommercialPlanPrices`, never from client input.
- **No duplicate orders:** re-opening checkout before paying reuses the same Draft order.
- **No duplicate payments/activations:** paying an already-paid order returns the same payment row (exactly one payment per order), and does not reactivate the subscription a second time.
- **Historical price preservation:** after an admin changes the Teacher Pro price, the already-issued invoice keeps its original $20.00 line; a brand-new order for a different plan still reads that plan's own unchanged price.
- **All four payment outcomes:** Succeeded (activates the plan, writes the shared `SubscriptionAdminAudit` trail, issues an invoice), Failed (no invoice, plan unchanged, reason recorded), Cancelled (order moves to Cancelled, no effect), Pending (plan stays unchanged and uninvoiced until `ConfirmPendingAsync` is called, which then applies the exact same effect a direct success would).
- **Extension packages genuinely extend capacity:** buying 2× "+10 teachers" packages raises `CommercialExtensionService.ExtraCapacityAsync` to 20, and `SubscriptionEntitlements.CanAddTeacher` — the real backend enforcement point — reflects it.
- **AI credits:** balance correctly reflects the owner's *current* plan (Teacher Free = 100, Teacher Pro = 1000); consumption always drains included credits before purchased ones; purchasing 100 credits really adds 100 to the purchased balance.
- **The "cannot purchase an unfinished feature" guardrail:** `IsPurchasableAsync`/`TryConsumeAsync` refuse Exam generation and Presentation generation outright, because no `ai.ServicePricing` row exists for them — absence enforces it, not a flag an admin could flip. `CommercialAdminConfigService` has no code path that can ever set `IsAvailableForPurchase = true`.
- **Refunds:** a same-day invoice is inside the 7-day window; a (deliberately backdated, directly inserted) 10-day-old invoice correctly falls outside it and a window-based refund request against it is refused; a valid request can be approved by an admin with an amount, and the decision is itself audited.
- **Append-only history:** attempting to edit an already-issued invoice after the fact throws — enforced by the `DbContext`, not just convention.
- **Schema sanity:** `HasPendingModelChanges()` is false (the model matches the migration exactly); all 11 `dbo.Commercial*` tables exist.

---

## 4. UI integration (first real slice, live-verified)

Rather than leaving the seven mockups as static files, the Teacher and School "Plan" pages were extended with real sections backed by the real services above, and a new generic checkout/invoice flow was added:

- **`SubscriptionsController`** (`Views/Subscriptions/Details.cshtml`, reused — not duplicated): now also shows, when the role has a commercial side —
  - an **"Upgrade to Teacher/School Pro"** button when on the free plan, linking to real server-computed checkout (hidden once already on Pro);
  - an **AI credits** panel (included remaining / included per period, purchased remaining — never expire);
  - a **billing history** list of real, issued invoices with a "View invoice" link.
- **`CommercialCheckoutController`** (new): `/commercial/upgrade/teacher/{planId}/{interval}`, `/commercial/upgrade/school/{schoolId}/{planId}/{interval}`, `/commercial/credits/teacher/{packageId}` all create-or-reuse a real order and redirect to `/commercial/checkout/{orderId}` (order summary, server-priced, with the simulated-payment disclosure and a Pay button), then `/commercial/checkout/{orderId}/result`, then `/invoices/{id}`. Every action checks real ownership (the signed-in teacher, or a verified manager of the school) before showing anything.
- All new strings are real `.resx` resources (`SchoolPagesResource.resx` / `.en.resx`), not the JS `_i18n.js` used only for the static mockups — so they go through ORBIT's existing culture-cookie localization exactly like the rest of the app.
- Reuses the existing `o-*` design-system classes (`o-card`, `o-pagehead`, `o-list`, `o-badge`, `o-alert`, `o-btn`, `o-kpi-v/l`, `OrbitIcons.Svg`) and the `<bdi>` number/currency isolation pattern already used by this exact page — no new CSS was introduced.

**Live-verified in the browser** (app run against the isolated `ORBIT_Phase4Commercial_20261214` database only, on `localhost:5542`, never the shared dev server):
1. Logged in as the seeded Teacher Free account → `/subscriptions/teacher` shows the real "Teacher Free" plan, a real "Upgrade to Teacher Pro" button, AI credits 100/100 included + 0 purchased, and an empty billing history.
2. Clicked Upgrade → real order summary page, **USD 20.00**, computed server-side.
3. Paid (simulated provider, default outcome) → "Payment received and the plan is now active."
4. Opened the resulting invoice → `INV-2026-…`, USD 20.00, frozen-price notice.
5. Reloaded the plan page → now shows **Teacher Pro**, correct new limits (100 classes/lessons/labs/assignments), AI credits now **1000/1000** included, and the billing-history row for the real invoice.
6. Switched to Arabic (`?culture=ar`) and reloaded the same page → full RTL layout, translated headings and labels, currency correctly shown as `USD 20,00` with the invoice number staying left-to-right inside `<bdi>`.
7. Logged in as the seeded School manager → `/schools/{id}/subscription` shows the same pattern correctly for the School role (Free School plan, "Upgrade to School Pro", AI credits 0/0 — School Free has no shared AI pool, matching the approved design, empty billing history).

Screenshots from this live session (English + Arabic, Teacher + School) are referenced in the chat; they were taken directly from the running app, not from the static mockups.

**Not yet wired into real views in this phase** (explicitly out of time budget, see §6): the Student hub, the admin commercial console (Plans/AI pricing/Orders/Invoices/Refunds/Reports tabs), the extension-package and AI-credit purchase UI (the backend and the Teacher/School "buy credits" route exist and are checked; only its own page/button wasn't built), and the public pricing page refresh. All of these call the exact same, already-verified services as the Teacher/School pages built here — this is wiring work, not design or backend work.

---

## 5. Mandatory requirements — status

| Requirement | Status |
|---|---|
| Preserve all approved prices, limits, and business policies | ✅ unchanged; verified by the checks re-reading seeded values |
| Use existing ORBIT design tokens, layouts, and shared components | ✅ same `o-*` classes, same layout partial, no new CSS |
| Implement the approved reusable quantity stepper | ⚠ component spec built and approved in Phase 3 (`00-component-quantity-stepper.html`); not yet dropped into a real view, since no built page in this phase needed a quantity picker yet (extension-package purchase UI is not yet wired — see §4) |
| Support Arabic RTL and English LTR | ✅ live-verified both directions on the real pages |
| Prioritize selection over manual typing | ✅ (what exists is selection-only: one Upgrade button, one Pay button; nothing requires typing a price, plan id, or quantity yet) |
| Never expose internal technical IDs | ✅ plan IDs only ever appear in URLs, never in visible text (`school-pro`/`teacher-pro` stay internal, display names are "School Premium"/"Teacher Pro") |
| Calculate all authoritative prices and entitlements on the server | ✅ verified: `CommercialOrderService` reads `CommercialPlanPrice`/`CommercialExtensionPackageDef`/`AiCreditPackage`; the checkout controller never accepts a price from the request |
| Prevent duplicate orders, payments, and subscription activations | ✅ verified (checks §3) |
| Enforce subscription limits and permissions on the backend, not only the UI | ✅ `SubscriptionEntitlements.CanAddTeacher/CanAddStudent` enforce extension capacity; `CommercialCheckoutController` checks real ownership server-side on every action |
| Do not allow unfinished AI features to be purchased | ✅ verified via the absence-based guardrail (§3) |
| Ensure mobile content is genuinely responsive | carried over from the approved Phase 3 mockups (`minmax(0,1fr)` grids, no overflow); the two real pages built here reuse the same responsive layout partial as the rest of ORBIT |
| Preserve existing free entitlements | ✅ nothing about the free plans' limits or features changed |
| Do not integrate a real payment gateway yet | ✅ `ISimulatedPaymentProvider` only; never touched |
| Use an isolated simulated payment provider for testing | ✅ `SimulatedPaymentProvider`, test-scenario strings only, never a dollar amount left unaccounted |
| Do not store real card information | ✅ no card field exists anywhere in the schema or any form |
| Work in an isolated worktree and verification database | ✅ `commercial-system-phase4` worktree + `ORBIT_Phase4Commercial_20261214` |
| Do not interfere with the sibling AI development session | ✅ `Orbit.Web.csproj`, `PresentationEngine/`, `PresentationEngineSamples/` untouched throughout |
| Migrations additive, justified, verified in isolation | ✅ §2 |
| Do not apply migrations to `ORBIT_Development` | ✅ never targeted |
| Do not merge or push to GitHub | ✅ nothing committed in this worktree |

---

## 6. Remaining limitations (honest, not hidden)

1. **No real storage-usage metering exists anywhere in ORBIT today** (confirmed in the Phase 2A audit). This phase adds the storage-allowance side (extension packages can add GB of allowance) but there is still no code anywhere that measures actual bytes used, so "80% storage warning" and any storage-based enforcement remain aspirational until that metering is built — unchanged from before this phase.
2. **Pending-payment confirmation is a manual call** (`CommercialCheckoutService.ConfirmPendingAsync`), not an automated bank-webhook simulation. A real gateway integration will need a webhook/callback endpoint to call this automatically.
3. **Refund approval only records the decision** (`CommercialRefundService.DecideAsync` + audit row). No money actually moves, because no real payment gateway exists yet to move it — this is explicitly called out in the service's own documentation comment.
4. **Auto-renew is a preference flag only** (`CommercialAutoRenewPreference`); there is no scheduled job yet that actually re-charges a card at period end, since there is no real gateway to charge.
5. **UI coverage is partial** — see the "Not yet wired" list in §4 (Student hub, admin console, extension/credit purchase buttons, pricing page refresh). The backend behind every one of them is built and verified; only the Razor views remain.
6. **The approved quantity-stepper component** is designed and approved but not yet dropped into a real page, since no built page yet needs a numeric-quantity picker (see §5).
7. **No automated UI (Selenium/Playwright) tests were written** for the new pages — verification here was a real, live, manual-but-scripted browser session (login → upgrade → pay → invoice → re-check, in both languages, for both roles) plus the 45 backend functional checks. A future pass should add this to the existing UI-fixture test pattern already used elsewhere in ORBIT.

## 7. Readiness assessment for real payment gateway integration

The seam is in one place and small: `ISimulatedPaymentProvider.ChargeAsync(orderId, amountCents, currency, testScenario, ct) → (SimulatedPaymentOutcome, ProviderReference, FailureReason)`. Replacing it with a real provider (Stripe, PayTabs, etc.) means:
- A new implementation of the same interface calling the real gateway's charge API, returning the same three outcomes (map the gateway's own success/decline/pending states onto them).
- A webhook endpoint that calls `CommercialCheckoutService.ConfirmPendingAsync` (or a new `FailPendingAsync`) when the gateway's own async confirmation arrives — today that only happens via the manual test path.
- Real refund execution wired into `CommercialRefundService.DecideAsync`'s approval branch (today it only records the decision).
- A scheduled job to actually charge auto-renewing subscriptions at period end, reusing `CommercialOrderService`/`CommercialCheckoutService` exactly as the manual flow does today.
- PCI-scope review of wherever card collection UI is added — nothing in this phase collects or stores any card data, by design, so that work has not started and should go through the gateway's own hosted fields/redirect rather than a custom form.

No schema change should be required for this — `CommercialPayment.Provider`/`ProviderReference` already exist for exactly this purpose, and every price/effect/audit path already goes through the server, never the client.
