# ORBIT AI — Benchmarks, evidence and model recommendation (Phase 5.1)

Hardware: Windows 11 laptop, Intel i7-1165G7 (4 cores/8 threads), **15.7 GB RAM**, GeForce MX330 (2 GB) — unusable for Ollama (CUDA PTX error), so every run is **CPU-only** (`num_gpu = 0`). Ollama 0.40.21.
Corpus: Jordanian Grade 9 Physics, semester 1 student book (92 PDF pages → 91 with text → **152 chunks**). Source authorisation is **unverified**; the file and all outputs stay outside Git.
Sample sizes are small (5 answered questions + 1 refusal trap per model, one run each, temperature 0.15). Treat the numbers as indicative, not statistically conclusive. Raw reports are in `C:\Projects\ORBIT-Verification\phase5\out\` (outside Git because they quote the book).

## 1. Ollama installation

Installed before this phase: `qwen2.5:0.5b` (0.4 GB), `gemma3:4b` (3.4 GB), `gemma4:12b` (8.0 GB; a *thinking* model). Pulled with approval during this phase: `embeddinggemma` (0.6 GB), `bge-m3` (1.2 GB). The chat models cannot produce embeddings (`This server does not support embeddings`).

## 2. Retrieval (embedding models)

30 labelled queries (19 Arabic, 11 English against the Arabic book; 9 are "hard" paraphrases with little word overlap). A hit = a top-5 chunk overlaps the lesson's page range from the book's own table of contents.

| Strategy | Index time (152 chunks) | hit@1 | hit@3 | hit@5 | MRR | EN hit@5 | hard hit@5 | hard MRR | query latency (median) |
|---|---|---|---|---|---|---|---|---|---|
| BM25 only | 6 s | 24/30 | 27/30 | 29/30 | 0.86 | 10/11 | 9/9 | 0.81 | 23 ms |
| embeddinggemma + BM25 | 74 s | 26/30 | 28/30 | 30/30 | 0.92 | 11/11 | 9/9 | 0.89 | 67 ms |
| **bge-m3 + BM25** | 141 s | 27/30 | 28/30 | 30/30 | 0.93 | 11/11 | 9/9 | **0.94** | 82 ms |

Reading: BM25 is already strong on this single bilingual book (it contains English terms), so the embedding gain is modest (MRR +0.06–0.07). The gain grows for paraphrased questions (0.81 → 0.94). Both embedders make English questions work against the Arabic book without a translation step. **Recommendation: `bge-m3`** (best ranking, +15 ms, one-off indexing cost); `embeddinggemma` is an acceptable lighter alternative. Re-embedding is required when switching. Caveat: gate thresholds (§4) were calibrated from this one book.

## 3. Chat models (generation)

Same retrieval (bge-m3, top-5) and prompts for every model. Results are reported **per dimension** and a model is *not* chosen on keyword recall: in run 2, `gemma3:4b` scored keyword recall 1.00 while stating that work, speed and force are SI base quantities.
Runs: *run 1* = first complete pass (qwen2.5:0.5b, gemma3:4b, gemma4:12b); *run 2* = after three fixes found in run 1 (see §5) for gemma3:4b and gemma4:12b. qwen2.5:0.5b was not re-run (it already fails the safety dimensions). All raw answers were preserved and re-scored without calling any model (`bench rescore`).

| Dimension | qwen2.5:0.5b (run 1) | gemma3:4b (run 1 → run 2) | gemma4:12b (run 1 → run 2) |
|---|---|---|---|
| **Response-language compliance** (5 q) | 4/5 | 4/5 → **5/5** | 3/5 (empty answers) → **5/5** |
| **Factual correctness** vs answer key, reviewed by hand (5 q) | 4/5 — right facts but from its own knowledge, no sources | 3/5 → **4/5** — run 2 lists work, speed, acceleration and force as "base quantities" (wrong) | 3/5 (empty answers) → **5/5** |
| **Citation accuracy** — answers carrying ≥1 `[S#]` | **0/5** | 5/5 → 5/5 | 3/5 → 5/5 |
| — markers that map to a retrieved chunk | n/a | 100% | 100% |
| — cited chunk covers the textbook page holding the answer | n/a | 5/5 → 4/5 | 3/3 → 5/5 |
| — cited sentences supported by the cited chunk (Arabic answers; share of content words found) | n/a | 0.88 → 0.71 | 0.92 → 0.87 |
| **Refusal** on a question the context cannot answer ("Ohm's law" with significant-figure text) | **No** — answers from own knowledge | Yes → **No**: answered from memory and attached a decorative `[S2]` citation | Yes → **Yes** (`NO_ANSWER_IN_SOURCES`) |
| **Latency**, median / max per answer (CPU) | 11 s / 12 s | 44 s / 47 s → 40 s / 48 s | 248 s / 269 s → **161 s / 211 s** |
| Generation speed | 45.6 tok/s | 9.9 → 11.3 tok/s | 4.6 → 3.7 tok/s |
| **Peak memory** (all Ollama processes, includes the resident bge-m3 runner ≈ 1.1 GB) | 2.4 GB | 6.4 → 6.7 GB | 9.6 → **9.8 GB** (of 15.7 GB) |
| Load / warm-up | 4 s | 8 s → 3 s | 34 s → 32 s |

Notes on measurement:
* "Support" compares stemmed content words of each cited sentence with the cited chunk. It detects invented content; it cannot detect a wrong statement assembled from correct words (gemma3's wrong "base quantities" answer still scores 0.54). It is not computed for English answers (comparing English words with Arabic text is meaningless).
* `gemma3:4b` refused the trap in run 1 and not in run 2: refusal behaviour is **not stable** for it. `gemma4:12b` refused in both.
* Page match uses ±1 page around the page that contains the fact.

### Runtime guard added because of these results

`RagService` now computes a **grounding score** (the "support" measure above, against the chunks each sentence cites) and discards an answer whose score is below 0.35. Replaying the preserved outputs: gemma3's fabricated Ohm's-law answer scores **0.02** (discarded), qwen's 0.33 (discarded), gemma4's refusal is handled by the sentinel; all legitimate answers scored 0.54–1.00 (kept). It does **not** catch gemma3's wrong-but-lexically-supported "base quantities" answer — only a stronger model, a better prompt or human review does.

## 4. Gate calibration (embedding cosine)

Measured best-chunk cosine: off-topic questions 0.33–0.35 (bge-m3) and 0.10–0.11 (embeddinggemma); in-book questions 0.51–0.64 (bge-m3) and 0.38–0.52 (embeddinggemma). Defaults: `bge-m3 = 0.45`, `embeddinggemma = 0.30`. A question that merely shares words with the book ("rules of football": cosine 0.55) passes the gate and is stopped by the model's refusal / the grounding score — which is why the gate is only the first of several layers.

## 5. Defects found by the benchmark and fixed

| Finding | Fix |
|---|---|
| Ollama CUDA PTX failure on the MX330 | `NumGpu = 0` option / `--cpu` |
| `gemma4:12b` "thinking" consumed the token budget → empty answers (2/5) and 250 s latency | `Think = false` option (sent as `think:false`); latency 248 s → 161 s |
| Models cite as `[S1, S2]`; validator only knew `[S1]` | Grouped markers parsed, split and validated |
| gemma3:4b answered an English question in Arabic | Language reminder appended to the user message; compliance 4/5 → 5/5 |
| Benchmark scorer did not recognise the refusal sentinel (`NO_ANSWER_IN_SOURCES`) | Sentinel recognised; preserved outputs re-scored |
| Decorative citations on outside knowledge | Grounding score guard (above) |
| Stemmer removed a leading `ك` from "كميات" | Single-letter prefixes restricted |
| Chunker treated "Unit Prefixes" as a heading | Heading pattern tightened (requires number/ordinal) |

## 6. Recommendation

| Use | Model | Reason / condition |
|---|---|---|
| Development and demos on this laptop | `gemma3:4b` | ~40 s/answer, 6.7 GB. **Not safe for student-facing use**: wrong base-quantity answer, unstable refusal. Keep the grounding guard on; label output as a draft. |
| **Pilot target (accuracy first)** | **`gemma4:12b`** + `bge-m3` | Only model that scored 5/5 on language, correctness, citation presence/page match and refusal. **Needs GPU hardware**: 161 s/answer and 9.8 GB on this CPU is unusable for a classroom. Size the server so a 12B model answers in a few seconds (e.g. a 16–24 GB GPU) or evaluate a mid-size model (7–9B) with `bench models` on the target server. |
| Excluded | `qwen2.5:0.5b` | No citations, answers from outside knowledge, does not refuse. |

The final choice must be re-confirmed on the production hardware with the full labelled question set (≥ 50 questions) and teacher review — five questions per model cannot support a release decision. `Orbit:Ai:Ollama:ChatModel` is configuration, so the decision does not touch code.

## 7. End-to-end demonstration

See [DEMO-RESULTS.md](DEMO-RESULTS.md) (summary of the scripted run; the full transcript, which quotes the textbook, is kept outside Git).
