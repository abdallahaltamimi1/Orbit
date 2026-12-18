# JoPACC Sandbox Integration — Handover to Codex

**Status:** Sandbox implementation complete and verified (see `docs/JOPACC-SANDBOX-INTEGRATION-COMPLETION-2026-12-15.md`
for full verification evidence). This document is the handover; no further code changes were made after it was
requested. Nothing has been committed, merged, or pushed from this work. No new worktree was created for this
handover step.

**Important, discovered while preparing this handover:** the authoritative workspace (`C:\Projects\ORBIT`)
already contains an in-progress, uncommitted copy of this work — Codex appears to have already started
consolidating it, concurrently with this session. See §5 ("Shared-file conflicts") for the exact, verified
differences. This handover is written against *my* worktree's state (the one that was actually built and
verified); §5 tells you precisely where the main checkout has already diverged from it, and in every case so
far that divergence looks like Codex's own deliberate hardening, not a conflict to resolve by hand.

## 0. Where everything is

- **Source worktree:** `C:\Projects\ORBIT-wt\jopacc-payment-sandbox` (branch `jopacc-payment-sandbox`, created
  from `orbit-mvp-integration` @ `596f7d6`). All 27 files below are there, uncommitted.
- **Main checkout:** `C:\Projects\ORBIT` (branch `orbit-mvp-integration`) — already has most of these 27 files
  present as uncommitted changes too (byte-identical to the worktree in 22 of 27 cases; see §5 for the 5 that
  differ). Also has a large amount of *unrelated* uncommitted work in flight (an AI/"Task B" workstream —
  `Orbit.Ai` OCR/Calculation/solver additions, `PracticeKeyVerifier.cs`, `AiStorageModels.cs`,
  `AiIntegrationChecks`, etc.) — none of that is mine; do not attribute it to this handover.
- **Isolated verification database used for this work:** LocalDB instance and catalog
  `ORBIT_JopaccSandbox_20261215` (still exists, untouched since the last verification run — see §6).
- **Reports:** `docs/JOPACC-PAYMENT-INTEGRATION-PLAN-2026-12-15.md` (Phase 1 audit/plan) and
  `docs/JOPACC-SANDBOX-INTEGRATION-COMPLETION-2026-12-15.md` (verification results) — both already in
  `docs/`, both already mirrored into the main checkout's `docs/` too.

## 1. Changed and newly created files (27 total)

### New files (11)
| File | Purpose |
|---|---|
| `Orbit.Web/Commercial/Payments/Jopacc/JopaccOptions.cs` | Config-bound options (`Orbit:Commercial:Jopacc:*`) |
| `Orbit.Web/Commercial/Payments/Jopacc/JopaccDtos.cs` | Request/response DTOs matching JoPACC's confirmed wire shape only |
| `Orbit.Web/Commercial/Payments/Jopacc/JopaccApiClient.cs` | Typed HttpClient; only `InitiateAsync` + `GetStatusAsync` |
| `Orbit.Web/Commercial/Payments/Jopacc/JopaccSandboxPaymentProvider.cs` | `IPaymentProvider` implementation — always returns `Pending`, `RefundAsync` always refuses cleanly |
| `Orbit.Web/Commercial/Payments/Jopacc/JopaccPendingPaymentReconciler.cs` | Polls JoPACC status, records it, expires stuck payments — never auto-resolves to Succeeded |
| `Orbit.Web/Commercial/Payments/Jopacc/JopaccReconciliationBackgroundService.cs` | `BackgroundService` wrapper around the reconciler |
| `Orbit.Web/Commercial/CommercialCurrencyRateService.cs` | Admin-configurable USD→JOD rate + the shared 3-decimal conversion helper |
| `Orbit.Web/Areas/Admin/Views/AdminCommercial/Payments.cshtml` | New Admin "Payments" tab: rate editor + manual pending-payment review |
| `Orbit.Web/Data/Migrations/20261215184236_JopaccPaymentSupport.cs` + `.Designer.cs` | The one EF Core migration (see §2) |
| `tests/JopaccSandboxChecks/JopaccSandboxChecks.csproj` + `Program.cs` | Standalone fixture+checks console app; 18 checks run live against JoPACC's real sandbox |

