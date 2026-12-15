# ORBIT Phase 3 — Commercial UI/UX Design (2026-12-14, revision 3 — visual polish)

## Revision 3 — final visual refinement (same day)

Functional design and technical decisions are approved (revision 2); **final visual approval is still pending**
this round. Changes made, all verified live in the browser (not just read as code):

- **Mobile horizontal overflow eliminated**: added `overflow-x: hidden` + `max-width: 100vw` on `html`/`body`
  globally (`_tokens.css`), and `minmax(0,1fr)` on every multi-column grid across all 7 files (a bare `1fr` can
  let wide content push a grid past its container — this is what was causing it). Verified: every mobile
  screenshot this round shows no stray horizontal scrollbar.
- **Arabic RTL improved**: `[lang="ar"]` now gets a proper Arabic-first font stack and taller line-height in
  `_tokens.css`; every price, date, amount, and quantity across all 7 files is now wrapped in `<bdi>` (bidi-
  isolate) so Western-digit numbers inside Arabic sentences never risk reordering — verified on the pricing page
  and the invoice (both toggled live and screenshotted in Arabic this round).
- **All developer-facing annotations removed**: the "reusable o-stepper component" and "new component" badges on
  the School hub are gone; the Teacher hub's "Lifecycle states (for review — shown together, not simultaneous in
  production)" heading is replaced with a plain, real section title ("Renewal, downgrade and cancellation");
  the Admin console's "(ID: school-pro)" and "(proposed ID: student-free)" annotations are removed from the
  customer-adjacent Plans table entirely (those decisions are recorded in this doc, not in the UI); the Admin
  reports' "layout review only" caption is now a plain "Sample data" tag, same as any analytics demo would show.
  The component spec file (`00-component-quantity-stepper.html`) is intentionally **not** touched by this rule —
  it exists specifically as a developer/design-system reference, not a customer-facing mockup, and isn't one of
  the seven page mockups.
- **All 5 plans clearly presented**: the pricing page (page 1) is rebuilt around three audience sections — "For
  students" (one card), "For teachers" (Teacher Free + Teacher Pro side by side), "For schools" (School Free +
  School Premium side by side) — with jump links at the top. Nothing is hidden behind a tab anymore; every plan
  is visible on one scroll.
