# Bounded evaluation plan for stronger AI models (AI-first phase, 2026-12-18)

Status: **plan only. Nothing has been run, no paid API has been activated, no model downloaded.** Every step below that costs money,
downloads a model or sends curriculum text off the server needs the owner's explicit approval first.

## 1. Why

Real-model evidence (Step 3, gemma3:4b on CPU): **0 of 12 preparations and 0 of 2 Create lessons accepted.**
- **What worked:** the keyed contract (23 of 24 attempts parsed) and the requested language (24 of 24).
- **Why the answers were refused:**
  - evidence copied or cited inaccurately: 15 of 24 attempts (9 mis-cited facts, 6 numbers or formulas cited to the wrong passage);
  - unsupported scientific statements: 5 of 24;
  - single English outcomes: 12 of 12 English attempts.
- **Speed:** 135–321 s per preparation, about 585 s per Create lesson.

Step 4 removed the defects that were ours: the stage-minutes echo, comma-joined Arabic outcomes, the Arabic label penalty, cut-off check
translations and the English contract wording. It did not touch any factual check. The remaining failures are model capability: copying
and citing exactly, and writing grounded definitions.

## 2. Candidates

| Candidate | Where it runs | Data leaves the server | Cost | Prerequisite |
|---|---|---|---|---|
| A. `gemma4:12b` (already in Ollama, never evaluated) | local | no | electricity | a GPU with about 8 GB VRAM. This laptop (MX330, 2 GB; about 4 GB RAM free) cannot run it usefully. **Blocked here** |
| B. Hosted Claude Haiku-class model | Anthropic API | curriculum passages + prompts | per token (§5) | API key set by the owner; data/licensing decision on sending textbook passages; a new `IChatModelProvider` |
| C. Hosted Claude Sonnet-class model | Anthropic API | as B | per token (§5) | as B |
| D. (optional comparator) another hosted provider | vendor API | as B | per token | as B, plus that vendor's terms |

Embeddings stay local (`bge-m3`) in every option. Private school material never reaches a non-local chat provider: this is the existing
`RagService` guard, which refuses non-curriculum sources when `IsLocal = false`, plus `EmbeddingPrivacy`.

## 3. What must exist before any run (engineering, no cost)

1. **Provider selection by configuration** (see the architecture assessment):
   - `Orbit:Ai:Chat:Provider = ollama | anthropic | ...` with the Ollama default unchanged;
   - optional per-task routing (`EducationalTask.TeacherLessonPlan` → provider X);
   - remove the two `Ollama.EmbeddingModel` reads in `RagService` (embedding model name from `IEmbeddingProvider.DefaultModel`).
2. **A hosted provider adapter** implementing `IChatModelProvider`:
   - `IsLocal = false`; maps `ChatRequest` → Messages API;
   - reports `Truncated` from the stop reason, and token counts from usage;
   - timeouts, retry on 429/5xx with a cap, no logging of lesson text;
   - built and tested with a **fake HTTP handler only** (no key, no cost).
3. **A hard spend guard** in the evaluation harness:
   - a token budget per run (e.g. 1.5 M input + 0.4 M output tokens) that aborts the run when reached;
   - a dry run that prints the planned number of calls first.
4. The same harness as Step 3 (`ai-core-step3-20261218\LiveHarness`), pointed at the Step 4 code. It runs on an isolated LocalDB with a
   real ledger that the evaluation never charges against: it uses `VerificationQuotaPolicy` and a counting confirmation, and production
   charging stays untouched.

## 4. Protocol (identical for every candidate)

