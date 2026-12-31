# ORBIT AI Core — recorded priorities (2026-12-18)

**Status:** documentation only. Nothing here was implemented in the commercial task that recorded it; no AI code,
model or configuration was changed. AI remains a core strategic component of ORBIT (Arabic/English educational
intelligence, curriculum and lesson understanding, a system-aware assistant, image and video generation,
configurable local and cloud providers, hardware/model upgrades without rebuilding the app). The next implementation
priority is integrating and extending the preserved `educational-ai-phase1` work
(`C:\Projects\ORBIT-wt\educational-ai-phase1`, backed up in `C:\Projects\ORBIT-backups\preservation-20261218`).

## P0 — AI ingestion worker is not gated by the AI feature switch

**Owner rule (2026-12-18):** when AI is disabled, queued ingestion jobs must **not execute AI model calls**. Safe
recovery and maintenance must remain possible. **Do not implement during commercial work — this is for the AI Core
work.**

**Finding (read-only investigation, 2026-12-18):**
- `AiIngestionWorker` (`Orbit.Web/Ai/Admin/AiIngestion.cs`) is registered whenever a database selector is configured
  (`Orbit:DevelopmentDatabase` or `Orbit:AreaMigrationTest:Database`, `Ai/AiServiceRegistration.cs`, ~line 99) — it is
  **independent of `Orbit:Ai:Enabled`**.
- At startup it runs `RecoverAsync` once: marks jobs left `Running` as Failed ("Interrupted"); re-queues `Queued` jobs
  whose stored upload exists (otherwise fails them "FileMissing"); deletes stored uploads of jobs that failed more than
  7 days ago (`AiIngestionFailure.RetryWindow`). This is intentional crash recovery and storage cleanup and must stay.
- `AiIngestionRunner.RunAsync` has **no AI-gate check**. New uploads are blocked at the gated admin endpoints, but a job
  already `Queued` with its file present is re-queued **and executed** at the next startup even if AI has since been
  disabled — that execution would call the embedding model. (Development held 0 queued jobs when checked, so nothing
  ran; the issue is latent.)
- Because registration depends on the two development selectors, a production host configured differently would not
  start the worker at all (deployment-configuration gap to settle with the production checklist).

**Required outcome for the AI Core task:**
1. Keep `RecoverAsync` (stale `Running` sweep, FileMissing handling, upload cleanup) available whether AI is on or off.
2. When `AiFeatureGate` is closed, do not dequeue jobs into `AiIngestionRunner` / the curriculum-extraction draft step;
   leave them `Queued` (resumable) — or park them with an explicit, retryable status — and never call a model.
3. When the gate opens, queued jobs resume without data loss.
4. Add a regression check: gate closed + a queued job with a stored file → no provider call, job state preserved.
5. Decide, with the production checklist, how the worker is registered outside the development selectors.

Related: `AGENTS.md` "AI integration rules" (every AI surface checks `AiFeatureGate` first and behaves as if it does not
exist while the gate is closed).
