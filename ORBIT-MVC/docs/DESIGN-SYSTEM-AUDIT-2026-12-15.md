# ORBIT Design-System Audit — 2026-12-15

**Status:** Read-only audit, no code changed. Produced alongside `docs/DESIGN-SYSTEM.md` (the new mandatory
standards). This is the tracked backlog those standards call for — findings to fix opportunistically, **not** a
mass-redesign plan. Nothing here blocks or changes any other active work (AI or JoPACC).

Two independent read-only passes: (1) existing shared-component/token consistency, (2) real pages checked
against the eight mandatory standards in `DESIGN-SYSTEM.md` §1–§3, across Student, Teacher, School and Admin.

---

## Part 1 — Component and token consistency

### 1. Hardcoded colors outside `orbit-tokens.css`

Broad, not isolated: **~2,178 raw hex/`rgb()`/`rgba()` occurrences across 61 non-vendor CSS files**, plus
several `.cshtml` files with inline `<style>` blocks. Representative examples (not exhaustive — see the full
list in the audit transcript if deeper triage is needed):

- Plain literals with no token at all: `wwwroot/about/about-premium.css:970-972`, `wwwroot/channel/channel.css:117,739,842`,
  `wwwroot/css/site.css:12` (`#258cfb` in a Bootstrap focus-ring override), `wwwroot/login/login.css:12`
  (`--error: #e5484d`), `wwwroot/lessons/lessons.css:70,93`, `wwwroot/quiz/quiz.css:6,104,145`,
  `wwwroot/shared/motion-system.css:67-69`, `wwwroot/shared/recruitment.css:93-94,211`.
- **Inside the shared component file itself:** `wwwroot/shared/orbit-components.css:80` —
  `.o-switch i::after { background: #fff; }`.
- Hardcoded fallback values baked into `var(..., #fallback)`, which defeats the token even where one is
  referenced: `wwwroot/jobs/jobs.css:18-19`, `wwwroot/lesson-planner/lesson-planner-mvc.css:21`,
  `wwwroot/school-tour/physics-laboratory.css:5-6,19`, `wwwroot/shared/presentation.css:7,43,48`.
- In views: `Views/TeacherAiStudio/Print.cshtml:8` mixes a literal `color:#17212b` with `var(--ds-brand)` in the
  same block (a half-finished migration); `Views/Account/RegistrationUnavailable.cshtml:23` mixes
  `var(--orbit-accent)` with a literal `color: #fff`.

### 2. Duplicate/conflicting component CSS instead of reusing `o-*`

- `wwwroot/shared/meetings.css` — its own full `.meeting-dialog` chrome and `.meeting-badge`/`.live`/`.cancelled`
  instead of `o-modal` + `o-badge`.
- `wwwroot/shared/recruitment-workspace.css` — a complete hand-rolled `.recruit-dialog` (header/body/footer/
  backdrop/focus) and a parallel `.btn`/`.btn.soft` naming convention living next to the real `o-btn` system.
- `wwwroot/quiz/quiz.css:556-572,700-710` — its own `.badge` and a plain `<dialog>` styled from scratch.
- `wwwroot/channels/channels-student.css:448-456` — re-themes the shared `.btn` via a scoped selector + a
  hardcoded color instead of an `o-btn` modifier class.
- `wwwroot/settings/settings.css:460-464` — reaches into the shared sidebar (`#orbit-rail`) and re-themes it
  locally with legacy `--orbit-*` variables instead of going through `role-themes.css`'s mechanism.
- `wwwroot/shared/forms.css` — an entire parallel `.orbit-form`/`.form-field` styling convention next to the
  documented `o-field`.

### 3. Pages/layouts bypassing the shared shell

- `Views/Account/_AccountLayout.cshtml` — `Layout = null`, hand-builds its own full HTML document. Every
  Account view (ChangeEmail, ChangePassword, EditProfile, ForgotPassword, Register, ResetPassword,
  SecurityMessage, TeachingProfile, Activity/Preferences) never goes through `_OrbitLayout`.
- `Views/ErrorPages/Show.cshtml` — `Layout = null`, a second independent "shell" implementation. Plausibly
  intentional for a top-level error page, flagged for a decision either way.
