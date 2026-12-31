# ORBIT — Authoritative Commercial Business Rules (approved 2026-12-14)

**2026-12-15 confirmation:** The owner reaffirmed Teacher Pro at $200/year, School Premium at $1,000/year, and recurring annual extension packages at ten times their monthly USD price (12 months for the price of 10, approximately 16.67% off). Free plans remain free. One-time AI credit packages have no annual discount. JoPACC Sandbox converts the configured USD price to JOD with the configured exchange rate; production payments remain disabled.

**2026-12-18 policy alignment (owner decision, implemented in code the same day):**
- **No commercial quantity limits** on teachers, students, school classes, or lessons. That now explicitly includes the
  **monthly lesson-publication caps** (formerly Teacher Free 3, Teacher Pro 50, School Free 100, School Premium 1,000)
  and the **students-per-private-channel caps** (formerly Free 20, Pro 100). Both were removed from the backend and
  from every pricing/subscription page; the four catalog fields (`Teachers`, `Students`, `StudentsPerClass`,
  `Lessons`) no longer exist. Authorization is unchanged: the plan must include publishing, the school (if any) must
  permit the teacher, the join code and student role still gate private channels.
- **Private channels:** Teacher Free keeps **1**, Teacher Pro keeps **10**. This **supersedes the earlier five-channel
  figure** in the §2 table below (kept there with a note, not rewritten).
- **Preserved:** monthly lab, assignment and job allowances; storage limits; AI credit limits; security controls,
  rate/size limits and operational safeguards.
- The pricing pages and subscription pages (Arabic and English) now list only real allowances and carry a one-line
  statement that no plan limits teachers, students, school classes or lessons.

**Status: documentation only, consolidating decisions the owner has already approved.** No code, database,
migration, or UI was changed to produce this file. It is new and **uncommitted**, same as the Phase 1/2A audits it
builds on ([sales/billing audit](MONETIZATION-SALES-BILLING-AUDIT-2026-12-14.md),
[Phase 2A deep dive](MONETIZATION-PHASE2A-DEEP-DIVE-2026-12-14.md)). This is now the **single source of truth** for
commercial rules going into Phase 3 design and later implementation — supersedes nothing existing in `AGENTS.md`
(those approval-gate rules stand), but is the canonical reference for prices, limits, and policy from here on.
Update it the same way other shared docs in this repo are updated: add a dated note, don't silently rewrite
history.

**Every price, credit value, and limit below is an initial, owner-approved, configurable commercial value — not a
verified-profitability guarantee.** No additional pricing/cost study was requested or done for this document.

---

## 1. Subscription prices (USD)

| Plan | Monthly | Annual | Internal plan ID (existing code) |
|---|---:|---:|---|
| Student | Free | Free | **none today — new concept, see §9** |
| Teacher Free | Free | Free | `teacher-free` |
| Teacher Pro | $20 | $200 | `teacher-pro` |
| School Free | Free | Free | `school-starter` |
| School Premium | $100 | $1,000 | `school-pro` (renamed in product copy only — see §9) |

Annual = 2 months free (10× monthly price), on every paid plan.

## 2. Plan benefits

| Feature | Student | Teacher Free | Teacher Pro | School Free | School Premium |
|---|---|---|---|---|---|
| Storage | 500 MB | 1 GB | 20 GB | 5 GB | 250 GB |
| Educational channels (private channels) | View freely | 1 | 10 *(was 5 - superseded 2026-12-18)* | N/A (covered via teacher benefits) | Covered teacher benefits |
| Monthly AI credits | 50 | 100 | 1,000 | Individual allowances | 30,000 shared |
| Student coverage | N/A | N/A | N/A | Free benefits | 500 |
| Teacher coverage | N/A | N/A | N/A | Free benefits | 50 |

- Core educational and school-management functionality remains free for everyone, unconditionally.
- **Classes, students, teachers, and manually created lessons must never carry a commercial quantity
  restriction.** This explicitly **supersedes** the numeric `Classes`/`StudentsPerClass`/`Lessons`/`Teachers`/
  `Students` ceilings currently hardcoded in `SubscriptionCatalog.cs` for all 4 existing plans (§9 flags this as
  the one place new work must *remove* an existing restriction, not add one). **Done 2026-12-18:** that removal now
  also covers monthly lesson-publication caps and students per private channel (see the note at the top of this file).
- School Premium's "coverage" numbers (500 students / 50 teachers) are a **premium-benefit threshold** (e.g., where
  AI credit sharing or reporting depth might change), not a registration cap — a school is never blocked from
  registering more people than its coverage number.
- Institutional AI allowances (the School Premium 30,000 shared credit pool) must be **distributed automatically
  by ORBIT** — a school manager must never have to manually hand out credits to individual teachers.

## 3. Additional subscription packages (add-ons, priced independently of the base plan)

| Package | Monthly | Annual |
|---|---:|---:|
| +100 students | $15 | $150 |
| +10 teachers | $10 | $100 |
| +50 GB school storage | $5 | $50 |
| +10 GB individual storage | $2 | $20 |

The required combination of these packages must be **calculated automatically** from what a school/individual
actually needs beyond their plan's included allowance, with the complete resulting price shown before checkout —
never a manual "how many packages do you want" guess by the customer alone (the UI should compute it for them,
adjustable).

## 4. AI credit packages (one-time purchase)

| Credits | Price |
|---|---:|
| 100 | $1 |
| 500 | $5 |
| 1,000 | $10 |
| 5,000 | $50 |