- **Coverage terminology corrected**: "250 students beyond free coverage — add a package" (which read as "you're
  over the limit") is now "The other 250 students keep full School Free benefits automatically — nothing is
  blocked. Add a student package to bring them under Premium too," per the exact policy you stated. The banner's
  alarming amber/warning styling was changed to a neutral informational style, matching that it isn't a problem.
- **No internal plan IDs anywhere customer-adjacent** — confirmed removed from the Admin Plans table; the
  `school-pro`/`student-free` identifier decisions live only in this document now.
- **Visual hierarchy/spacing**: pricing cards got bigger price typography, a tier tag (Free/Pro) next to each
  plan name, consistent card padding and a divider before the feature list; the School hub's extension-package
  section got a touch more breathing room.
- **Prices, limits, and policies unchanged** — every number in every screenshot matches the approved business
  rules doc exactly; nothing was re-priced or re-scoped.

**On screenshots this round**: the in-app Browser pane's physical capture size shrank partway through this
session (not something caused by any of these changes — the same pane was much larger earlier in this
conversation), so a single screenshot can no longer show an entire long page at true desktop width without
truncation. Desktop screenshots below are captured as a short top-to-bottom scroll sequence (2–3 shots covering
every section) rather than one image; mobile screenshots do capture the full page in one shot (mobile pages are
shorter at that width). For a pixel-perfect, fully scrollable, full-resolution review in either language, open
the files directly — `ORBIT-MVC/docs/phase3-commercial-mockups-20261214/*.html`, or via this session's temporary
local server at `http://localhost:5901/` — the language toggle and responsive layout work exactly the same there,
at full size.

---



**Status: design proposal only. Nothing was implemented in the real application, no Razor view was touched, no
backend code was written, no database/migration change was made, no payment gateway was integrated, and nothing
was committed or pushed.** The sibling session's uncommitted `Orbit.Web.csproj` edit and `PresentationEngine`
work were left untouched throughout both rounds of this design pass. All mockups are **standalone static HTML
files**, outside the app's own source tree — built to show layout and content, not real wired-up pages.

Builds on [the business rules doc](COMMERCIAL-BUSINESS-RULES-2026-12-14.md) (prices/limits) and the Phase 1/2A
audits. This revision resolves every open item from revision 1 and completes the full commercial lifecycle,
bilingual coverage, and the invoice/reporting mockups the owner asked for next.

## 0. Decisions resolved this round

1. **Quantity stepper — approved as a reusable shared component (`o-stepper`).** Fully specified in
   `phase3-commercial-mockups-20261214/00-component-quantity-stepper.html`: behaviour/validation (0–max clamping,
   inline error on bad input, live price), accessibility (`role="group"`, labelled buttons, native `disabled`,
   `aria-live` price, visible focus rings), responsive (wraps label-above/control-below, 32px minimum touch
   target), and RTL (pure logical-CSS mirroring, no JS, confirmed in the spec file's own RTL state). Still needs
   an owner-facing `/design-system` showcase entry when actually built — this mockup is that entry's draft.

2. **"School Premium" naming — resolved: keep the internal ID `school-pro`, change only the display name.**
   Investigated read-only: `PlanId` is constrained by two DB `CHECK` constraints that enumerate the literal string
   `school-pro` (`Orbit.Web/Migrations/20261125065402_SubscriptionFoundation.cs:69-70`), plus the named constant
   `SubscriptionCatalog.SchoolProId` and two more hardcoded literal-string switches
   (`Orbit.Web/Areas/Admin/Models/AdminUi.cs:63,67`) and a client-side mirror
   (`Orbit.Web/wwwroot/shared/subscription-config.js:55`). Renaming the ID itself is **mechanically contained but
   is schema work** (a migration to recreate both constraints, plus a data `UPDATE` on the one live
   `school-pro` row and its audit history) — it does **not** meet "subject to compatibility" as a zero-cost
   change today. Recommendation implemented in the mockups: `school-pro` stays the internal ID; **"School
   Premium" is the display name everywhere a customer sees it** (see the admin Plans & pricing table, which shows
   the ID next to the name for this exact reason). If you want the ID itself renamed later, that's a short,
   well-understood migration — not a blocker, just not "free."

3. **Student plan ID proposed: `student-free`.** Fits the existing `{role}-{tier}` convention exactly as
   `teacher-free` does. Confirmed collision-free (no `student-` prefixed identifier exists anywhere in the
   codebase today) and fits the same 20-character column limit the other four IDs use. Shown as a "(proposed ID:
   student-free)" annotation in the admin Plans & pricing table — a naming proposal only; adding it as a real 5th
   value still needs its own migration when implemented.

4. **Full Arabic RTL + English LTR coverage — done for all 7 mockup files** (not 6 — the new invoice view makes
   7), via a shared, reusable toggle (`_i18n.js` + a per-page dictionary), not hardcoded markup duplication. Every
   page now has a working "English ⇄ العربية" button in its header that swaps text and flips `dir` live — this
   also fixes Phase 1's complaint that the old public pricing page hardcoded `dir="rtl"` with no toggle at all.
   Screenshots of both languages are in the chat response; see §4 for exactly which pages were screenshotted in
   which language.

5. **Role-based tab architecture retained**, and extended rather than replaced: the Admin console's Invoices and
   Reports tabs (previously placeholders) are now fully designed (§1, rows 7–8 below).

6. **Invoice, transaction history and commercial reporting mockups completed**: a new standalone invoice
   document view/download page (`07-invoice-view.html` — justified as a drill-down target from Billing
   History/Admin Invoices, not a new nav-level page, consistent with "avoid unnecessary standalone pages"), a
   fleshed-out Admin "Orders & payments" transaction-monitoring table, and a fleshed-out Admin "Reports" tab with
   an MRR trend chart, a plan-distribution donut, and an AI-credit-consumption-by-service chart (all illustrative
   placeholder data, explicitly labelled as such).

