# AI credit charging integrity — assessment and proposed design (Step 3, 2026-12-18)

Status: **assessment and design only. No commercial code, schema or policy was changed.** Implementing this needs separate approval
(it includes one migration). Baseline: `ai/core-integration` at `82b0eac`.

## 1. Where it matters today

- Credits are only wired in the isolated `AreaMigrationTest` environment (`CreditAwareAiSetup`, setting
  `Orbit:Ai:Entitlement:CreditAware:Enabled`). Production still uses the fail-closed `ClosedAiQuotaPolicy` with the no-op
  `IAiUsageConfirmation`, so **no real teacher is being over-charged today**. The defect is latent: it becomes real the day
  credit-aware entitlement is enabled. It must be fixed before that.
- `EducationalTask.TeacherLessonPlan` maps to service key `LessonPrep` for **both** Create Lesson and Prepare Lesson
  (`EducationalTaskServiceKeys`), and each section regeneration is another `TeacherLessonPlan` use.

## 2. The defect, precisely

The debit happens inside `TeacherStudioService.AskAsync` (`confirmation.ConfirmSuccessfulUseAsync`), i.e. as soon as the engine returns
a grounded, cited answer that passed the language and (Prepare) educational checks. Everything after that point can still discard the
answer, and the debit is never undone. It is also a separate unit of work: `CreditAwareAiQuotaPolicy` opens its **own** DI scope and
serializable transaction, while the draft is saved later by the service's own `DbContext`.

Paths that charge but produce no usable result (line numbers at `82b0eac`):

| # | Path | Where | Charged | Draft |
|---|---|---|---|---|
| 1 | Prepare answer that cannot be read as 10 fields. `PrepareQualityProblem` returns null for unreadable text **on purpose** (it leaves it to the parser), so the answer reaches the debit, then `Parse` fails | `GenerateAsync` 97–105 | yes, each attempt | none (after 2 attempts: `InvalidModelOutput`) |
| 2 | Prepare answer cut off at the output limit (`Truncated`) | 97 | yes, each attempt | none |
| 3 | Create answer whose numbered headings cannot be read | 97–105 | yes, each attempt | none |
| 4 | Attempt 1 unusable (1–3), attempt 2 accepted | loop | **twice** | one |
| 5 | Citation merge leaves no stamp (`NoSources`), more than 20 sources (`Limit`), sources changed between generation and save (`SourcesChanged`) | 114, 116, 131 | yes | none |
| 6 | Request cancelled (teacher closes the tab, proxy timeout) or `SaveChangesAsync` fails after the debit | 133 | yes | none |
| 7 | Regenerate: truncated, `Limit`, field length out of range, `SourcesChanged`, and **`Busy`** (row-version conflict on save) | `RegenerateAsync` 289–307 | yes | unchanged |
| 8 | `ContinueAsPreparationAsync` delegates to `GenerateAsync` | 181 | as 1–6 | — |

Other properties found:

- **No idempotency.** `AiCreditTransaction` has no reference to what was bought (only `ServiceKey`, `OrderId` for purchases, free-text
  `Reason`). A double-submitted form runs two generations and charges twice; a retried save cannot tell it was already charged.
- **No reconciliation.** Because a `Consume` row does not point at a draft, "every charge has a draft and every draft has one charge"
  cannot be checked or repaired.
- **Concurrency.** The pre-check (`TryConsumeAsync`) is a balance read, not a reservation. Two parallel generations with credit for one
  both run; at debit time the serializable transaction plus `UPDLOCK,HOLDLOCK` on the ledger row correctly prevents a negative balance,
  and the second use is saved **unbilled** (documented as intentional in `CreditAwareAiQuotaPolicy`). The ledger itself is safe; the
  policy gap is "draft without charge".
- **Generation is a synchronous POST of 3–10 minutes on CPU** (measured in the Step 3 real-model run). Path 6 is therefore realistic: any
  proxy or browser timeout between the debit and the save loses the draft after charging.

## 3. Requirements and how the design meets them

| Requirement | Design element |
|---|---|
| No charge for refused, malformed or unusable responses | The debit moves out of `AskAsync` to the very end, **after** parse, validity, citation merge, source re-check — only a result that is about to be saved is charged |
| No duplicate charges | One debit per saved artifact, keyed by a usage id with a unique index; the retry loop can no longer charge per attempt |
| Safe concurrent requests | Debit and draft insert in **one** serializable transaction on the same `DbContext`; ledger row locked as today; insufficient balance at commit rolls back both |
| Saved drafts consistent with credit transactions | Same transaction + `Consume.UsageId = draft id`; a reconciliation query becomes possible |
| Idempotent retries | Client request token = draft id = usage id; a resubmit with the same token returns the existing draft without calling the model or charging |

## 4. Proposed implementation

