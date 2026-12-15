# ORBIT Phase 4 — Commercial System Completion Report (2026-12-14, continuation)

**Status:** All approved Phase 4 scope is implemented and verified. Still in the isolated worktree
`C:\Projects\ORBIT-wt\commercial-system-phase4\ORBIT-MVC`, branch `commercial-system-phase4`, **not committed, not
merged, not pushed**. `ORBIT_Development` was never touched; all verification ran against the isolated LocalDB
catalog `ORBIT_Phase4Commercial_20261214`. This report supersedes nothing in
`PHASE4-COMMERCIAL-SYSTEM-IMPLEMENTATION-2026-12-14.md` (the first-pass report) — it covers only what was added or
fixed in this continuation: the database review, the remaining interfaces, usage metering, the payment-architecture
refactor, and a full browser-based end-to-end verification pass that found and fixed two real bugs.

---

## 1. Database architecture review

A full review of the 15 `Commercial*`/`ai.*` tables against the pre-existing ORBIT schema found **no duplication
and no must-fix structural issue**:

- No pre-existing Order/Invoice/Payment/UsageLimit/Quota entity exists anywhere else in `Orbit.Web/Data` — every
  one of the 15 tables has a distinct, non-overlapping responsibility (confirmed by repo-wide search).
- Every FK is indexed on its real query path (owner lookups, status filters, invoice numbering).
- Concurrency protection is present exactly where needed: a `rowversion` on every row an admin or customer can
  race to edit (`CommercialPlanPrice`, `CommercialExtensionPackageDef`, `CommercialOrder`, `CommercialRefundRequest`,
  `AiCreditPackage`, `AiServicePricing`, `AiCreditLedger`); money-state transitions instead use
  `SELECT ... WITH (UPDLOCK,HOLDLOCK)` inside `Serializable` transactions (`CommercialPayments`,
  `AiCreditLedgers`) — a legitimate alternative to optimistic concurrency for a single authoritative write path.
