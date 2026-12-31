# ORBIT Phase 1 — Monetization, Sales, Subscription & Billing Audit (2026-12-14)

**Status: investigation and documentation only. No source code, database, or migration was changed. Nothing was
committed or pushed. No other ongoing ORBIT worktree or task was touched.** This file itself is new and currently
**uncommitted**, per the task's own instruction not to commit or push yet — it awaits the owner's review before
Phase 2 (Business Model Definition).

Produced by four parallel read-only passes over `C:\Projects\ORBIT\ORBIT-MVC` (data model, application
logic/lifecycle, UI/routes + AI quotas, security/financial integrity + existing docs), cross-checked against each
other and against one read-only query set against `ORBIT_Development`. Every claim below is sourced to a file,
line, table, or doc; anything not directly observed is explicitly marked **(inference)** or **(recommendation)**.

---

## 1. Current ORBIT business model (as implemented — not as designed)

There is **no commercial transaction mechanism in ORBIT today.** What exists is a *subscription-tier and
usage-limiting system* for Teachers and Schools, with access changes made exclusively by an ORBIT Admin through an
internal admin tool — never by a payment. Concretely:

- Four named plans exist as hardcoded data (`Orbit.Web/Data/SubscriptionCatalog.cs:22-44`): `teacher-free`,
  `teacher-pro`, `school-starter` ("Free School" — the owner-approved default, not a crippled trial: 5 teachers,
  100 students, publishing/planning/reporting features already included), `school-pro`.
- **No plan has a price.** `SubscriptionPlan` (`SubscriptionCatalog.cs:9-10`) has no `Price`/`Currency` field at
  all — this isn't a bug, it's the absence of the concept. The public pricing page prints the localized string
  `Pricing.PriceSoon` ("pricing coming soon") for every plan (`Views/Public/Plans.cshtml:44`).
- The only way a Teacher or School ever becomes "Pro" is an ORBIT Admin manually calling `Activate` on
  `/admin/subscriptions/{kind}/{ownerId}/activate`, picking a duration (30/90/365 days) and typing a required
  free-text reason (`AdminSubscriptionActionsController.cs:82-139`). No payment, order, or external confirmation is
  involved or required.
- What the system *does* do well is **enforce** whatever plan an owner currently has: real, server-side,
  transactional checks gate publishing lessons/assignments/jobs, adding teachers/students/sections, and
  simulation-lab usage, each counted against the plan's limits (`SubscriptionEntitlements.cs`, consumed by several
  real controllers — see §6).

**Verdict: ORBIT has built the *entitlement/enforcement* half of a commercial system, and none of the *sales*
half** (pricing, checkout, payment, invoicing). This matches `AGENTS.md`'s explicit deferral of "online payments"
(line 18) — the current state is consistent with that decision, not a bug.

## 2. What ORBIT currently sells

**Nothing, literally — there is no checkout.** What exists to be "sold" in the data model, if priced in the
future, is:
- **Teacher Pro** — a higher-limit tier for an individual teacher (exact numeric limits live in the hardcoded
  `SubscriptionCatalog.cs:22-44` dictionary; not all values were re-extracted in this pass — flagged for anyone
  doing Phase 2 pricing work to read in full).
- **School Pro** — a higher-limit tier for a school (more teachers/students/sections/reports than the free
  `school-starter` tier).
- A client-side "checkout" UI already exists for these two (`wwwroot/pricing/pricing.js`), but it is **inert by
  design**: it only activates if `window.OrbitConfig.subscriptionCheckoutEndpoint` is set, and that key is never
  defined anywhere in `wwwroot/shared/config.js`. With it unset, card fields don't render, the pay button is
  disabled, and the page says "Payments are not available yet / No card details can be entered or sent, and no
  subscription will be activated." This is a deliberately-safe, finished front-end stub waiting for a server
  endpoint — not broken code.
- **AI access** is a *separate* concept from these plans (see §4, §8) — currently a blanket on/off switch per
  environment, not a priced add-on.

## 3. Who pays and who benefits