- Initial rate: **1 credit = $0.01.**
- Purchased credits **never expire** and require no recurring subscription.
- Monthly *included* credits (from §2) **reset without rollover** each billing period.
- **Consumption order: recurring included credits first, purchased credits second.**

## 5. Initial AI service pricing (credits per operation)

| AI service | Credits |
|---|---:|
| AI Chat question | 1 |
| Lesson explanation | 3 |
| Practice question generation | 5 |
| Exam generation | 10 |
| Lesson preparation | 15 |
| Presentation generation | 25 |
| File or source analysis | 10 |

- **Only expose a service here if it is actually implemented and approved for release today.** Cross-referencing
  the Phase 2A audit: "AI Chat question" (chatbot) and "Lesson preparation" (Teacher AI Studio Prepare Lesson) map
  to real, built features — but both are still **disabled in production** (`Orbit:Ai:Enabled=false`) and Prepare
  Lesson's Word export is separately blocked pending the owner's template. **"Exam generation" and "Presentation
  generation" do not exist as implemented ORBIT features today** (§9) — this pricing table must not be read as
  authorization to build or activate them; it only sets the credit cost *for when/if* each service is real and
  approved.
- A technically failed operation (provider error, time-out, no-sources-found refusal) **must never charge
  credits.**
- Required credits must be **shown to the user before execution**, every time.
- All allowances and per-service costs in §2/§4/§5 must be **configurable by an ORBIT Admin**, never hardcoded in
  a controller/service/view (§6).

## 6. Commercial configuration (Admin-configurable, never hardcoded)

An ORBIT Admin must be able to configure, without a code change or deployment:
subscription prices · monthly/annual billing · annual discount · plan benefits and limits · educational-channel
limits · storage allowances · school coverage limits · extension-package sizes and prices · AI credit packages ·
monthly AI allowances · individual AI-service credit costs · operational cost and profit markup per AI service ·
refund policies.

**Preserve historical purchase prices when future prices change** — a customer's past invoice must always show
the price they actually paid, never silently reprice to today's rate.

## 7. Previously approved commercial policies (carried forward unchanged)

- Free core educational functionality; free educational channels.
- **No teacher sales, commissions, earnings, or payouts** — ORBIT does not operate a marketplace where teachers
  are paid.
- Monthly and annual subscriptions, with automatic renewal that requires the customer's authorization, and a
  customer-initiated way to cancel automatic renewal.
- A cancelled subscription keeps full access **until the paid period actually ends** — no mid-period cutoff.
- After expiration, the owner returns to their plan's free benefits (this already matches the existing, verified
  `SubscriptionCatalog.Effective()` lazy-expiry behavior, per Phase 2A §1).
- Storage warning at **80%** used; **block new uploads** once storage is exhausted; **never auto-delete** existing
  files for being over quota.
- **Seven-day conditional refund policy**, plus a separate duplicate-payment refund path.
- A full financial audit trail for every commercial action (this already matches the existing, verified
  `SubscriptionAdminAudits` pattern, per Phase 1/2A — the same pattern extends to credits/payments).

**No new commercial rule may be introduced beyond what's written here without the owner's explicit approval** —
this document is the complete, current set.

## 8. What is genuinely new vs. what already exists (for implementation planning, not a decision needed now)

Per the Phase 1/2A audits, today's `SubscriptionCatalog.cs`/`SubscriptionEntitlements.cs` models: numeric
Classes/StudentsPerClass/Lessons/Labs/Assignments/Teachers/Students/Jobs ceilings, and 7 boolean feature flags
(Publishing/Planning/BasicReports/AdvancedReports/Productivity/Recruitment/SchoolStats). **None of the following
exist in the current schema or code and will need new design/implementation in a later phase** (not now — this
document is rules only, per the task's own constraints):
- A **Student** subscription/plan concept at all (students have never had a plan, credit balance, or storage
  quota before).
- **Price** on any plan (currently no price field anywhere).
- **Storage** quota/usage tracking for any role.
- **Educational-channel count** as a numeric limit (today's `Publishing`/`LessonPublishing` are booleans, not a
  "5 channels" counter).
- An **AI credit ledger** (balance, included-vs-purchased, consumption order, non-expiry of purchased credits).
- **Extension/add-on packages** as purchasable items.
- Any **Order/Invoice/Transaction/Discount/Refund** record (confirmed absent in Phase 1).
- Removing the existing numeric Classes/Students/Teachers/Lessons ceilings per §2's "no commercial quantity
  restriction" rule — today those ceilings exist and are enforced; the new rule says they must stop being
  commercial levers (they could still exist as technical/operational limits if ever needed, but not as something
  a customer pays to raise).

## 9. Naming/mapping notes for consistency (not decisions — just reconciling the approved copy with existing code)

- "School Premium" (customer-facing name) maps to the existing internal plan ID `school-pro`. Recommend keeping
  the internal ID as-is and only changing the **display name** customers see, to avoid an unnecessary data
  migration — flagged for confirmation, not decided here.
- "Student" plan has no existing internal ID; a new one (e.g. `student-free`) would need to be minted when this is
  actually built.
- "Exam generation" and "Presentation generation" (§5) are **not currently implemented ORBIT features** — per
  §5's own rule, they stay priced-but-dormant in this table until/if they're ever built and approved; nothing in
  this document authorizes building them.

---

*This document is a consolidation of decisions already approved by the owner; nothing in it was newly decided or
proposed. Phase 3 (commercial UI/UX design) and all later implementation work should treat this file as the
single authoritative source for commercial numbers, superseding the "coming soon"/no-price state recorded in the
Phase 1/2A audits for everything it now specifies.*
