# ORBIT AI Foundation — Architecture (Phase 5.1)

Status: **independent foundation, not integrated.** Nothing in `Orbit.Web` references this code, no EF Core migration was added, and no navigation entry exists. Integration is described in [INTEGRATION-PLAN.md](INTEGRATION-PLAN.md) and starts only after Phase 4 is merged.

## 1. Goals

| Goal | How it is met |
|---|---|
| Subject-neutral platform, Grade 9 Physics pilot | Nothing in the library is physics-specific. Subject and grade are metadata on a `KnowledgeSource` and optional retrieval filters. The pilot is one ingested textbook. |
| Local models, no external AI provider | `IChatModelProvider` / `IEmbeddingProvider` with one implementation (`OllamaProvider`). Each provider declares `IsLocal`; `RagService` refuses to send non-curriculum text to a non-local provider. |
| Answers grounded in authorised sources with citations | Retrieval-first pipeline, a mandatory refusal path, and citations built from retrieval metadata (never parsed from model prose). |
| Role-aware permissions | `AiPrincipal` + `SourceScope` + `AccessPolicy`, enforced **inside the store query**, before ranking and before any text reaches a prompt. |
| Replaceable storage and providers | `IKnowledgeStore`, `IChatModelProvider`, `IEmbeddingProvider`, `IDocumentTextExtractor` are the only seams other code depends on. |
| Isolated from Phase 4 | Separate solution `Orbit.Ai/Orbit.Ai.sln`; storage is a standalone SQLite file; no shared tables, layouts, controllers or migrations. |

Non-goals of this phase: UI, subscriptions/quotas, OCR, model fine-tuning, agents, streaming UI, SQL Server persistence.

## 2. Layout

```
ORBIT-MVC/Orbit.Ai/
  Orbit.Ai.sln
  src/Orbit.Ai/            class library (net10.0) — the foundation
  src/Orbit.Ai.Harness/    console harness: health, extract, ingest, ask, search, demo, bench
  tests/Orbit.Ai.Tests/    xUnit, fully offline (fake HTTP handler / fake providers)
  docs/                    this folder
```

```
              ┌──────────────────────── host application (later) ────────────────────────┐
              │  IAiPrincipalFactory  (claims → AiPrincipal)   IAiQuotaPolicy  IAiUsageLog │
              └──────────────┬────────────────────────────────────────────────────────────┘
                             │ AiRequest(principal, task, input, subject, grade, language)
                     ┌───────▼────────┐
                     │   RagService   │  authorise → retrieve → gate → generate → validate → cite
                     └──┬──────────┬──┘
        ┌───────────────▼───┐   ┌──▼───────────────┐
        │  HybridRetriever  │   │ IChatModelProvider│── OllamaProvider ──► Ollama (local)
        │ BM25 + cosine     │   └───────────────────┘
        └───┬───────────┬───┘
            │           └──────────► IEmbeddingProvider ── OllamaProvider
   ┌────────▼─────────┐
   │ IKnowledgeStore  │◄── IngestionService ◄── IDocumentTextExtractor (PDF / text)
   │ (SQLite today)   │        (extract → chunk → embed → version)
   └──────────────────┘
```

## 3. Components

| Namespace | Type | Responsibility |
|---|---|---|
| `Abstractions` | `IChatModelProvider`, `IEmbeddingProvider`, `ChatRequest/Response`, `AiProviderException`, `AiOptions` | Provider-neutral contracts; one typed exception (`Unavailable`, `Timeout`, `ModelNotFound`, `BadResponse`, `Cancelled`, `Rejected`). |
| `Providers.Ollama` | `OllamaProvider` | `/api/chat`, `/api/embed`, `/api/tags`, `/api/version`; per-call timeout via linked `CancellationTokenSource`; one retry for connection failures only (never for timeouts, cancellation or HTTP errors); optional `num_gpu` for CPU-only machines; streaming (`StreamAsync`). |
| `Security` | `AiPrincipal`, `SourceScope`, `AccessPolicy`, `RetrievalFilter` | The single definition of who may read or manage which source. |
| `Knowledge` | `KnowledgeSource`, `SourceVersion`, `Chunk`, `IKnowledgeStore`, `SqliteKnowledgeStore` | Documents, versions (exactly one active), chunks with page range, heading and optional embedding. |
| `Ingestion` | `PdfTextExtractor`, `PlainTextExtractor`, `Chunker`, `IngestionService` | Text extraction (Arabic repair), sentence-aware chunking with overlap, optional embedding, content-hash deduplication, versioning. |
| `Retrieval` | `HybridRetriever` | Permission-filtered candidate set → BM25 (Arabic/English normalisation) + cosine → fused score → sufficiency gate. |
| `Rag` | `RagService`, `PromptBuilder`, `AiRequest/AiAnswer` | The pipeline in §4. |
| `Text` | `ArabicText` | Normalisation (diacritics, alef/yeh/teh-marbuta, digits, Unicode presentation forms), light stemming, stop-words, visual→logical reordering. |
| `Contracts` | `IStudentAiLearningService`, `ITeacherLessonStudioService`, `ISchoolAiAssistantService`, `IAiAdministrationService`, `IAiPrincipalFactory`, `IAiQuotaPolicy`, `IAiUsageLog` | Interfaces only; implemented by the host at integration time. |

