# Phase 5 — "Registration is unavailable" (التسجيل غير متاح): findings

Section to merge into the Phase 5 report. Investigation and tests only; no application code was changed for this item.

## 1. Root cause: a deliberate safety condition, not a registration bug

Registration is not controlled by a feature flag. There is none (no `Registration*` setting exists in config or code).
It stops working when **no database provider is registered**:

1. `AddOrbitAuthentication` (`Data/OrbitAuthentication.cs`) only calls `UseSqlServer(...)` in two cases:
   - Environment `AreaMigrationTest`, with `Orbit:AreaMigrationTest:Database` + `:SqlInstance` set to an approved, allowlisted pair.
   - Environment `Development`, with `Orbit:DevelopmentDatabase` set to exactly `ORBIT_Development`.
2. If neither is set (the default: `appsettings*.json` and `launchSettings.json` contain no database setting) the `DbContext` is registered with **no provider**. This is intentional: the app never guesses a database.
3. `AccountController.HasDatabaseProvider` (`Controllers/AccountController.cs:19`) is then `false`, and `POST /register`, `/registration/registration.html` and `/school-registration/school-registration.html` return **HTTP 503** (`AccountController.cs:99-105`). The legacy and school pages also add the message "إنشاء الحساب غير متاح حاليًا"; plain `/register` returns a bare 503 that the branded error page renders as a generic error.

Reproduced: the Release build in `Development` with no database setting. `GET /register` returns 200 (the form renders) and `POST /register` returns 503 for a valid Student payload; `POST /registration/registration.html` also returns 503. Nothing is written.

The same switch disables login ("تسجيل الدخول غير متاح حاليًا") and every DB-backed page, so a no-database run is a "static preview" mode.

## 2. How to enable it safely in local development

Set the database before starting the app. The setting name is `Orbit:DevelopmentDatabase`, as the environment variable `Orbit__DevelopmentDatabase`. The only accepted value is `ORBIT_Development`, on the default SQL Server instance `localhost` with Windows authentication.

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Orbit__DevelopmentDatabase = 'ORBIT_Development'
dotnet run --project Orbit.Web --launch-profile http
```

- Prerequisite: the `ORBIT_Development` database must exist on `localhost` with the ORBIT schema applied (see `CODE-FIRST-CONTINUATION.md`). Registered accounts are real rows in that database.
- Any other database name fails at startup with "Only an isolated ORBIT development database is permitted" (for example `ORBIT_MVC_Dev_7d4d79ac` is not accepted in `Development`).
- For disposable accounts, use the isolated route: environment `AreaMigrationTest` with `Orbit__AreaMigrationTest__Database` and `__SqlInstance` set to an approved pair. Adding a new database name means editing the allowlist in `OrbitAuthentication.cs` (a code change that needs your approval).
- Do not add a "registration enabled" flag or commit a connection string. The opt-in via environment variable is the safe design.

## 3. Verification on an isolated database

Database: `ORBIT_VisualAudit_20261202` (LocalDB `ORBIT_AreaMigration_Test`), Release build in `AreaMigrationTest`. `ORBIT_Development` and the verification database were not touched. The temporary allowlist entry was used only for a scratch build and then reverted (0 references remain).

| Case | Result |
|---|---|
| Student via `/register` and via `/registration/registration.html` | 302 to login; `AspNetUsers` row, role `Student`, `Students` row, `Active`. |
| Teacher with subject, qualification, years, city | 302 to login; role `Teacher`; `Teachers` row with `PrimarySubjectId`. |
| School via `/register` and via `/school-registration/school-registration.html` | 302 to login; role `School`; `Schools.Status = Pending`; `SchoolRegistrationReviews.Status = Pending`; Manager membership; levels saved. The school has no access until an admin approves. |
| Duplicate email | Rejected (200 with error). |
| Weak password (< 10 chars), mismatched confirmation | Rejected; no row created. |
| Role `Admin` | Rejected ("نوع الحساب غير صالح"). |
| Dev-admin email | Rejected. |
| School without required fields | Rejected. |
| POST without an antiforgery token | 400. |

Business rules preserved: public registration only creates Student, Teacher or School accounts. Schools stay `Pending` until approved by an admin. Registration creates no subscription (plans are resolved by `SubscriptionEntitlements`, unchanged). **School-managed accounts are unaffected**: students and teachers provisioned by a school still go through `AcademicYearsController` with `MustChangePassword = true` and `ProvisionedById/SchoolId`; public registration cannot create them.

## 4. Implementation defects found (not fixed here)

These are in code another session is editing, so no change was made in this worktree.

1. **Misleading unavailable state.** Plain `/register` returns a bare 503, shown as "an unexpected error". The registration form is still shown first, so a visitor fills it in and then fails. Recommendation: show the "registration unavailable" notice (and disable submit) on GET when `HasDatabaseProvider` is false, and render the registration view with the message on POST for `/register` too, as the legacy pages already do. The `phase5-registration` branch has a `Registration.Unavailable` resource key for this.
2. **Duplicate-email error is the raw Identity text** ("Username '…' is already taken"), in English, inside an Arabic page. The `phase5-registration` branch replaces it with a localized `Registration.EmailExists`; keep that.
3. Public registration does not require email confirmation: `EmailConfirmed` stays 0 and the Identity options set no `RequireConfirmedEmail` (sign-in with an unconfirmed account was not exercised in this test). That is existing behaviour and was not changed; mention it for Phase 5 sign-off.