### Modified files (16)
| File | What changed |
|---|---|
| `Orbit.Web/Commercial/Payments/IPaymentProvider.cs` | `PaymentChargeResult` gained 3 optional trailing fields (`ChargedAmount`, `ChargedCurrency`, `ExchangeRateApplied`) — backward-compatible, `SimulatedPaymentProvider`'s existing calls are unaffected |
| `Orbit.Web/Commercial/CommercialCheckoutService.cs` | `PayAsync` now copies the 3 new charge fields onto the `CommercialPayment` row |
| `Orbit.Web/Commercial/CommercialServiceRegistration.cs` | `AddOrbitCommercialSystem` now takes `IConfiguration`/`IHostEnvironment`; config-driven provider switch (`Orbit:Commercial:PaymentProvider`), registers the JoPACC client/provider/reconciler only when selected, refuses in Production |
| `Orbit.Web/Program.cs` | One call-site update to pass configuration/environment into `AddOrbitCommercialSystem` |
| `Orbit.Web/Data/CommercialModels.cs` | New `CommercialCurrencyRate` entity + config; 5 new nullable columns + config on `CommercialPayment` |
| `Orbit.Web/Data/OrbitAuthentication.cs` | New isolated-catalog whitelist entry: `JopaccSandboxDatabaseName` / `DedicatedJopaccSandboxSqlInstance` |
| `Orbit.Web/Migrations/OrbitIdentityContextModelSnapshot.cs` | EF's single live model snapshot (project-root `Migrations/`, not `Data/Migrations/` — that's this project's existing layout, not something this change introduced), updated to match |
| `Orbit.Web/Controllers/CommercialCheckoutController.cs` | Injects `IPaymentProvider`/`CommercialCurrencyRateService`; computes the JOD preview; `ShowTestControls` now also requires `provider is ISimulatedPaymentTestControl` |
| `Orbit.Web/Views/CommercialCheckout/Checkout.cshtml` | Renders the JOD preview block when present |
| `Orbit.Web/Areas/Admin/Controllers/AdminCommercialController.cs` | New `Payments`/`SaveCurrencyRate`/`CheckJopaccStatus`/`ConfirmJopaccPayment`/`FailJopaccPayment` actions + view models |
| `Orbit.Web/Areas/Admin/Views/AdminCommercial/_Nav.cshtml` | New "Payments" tab entry |
| `Orbit.Web/Resources/CommercialAdminResource.resx` + `.en.resx` | New `Nav.Payments` / `Payments.*` localized strings (ar + en) |
| `Orbit.Web/Resources/SchoolPagesResource.resx` + `.en.resx` | One new key, `School.Plan.JodPreview` (ar + en) |
| `tests/CommercialSystemChecks/Program.cs` | One assertion updated: 11→12 `dbo.Commercial*` tables (the new `CommercialCurrencyRates` table) |

## 2. Database migration details

**One migration only** (deliberately reduced from an original 4-migration proposal — see
`JOPACC-PAYMENT-INTEGRATION-PLAN-2026-12-15.md` §6/§9 for why): `20261215184236_JopaccPaymentSupport`.
Purely additive — no existing column, table, or CHECK constraint is altered or dropped.

```
ALTER TABLE dbo.CommercialPayments ADD ChargedAmount decimal(18,3) NULL;
ALTER TABLE dbo.CommercialPayments ADD ChargedCurrency varchar(3) COLLATE Latin1_General_100_BIN2 NULL;
ALTER TABLE dbo.CommercialPayments ADD ExchangeRateApplied decimal(18,6) NULL;
ALTER TABLE dbo.CommercialPayments ADD LastObservedAt datetimeoffset NULL;
ALTER TABLE dbo.CommercialPayments ADD LastObservedProviderStatus nvarchar(200) NULL;

CREATE TABLE dbo.CommercialCurrencyRates (
    FromCurrency varchar(3) COLLATE Latin1_General_100_BIN2 NOT NULL,
    ToCurrency   varchar(3) COLLATE Latin1_General_100_BIN2 NOT NULL,
    Rate         decimal(18,6) NOT NULL,
    UpdatedByAdminId uniqueidentifier NOT NULL,
    UpdatedAt    datetimeoffset NOT NULL,
    Version      rowversion NOT NULL,
    CONSTRAINT PK_CommercialCurrencyRates PRIMARY KEY (FromCurrency, ToCurrency),
    CONSTRAINT CK_CommercialCurrencyRates_Positive CHECK (Rate > 0),
    CONSTRAINT FK_CommercialCurrencyRates_AspNetUsers_UpdatedByAdminId
        FOREIGN KEY (UpdatedByAdminId) REFERENCES dbo.AspNetUsers (Id)
);
CREATE INDEX IX_CommercialCurrencyRates_UpdatedByAdminId ON dbo.CommercialCurrencyRates (UpdatedByAdminId);
```