| Role | Pays today | Benefits from a plan |
|---|---|---|
| Student | Never — no subscription/pricing page, nav entry, or route exists for Students at all (confirmed empty in `WorkspaceNavigation.cs`'s student section). | Indirectly, via their enrolled School's plan tier (e.g., more sections/teachers) and whatever a Teacher publishes. |
| Teacher | Nobody actually pays — "upgrade" happens only via Admin manual grant. In the *intended* future model, the Teacher would be the payer for Teacher Pro. | Higher publishing/planning/lab-usage limits once Pro. |
| School (manager) | Same — no payment occurs; an Admin grants School Pro. | Higher teacher/student/section capacity and features; can also restrict individual teachers below the plan ceiling via `SchoolTeacherSubscriptionPermissions` (`Orbit.Web/Data/SubscriptionModels.cs:41-56` — currently 0 rows in `ORBIT_Development`, so every teacher implicitly has full access by default). |
| ORBIT Admin | N/A — administers, doesn't pay or benefit financially. | Sole party who can change anyone's plan. |

**How prices are determined today:** they aren't — no price field exists anywhere in code or schema.
**How access is granted:** by an Admin's manual `Activate` action, enforced afterward by `SubscriptionEntitlements`.
**What happens at expiration:** `SubscriptionCatalog.Effective()` (`SubscriptionCatalog.cs:56-65`) computes this
*lazily on every read* — a Pro subscription past its `ProExpiresAt` is silently treated as Free the next time
anything checks it. No background job, no renewal reminder, no grace period, no notification to the owner.
**Who manages pricing/subscriptions:** only ORBIT Admins, through `/admin/subscriptions/*`. Neither Teachers nor
Schools can self-service upgrade, downgrade, renew, or cancel.

## 4. Existing commercial features by role

- **Student:** none. No free/paid distinction applies.
- **Teacher:** free tier by default (`teacher-free`); can view own usage at `/subscriptions/teacher` (note: **this
  page has no sidebar link** — reachable only via a "My Usage" button on the public pricing page, shown only when
  already signed in as a Teacher — a minor nav gap, §9). Pro tier exists in the data model but only an Admin can
  grant it.
- **School (manager):** starts on the free `school-starter` tier (a real, usable tier per owner decision, not a
  trial); can view own subscription at `/schools/{id}/subscription`; can restrict individual teachers' access
  below the school's plan ceiling at `/schools/{id}/teachers/{id}/subscription-permissions` (this sub-page has
  **no nav entry anywhere** — reachable only from within a teacher's profile/roster page, not independently
  verified by this audit).
- **ORBIT Admin:** full administrative control — directory (`/admin/subscriptions`), activate/extend/reactivate,
  downgrade, and a full audit history per owner, all real and finished (§6, §10).
- **AI access**, across all roles, is governed by a completely separate mechanism (`IAiQuotaPolicy`) that does not
  consult any of the above — see §8.

## 5. Existing database architecture

