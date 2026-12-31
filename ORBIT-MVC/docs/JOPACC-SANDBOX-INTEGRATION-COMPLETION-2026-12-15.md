# JoPACC Payment Gateway — Sandbox Integration, Completion Report

**Status:** Sandbox integration built and verified live against JoPACC's real sandbox gateway. Nothing committed,
merged, or pushed. Isolated worktree: `C:\Projects\ORBIT-wt\jopacc-payment-sandbox` (branch
`jopacc-payment-sandbox`, from `orbit-mvp-integration` @ `596f7d6`). Isolated database:
`ORBIT_JopaccSandbox_20261215` (LocalDB instance of the same name). Production payments remain disabled.

Builds on the Phase 1 audit/plan: `docs/JOPACC-PAYMENT-INTEGRATION-PLAN-2026-12-15.md` (same folder).

## 1. What was built

- `Orbit.Web/Commercial/Payments/Jopacc/`: `JopaccOptions`, `JopaccApiClient` (typed, two operations only:
  initiate + status), `JopaccSandboxPaymentProvider` (`IPaymentProvider`), `JopaccPendingPaymentReconciler` +
  `JopaccReconciliationBackgroundService`.
- `Orbit.Web/Commercial/CommercialCurrencyRateService.cs`: the admin-configurable USD→JOD rate, audited the same
  way a plan price is; shared conversion/rounding helper used by both the checkout preview and the real charge.
- One additive EF Core migration (`20261215184236_JopaccPaymentSupport`): 5 new nullable columns on
  `CommercialPayments` (`ChargedAmount`, `ChargedCurrency`, `ExchangeRateApplied`, `LastObservedProviderStatus`,
  `LastObservedAt`) and one new table, `CommercialCurrencyRates`. **Reduced from the 4 migrations proposed in
  the plan to 1**, per your instruction to minimize schema changes: no new `Expired` enum/status value was
  needed (an expired payment is simply recorded as `Failed` with a distinct `"Expired: ..."` reason — no schema
  change), and the dedicated provider-call audit table was deferred in favor of structured server logs for this
  Sandbox phase (§6).
