# ORBIT AI architecture assessment (AI-first phase, 2026-12-18)

Scope: the engine `Orbit.Ai` and the MVC integration of teacher lessons (`Orbit.Web/Ai/TeacherStudio`), at Step 4 (uncommitted, on top of
`82b0eac`). Read-only assessment; the only code changes are those listed in `AI-CORE-STEP4-HARDENING-2026-12-18.md`.

## 1. Pipeline (as built)

```
Teacher form ─▶ TeacherStudioService.GenerateAsync
                 ├─ input validation, curriculum identity, page hint (lesson's printed pages)
                 ├─ request text: Create (unchanged numbered contract) | Prepare (keyed contract, ar/en)
                 └─ AskAsync ─▶ quota pre-check ─▶ RagService.AskAsync
                                                   ├─ HybridRetriever (lexical + bge-m3 vectors, page-range preference)
                                                   ├─ PromptBuilder (sources as data, injection-neutralized)
                                                   ├─ IChatModelProvider.ChatAsync  (Ollama today)
                                                   ├─ LessonVerifier (evidence format / inline format)
                                                   │    ├─ LessonClaimSupport.CheckSymbols (numbers, units, formulas: exact)
                                                   │    ├─ SourceSupport (lexical + semantic window + deterministic conflicts)
                                                   │    └─ batched check translations (only cross-language lines)
                                                   └─ citations, grounding score, warnings
                             ◀─ language check ─▶ completeness check (Step 4) ─▶ educational checks (Prepare) ─▶ usage confirmation
                 ├─ parse (keyed / numbered) ─▶ citation merge (stable S1..Sn) ─▶ source re-check ─▶ save draft
Export ─▶ LessonCitations (verified markers only) ─▶ Word (approved localized templates) / PPTX / print
```

## 2. Strengths

- **Verifier-first design.** Every model is treated as untrusted. Numbers, units and formulas must be printed in the cited sources;
  definitions and rules need passage support; evidence must sit in the passage it cites. Refusals are never saved, and since Step 4 the
  language, completeness and quality refusals happen before the usage confirmation.
- **Model-independent contracts.** `IChatModelProvider` / `IEmbeddingProvider` are the only model boundaries. The verifier, parser,
  quality rules, citations and exports do not know which model answered. The Step 3 real run and the scripted provider go through
  exactly the same code.
- **Privacy guards are structural.** `IsLocal` on providers: non-curriculum (school-private) passages are never sent to a non-local chat
  provider (`RagService`) or embedding provider (`EmbeddingPrivacy`).
- **Lesson Planner and Lesson Studio are separate.**
  - Different request contracts (keyed Prepare vs numbered Create), parsers, validity rules, quality rules (Prepare only), output limits
    and exports (official template vs lesson file/deck).
  - The Create request is pinned by 7 golden hashes. "Continue as preparation" makes a **new** Prepare draft; it never mutates a Create draft.
  - They share the draft table, the service and the verifier engine, which is intended.
- **Evidence and replay discipline.** Every real prompt and reply is recorded in the verification harness. The Step 4 replay tools re-run
  the verifier and the rules on recorded answers without any model cost, so a validator change can be proven before and after.

## 3. Weaknesses and recommended changes (not implemented)

| # | Finding | Impact | Recommendation | Size |
|---|---|---|---|---|
| A1 | Dependency injection hard-wires Ollama (`AddOrbitAi`: `IChatModelProvider` = `OllamaProvider`) | a cloud provider needs a code change in registration | `Orbit:Ai:Chat:Provider` (default `ollama`) and `Orbit:Ai:Embedding:Provider`; factory registration; startup fails closed on an unknown name | small |
| A2 | No per-task routing | one model for chat, student help and teacher documents | `RoutingChatProvider : IChatModelProvider` choosing by `EducationalTask` (the request carries it) from configuration; `IsLocal` = the chosen provider's | small |
| A3 | Engine reads `_opt.Ollama.EmbeddingModel` in `RagService` (2 places) | a provider-specific option leaks into the engine | use `IEmbeddingProvider.DefaultModel` | trivial |
| A4 | `ChatRequest` has no structured output and no source documents with citations | format failures and mis-citations (the dominant real failure) cannot use provider features | optional `ResponseSchema` and `Documents` (for citation-capable providers); providers without them ignore them; **the verifier still checks everything** | medium |
| A5 | `ChatResponse` lacks a stop reason other than `Truncated`; no cost fields | completion and cost are inferred | add `StopReason` and per-call token usage (already partially present) for cost reporting | small |
| A6 | Generation runs inside the HTTP request (3–10 min on CPU) | timeouts; a lost draft after a client disconnect | background job + status polling (an existing ingestion job pattern can be reused); idempotent request id | medium |
| A7 | Thresholds (`SourceSupport.Thresholds`) calibrated on one textbook and 32 statements | other subjects/grades untested | calibration set per subject; replay harness as a regression gate | ongoing |
| A8 | Contradiction detection is lexical (negation/absolute/condition words) | conservative refusals of equivalent rephrasings; some contradictions missed (Phase 1: 1/4 caught) | refuse-only entailment check by a stronger model, or curated sentence-level source text | medium |
| A9 | Check translations (cross-language) use the same chat model | cost and latency for English answers over Arabic books; a weak model's translation is a weak check | route translation to a stronger or deterministic provider via A2; keep fail-closed | small after A2 |
| A10 | Charging order: unreadable answers are confirmed before parsing | latent commercial issue | **deferred by owner**; design exists (`AI-CREDIT-CHARGING-INTEGRITY-DESIGN-2026-12-18.md`) | — |

## 4. Supporting local and cloud providers (target shape)

- **Local:** Ollama (`IsLocal = true`). A remote Ollama must be wrapped as non-local (already noted in `OllamaProvider`).
- **Cloud:** one adapter per vendor, `IsLocal = false`, with:
  - its own timeouts and retry caps, and the stop reason mapped to `Truncated`;
  - token usage reported;
  - no lesson text in logs;
  - keys only from user secrets or the environment.
- **Routing:** configuration per `EducationalTask`, defaults unchanged (all local). The privacy guards stay as they are: they key on
  `IsLocal`, not on vendor names.
- **Evaluation before routing:** a model is routed to a task only after it passes the bounded evaluation
  (`AI-STRONGER-MODEL-EVALUATION-PLAN-2026-12-18.md`) under the **unchanged** verifier.

## 5. Recommended order (AI-first)

1. A1 + A2 + A3, with fake-HTTP tests; no cost.
2. A hosted adapter tested offline, then the bounded evaluation (approvals: data/licensing, key, spend cap).
3. A6 (background generation) — needed for any production use, whatever the model.
4. A4/A5 if the chosen provider supports schemas or citations; then the citation re-attribution decision; then A8.