- `Views/TeacherAiStudio/Print.cshtml` — `Layout = null`; print-only, looks like an intentional bypass.
- `Views/StudentExamResults/Index.cshtml` — declares the *correct* layout (`_OrbitLayout`, `Shell=full`) but its
  body is raw unstyled markup (`<main class="wrap">`, a bare `<table>`, no `o-*` classes at all) — a page that
  was wired into the shell but never actually fitted with shared components.

### 4. Legacy `--orbit-*`/`--identity-*` aliases are not confined to old pages

`docs/ORBIT-UI.md` describes these as aliases for pages that haven't been migrated to `--ds-*` yet. In
practice: **65 files, 2,410 occurrences**, and it runs through *current, actively-referenced shared
infrastructure*, not just stray old pages — `role-themes.css` (106 occurrences), `student-workspace.css` (49),
`workspace-pages.css` (42), `assignments.css` (69), `forms.css` (69), `audit-foundations.css` (32),
`subscriptions.css` (45), `student-learn.css` (34), `school-member-workspace.css` (13),
`recruitment-profile.css` (36). Two views that use the *current* layout still reach for `--orbit-*` in their own
inline styles: `Views/Public/PresentationGuide.cshtml` and `Views/Account/RegistrationUnavailable.cshtml`.

### 5. Component drift (a handful of clear examples)

- `Views/StudentExamResults/Index.cshtml` — `<section class="card">` + a bare `<table>` for a grades grid,
  should be `o-card` + `o-table`.
- `wwwroot/shared/meetings.css`'s badge variants duplicate `o-badge` + tone modifiers that already exist.
- `wwwroot/quiz/quiz.css`'s plain `<dialog>` duplicates the documented `o-modal` pattern.

### 6. The existing test scripts would not have caught most of this

