# AI core integration — Step 6: zero-cost AI evaluation (AI-first phase, 2026-12-19)

**Scope, budget and data:**
- Builds on Step 5 (uncommitted, on top of `2ddc821`). Step 6 is also **uncommitted**.
- External budget: **$0**, enforced in code and configuration. No credits bought, no billing activated.
- **No textbook content was transmitted.** No hosted call has been made at all: no API keys exist on this machine yet.
- No gemma3:4b run.

**Kept unchanged:** the verifier, grounding, citation, scientific and educational rules; prompts; the approved templates; the Development database. No migration, no frontend change.

Evidence: `C:\Projects\ORBIT-Verification\ai-core-step6-20261219\`.

## 1. Free tiers today (read 2026-12-19 from the providers' own pages)

| | Google Gemini API (free tier) | Groq (free plan) | OpenRouter (`:free` models) |
|---|---|---|---|
| Free models (text) | `gemini-3.8-flash` ("our most intelligent Flash model"), `gemini-helium`, `gemini-4-hydrogen`, `gemini-3.6-flash`, plus lite models. Not free: `gemini-4-carbon`, `gemini-4-neon` | Production: `openai/gpt-oss-120b`, `openai/gpt-oss-20b`, `llama-3.3-70b-versatile`, `llama-3.1-8b-instant`. Preview: `qwen/qwen3.8-27b` | 29 free entries, e.g. `nvidia/nemotron-3-ultra-550b-a55b:free` (1M ctx), `z-ai/glm-5.3:free` (1M), `google/gemma-4-31b-it:free` (262K) |
| Free limits | Per project, live dashboard only (aistudio.google.com/rate-limit). Numbers for text models are not published on the page. RPD resets at midnight Pacific | Table (plan label ambiguous on the page): gpt-oss-120b 10 RPM / 100 RPD / 8K TPM / 200K TPD; qwen3.8-27b the same. Llama limits not stated | 20 requests/min; **50 requests/day** with < 10 credits ever purchased (1,000/day after buying 10 credits — **not done**) |
| Structured output | JSON schema: `responseMimeType: application/json` + `responseJsonSchema` (generateContent) | `response_format: json_schema`, **strict** on gpt-oss-120b/20b and qwen3.8-27b; others JSON-object mode only | `response_format: json_schema`, support varies per endpoint (unknown for the free models); `provider.require_parameters` forces a capable endpoint |
| Data use on the free tier | **Content used to improve Google products; human reviewers may read inputs and outputs.** Terms: "Do not submit sensitive, confidential, or personal information to the Unpaid Services." Paid tier: not used | **No retention by default**; logs only for troubleshooting or abuse, up to 30 days; **Zero Data Retention available to all customers** (Data Controls). Training: not stated on the pages read | Depends on the upstream provider. Account-level setting to exclude providers that train, separate for free models; ZDR filter per request. Whether free endpoints require allowing training: not stated |
| Other terms | Users 18+, professional or business use. In the EEA, Switzerland and the UK only paid services may be offered to users | Data stored in the US (GCP) | A negative balance gives 402, even for free models |
| Sources | aistudio.google.com/docs/{rate-limits, pricing, terms, thinking}, /api-reference/generate-content | console.groq.com/docs/{rate-limits, models, structured-outputs, your-data, openai} | openrouter.ai/docs/{api-reference/limits, features/privacy-and-logging, features/structured-outputs, api-reference/overview}, /models?max_price=0 |

**Caveats (marked "not stated" in the sources):**
- Groq's free-plan table label is ambiguous on the page.
- OpenRouter's machine-readable model list did not return usable pricing or parameter data, so structured-output support for each free model is unknown.
- Gemini publishes free rate limits for text models only in the signed-in dashboard.
- **All of this changes often: reconfirm on the day of the run.**

## 2. Selected models (strongest free candidates for Arabic and English)

No provider ranks its free models for Arabic, so the choice rests on what each provider calls its most capable free model, plus structured-output support. The evaluation itself decides.

| Order | Provider / model | Why | Structured output |
|---|---|---|---|
| 1 | Groq `openai/gpt-oss-120b` | Largest production free model on Groq; strict JSON schema; **best data terms of the three** (no retention by default, ZDR available) | strict JSON schema |
| 2 | Gemini `gemini-3.8-flash` (then `gemini-helium`) | Google's "most intelligent Flash", free; Google's models are strong multilingually; JSON schema | JSON schema |
| 3 | OpenRouter `z-ai/glm-5.3:free` (alternative `nvidia/nemotron-3-ultra-550b-a55b:free`) | Largest free models listed; 50 requests/day limits the run size | text contract (schema support unknown) |

Each model is overridable per run (`ORBIT_GROQ_MODEL`, `ORBIT_GEMINI_MODEL`, `ORBIT_OPENROUTER_MODEL`).

## 3. Privacy assessment: what this means for textbook data (decision needed)

- **Gemini free tier is not suitable for the textbook:**
  - Google uses free-tier content to improve its products, and human reviewers may read it.
  - Google's own terms say not to submit confidential material.
  - Licensed ministry textbook text should be treated as confidential unless the licence says otherwise.
- **Groq** has the most protective free terms: no retention by default, and ZDR can be switched on by the owner in Data Controls.
- **OpenRouter free** depends on the upstream provider. ORBIT sends `provider.data_collection = "deny"` by default. That field name comes from OpenRouter's routing preferences and **must be verified on the first call**: OpenRouter's docs state the training setting at account level. With "deny", a free model whose only providers train may become unavailable — which is the safe failure.
- **Until approved:** the evaluation uses ORBIT's **synthetic corpus** (original text written for this purpose, §5). `HostedTextbookTransmissionApproved` stays **false** in every real configuration.

## 4. What was implemented

| Change | Where |
|---|---|
| **Gemini adapter** (REST `generateContent`):<br>• request: system instruction, user/model turns, `maxOutputTokens`, `responseMimeType` + `responseJsonSchema` when the model enforces schemas, optional `thinkingConfig.thinkingLevel`;<br>• response: thought parts are never part of the answer; finish reasons normalized (STOP, MAX_TOKENS → truncated, SAFETY/RECITATION/BLOCKLIST/PROHIBITED_CONTENT/SPII → content filter); a blocked prompt becomes a content-filter stop with no text;<br>• usage from `usageMetadata`. | `Orbit.Ai/Providers/Hosted/GeminiChatProvider.cs` |
| **OpenAI-compatible adapter** (Groq, OpenRouter):<br>• request: `/chat/completions` with Bearer auth and strict `json_schema` when enabled;<br>• OpenRouter: `require_parameters` whenever a schema is sent, optional routing/data-policy preferences and attribution headers;<br>• response: `finish_reason` normalized, usage read. | `…/OpenAiCompatibleChatProvider.cs` |
| **Shared transport:**<br>• the request timeout covers retries;<br>• at most `MaxRetries` (≤ 3) retries, only for 429 (honours Retry-After, capped at 60 s) and 5xx/unreachable;<br>• 401/403 → Unauthorized, 404 → model not found, 402 → refused ("budget is zero"), other 4xx → bad response;<br>• timeout and cancellation kept apart;<br>• messages carry only the HTTP status and the provider's error code, never its free text, the prompt or the key;<br>• request spacing per provider for free-tier RPM;<br>• the health check makes no network call (it would spend free quota);<br>• schema keywords that strict modes reject (`minItems`, `maxItems`, `minimum`, `maximum`) are removed from what is *sent*. ORBIT re-checks those limits itself (`KeyedDocument.ToText`). | `…/HostedChatProvider.cs` |
| **Zero-cost guards:**<br>• `ExternalBudgetUsd = 0` (default); while it is 0, start-up refuses any hosted entry with `RequireFreeModel = false`;<br>• OpenRouter accepts only `:free` models (refused before any call);<br>• any response that reports a cost above zero stops with an error;<br>• Gemini/Groq billing cannot be detected from code, so use keys from projects or organizations with **no billing enabled**. | adapters, `AiOptions`, `AiServiceRegistration.cs` |
| **Keys outside source control:**<br>• options hold only `ApiKeySetting`, the NAME of a user secret or environment variable;<br>• start-up refuses a value that looks like a key instead of a name, a non-https or credential-bearing endpoint, or credential headers;<br>• the key is read on the server at call time and sent only in the provider's auth header (never in a URL, body, log or message); nothing reaches the browser. | `HostedProviderOptions`, validator |
| **Registration:** each `Orbit:Ai:Providers:Hosted:<name>` entry is a keyed provider. It is still unusable without `HostedAllowed`, and textbook passages still need `HostedTextbookTransmissionApproved` (Step 5 guard, unchanged). | `DependencyInjection.cs` |

## 5. Zero-cost evaluation harness (ready; not run — no keys)

The harness is `C:\Projects\ORBIT-Verification\ai-core-step6-20261219\FreeEvalHarness`, outside the repository.

- **Pipeline:** ORBIT's real, unchanged pipeline on an isolated LocalDB catalog. **Its only source is `corpus/synthetic-physics-ar.txt`**: original Arabic text written for this evaluation, covering the SI units and Newton's laws lessons, with formulas, units and worked numbers. The harness refuses to run if any other source exists in the catalog.
- **Retrieval:** local and lexical; embeddings are not sent anywhere.
- **Per provider with a key:**
  - 2 lessons × Arabic/English × 2 repetitions (Prepare);
  - 1 Create in each language;
  - 1 uncovered custom title.
  - That is 11 generations, about 15–30 calls, within each free daily limit.
- **Recorded:** every prompt and reply, status, refusal reasons, finish reason, tokens, time, structured or not, the accepted drafts, and the charge count (scripted ledger; no real credits).
- **Already verified:** a dry run (`DRYRUN=1`) prints the plan; with no key set it makes 0 calls.

**What the owner does to run it** (keys never pasted into chat or files):
1. Create free keys (no billing):
   - Groq console (free plan);
   - Google AI Studio (a project **without** billing);
   - OpenRouter (no credits bought). In OpenRouter privacy settings, exclude providers that train on data for free models.
2. In a PowerShell window, set `$env:ORBIT_GROQ_API_KEY`, `$env:ORBIT_GEMINI_API_KEY` and/or `$env:ORBIT_OPENROUTER_API_KEY` for that window only.
3. Run `dotnet C:\Projects\ORBIT-Verification\ai-core-step6-20261219\FreeEvalHarness\bin\out\FreeEvalHarness.dll providers=groq,gemini,openrouter`.

**Acceptance thresholds:** the stronger-model thresholds (`ai-evaluation/stronger-model-evaluation.config.json`) apply, with the $0 budget. Synthetic-corpus results prove generation, grounding and citation behaviour on ORBIT's contract. They do **not** replace the textbook evaluation, which needs approval.

## 6. Verification (deterministic and fake-HTTP only; no provider was called)

| Suite | Step 5 | Step 6 |
|---|---|---|
| Engine unit tests | 212 | **235 / 235** (+23 adapter tests: Gemini request shape and key only in the header; thought parts excluded; schema and thinking level; no schema when off; 4 finish reasons; blocked prompt; 6 error kinds with retry only for temporary ones and no leaked text or key; 429 retry after Retry-After then success; RESOURCE_EXHAUSTED code; malformed JSON; timeout; cancellation; missing key → 0 calls; request spacing; Groq Bearer + strict schema without unsupported keywords; OpenRouter `:free` only, `require_parameters` + data policy + attribution header; reported cost > 0 stops; 3 finish reasons; keyed registration still blocked without `HostedAllowed`) |
| AI integration checks (isolated LocalDB) | 779 / 0 | **788 / 0** (+9: free entry accepted but not selected; $0 budget forbids switching the free-model guard off; only an explicit budget allows paid; a pasted key refused where the setting name belongs; https without credentials; no credential headers; unknown kind refused; real web registration keeps the local default active; selecting the hosted entry without `HostedAllowed` stops the application) |
| Prepare contract / citation / template / localized checks | 69 / 6 / 24 / 52 | **69 / 6 / 24 / 52** |
| Release build `Orbit.Web` | 0 / 0 | **0 warnings, 0 errors** |
| Approved templates (SHA-256) | unchanged | **unchanged** (ar 796bb49c…, en 48598c58…, bilingual 8f5cb154…) |
| Free evaluation harness | — | builds; dry run prints the plan; **0 calls** without keys |

**Not verified:** any live call to Gemini, Groq or OpenRouter (no keys exist). The adapters match the published API references; the
first real call is the remaining proof.

## 7. Remaining blockers for real generation at $0

1. **API keys:** the owner must create free-tier keys (no billing) and set them as environment variables; nothing can run before that.
2. **Textbook data decision:** the Gemini free tier is unsuitable for licensed text. Groq (with ZDR) is the candidate to approve. OpenRouter needs the training opt-out confirmed.
3. **Quota:** OpenRouter allows 50 requests/day; the Gemini free limits are visible only in the dashboard. Runs must stay small, and the harness spaces calls.
4. **Reconfirm on the day:** model IDs, limits and terms change often; the harness lets each model be overridden.
5. **Unverified against live APIs:** field names follow the providers' published references (read today), and OpenRouter's `data_collection` preference is unconfirmed. The first live call is the real test; the adapters fail closed on anything unexpected.

## 8. Resume (2026-12-19): harness fix and status

**NullReferenceException (FreeEvalHarness/Program.cs, wrapping the chat provider), fixed:**
- Step 6 registers each hosted provider as a *keyed* `IChatModelProvider`, added after the active one.
- `s.Last(d => d.ServiceType == typeof(IChatModelProvider))` therefore picked the keyed Groq descriptor, whose `ImplementationFactory` is null (keyed descriptors use `KeyedImplementationFactory`).
- Fix: `!d.IsKeyedService`. The keyed entry stays registered so routing still reaches it.
- Harness only; no product code changed.

**Harness retrieval setup, corrected:**
- The harness had embeddings off, so English titles over the Arabic synthetic text depended on a query-translation call.
- It now ingests and retrieves with the same **local** `bge-m3` ORBIT uses. Nothing is embedded remotely.

**Offline smoke test:** dummy key, dead local endpoint `https://127.0.0.1:9`, so zero network egress.
- All 6 lesson generations retrieve passages and reach the Groq adapter. Each ends cleanly as `ProviderUnavailable` with 0 charges.
- The uncovered title is refused with `CustomNoSources` and 0 calls.

**Regression re-run (unchanged code):**
- engine 235/235; integration 788/0; Prepare contract 69/69; citation 6/6; lesson template 24/24;
- approved templates byte-identical.

**Live Groq evaluation: NOT RUN.** The Groq key exists only in the owner's own PowerShell window (it is not in this session's
environment or the user/machine environment), and keys are not to be pasted into chat or files. Step 6 therefore cannot be accepted yet.