**Has NOT been applied to any shared catalog.** It has only run against the fully isolated
`ORBIT_JopaccSandbox_20261215` catalog (via `EnsureDeletedAsync` + `MigrateAsync` inside
`tests/JopaccSandboxChecks`), and, separately, against `ORBIT_Phase4Commercial_20261214` while confirming no
regression (§4/§6 of the completion report). **Never applied to `ORBIT_Development`.**

**Migration sequencing note:** this migration's timestamp (`20261215184236`) sorts after every migration
currently in `orbit-mvp-integration`. If Codex's own consolidation work adds migrations of its own before this
one is applied anywhere shared, check that no timestamp collision or ordering surprise results — EF orders
migrations by filename/timestamp, so a later-dated migration from another workstream applied first is fine;
just don't let two migrations claim the same timestamp.

## 3. Configuration requirements (no credentials — none exist to provide)

No secret, API key, or credential is required or was used anywhere in this work — JoPACC's sandbox accepted
every call with no authentication at all (see completion report §4/§7). The following **configuration keys**
(not secrets) select and tune the integration; none of them are set in any committed `appsettings*.json` — the
default (every key absent) is byte-for-byte today's behavior (`SimulatedPaymentProvider`, unchanged):

| Key | Required when | Example value used in my own verification |
|---|---|---|
| `Orbit:Commercial:PaymentProvider` | To select the JoPACC provider at all | `JopaccSandbox` |
| `Orbit:Commercial:Jopacc:BaseUrl` | Only if the above is set | `https://jpcjofsdev.apigw-az-eu.webmethods.io` |
| `Orbit:Commercial:Jopacc:InitiationPath` | Only if the above is set | `/gateway/RFC%20-%20Payment%20Initiation%20Services%20%28PIS%29/v0.4.3/PIS/initiation` |
| `Orbit:Commercial:Jopacc:TimeoutSeconds` | Optional, defaults to 30 | — |
| `Orbit:Commercial:Jopacc:PendingPaymentExpiryMinutes` | Optional, defaults to 15 | — |
| `Orbit:Commercial:Jopacc:ReconciliationIntervalSeconds` | Optional, defaults to 60 | — |

Plus the existing isolated-catalog guard variables (`ASPNETCORE_ENVIRONMENT=AreaMigrationTest`,
`Orbit:AreaMigrationTest:Database`, `Orbit:AreaMigrationTest:SqlInstance`) — unchanged mechanism, just a new
catalog name added to the whitelist in `OrbitAuthentication.cs` (§5 covers how Codex's copy of this file
already differs/extends this further).

**Hard safety guard, not just configuration convention:** `CommercialServiceRegistration.AddOrbitCommercialSystem`
throws if `Orbit:Commercial:PaymentProvider=JopaccSandbox` is combined with a Production environment. My
version checks `environment.IsProduction()`; Codex's copy in the main checkout already replaced this with an
even stricter check (exact `AreaMigrationTest` environment + exact isolated database/instance name) — see §5.1.
Either way, production payments cannot be enabled by configuration alone.

**Real production credentials/URL are still unknown** — see §8.

## 4. Test execution instructions

### 4a. My own, standalone verification (what produced the results in the completion report)

