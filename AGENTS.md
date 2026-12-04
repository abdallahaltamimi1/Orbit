# ORBIT-MVC shared development rules

## Workspace and ownership

- Authoritative repository: `C:\Projects\ORBIT`; application: `C:\Projects\ORBIT\ORBIT-MVC`.
- Shared integration branch: `orbit-mvp-integration`, created from approved baseline `b7d09a71558984b135f3e7b51dd5d245fade8257`.
- Codex and Claude may work across UI, backend, database, AI, security, and tests. There are no permanent tool-specific branches.
- Before each task, confirm branch, commit, clean Git status, task scope, and that no other agent is editing the same worktree. Sequential work starts from the latest approved integration commit. Parallel work uses separate temporary task branches and worktrees from that commit.
- Verify each task with focused checks and request approval before integrating it. Do not push, deploy, or merge without explicit approval.

## Product direction

- Follow `ORBIT_Master_Requirements.md` and the subsequent approved MVP decisions. Finish the existing ASP.NET Core MVC application; preserve working services, routes, data, authorization, subscriptions, and branding. Do not rebuild the backend or add a frontend framework solely for redesign.
- The MVP requires a server-side Ollama and RAG pilot for Jordanian Grade 9 Physics, source citations, student AI Learning, teacher AI Lesson Studio, and basic curriculum, source, and AI administration. The existing manual Lesson Planner remains distinct and functional.
- Educational meetings with external links and school announcements are required. Book Exchange permits new donations/exchanges only; preserve historical sale listings and require owner consent for conversion. Protect minors' contact information.
- Hide official exams, grades, grade-based reports, and attendance from MVP navigation while preserving their implementation and data. Keep Teacher Free/Pro and School Free/Pro plans, limits, and enforcement.
- Browser print-to-PDF is an interim MVP output. Assess Word and PowerPoint generation separately; they remain approved product requirements.
- Defer native video, AI video, model training, agents, advanced adaptive learning, smart timetable generation, automated curriculum extraction, advanced delegated RBAC, broad resource-library expansion, advanced analytics/support, online payments, new simulation editors, and new official grading or attendance work.

## Data and verification safety

- `ORBIT_Development` contains historical records and an approved 400-row demonstration fixture with 23 accounts. Never reset, reseed, overwrite, or treat it as disposable.
- Preserve the 33 applied migrations, 84 tables, exact database guards, role and tenant authorization, and subscription rules. Do not apply migrations or write to `ORBIT_Development` without explicit task-specific approval.
- Use an explicitly named isolated database for database-backed tests; verify server and catalog before any write. Do not silently fall back to `ORBIT_Development` or weaken the production guard.
- Keep account guides, passwords, local contact data, backups, and other secrets outside Git. Do not expose them in reports.
- Before release, verify the Release build, existing regressions, database integrity, localization, accessibility, responsive views, AI accuracy/citations/failures, and cross-school isolation. Report observed evidence and limitations.

## Approval gates

- Obtain approval for the unified design before implementation; for each focused integration; for migrations or live database changes; for the AI source/model/capacity choices; and for release. Preserve existing checkouts and Git history.

## Mandatory code quality: beginner-friendly development

ORBIT is both a real educational product and a learning project for its owner, who is developing his software engineering skills. These rules apply permanently to all developers and AI coding agents (Codex and Claude).

- Write clean, simple, readable and maintainable code.
- Prefer straightforward solutions over unnecessary complexity.
- Use meaningful variable, method, class and file names.
- Keep methods small and focused on a single responsibility.
- Add clear English comments explaining important business logic and why decisions were made.
- Avoid unnecessary abstractions, advanced syntax, nested conditions and overengineering.
- Prefer straightforward C# syntax: plain `if`/`foreach` and clear LINQ over clever one-liners, deep nesting or obscure language features.
- Apply OOP, SOLID and Design Patterns only where they provide genuine value, and name the pattern or principle in a comment where it is actually used (for example "Adapter: translates ORBIT's database shape into the AI engine's shape").
- Reuse existing services and components instead of duplicating code.
- Explain complex logic using simple examples when necessary.
- Document important architectural decisions and how components communicate.
- Never sacrifice security, performance, data integrity or correctness for simplicity.
- Do not perform unrelated refactoring of existing code during integration.

### Beginner-friendly explanation after each phase

After completing each phase or step, provide an explanation written for a beginner that covers:

1. What was implemented?
2. Why was it implemented this way?
3. Which files should the project owner study, and what is each file's responsibility?
4. How does the request flow from the frontend to the backend and database (the request lifecycle)?
5. Which programming concepts and design patterns were used, and why?

## AI integration rules (permanent)

- One shared AI engine (`ORBIT-MVC/Orbit.Ai`) serves every role and surface. Do not build separate engines per role, and do not reference Ollama, SQLite or EF Core from the engine.
- AI features stay disabled and unexposed (`Orbit:Ai:Enabled` is `false` by default) until their workflow is built and approved. Every AI page, menu entry or widget must check `AiFeatureGate` first and behave as if it does not exist while the gate is closed.
- The user's role and school come only from `IAiPrincipalResolver` (the authenticated identity), never from form fields, query strings or request bodies. Doubtful identity fails closed: less access, never more.
- Source permissions live in one place (`AccessPolicy`). Stores narrow queries for speed but must let `AccessPolicy` make the final decision. Unverified sources are never served.
- AI storage uses additive migrations only, in the `ai` schema. Never store prompts or answers in the usage log.
- Resource limits (concurrency, timeouts, prompt size, quotas) are enforced from the first step of any AI feature, not added at the end. Until real quotas exist, `ClosedAiQuotaPolicy` refuses every request.
- Do not download AI models or add textbook content without explicit approval. Keep credentials out of configuration and Git.
- Database-backed AI tests run only against an explicitly named isolated database and verify the server and catalog before writing (see `tests/AiIntegrationChecks`).

### AI product decisions (owner direction, applied from Step 5.2.3)

- Global curriculum and global knowledge sources are authorized by an ORBIT Admin. School administrators will manage and authorize their own school sources within granted permissions. Teachers manage private personal sources; publishing one into global knowledge needs admin authorization.
- Every new document version needs fresh authorization before AI can use it. A version is stored as pending and becomes active only when an authorized person approves it with a licence note.
- AI quotas are configurable by role, subscription and feature. Never invent final numerical limits; no rule means no access.
- Users who belong to several schools will later choose an active school validated by the backend. Until that exists, ambiguity fails closed (no school-scoped sources).
- The MVP keeps SQL Server for AI storage. Do not introduce another database technology without approval. Production hardware and capacity are release decisions.
