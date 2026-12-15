# ORBIT Repository — Full Git Audit (2026-12-15)

**Read-only audit.** Nothing was committed, merged, pushed, reset, stashed, or deleted while producing this
report, and no database was touched. `git fetch origin` was run (safe — only updates remote-tracking refs, no
local-branch or working-tree change) to get an accurate picture of what's actually on GitHub.

Scope: every local branch, every `git worktree`, every remote branch, stashes, and the uncommitted/untracked
state of every one of those worktrees' working directories — not just Phase 4.

## 0. Headline findings

1. **Almost nothing has ever reached GitHub.** `origin` has exactly two branches: `main` and
   `orbit-updated-2026-11-05`. Every other branch — **44 of them**, representing essentially the entire Phase
   3–5 and commercial-system history — exists only on this machine. If this disk were lost, that work would be
   gone. This is independent of any merge decision and worth fixing on its own (see §4).
2. **The authoritative checkout itself (`C:\Projects\ORBIT\ORBIT-MVC`, branch `orbit-mvp-integration`) has real,
   substantial uncommitted work sitting directly in it**: the Create Lesson "PresentationEngine" implementation
   (219 files) and four foundational commercial/monetization planning docs (the ones Phase 4 was built against).
   None of this is in any commit yet — it is as exposed to loss as the 44 unpushed branches.
3. Of the 4 branches with commits not yet in `orbit-mvp-integration`, **3 turn out to be already superseded** —
   the same features were later rebuilt and merged through a different, no-longer-existing branch, so merging
   these old ones would reintroduce stale code, not add anything. Only **one** (`codex/taskb-real-ai`) is
   genuinely new, active, unmerged work.
4. Two old worktrees (`school-grades-sections`, `school-subjects-phase2`) hold large amounts of **uncommitted**
   work that is *also* superseded by the same later redesign — not just their commits, their untracked/modified
   files too.
5. No stashes exist anywhere in the repository.
6. No migration-timestamp collisions exist anywhere. Phase 4's three migrations are the only pending ones in the
   whole tree; every other branch's migration files are either already identical to what's in
   `orbit-mvp-integration` or predate it with no unique schema change.

## 1. Full worktree inventory

39 worktrees exist (`git worktree list`). Grouped by what they actually need from you:

### Group A — Needs a decision before anything is committed or merged

