# AI core integration — Step 5: provider-independent AI architecture (AI-first phase, 2026-12-19)

**Baseline and state:**
- Baseline: `ai/core-integration` at `2ddc821` (Step 4, committed).
- Step 5 is **uncommitted** (no commit, merge or push without approval).

**Kept unchanged:**
- no frontend change, no commercial change, no migration, Development database untouched;
- approved Word templates byte-identical;
- the Create Lesson prompt and every engine prompt (prompt-regression hashes pass);
- Lesson Planner and Lesson Studio still separate.

**No model calls of any kind:**
- no gemma3:4b run;
- no paid or hosted API call, no API key used, no download;
- verified only with deterministic tests and simulated providers.

Companion files:
- `ai-evaluation/stronger-model-evaluation.config.json` (evaluation configuration);
- `CODEX-HANDOVER-AI-LESSON-FRONTEND-2026-12-18.md` (updated).

Evidence: `C:\Projects\ORBIT-Verification\ai-core-step5-20261219\`.

## 1. What was implemented

| # | Change | Where |
|---|---|---|
| 1 | **Configuration-driven provider selection.** The engine no longer hard-wires Ollama as the chat provider. `Orbit:Ai:Providers:Chat` names the default provider and `Orbit:Ai:Providers:Routes:<EducationalTask>` names per-task overrides. "ollama" is built in; any other provider is a keyed `IChatModelProvider` the host registers. An unknown name stops the application. With the defaults (`ollama`, no routes) the registered provider **is** the Ollama provider, with no wrapper: identical behaviour. | `Providers/ChatProviderSelection.cs`, `DependencyInjection.cs`, `Abstractions/AiOptions.cs` |
| 2 | **Routing by task.** `RoutingChatProvider` sends each request to the provider configured for its `ChatRequest.Purpose` (the educational task). It adds no behaviour of its own. | same |
| 3 | **Capability detection.** `ProviderCapabilities` covers local/hosted, structured output (none / JSON schema), streaming, token usage, truncation and document citations. It is declared by each provider through a default interface member, so existing providers and test fakes need no change. `IsLocalFor(purpose)` and `CapabilitiesFor(purpose)` answer per task. | `Abstractions/ChatModels.cs` |
| 4 | **Structured generation with text fallback.** `ChatRequest.Schema` (a JSON schema). When structured output is enabled (`Orbit:Ai:Providers:StructuredOutput`, **off by default**) and the provider for the task enforces schemas, Prepare Lesson is requested as JSON (10 fields as arrays of 1–3 strings, plus `evidence: [{source, fact}]`). `KeyedDocument.ToText` turns the JSON into **exactly** the keyed text a text provider writes. The same parser, verifier, educational rules, citation handling and charging order then run. JSON that cannot be read is refused, never repaired and never passed on raw; a regenerated single field stays text. Text-only providers are unaffected. | `Rag/KeyedDocument.cs`, `Rag/RagService.cs`, `TeacherStudioService.cs` |
| 5 | **Ollama structured output.** The schema is sent as Ollama's `format`; an invalid schema is refused before sending. Ollama declares JSON-schema support, streaming, token usage and truncation. | `Providers/Ollama/OllamaProvider.cs` |
| 6 | **Normalized completion.** `ChatResponse.Finish` is Stop / Length / ContentFilter / Unknown. `Truncated` stays the one flag every caller checks (Length implies it), and `ChatResponse.Structured` says whether the schema was enforced. Errors add `RateLimited` (→ ProviderUnavailable) and `Unauthorized` (→ Error, never retried, key never echoed) to the existing kinds. | `ChatModels.cs`, `RagService.cs` |
| 7 | **Privacy guards per task.** Private school material never reaches a non-local provider (existing rule, now judged for the provider of *that* task). **New:** textbook (curriculum) passages reach a non-local provider only when `Orbit:Ai:Providers:HostedTextbookTransmissionApproved` is true (**off**). Selecting any non-Ollama provider requires `HostedAllowed` (**off**); start-up validation enforces it. | `RagService.cs`, `ChatProviderSelection.cs`, `AiServiceRegistration.cs` |
| 8 | **Retrieval independent of the generation provider.** The engine read the embedding model name from the Ollama options in 5 places; it now reads it from the embedding provider. Embeddings stay local (`bge-m3`); evidence checking never depends on the chat provider. | `HybridRetriever.cs`, `IngestionService.cs`, `RagService*.cs` |

Not implemented, deliberately: the **hosted adapters** (OpenAI, Gemini, Anthropic). They are specified in §3. Writing them now would add vendor SDK packages and code paths that cannot be exercised without keys. For Anthropic, the adapter must be built on the official Anthropic C# SDK, with names taken from its documentation rather than guessed. They are the next step once a hosted evaluation is approved.

## 2. Architecture (Step 5)

```mermaid
flowchart LR
  subgraph Web["Orbit.Web (Lesson Planner = Prepare · Lesson Studio = Create)"]
    TS["TeacherStudioService<br/>validation · page hint · retries"] --> ASK["AskAsync<br/>quota check → engine → language → completeness → quality → usage confirmation"]
    ASK --> SAVE["parse · stable citations · source re-check · save draft"]
  end
  subgraph Engine["Orbit.Ai engine (provider-independent)"]
    RAG["RagService"] --> RET["HybridRetriever<br/>lexical + local bge-m3"]
    RAG --> GUARD{"privacy guards<br/>per task"}
    GUARD -->|allowed| SEL["IChatModelProvider<br/>(selected by configuration)"]
    SEL --> KD["KeyedDocument.ToText<br/>(only when JSON was enforced)"]
    KD --> VER["LessonVerifier<br/>symbols · evidence · claims"]
  end
  ASK --> RAG
  subgraph Providers["Providers (Orbit:Ai:Providers)"]
    OLL["OllamaProvider<br/>local · JSON schema"]
    ROUTE["RoutingChatProvider<br/>by EducationalTask"]
    HOST["hosted adapters (designed):<br/>Anthropic · OpenAI · Gemini<br/>IsLocal = false"]
  end
  SEL -.default.-> OLL
  SEL -.routes configured.-> ROUTE
  ROUTE -.-> OLL
  ROUTE -.needs HostedAllowed + approval.-> HOST
  RET --> EMB["IEmbeddingProvider<br/>local only"]
