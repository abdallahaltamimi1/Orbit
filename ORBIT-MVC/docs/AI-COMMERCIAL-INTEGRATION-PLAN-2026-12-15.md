# AI services ↔ commercial system: integration requirements and plan (2026-12-15)

> **Resolved and implemented, 2026-12-15 (AI Phase 4, steps 1-3), superseding §2.1/§2.2/§3.1-§3.4 below - kept
> for the reasoning, not as open questions anymore:**
> - **`EducationalTask` ↔ `ServiceKey` mapping** (`Orbit.Web/Ai/Entitlement/EducationalTaskServiceKeys.cs`):
>   `Chat`→`"Chat"`, `Explain`→`"Explain"`, `PracticeQuestions`→`"Practice"`, `TeacherLessonPlan`→`"LessonPrep"`
>   - exactly the four already-priced services, no invented ones. `AnswerQuestion`, `Hint`, `Summarize` are
>   deliberately left unmapped, the same "no row = never chargeable" precedent `Exam`/`Presentation`/
>   `FileAnalysis` already use - they stay under whichever environment-based `IAiQuotaPolicy` already governed
>   them, completely unaffected by credits, until an Admin prices them for real.
> - **Charge-on-success, never per-attempt** (§2.2's second option): `IAiQuotaPolicy.TryConsumeAsync` (still
>   called before the model runs, for abuse/cost control) now only *checks* affordability - it never debits.
>   A new, separate `IAiUsageConfirmation.ConfirmSuccessfulUseAsync` is called by `AiChatService`/
>   `StudentAiLearningService`/`TeacherStudioService` only at their existing "Grounded + cited" success point,
>   and that is what actually debits the ledger, exactly once. §2.3's refund question is therefore moot by
>   construction: a failed/ungrounded/timed-out/cancelled attempt is never charged in the first place, so there
>   is nothing to refund.
> - **Owner mapping** (§2.4, confirmed already-correct, now connected): `AiRole.Student`/`Teacher` → their own
>   personal ledger (`OwnerKind` "Student"/"Teacher", `OwnerId` = the user); `AiRole.SchoolAdmin` → the school's
>   shared pool (`OwnerKind` "School", `OwnerId` = the school); `AiRole.PlatformAdmin` → never billed, matching
>   "ORBIT Admin: N/A - doesn't pay or benefit financially."
> - **Verified**: `tests/AiCreditEntitlementChecks` (new, isolated catalog, 16/16 pass) - pre-check never debits,
>   confirm debits exactly once, an unmapped task is never gated either direction, insufficient balance refuses
>   the pre-check and a race never pushes a balance negative, Admin is never billed, a Student's and a Teacher's
>   ledgers stay independent. Opt-in only via `Orbit:Ai:Entitlement:CreditAware:Enabled`, isolated-catalog-only
>   (`CreditAwareAiSetup.cs`) - the default (every other environment, including production) is byte-for-byte
>   unchanged: `ClosedAiQuotaPolicy` still governs, nothing new runs unless explicitly turned on.
> - **Not yet done**: §3.6 (Admin AI-pricing console already handles this - no UI change needed) and §3.7's
>   "School-covered vs Free teacher" scenario specifically (covered in spirit by the owner-mapping checks above,
>   not by that exact scenario) remain open for a later milestone, not blocking steps 4+ of AI Phase 4.
> - **Hardened, same day, on top of the above** (now 20/20 in `tests/AiCreditEntitlementChecks`):
>   `CreditAwareAiQuotaPolicy` is a proper DECORATOR of whatever `IAiQuotaPolicy` is already registered
>   (Closed/Development/Verification/BoundedVerification), not a replacement - an unmapped task gets exactly
>   the same answer the wrapped policy would have given on its own, so it can never bypass that policy's abuse/
>   rate/environment controls. Two genuinely concurrent `ConfirmSuccessfulUseAsync` calls against a balance that
>   can only afford one are serialized correctly by the existing ledger row lock - exactly one succeeds, the
>   balance never goes negative. Purchased credits (not just included ones) are consumed correctly once included
>   is exhausted. AI-credit purchasing itself stays fully disabled everywhere (Codex's `CommercialAiCreditPurchasePolicy.Enabled`
>   kill switch, enforced even at the service layer - confirmed live when this session's own first attempt to
>   call the purchase service directly threw exactly that refusal) - consumption was verified by seeding an
>   already-purchased balance directly, never by reopening that path.