- Admin console: a new **Payments** tab (`/admin/commercial/payments`) — set/view the exchange rate, and review
  every JoPACC payment stuck `Pending`: "Check now" (asks JoPACC's status endpoint again), "Confirm payment"
  (the only way a JoPACC payment ever becomes `Succeeded`), "Mark as failed".
- Checkout page: shows the exact JOD amount and rate before `Pay` is clicked, using the identical
  conversion/rounding the real charge uses. The Simulated-provider test-scenario picker now only renders when
  the active provider actually implements `ISimulatedPaymentTestControl` — it no longer shows (and would do
  nothing) against a real provider.
- `AGENTS.md` updated: "online payments" removed from the deferred-features list, replaced with a line pointing
  at this work and reiterating production stays disabled. **Note:** `AGENTS.md` had an unrelated, uncommitted
  edit already in progress from another session when I touched it (reshaping the Workspace/ownership bullets) —
  I only edited the one "Defer..." line, so that other edit is untouched and still sitting there, uncommitted,
  for its own session to finish.

## 2. Design decisions, each following directly from Phase 1's findings

- **`ChargeAsync` never returns `Succeeded`.** It always returns `Pending`. A CliQ push payment needs the
  customer's own bank-app approval; JoPACC accepting the initiation request only means it was received.
- **No invented contracts.** `RefundAsync` always fails cleanly with an explicit message — JoPACC's PIS has no
  confirmed refund/reversal endpoint, so this phase does not call one. `IPaymentWebhookHandler` is not
  implemented — no confirmed webhook contract. `CommercialWebhookController` keeps returning 404 for this
  provider too, same as it already does for Simulated.
- **Settlement is a human decision, not inferred.** JoPACC's real status vocabulary isn't documented (see §4).
  Rather than guess which string means "paid," the reconciler only *records* what JoPACC's status endpoint
  returns; an Admin reads it and clicks Confirm or Mark failed themselves. That manual step is the
  "independently verified settlement" the task required, in the only honest form available right now.
- **Deterministic idempotency.** The key sent to JoPACC is derived from the order id, not a fresh GUID per call
  like the reference project's own code — so a retry of the same logical charge reaches JoPACC the same way
  twice, as `IPaymentProvider`'s own contract requires of a real provider.
- **Production stays disabled structurally, not just by convention.** `CommercialServiceRegistration` throws if
  `Orbit:Commercial:PaymentProvider=JopaccSandbox` is ever combined with `IsProduction()`. The default
  (anywhere this setting is absent) is still `SimulatedPaymentProvider`, unchanged.

## 3. Currency conversion — implemented exactly as approved

USD stays the subscription price; JOD is only ever computed at charge time via the admin-configurable rate
(`CommercialCurrencyRateService`), rounded to 3 decimal places (JOD's subunit is the fils, 1/1000, not the cent)
with `MidpointRounding.AwayFromZero`. The checkout page shows the customer the exact JOD amount and rate before
they click Pay — verified live: **$20.00/mo at rate 0.708 → 14.160 JOD**, **$200.00/yr → 141.600 JOD**, matching
exactly what was then actually charged. `CommercialPayment.ChargedAmount/ChargedCurrency/ExchangeRateApplied`
persist the USD price (on the order), the rate, and the exact JOD amount together, so a later refund would read
these back rather than recompute at a possibly different rate (moot today since `RefundAsync` always refuses,
but the fields exist for when it doesn't).

## 4. Verified against the REAL JoPACC sandbox — not mocked

Every check below ran live HTTP calls to `https://jpcjofsdev.apigw-az-eu.webmethods.io` (the same sandbox host
the reference project uses). Two real, concrete findings came only from doing this, not from reading the
reference code:

1. **`batchBooking` and `numberOfTrx` must be JSON strings** (`"true"`, `"1"`), not a boolean/number — confirmed
   by matching the reference project's own literal code exactly (`CheckoutController.cs`: `batchBooking = "true"`),
   after the obvious typed version (`true`/`1`) was rejected with `"groupHeader.batchBooking" must be a string`.
2. **The sandbox's own validation is not fully deterministic.** The same request shape, with `amount` as a
   string, was *accepted* (HTTP 201) on one call, then *rejected* (`"...amount" must be a number`) on a later,
   structurally identical call. The fix (send `amount` as a real JSON number, matching the reference project's
   own unquoted `plan.Price`) then worked consistently across every later run. This is itself a real finding
   worth flagging to JoPACC or your own integration contact: **a sandbox that enforces a type inconsistently is
   not a reliable substitute for written API documentation**, which reinforces §2 of the Phase 1 plan rather
   than resolving it.

Confirmed real responses observed (sandbox, 2026-12-15, via `tests/JopaccSandboxChecks`):

- Initiation: HTTP 201, `{"messageId":"msg-...","totalResult":"Accepted", ...}` — a real, JoPACC-generated
  `messageId` (not something this code invents), captured as `CommercialPayment.ProviderReference`.
- Status check: HTTP 200, `{"messageId":"...","totalResult":"Accepted", ... "settlementDate":"...",
  "fees":[],"accounts":[],"agents":[],...}` — a much richer shape than the reference project ever reads; this
  code still only reads `totalResult`, on purpose (§2 of the plan: nothing beyond what's confirmed).
- **`"Accepted"` is the only status value observed in this sandbox run.** It is not, by itself, evidence of
  final settlement (nothing in this flow involved a real customer approving anything) — it almost certainly
  means "request received," which is exactly why this integration never treats it as proof of payment.
- Refund attempt: `IPaymentProvider.RefundAsync` was exercised through the real
  `CommercialRefundService.RequestAsync` → `DecideAsync` flow and failed cleanly with the expected message;
  the teacher's entitlement was confirmed unchanged (not reversed) afterward.

## 5. Automated and live verification performed

- **`tests/JopaccSandboxChecks`** (new, mirrors the existing `CommercialFixture`/`CommercialSystemChecks`
  pattern): seeds its own isolated fixture and runs 18 checks against the real sandbox — **18/18 pass**.
  Covers: provider identity, charging refused before a rate exists, rate persistence/audit, a real charge
  (Pending, JOD amount/currency/rate recorded correctly), order/subscription staying untouched while Pending,
  reconciliation recording the real observed status without resolving anything, manual confirmation activating
  the subscription and issuing the invoice, refund failing cleanly with the entitlement intact, and a second
  payment expiring cleanly (`FailPendingAsync`, `"Expired: ..."` reason) once past the configurable window
  (simulated by passing a later `now`, not by actually waiting).
- **`tests/CommercialSystemChecks`** (existing Phase 4 regression suite, Simulated-provider path): **61/61
  pass** after updating its hardcoded table count (11→12, for the new `CommercialCurrencyRates` table) — zero
  behavioral regression to the existing simulated-provider system.
- **Full solution build**, Debug and Release: 0 errors.
- **Live browser verification** (isolated catalog, port 5541, following the project's established UI-check
  recipe): logged in as a seeded teacher, opened checkout for a Teacher Pro Monthly and then Annual upgrade, saw
  the JOD preview render correctly (14.160 / 141.600 JOD), clicked Pay — a real sandbox charge — landed on the
  `PendingPayment` result page; logged in as the seeded admin, opened the new Payments tab, saw the pending
  payment with its charged amount, clicked "Check now" (live call, recorded `"Accepted"`), clicked "Confirm
  payment" — the teacher's subscription activated and an invoice was issued, verified both via the UI and the
  database.

## 6. Known limitations / deliberately deferred in this phase

- **Dedicated provider-call audit table** (`CommercialPaymentProviderEvents` from the original 4-migration
  proposal) was not added — every JoPACC request/response is already logged via `ILogger` inside
  `JopaccApiClient` (server-side only, never relayed to the client), which is sufficient for a Sandbox phase;
  a durable, queryable table is a reasonable addition before any production rollout, not before.
- No webhook receiver, no confirmation-endpoint usage, no refund execution — all explicitly disabled per §2,
  pending JoPACC's real documentation.
- The 15-minute pending-payment expiry window is a conservative default, not a documented JoPACC value (the
  real CliQ customer-approval window is still unconfirmed).

## 7. Remaining production blockers (unchanged from Phase 1, now evidence-backed)

1. **Authentication to JoPACC** — still completely unconfirmed; the sandbox accepted every call with no
   credential of any kind. Production almost certainly needs one.
2. **Refund/reversal capability** — no evidence one exists in PIS v0.4.3 at all.
3. **Webhook/push-notification support** — unconfirmed.
4. **Full settlement-status vocabulary** — only `"Accepted"` has ever been observed; what a declined, reversed,
   or genuinely settled payment looks like is still unknown.
5. **Sandbox validation is not fully deterministic** (§4) — a real reason to insist on JoPACC's own written API
   contract before production, rather than treating further sandbox probing as sufficient on its own.
6. Production base URL, credentials, and onboarding process are all still unknown.

**Bottom line:** the Sandbox integration is complete, reuses the existing commercial architecture with no
parallel system, is verified end-to-end against the real sandbox (not a mock), and production stays structurally
disabled. The one hard dependency from Phase 1 is unchanged and now reinforced with evidence: JoPACC's own API
documentation or a direct integration contact is needed before any of items 1–4 above can be built for real.
