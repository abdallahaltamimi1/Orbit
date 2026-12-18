# ORBIT Technical Backend Readiness Audit — 2026-12-15

**Status:** Read-only, no code changed, no commit/push, no worktree. Production AI and real payments remain
disabled. Scope: AI architecture/Phase 4 prerequisites, RAG/retrieval/embeddings/model integration/citations/
answer verification, AI credits/entitlements/usage limits, DB integrity/EF Core/migrations, authentication/
authorization/school isolation, critical security/concurrency/performance risks. P0/P1 only.

**Reuse, not repetition:** today's consolidation already produced fresh, authoritative evidence for most of
this scope — `docs/AI-JOPACC-CONSOLIDATION-2026-12-15.md` (145/145 AI unit tests, 726/726 AI integration checks
including role/school isolation, 63/63 commercial checks, 0/0 Release build, 56 migrations applied across two
isolated catalogs, EF model matches snapshot — all today's date, not re-run here) and
`docs/FUNCTIONAL-BACKEND-AUDIT.md` (Codex's own parallel functional audit, findings F01–F04). This report
cites those directly instead of re-deriving them, and adds only what they don't already cover: three
security-critical AI code paths spot-checked directly in source (below), and the explicit go/no-go answer this
task asked for.

---

## Headline answer: AI Phase 4 cannot proceed safely yet

**NO-GO, unchanged from the existing frozen-evidence decision**, for two independent reasons, neither new:

1. **The real-model evidence Phase 4 would build on is itself failing.** Per
   `docs/FUNCTIONAL-BACKEND-AUDIT.md` F02 (citing
   `C:/Projects/ORBIT-Verification/phase529/phase3-real-ai/PHASE3-FINAL-EVIDENCE-2026-12-15.md`): **0/2 completed
   Student Practice journeys**, zero accepted question/key pairs across repeated diagnostics —
   `StudentAiLearningService.PracticeAsync` correctly refuses to grade a bad deterministic key (that part is
   working as designed) but this leaves the learner unable to reach completion at all. The same run passed
   Teacher Create but failed Teacher Prepare (F03) after two grounding rejections and 353 seconds. This is an
   **architecture gap in the practice/retry flow**, not a tuning issue — `AGENTS.md`'s own "frozen Phase 3
   results" gate (`docs/DEVELOPMENT-STATUS.md`: only a fraction of the 66-question set was ever run, stopped by
   owner direction) was never intended to be built on top of until it passed.
2. **AI quotas and AI credits are architecturally disconnected** (confirmed independently by this audit and by
   `FUNCTIONAL-BACKEND-AUDIT.md` F04 — see below). Any Phase 4 work that assumes purchased credits gate AI
   access would be building on a connection that does not exist.

Neither reason requires new investigation to act on — both already have a named owner-approved fix path
(`FUNCTIONAL-BACKEND-AUDIT.md` F02/F03 acceptance criteria; `docs/AI-COMMERCIAL-INTEGRATION-PLAN-2026-12-15.md`
for F04/the credit question below).

## P0 — AI credits and AI access are two disconnected systems (confirmed by direct source inspection)

Verified directly in code, independently of `FUNCTIONAL-BACKEND-AUDIT.md` F04 reaching the same conclusion:

- Every real AI call site gates on `IAiQuotaPolicy.TryConsumeAsync(AiPrincipal, EducationalTask, ct)`:
  `Orbit.Web/Ai/Chat/AiChatService.cs:80`, `Orbit.Web/Ai/StudentLearning/StudentAiLearningService.cs:335`,
  `Orbit.Web/Ai/TeacherStudio/TeacherStudioService.cs:405`.
- None of the registered `IAiQuotaPolicy` implementations (`ClosedAiQuotaPolicy`, `DevelopmentAiAccess`,
  `VerificationQuotaPolicy`, `BoundedVerificationQuotaPolicy`) reference `AiCreditLedgerService`,
  `CommercialPlanPrice`, or any commercial table.
- `AiCreditLedgerService.TryConsumeAsync(ownerKind, ownerId, serviceKey, now, ct)` — a same-named but entirely
  separate method — is called only from `tests/CommercialSystemChecks`, never from a real AI controller/service.
- The AI-credit purchase routes (`CommercialCheckoutController.BuyCreditsTeacher/School/Student`) have no link
  anywhere in `Orbit.Web/Views/**/*.cshtml` — unreachable without the exact URL.

**Not yet a live financial-safety issue** (production AI is off, real payments stay on Simulated/Sandbox per
policy), but it is a blocker for any plan to charge for AI before this is wired, and for AI Phase 4 if Phase 4
assumes it already works.

## RESOLVED — Commercial quantity caps on free core operations (was F01)

**2026-12-15, owner-confirmed and independently re-verified for this update:** `SubscriptionEntitlements.
CanAddTeacher/CanAddStudent/CanAddSections` (`Orbit.Web/Data/SubscriptionEntitlements.cs:162-217`) no longer
compare counts against `SubscriptionCatalog` plan limits at all — each now only validates that the school/year/
section is real, active, and not archived. Classes, students, teachers and manual lessons are unrestricted core
operations, exactly as `COMMERCIAL-BUSINESS-RULES-2026-12-14.md` requires; School Premium's 500/50 remains a
benefit threshold, not an enforced cap. No longer a finding.

## P1 — JoPACC code now in the authoritative workspace is build/regression-verified, not live-verified there

Already flagged by Codex's own consolidation report, carried forward because it remains open: the hardened
JoPACC guards (exact `AreaMigrationTest` + exact isolated catalog, in `CommercialServiceRegistration.cs`,
`CommercialCheckoutService.ConfirmPendingAsync`, `AdminCommercialController.CheckJopaccStatus`) have not had
their live sandbox test rerun in `C:\Projects\ORBIT` — the command runner rejected it by policy. The 18/18 live
result in `JOPACC-SANDBOX-INTEGRATION-COMPLETION-2026-12-15.md` verified the original, looser-guarded code.
Not a code defect; a verification gate still open on a real-money-adjacent path.

## Spot-checked and found solid (new verification this pass, not reused — stated so it isn't repeated later)

Three security-critical AI code paths were read directly, since this audit's scope explicitly includes
auth/authz/school isolation and these are the mechanisms the reused 726/726 test number depends on:

- **`Orbit.Web/Ai/AiPrincipalResolver.cs`** — role and school come only from `ClaimsPrincipal` claims plus a
  database lookup (never a form field, query string, or request body); a user with zero or more than one
  ORBIT role, or an ambiguous school membership, resolves to `Anonymous`/no-school (fails closed, never open).
  Matches `AGENTS.md`'s stated rule exactly.
- **`Orbit.Ai/src/Orbit.Ai/Security/AccessPolicy.cs`** — single, side-effect-free permission function every
  store calls; `requireAuthorized` defaults `true`; a school-scoped source strictly requires
  `p.SchoolId == s.OwnerSchoolId` (platform admins excepted); an unknown audience grants nothing.
- **`requireAuthorized` wiring** — the real production store (`Orbit.Web/Ai/SqlServerKnowledgeStore.cs:243`)
  hardcodes `requireAuthorized: true`. The only place it's relaxed to `false` is `Orbit.Ai.Harness` (a separate
  offline evaluation tool, not the web app), explicitly commented as pilot-only and self-reporting when it does.
- A real grounding-score gate exists and is enforced before any answer returns
  (`Orbit.Ai/src/Orbit.Ai/Rag/RagService.cs:222`, configurable per-request, defaulting to `MinGroundingScore`) —
  confirms the architecture description in `DEVELOPMENT-STATUS.md`; the *failure rate* against that gate on real
  model output is F02/F03 above, not a gap in the gate itself.

No new finding in DB integrity/EF Core/migrations (today's 56-migration, 0-pending-model-changes,
0/0-build result from the consolidation report stands; re-running it here would be exactly the "repeat a
successful test without a concrete reason" this task said to avoid) or in payment concurrency/idempotency
(already reviewed in `PHASE4-FINAL-ACCEPTANCE-REVIEW-2026-12-15.md` and this session's own JoPACC deterministic-
idempotency-key design). No deep performance profiling was performed in this pass — out of budget for a
P0/P1-only, evidence-reuse audit, and nothing surfaced in the paths actually read that suggested one was needed.