**Status at time of writing (now superseded by the block above): plan only. Nothing in this document has been
implemented.** Per the owner's instruction, the final wiring waits until the active `codex/taskb-real-ai` work
(practice-key/citation verification, "[TASK-B]", phase 0–2 committed, more uncommitted on top) passes its own
acceptance gates. This document identifies what needs to connect and why, and proposes an order, so that work
can start promptly once it's unblocked — it does not touch `codex/taskb-real-ai`'s files, and nothing here was
committed.

## 1. What exists today, on each side, confirmed by reading the actual code

**AI usage gating (pre-dates Phase 4, unrelated to subscriptions):**
- Every real-model request goes through one choke point: `IAiQuotaPolicy.TryConsumeAsync(AiPrincipal, EducationalTask, ct)`,
  called once per generation attempt in `TeacherStudioService.GenerateAsync` (`Orbit.Web/Ai/TeacherStudio/TeacherStudioService.cs:405`)
  and presumably the equivalent call sites in `StudentLearning`/the chatbot (not re-read for this plan; same pattern expected).
- Production registers `ClosedAiQuotaPolicy` — it always says no. Nothing in ORBIT today can actually run live AI
  for a real user; every verification session so far has replaced it with a test-only policy
  (`VerificationAiSetup.cs`: `VerificationQuotaPolicy` for the scripted model, `BoundedVerificationQuotaPolicy` for
  the real local model, both gated to the isolated `AreaMigrationTest` environment only).
- `EducationalTask` (`Orbit.Ai/src/Orbit.Ai/Rag/RagModels.cs:7`) has 7 values: `AnswerQuestion, Explain,
  PracticeQuestions, Hint, Summarize, TeacherLessonPlan, Chat`.
- `TryConsumeAsync` is a **pure yes/no gate**, called *before* the model runs, with no notion of "how much" and no
  refund path. The retry loop in `GenerateAsync` (up to `MaxAttempts = 2`) calls it again on a second attempt, so a
  model that needs two tries today "spends" two quota checks — by design, per the existing code comment.

**AI credits (Phase 4, built this consolidation, not yet wired to anything AI-side):**
- `AiCreditLedgerService` already has a generic, working "consume credits for a named service" path
  (`ConsumeAsync`, `AiServicePricing.ServiceKey` → `CreditsCost`), entitlement/balance tracking
  (`SubscriptionEntitlements`), and a refund `Kind` on `AiCreditTransaction` added in this same consolidation
  (`Phase4PaymentArchitecture` migration) specifically so a reversal is representable.
- The only `ServiceKey`s that exist anywhere are the **test fixture's own** four examples (`tests/CommercialFixture/Program.cs:92-95`):
  `Chat` (1 credit), `Explain` (3), `Practice` (5), `LessonPrep` (15) — not a production catalog, just
  illustrative pricing for the Phase 4 regression suite and admin-console demo.
