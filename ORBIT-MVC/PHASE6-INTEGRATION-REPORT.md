# Phase 6 integration and final verification

**Decision: NO-GO for release.** The integrated functional and security checks pass, but three Student-facing links still reach Access Denied. Their intended permissions must be reconciled with the links before release. No development database, original project, or Claude audit data was changed; nothing was pushed, merged, or deployed.

## Branch and integration

- Branch: `phase6-integration`, created from approved `5d2e541` in a separate worktree. Phase 5 commits `e767fbf` and `dfb81d5` were cherry-picked as `abe4ee8` and `c0771a1`. Phase 1–4 code remains in the ancestry.
- Claude's newer `phase3-localization` finding document was reviewed. Only confirmed registration UX findings were incorporated; its branch was not merged. No schema migration was added.
- Phase 6 implementation commit: `c5e29c5` (the report metadata is finalized in the following local documentation commit).

## Implementation and changed files

- `Orbit.Web/Controllers/AccountController.cs`, `Views/Account/{LegacyRegistration,SchoolRegistration,_RegistrationCredentials,_RegistrationSchoolFields,RegistrationUnavailable}.cshtml`, registration JS/CSS, and `Resources/RegistrationResource*.resx`: preserve specific localized ModelState field errors and non-sensitive values, return to the offending wizard step, include website and description in review, and render a localized branded HTTP 503 when registration has no database provider. Passwords remain absent from review and failed-response HTML. Existing account, approval, and password rules remain in place; no email confirmation mandate was introduced.
- `Data/SchoolLogoStorage.cs`, `Controllers/SchoolLogoController.cs`, `Program.cs`, `docs/SCHOOL-LOGO-STORAGE.md`: configurable persistent filesystem directory, startup path and write validation, atomic writes, legacy import with hash verification, failed-registration cleanup, quarantine of old temporary files, approved-school-only retrieval, and `nosniff`. The existing 5 MB, extension, MIME, and signature validation remains.
- `Data/OrbitAuthentication.cs`, `Data/PublicationClock.cs`, and three model-check test programs: exact Phase 6 LocalDB guard and request-scoped clock override for that verified catalog only. No production clock override was enabled. Test model connection strings no longer name `ORBIT_Development`.
- Shared action/language controls, admin confirmation views, Teacher progress indicator, school roster, school tour, car lab, and quiz CSS/JS: corrected confirmed accessible names, target sizes, progress label, contrast, and roster overflow without page redesign.

## Test evidence

- Dedicated database: `(localdb)\ORBIT_Phase6_Integrated_20261203`, catalog `ORBIT_Phase6_Integrated_20261203`, restored from a COPY_ONLY verification backup into new files. Guard and connection string were checked before tests. No operation targeted `ORBIT_Development`; original project and Claude audit files were not edited.
- Full isolated browser/SQL smoke: **PASS** (`work/phase6-full-smoke.cjs`, fixture `e2e0bdf1`). Covered Student/Teacher/School registration, login, school approval, academic year/enrollment, manual Pro activation/expiration/downgrade, Free quota, publication at one tick before/exactly at/one tick after expiration and after renewal, assignments, channels, grading, reports, recruitment, exchange, admin profile/archive, role routes, desktop/mobile RTL, and console errors. The first run exposed a test-only clock allowlist omission; after restricting the override to the exact Phase 6 pair, the full run passed.
- Separate targeted checks: English/Arabic field errors and retained values, password absent from review/failed HTML, 503 GET and valid-antiforgery POST with no internal details, invalid forged image rejection, valid logo upload, pending 404 and approved 200, rejection transitions, external storage startup rejection for a relative path, and restored logo SHA256/HTTP match: **PASS**. `work/phase6-*.cjs` and `work/phase6-logo-*` hold local evidence.
- Localization contract: **PASS**, 102 Arabic and 102 English registration keys, 524 view references. SubscriptionPolicyChecks: **20 passed**. StudentLearningChecks, Phase4ModelChecks, Phase5ModelChecks: **PASS**. `dotnet build ORBIT.sln -c Release`: **PASS**, 0 warnings, 0 errors. `git diff --check`: **PASS**.
- Database: `DBCC CHECKDB` **PASS**; **33/33** source migrations applied; **0** disabled or untrusted check constraints. No migrations were applied during Phase 6.

## Accessibility and navigation

- Prior audit: 246 authenticated pages; 242 axe violation instances on 194 pages (176 name mismatch, 49 contrast, 17 target size), plus roster mobile overflow.
- Final authenticated crawl: **236 pages** (Student 53, Teacher 54, School 64, Admin 65), **0 axe violations**. The 390 px roster viewport no longer overflows. Axe coverage included names, contrast, target size, forms, keyboard focus order, and mobile widths. The ten-page count difference reflects fixture-specific route discovery; it is not proof that every previously discovered URL was retested. Evidence: `work/phase6-accessibility-results.json`.
- Five navigation observations remain. Two authenticated Teacher/School links to `/login` render the expected login page and are crawler false positives. Three Student links are real permission mismatches: `/teacher-directory/teacher-directory.html` is School-manager-only; `/teacher-dashboard/teacher-dashboard.html` is Teacher-only; `/exchange/exchange.html` requires an active enrollment in an approved school/year, which this Student fixture lacks. Authorization was preserved. These links need role/eligibility-aware destinations or removal after coordination with the visual owner, followed by a fresh crawl.

## Storage and deployment

Set `Orbit__SchoolLogos__Directory` to an absolute writable persistent path outside the app deployment and webroot. Single-instance deployments need a durable local volume. Multi-instance deployments need one shared filesystem with atomic same-directory rename and consistent reads. Back up and restore the directory with the database to the same point in time. Keep legacy `App_Data/school-logos` until copy/hash/HTTP checks pass. See `docs/SCHOOL-LOGO-STORAGE.md`. No paid cloud service, external infrastructure, or schema change was introduced.

## Remaining risk and release gate

The three Student links above remain a navigation/accessibility defect. The final audit covered 236 of the 246 previously discovered routes, so a route-by-route coverage reconciliation is also needed before a release GO. Resolve these within the visual audit's ownership constraints, rerun the affected Student navigation checks and authenticated crawl, then reconsider release. Phase 6 stops here for approval.
