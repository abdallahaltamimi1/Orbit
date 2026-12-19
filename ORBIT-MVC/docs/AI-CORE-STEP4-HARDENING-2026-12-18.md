# AI core integration — Step 4: AI core hardening (AI-first phase, 2026-12-18)

Baseline: `ai/core-integration` at `82b0eac`. **Uncommitted** (owner: no commit, merge or push without approval).

Boundaries kept:
- no frontend change, no commercial change, no migration, Development database untouched;
- approved Word templates byte-identical; Create Lesson prompt unchanged (7 golden SHA-256 hashes pass);
- Lesson Planner (Prepare) and Lesson Studio (Create) kept separate;
- **no gemma3:4b run, no paid API, no download.**

**How it was verified:**
- deterministic tests;
- scripted-provider integration checks;
- **offline replays of the 26 recorded Step 3 real answers** (bge-m3 embeddings only, no chat model).

Companion documents: `AI-ARCHITECTURE-ASSESSMENT-2026-12-18.md`, `AI-STRONGER-MODEL-EVALUATION-PLAN-2026-12-18.md`,
`CODEX-HANDOVER-AI-LESSON-FRONTEND-2026-12-18.md` (updated). Evidence: `C:\Projects\ORBIT-Verification\ai-core-step4-20261218\`.

## 1. What changed and why (each change has proof)

| # | Change | File(s) | Proof it was a real defect | Safety |
|---|---|---|---|---|
| 1 | **Stage minutes removed from both Prepare requests** | `TeacherLessonOptions.cs` | Step 3: echoed in 4/12 English attempts, read into `ClosingLearner` and refused as invented numbers. Direct cause of 2 refusals | Durations are still appended by the backend (5/20/15/5, scaled). Scripted check confirms en and ar |
| 2 | **Arabic outcomes split at a comma that starts a new outcome clause** (future-tense verb, present-tense verb + learner subject, or "Students will") | `PreparationQuality.cs` | Real Work-lesson answers ("سيوضح…، سيقيس…، سيقارن…") were counted as 1 outcome. Replay: Arabic answers meeting the quality rules went **9/12 → 12/12** | Each item still needs 3 content words. A comma list of nouns, bare verbs, and single English outcomes are still refused (contract checks) |
| 3 | **English contract wording aligned with Arabic** ("Outcomes: 2 or 3 separate '- ' points"; evidence "copied word for word … in the source's language") | `TeacherLessonOptions.cs` | 12/12 English attempts wrote one outcome; English evidence was paraphrased, while the Arabic request already said verbatim | Request-only parity fix (Prepare only; Create untouched). **Effect on a real model is unverified** (no gemma run allowed) |
| 4 | **Create Lesson completion validation** (`LessonCompletion`): the provider's length-limit signal, or an unfinished last section (trailing comma/colon/dash/open bracket, unbalanced bracket/quote, dangling connector such as "and"/"و"/"في") → incomplete | new `LessonCompletion.cs`, `TeacherStudioService.cs` | Code inspection (Step 3): Create ignored truncation; a cut inside or after Summary was saved | Refused **before** the usage confirmation, retried once, never repaired or trimmed. Replay: all 4 real Create answers judged complete (no false positive) |
| 5 | **Prepare truncation moved before the usage confirmation** | `TeacherStudioService.cs` | Before: a cut-off preparation was confirmed (charged) and then discarded | Same refusal, earlier. Scripted check: charged 0 |
| 6 | **Regenerated sections: same completion rule** | `TeacherStudioService.cs` | — | Before confirmation |
| 7 | **Arabic contract labels «دعم:/توسع:/إثراء:» treated as structure**, like the Latin "Support:" already was | `LessonClaimSupport.cs` (engine) | Replay: Arabic support sentences were judged with the extra word «دعم» that no passage contains. English labels were already stripped | Only the contract's own labels. Other "word:" prefixes stay content (unit test). Unsupported claims behind the label are still refused (unit test) |
| 8 | **Check translations in batches of 12 lines** (token budget 90/line + 60) | `RagService.LessonClaims.cs` (engine) | Real Create (English): 69 lines in one call hit the 800-token cap after 36 lines → refused as "could not be compared" | Every line is still translated and checked; any missing or changed line still refuses |
| 9 | **Precise refusal reason**: "evidence: formula or quantity cites the wrong passage" when the number/formula exists in another lesson passage | `LessonVerifier.cs` (engine) | Replay: 6 refusals reported as "unsupported formula/quantity" were wrong citations ("F = ma" cited to S2, printed in S3/S4) | Diagnosis only; the decision is identical (replay: accepted 0 → 0) |
| 10 | **New educational rule: a learner field made only of listening is refused** | `PreparationQuality.cs` | Manual review (Step 3): passive learner actions ("يستمع الطالب…") | Stricter, not weaker. Replay: refused **none** of the real Arabic answers (each had an active point too) |

Scripted provider: new triggers CREATECUT, CREATETAIL and CREATECUTONCE for Create completion (verification environment only).

### Reviewed and deliberately NOT changed (no proof of a false positive that can be fixed safely)

- **Negation / dropped-condition conflicts** on Arabic definitions. Example: «الشغل … في اتجاه القوة» against the book's «باتجاه لا يتعامد
  مع اتجاهها». The statements are close, but telling an equivalent rephrasing from a dropped condition needs entailment. Relaxing the rule
  would re-open the contradiction gap measured in Phase 1 (only 1 of 4 contradictions was caught). Kept.
- **Mis-citations** (9 + 6 attempts): the facts exist, but in a different passage than the one cited. They stay refused. Automatic
  re-attribution of verbatim quotes is a policy option, listed as a decision (§5).
- **Formula notation equivalence** ("Work = Force x Distance" vs "WF = F d"): words versus symbols cannot be matched deterministically
  without risk. Kept.
- **Section ordinals above 12** in Create answers ("14. Elaboration teacher action"): only appear when the model writes Prepare-style
  headings into a Create answer, which is malformed anyway. Kept.

## 2. Offline replay of the 26 recorded real answers (no chat model)

Tool: `ai-core-step4-20261218\Replay` (`LessonVerifier` with the same sources the model saw, bge-m3 embeddings, translation disabled).
- **Before (82b0eac):** 0/26 accepted. Same-language reasons match the live run except 2 (newton-ar-g2 attempt 2, work-ar-g2 attempt 1: replay says "evidence not supported", live said "unsupported scientific statement"). Both are refusals. The replay reads the sources from the prompt text, which has markup neutralized; the exact cause was not investigated.
- **After (Step 4):** 0/26 accepted. 6 reasons now say "cites the wrong passage" (`replay-82b0eac.txt` vs `replay-step4.txt`).

`QualityReplay` (parser + `PreparationQuality` + `LessonCompletion`):
- **Arabic:** 12/12 readable answers pass the quality rules (was 9/12).
- **English:** 11/11 readable answers still fail (single outcome: a model failure).
- **Create:** 4/4 judged complete.

**Conclusion:** Step 4 removed every *proven* system-side cause, but no recorded gemma3:4b answer becomes acceptable. The binding
constraint is the model (evidence copied and cited inaccurately, unsupported definitions). A real-model effect of fixes 1–3 can only be
measured by a new generation run, which is deliberately not done (see the evaluation plan).

## 3. Verification results (Step 4 code)

| Suite | 82b0eac | Step 4 |
|---|---|---|
| Engine unit tests (`Orbit.Ai.Tests`) | 178 | **181 / 181** (+3: labels, label consistency/safety, wrong-passage reason; the label test fails if fix 7 is reverted — checked) |
| AI integration checks (scripted model, isolated LocalDB) | 758 / 0 | **767 / 0** (+9 `AiCoreStep4Checks`) |
| Prepare contract checks (deterministic) | 50 / 50 | **69 / 69** (+19: requests, Arabic outcomes from real text, listening rule, 12 completion endings, Create golden hashes unchanged) |
| Lesson citation checks | 6 / 6 | **6 / 6** |
| Lesson template checks | 24 / 24 | **24 / 24** |
| Localized template checks | 51 / 51 | **52 / 52** (this run also passed the optional candidate-contract file; no template change) |
| Release build `Orbit.Web` | 0 / 0 | **0 warnings, 0 errors** |
| Approved templates (SHA-256) | ar 796bb49c…, en 48598c58…, bilingual 8f5cb154… | unchanged |

All AI checks above are **scripted or deterministic**. They prove ORBIT's parsing, validation, charging order and export paths, **not**
the generation quality of any real model.

## 4. Updated AI readiness matrix

Evidence key:
- **R3** = Step 3 real gemma3:4b run;
- **RP** = Step 4 offline replay of the R3 answers;
- **S** = scripted/deterministic checks (Step 4);
- **I** = code inspection.

| # | Subsystem | Step 3 | **Step 4** | Evidence |
|---|---|---|---|---|
| 1 | Keyed Prepare contract (parsing) | PASS | **PASS** | R3 23/24; S 69/69 |
| 2 | Legacy numbered answers and drafts | PASS | **PASS** | S |
| 3 | Language correctness | PASS | **PASS** | R3 24/24; S |
| 4 | Grounding / claim verification safety | PASS | **PASS** | RP 0 accepted before and after; no threshold changed |
| 5 | Validator false positives (proven) | — | **PASS (fixed: 5 classes)** | stage minutes, Arabic outcomes, Arabic labels, translation cap, misleading reason; RP/S |
| 6 | Validator conservatism (unfixable without entailment) | — | **OPEN (by design)** | negation conflicts, notation equivalence. Needs a stronger model or curated source text |
| 7 | Prepare request defect (stage minutes) | FAIL | **PASS** | S en/ar; durations still appended |
| 8 | Educational quality rules | PASS with known false refusal | **PASS** | RP Arabic 12/12 (was 9/12); listening rule adds no false refusals on real answers |
| 9 | Educational quality of real output | FAIL | **FAIL (unchanged, unverified after the fixes)** | R3; English single outcome is a model failure; request parity fix not measured live |
| 10 | Create Lesson completion / truncation | FAIL | **PASS** | S: CREATECUT/CREATETAIL/CREATECUTONCE; RP 4/4 complete; Create prompt golden unchanged |
| 11 | Incomplete answers refused before the usage confirmation | partial | **PASS** | S: Prepare CUTOFF and Create cut-offs charged 0 |
| 12 | Uncovered lesson refusal | PASS | **PASS** | R3 2/2 |
| 13 | Citation export policy | PASS | **PASS** | S |
| 14 | Citation accuracy of real saved drafts | BLOCKED | **BLOCKED** | no accepted real draft |
| 15 | Real-model generation (gemma3:4b) | FAIL | **FAIL** | R3 0/12, 0/2; RP 0/26 after fixes |
| 16 | Stronger-model evaluation | — | **PLANNED** | plan written; needs approvals |
| 17 | Provider independence | — | **PARTIAL** | interfaces clean (`IsLocal`, privacy guards); DI hard-wires Ollama; 2 Ollama option reads in the engine; no structured output or citation support in the contract |
| 18 | Planner / Studio separation | PASS | **PASS** | separate contracts, parsers, rules; Create hashes unchanged; S |
| 19 | Word export (Windows) and templates preserved | PASS | **PASS** | S, hashes |
| 20 | Linux LibreOffice export | BLOCKED | **BLOCKED** | unchanged (no Linux host; font licensing) |
| 21 | Performance on this hardware | FAIL | **FAIL** | R3 median 226 s Prepare, about 585 s Create. Batching adds calls only for long English Create checks |
| 22 | Commercial charging integrity | FAIL (latent) | **DEFERRED by owner** | unchanged; design kept; production charging not enabled |
| 23 | Frontend readiness | FAIL | **FAIL (not built)** | handover updated |
| 24 | Dev DB / migrations / preservation | PASS | **PASS** | no migration; no DB connection in Step 4 except the isolated LocalDB |

## 5. Remaining AI-specific blockers

1. **Model capability (main blocker):** gemma3:4b on CPU does not copy and cite evidence reliably, and writes unsupported definitions.
   It needs the bounded stronger-model evaluation (plan), which needs approvals.
2. **Entailment gap:** contradiction and equivalence between paraphrase and source cannot be decided deterministically. Candidates:
   - a stronger model as a refuse-only second opinion;
   - provider-returned cited spans;
   - curated sentence-level source text.
3. **Real-model effect of fixes 1–3 unmeasured** (no generation run allowed in Step 4).
4. **Decision: citation re-attribution.** When an evidence fact is verbatim in exactly one other lesson passage, the evidence could be
   re-attributed to that passage instead of refusing. That passage really contains the fact, and markers never appear in Prepare fields.
   It is a policy change, so it is not implemented.
5. **Provider independence gaps** (architecture assessment): configuration-based provider selection and task routing; structured output
   and citations in `ChatRequest`; removing the 2 Ollama option reads from the engine.
6. **Performance:** CPU-only inference is minutes per lesson; generation is a synchronous request (needs a background job or a faster
   provider before production).
7. **Linux export verification** (unchanged from Step 3).
8. Deferred by the owner, not AI-blocking now: the credit charging design (unreadable answers are still confirmed before parsing in
   production code paths that credits would use).
