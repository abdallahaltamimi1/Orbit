# JoPACC Payment Gateway Integration — Phase 1 Audit & Proposed Architecture

**Status:** Draft, awaiting owner approval. No code changed. Written after a read-only audit of
`C:\Projects\Jopacc\WebApplication1` (reference) and `C:\Projects\ORBIT\ORBIT-MVC` (target, branch
`orbit-mvp-integration`, HEAD `596f7d6`).

**Note on product direction:** `AGENTS.md`'s "Defer" list currently includes "online payments." This task
explicitly asks for a real payment provider, which supersedes that line. Once this plan is approved, `AGENTS.md`
should be updated to remove "online payments" from the deferred list and reference this document instead.

---

## 1. Findings — JoPACC reference project (`C:\Projects\Jopacc\WebApplication1`)

This is a **minimal sandbox demo**, not a production-grade reference. No persistence layer, no EF Core, no real
authentication to JoPACC, no DTOs for the wire format, no webhook receiver. It exists only to exercise JoPACC's
Payment Initiation Services (PIS) sandbox.

- **`JoPaccPaymentService`** — plain class (no interface), typed `HttpClient`, reads config via raw string
  indexers (no `IOptions<T>`). Three methods: `InitiatePaymentAsync`, `GetPaymentStatusAsync(messageId)`,
  `ConfirmPaymentAsync`. All three return untyped `JsonDocument` — there is no strongly-typed contract to port.
- **Auth to JoPACC: none observed.** Only two headers are sent: `x-interactions-id` (fresh GUID per call,
  tracing only) and `x-idempotency-key` (also a **fresh GUID per call** — so it provides no actual retry
  idempotency despite the name). No API key, OAuth, or mTLS anywhere in the project. This is either because the
  sandbox endpoint needs none, or because auth was simply never built — **we cannot tell which from this code.**
- **Controllers** — `CheckoutController` (browser-facing, CSRF-protected, hardcoded demo plans at 25/50/100 JOD,
  explicitly commented `// Demo plans. Replace with EF Core database prices later.`) and `PaymentsController`
  (a raw JSON passthrough API with no price validation at all). Both are hard-gated to
  `IsDevelopment()` only — confirming this was never meant to run as-is anywhere else.
- **The real flow implemented is initiate → poll status only.** `ConfirmPaymentAsync` exists but is never
  called by the actual checkout UI — it's an orphaned, untested path reachable only via the raw passthrough API.
  **There is no refund/reversal call anywhere in this project.**
- **No webhook/callback receiver**, no reconciliation job, no internal status enum — JoPACC's own status string
  (`totalResult`) is passed straight through to the browser unexamined.
- The app itself is honest about the risk: every initiation response includes `settlementVerified: false`, and
  the UI explicitly tells the user (in Arabic) that a response status does not mean settlement is complete.
- A real correctness bug worth avoiding: on any JoPACC error, the full raw response body is embedded in the
  exception message and relayed straight back to the browser as JSON — this leaks provider error detail to the
  client and must not be copied.

**What this reference *does* reliably tell us:** JoPACC's sandbox base URL and the PIS v0.4.3 path shape, the
initiation request shape (`groupHeader` / `instructionsInfo`, `DOMESTIC.CLIQ` payment method, JOD amounts as
plain decimals, not minor units), and the two custom header names. **What it does not tell us** is covered in
§2 below — these are real open questions, not implementation details we can decide alone.

```
JoPacc:BaseUrl           = https://jpcjofsdev.apigw-az-eu.webmethods.io   (sandbox gateway)
JoPacc:InitiationPath    = /gateway/RFC - Payment Initiation Services (PIS)/v0.4.3/PIS/initiation
JoPacc:ConfirmationPath  = /gateway/RFC - Payment Initiation Services (PIS)/v0.4.3/PIS/instruction/confirmation
```

## 2. JoPACC API capabilities and limitations — what's confirmed vs. unknown