- `tests/design-contrast.cjs` only reads `orbit-tokens.css` itself (checks the token graph's own contrast
  ratios and that 5 approved hex values haven't drifted) — it never reads a `.cshtml` or page CSS file, so it
  cannot catch anything in §1.
- `tests/design-palette-scan.cjs` only fails on a **fixed allowlist of 18 retired Emerald/cyan hex codes**; it
  explicitly does not police arbitrary hardcoded colors, so it would miss essentially everything in §1 (`#fff`,
  `#258cfb`, `#e5484d`, `rgba()` usage, etc., none of which are on the retired list).
- **Recommendation for later, not now:** this is the single highest-leverage fix available — extending
  `design-palette-scan.cjs` from "a specific retired-color blocklist" to "any literal hex/`rgb()` outside
  `orbit-tokens.css`/`green-identity.css`/`tokens.css`" would catch regressions going forward without touching
  a single existing page today.

---

## Part 2 — Prioritized list of pages violating the new mandatory standards

35 ranked findings (most impactful first), each with exact file:line and a one-line fix idea (not implemented).
Severity reflects how often a real user hits it and how much friction/risk it causes — pricing/refund admin
actions and exam/roster data (hit by every user in that flow, every time) rank above low-traffic edge cases.

### High severity

1. **[selection-first-typing-last]** `Areas/Teacher/Views/LessonPlans/Editor.cshtml:18,20` — Subject/GradeLevel
   are free-text on every lesson-plan create/edit, even though the chosen `TeachingAssignmentId` already
   encodes them. *Fix: derive from the assignment instead of retyping.*
2. **[validation-discards-input]** `Areas/Teacher/Controllers/LessonPlansController.cs:83-84` — `Save` returns
   a bare `BadRequest` on invalid input; the whole manual-planner table (objectives, strategies, activities,
   timing) is wiped. *Fix: re-render with the posted model + field errors.*
3. **[missing-empty-state]** `Views/StudentExamResults/Index.cshtml:11-17` — no empty check before the report-
   card `@foreach`; looks broken for most of the year before grades publish. *Fix: use `_EmptyState`/`UiState`.*
4. **[missing-pagination]** `Areas/School/Controllers/ExamGradesController.cs:43-57` — loads every enrollment
   the school has ever had, all years, no `Take`. *Fix: scope to the active year, paginate.*
5. **[missing-pagination]** `Controllers/SchoolChannelsController.cs:37` — unbounded channel list (grows one
   per subject×section×year forever). *Fix: Skip/Take, as used elsewhere.*
6. **[validation-discards-input]** `Controllers/AcademicMonitoringController.cs:204-205` — invalid input wipes
   the teacher's student selection, classification and notes. *Fix: re-render with inline errors.*
7. **[lost-filters-on-navigation]** `Areas/School/Controllers/AcademicYearsController.cs:254` — `SaveEnrollment`
   redirect drops `search/status/sectionId`, unlike the page's own pager links. *Fix: carry those route values.*
8. **[missing-pagination]** `Areas/School/Controllers/AcademicYearsController.Teaching.cs:223-231` — `Teachers`
   has no year filter and no Take, despite the sibling `Roster` action already implementing full paging.
   *Fix: mirror `Roster`.*
9. **[validation-discards-input]** `Areas/School/Controllers/ExamGradesController.Assessments.cs:14-17` —
   `CreateAssessment`'s bare `BadRequest` loses title/max-score/date/dropdown selections. *Fix: `data-o-async`
   or re-render with inline errors.*
10. **[missing-pagination]** `Areas/School/Controllers/SchoolEvaluationsController.cs:71-80` — full school
    history with no Skip/Take, unlike `StudentPromotionsController` which already paginates. *Fix: add paging.*
11. **[validation-discards-input]** `Areas/Admin/Controllers/AdminCommercialController.cs` — every pricing/
    refund/currency POST handler (`SavePlanPrice`, `SaveExtensionPrice`, `SaveServiceCost`,
    `SaveCreditPackagePrice`, `DecideRefund`, `SaveCurrencyRate`) redirects to a fresh GET on failure, losing
    the admin's typed values on every typo. *Fix: re-render the posted view model with errors.*
12. **[missing-pagination]** `Areas/Admin/Controllers/AdminCommercialController.cs` — `Orders`/`Invoices`/
    `Refunds`/`Audits` are hard-capped (`Take(50)`/`Take(20)`) with no page param and no pager rendered, unlike
    `AdminUsers`/`AdminModeration`/`AdminRecruitment`/`AdminSubscriptions`/`AdminOverview` in the same area,
    which all use the shared `_Pager`. *Fix: wire up the same pager.*
13. **[exposed-internal-ids]** `Areas/Admin/Views/AdminCommercial/Orders.cshtml:15` — a truncated raw GUID
    (`order.OwnerId.ToString()[..8]`) is the only identifier shown for the order's owner. *Fix: join to the
    owner's display name, as `AdminSubscriptionsController`/`AdminRecruitmentController` already do.*
14. **[exposed-internal-ids]** `Areas/Admin/Views/AdminCommercial/Invoices.cshtml:14` — same pattern.
15. **[exposed-internal-ids]** `Areas/Admin/Views/AdminCommercial/Refunds.cshtml:22` — same pattern for
    "Requested by".
16. **[missing-pagination]** `Areas/Admin/Controllers/ExchangeModerationController.cs:22-28` — `Take(100)` with
    no page param; older unresolved reports silently disappear past 100. *Fix: same `_Pager` as
    `AdminModerationController`.*

### Medium severity

17. **[enter-data-once]** `Areas/Teacher/Views/LessonPlans/Editor.cshtml:18,20` / `LessonPlansController.cs:124-127`
    — free-typed Subject/GradeLevel can silently diverge from the assignment ORBIT already has on file.
18. **[validation-discards-input]** `Controllers/StudentAiLearningController.cs:58-69` — `Start`'s failure
    path discards the student's typed topic and chosen curriculum node.
19. **[selection-first-typing-last]** `Controllers/RecruitmentController.cs:426`, `Views/Recruitment/_JobForm.cshtml:27`
    — job-posting "Grades" is free text matched by substring later, despite Grade already being a real entity.
20. **[exposed-internal-ids]** `Areas/Admin/Views/AdminCommercial/Payments.cshtml:44` — a truncated GUID is
    shown for a pending JoPACC settlement an admin must manually verify; confirming the wrong truncated prefix
    has real financial consequences.
21. **[missing-empty-state]** `Areas/Admin/Views/AdminCommercial/Orders.cshtml:10-20`, `Invoices.cshtml:9-18` —
    no `Count == 0` check at all, unlike `Refunds.cshtml`/`Payments.cshtml` in the same controller.
22. **[newest-first-ordering]** `Areas/Admin/Controllers/SchoolReviewController.cs:26-34` — pending-school
    queue is alphabetical by name, not newest-first by `CreatedAt`, unlike every comparable queue elsewhere.
23. **[validation-discards-input]** `Areas/Admin/Controllers/AdminUsersController.cs:182-183` — profile-edit
    POST returns a bare `BadRequest` with no field-level indication of what was wrong.
24. **[missing-pagination]** `Areas/Teacher/Controllers/TeacherAssignmentsController.cs:140-151` — `Submissions`
    has no Take/page-size.
25. **[missing-empty-state]** Five Teacher views with a bare unstyled `<p>` instead of `_EmptyState`/`UiState`:
    `LessonPlans/Index.cshtml:15`, `LessonTemplates/Index.cshtml:12`, `TeacherExams/Index.cshtml:7`,
    `TeacherInvitations/Inbox.cshtml:5`, `TeacherAssignments/Submissions.cshtml:17`.
26. **[missing-empty-state]** Same convention-skip across School: `ExamGrades/Index.cshtml:16-41`,
    `SchoolChannels/Index.cshtml:48`, and several `AcademicYears` views (`Sections`, `Teachers`, `Roster`,
    `Subjects`, `Timetables`, `TeacherDetails`, `StudentDetails`).
27. **[selection-first-typing-last]** `Areas/Teacher/Views/Shared/_ManualPlannerFields.cshtml:67` — a follow-up
    date is plain free text while `FromDate`/`ToDate` two lines above correctly use `<input type="date">`.
28. **[newest-first-ordering]** `Areas/School/Controllers/ExamGradesController.Assessments.cs:66-69` — the
    mark-correction review queue has no `OrderBy` at all despite a `RequestedAt` field existing.
29. **[lost-filters-on-navigation]** `Areas/School/Controllers/AcademicYearsController.TeacherRoster.cs:103` —
    `RemoveTeacher` redirect drops the `search` param.

### Low–medium severity

30. **[newest-first-ordering]** `Areas/Teacher/Controllers/LessonPlansController.cs:168` vs.
    `TeacherDashboardController.cs:131` — the same `LessonPlanResource` table is ordered oldest-first in one
    place and newest-first in the other; strong evidence of an oversight, not intentional chronology.
31. **[missing-pagination]** `Areas/Teacher/Controllers/TeacherDashboardController.cs:117` — `Resources` has no
    `Take`, while the sibling `aiDrafts` query two lines later explicitly has `.Take(100)`.
32. **[missing-pagination]** `Areas/Admin/Controllers/AdminSubscriptionActionsController.cs:193-199` —
    `History` is `Take(50)` with no page param; naturally small today, unbounded by construction.
33. **[missing-pagination]** `Controllers/StudentExamResultsController.cs:20-32` — no Take/paging; grows across
    years/subjects with no limit.

### Low

34. **[missing-pagination]** `Controllers/StudentLinksController.cs:93-100` — `Inbox` has no Take/paging (low
    risk today; per-student volume is naturally small).
35. **[missing-empty-state]** `Views/StudentExamResults/Index.cshtml:8`, `Views/StudentLinks/Inbox.cshtml:8` —
    raw inline `<p>` instead of the shared empty-state partial (visual/semantic only, not broken).

**Noted, not ranked (same categories, same fix pattern, lower priority):**
`Areas/School/Views/StudentPromotions/Index.cshtml:10` (`HistoryPage` drops `SourceYearId`/`TargetYearId`
filters); `SchoolChannelsController.cs:77-78,86,94,109` and `RecruitmentController.cs:186-187` (plain
`BadRequest`/`Conflict` synchronous-form validation, same pattern as #2/#6/#9/#11/#18/#23).

### Coverage confirmation

All 8 standards were checked in all 4 role areas; none were skipped for lack of examples. **Enter-data-once**
and **lost-filters-on-navigation** had the fewest real violations (the rest of the app already derives
identity/profile data correctly, and Admin's list pages already round-trip filters through pager links
correctly) — called out explicitly in the audit as areas doing this right today, not just areas with nothing
found. **Missing pagination** and **validation discarding input** were the most common violations by far, and
the commercial/pricing admin workflow (`AdminCommercialController`) is the single most concentrated cluster of
high-severity findings.

---

## What this does *not* mean

Per `docs/DESIGN-SYSTEM.md` §8: none of the above gets fixed as a dedicated project. It is a backlog, ranked so
that whoever next touches one of these controllers/views for another reason knows it's also a good opportunity
to bring it in line — and so the owner can deliberately schedule the handful of high-severity items (especially
the `AdminCommercialController` validation/pagination cluster and the exposed-GUID findings in the same area,
since that one touches real money) sooner if desired.