- Historical data is correctly immutable: `CommercialInvoices`/`CommercialInvoiceLines` are append-only (enforced
  in `OrbitIdentityContext`'s `SaveChanges` override, not just convention); `CommercialAdminAudits` is append-only
  and generic (does not duplicate the pre-existing, subscription-specific `SubscriptionAdminAudit`).
- The migration's `Down()` drops every child table before its parent, in correct dependency order, and touches
  only the 15 new tables — never `AspNetUsers`, `Subscriptions`, or anything pre-existing. Rollback is safe.

One genuine gap this review surfaced in the *application code* (not the schema): `CommercialPurchasedExtension`
had no link back to the order that purchased it, so a refund could not reliably reverse the *exact* grant it paid
for. Fixed with an additive `OrderId` column (unique index + FK) — see §4.

## 2. Complete interfaces — delivered this pass

All ten required surfaces now exist as real, working Razor views over the real backend (no mockups, no stubs):

| Surface | Where | Notes |
|---|---|---|
| Public pricing page | `/pricing/pricing.html` (`Views/Public/Plans.cshtml`) | All 5 plans (Student, Teacher Free/Pro, School Free/Premium), real prices/limits/add-ons/AI-credit packages, read live from `CommercialAdminConfigService`/`AiCreditLedgerService`/`SubscriptionCatalog` |
| Student subscription hub | `/subscriptions/student` | AI credits, storage, billing history, credit/storage purchase |
| Admin commercial console | `/admin/commercial/*` | 7 tabs: Overview, Plans & pricing, Extensions, AI pricing, Orders, Invoices, Refunds & audit |
| Extension package purchasing | Teacher/School/Student plan pages | Real `o-stepper` component, server-priced, server-enforced |
| AI-credit purchasing | Teacher/School/Student plan pages | Real `AiCreditPackage` catalog, real checkout |
| Billing & transaction history | Teacher/School/Student plan pages | Real invoice list per owner |
| Invoice viewing and downloading | `/invoices/{id}`, `/invoices/{id}/download` | Real frozen-price invoice; download is a genuine attachment (self-contained HTML a browser saves and can print to PDF — not a fabricated PDF claim) |
| Refund management | Invoice page (request) + Admin Refunds tab (decide) | Request → admin approval → **actual execution** (simulated provider + entitlement reversal), live-verified |
| Commercial reports | Admin Overview tab | Real aggregates: paid orders this month, revenue this month, active paid subscriptions, pending refunds |
| Renewal/upgrade/downgrade/expiration/cancellation | Teacher/School plan pages | "Renew now", "Cancel/Resume automatic renewal" — see §5 |

The reusable quantity stepper (`o-stepper`) approved in Phase 3 is now real: `wwwroot/shared/orbit-components.css`
+ `wwwroot/shared/orbit-stepper.js` + `Views/Shared/_OrbitStepper.cshtml`, matching the approved mockup's behavior
spec exactly (0..max clamping, live price, accessible labels, RTL mirrors for free, degrades to a plain number
input with no JS).

## 3. Usage and entitlement enforcement

**Storage metering is now real**, closing the one gap explicitly disclosed in the first-pass report:

- `SubscriptionCatalog.SubscriptionLimits` gained a real `StorageBytes` field, set from the approved business
  rules (Teacher Free 1 GB, Teacher Pro 20 GB, School Free 5 GB, School Premium 250 GB); Students have no plan
  concept by design, so their 500 MB is a flat constant (`SubscriptionCatalog.StudentStorageBytes`), the same
  pattern already used for their flat 50 monthly AI credits.
- `CommercialExtensionService.UsedStorageBytesAsync` sums **real, already-stored bytes** from ORBIT's existing
  file tables (`TeacherCvs`, `SubmissionAttachments`, `ChannelPostFiles`) — never an estimate or a side-counter
  that could drift from reality. A Teacher's own `Independent` channels count against their personal quota; a
  School's `School` channels count against the School's quota — never both for the same file.
- `SubscriptionEntitlements.CanUploadFile`/`StorageStatusAsync` is the one server-side enforcement point, wired
  into all three real upload paths: a teacher's CV (`AccountController.TeachingProfile`), a student's assignment
  attachment (`EducationalAssignmentsController.SaveSubmission`), and a channel post attachment
  (`ChannelWorkspaceController.CreatePost`) — never just a UI check. A shrinking or zero-byte change is always
  allowed; only genuinely new bytes are checked against the real remaining headroom.
- The UI shows real used/limit, a live percentage, an 80% warning and an "exhausted — new uploads blocked, nothing
  deleted" message, per the approved policy.
- Extension packages (+10 GB "any account", +50 GB "school") now genuinely raise the enforced limit — live-verified
  in the browser (buying +10 GB raised a Teacher's limit from 1 GB to 11 GB exactly) and covered by an automated
  check that also verifies the exact-boundary case (fits exactly vs. exceeds by 1 byte).
- Unfinished AI features remain structurally unsellable: Exam/Presentation/FileAnalysis still have no
  `ai.ServicePricing` row, and the Admin AI-pricing tab shows them as plain "not available" rows with no editable
  form at all (verified live).
- Free entitlements are preserved; School Premium's coverage numbers are still a benefit threshold, never a cap.

## 4. Payment architecture (still fully simulated — no real gateway integrated)

`ISimulatedPaymentProvider` is now cleanly separated into a provider-neutral contract and an isolated simulated
implementation:

- `Orbit.Web/Commercial/Payments/IPaymentProvider.cs` — `ChargeAsync`/`RefundAsync`, `PaymentOutcome` enum,
  `PaymentChargeResult`/`PaymentRefundResult` records. `CommercialCheckoutService` and `CommercialRefundService`
  depend only on this interface.
- `Orbit.Web/Commercial/Payments/Simulation/SimulatedPaymentProvider.cs` — the only implementation today,
  registered as `IPaymentProvider` in `CommercialServiceRegistration`. A real gateway later is one new class plus
  one DI-registration line change; nothing else in the checkout/refund flow changes.
- **Test-scenario forcing is structurally isolated**, not just policy: `ISimulatedPaymentTestControl` is a
  separate, narrow interface only `SimulatedPaymentProvider` implements. `CommercialCheckoutService` only ever
  calls `provider.ChargeAsync(...)` on the neutral interface; it reaches the test-control surface only via an
  `is ISimulatedPaymentTestControl` check, which is always false for any real provider. The checkout page only
  renders the scenario selector when `!IWebHostEnvironment.IsProduction()` — in Production there is no control to
  find, not just a hidden one.
- **Refund execution is now real** (closing a disclosed first-pass limitation): approving a refund calls
  `IPaymentProvider.RefundAsync`, records its provider reference, and — in the same transaction — reverses the
  exact entitlement that order granted: downgrades the plan immediately (a refunded purchase keeps no paid
  benefit), cancels the exact `CommercialPurchasedExtension` the refunded order created (via the new `OrderId`
  link, never a different purchase of the same package), or claws back unspent purchased AI credits (clamped to
  what's actually left, via a new `AiCreditTransaction` "Refund" kind). Live-verified end to end in the browser:
  request → admin approval → storage limit reverted exactly, invoice shows "Approved — USD 2.00 refunded."
  *Known simplification:* if an order extended an already-active Pro period, the immediate downgrade also
  forfeits time that predates that order — acceptable for the 7-day-window/duplicate-payment cases this phase
  supports, not something a longer-lived subscription-proration system would do.
- **Verified-webhook extension point**: `IPaymentWebhookHandler` (optional capability) + `CommercialWebhookController`
  at `commercial/webhooks/{provider}` — anonymous, no ORBIT auth (a real gateway can't carry a cookie), refuses
  every request today with 404 because `SimulatedPaymentProvider` deliberately does not implement it (there is no
  real gateway to receive a callback from). `CommercialCheckoutService.FailPendingAsync` was added as the
  async-failure counterpart to the existing `ConfirmPendingAsync`, for a future webhook to call either.
- **Idempotency**: unchanged and already correct — `ChargeAsync`/`RefundAsync` are expected to be idempotent per
  order/reference on the provider's own side (documented on the interface); the existing unique index on
  `CommercialPayments.OrderId` plus the serializable row lock remain the backstop against two *local* requests
  racing.

## 5. Subscription renewal / upgrade / downgrade / expiration / cancellation

- **Renewal**: the existing "Upgrade" route is reused for "Renew now" — buying another period while already Pro
  correctly extends from the current expiry (pre-existing, re-verified).
- **Cancellation**: `CommercialSubscriptionLifecycleService` now reads/writes `CommercialAutoRenewPreferences` (a
  table that existed since the original migration but had no service touching it). "Cancel automatic renewal" /
  "Resume automatic renewal" is live-verified on the School Premium plan page; per the approved policy, it never
  cuts access short — `SubscriptionCatalog.Effective()` already reverts to Free only once `ProExpiresAt` passes,
  independent of this flag.
- **Expiration/downgrade**: unchanged, pre-existing, correct lazy-expiry behavior; the Admin's immediate-downgrade
  action (forfeiting remaining time) remains an Admin-only action, as before — never offered as a self-service
  control, since the approved policy only promises self-service *cancel-renewal*, not *cancel-with-forfeiture*.

## 6. Global UX

- **Selection over typing**: the quantity stepper everywhere a bounded count is picked; Approve/Deny as distinct
  buttons, never a dropdown, for refund decisions.
- **No raw technical IDs in customer-facing text**: re-verified on every new page — plan IDs/GUIDs appear only in
  `href`/route values. (The Admin console is not customer-facing; it does show short reference IDs for
  orders/invoices for support purposes, per its own stated scope.)
- **Shared design tokens**: every new page/form reuses `orbit-components.css`'s existing `o-*` vocabulary; two
  small, safe additions were made to it (`.o-stepper`, `.o-progress.warning/.danger`, and an `overflow-wrap`
  fix for long invoice numbers on narrow screens — found during the mobile screenshot pass).
- **Arabic RTL / English LTR**: every new string goes through real resx localization (no hardcoded UI text);
  spot-checked in both languages on every new page.
- **Mobile responsiveness**: screenshotted the public pricing page and the Teacher plan page at 375×812 — cards
  stack, the stepper's 32px touch targets are preserved, no horizontal scroll.
- **Accessible controls**: every stepper button is a real `<button>` with an `aria-label`; every new form field has
  a real `<label>`; error/success states use `role`-appropriate alerts, not color alone.

### Two real bugs found and fixed during this pass (not pre-existing — introduced earlier this session, caught by live verification)

1. **Literal `{0}`/`{1}` placeholders shown to users** on the public pricing page and the storage/extension
   purchase sections: `IHtmlLocalizer<T>`'s `LocalizedHtmlString.Value` is the *raw, unformatted* resource
   template — argument substitution only happens in `WriteTo` (a direct `@L[...]` in markup). Every place a
   parameterized lookup was read via `.Value` inside a C# helper function now goes through a plain
   `IStringLocalizer<T>` instead, whose `.Value` is already formatted. Fixed in `Plans.cshtml`, `Details.cshtml`,
   `Student.cshtml`. Confirmed clean in English and Arabic after the fix.
2. **A real 500 error** clicking "Save cost" on the Admin AI-pricing tab: `CommercialAdminAudits.Action` was
   `varchar(20)`, but `"SetServiceCreditsCost"`/`"SetCreditPackagePrice"` are 21 characters — SQL Server truncation
   threw instead of silently truncating. This exact save path had never been exercised by any automated check
   before this session's live browser click found it. Fixed with an additive migration widening the column to 40,
   and three new automated checks now cover `SetExtensionPackagePriceAsync`/`SetServiceCreditsCostAsync`/
   `SetCreditPackagePriceAsync` specifically (placed last in the check script, since each mutates shared pricing
   config that earlier checks depend on being unchanged). Re-verified live after the fix: the save now succeeds
   and the full, untruncated action name appears correctly in the audit log.

   A related regression-harness-only bug was found and fixed while adding that coverage: the harness's own
   deliberate "prove append-only is enforced" check left its test entity permanently `Modified` in the shared
   `DbContext` (the append-only guard throws *before* EF's own save, so EF never reverts the entry's state) — any
   later, unrelated `SaveChangesAsync` call in the same run would silently try to re-save it and fail. Fixed by
   explicitly resetting that entry to `Unchanged` after the deliberate failure. This affected only the test
   harness, never the production code path.

## 7. End-to-end verification performed

- **Release build**: whole solution (`Orbit.Web`, `Orbit.Ai`, `Orbit.IdentityCheck`) — 0 errors.
- **Automated regression**: `tests/CommercialSystemChecks` — **60/60 pass** (up from 45, then 56 after the first
  continuation pass; 4 new checks added this pass for refund-execution reversal, storage metering, and the
  AI-pricing/extension/credit-package admin-save path that found the bug above).
- **Database integrity**: `DBCC CHECKDB` clean; 0 untrusted FKs; 0 untrusted CHECK constraints — checked after the
  regression suite had mutated real data, not just on the pristine seeded state.
- **Live browser walkthrough**, both English and Arabic, against the real running app on the isolated DB:
  - Public pricing page: all 5 plans, add-ons, AI-credit packages — real numbers, no placeholder leaks (after
    the fix), culture switch, mobile layout.
  - Teacher plan page: storage bar, buy +10 GB storage (stepper live price), checkout with the verification-only
    test-scenario selector, a **failed** payment (no charge, no grant), then a **succeeded** payment (storage
    limit actually increased), invoice page, invoice download link, refund request.
  - Admin console: approved that refund live — the teacher's storage limit reverted to exactly its pre-purchase
    value, the invoice page updated to "Approved — refunded," and the admin audit log showed the real entry.
  - School plan page: School Premium plan, "Cancel automatic renewal" toggle (flips to "Resume," persists),
    extension packages (+100 students, +10 teachers) rendered correctly.
  - Student hub: 50/50 included credits, 500 MB storage, credit/storage purchase links, empty billing history.
  - Admin console: all 7 tabs loaded with real data (Overview KPIs, Plans & pricing incl. "School Premium" display
    name, Extensions, AI pricing incl. the 3 unbuilt services correctly un-editable, Orders, Invoices, Refunds &
    audit) and a live price edit on the AI-pricing tab (the bug fix above).
  - A new "Commercial" tile was added to the Admin dashboard's quick-links grid — the console was previously only
    reachable by typing its URL directly.

Screenshots of the public pricing page (desktop/Arabic, mobile) and the Teacher plan page (desktop/English,
mobile) were captured during this session; ask if you'd like them exported as files.

## 8. Remaining limitations (honest, not hidden)

1. No *real* storage-usage metering existed before this pass; it is now real and enforced, but it covers only the
   three file tables that exist in ORBIT today (teacher CVs, assignment attachments, channel post files) — any
   future new file-storage feature must remember to count against the same quota, since nothing enforces that
   automatically.
2. Pending-payment confirmation is still a manual call (`ConfirmPendingAsync`), not an automated bank-webhook
   simulation — unchanged from the first pass. The webhook extension point now exists in code, but nothing calls
   it, since there is no real gateway to call it.
3. AI-credit ledger "included per period" is computed once per calendar period and does not shrink immediately if
   a plan is downgraded or refunded mid-period (it also doesn't shrink on a normal admin-triggered downgrade,
   pre-existing behavior) — discovered while live-testing the new refund-reversal path. This is mildly generous to
   the customer, never a way to get more than entitled across periods, and matches the existing "resets without
   rollover, once per period" design; not changed, since altering it is a product decision beyond this phase's
   scope.
4. The downloadable invoice is a self-contained HTML file, not a generated PDF (no new PDF dependency was added
   this phase) — openable, printable to PDF by the browser, genuinely downloadable, but not a PDF file itself.
5. The Admin console's Invoices tab does not link to the customer-facing `/invoices/{id}` view, because that
   view's ownership check only allows the real Teacher/School/Student owner, not an Admin — shown as plain data
   instead of a link that would 403.
6. Refund requests have no duplicate-prevention beyond the UI hiding the form once one exists for an invoice; the
   service layer itself doesn't block a second request at the data level (low risk: an admin reviewing duplicates
   would simply deny the second one).

## 9. Real payment-gateway readiness

Unchanged conclusion from the first pass, strengthened by this pass's refactor: the swap seam is now the clean,
provider-neutral `IPaymentProvider` interface (not the old `ISimulatedPaymentProvider`). Adding a real gateway
needs: (a) one new class implementing `IPaymentProvider.ChargeAsync`/`RefundAsync` against the real API, using the
order id as an idempotency key; (b) one new class implementing `IPaymentWebhookHandler` for verified async
callbacks, which `CommercialWebhookController` already routes to `ConfirmPendingAsync`/`FailPendingAsync`; (c) one
DI-registration line change in `CommercialServiceRegistration`. No change to `CommercialCheckoutService`,
`CommercialRefundService`, any controller, or any view is required. Refund execution against a real gateway is
already wired through the same `RefundAsync` call the simulated provider already proves works end to end,
including the entitlement-reversal side.

---

*Continue autonomously per the task's instruction; nothing here was committed, merged or pushed. Stopped only to
report, as instructed, now that all approved Phase 4 scope is implemented and verified.*
