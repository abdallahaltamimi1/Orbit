# ORBIT AI integration — Phase 5.2.1 and 5.2.2

Status: **registered and stored, not exposed.** There are no AI controllers, pages, menu items or widgets yet, and the
master switch `Orbit:Ai:Enabled` is `false`. Later steps (5.2.3 onwards) build the visible features on top of this.

This note is written for the project owner. It explains what exists, how a request will travel through it, and which
files to read first.

## 1. What was built

| Step | What | Where |
|---|---|---|
| 5.2.1 | The AI engine (`Orbit.Ai`) is plugged into ASP.NET Core through dependency injection. | `Orbit.Web/Ai/AiServiceRegistration.cs`, one call in `Program.cs` |
| 5.2.1 | The signed-in user is translated into the engine's `AiPrincipal` (role + school). | `Orbit.Web/Ai/AiPrincipalResolver.cs` |
| 5.2.1 | A master switch, start-up validation of AI settings, and a fail-closed quota. | `AiFeatureGate`, `AiOptionsValidator`, `ClosedAiQuotaPolicy` |
| 5.2.2 | Documents (sources, versions, chunks) live in ORBIT's SQL Server database, schema `ai`. | `Orbit.Web/Data/AiStorageModels.cs`, `Orbit.Web/Ai/SqlServerKnowledgeStore.cs` |
| 5.2.2 | One additive migration creating five tables. | `Orbit.Web/Data/Migrations/*_Phase52AiStorage.cs` |
| 5.2.2 | A usage log that stores who/when/what kind, never the question or answer. | `Orbit.Web/Ai/SqlServerAiUsageLog.cs` |

## 2. Why it is built this way

* **One engine, many doors.** `Orbit.Ai` knows nothing about ORBIT's web app or database. The web app adapts to it
  (`Orbit.Web/Ai`), so the chatbot, student, teacher, school and admin surfaces will all share one engine.
* **Security lives in the data layer, not in prompts.** The store only returns chunks the caller may read, and the
  decision is made by the single `AccessPolicy` class. A student of school B can never receive text from school A, so that
  text can never reach a prompt. The database also refuses impossible data (a School source with no school, an
  "Authorized" source with no licence note, two active versions).
* **Fail closed.** Anything doubtful (unknown role, two roles, two schools, unapproved school) gives the user *less* access.
* **A resolver, not the planned `IAiPrincipalFactory`.** The engine's contract is synchronous and claims-only, but a
  student's school is not in the login cookie and needs a database lookup. The contract is left untouched (and unused for
  now); the host-side `IAiPrincipalResolver` is async. `INTEGRATION-PLAN.md` still names the factory.
* **Additive only.** The migration only creates new tables in a new schema. No existing table is changed.

## 3. Request lifecycle (what will happen once a feature uses this)

```
Browser (signed-in user)
  -> ASP.NET Core controller           checks AiFeatureGate (closed => 404) and the user's role
  -> IAiPrincipalResolver              role claim + school from the database  => AiPrincipal   (never from the form)
  -> IAiQuotaPolicy                    may this user ask now?                                    (closed until 5.2.8)
  -> RagService (Orbit.Ai)             validate -> retrieve -> generate -> check -> cite
       -> HybridRetriever              asks the store for readable chunks, ranks them
            -> SqlServerKnowledgeStore opens a short scope, gets OrbitIdentityContext, queries schema "ai",
                                        then AccessPolicy decides what the caller may see
       -> OllamaProvider               sends ONLY the question + permitted source text to the local model
  -> IAiUsageLog                       one row: user, school, task, status, model, time  (no text)
  <- answer with citations (source title, version, pages)
```

## 4. Files to study, in this order

1. `Orbit.Ai/docs/ARCHITECTURE.md` — the engine's design (read once).
2. `Orbit.Web/Ai/AiServiceRegistration.cs` — what is registered and why (start here for dependency injection).
3. `Orbit.Web/Ai/AiPrincipalResolver.cs` — how a login becomes an AI identity.
4. `Orbit.Ai/src/Orbit.Ai/Security/AccessPolicy.cs` — the permission rules, 40 lines.
5. `Orbit.Web/Data/AiStorageModels.cs` — the tables and their safety constraints.
6. `Orbit.Web/Ai/SqlServerKnowledgeStore.cs` — how documents are saved (one transaction) and read (permission first).
7. `tests/AiIntegrationChecks/` — what is proven, written as plain sentences.

## 5. Concepts and patterns used

| Concept | Where | Why |
|---|---|---|
| Dependency injection | `AddOrbitAiIntegration` | Classes receive what they need instead of creating it; easy to swap and test. |
| Interface / Dependency inversion | `IKnowledgeStore`, `IAiPrincipalResolver`, `IAiUsageLog`, `IAiQuotaPolicy` | The engine depends on small interfaces; SQL Server, SQLite or a fake can sit behind them. |
| Adapter | `SqlServerKnowledgeStore` | Translates the engine's types to ORBIT's tables and back. |
| Single source of truth | `AccessPolicy` | One definition of "who can read what" for every store. |
| Fail-closed defaults | `ClosedAiQuotaPolicy`, resolver, feature gate | A mistake denies access instead of granting it. |
| Options pattern + validation | `AiOptionsValidator` | A wrong setting stops start-up with a clear message. |
| Unit of work / transaction | `AddVersionAsync` | A new document version is stored completely or not at all. |
| Append-only audit | `AiUsageRecord` | History cannot be edited or deleted. |
| Scope per operation | store opens its own scope | A singleton cannot hold a per-request DbContext; each call gets a fresh one. |

## 6. Decisions that are still open (need the product owner)

1. **Source authorization.** Who authorizes curriculum PDFs, school uploads and teacher uploads, where is the licence
   note recorded, and may a *new version* of an authorized source inherit the authorization? (Today it inherits; only an
   explicit administrator action, built in 5.2.3, may change it.)
2. **Quotas.** Free/Pro limits per role (questions per day, teacher drafts per month). The subscription catalog has no AI
   feature yet. Until decided, every request is refused by `ClosedAiQuotaPolicy`.
3. **Users with several schools.** A teacher or student on two rosters gets no school (school-scoped sources are hidden).
   Should they choose an active school instead?
4. **SQL Server storage.** Embeddings are stored as `varbinary(max)` and compared in memory (fine for thousands of chunks
   per school). The native `vector` type or an external vector store is a later scale decision; the original PDFs are
   not stored here.
5. **Production capacity.** Ollama concurrency is 1 by default; classroom load needs a GPU host or a smaller model.
6. **Usage-log retention** and who may read it (admin screen arrives in 5.2.3).
