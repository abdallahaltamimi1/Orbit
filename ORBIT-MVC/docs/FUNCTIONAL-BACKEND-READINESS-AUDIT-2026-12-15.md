# ORBIT Functional Backend Readiness Audit — 2026-12-15

**Status:** Read-only, no code changed, no commit/push. Scope: critical business workflows, missing backend
functionality, disconnected UI actions, data persistence, module integration. Does not cover deep AI-technical
or AI-model readiness — that is Codex's track (see `docs/AI-JOPACC-CONSOLIDATION-2026-12-15.md`). Only **P0**
(blocks a workflow from actually working) and **P1** (real gap, real impact, not yet blocking) are reported, per
the task's "minimize usage" instruction. Reuses existing evidence instead of repeating it:
`docs/MONETIZATION-SALES-BILLING-AUDIT-2026-12-14.md` (now partly superseded by Phase 4/JoPACC — checked and
noted where it is), `docs/DEVELOPMENT-STATUS.md`, `docs/AI-JOPACC-CONSOLIDATION-2026-12-15.md`,
`docs/DESIGN-SYSTEM-AUDIT-2026-12-15.md` (UI/UX findings — not repeated here).

---

## P0 — Purchased AI credits are never consulted by the real AI-gating path

**The single most important finding.** ORBIT now sells AI credits (Phase 4 commercial system, `AiCreditPackage`
/ `AiCreditLedgerService`, purchasable via `CommercialOrderService.CreateAiCreditOrderAsync` and the real
checkout `CommercialCheckoutService`/JoPACC provider), but the actual AI request path that decides whether a
Chat/Learning/TeacherStudio call is allowed — `IAiQuotaPolicy.TryConsumeAsync` — has **zero code path** to
`AiCreditLedgerService`. Confirmed directly in source, not inferred:

- Every real AI call site uses `IAiQuotaPolicy.TryConsumeAsync(AiPrincipal, EducationalTask, ct)`:
  `Orbit.Web/Ai/Chat/AiChatService.cs:80`, `Orbit.Web/Ai/StudentLearning/StudentAiLearningService.cs:335`,
  `Orbit.Web/Ai/TeacherStudio/TeacherStudioService.cs:405`.
- Every `IAiQuotaPolicy` implementation (`ClosedAiQuotaPolicy`, `DevelopmentAiAccess`, `VerificationQuotaPolicy`,
  `BoundedVerificationQuotaPolicy`) decides purely from environment/role — none reference
  `AiCreditLedgerService`, `CommercialPlanPrice`, or any commercial table.
- `AiCreditLedgerService.TryConsumeAsync(ownerKind, ownerId, serviceKey, now, ct)` (`Orbit.Web/Commercial/AiCreditLedgerService.cs:46`)
  is a same-named but entirely separate method, called only from `tests/CommercialSystemChecks` — never from any
  real AI controller or service.

**Impact:** a Teacher, School, or Student who buys AI credits today receives a ledger balance that affects
nothing. The feature cannot deliver what it is sold for. This is the gap already named (not yet resolved) in
`docs/AI-COMMERCIAL-INTEGRATION-PLAN-2026-12-15.md` and in prior session memory — confirmed still open today,
after the AI/commercial/JoPACC consolidation, by reading the current code, not by re-reading that doc's claim.

**Compounding finding, same root cause:** the AI-credit purchase routes
(`CommercialCheckoutController.BuyCreditsTeacher/BuyCreditsSchool/BuyCreditsStudent`) have **no UI entry point
anywhere** — a repo-wide search of `Orbit.Web/Views/**/*.cshtml` for any link to those routes or any reference
to `AiCreditPackage` found none. A user cannot reach the purchase flow without already knowing the exact URL.
Combined with the gating gap above, this whole product line is currently unreachable *and*, if reached directly,
ineffective.

**Suggested fix (not implemented):** decide the product rule first (owner decision, flagged in
`AI-COMMERCIAL-INTEGRATION-PLAN-2026-12-15.md`: charge per attempt or only on success; how `EducationalTask`'s
7 values map to AI-credit `ServiceKey`s), then make one `IAiQuotaPolicy` implementation that consults
`AiCreditLedgerService` for a role/owner that has purchased credits, and add real entry points (a "Buy AI
credits" card/button) to the Teacher/School/Student subscription pages once that's wired.

## P0 — The hardened JoPACC Sandbox code now in the authoritative workspace has not been live-verified there

Already flagged by Codex's own `docs/AI-JOPACC-CONSOLIDATION-2026-12-15.md` ("a verification blocker, not a
passing gate") — recorded here because it is a currently-open gate on a real-money-adjacent workflow, not
because it's new. Codex's consolidation hardened the JoPACC provider guards (exact `AreaMigrationTest`
environment + exact isolated catalog/instance, checked in `CommercialServiceRegistration.cs`,
`CommercialCheckoutService.ConfirmPendingAsync`, and `AdminCommercialController.CheckJopaccStatus`) beyond what
was verified in the original worktree. The command runner rejected the live sandbox test and browser checkout
in the consolidated workspace (`CreateProcess ... Rejected(... blocked by policy)`). **The 18/18 live-sandbox
result and the browser walkthrough reported in `JOPACC-SANDBOX-INTEGRATION-COMPLETION-2026-12-15.md` verified
the original, looser-guarded code — not the stricter code now sitting in `C:\Projects\ORBIT`.** Until that
policy block is lifted (owner/environment decision, not a code fix) and the live test is rerun against the
consolidated workspace, the JoPACC payment path there is build-verified and unit/regression-verified, but not
live-verified.

## P1 — Two real, working pages have no navigation entry anywhere

Confirmed still true today (`Orbit.Web/Models/WorkspaceNavigation.cs` has zero references to either route) —
originally found in `MONETIZATION-SALES-BILLING-AUDIT-2026-12-14.md` §9.1–9.2, not fixed since:

- `GET /subscriptions/teacher` (a Teacher's own usage/plan page) — reachable only via a button shown on the
  public pricing page, itself only visible to an already-signed-in Teacher.
- `GET /schools/{id}/teachers/{id}/subscription-permissions` (per-teacher feature overrides below the school's
  plan ceiling) — reachable only from within a teacher's profile/roster page, no independent nav entry.

**Impact:** both pages work correctly once reached; the gap is discoverability, not function. Low cost to fix
(add two `WorkspaceNavigation` entries) whenever that area is next touched — not urgent enough to interrupt
current work for.

---

## What was checked and found fine (stated so it isn't re-checked later)

- The public pricing page (`Views/Public/Plans.cshtml`) already links the Teacher Pro CTA to the real commercial
  checkout (`/commercial/upgrade/teacher/teacher-pro/Monthly`) — the dormant pre-Phase-4 `pricing.js` checkout
  stub described in the 2026-12-14 monetization audit is superseded on this page; that audit's "checkout is
  permanently inert" finding is **no longer current** for this specific path.
- No `NotImplementedException`, `TODO`, or `FIXME` markers exist anywhere under `Orbit.Web/Controllers` or
  `Orbit.Web/Areas` — no stubbed controller actions found.
- Commercial order/payment/invoice/refund persistence itself (the data-persistence half of this audit's scope)
  was already exhaustively verified in `PHASE4-COMMERCIAL-SYSTEM-COMPLETION-2026-12-14.md` and
  `JOPACC-SANDBOX-INTEGRATION-COMPLETION-2026-12-15.md` (61/61 and 18/18 respectively) — not re-tested here.