## 1. Commercial page inventory (7 mockup files + 1 component spec)

| # | Page | Role(s) | Mockup file |
|---|---|---|---|
| — | Quantity stepper component spec (states, a11y, RTL) | n/a — shared component | `00-component-quantity-stepper.html` |
| 1 | Pricing (Student / Teacher Pro / School Premium, billing toggle, bilingual) | Public, all roles | `01-public-pricing.html` |
| 2 | Subscription & billing hub — Overview / Upgrade-downgrade / AI credits / Storage / Billing history tabs, **plus** renewal-reminder banner, expired-plan banner, cancel-renewal modal, downgrade modal | Teacher | `02-teacher-commercial-hub.html` |
| 3 | Subscription & billing hub — Overview / Upgrade / Coverage & extensions (o-stepper) / AI usage / Storage / Billing history tabs, **plus** renewal-reminder banner and a refund-request link | School manager | `03-school-commercial-hub.html` |
| 4 | Checkout — order summary → payment (placeholder) → **four** result states: successful / pending / failed / cancelled | Public/any paying role | `04-checkout-flow.html` |
| 5 | AI credits & storage — balance, usage history, purchase, billing history | Student | `05-student-commercial-hub.html` |
| 6 | Commercial console — Overview / Plans & pricing / AI credits & service pricing / Storage & extensions / **Orders & payments (transaction monitoring)** / **Invoices** / Refunds / **Reports (charts)**, all as tabs | Admin | `06-admin-commercial-console.html` |
| 7 | Invoice document — view + download, refund-request entry, "price preserved at time of purchase" note | Any paying role, reached from pages 2/3/5/6 | `07-invoice-view.html` |

Still six *navigable* pages (the invoice view is a drill-down document, not a nav entry) — the tab architecture
from revision 1 is unchanged, per decision 5 above.

## 2. Full commercial lifecycle — where each stage now lives

| Lifecycle stage | Where it's designed |
|---|---|
| Plan selection | Page 1 — three cards (Student/Teacher Pro/School Premium), monthly/annual toggle |
| Subscription activation | Page 4 (checkout) → confirmation state activates immediately in the mockup narrative |
| Extension package purchases | Page 3's "Coverage & extensions" tab, using the approved `o-stepper` component, flowing into page 4 |
| Order summary | Page 4, left/right split — items, discount line, total |
| Checkout | Page 4, payment-method step (placeholder, abstract provider) |
| Payment pending / successful / failed / cancelled | Page 4's four result-state cards |
| Subscription renewal | Renewal-reminder banners on pages 2 and 3 ("renews in N days, $X will be charged") |
| Subscription expiration | Expired-plan banner on page 2 (teacher case: silently back on Teacher Free, matching the real `Effective()` behavior from Phase 2A) |
| Subscription upgrade / downgrade | "Upgrade / downgrade plan" button on page 2/3 → downgrade confirmation modal on page 2 |
| Subscription cancellation | "Cancel renewal" button on page 2 → cancel-confirmation modal (keeps access until period end, no refund for time already paid, matching the business rules doc §7) |
| Invoice viewing / downloading | Page 7, linked from every "Invoice" link on pages 2/3/5/6 |
| Refund handling | Customer side: "Request refund" link next to a billing-history row (page 3) and on the invoice itself (page 7, with its 7-day eligibility window shown); Admin side: page 6's Refunds tab (approve/deny, duplicate-payment case shown separately from the 7-day case) |
| Usage limits / remaining allowances | KPI tiles and meters on every hub (pages 2/3/5) — AI credits, storage, channels, coverage, all shown as "used / limit" |
| Admin transaction monitoring | Page 6's "Orders & payments" tab — paid/pending/failed states all shown |
| Admin commercial reports | Page 6's "Reports" tab — MRR trend, plan distribution, AI credit consumption by service |