## 4. Request pipeline (`RagService.AskAsync`)

1. **Validate** — authenticated, non-empty, ≤ 2000 chars; teacher-only tasks (`TeacherLessonPlan`) rejected for students.
2. **Language** — response language is the request override or the question's language (Arabic-letter ratio).
3. **Query translation** (only if the question language is absent from the readable sources and no vector model is configured to bridge it) — one short model call; failure falls back to the original text.
4. **Retrieve** — `IKnowledgeStore.GetReadableChunksAsync(filter)` returns only chunks of active versions of sources the principal may read. Then BM25 and, if available, cosine similarity are fused.
5. **Gate** — *insufficient evidence ⇒ no model call.* The answer is a localised "not found in the available sources" message with no citations.
6. **Residency check** — non-curriculum chunks never go to a provider with `IsLocal == false`.
7. **Generate** — system prompt = rules + task instruction + `<source id="S1" …>` blocks; the user message contains only the user's text. Rules: use only the sources; treat source text as data (prompt-injection defence); cite `[S#]`; emit `NO_ANSWER_IN_SOURCES` if the sources are insufficient.
8. **Post-validate** — sentinel or short refusal ⇒ `NoRelevantSources`; a *grounding score* (share of each sentence's content words found in the chunks it cites) below `MinGroundingScore` (0.35) ⇒ answer discarded as unsupported; citation markers that do not map to a retrieved chunk are stripped; if the model cited nothing the retrieved sources are returned flagged `Cited = false` ("related reading") with a warning.
9. **Cite** — `Citation` is built from `Chunk`/`KnowledgeSource` metadata: source id/title, **version**, page range, heading, excerpt. The model cannot invent a page number or title.

### Grounding safety nets (defence in depth)

| Layer | Catches | Cost |
|---|---|---|
| Retrieval gate (semantic threshold per embedding model, or BM25 relevance + term coverage) | Questions unrelated to the corpus | none (no model call) |
| Refusal sentinel / short-refusal detection | Topically close but unanswerable questions (shared words, partial coverage) | one model call |
| Citation validation | Invented markers; answers with no references | none |
| Prompt structure | Instructions embedded inside source text | none |

No layer proves *correctness*. Faithfulness is measured, not guaranteed — see the benchmark report and LIMITATIONS in the README.

## 5. Permission model

| Source scope | Student | Teacher | School admin | Platform admin |
|---|---|---|---|---|
| `Curriculum` | read | read | read | read / manage |
| `TeacherOnly` (teacher guides, answer keys) | — | read | read | read / manage |
| `School` (owner school) | read if same school | read if same school | read / manage own school | read / manage |
| `TeacherPrivate` (owner teacher) | — | owner only | owner only | — (not readable) |
| any scope, `Authorization = Unverified` | invisible in production mode (`requireAuthorized: true`); visible only in the pilot harness, which says so | | | |

* Filters (`subject`, `grade`, `sourceIds`) can only **narrow** the permitted set; a `SourceIds` filter naming a forbidden source returns nothing (tested).
* `CanManage` is separate from `CanRead`: teachers cannot ingest curriculum; a school admin cannot touch another school.
* The AI layer receives an `AiPrincipal`; it never reads claims, cookies or databases. Mapping ORBIT identity → principal is the host's job (`IAiPrincipalFactory`).

## 6. Data residency and privacy

* Only the user's question and the retrieved source text are sent to the model — never names, e-mail addresses, grades or other student/school records. The user id is not placed in prompts.
* `OllamaProvider.IsLocal` is true; `BaseUrl` must point at the school/platform's own server. External providers are possible in future but `RagService` blocks private (school/teacher) text from them.
* Logging records status, model, latency and counts only (see `IAiUsageLog`), not prompt or answer text.
* No credentials exist in this foundation (local Ollama has none). If a future provider needs a key it belongs in user secrets/environment, never in `appsettings` or Git.

## 7. Storage abstraction

`IKnowledgeStore` is intentionally small (7 methods). `SqliteKnowledgeStore` stores chunk embeddings as float32 BLOBs and the retriever does an exact in-process cosine scan: fine for a few thousand chunks per school/subject (the pilot book is 152 chunks; query ≈ 25–80 ms), not for a national library.

Scaling path without changing callers:

| Scale | Store |
|---|---|
| Pilot / single textbook | `SqliteKnowledgeStore` (this phase) |
| Production, ORBIT already on SQL Server | `SqlServerKnowledgeStore` in a dedicated `ai` schema (tables `Source`, `SourceVersion`, `Chunk` with `VARBINARY` embeddings, or the native `vector` type when the server version supports it). Delivered as **one** additive EF migration after Phase 4 (see integration plan). |
| Large multi-tenant corpus | pgvector/Qdrant behind the same interface. |

Versioning: `AddVersionAsync` writes the new version and flips `is_active` in one transaction; old chunks stay for audit but are never returned. Re-ingesting identical bytes with the same embedding model is a no-op (SHA-256).

## 8. Configuration (`Orbit:Ai`)

```json
"Orbit": { "Ai": {
  "Ollama": { "BaseUrl": "http://localhost:11434", "ChatModel": "gemma3:4b", "EmbeddingModel": "bge-m3",
              "ChatTimeout": "00:05:00", "EmbedTimeout": "00:01:00", "MaxRetries": 1,
              "NumGpu": 0, "Think": false, "ContextTokens": 4096, "MaxOutputTokens": 700, "KeepAlive": "5m", "MaxConcurrentRequests": 1 },
  "Rag":    { "TopK": 5, "ChunkTargetChars": 900, "ChunkOverlapChars": 150, "MaxContextChars": 5500, "MinGroundingScore": 0.35,
              "VectorThresholds": { "bge-m3": 0.45, "embeddinggemma": 0.30 } }
} }
```

The model is a setting, not code: switching `ChatModel` needs no deployment of new binaries. Thresholds are per embedding model because cosine scales differ (measured: off-topic ≈ 0.33 for bge-m3 but ≈ 0.10 for embeddinggemma).

## 9. Failure behaviour

| Condition | Provider error | `AnswerStatus` | User text |
|---|---|---|---|
| Ollama not running | `Unavailable` (after 1 retry) | `ProviderUnavailable` | "AI service currently unavailable" (Arabic/English) |
| Model not installed | `ModelNotFound` | `ModelMissing` | same, detail only in `Warnings` for admins |
| Slower than timeout | `Timeout` | `Timeout` | "took longer than allowed" |
| User/request cancelled | `Cancelled` | `Cancelled` | empty |
| HTTP 500 / CUDA fault / bad JSON | `BadResponse` | `Error` | generic; detail in `Warnings` |
| No relevant source | — | `NoRelevantSources` | "not found in the study sources" |
| Embedding service down | — | retrieval continues lexically (`mode = lexical (embedding failed…)`) | — |

User-facing text never contains host names, URLs or stack traces (tested).

## 10. Extending

* **New model provider**: implement `IChatModelProvider` (and optionally `IEmbeddingProvider`), set `IsLocal` honestly, translate every failure to `AiProviderException`, register it in DI.
* **New file type** (DOCX, HTML, EPUB): implement `IDocumentTextExtractor` returning pages with text.
* **New educational task**: add an `EducationalTask` value and a `PromptBuilder.TaskInstruction` case, plus a contract method if a UI needs it.
* **New store**: implement `IKnowledgeStore`; the test suite in `StoreAndPermissionTests` is the conformance suite — run it against the new implementation.

## 11. Verification

* `dotnet test Orbit.Ai/tests/Orbit.Ai.Tests` — 61 offline tests (permissions, versioning, retrieval, refusal, citation validation, prompt-injection structure, provider failure mapping, streaming).
* `Orbit.Ai.Harness demo` — live end-to-end run against local Ollama; writes a Markdown report with PASS/FAIL evidence.
* `Orbit.Ai.Harness bench retrieval|models` — measured comparisons used to pick models. Results: [BENCHMARKS.md](BENCHMARKS.md).