| Topic | Status |
|---|---|
| Initiation endpoint (POST, CliQ domestic push payment, JOD) | **Confirmed** from reference code |
| Status polling endpoint (GET by `messageId`) | **Confirmed** from reference code |
| "Confirmation" endpoint exists | Confirmed to *exist*; its real semantics (merchant capture? optional recheck?) are **unconfirmed** — never exercised |
| Authentication to JoPACC (API key / OAuth / mTLS / certificate) | **Unknown.** Not evidenced in the sandbox reference. Must not guess. |
| Refund/reversal capability | **Unknown — no evidence this exists in PIS v0.4.3 at all.** The reference project never calls anything resembling a refund. This directly affects whether `IPaymentProvider.RefundAsync` can be implemented against a real JoPACC endpoint, or whether JoPACC refunds are a manual back-office process outside this integration. |
| Webhook/callback push notifications | **Unknown.** No receiver, no config key for a callback URL anywhere in the reference. |
| Full vocabulary of status values (`totalResult`) | **Unknown.** The reference never enumerates or switches on it — it's passed through blindly. |
| Whether `x-idempotency-key` is actually honored server-side by JoPACC | **Unknown** (and the reference's own usage — a fresh GUID every call — suggests either it doesn't matter to them, or the reference author never relied on it). |
| CliQ push-payment approval timeout (how long before a request expires) | **Unknown.** |
| Minimum/maximum transaction amounts, supported currencies besides JOD | **Unknown.** |
| Production base URL / credentials / onboarding process | **Unknown.** |

**This is the most important finding of Phase 1: the reference project is not sufficient to safely implement
payment confirmation, settlement verification, or refunds**, exactly as the task instructions anticipated
("Verify the actual JoPACC API contract before implementing payment confirmation or settlement logic"). Before
Phase 2 implementation can be finished, we need one of:
- JoPACC's actual API/integration documentation (OpenAPI spec, developer portal, or onboarding pack), or
- A sandbox account/credentials to probe the live sandbox and observe real responses, or
- Direct contact with JoPACC's integration team.

Everything in §4–§7 below is designed to be correct **regardless of these unknowns** (the abstraction, the
security posture, the DB changes), but the exact request/response field mapping for confirmation, refunds, and
webhook verification cannot be finalized — and must not be guessed — until one of the above is available.

## 3. Findings — ORBIT's existing commercial system (`Orbit.Web/Commercial/`)

The existing architecture is well-suited to this integration; **no parallel system is needed.**

- **`IPaymentProvider`** (`Orbit.Web/Commercial/Payments/IPaymentProvider.cs`): two methods —
  `ChargeAsync(orderId, amountCents, currency, ct)` and
  `RefundAsync(orderId, originalProviderReference, amountCents, currency, ct)` — each returning a small result
  record with a `PaymentOutcome` (`Succeeded | Pending | Failed | Cancelled`), a provider reference, and an
  optional failure reason. An optional `IPaymentWebhookHandler.TryVerifyAndParse(...)` exists for push
  confirmation. **Only implementation today:** `SimulatedPaymentProvider`, registered with one DI line
  (`CommercialServiceRegistration.cs:20`). Swapping providers is a one-line change; no controller, entity, or
  migration needs to change for the swap itself.
- **Checkout flow** (`CommercialCheckoutController` + `CommercialCheckoutService.PayAsync`): prices are always
  re-read server-side (`CommercialOrderService`), ownership is always checked, the order row is locked
  (`Serializable` + `UPDLOCK,HOLDLOCK`) before charging, and a `CommercialPayment` row is **unique per order**
  (DB-level unique index) — so a double-submitted "Pay" click is already a safe no-op. A `testScenario` picker
  only appears and only has effect when `!IsProduction()` **and** the registered provider is
  `ISimulatedPaymentTestControl` — a real provider type cannot reach that path; it's a compile-time interface
  cast, not a convention.
- **Entities & states today:** `CommercialOrder.Status ∈ {Draft, PendingPayment, Paid, Failed, Cancelled}`,
  `CommercialPayment.Status ∈ {Pending, Succeeded, Failed, Cancelled}`,
  `CommercialRefundRequest.Status ∈ {Pending, Approved, Denied}`. **There is no "Expired" state today**, and no
  "Awaiting payment / Processing / Payment verified" UI vocabulary either — those are states the task asks for
  that don't exist yet.
- **Activation is already gated correctly**: `ApplyEffectAsync` (which activates/extends a subscription and
  issues the invoice) is only ever called from the `Succeeded` branch of `PayAsync`, or from
  `ConfirmPendingAsync` — never from initiation alone and never from anything the client asserts. This already
  satisfies "never activate based only on initiation success," and we will not weaken it.
- **Refunds**: `CommercialRefundService.RequestAsync` (customer-initiated, row-locked against duplicate live
  requests) → `DecideAsync` (admin approval, row-locks the order, calls `provider.RefundAsync` **before**
  reversing any entitlement — reversal only happens after the provider confirms success). Entitlement reversal
  logic (downgrade / cancel extension / claw back AI credits) already exists and needs no change.