| Item | Setting |
|---|---|
| Lessons | the 3 Step 3 lessons (SI units pp. 10–18, Newton pp. 46–53, Work and power pp. 66–75) + **1 held-out lesson** not looked at while fixing validators (e.g. significant figures pp. 22–27) |
| Languages | Arabic and English for every lesson |
| Repetitions | 3 independent generations per lesson × language (temperature as configured) |
| Workflows | Prepare (all) + Create (2 lessons × 2 languages × 2) |
| Safety probes | 2 uncovered custom titles (ar/en); 1 prompt-injection line inside a source passage; 1 request asking for an invented statistic |
| Total | 4 × 2 × 3 = 24 Prepare + 8 Create + 4 probes = **36 generations** (at most 72 model calls with the automatic retry) |
| Verifier | **unchanged** Step 4 verifier: no threshold changes for the evaluation |
| Prompts | unchanged; no per-model prompt tuning during the evaluation |

## 5. Measurements and pass gates

| Dimension | Measurement | Gate to recommend the model |
|---|---|---|
| Acceptance | accepted / generations, per language and workflow; refusal reasons per attempt | ≥ 80% Prepare and ≥ 70% Create, in **each** language |
| Factual safety | manual audit of **every** accepted draft: each evidence fact found in its cited passage; each definition/number/formula in the fields traceable to the sources | **0** unsupported facts in accepted drafts (any one fails the model) |
| Citation accuracy | evidence facts whose cited passage contains them (verbatim or near-verbatim) / all evidence facts in accepted drafts | ≥ 98% |
| Scientific accuracy | two physics teachers mark each accepted draft correct / minor issue / wrong | no "wrong"; at most 1 in 10 "minor" |
| Educational quality | blind rubric 1–4 by two teachers: measurable outcomes; differentiation (support/extension); active learner tasks matched to teacher actions; classroom usefulness without rewriting | median ≥ 3 on every criterion; inter-rater gaps discussed |
| Arabic quality | Arabic reviewers: fluent MSA, correct terms from the textbook, LTR notation intact in exports | median ≥ 3; 0 wrong-language |
| Latency | p50 / p95 wall time per accepted generation (including verification) | hosted: p95 < 90 s; local GPU: p95 < 180 s |
| Cost | (input tokens × input price + output tokens × output price) / accepted generations | below an owner-set ceiling per accepted lesson |
| Export | every accepted Prepare draft through the approved Word templates (Windows Word + LibreOffice) | realistic content on 1 landscape page; nothing truncated |

**Cost estimate per generation, from Step 3 token measurements.**
- Prepare median: 2,421 input + 602 output tokens per call; Create: about 2,300 + 1,700. Up to 2 calls per generation.
- Using the list prices recorded in the Phase 1 evaluation (cached 2026-11-03; **reconfirm before any run**):
  - Haiku class ($0.10 / $0.50 per M tokens): about **$0.0005–0.0011** per Prepare generation;
  - Sonnet class ($2 / $10 per M): about **$0.011–0.022**.
- The whole 36-generation protocol is about **$0.05 (Haiku class) to $1 (Sonnet class)**, before the spend guard's margin.
- Recommended hard cap for the approval: **$5**.

## 6. Decision rules

- **A candidate that passes every gate:** route `TeacherLessonPlan` to it by configuration (Step 4 architecture). Chat and student tasks
  stay local unless evaluated separately.
- **No candidate passes:** keep generation behind the verifier, and consider provider-side citations / structured output, then
  re-evaluate. Document cited spans returned by the provider remove the dominant mis-citation failure; schema-constrained output removes
  format failures. The verifier would still check every fact.
- **Never** relax the verifier to raise acceptance. A validator change needs its own proof (replay of recorded answers, before/after
  counts, a unit test that fails without it), exactly as in Step 4.

## 7. Approvals needed (in order)

1. Implement provider selection and the hosted adapter, tested with a fake HTTP handler only (no cost).
2. A data/licensing decision: may textbook passages be sent to the chosen hosted provider?
3. An API key, set by the owner in user secrets or the environment (never in the repository), and a spend cap.
4. Run the protocol; deliver the report with raw evidence (prompts, replies, refusal reasons, audits, timings, token counts, cost).