1. **Schema (one migration, needs approval):** `ai.CreditTransactions` gets `UsageId uniqueidentifier NULL` and a filtered unique index
   `UX_CreditTransactions_UsageId ON (UsageId) WHERE UsageId IS NOT NULL`. Existing rows stay NULL; purchases and grants never set it.
2. **Ledger:** `AiCreditLedgerService.TryConsumeAsync(..., Guid? usageId)` writes `UsageId`. Nothing else in the ledger changes
   (still requires a serializable transaction, still locks the ledger row, still never goes negative).
3. **Entitlement:** a new in-transaction method on the confirmation contract, e.g.
   `Task<ChargeResult> ChargeWithinAsync(OrbitIdentityContext db, AiPrincipal who, EducationalTask task, Guid usageId, CancellationToken ct)`,
   that uses the **caller's** context and current transaction instead of opening its own scope. The no-op production implementation
   returns `Charged`/`NotBilled` without touching the database, so production behaviour is unchanged until credits are enabled.
   `ConfirmSuccessfulUseAsync` remains for chat and student learning (they save nothing; their pattern can be reviewed separately).
4. **`TeacherStudioService`:**
   - `AskAsync` no longer debits (keeps the quota pre-check, usage log, grounding, language and quality checks).
   - `GenerateAsync`: after the draft object is fully built and `SourcesReadableAsync` passed, open one serializable transaction:
     `ChargeWithinAsync(db, who, TeacherLessonPlan, draft.Id)` → if it reports insufficient balance, roll back and return a new status
     `CreditsExhausted` (nothing saved) — **owner decision**: or keep today's "save unbilled" rule; either way the rule becomes explicit
     and testable → `db.Add(draft)` → `SaveChanges` → commit. The model call is never inside the transaction.
   - The final commit uses the request's token for the database work only; a cancellation before commit leaves nothing charged and
     nothing saved (consistent), a cancellation after commit leaves both.
   - `RegenerateAsync`: same pattern; the usage id is a per-request token; the row-version conflict (`Busy`) rolls back the debit too.
5. **Idempotent requests:** the Create/Prepare forms carry a hidden `RequestId` (GUID generated when the form is rendered). The service
   uses it as the draft id. Before generating, `GenerateAsync` checks for an existing draft with that id **owned by this teacher** and
   returns it (`Ok`, same id) with no model call and no charge. A concurrent duplicate that loses the insert race gets the primary-key /
   unique-index violation, rolls back, and returns the winner's draft. A token belonging to another account is treated as unknown (a new
   id is generated) — never revealed.
6. **Abuse control for free failures:** failed attempts are already recorded in the usage log (`IAiUsageLog`) and limited by the
   `ai-chat` rate limiter and `MaxConcurrentRequests`. Recommended addition: a per-teacher daily cap on uncharged failed generations
   (configuration value), so "free" malformed attempts cannot be used to burn model capacity.

## 5. Affected components

| Component | Change |
|---|---|
| `Data/CommercialAiCreditModels.cs` + new migration | `UsageId` column, filtered unique index |
| `Commercial/AiCreditLedgerService.cs` | optional `usageId` parameter |
| `Ai/Entitlement/IAiUsageConfirmation.cs`, `CreditAwareAiQuotaPolicy.cs` | in-transaction charge method (no-op variant unchanged in production) |
| `Ai/TeacherStudio/TeacherStudioService.cs` | debit moved to save; request-token idempotency; `CreditsExhausted` status |
| `Controllers/TeacherAiStudioController.cs` | accept and pass `RequestId` |
| Views + `TeacherAiResource*.resx` (Codex) | hidden `RequestId` field; `CreditsExhausted` message |
| Not changed | pricing, packages, included credits, subscription plans, quotas, privacy rules, access permissions |

## 6. Verification plan (to run when implementing)

Scripted-model integration checks, each asserting balance, `Consume` row count, `UsageId`, and draft count together:
unreadable Prepare ×2 → 0 charged, 0 drafts; unreadable then valid → exactly 1 charge, 1 draft, `UsageId = draft id`; truncated → 0;
`NoSources`/`Limit`/`SourcesChanged` → 0; cancellation before commit → 0/0; same `RequestId` twice (sequential and parallel) → 1 model
run, 1 charge, 1 draft; two different requests with credit for one → one saved and charged, the other `CreditsExhausted` (or unbilled,
per the owner's decision); regenerate `Busy` → 0; reconciliation query (every `Consume` with `UsageId` has a draft or a regenerated
section record, every new draft has exactly one `Consume`) → clean. Plus the full existing suite (178 / 758 / 6 at `82b0eac`).

## 7. Decisions needed from the owner

1. Approve the migration (`UsageId` + filtered unique index). Applied to the isolated catalog first; the Development database only on
   a separate, explicit approval.
2. When the balance runs out between the pre-check and the save: **refuse to save** (recommended: no draft without a charge) or keep
   today's **save unbilled** rule.
3. Whether a regenerated section is charged like a full lesson (today: yes, same `LessonPrep` price) — pricing is outside this design.