- **Plans/prices**: plan *definitions* are in `SubscriptionCatalog.cs`; *prices* are in an admin-configurable
  `CommercialPlanPrice` table (empty by default — no seeded production prices), confirmed
  **Teacher Pro = $20.00/mo, School Premium = $100.00/mo, USD, whole cents.** This table is untouched by this
  integration — we convert at charge time, we never store JoPACC's currency as the "true" price.
- **Audit trail**: `CommercialAdminAudits` logs admin actions (price changes, refund decisions) only — it does
  not log provider API calls. There is currently **no table for payment-provider call/response history** — see
  §6 for the proposed addition.
- **Invoices** are plain server-rendered HTML downloads (not PDF) — unaffected by this integration.
- **Idempotency today is order-scoped, not provider-scoped**: the unique index and row-lock stop ORBIT from
  calling a provider twice for the same order from two racing local requests, but nothing stops a network retry
  from reaching JoPACC twice for the same logical call — that has to be solved on the provider-client side (§4).

## 4. Proposed payment-provider architecture

Add a new provider implementation beside the existing one; **do not touch `IPaymentProvider`'s signature**,
`CommercialCheckoutService`, the checkout controller, or any entity that doesn't need a new column.

```
Orbit.Web/Commercial/Payments/
  IPaymentProvider.cs                 (unchanged)
  Simulation/SimulatedPaymentProvider.cs   (unchanged, stays the dev/test default)
  Jopacc/
    JopaccOptions.cs                  (strongly-typed config, bound via IOptions<JopaccOptions>)
    JopaccApiClient.cs                (typed HttpClient; real DTOs, not JsonDocument/object)
    JopaccPaymentProvider.cs          (implements IPaymentProvider, and IPaymentWebhookHandler if JoPACC supports webhooks)
    Dtos/*.cs                         (request/response shapes, once confirmed against real JoPACC docs)
  Reconciliation/
    PendingPaymentReconciliationJob.cs (hosted background service — see §5)
```

