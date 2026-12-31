# ORBIT MVC readiness audit — 2026-12-13

This is a read-only synchronization and local readiness checkpoint for the next Codex or Claude session. It supersedes historical database counts in `AGENTS.md` and the top of `PROGRESS.md`; it does not change product decisions or grant approval for database writes, merges, or deployment.

## Repository

- Authoritative checkout: `C:\Projects\ORBIT`; remote: `https://github.com/abdallahaltamimi1/Orbit.git`.
- Branch `orbit-mvp-integration` was clean at `8c92bbea0ba0359ce8d09d14d58ba8ba11b05ed8` before this note. No conflicts or uncommitted work were present.
- `git fetch origin main --prune --no-tags` succeeded. `git ls-remote origin refs/heads/main`, `origin/main`, and HEAD all returned the same SHA. Ahead/behind was `0/0`; synchronization required no merge or reset.
- `git worktree list --porcelain` showed 37 existing worktrees. None was deleted or moved.

## Local readiness evidence

- `dotnet build ORBIT.sln -c Release --nologo`: exit 0, zero warnings and errors. The solution prints `Orbit.Ai` at `bin/Debug/net10.0` while `Orbit.Web` and `Orbit.IdentityCheck` print Release paths; check the project configuration before treating this as an all-Release artifact gate.
- The `https` launch profile started `Orbit.Web` in Development on `https://localhost:7042` and `http://localhost:5153`, selecting `ORBIT_Development`. Home and Login returned HTTP 200 over HTTPS; Home returned HTTP 200 over HTTP. The smoke-test process was then stopped.
- SQL Server `MSSQLSERVER` was running. Read-only SQL queries against `localhost` / `ORBIT_Development` found 50 applied migrations (latest `20261207194933_CurriculumExtractionAndCustomLessons`), 107 user tables, 103 users, 16 subject catalog rows, 5 curriculum nodes, 3 knowledge sources, 3 source versions, 157 chunks, and 0 curriculum extraction rows. There were 0 disabled or untrusted foreign keys, 0 queued/running ingestion jobs, and 0 scheduled announcements.
- Startup executes a recovery `UPDATE` for running ingestion jobs. There were no running jobs, and all four persisted jobs retained their historical December 5 finish times. No database change was observed during the smoke test. Future launch audits should check background queues before starting.
- Ollama answered HTTP 200 at `http://localhost:11434/api/tags`. Both configured models, `gemma3:4b` and `bge-m3`, were listed. Development AI is enabled; the default `appsettings.json` keeps it disabled.
- No migration, seed script, or test fixture was run for this audit. Startup issued a recovery `UPDATE` against running ingestion jobs, but no matching job existed and no changed row was observed. No feature code was changed, and nothing was pushed.

## Implemented and remaining

The integrated MVC app includes Identity and role landing pages, school management, channels, assignments, Book Exchange, announcements, meetings, the Aqua & Teal shared UI, and the admin/student/teacher/school AI surfaces. The latest curriculum work adds reviewed textbook extraction drafts and custom teacher lessons. The 2026-12-08 stability note in `docs/curriculum-extraction.md` records the broader isolated regression and accessibility results; those suites were **not rerun** in this audit.

Known remaining work: the official Word preparation template is not installed; `ORBIT_Development` has no published unit/lesson tree or curriculum extraction draft; real-model educational quality and citation relevance still need owner-approved source review; commercial quota enforcement remains deferred until before public launch; production logo storage, backups, model capacity, and release approval remain deployment gates. Historical counts of 33 or 48 migrations in older documents are not the current live state.

## Recommended next task

Plan a focused real-AI learning and lesson verification pass using the existing approved source and an isolated verification catalog. Record answer quality, citation correctness, and failure behavior, then decide whether the source content or retrieval needs correction. Keep `ORBIT_Development` unchanged until the owner explicitly authorizes a specific write. After that, complete the deferred quota and production readiness gates in the documented order.
