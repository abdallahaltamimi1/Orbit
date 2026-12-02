# ORBIT-MVC Phase 3 — Role Content Restoration and Localization

Branch `phase3-localization` (worktree `MasterPiece-phase3`), baseline `f69373c`. Eight commits, `7333c18` … `81537b4`. Nothing pushed or merged.
Scope stayed inside Phase 3: Login, Pricing, Jobs and Registration were not touched, and `ORBIT_Development` was not touched.

## 1. Changes

| Area | What changed |
|---|---|
| Localization infrastructure | `AddLocalization` + view/DataAnnotations localization, `UseRequestLocalization` (ar default, en), **cookie provider only**. `GET /culture?culture=ar\|en&returnUrl=` sets `.AspNetCore.Culture` (1 year, HttpOnly, SameSite=Lax, Secure on HTTPS); unknown cultures and non-local `returnUrl` are rejected. `OrbitCulture` helper drives `<html lang/dir>`. `culture-sync.js` keeps the legacy JS pages' `localStorage` language in step with the server culture (the server wins). The shell language control and the public `language-control.js` now navigate to `/culture`. Contract: `LOCALIZATION-CONTRACT.md` (v1). |
| Resources | `Resources/SharedResource` (91 keys: shell, rail, errors) and `WorkspaceResource` (171 keys: role pages). Arabic is the neutral `.resx`, English is `.en.resx`. Generated from `tools/localization/*.json` by `generate-resx.cjs`. |
| Shell | Rail, top bar and the `WorkspaceNavigation` catalog use resource keys; the error pages (`ErrorPages/Show`) are localized. |
| Student dashboard | Fully localized. **Continue Learning is now real**: it uses `StudentLearningProgress` and shows the most recently updated unfinished topic, else the first unstarted one, else an "all done" state, with a percent bar. |
| Settings | Restored in the original layout (appearance light/dark/auto, language ar/en, account links). The language choice goes through `/culture`. |
| Teacher dashboard | New real-data view: channels with member counts, distinct learners, upcoming meetings, teaching assignments, profile completeness, unread notifications, plan and monthly usage (lessons/labs/channels). |
| School dashboard | Per-school real counts (published openings, pending applications, upcoming interviews, teachers, students) plus hub links. |
| Profiles | Account profile (all roles) and teacher portfolio restored and localized. |
| Channels, Exchange, Teacher Studio | Restored and localized. Exchange request statuses are translated. |
| Lesson Planner | The real planner list and the "unavailable" gate are localized, and the gating behaviour is preserved. |
| Shared CSS | `wwwroot/shared/workspace-pages.css` (`wp-*` components, logical properties, ORBIT tokens), linked from `_WorkspaceLayout` and `_ChannelLayout`. |

Security: no insecure browser-local logic was restored. No authorization policy changed; all existing `[Authorize]` attributes and the DB guard are unchanged. `OrbitAuthentication.cs` is identical to the baseline.

## 2. Localization coverage

Both resources have key parity (ar/en) and no empty values. `node tests/localization-contract.cjs` checks this plus that every literal `L["Key"]` used in a view exists in the injected resource. Result: **OK, 272 view key references**.

- Fully localized (ar/en): shell (rail, top bar, theme/collapse/menu labels), error pages, Student dashboard, Settings, Teacher dashboard, School dashboard, Account profile, Teacher profile, Channels, Exchange index, Teacher Studio, Lesson Planner list + gate.
- Stored data is not translated (names, subjects, channel names, listing text).

## 3. Test results (targeted only)

Host: worktree build against the isolated `ORBIT_VisualAudit_20261202` DB. Script: 70 checks, **all passed**.

- Culture endpoint: cookie set with HttpOnly and Lax; unknown culture sets no cookie; external and protocol-relative `returnUrl` fall back to `/`.
- 8 touched routes redirect anonymous users to login.
- Student, Teacher and School pages × ar/en: HTTP 200, correct `lang`/`dir` (rtl/ltr), no console errors.
- Cross-role access still denied (access-denied redirect) for 6 pairs, e.g. student → teacher dashboard, school → teacher studio.
- Continue Learning: no progress → "Start lesson" 0%; progress 67% shown; a finished topic is skipped; English renders.
- Screenshots are in `audit-phase3/` (dashboards, settings, account, channels, exchange, studio, planner).
- **Release build: 0 warnings, 0 errors.** Not run: `SubscriptionPolicyChecks` and the full 42-page regression (deferred to integration, as instructed).

Note: Exchange is Student-only by existing policy (Teacher gets 403). That is unchanged.

## 4. Remaining gaps

Needs new backend work, not done:
- There is no student "meetings" page; the student dashboard cannot list live sessions.
- No server metric for lesson-level "in progress" beyond per-topic progress, so the continue-learning percent is topic-level only.
- Teacher Studio's original lesson/publishing builder has no backend (the page says publishing management is unavailable). The Planner editor and preview depend on the planner DB tables being present.
- No school switcher for users who manage several schools (the dashboard lists all of them).

Not localized yet (still Arabic-only):
- Lesson Planner editor/preview/templates, channel detail pages, Exchange detail/form pages, account form pages (edit profile, change password/email, notification preferences), `NotificationBell`, and all legacy client-rendered pages (lessons, lab, exams). Pages built in JS use their own dictionaries and follow the server culture only through `culture-sync.js`.

Visual:
- The Exchange hero "Add a listing" button keeps the original CSS (white on light green, low contrast); it was left as in the original design.

## 5. Integration requirements

- Merge order: Phase 3 branch first (it carries the localization contract), then Phase 4 rebases onto it. Baseline `f69373c`; contract `7333c18`; infrastructure `1b76a3e`.
- For new areas or pages, add an `.resx`/`.en.resx` pair plus a marker class (`Resources/`), or add keys to `tools/localization/*.json` and run `generate-resx.cjs`. Key format `Area.Page.Element`. Run `node tests/localization-contract.cjs` before merging.
- Possible merge conflicts with other sessions in `Program.cs` (localization registration after `UseStaticFiles()`), `_OrbitLayout.cshtml`, `_AccountLayout.cshtml`, `_WorkspaceLayout.cshtml`, `_ChannelLayout.cshtml`, and `OrbitAuthentication.cs` (other sessions edit the allowlist; mine is back to the baseline).
- Files owned by Phase 3: `LOCALIZATION-CONTRACT.md`, `Resources/*`, `tools/localization/*`, `Controllers/CultureController.cs`, `Models/OrbitCulture.cs`, `Models/WorkspaceNavigation.cs`, the rail/actions view components, `workspace-shell.*`, `culture-sync.js`, `language-control.js`, `workspace-pages.css`, the role dashboard/profile/channels/exchange/studio/planner views, `TeacherDashboardController`, the `AccountController.SchoolDashboard` action and `StudentController.Dashboard`.
- Phase 4 must not re-add language logic to pages (use `/culture`) and must localize its pages through `IHtmlLocalizer`, as in the contract.
- Cleanup done: hosts on 5299 and 5173 stopped, temporary allowlist entry removed (worktree and main have 0 VisualAudit references), audit DB, screenshots and reports kept. Audit credentials stay in the gitignored `audit-visual/test-accounts.local.json`.