| Table (schema.name) | Purpose | Key columns | Relationships | Live rows |
|---|---|---|---|---|
| `dbo.Subscriptions` | One row per Teacher *or* School owner's current plan state | `OwnerKind`, `TeacherId`/`SchoolId` (filtered-unique FKs, exactly one set), `PlanId` (string), `ProActivatedAt`, `ProExpiresAt`, `Version` (rowversion for optimistic concurrency) | FK to `Teachers`/`Schools`; 2 DB check constraints enforce owner/plan and Pro-date consistency | 5 |
| `dbo.SubscriptionUsageEvents` | Monthly usage counter per owner per resource kind (Lesson/Assignment/Job/Lab) | `ResourceId` (unique filtered index — idempotent), `PeriodStart`, `CountedAt` | FK to `Subscriptions`; check constraint ties `PeriodStart` to `CountedAt`'s month | 4 |
| `dbo.SubscriptionLabSessions` | 30-minute tokened sessions for a car-lab simulation feature | hashed token, exact-30-minute check constraint | FK to `Subscriptions` (nullable — anonymous/student use is free and untracked here) | 0 |
| `dbo.SchoolTeacherSubscriptionPermissions` | Per-teacher boolean overrides *below* the school's plan ceiling (Publishing/Assignments/LessonPublishing/Planning/Labs/Classes/BasicReports/AdvancedReports/Productivity) | all boolean, default `true` | 1:1 with `SchoolTeacher` | 0 (every teacher currently gets the implicit "all true" fallback) |
| `dbo.SubscriptionAdminAudits` | Append-only log of every Admin plan change | `AdminId`, `Action`, `Reason` (mandatory), before/after `PlanId`/expiry, `OccurredAt` | FK to the acting Admin and the affected owner | 3 |
| `ai.QuotaRules` | Scaffolding table for a future AI-quota-by-plan link (per `AGENTS.md`'s stated intent) | — | **No code anywhere reads or writes it** — dead schema today | 0 |
| `ai.UsageLog` | Per-AI-request telemetry (role, task, elapsed ms, status, model) | — | Unrelated to billing; monitoring only | 24 |

**Missing entirely, confirmed by independent grep across all four audit passes:** any `Order`, `Invoice`,
`Transaction`, `Payment`, `Discount`, `Coupon`, `PromoCode`, or `Refund` table or class, anywhere in the codebase.

**Sample live data** (read-only `SELECT`, `ORBIT_Development`): a Teacher Pro row already *expired* 2026-12-02 (so
`Effective()` now silently returns it as Free on any read), a School Pro active to 2027-06-01, a School Starter
(free, no dates), another Teacher Pro active to 2027-06-01, and a Teacher Free row. This is plausible seeded/demo
data demonstrating the plan-state mechanics — it is not evidence any real transaction has ever occurred, because no
table exists that could record one.

**Can the current schema support a full commercial system without unnecessary restructuring?** Partially.
`Subscriptions`, `SubscriptionUsageEvents`, and the audit table are solid and would likely survive largely as-is.
Adding real commerce needs genuinely new tables (at minimum: a priced-plan or price-point concept, an
order/transaction record, an invoice/receipt record) — this is additive, not a rebuild, **but it is new schema
work, not "turning on" something dormant** (recommendation, see §13).

## 6. Existing sales and subscription lifecycle (traced stage by stage)

| Stage | Status | Evidence |
|---|---|---|
| Discovery | **Implemented** | `GET /pricing` → `Views/Public/Plans.cshtml`, reads `SubscriptionCatalog.All` server-side, public (no login required) |
| Reviewing the price | **Missing** | No `Price` field exists; view prints `Pricing.PriceSoon` for every plan (`Plans.cshtml:44`) |
| Selecting a plan | **Implemented (client-side only)** | `pricing.js: selectPreview` opens an order-summary preview panel |
| Checkout / payment initiation | **Built but permanently inert** | Gated on `OrbitConfig.subscriptionCheckoutEndpoint`, never set in `wwwroot/shared/config.js`; pay button disabled, explicit "not available yet" messaging, no card fields rendered |
| Payment confirmation | **Missing** | Zero payment-gateway code anywhere (`Stripe`/`PayPal`/`Gateway`/webhook — zero hits repo-wide) |
| Creating an order / changing a subscription | **Implemented, but administrative, not transactional** | `AdminSubscriptionActionsController.Activate` — an Admin picks owner + duration + reason; writes `Subscriptions` + `SubscriptionAdminAudits` inside a `Serializable` transaction with row locks (`UPDLOCK,HOLDLOCK`) and an optimistic-concurrency `Version` check |
| Activating purchased features | **Implemented, real, server-side** | `SubscriptionEntitlements.Resolve()`/`.Allows()` consumed by real gated actions (publish lesson/assignment/job, add teacher/student/section, lab session) — each counts real `SubscriptionUsageEvent` rows against `Plan.Limits` inside the same transaction as the action it gates |
| Invoice generation | **Missing** | No `Invoice`/`Receipt` class or table anywhere |
| Renewal | **Implemented as a side-effect of Activate** | Re-running `Activate` extends from the existing expiry if still active, else from now (`AdminSubscriptionActionsController.cs:113-115`) — no self-service renewal |
| Cancellation | **Implemented (Admin-only)** | `Downgrade` immediately reverts to Free, fully audited; no Teacher/School self-service cancel |
| Expiration | **Implemented, lazy, silent** | `SubscriptionCatalog.Effective()` computed on every read, no job, no notification, no grace period |
| Refunds | **Missing** | No code path; consistent with no payment ever having been taken |

### Current actual lifecycle — diagram

```mermaid
flowchart TD
    subgraph DISC["Discovery — implemented"]
        A["Visitor/User opens /pricing"] --> B["Plans.cshtml renders 4 plans<br/>from SubscriptionCatalog"]
        B --> C["Price shown: 'Pricing coming soon'<br/>(no Price field exists in the model)"]
    end

    subgraph CHK["Checkout — built, permanently inert"]
        C --> D["Click 'Select plan'<br/>pricing.js opens order-summary panel"]
        D --> E{"OrbitConfig.subscriptionCheckoutEndpoint<br/>configured?"}
        E -->|"never set"| F["Pay button disabled:<br/>'Payments are not available yet'<br/>no card fields rendered, nothing charged"]
    end

    subgraph ADMIN["Actual activation path — implemented, Admin-only"]
        G["Admin opens /admin/subscriptions"] --> H["Picks owner + duration (30/90/365d)<br/>types mandatory reason"]
        H --> I["AdminSubscriptionActionsController.Activate<br/>Serializable tx + row lock + version check"]
        I --> J[("dbo.Subscriptions<br/>PlanId, ProActivatedAt, ProExpiresAt")]
        I --> K[("dbo.SubscriptionAdminAudits<br/>who / when / why / before+after")]
    end

    subgraph ENF["Entitlement enforcement — implemented, real, server-side"]
        L["Teacher/School attempts a gated action<br/>(publish lesson, add teacher, lab session...)"] --> M["SubscriptionEntitlements.Resolve()<br/>+ SubscriptionCatalog.Effective()"]
        J --> M
        M --> N{"ProExpiresAt > now?"}
        N -->|"No — checked lazily, on read"| O["Silently treated as Free plan<br/>no notification, no background job"]
        N -->|"Yes"| P["Allows() checks feature flag<br/>+ usage count vs Plan.Limits"]
        P --> Q[("SubscriptionUsageEvent<br/>counted")]
        P -->|"within limit"| R["Action allowed"]
        P -->|"over limit"| S["Action blocked"]
    end

    subgraph MISS["Missing entirely"]
        T["No Order / Invoice / Transaction /<br/>Discount / Refund table or class anywhere"]
    end
```

## 7. Existing pages and screenshots

| Page | Route | Reachable from nav for | Authorization |
|---|---|---|---|
| Public pricing/plans | `GET /pricing` → `Views/Public/Plans.cshtml` | Teacher, School (`Nav.Plans`); public otherwise | Public |
| Teacher's own usage | `GET /subscriptions/teacher` → `Views/Subscriptions/Details.cshtml` | **No sidebar entry** — only via a button on the pricing page | `Roles=Teacher` |
| Teacher's usage via a specific school | `GET /schools/{id}/teacher-subscription` | Linked from the page above, not the sidebar | `Roles=Teacher` |
| School's subscription | `GET /schools/{id}/subscription` | `Nav.Plans` (School) | `Roles=School` + manager check |
| Admin subscriptions directory | `GET /admin/subscriptions` | `Nav.AdminSubscriptions` | `Roles=Admin` |
| Admin activate/extend | `GET/POST /admin/subscriptions/{kind}/{ownerId}/activate` | From the directory row | `Roles=Admin` |
| Admin downgrade | `GET/POST /admin/subscriptions/{kind}/{ownerId}/downgrade` | From the directory row | `Roles=Admin` |
| Admin plan-change history | `GET /admin/subscriptions/{kind}/{ownerId}/history` | From the directory row | `Roles=Admin` |
| Per-teacher feature permissions | `GET/POST /schools/{s}/teachers/{t}/subscription-permissions` | **No nav entry found anywhere** | `Roles=School` + manager check |
| Lab-session token endpoint | `POST /api/subscriptions/lab-session` | JSON API, no page | `[AllowAnonymous]` at controller level, role-branched inside |

**Design system:** `Plans.cshtml` and `Details.cshtml` use shared `o-*`/token-based CSS, no hardcoded hex colors
found — compliant with the Aqua & Teal rule. One minor note: `Plans.cshtml` hardcodes `dir="rtl"` on the view
itself rather than deriving it from the active locale, worth a look against the "Arabic RTL and English LTR"
rule (§9).

**Screenshots:** **none exist.** A repo-wide search for screenshot folders or PNGs naming subscription, billing,
pricing, plan, or payment found nothing — every existing screenshot folder in `docs/` belongs to unrelated features
(curriculum, teacher studio, channels, etc.). No prior visual audit of this area has ever been done.

## 8. Implemented, partial, placeholder, and missing functionality — summary

| Area | State |
|---|---|
| Plan tiers (Teacher/School Free+Pro) | **Implemented** (data model, hardcoded catalog) |
| Server-side entitlement enforcement | **Implemented**, real, transactional |
| Admin manual grant/downgrade + audit trail | **Implemented**, real, with concurrency safety |
| Per-teacher permission override below plan | **Implemented** (schema + code), but **unexercised** (0 rows; default is "everything allowed") |
| Pricing (actual numbers) | **Missing** — no field, no value, "coming soon" everywhere |
| Checkout UI | **Placeholder** — real, defensive front-end code, permanently disabled pending a server endpoint that doesn't exist |
| Payment gateway integration | **Missing** entirely — zero code, zero config, zero secrets anywhere |
| Orders / invoices / receipts | **Missing** entirely |
| Discounts / promo codes | **Missing** entirely |
| Refunds | **Missing** entirely |
| Renewal reminders / expiry notifications | **Missing** — expiry is a silent, lazy, read-time check |
| AI usage quota tied to subscription plan | **Missing** — `AGENTS.md`'s stated intent ("AI quotas configurable by role, subscription and feature") is **not yet implemented**; today AI access is a flat environment on/off switch (`ClosedAiQuotaPolicy` always refuses in production; `DevelopmentAiAccess` allows everyone unconditionally in dev) with zero connection to `Subscriptions`/`SubscriptionEntitlements`. `ai.QuotaRules` exists as an empty, unused table — scaffolding for this, not a live feature. |
| Student-facing billing surface | **N/A by design** — Students never pay; no page/nav/route exists for them |

## 9. Technical and business inconsistencies

1. **Teacher's own usage page has no sidebar link** — reachable only one hop deeper, via a button shown on the
   public pricing page. A signed-in Teacher who navigates straight past that page has no direct way to find it.
2. **The per-teacher permission override page has no navigation entry at all** anywhere in `WorkspaceNavigation.cs`.
3. **Two fully disconnected "quota" systems** — the Teacher/School subscription-limits system (§5–6) and the
   AI-request quota system (§8) — despite `AGENTS.md` describing them as one future concept ("AI quotas
   configurable by role, subscription and feature"). This is a design gap to resolve, not a contradiction of a
   stated decision, since that line describes intent, not current state.
4. **`SchoolTeacherSubscriptionPermissions` has zero rows** in `ORBIT_Development` — every current teacher
   implicitly has full access via the code's `?? true` fallback. Worth the owner explicitly confirming this is the
   intended default, since it means the restriction feature has never actually been exercised in practice.
5. **`PROGRESS.md` has no entry at all** for the `SubscriptionFoundation` migration or any of its controllers —
   this entire area of the system was undocumented in the project's own changelog before this audit.
6. **Free-school-subscription decision: confirmed consistent, not contradicted.** `school-starter` ("Free
   School") is a real, meaningfully-provisioned default tier (5 teachers, 100 students, publishing/planning/
   reports already enabled) — not a crippled trial — and a school only ever becomes Pro through an explicit Admin
   action, never automatically or via payment. This matches `AGENTS.md`'s approved decision exactly; flagged here
   only for completeness, per the task's instruction to respect and report on this decision rather than silently
   changing it.
7. Minor: the public pricing page hardcodes `dir="rtl"` rather than deriving direction from the active locale.

## 10. Security and financial risks

Because no payment path exists yet, most classic payment risks (stolen cards, gateway webhook spoofing, chargeback
fraud) are **not yet applicable** — there is nothing to attack. What was checked and found **solid**:

- **No client-trusted price exists to tamper with** — because there is no price field at all, this specific risk
  class doesn't apply yet; whoever adds real pricing must put the authoritative price entirely server-side from
  day one (recommendation, see §13), since there is currently no precedent in this codebase for *any* money value
  being read from a database or config rather than computed — that pattern has simply never been built.
- **Plan/duration selection is server-validated, not client-trusted.** `Activate` only accepts a closed enum
  (`ThirtyDays|NinetyDays|OneYear`); the client never supplies a `PlanId`, price, or date directly.
- **Double-activation / race protection is real**: `Serializable` transactions with `UPDLOCK,HOLDLOCK` row locks
  plus an optimistic-concurrency `Version` token on every mutating action (`Activate`/`Downgrade`/lab-session
  `Start`), returning `Conflict` on a stale version.
- **A genuine, complete audit trail exists** (`SubscriptionAdminAudits`) for every plan change — who, when, why,
  before/after plan and expiry.
- **No payment-related secret, key, or credential exists anywhere** — checked every `appsettings*.json` (all
  environments) and the full source tree for Stripe/PayPal/gateway/webhook-secret/API-key/card-number/CVV-shaped
  strings; zero real hits (one keyword-shaped false positive in `pricing.js` was checked and ruled out).
- **No activation anywhere currently requires proof of payment** (no `PaymentStatus`/`PaymentConfirmed` field
  exists) — expected, since no payment exists, but worth stating plainly: there is currently zero distinction in
  this system between "paid" and "an Admin decided to grant this," which is the central gap Phase 2 needs to close
  for a real commercial launch.

**Risk, not yet realized but worth flagging for Phase 2 design:** the dormant checkout JS (`pricing.js`) already
validates that any future redirect URL is `https:` before navigating — a good sign the front-end was built
carefully — but whoever implements the real `subscriptionCheckoutEndpoint` must treat *that new endpoint* as the
trust boundary: it must compute price/plan itself, never accept either from the client, and must never grant
access before the gateway confirms payment (the opposite of today's Admin-grants-immediately pattern, which is fine
for a free/manual system but would be a real vulnerability if reused unchanged for a paid self-service one).

## 11. Proposed commercial models and alternatives (for the owner's consideration — none selected, none implemented)

1. **Keep manual/Admin-mediated billing** (lowest engineering cost): Teachers/Schools pay the owner through an
   existing channel (bank transfer, cash, etc.), the owner or an Admin records the payment somewhere, and the
   already-built `Activate` flow is used as-is to grant access. No new schema or gateway needed; scales poorly and
   has no financial audit trail beyond the existing "reason" text field.
2. **Self-service with a payment gateway** (the path the existing `pricing.js` stub already points toward): add a
   Price to the plan model, an Order/Transaction table, wire a real gateway behind `subscriptionCheckoutEndpoint`,
   and have a successful payment webhook call the equivalent of today's `Activate` logic automatically. Highest
   build cost; matches the UI that already exists.
3. **Hybrid**: Teacher/School requests an upgrade and is shown a price and payment instructions (bank transfer,
   invoice, or a simple gateway link); an Admin confirms receipt and the existing `Activate` flow runs. Medium
   cost; keeps a human in the loop, which may suit a Jordan-market, lower-transaction-volume launch.
4. **AI quota as a paid add-on, independent of Teacher/School plan tier**: keep the current separate `IAiQuotaPolicy`
   mechanism but add a real, numeric, role/plan-aware implementation (replacing `ClosedAiQuotaPolicy`'s blanket
   refusal) — this could be bundled into option 1/2/3 above or kept as its own, separately-priced track.

## 12. Business decisions that require the owner's approval before Phase 2

1. Which commercial model (§11, or another) to pursue, and for which plans (Teacher Pro, School Pro, AI access, or
   a mix).
2. **Actual prices**, currency, and billing period(s) — none exist today.
3. Whether the free-school-subscription policy (confirmed intact, §9.6) extends unchanged into the paid model, or
   whether some schools should eventually be charged.
4. Whether AI access should become tied to the Teacher/School subscription plan (as `AGENTS.md` already signals
   intent for) or remain a separate, independently-governed quota track.
5. Who is legally/operationally the merchant of record, and what invoice/receipt format is required (tax,
   Jordanian commercial-registration, or other compliance needs this audit did not investigate).
6. Whether self-service renewal/cancellation/refunds are required at launch, or whether Admin-mediated management
   (as today) is acceptable short-term.
7. Whether a discount/promo-code capability is needed at launch.

## 13. Recommended implementation roadmap (sequencing proposal only — not started)

1. **Phase 2 (business model definition)** — resolve §12's open decisions; produce real prices, currency, billing
   periods, and a chosen commercial model.
2. **Phase 3 (schema & architecture design)** — design the additive schema this needs (a priced-plan concept, an
   Order/Transaction record, an Invoice/Receipt record, optionally a Discount/PromoCode table); decide the AI-quota
   integration approach from §11.4. No migration created yet.
3. **Phase 4 (gateway selection & integration)** — pick a payment gateway (explicitly out of scope for this audit
   per the task's own constraints); implement the `subscriptionCheckoutEndpoint` the existing front-end already
   expects, with server-side price computation and payment-confirmed-before-activation enforcement (§10).
4. **Phase 5 (self-service lifecycle)** — renewal reminders before lazy expiry, self-service cancellation, and
   (if approved) refunds.
5. **Phase 6 (navigation/UX cleanup)** — fix the two orphaned pages noted in §9.1–9.2; take the first screenshots
   of this area; decide the RTL/locale fix for `Plans.cshtml`.
6. **Phase 7 (security & compliance pass)** — re-run a security review once a real gateway and price exist (the
   checks in §10 will need re-verification against the new code, not just this pre-gateway baseline).

---

*This report is documentation only. No code, database, business rule, or pricing/subscription rule was created or
changed in producing it. Written 2026-12-14, Claude Code, as four parallel read-only audits cross-checked against
each other and against a read-only query pass over `ORBIT_Development`.*