Requires: LocalDB instance `ORBIT_JopaccSandbox_20261215` (create once: `sqllocaldb create ORBIT_JopaccSandbox_20261215`
then `sqllocaldb start ORBIT_JopaccSandbox_20261215`), and outbound HTTPS access to
`jpcjofsdev.apigw-az-eu.webmethods.io` (this makes REAL calls to JoPACC's sandbox — not a mock).

```powershell
cd C:\Projects\ORBIT-wt\jopacc-payment-sandbox\ORBIT-MVC
$env:ASPNETCORE_ENVIRONMENT = "AreaMigrationTest"
$env:Orbit__AreaMigrationTest__Database = "ORBIT_JopaccSandbox_20261215"
$env:Orbit__AreaMigrationTest__SqlInstance = "(localdb)\ORBIT_JopaccSandbox_20261215"
$env:Orbit__Commercial__PaymentProvider = "JopaccSandbox"
$env:Orbit__Commercial__Jopacc__BaseUrl = "https://jpcjofsdev.apigw-az-eu.webmethods.io"
$env:Orbit__Commercial__Jopacc__InitiationPath = "/gateway/RFC%20-%20Payment%20Initiation%20Services%20%28PIS%29/v0.4.3/PIS/initiation"
$env:ORBIT_UI_PASSWORD = "<any password that satisfies Identity's rules — this fixture sets it, does not read an existing one>"
dotnet run --project tests/JopaccSandboxChecks/JopaccSandboxChecks.csproj -c Debug
```
Expect `18 passed, 0 failed.` It recreates (`EnsureDeletedAsync`+`MigrateAsync`) the catalog every run, so it is
always safe to re-run.

### 4b. Confirming no regression to the existing (Simulated-provider) commercial system

```powershell
cd C:\Projects\ORBIT-wt\jopacc-payment-sandbox\ORBIT-MVC
$env:ASPNETCORE_ENVIRONMENT = "AreaMigrationTest"
$env:Orbit__AreaMigrationTest__Database = "ORBIT_Phase4Commercial_20261214"
$env:Orbit__AreaMigrationTest__SqlInstance = "(localdb)\ORBIT_Phase4Commercial_20261214"
$env:ORBIT_UI_PASSWORD = "<any valid password>"
$env:ORBIT_UI_FIXTURE_OUT = "$PWD\fixture.json"
dotnet run --project tests/CommercialFixture/CommercialFixture.csproj -c Debug   # reseed first - this script mutates shared state
dotnet run --project tests/CommercialSystemChecks/CommercialSystemChecks.csproj -c Debug
```
Expect `61 passed, 0 failed.` (Do not run this against Codex's new `ORBIT_Consolidation_Commercial_20261215`
catalog unless you also reseed it with Codex's own updated `CommercialFixture` first — see §5.5.)

### 4c. Browser verification (optional — already done once; see completion report §5 for the exact walkthrough and results)

Build to a scratch output dir, run with `ASPNETCORE_URLS=https://localhost:5541` plus the same env vars as §4a,
log in as a seeded `jopacc-admin@example.test` / `jopacc-teacher@example.test` account (password is whatever
`ORBIT_UI_PASSWORD` was when the fixture last ran), exercise `/commercial/upgrade/teacher/teacher-pro/Monthly`
and `/admin/commercial/payments`.

## 5. Shared-file conflicts — exact, verified differences with the main checkout

All 27 files were compared byte-for-byte against `C:\Projects\ORBIT\ORBIT-MVC`. **22 of 27 are already
byte-identical** in the main checkout (Codex has already copied them over). **5 differ**, and in every case the
main checkout's version is a stricter/more-integrated evolution of mine, not a competing design:

### 5.1 `Orbit.Web/Commercial/CommercialServiceRegistration.cs`
Mine refuses the JoPACC provider only when `environment.IsProduction()`. Codex's copy refuses it unless the
app is running in the exact `AreaMigrationTest` environment against the exact isolated database/instance name
— a strictly tighter guard (whitelist instead of blacklist). **No action needed; this supersedes mine.**

### 5.2 `Orbit.Web/Commercial/CommercialCheckoutService.cs`
Codex's copy adds an extra guard inside `ConfirmPendingAsync`: a JoPACC payment can only be confirmed while
connected to the isolated `ORBIT_JopaccSandbox_20261215` catalog. Mine has no such extra check (it didn't need
one, since my own provider-registration guard already made the scenario unreachable elsewhere). **Defense in
depth on top of mine; no action needed.**

### 5.3 `Orbit.Web/Areas/Admin/Controllers/AdminCommercialController.cs`
Codex's copy adds the matching extra guard to the `CheckJopaccStatus` admin action (same isolated-catalog +
provider-identity check). **Same pattern as 5.2; no action needed.**

### 5.4 `Orbit.Web/Data/OrbitAuthentication.cs`
Codex's copy adds several *more* isolated-catalog whitelist entries beyond mine: `TaskBPhase3RealAiDatabaseName`,
`TaskBPhase4IntegrationDatabaseName`, and — importantly — **`ConsolidationCommercialDatabaseName`
(`"ORBIT_Consolidation_Commercial_20261215"`)**, which is not an LocalDB instance that exists yet (checked via
`sqllocaldb info` — it does not). This strongly suggests Codex's consolidation plan is to combine the AI
workstream, the existing Phase 4 commercial system, and this JoPACC work into one shared isolated verification
catalog, rather than keeping three separate ones. My `JopaccSandboxDatabaseName` entry is present in both
copies, unchanged. **No action needed from this handover; flagged so the consolidation's destination catalog
is understood.**

### 5.5 `tests/CommercialSystemChecks/Program.cs`
Codex's copy already points at `ConsolidationCommercialDatabaseName` / `ORBIT_Consolidation_Commercial_20261215`
instead of the Phase 4-only catalog, and its `tables.Count == 12` assertion is already correct (independently
arrived at the same number I did). The only textual difference is that mine has an explanatory comment on that
line and Codex's doesn't — cosmetic only. **Note:** Codex's matching `tests/CommercialFixture/Program.cs` also
already points at the consolidated catalog, but (as of this check) does not yet seed a `CommercialCurrencyRate`
row — fine for the existing Phase 4 checks (which don't need one), but anything exercising the JoPACC path
against that consolidated catalog will need one seeded first, the same way `tests/JopaccSandboxChecks` does it
(`currencyRates.SetRateAsync(...)`, or a direct `CommercialCurrencyRate` insert in the fixture).

**Everything else (22 files, including every new JoPACC-specific file, the migration, the resource strings, and
the UI) is already present in the main checkout identically to the worktree.** There is no reconciliation work
needed there.

## 6. Isolated test artifacts left behind

- LocalDB instance + catalog `ORBIT_JopaccSandbox_20261215` — exists, migrated, and currently holds the state
  from the last `tests/JopaccSandboxChecks` run (one `Succeeded` Teacher Pro order from the console-script run,
  one activated Teacher Pro Annual subscription and its invoice from the browser walkthrough, a USD→JOD rate
  of `0.708`, and a couple of resolved/expired historical payments). Safe to drop and recreate at will — the
  fixture does `EnsureDeletedAsync` on every run.
- No server was left running; port 5541 was freed.
- Scratch build output under the session's own temp scratchpad directory — not part of the repo, nothing to
  clean up there on Codex's side.

## 7. Known Sandbox limitations (carried over from the completion report, §6)

- No dedicated provider-call audit table — JoPACC request/response pairs are logged via `ILogger` only
  (server-side, never relayed to the client), not persisted to a queryable table. Reasonable to add before any
  production rollout, not required for Sandbox.
- No webhook receiver, no use of JoPACC's "confirmation" endpoint, no refund execution — all intentionally
  disabled; see §8.
- The 15-minute pending-payment expiry window is a conservative default, not a documented JoPACC value.
- Settlement is resolved by an Admin manually (Admin → Commercial → Payments → Confirm/Mark failed), never
  automatically — because JoPACC's real status vocabulary isn't documented (only `"Accepted"` has ever been
  observed, and it is not proof of settlement).

## 8. Remaining production blockers (unchanged from Phase 1, reinforced by live evidence)

1. **Authentication to JoPACC** — completely unconfirmed; the sandbox accepted every call with no credential.
2. **Refund/reversal capability** — no evidence this exists in PIS v0.4.3 at all.
3. **Webhook/push-notification support** — unconfirmed.
4. **Full settlement-status vocabulary** — only `"Accepted"` has ever been observed.
5. **The sandbox's own validation is not fully deterministic** — the same request shape (money `amount` as a
   quoted string) was accepted once and rejected later demanding a number. This is itself evidence that further
   sandbox probing is not a substitute for JoPACC's own written API contract.
6. Production base URL, credentials, and onboarding process are all still unknown.

None of these block the Sandbox work that's done; all of them block any production go-live, which stays
structurally disabled (§3) until they're resolved and a separate go-live approval is given.