- The Admin AI-pricing console already anticipates services that don't exist yet: it shows `Exam`,
  `Presentation`, `FileAnalysis` as "Not available — feature not yet built" (confirmed in the Phase 4 acceptance
  review's screenshots) — the commercial side was deliberately built to cope with AI services arriving later.
- **Nothing calls `AiCreditLedgerService.ConsumeAsync` from any real AI code path.** The two systems do not know
  about each other today. Confirmed directly (grep across `Orbit.Web/Ai/` for any reference to
  `AiCreditLedgerService`, `SubscriptionEntitlements` or `Commercial/*`: none).

## 2. The concrete gaps, named

1. **Two different task vocabularies.** `EducationalTask` (7 values, used by the real quota gate) and
   `AiServicePricing.ServiceKey` (free-text string, currently 4 illustrative values) have never been reconciled.
   `TeacherLessonPlan` ↔ `LessonPrep` is an obvious pairing; `Chat` ↔ `Chat` matches exactly;
   `PracticeQuestions`/`Hint`/`Summarize`/`AnswerQuestion`/`Explain` have no settled mapping yet. This is a design
   decision, not an engineering one — whoever owns the final `EducationalTask` set (Codex, since it's `Orbit.Ai`'s
   own enum) needs to agree the mapping with whoever prices AI services commercially.
2. **A yes/no gate cannot become a metered debit without deciding *when* to charge.** Today's flow is:
   check quota → run model → (maybe retry, which checks quota again) → parse → save. Converting this to real
   credits raises a real product question with a real cost either way:
   - Charge **per attempt** (matches today's quota semantics exactly: a confused small model "costs" the teacher
     twice). Simple, but punishes the subscriber for a model limitation outside their control.
   - Charge **once per successful generation**, after a valid parse (friendlier, but needs the debit moved to the
     *end* of `GenerateAsync`, after `TeacherStudioParser.Valid` succeeds, and a decision on what happens to a
     subscriber who exhausts every attempt without ever getting a valid answer: no charge at all is the obviously
     fair answer, but it means a flaky model can cost ORBIT real inference compute with zero revenue — a real
     tradeoff for the business, not a code question).
   This needs the owner's decision before either shape gets built, not a default picked unilaterally.
3. **Failed-request handling has no refund path exercised yet.** The `Refund` transaction `Kind` exists in the
   schema (this consolidation added it, for the commercial refund-request flow), but nothing in the AI path would
   ever need to use it until credits are actually debited for AI usage in the first place. Once debit-on-success
   (or debit-per-attempt) is chosen, the provider-failure cases already handled by `TeacherStudioService`
   (`AiProviderException`, timeout, `GroundingLow`/`NoSources`/`InvalidModelOutput`) each need an explicit answer:
   does this status refund a charge that was already taken, or does it simply never charge at all because the
   debit point was placed after success? The second design avoids needing a refund path for AI usage entirely —
   one more argument for it over per-attempt charging.
4. **Who pays is already correctly modeled commercially, just not connected.** `SubscriptionEntitlements`
   already knows whether a teacher is School-covered (draws from the school's shared AI-credit pool),
   independent-Pro (own balance), or Free (zero balance, so `ClosedAiQuotaPolicy`'s current "always no" is
   actually the *correct* behavior for them even after integration — a Free teacher should stay blocked, just for
   the honest reason "no credits" instead of the blanket "AI is off"). A Student always draws their own flat
   50/month, unaffected by any school/teacher plan. This part needs no new design — it's exactly what Phase 4
   already built and verified.
5. **Usage metering/observability**: `AiCreditLedgerService` already records a transaction per consumption
   (`Reason = "Consumed for {serviceKey}"`), which doubles as a usage log once wired up — no new storage needed,
   just the call site.

## 3. Proposed integration (ordered; **not started**, waiting on Phase 3's acceptance gate)

1. **Agree the `EducationalTask` ↔ `ServiceKey` mapping** with whoever finishes the Phase 3 AI work (seven
   `EducationalTask` values → a settled, production `AiServicePricing` catalog replacing the four illustrative
   fixture rows). Needs sign-off, not just code.
2. **Decide and document the charge-on-success vs charge-per-attempt question** (section 2.2) before writing the
   call site — this is the one decision that changes the shape of the code, not just its content.
3. Replace the single `IAiQuotaPolicy` gate with a composite check: the existing quota policy (rate/abuse
   protection, which should stay — credits and abuse limits are different concerns) **and** a new entitlement
   check against `SubscriptionEntitlements`/`AiCreditLedgerService` for the resolved `ServiceKey`. A request
   proceeds only if both say yes.
4. Call `AiCreditLedgerService.ConsumeAsync` at the decided charge point (section 3.2's answer), passing the
   resolved `ServiceKey` and the real `AiPrincipal`/school context so the right balance (own vs school pool vs
   flat Student allowance) is debited.
5. Wire the `Refund` transaction kind into whichever failure paths the section 2.3 decision says should reverse a
   charge (none, if charge-on-success is chosen).
6. Extend the Admin AI-pricing console's existing "not yet built" pattern: once `TeacherLessonPlan`/`Chat`/etc.
   have real `AiServicePricing` rows, they appear as editable, priced services exactly like `Exam`/`Presentation`/
   `FileAnalysis` do today for the ones still unbuilt — no new UI pattern needed, just real data behind the
   existing one.
7. Full regression: a new automated check exercising "School-covered teacher generates a lesson → school pool
   debited, not the teacher's own balance" and "Free teacher attempts to generate → blocked for the honest
   'no AI credits' reason", on the isolated catalog, before this is considered done.

## 4. What this plan deliberately does not do

- It does not touch `codex/taskb-real-ai`'s files, branch, or worktree — confirmed untouched (same `HEAD`
  `2f9c9fd`, same 24 uncommitted paths) at the time of writing.
- It does not pick the `EducationalTask`↔`ServiceKey` mapping or the charge-timing design on the owner's or
  Codex's behalf — those are named as open decisions above, not resolved here.
- It does not modify `IAiQuotaPolicy`, `ClosedAiQuotaPolicy`, `TeacherStudioService`, or any commercial file.
  Zero code changed for this step.