Design rules this implementation must follow (all directly address the task's security requirements):

1. **`ChargeAsync` never returns `Succeeded` directly.** A CliQ push payment requires the customer to approve a
   notification in their own banking app; initiation success only means JoPACC *accepted the request*, not that
   money moved. `JopaccPaymentProvider.ChargeAsync` always returns `PaymentOutcome.Pending` with JoPACC's
   `messageId` as the provider reference. This keeps `CommercialCheckoutService.PayAsync`'s existing
   `PendingPayment` path (no entitlement granted yet) and requires **no change** to that method.
2. **A deterministic idempotency key**, not a random GUID per call: derive `x-idempotency-key` (and the CliQ
   `endToEnd` business reference) from `orderId` itself, so a network-level retry of the same logical charge
   reaches JoPACC with the same key every time. This satisfies the existing `IPaymentProvider` doc comment's own
   requirement that providers be idempotent per `orderId` on their own side.
3. **Verify before confirming.** Whatever resolves a `Pending` payment (reconciliation poll or, if it exists, a
   webhook) must re-check that the provider's response amount, currency, and transaction reference match the
   order's own `CommercialPayment` row **before** calling `ConfirmPendingAsync`. This is a real gap in the
   reference app (it never cross-checks) and is new logic we add, not something to copy.
4. **Sanitized errors.** Server-side logs get the full JoPACC response; the user/browser only ever gets a
   generic message ("Payment could not be completed"). This directly fixes the reference app's error-leak bug —
   we do not copy that pattern.
5. **Refunds are the one piece that cannot be finalized yet** (§2) — `JopaccPaymentProvider.RefundAsync` will
   either call a real JoPACC reversal endpoint (if one exists) or, if JoPACC's PIS has none, the plan needs to
   fall back to "refund requires manual processing outside the app, provider call returns not-supported" — a
   product decision for the owner once we know which applies.
6. **Refund amount comes from what was actually charged, not a fresh conversion.** The exact JOD amount and
   exchange rate used at charge time are persisted (§6) so a later refund reads them back instead of
   recalculating at a possibly different rate — this avoids FX drift between charge and refund.

## 5. Payment lifecycle

Required states: *Awaiting payment, Processing, Payment verified, Failed, Cancelled, Expired.* Mapped onto
existing + one new status value, so the UI gets real meaning without inventing a parallel state machine:

| UI state | Order.Status | Payment row | Notes |
|---|---|---|---|
| Awaiting payment | `PendingPayment` | none yet | Right after "Pay" is clicked, before JoPACC's initiation response comes back |
| Processing | `PendingPayment` | `Pending` | JoPACC accepted the request; reconciliation is polling/waiting for the customer's approval |
| Payment verified | `Paid` | `Succeeded` | Only ever set after independent verification (§4.3) |
| Failed | `Failed` | `Failed` | JoPACC explicitly declined, or verification found a mismatch |
| Cancelled | `Cancelled` | `Cancelled` | Customer or JoPACC explicitly cancelled |
| **Expired** (new) | `Expired` *(new)* | `Expired` *(new)* | No terminal response within the approval window — a genuinely different case from an explicit decline, and worth telling the customer separately |

`Expired` does not exist today and needs one additive migration (new CHECK-constraint value on both
`CommercialOrders.Status` and `CommercialPayments.Status`, plus the matching `PaymentOutcome` enum value). This
is the only schema change to an existing enum; everything else below is new columns/tables, nothing destructive.

A **reconciliation job** (hosted background service) is needed because, absent confirmed webhook support, we
cannot assume JoPACC will push a result to us: it polls `GetPaymentStatusAsync` for every order sitting in
`PendingPayment`/`Pending`, applies the verification in §4.3, and calls `ConfirmPendingAsync`/`FailPendingAsync`
(both already exist, unchanged) — or marks the payment `Expired` once past a configurable timeout (the real
CliQ approval window is one of the unknowns in §2; default to a conservative value until confirmed).

If JoPACC does support webhooks, `JopaccPaymentProvider` additionally implements `IPaymentWebhookHandler`, and
the existing (currently dead, by design) `CommercialWebhookController` route starts working automatically with
no controller change — it already dispatches to exactly `ConfirmPendingAsync`/`FailPendingAsync` once
`TryVerifyAndParse` succeeds. The reconciliation job stays regardless, as a safety net for missed webhooks.

## 6. Database changes (all additive, isolated dev DB only, no writes to `ORBIT_Development`)

1. **Migration A** — add `'Expired'` to the `CommercialOrders.Status` and `CommercialPayments.Status` CHECK
   constraints; add `Expired` to the `PaymentOutcome` enum.
2. **Migration B** — new columns on `CommercialPayments`:
   - `ProviderIdempotencyKey nvarchar(100)` — the deterministic key actually sent to the provider (support/audit).
   - `ChargedAmount decimal(18,3)` and `ChargedCurrency char(3)` — the exact amount and currency actually sent to
     the provider (JOD, 3 decimal places per ISO 4217 — JOD's minor unit is the fils, 1/1000, not 1/100 like
     USD; the reference app's plain `25.00m` style would under-specify this).
   - `ExchangeRateApplied decimal(18,6) NULL` — null when provider currency equals order currency (e.g. the
     simulated provider); set whenever a conversion happened.
   - `ExpiresAt datetimeoffset NULL` — when a `Pending` payment should be considered expired if unresolved.
3. **Migration C** — new append-only table `CommercialPaymentProviderEvents`: `Id, PaymentId (FK), OrderId,
   Direction (Outbound/Inbound), Operation (Initiate/StatusCheck/Confirm/Refund/Webhook), ProviderReference,
   HttpStatusCode, RequestSummary (redacted), ResponseSummary (redacted), OccurredAt`. This is the "complete
   payment audit trail" and "persist payment attempts" requirement — `CommercialAdminAudits` logs admin
   decisions, not provider traffic, so it needs a sibling table rather than overloading that one.
4. **Migration D** — new admin-configurable table `CommercialCurrencyRate`: `Id, FromCurrency, ToCurrency, Rate,
   UpdatedByAdminId, UpdatedAt, Version (rowversion)` — same shape and same `CommercialAdminConfigService` /
   `CommercialAdminAudits` pattern already used for plan prices, so an admin can update the USD→JOD rate the same
   way they update a plan price today, with a full audit trail.

No existing table is altered destructively, no existing column is removed, and `CommercialPlanPrice` (the
source of truth for USD prices) is untouched.

## 7. Currency conversion and rounding — proposal, needs your approval

ORBIT's prices are USD, whole cents. JoPACC's CliQ rail is JOD, and ISO 4217 gives JOD **3** decimal places
(the fils), not 2 — this is a real difference from USD, not a rounding nuance to skip.

**Proposed policy:**
- Store the USD→JOD rate in the new `CommercialCurrencyRate` table, **admin-editable** (not hardcoded, not a
  live FX API call) — JOD has historically been fixed/pegged to the US dollar, so a live-rate API would add
  external dependency and failure modes for a rate that essentially does not move; an admin-set value, changeable
  the same way plan prices are, is simpler and matches ORBIT's existing pattern. **The exact current peg value
  needs your confirmation before go-live** — do not treat any number in this document as authoritative.
- Convert at charge time only: `ChargedAmount(JOD) = round(OrderAmount(USD) * Rate, 3, AwayFromZero)`. Persist
  the exact `ChargedAmount`, `ChargedCurrency`, and `ExchangeRateApplied` on the `CommercialPayment` row (§6) —
  the USD price shown to the customer never changes; only what we hand to JoPACC does.
- Refunds reuse the persisted `ChargedAmount`/rate from the original payment (§4.6), never a fresh conversion.
- Never let the two amounts silently drift: the reconciliation/verification step (§4.3) checks JoPACC's returned
  amount against our own persisted `ChargedAmount`, not against a freshly recomputed conversion.

**Needs your decision:** confirm the rate source/value, and whether fixed 3-decimal rounding away-from-zero is
acceptable, or whether JoPACC's own sandbox responses (once we can see them) dictate something else.

## 8. Sandbox and production requirements

- **Sandbox (Phase 2+ implementation/testing):** isolated worktree + isolated dev DB catalog (following the
  existing `ORBIT_Phase4Commercial_<date>`-style naming convention), outbound HTTPS to
  `jpcjofsdev.apigw-az-eu.webmethods.io` (or whatever sandbox host JoPACC's real docs specify), and — per §2 —
  either real JoPACC sandbox credentials or confirmation that none are required.
- **Production:** real base URL, real credentials (kept out of source control via the standard ASP.NET Core
  secret mechanism — user-secrets in dev, environment variables/secret store in production, never committed),
  a real exchange-rate value confirmed by you, and an explicit go-live approval gate per `AGENTS.md`.
- Both environments need JoPACC's actual answers to the "Unknown" rows in §2 before Phase 2 can be completed —
  this is the hard dependency, not an ORBIT-side gap.

## 9. Implementation phases and acceptance criteria

| Phase | Work | Acceptance criteria |
|---|---|---|
| 2. Design finalization | Resolve §2's unknowns against JoPACC's real docs/sandbox; confirm §7's rate; write a short ADR | All "Unknown" rows in §2 resolved or explicitly deferred with owner sign-off; currency policy approved |
| 3. Schema | Migrations A–D (additive only) | Applied only to an isolated dev DB; `tests/CommercialSystemChecks` still passes; `ORBIT_Development` untouched |
| 4. Provider implementation | `JopaccApiClient` + typed DTOs + `JopaccPaymentProvider`, registered behind config (not yet the default) | Unit/integration tests against JoPACC sandbox for initiate/status (and confirm/refund if they exist); no `Succeeded` outcome ever returned directly from `ChargeAsync`; errors never leak provider detail to the client |
| 5. Reconciliation & webhook | Hosted polling job; webhook handler if supported | A `Pending` payment resolves to `Paid`/`Failed`/`Expired` without any client action; amount/currency/reference cross-checked every time |
| 6. UI | Add `Expired` badge/alert to `Result.cshtml`/`Invoice.cshtml`; hide the simulated test-scenario picker when the active provider isn't `ISimulatedPaymentTestControl` | Full walkthrough in English/Arabic, LTR/RTL, light/dark, desktop/mobile — same bar as the Phase 4 review |
| 7. End-to-end verification | Isolated worktree + isolated DB against JoPACC Sandbox; no real transactions | Real sandbox charge → verified → entitlement activated; real sandbox refund (or confirmed not-supported) reverses correctly; security checklist from the task re-verified item by item |
| 8. Acceptance & merge decision | Owner review | Same gate as Phase 4: owner approval before any commit/merge/push |

---

**Waiting for your approval before any implementation starts**, plus two things only you can supply or decide:
1. JoPACC's actual API documentation, sandbox credentials, or a contact for their integration team (§2) — the
   reference project alone is not enough to safely build confirmation, settlement verification, or refunds.
2. The currency conversion/rounding policy in §7 (rate source and value).
