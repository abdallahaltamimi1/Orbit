# Phase 5 — Registration restoration

**Branch:** `phase5-registration`, based on integrated commit `5d2e541`. **Implementation commit:** `e767fbf`. Local only; no push or merge.

## Restored behavior

- Registration uses the ORBIT onboarding layout for Student, Teacher, and School accounts while retaining MVC Identity, antiforgery, role validation, and server-side persistence.
- School registration is a four-step wizard (school, details, account, review). Back/Next retains entered values; review uses text-only rendering. The same server registration action remains authoritative.
- School logos use the existing upload signature, MIME, extension, and 5 MB checks. Valid files are stored outside `wwwroot` under `App_Data/school-logos`, then served only after school approval. No schema change was needed.
- School login uses the restored Phase 4 login layout, sign-in action, status checks, school-role restriction, safe return URLs, and forced-password redirect.
- The three pages use the existing culture endpoint, language switcher, RTL/LTR layout, light/dark appearance, and localized `.resx` resources. No parallel localization system was added.

## Changed files

`AccountController.cs`, `SchoolLogoController.cs`, `SchoolLogoStorage.cs`, `OrbitAuthentication.cs`, the three Account Razor pages and two registration partials, `RegistrationResource.cs` and its Arabic/English `.resx` files, page-scoped registration and school-registration CSS, `school-registration-mvc.js`, and `tests/localization-contract.cjs`.

## Targeted evidence

- Isolated LocalDB instance and catalog: `(localdb)\ORBIT_Phase5_Registration_20261202` / `ORBIT_Phase5_Registration_20261202`, restored from a copy-only backup of the Phase 4 test catalog. The exact pair is allowed by the test-environment database guard. `ORBIT_Development` was untouched.
- Browser execution: Arabic and English pages, wizard required-field blocking, Back/Next retention, review, 390 px mobile width, and dark theme passed on all three pages.
- Database execution: Student, Teacher, and School registration persisted. A forged PNG was rejected by the server. A valid PNG persisted; logo endpoint returned 200 `image/png` after admin approval. The school review moved to Approved and its manager membership to Active.
- Authentication execution: approved school signed in; Student was denied school login; wrong password showed localized English and Arabic errors; external return URL fell back to `/account`; forced-password school account redirected to `/account/change-password` and the fixture was restored.
- Arabic registration validation rendered. Localization contract passed: 91 Arabic and 91 English registration keys, 516 view key references checked. `git diff --check` passed. Final Release build: **0 warnings, 0 errors**.

## Remaining integration notes

Deployment backup/restore must include `App_Data/school-logos` alongside the database; the logo is intentionally outside public static assets. A complete cross-role regression belongs to the later integrated phase, as requested. No migration, Phase 6 work, or original-project change was made.

**Recommendation for Phase 6: GO.** The Phase 5 acceptance paths above passed in the isolated catalog; remaining work is integration-level regression and deployment handling of logo files.
