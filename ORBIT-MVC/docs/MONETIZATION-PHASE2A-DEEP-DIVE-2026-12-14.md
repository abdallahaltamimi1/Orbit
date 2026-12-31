# ORBIT Phase 2A — Existing Commercial Model Deep Dive (2026-12-14)

**Status: read-only investigation. No code, database, or migration was changed. Nothing was committed or pushed.
No other ongoing ORBIT worktree/session was touched — the sibling session's uncommitted `Orbit.Web.csproj` edit and
new `PresentationEngine`/`PresentationEngineSamples` folders were left exactly as found. The unrelated Prepare
Lesson migration was not applied.** This file is new and currently **uncommitted**, same as Phase 1's audit —
awaiting your decisions before anything is finalized.

Builds directly on the accepted [Phase 1 audit](MONETIZATION-SALES-BILLING-AUDIT-2026-12-14.md). Produced by three
parallel read-only passes (exact plan/seed data, feature classification by role, AI usage/cost model) plus a
fourth pass done directly in this session (screenshots and live verification), all cross-checked against each
other and against `ORBIT_Development`.

---

## 1. Existing subscription plans — exact breakdown

All four plans are hardcoded, compile-time data in `Orbit.Web/Data/SubscriptionCatalog.cs` (no plan is a database
row — only an owner's *current assignment* to a plan is). One correction to Phase 1: the `ProDuration` enum
actually has **5** values — `ThirtyDays, NinetyDays, OneYear, Custom, Unlimited` (`SubscriptionCatalog.cs:20`) —
but the only real entry point, `AdminSubscriptionActionsController.Activate`, whitelists just the first three and
rejects anything else; `Custom`/`Unlimited` are code-complete but unreachable through any route today.

### Teacher Free (`teacher-free`)
- **Role:** Teacher (personal plan, not tied to any school).
- **Features:** Publishing ✅ · Planning ✅ · BasicReports ✅ · AdvancedReports ❌ · Productivity ❌ · Recruitment ❌ · SchoolStats ❌.
- **Usage limits:** 1 class, 20 students/class, 3 lessons/mo, 10 labs/mo, 5 assignments/mo.
- **Permissions:** n/a (personal plan, not an employment relationship).
- **Duration:** none — permanent free default; `ProActivatedAt`/`ProExpiresAt` stay null (DB check constraint `CK_Subscriptions_ProDates` enforces this).
- **Activation/expiration:** this is the fallback `SubscriptionCatalog.Effective()` returns whenever no subscription row exists, or a Pro row exists but has expired/not yet activated.
- **Vs. Teacher Pro:** 10× smaller on every numeric limit; missing AdvancedReports/Productivity.
- **Functional status:** **confirmed live in real `ORBIT_Development` data** — a demo teacher account is on this plan with a real counted lesson-usage event.

### Teacher Pro (`teacher-pro`)
- **Features:** Publishing ✅ · Planning ✅ · BasicReports ✅ · AdvancedReports ✅ · Productivity ✅ · Recruitment ❌ · SchoolStats ❌.
- **Usage limits:** 10 classes, 100 students/class, 50 lessons/mo, 100 labs/mo, 50 assignments/mo.
- **Duration:** 30 / 90 / 365 days, granted only by an ORBIT Admin.
- **Activation/expiration:** `Activate` sets/extends `ProActivatedAt`+`ProExpiresAt`; `Effective()` reverts to Free the instant `ProExpiresAt ≤ utcNow`, checked lazily on every read, with no background job and no renewal notice.
- **Vs. Teacher Free:** +AdvancedReports/+Productivity, 10× every numeric limit.
- **Functional status: confirmed live, both states observed in real data** — one demo teacher is actively on Pro through 2027-06-01 (previously extended once, per its audit row); a second demo teacher's Pro **already expired** on 2026-12-02 and, because today is 2026-12-14, is *right now* silently being served as Teacher Free by `Effective()` — a live, real demonstration of the lazy-expiry path actually working, not just a theoretical code branch.

### Free School (`school-starter`)
- **Role:** School (the owner-approved permanent default — a real, usable tier, not a crippled trial).
- **Features:** Publishing ✅ · Planning ✅ · BasicReports ✅ · AdvancedReports ❌ · Productivity ✅ · Recruitment ✅ · SchoolStats ❌.
- **Usage limits:** 5 teachers, 100 students, 10 classes, 100 students/class, 100 lessons/mo, 200 labs/mo, 100 assignments/mo, 3 job postings/mo.
- **Permissions:** a school manager can restrict any individual teacher below these ceilings via `SchoolTeacherSubscriptionPermissions` (9 independent toggles) — **currently 0 rows exist in `ORBIT_Development`**, so every teacher today implicitly gets the full plan ceiling (code default: unset = allowed).
- **Duration:** none — permanent free default, same constraint as Teacher Free.
- **Vs. School Pro:** 10× smaller on every limit; no AdvancedReports/SchoolStats.
- **Functional status:** **confirmed live** — a demo school is on this plan with a real counted assignment-usage event.

### School Pro (`school-pro`)
- **Features:** all 7 flags ✅ — the only plan with every feature switched on, including SchoolStats.
- **Usage limits:** 50 teachers, 1,000 students, 100 classes, 100 students/class, 1,000 lessons/mo, 2,000 labs/mo, 1,000 assignments/mo, 100 job postings/mo.
- **Duration/activation:** same 30/90/365-day Admin-only grant mechanism as Teacher Pro.
- **Vs. Free School:** 10× most limits, +AdvancedReports, +SchoolStats.
- **Functional status: confirmed live** — a demo school was upgraded from Free to Pro (visible in the audit trail) and is currently active through 2027-06-01, with a real counted assignment-usage event.

### Not yet exercised by any real data
`dbo.SubscriptionLabSessions` (0 rows) and `dbo.SchoolTeacherSubscriptionPermissions` (0 rows) — the *limits* and
*code paths* for both exist and are wired into real checks, but no real lab session has ever been issued and no
school has ever actually used the per-teacher restriction feature in this environment.

### Provenance of the seeded data
All real `Subscriptions`/`SubscriptionAdminAudits`/`SubscriptionUsageEvents` rows trace to a deliberate test/demo
seeder in the repo's own test tooling (the only place its audit-reason text — *"Fictional demonstration
subscription history"* — appears anywhere). This is realistic demonstration data that exercises every plan and
the expiry path correctly; **it is not evidence of any real customer or administrator transaction ever having
occurred.**

## 2. Existing purchasable capabilities — feature classification by role

Every ORBIT feature, from its real sidebar navigation (`Orbit.Web/Models/WorkspaceNavigation.cs`), classified into
exactly one of the five requested buckets. Full per-controller detail is in the supporting fork report; the table
below is the business-relevant summary.

| Role | Core (stays free) | Already restricted by entitlements | AI-powered (operational cost) | Incomplete / unavailable |
|---|---|---|---|---|
| **Student** | Dashboard, Learn/curriculum, channels, meetings, exchange, timetable, Lab (explicitly free for students) | — (students are never plan-gated) | Student AI Learning (one-click lessons, worked examples), floating chatbot | Exam Results (hidden by MVP-scope decision, not broken) |
| **Teacher** | Overview, timetable, profile, portfolio, notifications, MyResources | Manual Lesson Planner (`Planning`), MyChannels publishing/private-channel creation (`Publishing`/`LessonPublishing`), Lab usage (`Labs`) | Teacher AI Studio Create/Prepare Lesson, Regenerate | Exams (hidden by MVP-scope decision); Prepare Lesson's Word export (missing template, per Phase 1) |
| **School** | Academic dashboard, subjects, promotions, evaluations, channels, announcements, meetings, profile, teacher/job browsing | Adding teachers/students/sections (`CanAddTeacher/Student/Sections`), publishing job postings (`Recruitment`), per-teacher permission overrides | School AI Knowledge workspace | Exam Grades, Academic Monitoring/attendance (both hidden by MVP-scope decision) |
| **Admin** | All governance tooling (user/school review, moderation, insights, settings) — Admin administers, is never itself a paying customer | The subscription admin pages *are* the commercial control plane, not a product to sell | Curriculum extraction (real embeddings + LLM calls) | — |

**Important nuance, more precise than Phase 1's "AI and subscriptions are fully decoupled":** AI *generation itself*
(every chatbot/Student-Learning/Teacher-Studio/curriculum call) is gated only by the role-based AI feature switches
(§3) — plan-blind. The **one real exception** is narrower than first reported: when a Teacher saves an
AI-generated draft into the ordinary Lesson Planner, `TeacherStudioService.SaveToPlanner` checks
`SubscriptionEntitlements.Allows(SubscriptionFeature.Planning)` — but this is the **same pre-existing, non-AI
"Planning" publish-limit** a manually-typed lesson plan would also consume, incidentally touching an AI-authored
artifact at its one integration point with a non-AI feature. It is not an AI-cost quota, and the AI-request layer
and the subscription-plan layer otherwise remain architecturally separate everywhere else.

**Nothing AI-powered should be treated as sellable today**: every AI feature sits behind `Orbit:Ai:Enabled=false`
in production; none has any real content approved in `ORBIT_Development` either (Phase 1).

## 3. AI usage and cost model

### Operations inventory

| Operation | Role | Model(s) | Relative scale |
|---|---|---|---|
| Floating chatbot reply | any authenticated role | chat (`gemma3:4b`) | baseline unit (1 reply) |
| Student AI Learning (explain/answer/follow-up/practice/simpler/experiment/complete) | Student | chat | 1 call each, roughly chatbot-sized |
| Teacher AI Studio — Create/Prepare generate | Teacher | chat + embeddings (RAG retrieval) | much larger — produces multiple AI-authored sections per call (11 for Prepare, per prior session docs) |
| Teacher AI Studio — Regenerate one section | Teacher | chat | smaller than a full generate |
| Admin curriculum extraction | Admin | chat, 1500-token output cap, 6-minute timeout budget | large — a multi-page textbook extraction |
| Knowledge-source ingestion (upload → embed) | Admin, School | embeddings only (`bge-m3`), no chat model | scales with document size |

All operations share one Ollama chat/embedding provider pair — no per-operation model override exists in config.

### Usage measurement — `ai.UsageLog`, exact reality
9 real columns: `Id, UserId, SchoolId, Role, Task, Status, Model, ElapsedMilliseconds, SourceCount, At`. The
class's own doc-comment states the privacy rule explicitly: *"only WHO / WHEN / WHAT KIND / HOW LONG is stored.
The question and the answer are never stored."* Live sample (24 rows): 23 `Chat` rows averaging ~16.7 seconds, 1
`TeacherLessonPlan` row at ~270.7 seconds. **Elapsed time, role, task kind, model name, source count, and
success/failure status are real, measured data today. Nothing else is captured.**

### Quotas/rate limits — exact current numbers
- **Production default** (`ClosedAiQuotaPolicy`): always refuses. Doc-comment: *"AI requests cost real CPU/GPU
  time... no workflow may consume AI by accident."*
- **Development bypass** (`DevelopmentAiAccess`): unconditional allow for any authenticated role, no count — only
  active with an explicit config flag in the Development environment.
- **Isolated test cap** (`BoundedVerificationQuotaPolicy`): 150/person, 600/total per run, in-memory, resets on
  restart — explicitly documented as *"not a product quota... not proposals for one."*
- **A complete, unused admin quota surface already exists**: `/admin/ai/quotas` is a real, working CRUD page
  (`AdminAiController.cs` + `AiQuotaService` + the `AiQuotaRule` entity) where an Admin can define rules shaped
  exactly like `AGENTS.md`'s stated intent — `Role × Plan (Any/Free/Pro) × Feature × Period(Day/Month) ×
  MaxRequests`, fully DB-constrained and audited. **It currently has 0 rows and, more importantly, is never read
  by anything that decides whether to allow a request** — it's a finished configuration surface with no consumer,
  not empty scaffolding. This is a more precise (and more useful) finding than Phase 1's "dead schema" framing:
  **the quota-rule shape ORBIT wants already exists and just needs to be wired into a real `IAiQuotaPolicy`.**

### Token tracking — computed, then discarded
Ollama's real response (`prompt_eval_count`/`eval_count`) is parsed into real `PromptTokens`/`OutputTokens` values
per request — but the only record ever persisted to `ai.UsageLog` has no token fields at all. **Token counts exist
transiently per-request and are deliberately dropped before storage**, consistent with the "question/answer never
stored" privacy rule. Practical consequence: **ORBIT has no historical token-volume data today** to build a
credit system on without first adding token columns to the usage log.

### Cost — measured vs. estimated
**Measured, real, current:** elapsed wall-clock time per request (~16.7s average chat, one ~270.7s lesson-plan
sample), request counts, success/failure rates — all queryable in `ORBIT_Development` right now.
**Historical (dated, not a current guarantee):** past session docs record "15–75s per answer" (2026-12-05) and
"14–74s" for a partial 66-question run (Phase 5.2.9) — consistent in range with this pass's own live average.
**Not measurable without new assumptions ORBIT hasn't made:** any dollar figure. Ollama is self-hosted with no
per-token billing; converting time/tokens into dollars would require inventing hardware-amortization and
electricity assumptions this codebase defines nowhere. **No dollar cost is stated anywhere in this report, by
design** — there is nothing real to base one on yet.

### Can AI usage be linked to subscriptions today?
**Almost entirely no** (see the §2 nuance for the one narrow, non-AI-cost exception). The AI-request layer and the
Teacher/School subscription-plan layer are architecturally separate everywhere that actually decides whether an AI
call is allowed to run.

## 4. Commercial model alternatives (comparison only — none selected, none implemented)

All three options below **preserve the existing free-school-subscription decision unchanged**: `school-starter`
stays the permanent, fully-capable free default for every school regardless of which model is chosen for paid
tiers.

| | Subscription-only | AI credit-based | Hybrid (subscription + AI credits) |
|---|---|---|---|
| **What's sold** | Teacher Pro / School Pro tier access (as already modeled) | Per-use AI credits, independent of Teacher/School tier | Teacher/School tier access **plus** separately-metered AI credits |
| **Advantages** | Reuses 100% of existing, working code (`Subscriptions`, `SubscriptionEntitlements`, Admin grant/audit flow) — least new engineering | Matches AI's real, measured, highly variable cost (16.7s chat vs. 270.7s lesson plan) far better than a flat switch; the quota-rule CRUD at `/admin/ai/quotas` already models exactly this shape | Captures both revenue models; lets a school's "Pro" status stay about capacity/features while AI usage is billed on its own real cost signal |
| **Disadvantages** | AI's genuinely different per-operation cost (§3) is invisible — a Teacher Pro plan would bundle an unpredictable AI cost with no lever to control it | Needs new UI for buying/tracking credits; needs token-volume data ORBIT doesn't persist today (§3) — a build item, not a flip | Most moving parts; needs both the subscription checkout flow (§5) and a credit ledger/metering system built |
| **Technical requirements** | Add a `Price` field to `SubscriptionCatalog`, an Order/Transaction/Invoice schema, wire the already-built but inert `pricing.js`/`subscriptionCheckoutEndpoint` stub to a real payment gateway | Add token-count persistence to `ai.UsageLog` (currently dropped, §3), a credit-balance table, a real `IAiQuotaPolicy` implementation that debits credits instead of the current binary allow/refuse, and wire it to the *already-built* `/admin/ai/quotas` rule surface | Everything in both columns |
| **Operational implications** | Simple to explain to customers; doesn't reflect real compute cost, so a heavy-AI-usage Teacher Pro customer could be unprofitable relative to a light one | Usage-based pricing requires clear, simple credit-cost-per-operation communication (e.g., "1 chat = 1 credit, 1 Prepare Lesson = N credits" once §3's relative-scale figures are formalized); needs monitoring for runaway usage even with credits (the existing `ClosedAiQuotaPolicy`-style fail-closed default is a good safety pattern to keep regardless of model chosen) | Most to operate, but most accurate; the existing Admin audit-trail pattern (`SubscriptionAdminAudits`) is directly reusable for a credit-grant audit trail too |

## 5. Existing commercial pages — routes and evidence

| Page | Route | Evidence this pass |
|---|---|---|
| Public pricing/plans | `GET /pricing` (→ `/pricing/pricing.html`) | **Screenshotted** — Arabic RTL and English LTR, both teacher and school plan cards, saved to `docs/monetization-audit-screenshots-20261214/` (`pricing-ar-teacher-plans.jpg`, `pricing-ar-school-plans.jpg`, `pricing-en-teacher-plans.jpg`). The live page itself states, verbatim: *"This page is for comparison only. It does not collect payment data or activate a subscription."* — direct UI confirmation of Phase 1's code-level finding, and every plan card shows literally "Pricing coming soon." |
| Teacher's own subscription/usage | `GET /subscriptions/teacher`, `GET /schools/{id}/teacher-subscription` | **Not screenshotted** — no Development sign-in credentials were available to this session; described from source (`Views/Subscriptions/Details.cshtml`) in Phase 1. No sidebar link exists to it either (§9 of Phase 1). |
| School's subscription | `GET /schools/{id}/subscription` | Same limitation — not screenshotted, described from source in Phase 1. |
| Admin subscriptions directory + activate/downgrade/history | `GET /admin/subscriptions`, `.../activate`, `.../downgrade`, `.../history` | Not screenshotted (Admin credentials unavailable); described from source in Phase 1 and §1 above. |
| **Admin AI quota rules (newly confirmed this pass)** | `GET /admin/ai/quotas` | Not screenshotted; confirmed from source as a real, working CRUD page over `AiQuotaRule` — see §3. This is the closest thing ORBIT has today to an "AI usage/billing" admin page, even though nothing yet reads the rules it lets an Admin create. |
| Checkout placeholder | embedded in the public pricing page (`wwwroot/pricing/pricing.js`) | Visible in the screenshots above as the disabled "Pricing coming soon" state; the deeper disabled card-entry/"Payments are not available yet" panel (Phase 1 §2) was not separately re-screenshotted this pass — already documented in Phase 1 from source. |

**Credentials note:** this session has no known ORBIT_Development sign-in for any role. Getting real screenshots
of the authenticated pages would need either the owner's own login (shared live, in person) or a disposable
fixture account created through the isolated test environment used by past sessions — out of scope for a
read-only audit and not attempted here.

## 6. Decision matrix

| Question | Current answer (verified) | Candidate direction (not decided — yours to approve) |
|---|---|---|
| **What can ORBIT sell?** | Nothing today — only Admin-granted tier access exists | Teacher Pro, School Pro, and/or AI credits (§4) |
| **Who can purchase it?** | Nobody — no checkout exists | The plan owner: the Teacher for Teacher Pro, the school manager for School Pro; AI credits could be bought by either, or by a School on behalf of its teachers |
| **Who receives the benefit?** | The plan owner (Teacher or School); a School's benefit cascades indirectly to its enrolled students/staff | Unchanged — students never pay, never need to |
| **Which features should stay free?** | Everything in the "Core" bucket (§2) across all roles, Student Lab usage, and the entire `school-starter` tier by owner decision | Recommend keeping as-is — this is the one already-approved decision this audit was told explicitly to preserve |
| **Which features could become premium?** | Already-differentiated today: AdvancedReports, Productivity tools, SchoolStats, Recruitment-at-scale, and every numeric capacity ceiling (classes/students/lessons/labs/assignments/job-postings) — these are the existing Free-vs-Pro deltas in §1 | Formalizing a real price against the *existing* Pro tiers is the lowest-new-engineering option; no new feature gating needed |
| **Which AI features could consume credits?** | None currently cost anything to the user (all free when enabled, all disabled in production) | By relative cost (§3): chatbot/Student-Learning replies as the cheapest/baseline unit, Teacher Studio Create/Prepare Lesson and curriculum extraction as the most expensive (largest output, longest elapsed time) — any credit design should weight these very differently, not charge them equally |
| **Which existing components can be reused?** | `SubscriptionCatalog`/`SubscriptionEntitlements` (extend with a price field, don't replace); `SubscriptionAdminAudits`' audit pattern (directly reusable for a credit-grant trail); the already-built `/admin/ai/quotas` `AiQuotaRule` CRUD (needs wiring into a real `IAiQuotaPolicy`, not rebuilding); `ai.UsageLog`'s elapsed-time/role/task signal (a real, reusable billing-relevant measurement — needs a token-count column added for a credit model, per §3); the dormant `pricing.js`/`subscriptionCheckoutEndpoint` front-end stub (ready for a real server endpoint); `SubscriptionLabController`'s hashed-token session pattern (a good precedent for metering an AI "session") | — |

---

*This report is documentation only. No code, database, business rule, or pricing/subscription rule was created
or changed in producing it. Written 2026-12-14, Claude Code, from three parallel read-only audits plus a live,
unauthenticated screenshot pass, all cross-checked against `ORBIT_Development` and against each other.*
