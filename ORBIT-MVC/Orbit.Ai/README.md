# Orbit.Ai — independent AI foundation (Phase 5.1)

Modular, source-grounded AI for ORBIT using **Ollama** (local) and **Retrieval-Augmented Generation**. It is subject-neutral; the first pilot is Jordanian **Grade 9 Physics**.

* Branch: `phase5-ai-foundation` (from integrated baseline `e12b59d`).
* **Integration status (Phase 5.2.1 + 5.2.2):** `Orbit.Web` references this library, registers it through dependency injection and stores documents in SQL Server (schema `ai`, one additive migration). There is still **no UI, controller or navigation entry**; the feature is off (`Orbit:Ai:Enabled=false`). See [Phase 5.2 integration notes](../docs/AI-INTEGRATION-5.2.md). The library itself still has no reference to `Orbit.Web`.
* Documents: [Architecture](docs/ARCHITECTURE.md) · [Integration plan](docs/INTEGRATION-PLAN.md) · [Benchmarks](docs/BENCHMARKS.md) · [Demo results](docs/DEMO-RESULTS.md)

## Run it

Prerequisites: .NET 10 SDK, Ollama running locally with at least one chat model (`ollama list`). Semantic retrieval additionally needs an embedding model (`ollama pull bge-m3` or `embeddinggemma`).

```powershell
cd ORBIT-MVC\Orbit.Ai
dotnet test tests\Orbit.Ai.Tests -c Release          # 61 offline tests, no Ollama needed
$h = "src\Orbit.Ai.Harness"
dotnet run -c Release --project $h -- health --cpu
dotnet run -c Release --project $h -- ingest "<book.pdf>" --store C:\path\pilot.db --source-id g9-physics-s1 --title "..." --lang ar --embed-model bge-m3 --cpu
dotnet run -c Release --project $h -- ask "ما هي الأرقام المعنوية؟" --store C:\path\pilot.db --embed-model bge-m3 --cpu
dotnet run -c Release --project $h -- demo --pdf "<book.pdf>" --store C:\path\pilot.db --embed-model bge-m3 --cpu --report out\demo.md
dotnet run -c Release --project $h -- bench retrieval --pdf "<book.pdf>" --cpu --store C:\path\pilot.db
dotnet run -c Release --project $h -- bench models --models gemma3:4b,gemma4:12b --cpu --store C:\path\pilot.db --embed-model bge-m3
```

`--cpu` sets Ollama `num_gpu = 0`. It is required on the development laptop: the GeForce MX330 makes Ollama fail with *"CUDA error: the provided PTX was compiled with an unsupported toolchain"*, which the harness surfaces as a normal `Error` status (that failure was observed and is how the setting was found). Other options: `--model`, `--embed-model`, `--ollama-url`, `--timeout <sec>`, `--max-tokens`, `--store`.

The harness store is a standalone SQLite file. Keep it, source PDFs, demo/benchmark reports and any local seed outside Git. **No textbook content is stored in this repository.**

## What it can do today

| Capability | Where | Evidence |
|---|---|---|
| Provider abstraction, Ollama provider, model selection by configuration, cancellation, timeouts, typed errors, queueing | `Abstractions/`, `Providers/Ollama/` | `OllamaProviderTests` (13) |
| PDF/text ingestion, Arabic extraction repair, metadata, chunking, versioning | `Ingestion/`, `Text/`, `Knowledge/` | `TextAndChunkingTests`, `StoreAndPermissionTests` |
| Embeddings + vector storage behind `IKnowledgeStore`; BM25 + cosine hybrid retrieval | `Retrieval/`, `Knowledge/` | retrieval benchmark |
| Grounded answers, validated citations (title, version, page range), refusal when unsupported | `Rag/` | `RetrievalAndRagTests`, `RefusalTests`, demo report |
| Role/scope permissions enforced in the store query | `Security/` | 9 permission tests |
| Lesson explanation, student Q&A, practice questions, hints, summaries, teacher lesson plan | `EducationalTask` + `PromptBuilder` | demo report §5 |
| Integration contracts for Student AI, Teacher Lesson Studio, School Assistant, Admin AI Management | `Contracts/` | interfaces only |

## Known limitations

1. **Source authorisation is unverified.** The only available curriculum file (Grade 9 Physics, semester 1, Jordan MoE / NCCD student book) was found in the user's Downloads folder and used locally for the pilot. Its licence is not confirmed, so it is stored as `Authorization = Unverified`; the production store setting (`requireAuthorized: true`) hides it. Semester 2 and the Activities & Experiments book are not available.
2. **PDF extraction remains heuristic.** The extractor now uses page regions, drawn table grids and glyph coordinates to preserve sampled Arabic columns, formulas, powers, fractions and table cells. The separate `Orbit.Ai.Ocr` adapter can propose text for scanned pages, but no OCR text enters knowledge without a matching source-and-text review token and a confidence check. The page without extractable text in this pilot book is visually blank. Equations embedded in figures and unusual PDF layouts still need human review before release.
3. **Faithfulness is measured with proxies** (keyword recall, citation presence, share of answer words found in the retrieved text), not human grading. Small models can still paraphrase wrongly. Review all outputs with a subject teacher before release.
4. **Thresholds** (`VectorThresholds`, `MinRelevance`) were calibrated on one book and ~30 labelled queries. Re-calibrate per subject/model with `bench`.
5. **Throughput.** CPU-only generation takes tens of seconds per answer; requests are serialised per Ollama endpoint. Classroom concurrency needs a GPU host or a smaller model.
6. **Scale.** The SQLite store does an exact in-process cosine scan, suitable for thousands of chunks, not a national library (`IKnowledgeStore` is the seam for SQL Server/pgvector).
7. **Not covered**: automatic approval of OCR, image/diagram understanding, math rendering, streaming UI, per-user conversation memory, quotas/usage persistence (contracts exist), content moderation beyond source grounding.
8. A look-alike NuGet package `UglyToad.PdfPig` (v1.7.0-custom-5, not by the PdfPig project) was briefly referenced during development and **removed**; the library uses the official package id `PdfPig` 0.1.10.
9. **Generated study material needs teacher review.** In the demo, `gemma3:4b` produced a hint that revealed its answer, practice answer keys with arithmetic errors and a lesson "plan" without the plan structure; `gemma4:12b` passed the task-shape checks after prompt tightening but still wrote a wrong unit in one check question. Treat all generated content as a draft until a teacher approves it; see [DEMO-RESULTS](docs/DEMO-RESULTS.md).
10. The grounding guard detects content that is not in the cited text; it cannot detect a wrong statement built from words that are in the text.