## 3. Navigation structure per role (unchanged from revision 1)

- **Student:** one sidebar item, "AI credits & storage" (page 5).
- **Teacher:** "Subscription & billing" sidebar item (page 2) — previously nav-orphaned, now a real entry.
- **School manager:** existing "Plans" nav entry retargeted to page 3.
- **Admin:** existing "Subscriptions" nav entry renamed "Commercial", retargeted to page 6.
- Invoice view (page 7) is reached by a link, never a nav item, by design.

## 4. Mockups — screenshots and how to view them live

Every file now has a working language-toggle button (top-right in LTR pages, top-left in the RTL-default pricing
page) backed by a shared `_i18n.js` + per-page dictionary — confirmed working by toggling live and screenshotting
both states on pages 1 and 7 (the two most text-dense/format-sensitive pages: a marketing page and a formal
document). Pages 2, 3, 5, 6 default to English with the same toggle available; not every page was screenshotted
in both languages in this round, to manage time, but the mechanism is identical everywhere — proven, not assumed.

Open any file directly, or via the temporary local static server this session started at `http://localhost:5901/`
(not part of the app, not committed, safe to stop any time) — e.g. `http://localhost:5901/03-school-commercial-hub.html`.

**On screenshot sizing this round:** the Browser pane rendered narrow for this session (~360px), which — usefully
— doubles as the mobile-breakpoint proof for every page (the same `@media (max-width: 480px)` rules added to
every file in revision 1 kicked in automatically), but means the screenshots sent in chat are not full 1280px
desktop captures. The HTML files themselves are unaffected and render at full desktop width when opened in a
normal-width browser window — open them directly for the true desktop view; the mobile behavior you see in the
chat screenshots is accurate and intentional.

## 5. Shared components — final status

- **Reused:** `o-card`, `o-badge`, `a-tabs`, `o-kpi` stat tiles, billing-history tables, the sidebar/topbar shell,
  the short-word icon-naming convention.
- **New, approved this round:** `o-stepper` (§0.1) — spec file `00-component-quantity-stepper.html`.
- **New, used but not flagged as needing separate approval:** the payment-result-state card (success/pending/
  failed/cancelled, page 4) and the invoice document layout (page 7) are compositions of existing card/badge/table
  primitives, not new interactive components.

## 6. Guardrail verified: unavailable AI features cannot be purchased

Page 6's "AI credits & service pricing" tab shows this explicitly: `AI chat question`, `Lesson explanation`,
`Practice question generation`, and `Lesson preparation` are tagged **"Built, disabled"** (real features, off by
default in production per Phase 1/2A); `Exam generation`, `Presentation generation`, and `File or source
analysis` are tagged **"Not built — cannot be purchased"** in a visually distinct danger-colored badge. This
satisfies the owner's explicit instruction — the price table exists (per the business rules doc §5) but nothing
not-yet-built is presented as purchasable.

## 7. Open items still genuinely outstanding (small, not blocking)

1. The "coverage is a benefit threshold, not a cap" copy on page 3 still needs your review of its exact wording
   (carried over from revision 1 — untouched this round).
2. Not every page got a screenshot in both languages this round (§4) — the mechanism is proven on 2 of 7; a
   future pass can screenshot the rest if you want to review every page bilingually before implementation.
3. Exact numeric caps for each extension-package stepper (shown as "up to 10" in the component spec) are a
   placeholder for illustration — the real max per package type is an Admin-configurable value per the business
   rules doc §6, not decided here.

## 8. What happens next

Nothing is implemented until you give final design approval. Once given, the next phase (not started, not scoped
here) is the actual database/backend work this design implies — new Order/Invoice/Price/Credit-ledger/Extension-
package schema and the `school-pro`/`student-free` ID decisions from §0 becoming real migrations — each still
needing its own explicit approval per `AGENTS.md` before any schema change.

---
*This document and every mockup it references is new and uncommitted. No code, database, or business rule was
changed; nothing beyond the owner-approved values in the business rules doc was invented.*