| Worktree / branch | Feature | State | Merge status | Dependencies | Recommended action |
|---|---|---|---|---|---|
| `C:\Projects\ORBIT` / `orbit-mvp-integration` (main checkout) | Create Lesson "PresentationEngine" (slide-deck rendering, 219 files) + 4 monetization/business-rules planning docs | Uncommitted, actively being worked on (likely by a sibling Codex/AI session right now) | N/A — already on the integration branch, just not committed | The business-rules docs are what Phase 4 (`commercial-system-phase4`) was built against; Phase 4's own worktree has no copy of them | **Preserve. Do not touch other people's uncommitted work.** Owner should have the author commit this (it's their in-progress work, not something to commit on their behalf) before or alongside the Phase 4 merge, so the business-rules docs Phase 4 depends on actually land in history |
| `C:\Users\user\.codex\worktrees\orbit-taskb\Orbit` / `codex/taskb-real-ai` | Real-AI practice-key/citation verification for Student AI Learning ("TASK-B", phases 0–2) — new RAG "Source*Solver" files (conversion, significant figures, speed, work/power), PDF math/region preservation | 3 real commits ahead of `orbit-mvp-integration`, **plus 24 more uncommitted changed files on top** — actively in progress | Not merged; genuinely new, no overlap with anything already in `orbit-mvp-integration` | None found — touches only `Orbit.Ai`/`StudentLearning`, no DB migration, no shared file with Phase 4 or PresentationEngine | **Leave running. This is the "unfinished Phase 3 AI work" to preserve.** Do not stop, rebase, or merge it without whoever is driving it confirming they're done |
| `C:\Projects\ORBIT-wt\commercial-system-phase4` / `commercial-system-phase4` | Phase 4 commercial system (this session's work) | Complete, reviewed, 0 commits yet (58 uncommitted paths) | Not merged — by the owner's explicit instruction | Needs the main checkout's business-rules docs committed too (see row above) for full provenance | **Ready to merge once you approve** — see the two acceptance reports already delivered |

### Group B — Old branches whose commits are superseded (merging them would be a regression, not progress)

| Worktree / branch | What it contains | Why it's superseded |
|---|---|---|
| `C:\Users\user\Documents\...\phase5-registration` / `phase5-registration` | 2 commits: "Restore localized Phase 5 registration flows" + evidence doc — `SchoolLogoController`, `SchoolLogoStorage`, `RegistrationResource.*` | `SchoolLogoController.cs` and `RegistrationResource.resx` **already exist, differently, in current `orbit-mvp-integration`** (school-logo upload is already live in the current registration flow) |
| `C:\Projects\ORBIT-wt\phase5.2.9-real-ai-verification` / `phase5.2.9-real-ai-verification` | 1 commit, explicitly titled "...(Phase 5.2.9, **stopped early**)" — a `RealAiFixture` + real-AI eval script suite | `tests/RealAiFixture/Program.cs` **already exists, differently, in current `orbit-mvp-integration`** — a later, apparently-completed real-AI verification effort replaced this abandoned one |
| `C:\Projects\ORBIT-wt\learn-natural-planets` / `learn-natural-planets` | 1 commit, "Refine Learn satellite scene with natural planet colors" | Byte-for-byte **identical content already sits in `orbit-mvp-integration`**, committed under a different hash via a parallel branch. Truly zero unique content — not even a regression risk, just a dead duplicate ref |

### Group C — Old worktrees with substantial *uncommitted* work that the later, already-merged redesign supersedes

| Worktree / branch | Uncommitted content | Evidence of supersession |
|---|---|---|
| `C:\Projects\ORBIT-wt\school-grades-sections` / `school-grades-sections` | 22 paths: new `AcademicYearsController.ClassDetails.cs`, `GradeNames.cs`, `ClassPageModels.cs`, `_GradeCard/_GradeDetails/_GradeModals/_SectionChip/_SectionDetails/_SectionModals/_SectionStudent(s)/_ClassDialogs.cshtml`, screenshots | `orbit-mvp-integration` already has files with these **exact same names** (landed via commit `4ede3cc`, *"feat(school): redesign Grades & Sections and Subject Management"*, 2026-12-07 — one day after this worktree branched). Diffed several: 130–220 lines different from the merged version — a different, earlier draft of the same feature |
| `C:\Projects\ORBIT-wt\school-subjects-phase2` / `school-subjects-phase2` | 11 paths: `AcademicYearsController.Teaching.cs`, `TeachingModels.cs`/`TeachingModelConfiguration.cs`, a `SchoolSubjectMetadataAndCatalog` migration, `Subjects.cshtml` | Same commit `4ede3cc` already implements Subject Management. `Subjects.cshtml` is now byte-identical to the merged version (0 diff) — proof the view itself came from the same lineage — but the migration and `TeachingModels.cs` diverge (112–132 lines), confirming this is the earlier, now-replaced draft |

Both branches' own last **commit** (`61c95b087`, "Refine Learn satellite scene with natural planet colors") is itself already merged — it's only the *uncommitted* work sitting on top in each worktree that's stale.

### Group D — Minor stray uncommitted edits, very likely safe to discard

| Worktree / branch | Content | Why low-priority |
|---|---|---|
| `C:\Projects\ORBIT-wt\learn-monochrome-redesign` / `learn-monochrome-redesign` | 602 insertions / 249 deletions across `lessons.css`/`learning-orbit.js`/`lessons.js`/bundle — real, substantial edits relative to its own last commit | Based on a 2026-12-06 baseline; `lessons.css` alone has since drifted >1,400 lines from current `orbit-mvp-integration` via unrelated later redesigns (the satellite-scene work, etc.). High conflict risk, and it's unclear the "monochrome" direction is still wanted — **owner call, not an engineering one** |
| `...\phase711-verification` / `phase7.1.1-rehearsal-verification` | 38/26 lines across 8 files (`AdminUsers/Confirm.cshtml`, `Student/Dashboard.cshtml`, `OrbitAuthentication.cs`, `PublicationClock.cs`, `admin-mvc.css`, 3 test files) | Branch's own last commit is from 2026-12-03, now 114 commits behind and long since superseded; small, stale, almost certainly leftover from an old verification pass |
| `C:\Users\user\Desktop\MasterPiece` / `orbit-updated-2026-11-05` | Modified `ORBIT-Database/*` docs/diagrams + untracked Figma-plugin/login-preview experiments | **Not ORBIT-MVC application code at all** — a separate database-documentation project and unrelated UI experiments living in the old, non-authoritative Desktop location. Out of scope for the ORBIT-MVC merge decision; note only |

### Group E — Everything else (34 worktrees): fully merged, zero uncommitted changes, nothing to do

Every other worktree's branch is already an ancestor of `orbit-mvp-integration` (`ahead=0`) **and** has a
perfectly clean working tree (confirmed via `git status` on all of them): `admin-curriculum-textbook-ux`,
`audience-knowledge-access`, `design-system-aqua-teal`, `fix-role-dashboard-landing`,
`fix-student-dashboard-ai-entry`, `fix-teacher-studio-create-400`, `local-operational-readiness`,
`phase3-step1/2/3/4-admin/4-school-admin`, `phase4-essential-backend`, `phase5-ai-foundation`,
`phase5.2-ai-integration`, `phase5.2.3-admin-ai` (+ its `-remediation`/`-review` duplicates),
`phase5.2.4-school-ai`, `phase5.2.5-chatbot`, `phase5.2.6-student-ai-learning/-verification`,
`phase5.2.7-teacher-ai-studio`, `phase6-integration`, `phase6.1-release-gate`, `phase7.1.1-rehearsal-verification`
(the clean one — distinct from the stray-edits copy in Group D above, same branch checked out twice),
`phase7.1.2-accessibility-fixes`, `phase8.1-isolated-seeder`, `phase8.2-development-readiness`,
`phase8.3.1-collation-verification`, `codex/backup/*` (2 pre-migration safety snapshots), `main`,
`orbit-updated-2026-11-05`, `phase3-localization`, `phase3-phase4-integration`. These are historical markers
left over from how the integration branch was built, not independent work items. Safe to leave as-is; safe to
prune later if you want the worktree list shorter — not recommended to do that now, since this audit is
read-only and pruning is your call.

## 2. Remote/push status

```
origin/main
origin/orbit-updated-2026-11-05
```
That's the entire remote. `orbit-mvp-integration` itself — the actual integration branch everything merges
into — **has never been pushed**. Neither has any Phase 3/4/5 feature branch, the commercial system, or the
active `codex/taskb-real-ai` work. This is a standing risk independent of today's merge decision.

## 3. Migration dependency check

Only one worktree anywhere has EF Core migrations newer than `orbit-mvp-integration`'s current tip
(`20261213124517_TeacherStudioSectionAndDelivery`): Phase 4's own three
(`CommercialSystemFoundation` → `Phase4PaymentArchitecture` → `Phase4AuditActionColumnWidth`), already verified
clean (61/61 checks, `DBCC CHECKDB` clean) in the acceptance review. No other branch has a pending migration, and
no timestamp collisions exist anywhere in the tree. The one older migration that looked suspicious on inspection
(`20261206195213_SchoolSubjectMetadataAndCatalog`, sitting uncommitted in `school-subjects-phase2`) is not a
collision — it's a stale, different-content draft of a migration whose *name* was reused when the feature was
rebuilt and merged for real (§1, Group C).

## 4. Unified integration plan (your approval needed before any step runs)

Recommended order — each step is independent of the others except where noted, so they don't have to happen in
one sitting:

1. **Push `orbit-mvp-integration` and `main` to `origin` now**, as-is, before anything else changes. This alone
   fixes the single biggest risk in this audit (44 branches' worth of work existing only on this disk) and costs
   nothing — it's a strict backup, no merge semantics involved.
2. **Let the PresentationEngine/monetization-docs work in the main checkout get committed by whoever is driving
   it.** It's someone else's in-progress work sitting on the branch you're about to merge into — commit it (or
   confirm it's finished and commit it yourself) before step 3, so Phase 4's business-rules dependency is in
   history and nothing of that implementation is left exposed only on disk.
3. **Merge `commercial-system-phase4` into `orbit-mvp-integration`.** Zero file-level overlap with step 2's
   content (confirmed directly), already acceptance-reviewed, 61/61 checks passing. This is the task you asked me
   to hold until your approval — still held.
4. **Leave `codex/taskb-real-ai` alone and merge it on its own timeline**, whenever that task's own owner
   considers it done — unrelated files, no shared dependency with steps 2–3, no reason to gate it on Phase 4 or
   vice versa.
5. **Decide what to do with Group B/C's superseded branches and worktrees** (`phase5-registration`,
   `phase5.2.9-real-ai-verification`, `learn-natural-planets`, `school-grades-sections`,
   `school-subjects-phase2`) — recommend discarding (never merging) all five, since each would reintroduce an
   earlier, already-replaced version of a feature that's already correctly in `orbit-mvp-integration`. Removing
   their worktrees/branches is a separate, explicit decision from this audit — not done here.
6. **Decide on Group D** (`learn-monochrome-redesign`'s uncommitted CSS, the stray `phase711-verification` edits,
   the unrelated Desktop `ORBIT-Database`/Figma content) at your convenience — none of it blocks Phase 4 or
   anything else above.

Nothing in this plan has been executed. Steps 1–6 are all still waiting on your go-ahead, individually — a yes to
one is not a yes to the others.