```

What stays provider-independent:
- retrieval, passage selection and page hints;
- the prompt (sources as data);
- the verifier and the parser;
- the educational rules, citations, exports and charging order.

What a provider owns:
- transport, authentication, timeouts and transient retries;
- mapping finish reasons, token usage and errors to the neutral types;
- declaring its capabilities.

## 3. Provider capability matrix

The Ollama row is implemented and tested. The hosted rows are a **design reference**. They come from vendor documentation as known at design time and **must be reconfirmed against the current documentation** when each adapter is written. Nothing below has been called.

| Capability | Ollama (local, implemented) | Anthropic (designed) | OpenAI (designed) | Gemini (designed) |
|---|---|---|---|---|
| Data stays on ORBIT's infrastructure | yes (`IsLocal = true`) | no | no | no |
| Structured output | JSON schema via `format` (Ollama ≥ 0.5) | JSON schema via `output_config.format` | JSON schema (strict) response format | JSON response with a response schema |
| Text-only fallback | yes | yes | yes | yes |
| Truncation signal | `done_reason = "length"` | `stop_reason = "max_tokens"` | `finish_reason = "length"` | finish reason `MAX_TOKENS` |
| Safety stop | — | `stop_reason = "refusal"` → ContentFilter | `content_filter` → ContentFilter | `SAFETY` → ContentFilter |
| Token usage | prompt/eval counts | input/output tokens | prompt/completion tokens | usage metadata |
| Verbatim citations of supplied documents | no | yes (document citations). **Cannot be combined with structured output in one request**, so choose per task | not equivalent for inline documents (verify) | not equivalent for inline documents (verify) |
| Streaming | yes | yes | yes | yes |
| Authentication | none (loopback) | API key or Console sign-in, server-side only | API key, server-side only | API key, server-side only |
| Client | built-in HTTP | **official Anthropic C# SDK** | official SDK (to choose) | official SDK (to choose) |
| Error mapping | done | 401/403 → Unauthorized, 429 → RateLimited (retry with backoff, capped), 5xx/overloaded → Unavailable, 4xx → BadResponse | same | same |

**Adapter contract (each hosted adapter, about one file):**
- implement `IChatModelProvider` with `IsLocal = false` and its `Capabilities`;
- map `ChatRequest` (messages, max tokens, timeout, `Schema`) to the vendor request;
- map the response to `ChatResponse` (`Text`, token counts, `Truncated`/`Finish`, `Structured`);
- map exceptions to `AiProviderException` kinds with no key and no prompt text in messages;
- at most 2 retries for RateLimited/Unavailable, honouring the provider's retry-after, inside the request timeout;
- register as `AddKeyedSingleton<IChatModelProvider>("anthropic", …)`;
- unit-test with a fake HTTP handler (request shape, auth header present but never logged, finish and usage mapping, every error kind, timeout, cancellation).

## 4. Evidence and grounding (review)

- **Passage selection** is unchanged and provider-independent:
  - hybrid lexical + local `bge-m3` retrieval;
  - the lesson's printed pages preferred (`PageHint`);
  - one curriculum edition per answer;
  - permission filtering before ranking.
- **Citation identifiers:**
  - The engine numbers passages S1..Sn per request; the draft re-numbers them into stable markers (Step 2).
  - In structured output the model gives an integer `source`. The converter writes it as `[Sn]`, any marker typed inside a fact is removed, and source numbers outside 1–50 are refused. The verifier then checks the range against the real passages, exactly as for text.
  - A field point that starts with a field label ("Evidence: …") is refused, so JSON cannot inject a field.
- **Reliability improvements without weakening accuracy:**
  - Structured output removes format failures, which were 3 of 24 Step 3 attempts.
  - Providers with document citations can return verbatim cited spans. That attacks the dominant real failure (15 of 24 attempts were mis-cited or mis-quoted evidence).
  - Every fact is still verified against its passage.
  - Re-attributing a verbatim quote to the one passage that contains it is still an **owner decision** (Step 4 §5); it is not implemented.
- **Arabic and English:**
  - the same keyed contract and schema in both languages, with field labels as stable English keys;
  - field text in the request language;
  - evidence copied in the source's language;
  - cross-language claims translated in batches of 12 lines (Step 4).

## 5. Generation lifecycle (assessment and design, not implemented)

**Today:**
- Generate, regenerate and "continue as preparation" run **inside the HTTP POST**: Prepare took a median of 226 s on CPU and Create about 585 s (Step 3).
- A browser or proxy timeout, or a double submit, can lose the draft or start a second generation.
- Cancellation is only the request's own token.

**Simplest reliable implementation (recommended, in two stages):**

1. **Stage A — no schema change.**
   - The POST validates the input and the access, then enqueues the job in an **in-process job registry** (the pattern `ChatConversationStore`/`AiIngestionQueue` already use), and redirects to a status page.
   - A hosted worker runs the job with a whole-job deadline (configurable, e.g. 12 min) and the provider's per-call timeout. At most `MaxConcurrentRequests` jobs run at once, and each teacher has **one active job**.
   - The status page polls `GET …/jobs/{id}` every 3–5 s. Progress steps: Queued → Retrieving → Writing (attempt n of 2) → Checking → Saving → Done/Failed.
   - Cancel sets the job's `CancellationTokenSource`. Cancelling before the save leaves nothing saved and nothing confirmed.
   - **Duplicates:** the form carries a `RequestId`. The same teacher and `RequestId` returns the existing job; a second submit while a job runs returns that job.
   - **Retries:** the existing one content retry (unreadable/quality/incomplete). The worker adds at most 1 retry for transient provider errors (Unavailable/RateLimited) with backoff. No retry after Timeout, because the CPU was already saturated.
   - **Limitation:** jobs are lost on restart (the page then says "interrupted, try again"; nothing was saved or charged).
2. **Stage B — durable jobs** (needs an AI-schema migration, on approval). A `TeacherGenerationJobs` table:
   - columns: Id = RequestId, TeacherUserId, Workflow, InputJson, Status, Step, Attempt, DraftId, ErrorCode, CreatedAt, StartedAt, HeartbeatAt, FinishedAt;
   - a unique (TeacherUserId, RequestId) constraint;
   - a heartbeat; on start-up, Running jobs with a stale heartbeat become Failed (Interrupted) and are never silently re-run.

**Not needed:** SignalR or WebSockets (polling is enough at this scale), or an external queue (one server).

## 6. Security and privacy

- **API keys:**
  - Never in source control or `appsettings*.json`. They come from .NET user secrets in development and environment variables or the host's secret store in deployment, read only by the server-side adapter.
  - The options classes hold **no** key fields, so a key cannot be bound or serialized by accident.
  - A key is never sent to the browser, logged, or included in an exception message. Admin pages show provider names and models only.
  - When the first adapter is added, a test must fail if any `appsettings*.json` contains a key-like setting under `Orbit:Ai`.
- **Switches:** `HostedAllowed` and `HostedTextbookTransmissionApproved` are both **false**. Production AI is still disabled (`Orbit:Ai:Enabled` false by default, unchanged).
- **What would be transmitted to a hosted provider, after approval only:**
  - the system prompt: ORBIT's rules, subject, grade and task text, no personal data;
  - up to `TopK` (5) retrieved **curriculum** passages, at most `MaxContextChars` (5,500) characters in total, each with source title, page range and S-number;
  - the teacher's lesson title, duration, strategy and optional wish (up to 2,000 characters);
  - for cross-language checks, the model's own answer lines.
- **Never transmitted:**
  - private school material (refused, whatever the approvals say);
  - student data, names or attendance;
  - the teacher's name (it is added only at export, locally);
  - draft history, credits and account identifiers. The principal stays in ORBIT; only the task text is sent.
- **Retention:** a data-processing and retention decision per vendor is part of the approval (zero-retention options differ by vendor and model).

## 7. Verification (Step 5 code)

| Suite | Step 4 (`2ddc821`) | Step 5 |
|---|---|---|
| Engine unit tests | 181 | **212 / 212** (+31: selection, unknown/hosted names, routing and per-task privacy, Ollama schema/`format`, finish reasons, invalid schema, schema shape, JSON → keyed text, 10 malformed-JSON cases, structured = text verdict, structured cannot pass an unsupported fact, malformed/cut-off JSON refused, switch off / text-only stays text, textbook guard, private-material guard, 6 error normalizations) |
| Prompt regression (inside engine tests) | pass | **pass** (no prompt changed) |
| AI integration checks (scripted + simulated providers, isolated LocalDB) | 767 / 0 | **779 / 0** (+12 `AiCoreStep5Checks`) |
| Prepare contract checks | 69 / 69 | **69 / 69** |
| Citation / template / localized checks | 6 / 24 / 52 | **6 / 24 / 52** |
| Release build `Orbit.Web` | 0 / 0 | **0 warnings, 0 errors** |

One existing test was changed on purpose. `Private_material_is_never_sent_to_a_non_local_provider` asserted that curriculum text may go to any external provider; under the new rule it is refused until approval, and accepted with it.

### 7.1 What the 12 new integration checks prove (real Prepare flow, simulated providers)

- **en and ar:** a schema-enforcing provider is asked for JSON once; the preparation is accepted and charged once. The JSON answer is
  saved with **exactly** the same fields, markers and sources as the same answer given as text.
- **Malformed or cut-off JSON:** refused (`Error`), nothing saved, never charged.
- **Unsupported quantity:** structured output cannot carry one past the claim check (`NoRelevantSources`).
- **Hosted provider:** receives no textbook passage without approval (`Rejected`, 0 provider calls, 0 charged).
- **Start-up validation:**
  - the defaults are valid;
  - a hosted provider without `HostedAllowed` stops start-up;
  - the switch alone is accepted;
  - an unknown task route or a malformed name is refused.

Approved templates are byte-identical (ar 796bb49c…, en 48598c58…, bilingual 8f5cb154…). Logs: `ai-core-step5-20261219\logs\`.

**Scripted and simulated only:** these results prove ORBIT's provider plumbing, validation and charging order. They prove **nothing**
about any real model's output quality, and no hosted provider was called.

## 8. Remaining AI blockers

1. **Model quality (main blocker, unchanged):** gemma3:4b produced 0 accepted lessons. The stronger-model evaluation needs approvals: data/licensing, key, spend cap, run.
2. **Hosted adapters not written:** they need the owner's choice of vendor(s), the official SDK packages, and tests with a fake HTTP handler. They are designed (§3).
3. **Generation still runs in the web request:** the lifecycle design (§5) needs approval. Stage A has no schema change; Stage B needs an AI-schema migration.
4. **Structured output untested on a real model:** on by switch only. Ollama's `format` with gemma3:4b was not run (no gemma runs allowed). Hosted structured output arrives with the adapters.
5. **Document-citation mode** (provider-returned cited spans) is not designed into `ChatRequest` yet. It conflicts with structured output on Anthropic, so it is a per-task choice to make with evaluation data.
6. **Entailment gap** (Step 4): contradictions and paraphrase equivalence cannot be decided deterministically.
7. Deferred by the owner, not AI work now: credit charging integrity, and Linux export.
