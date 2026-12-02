# Code First continuation

## Configuration

Orbit.Web accepts only the exact catalog name ORBIT_Development, only in Development. SQL Server remains localhost with Windows integrated authentication. The existing Identity model, cookie, role and account-state checks are unchanged. No connection string or credentials were stored in appsettings. The Identity probe and account smoke script now accept the same catalog name. Prior catalog names in PROGRESS.md refer to historical runs.

## Creation and migration status

The read-only master check confirmed that ORBIT_Development did not exist. The authorized guarded script created it. The InitialIdentity forward SQL then failed at a filtered CREATE INDEX with SQL Server error 1934. The SQLCMD session had QUOTED_IDENTIFIER off. The migration transaction did not commit.

Read-only inspection found one table, dbo.__EFMigrationsHistory, with one primary-key index, no foreign keys and zero migration-history rows. No Identity tables were present. No domain migrations were generated or applied. No database was dropped or recreated, and no operation targeted the original ORBIT database.

The fresh-catalog script now sets QUOTED_IDENTIFIER ON before the EF SQL. It still rejects an existing catalog and must not be rerun against the current target.

## Verification

The Release solution build passed with zero warnings and errors. The Windows login connected to localhost and read catalog metadata. Identity reads and writes, browser authentication and registration, tenant isolation, and domain workflow tests are blocked until the initial migration is recovered. No privileged accounts were created.

## Recovery decision (historical)

The least-invasive recovery is to apply InitialIdentity in place using EF Core's SQL Server connection after rechecking that the catalog still contains only the empty migration-history table. This preserves the newly created catalog and leaves existing ORBIT catalogs untouched. The prepared fresh-catalog script is unsuitable for this recovery because the target already exists.

Database changes paused at the unexpected state. The user subsequently authorized in-place recovery. See the recovery results below.

## Recovery and registration foundation

The authorized recovery rechecked localhost via Windows authentication with the application environment set to Development. The exact target was ORBIT_Development. The only user objects were the empty dbo.__EFMigrationsHistory table and its primary key, with the expected nvarchar columns. EF Core 10.0.14 applied the existing InitialIdentity migration in place through OrbitIdentityContext. The creation script was not rerun.

Verified AspNetUsers, AspNetRoles, AspNetUserRoles, AspNetUserClaims, AspNetRoleClaims, AspNetUserLogins and AspNetUserTokens. They have seven primary keys, six enabled and trusted foreign keys, and seven secondary indexes. The secondary indexes include filtered unique RoleNameIndex and UserNameIndex and the existing nonunique EmailIndex. The history table records 20261110174047_InitialIdentity.

The next migration, [RegistrationFoundation](Orbit.Web/Migrations/20261110174947_RegistrationFoundation.cs), adds SubjectCatalog, UserProfiles, Students and Teachers. The models and Fluent mappings preserve the original nullable student and teacher account links, filtered unique user-link indexes, unique normalized subject code, nonblank and experience checks, sequential Guid defaults, timestamps and rowversion. All four new foreign keys use NO ACTION. Profile photo and teacher CV file columns and foreign keys are deferred to the Files migration. No school relationships or catalogue data were added.

Reviewed the generated forward SQL before applying it. It creates four tables, four secondary indexes and their constraints, then records the migration. It does not drop, alter, truncate or delete existing data. The Down path drops these four domain tables and was not used. Applied only to ORBIT_Development after verifying the exact catalog, eight existing tables and the single InitialIdentity history row.

Post-apply SQL inspection verified nine indexes including primary and alternate keys, four enabled and trusted NO ACTION foreign keys and fourteen trusted check constraints on the new tables. Both migrations are recorded as applied and EF reports no pending model changes. The Release solution build finished with zero warnings and errors. The existing Identity probe passed correct and wrong password checks, synthetic role membership and rowversion. A separate transactional SQL probe exercised inserts, linked reads and defaults across the four new tables. Both probes rolled back their synthetic records.

No controller, view, original frontend or Figma changes were needed for this batch. The original ORBIT database was untouched. Full MVC signup and school-scoped authorization were not tested. The new subject catalogue has no approved reference data. School registration still requires Schools, SchoolMemberships, SchoolLevels and SchoolRegistrationReviews. Review and migrate that group next, then load reviewed subject catalogue values and verify registration through the existing Identity handlers.

## Phase 3 · School registration foundation

Applied [SchoolRegistrationFoundation](Orbit.Web/Migrations/20261110175318_SchoolRegistrationFoundation.cs) after reviewing the EF-generated forward SQL and verifying that the exact localhost Windows-authenticated target was ORBIT_Development, with the prior two migrations and their 12 tables. The migration created four new tables and their indexes and constraints, plus the normal EF history row. It did not change or duplicate existing tables, delete data, or introduce cascading deletes. All six new foreign keys were verified enabled, trusted and NO ACTION. The four primary keys, membership uniqueness, school-first alternate keys and filtered one-pending-review index were verified in SQL Server. EF reports no pending model changes.

| Table | Purpose | Primary key | Foreign keys and relationships |
| --- | --- | --- | --- |
| Schools | A school institution, with independent identity, registration state and time zone. | Id | No foreign keys in this batch. Parent of levels, memberships and reviews. |
| SchoolLevels | The educational levels offered by one school. | SchoolId and LevelCode | SchoolId → Schools.Id, one school to many levels. |
| SchoolMemberships | Connects an Identity user to a school in a Manager, Teacher or Student role. The registering school account receives a Pending Manager membership. | Id | SchoolId → Schools.Id and UserId → AspNetUsers.Id. Both parents have one-to-many relationships to memberships. A school/user/role tuple is unique. |
| SchoolRegistrationReviews | Records a school's registration request and any later approval or rejection. | Id | SchoolId → Schools.Id and RequestedById and nullable DecidedById → AspNetUsers.Id. A school can have multiple historical reviews and at most one pending review. Pending rows have no decision metadata. |

The source SQL marks the one-active-school-per-teacher rule as provisional, so this migration does not enforce it. File-backed school logos and the Identity provisioning-school foreign key are deferred to reviewed follow-on migrations. They are outside the current signup flow.

[Seed-DevelopmentSubjectCatalog.sql](Seed-DevelopmentSubjectCatalog.sql) uses the six values and bilingual labels already offered by the original teacher-registration selector in registration/registration.js. The script is scoped to ORBIT_Development and inserts missing normalized codes without overwriting existing values. Two executions inserted six rows and then zero.

The existing AccountController now writes the school, pending manager membership, offered levels and pending review through EF within the same transaction as the Identity user and role. Student and teacher signup keep their established paths. No Razor, CSS, JavaScript, media, original frontend or Figma changes were made. The original ORBIT database was untouched.

### Verification

- Release build passed with zero warnings and errors. SQL Server recorded 20261110175318_SchoolRegistrationFoundation and the prior two migrations.
- [HTTPS registration probe](tests/school-registration-phase3.cjs) passed for one Student, one Teacher and two School accounts. It checked sign-in, secure cookies, the authenticated account route, persisted roles and profiles, teacher subject and experience, distinct Identity and school IDs, pending membership and review, and normalized deduplicated school levels.
- Duplicate email, an unknown teacher subject, a forged Admin registration role and missing antiforgery were rejected. Pending managers were denied access to their own and the other school's scope. A Student was denied school access and a School account was denied Admin review access.
- Approved-manager access, cross-school isolation between approved managers and the Admin approval workflow remain untested because no authorized Admin credentials were available. No privileged account was created. The four synthetic test records remain in ORBIT_Development under fixture tag c7617f42. Their generated password was not printed or stored in the repository.
- Next, use an authorized development Admin to verify approval and approved-manager isolation, then review the AcademicYears and school academic management migration.

## Phase 4 · Admin decisions and school isolation

### Development Admin provisioning · awaiting approval

The existing MVC application uses ASP.NET Core Identity with the Admin role. No standalone authorized provisioning command existed. The historical account smoke test inserted an Admin grant directly into SQL for a newly registered Student. That path was removed. The legacy full smoke test now requires credentials for a separately and explicitly provisioned development Admin, and no longer grants a role. It also still requires academic tables that are outside the current schema.

Added an explicit subcommand to Orbit.IdentityCheck. The command reuses the application's AddOrbitAuthentication service registration and Identity UserManager and RoleManager. It requires Development, the exact ORBIT_Development setting and an interactive terminal. It uses the existing localhost Windows-authenticated connection. It uses the reserved orbit-dev-admin@example.test username, reads the password twice without echo, refuses collisions, and creates the new account, the role if missing, and its grant in one transaction. The password is neither passed as an argument nor printed. The command is absent from web startup and cannot elevate an existing account.

After review and explicit approval, run from ORBIT-MVC in an interactive PowerShell terminal:

```powershell
$env:DOTNET_ENVIRONMENT = 'Development'
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Orbit__DevelopmentDatabase = 'ORBIT_Development'
dotnet run --project Orbit.IdentityCheck -- provision-admin
```

Enter the password when prompted. Use the printed development email with the existing /login page. Escape cancels password entry before any writes. The command was compiled and was not executed. A read-only count verified zero Admin grants in ORBIT_Development.

### Review workflow

The Admin-only review page displays school name, type, location, public contact, requester and submission date. Approve and reject require a trimmed reason of 1–500 characters, consistent with the original review form. Both routes retain Admin authorization and antiforgery. A single transaction records the decision, reason, reviewer and shared UTC timestamp, updates only the corresponding pending school, and transitions only the requesting user's pending Manager membership for that school. Approval activates it. Rejection sets the school to Rejected and removes the pending membership. Rejection is scoped to that registration, so it does not globally suspend the Identity account or affect unrelated memberships. Conditional writes reject stale or conflicting decisions with HTTP 409 and roll back if any expected row is missing.

SchoolAccess remains the shared server-side authority for academic endpoints and the scope probe. It requires the same school ID, Approved school state, Active Manager membership and no end timestamp. The management entry point uses the caller's membership list and denies forged IDs. No migration or schema change was needed.

### Verification and remaining blocker

- Release build passed with zero warnings and errors. The legacy smoke script passed Node syntax validation.
- The HTTPS registration probe created four new isolated accounts under tag fad36c65. Student, Teacher and both School sign-ins, secure cookies, and persisted roles passed. Pending managers were denied their own scope and the other school's scope. Direct forged management access and Student access were denied. Anonymous approval and rejection challenged for login. The signed-in non-Admin school account was denied both decision POSTs even with a valid antiforgery token. The review remained Pending. The registration antiforgery check passed.
- All four Phase 3 fixtures under tag c7617f42 remain. The four Phase 4 fixtures also remain. No privileged account or Admin grant was created. The original ORBIT database, frontend, Figma and media were unchanged.
- Authorized approval, rejection, duplicate/conflicting decision handling, antiforgery on an authenticated Admin decision, and isolation between approved managers are still unverified. The next step is explicit approval of the provisioning command, followed by isolated Admin HTTPS tests on new review records. Academic record writes additionally require the academic schema migration.

Modified Orbit.IdentityCheck/Program.cs, Orbit.IdentityCheck/DevelopmentAdminProvisioning.cs, Orbit.Web/Controllers/SchoolReviewController.cs, Orbit.Web/Views/SchoolReview/Index.cshtml, tests/account-smoke.cjs, tests/school-registration-phase3.cjs and this report.

### P1 provisioning repeat-safety fix

The original command generated a new username per invocation, so the collision check could not prevent a second privileged account. The command now always uses orbit-dev-admin@example.test, with no caller-supplied identifier. It refuses a pre-existing match and creates the user before creating or granting the Admin role. The shared transaction rolls back failed writes. Public signup reserves that address case-insensitively, and the smoke script now expects the fixed development username.

SQL Server already has the enabled, filtered unique UserNameIndex on dbo.AspNetUsers.NormalizedUserName WHERE NormalizedUserName IS NOT NULL from InitialIdentity. Identity normalizes the fixed username before inserting it. The unique key arbitrates concurrent attempts and does not cap the number of Admin accounts under other usernames. No EF model or migration change was required. EF reported no pending model changes.

Release build passed with zero warnings and errors. Rollback-only SQL tests used the exact reserved username on non-privileged rows. A duplicate insert was rejected and the failed transaction left neither the user nor the unrelated synthetic role. A competing SQL session could not insert while the first transaction held the reserved key. Both sessions rolled back. An HTTPS test confirmed public signup rejected a mixed-case spelling. A final read-only check found zero reserved users and zero Admin grants. The provisioning command itself was not executed, so end-to-end privileged sign-in remains unverified.

The singleton guard applies while the fixed username remains assigned. Manual database deletion or renaming can release the key. No application username-change path exists today. An existing conflicting row causes the command to fail closed and requires investigation rather than promotion or deletion.

Modified Orbit.IdentityCheck/DevelopmentAdminProvisioning.cs, Orbit.Web/Data/OrbitAuthentication.cs, Orbit.Web/Controllers/AccountController.cs, tests/account-smoke.cjs and this report. No database schema changes or persistent fixture writes occurred. The exact command remains `dotnet run --project Orbit.IdentityCheck -- provision-admin` with the Development settings documented above. Awaiting explicit approval before creating the account.

### Authorized Development Admin provisioning

The operator explicitly approved one account. A read-only preflight on localhost via Windows Authentication verified the exact ORBIT_Development catalog, no reserved user and zero Admin grants. The reviewed command ran in an interactive PowerShell window with DOTNET_ENVIRONMENT and ASPNETCORE_ENVIRONMENT set to Development. The operator entered the password at the no-echo prompt. A read-only postcheck verified exactly one reserved account, orbit-dev-admin@example.test, and exactly one Admin grant, assigned to that active account. No existing account or the original ORBIT catalog was modified. No password was captured in the report, shell command, or test log.

Prepared tests/school-review-phase4.cjs and tests/run-school-review-phase4.ps1 for the isolated HTTPS review checks. The PowerShell runner prompts securely and pipes the password into the local Node process for sign-in. The test only decides reviews it creates under a fresh random fixture tag.

The authorized HTTPS test completed successfully using three new School accounts under fixture tag db3a981b. It verified Admin sign-in and the secure HttpOnly Identity cookie, then confirmed a decision POST without antiforgery was rejected and a blank reason returned 400. The Admin approved two reviews and rejected a separate review. SQL verified each recorded decision, original reason, reviewer, timestamp, school state and requesting manager membership. Duplicate approval, approval after rejection and rejection after approval returned 409 without changing the original decisions.

Both approved managers received 204 for their own school access check and 200 for their own management page. Cross-school access checks, direct management URLs, forged IDs, and cross-school academic-year POSTs with valid antiforgery were denied. The rejected manager was denied their own school scope and direct management URL. The academic-year write test exercised authorization before table access. Successful academic writes remain outside this schema phase.

The first test-script launch was blocked by the host's Restricted PowerShell script policy before prompting. The retry ran the same runner in the interactive window without changing the policy. The test password was entered through the secure prompt and was not persisted or printed. The final database check verified one Admin grant, all eight earlier synthetic accounts, and only the three new test school decisions. No schema, original database, original frontend, Figma or media changes were made.

### Phase 4 verification closeout

Phase 4 passed the HTTPS Admin approval, rejection, duplicate decision and school-isolation tests described above. One reserved development Admin was verified. The two approved school fixtures had access only to their own schools, and the rejected fixture retained no management access. This is the verified baseline for Phase 5.

## Phase 5 · Academic Years

Applied [AcademicYearsFoundation](Orbit.Web/Migrations/20261110181400_AcademicYearsFoundation.cs) after verifying the exact ORBIT_Development target, 16 existing tables and three prior migration records. Reviewed the generated forward SQL before applying. It creates only dbo.AcademicYears, its constraints and indexes, and the EF history entry. There are no destructive forward operations. The original ORBIT database was not contacted by the migration.

AcademicYears belongs to Schools through required SchoolId with a trusted NO ACTION foreign key. Id is the nonclustered primary key. The school-first clustered alternate key (SchoolId, Id) supports later tenant-scoped relationships. (SchoolId, NormalizedName) is unique. The filtered unique SchoolId index applies only to Active rows. SQL enforces the three allowed states and a strictly increasing date range. New rows default to Upcoming and carry a SQL rowversion. A rollback-only probe confirmed the default, rowversion, one Active per school, and separate schools each holding their own Active year.

The existing MVC screen now reads and creates through the EF AcademicYear model. The controller retains its school authorization, serializable school lock, rowversion checks, overlap and normalized-name validation, confirmation and atomic activation/archival behavior. Updates now explicitly require one affected row. Upcoming years can be edited. Active date changes require confirmation and the active name stays read-only. Archived years are read-only. No delete endpoint was added because the existing workflow preserves records through archival. Razor, shared layout, CSS, JavaScript, original frontend, media and Figma were unchanged.

Release build passed with zero warnings or errors. EF reports no pending model changes. SQL confirmed the new migration record, one trusted foreign key, four trusted checks and the expected indexes. Grades and Sections remain absent.

Modified Orbit.Web/Data/AcademicYear.cs, Orbit.Web/Data/AcademicYearConfiguration.cs, Orbit.Web/Data/OrbitIdentityContext.cs, Orbit.Web/Controllers/AcademicYearsController.cs, the migration and snapshot, tests/school-review-phase4.cjs and this report.

The authenticated HTTPS rerun passed under fresh fixture tag 0ecb279e. It verified approved-manager creation, listing and Upcoming edits; malformed and equal dates; duplicate names and overlap; forged status input; missing confirmation; stale rowversion; confirmed Active date edits and immutable Active names; concurrent activation with exactly one success and one conflict; atomic rollover to Archived; archived edit/reactivation denial; antiforgery; RTL markup; and cross-school reads and writes, including an ID from another school submitted through the caller's own route. Admin approval and rejection also passed again.

The first HTTPS run reached successful year creation but the test harness failed decoding SQL Server rowversion. It now casts the value to binary(8) before formatting it as hex. The corrected run passed, and its log is .smoke-build/academic-years-phase5.log. Both runs' isolated fixtures were retained. The secure test runner supports -AcademicYears against the local HTTPS host on port 5228. No Classes & Sections work was started.

## Phase 6 · Classes & Sections

The approved SQL design has a school-wide grade registry and year-scoped sections. This phase preserves that structure. A grade can be reused in a later year without duplicating its identity. Section selection, filtering and mutations use the school and academic year. To prevent a registry rename from changing another year's displayed grade, editing is blocked if that grade already has sections in a different year.

Applied [ClassesSectionsFoundation](Orbit.Web/Migrations/20261110190806_ClassesSectionsFoundation.cs) only to ORBIT_Development after checking the exact catalog, 17 existing tables and four prior migration records. Forward SQL creates only Grades and Sections, their keys, indexes and checks, and the EF history record. SQL Server verified all four foreign keys as enabled, trusted and NO ACTION. Grades have a Guid primary key, a school foreign key, and unique school/name and school/ID keys. Sections have a Guid primary key, direct school foreign key, composite school/year and school/grade foreign keys, a unique school/year/grade/name key, and the original scoped alternate keys needed by later dependents.

The existing account layout, CSS, JavaScript, RTL behavior and navigation remain. The Sections Razor page now groups newest-first rows by grade, offers search and grade filtering, and adds grade edit and confirmed deletion controls. The existing standard-grade and batch-section flow, Arabic aliases, archived restrictions and school locks remain. New grade and section deletions require an active row, confirmation and a current rowversion. SQL foreign keys reject deletion of referenced records. Archived rows remain readable. The enrollment count query is scoped to effective placements and enrolled students, but the enrollment tables are intentionally absent in this phase, so the page displays unavailable and does not invent a count. Enrollment count accuracy and deletion against actual enrollment or assignment dependents cannot be verified until those schemas exist.

The Release build passed with zero warnings and errors, and EF reported no pending model changes. A rollback-only SQL probe rejected a section paired with another school's year, a section paired with another school's grade, and deletion of a grade referenced by a section. No probe records persisted. No Student Enrollment migration was generated or applied. The original ORBIT database, frontend, media and Figma were untouched.

Modified Orbit.Web/Data/ClassModels.cs, ClassModelConfiguration.cs and OrbitIdentityContext.cs; AcademicYearsController.cs and AcademicYearsController.Classes.cs; the Sections view; the migration, designer and snapshot; tests/school-review-phase4.cjs, tests/run-school-review-phase4.ps1 and this report.

Anonymous HTTPS GET and POST checks for the Classes & Sections page, section creation, grade save and section deletion all challenged for login. The first interactive runner completed the Admin and school-isolation checks under fixture tag dfe547c0, but Windows PowerShell splatted the mode flag as separate characters, so that run did not exercise Classes & Sections. The runner now splats a true argument array and Node rejects unrecognized flags. The corrected runner is open at the secure Admin prompt. Authenticated class CRUD, stale-write and theme/viewport assertions remain pending until that run completes.

### Phase 6 authenticated HTTPS verification closeout

The prior Classes & Sections log ended after the Academic Years PASS line and contained no Classes & Sections PASS or failure diagnostic. SQL showed that the run had reached class fixture writes under tag def14dba. The harness attempted to obtain antiforgery from a read-only Archived page, which intentionally renders no POST forms. The corrected test obtains the token from the same signed-in session's editable page and posts to the Archived route, so it verifies the server rejects the write rather than failing to prepare the request.

The Classes-only rerun passed under fixture tag 3dabb709. Setup used the existing Development Admin to approve two fresh School fixtures and create the minimum academic years needed. The Admin and Academic Years suites were not rerun. The saved log at .smoke-build/classes-sections-phase6.log contains two PASS lines covering authenticated HTTP and persistence assertions, then the complete Classes & Sections checks. Verified grade and section creation and rename, grouping and filtering, newest-first order, normalized duplicate prevention, stale/concurrent updates, dependent grade delete rejection, unreferenced deletion, archive/read-only behavior, year and school isolation, antiforgery, RTL, and Light/Dark Edge loads at 1440, 768 and 390 px. No FAIL lines appeared in the completed rerun.

Changes were limited to the test harness and this report. No new Admin was created, no migration was added or applied, and no existing fixture was removed. Postcheck found five applied migrations, ClassesSectionsFoundation as the latest, one Admin grant, and no StudentEnrollments table. Accurate nonzero enrollment counts and deletion against enrollment or assignment dependents remain for their respective schema phases. Student Enrollment work was not started in this verification turn.

## Phase 7 · Student Enrollment

Reviewed the original enrollment service, school student UI, approved SQL schema, existing Identity-backed student registration, and the MVC annual roster and placement editor. Applied [StudentEnrollmentFoundation](Orbit.Web/Migrations/20261110211911_StudentEnrollmentFoundation.cs) after checking the exact ORBIT_Development target, 19 existing tables and five prior migrations. The reviewed forward SQL created only the three enrollment tables, keys, checks and indexes, plus the migration history row. No destructive operation was present. SQL verified 11 enabled and trusted NO ACTION foreign keys and the filtered unique open-placement index.

| Table | Purpose and primary key | Foreign keys and scope |
| --- | --- | --- |
| SchoolStudents | Stable school roster record and student code, keyed by Id. | SchoolId → Schools; StudentId → existing Students. Unique per school/student and school/code. Student.UserId remains the existing one-to-one Identity mapping. |
| StudentEnrollments | Annual enrollment keyed by Id. | SchoolId → Schools; (SchoolId, AcademicYearId) → AcademicYears; (SchoolId, SchoolStudentId, StudentId) → SchoolStudents. Unique per school/year/student and school/year/roster record. |
| EnrollmentPlacements | Effective-dated section history keyed by Id. | School, year, enrollment and section use scoped foreign keys. ActorId → AspNetUsers. The self-reference to a previous placement must stay within the same enrollment and year. Grade is derived from the section and copied to the historical display snapshot. The database allows one open placement per enrollment. |

The existing annual Students roster now supports issuing a new Student Identity account and first placement in one transaction, searching by name or school code, status and section filters, newest-first pagination, and a school-scoped annual history view. The secure temporary password is generated in memory, returned only in the HTTPS POST success view with no-store, and copied with the Clipboard API. It is cleared when leaving the result page. Identity persists only the password hash and enforces first-login change through the existing handler. The plaintext is never returned by a roster, details or repeat issuance request. Existing email identities are not relinked or reset, and same-name school records require identity review. Upcoming years accept preparation and Archived years remain read-only. The prior placement editor retains its confirmation, reason, version checks and historical snapshots. Sections now display effective enrollment counts from persisted records. No CSS, shared JavaScript, media, original frontend, Figma or original database changes were made.

### Verification

- Release build passed with zero warnings and errors after fixing a Razor variable name that collided with a directive and a service parameter naming warning. EF reported no pending model changes. Six migrations are applied.
- Authenticated HTTPS fixture f7214604 passed Identity Student creation, profile and roster persistence, temporary password response/no-store, password absence from later pages, mandatory first-login change and rejection of the old password. It also passed duplicate and concurrent issuance, missing antiforgery, forged grade or section, current section counts including zero, dependent section delete and archive rejection, duplicate annual enrollment prevention, concurrent placement updates, linked historical intervals, search/filter, second page behavior, archived write denial, and cross-school/year isolation.
- SQL postcheck found two annual enrollments for the same test student, Second in section B after a move and Future in section A, with no duplicate identity. Browser checks passed RTL, Light/Dark, desktop/tablet/mobile and local assets. The secure runner supports -StudentEnrollment against HTTPS port 5230. Output is .smoke-build/student-enrollment-phase7.log.
- The fixture data was retained. The Clipboard API button was implemented but its interaction with the system clipboard was not automated. The test checked a second page with a small fixture rather than seeding enough accounts to exercise the full page-size boundary. A future reviewed account-link or school-transfer workflow must apply the original cross-school overlap rule when allowing an existing Identity account to be linked to another school. This phase does not add that linking workflow. TeachingAssignments remains absent.

Modified Orbit.Web/Data/EnrollmentModels.cs, EnrollmentModelConfiguration.cs and OrbitIdentityContext.cs; AcademicYearsController.cs and AcademicYearsController.Students.cs; Roster, IssuedStudent and StudentDetails views; the migration, designer and snapshot; the secure HTTPS runner and test script; and this report.

## Phase 8 · Teachers & Teaching Assignments

Reviewed the original teacher-account and consent UI, approved SQL schema, Identity Teacher model and existing MVC Subjects, Teachers and Teacher Details handlers. Applied [TeachingFoundation](Orbit.Web/Migrations/20261110212709_TeachingFoundation.cs) only to ORBIT_Development after confirming 22 existing tables, six prior migrations and no teaching or timetable tables. The reviewed forward SQL creates only the four teaching tables and their constraints/indexes plus the history row. No Identity, Student or existing table definitions were changed. SQL verified 14 enabled and trusted NO ACTION foreign keys and the filtered unique active assignment index.

| Table | Purpose and primary key | Foreign keys and scope |
| --- | --- | --- |
| SchoolSubjects | School subject adoption, keyed by Id. | SchoolId → Schools; optional CatalogSubjectId → SubjectCatalog. Unique school/name and filtered school/catalog adoption. |
| SchoolTeachers | Stable school roster record, keyed by Id. | SchoolId → Schools; TeacherId → existing Teachers. Unique school/teacher. Teacher.UserId retains the existing Identity relationship. |
| TeachingAssignments | Annual primary allocation, keyed by Id. | SchoolId → Schools. Composite school/year, school/year/section, school/subject and school/teacher keys prevent mixed scopes. One Active assignment per school/year/section/subject. |
| TeachingAssignmentHistory | Creation, retirement and replacement audit, keyed by Id. | SchoolId → Schools; scoped year and assignment keys; optional scoped replaced assignment; ActorId → AspNetUsers. |

Teachers uses the existing Arabic RTL account layout with search, newest-first order and a school-issued account form. Issuance uses Identity and a single transaction for the user, Teacher role, profile, teacher record and school roster record. The strong temporary password is shown only in the no-store HTTPS issuance response, using the existing Copy control. Pending First Login follows Identity's MustChangePassword. Removal deactivates the roster entry, preserves the Identity account and history, and refuses teachers with active assignments in a writable year. Archived years remain read-only. The existing Teacher Details assignment operations now run against the migrated schema. Replacements retire the previous assignment, create the replacement and record history under the school lock. The timetable dependency check only queries TimetableCells when that table exists. No Timetables migration was started.

The optional existing-account invitation, consent, decline, cancellation and retry workflow was not implemented. The approved AccountLinkRequests schema has an ownership-proof requirement and scoped target roster key. That workflow needs its own reviewed proof and recipient acceptance path. Account issuance rejects existing email identities, including the reserved Admin email, and never links by name or asks for another teacher's password.

Release build passed with zero warnings and errors. EF reports no pending model changes. The secure HTTPS runner supports -Teaching on port 5231. Modified the Teaching models and mapping, OrbitIdentityContext, AcademicYearsController.Teaching and TeacherRoster, the shared issued-credentials view and model, Teachers and TeacherDetails views, migration and snapshot, HTTPS runner and test script, and this report. Original database, frontend, Figma and media were unchanged.

### Phase 8 verification closeout

Authenticated HTTPS passed under fixture tag 5a849bec. The suite verified concurrent teacher issuance, persisted Teacher role and profile, one-time no-store temporary-password display, Pending First Login, forced password change, and no plaintext in teacher details. It verified school-roster search and safe deactivation, existing-account issuance rejection, archived write denial, subject adoption, forged foreign placement/subject rejection, primary-assignment conflict across teachers, active-assignment removal denial, concurrent replacement with one success and one conflict, preserved replacement history, stale removal rejection, antiforgery and role/tenant access denials. Anonymous teacher reads, issuance and assignment POSTs challenged for login.

Edge loaded teacher list and assignment details in Arabic RTL at 1440, 768 and 390 px in Light and Dark with no observed page errors or failed local assets. A separate rollback-only SQL probe rejected a cross-school subject and duplicate primary assignment. No probe writes persisted. The first two HTTPS attempts stopped on harness issues: an Arabic status was HTML-encoded, and the test attempted to read a token from an inactive roster detail page without a form. Both were corrected before the passing run. The synthetic school and teacher fixtures were retained.

The final log is .smoke-build/teaching-phase8.log. Seven migrations are recorded. AccountLinkRequests and TimetableCells are absent. No existing-account invitation/consent tests or timetable dependency integration tests ran. The Clipboard API button was reused and was not independently exercised. No Timetables work was started.

## Phase 8B · Existing Teacher Account Linking

Implemented a teacher-specific consent workflow over the existing Identity user, Teacher record and SchoolTeachers roster. It uses the supplied email as an exact normalized Identity username and confirms the matching email, Teacher role, active account and completed first-login change. Display names are not identifiers. The teacher signs in normally to accept or decline and never gives a password to the school. New pending invitations grant no roster entry or school rights. On acceptance, the same user and Teacher IDs are retained and only the school roster relationship is created.

The reviewed [TeacherLinkInvitations](Orbit.Web/Migrations/20261110213414_TeacherLinkInvitations.cs) migration adds one table with Id primary key, school/year scope, TeacherId, TargetUserId, RequestedById, decision actor/time, CreatedAt, Status and rowversion. Five foreign keys use NO ACTION, including the composite school/year key. A filtered unique index allows one Pending invitation per school/target user across years. State and decision constraints require the intended user to be the actor for approval or decline. The database's existing school/teacher uniqueness protects accepted roster links.

The legacy generic AccountLinkRequests proposal requires a student or teacher roster ID even before consent and adds proof-token fields. This narrower table avoids creating a provisional duplicate Teacher or exposing an unapproved roster relationship. It implements the invitation rules from the original teacher-consent service without inventing proof-token delivery or an expiration duration. Request/decision rows are retained for audit. Manual corrections or account reassignment remain outside this flow.

Only approved active managers can send and cancel invitations. The recipient inbox is filtered by authenticated Identity ID. Approval rechecks account/role eligibility, the original Teacher mapping, requester authority, school/year validity and roster uniqueness. All state changes take the same school-row lock and transaction as roster management. Decisions require the current invitation rowversion. Archived years reject invitation creation and approval, while cancellation and decline can close a request. Existing inactive roster entries are not silently reactivated. Decline and cancellation allow a new invitation with a new ID. The provisional one-school-per-teacher restriction in the SQL reference remains unenforced.

Added the manager invitation page under the year-scoped Teachers interface and the recipient page under Account. The existing RTL account layout, themes and styles are reused. No original frontend, media, Figma or original database was changed. No Timetables work was started.

The exact ORBIT_Development baseline had 26 tables and seven migration records. The additive forward SQL created only the invitation table, constraints, indexes and EF history row. SQL verified all five foreign keys enabled/trusted with NO ACTION and the pending unique index. Release build passed with zero warnings and errors. EF reported no pending model changes. The secure runner supports -TeacherLinks on HTTPS port 5232.

Modified Orbit.Web/Data/TeacherLinkInvitation.cs, OrbitIdentityContext.cs, Controllers/TeacherLinksController.cs, Views/TeacherLinks/SchoolInvitations.cshtml and Inbox.cshtml, Views/AcademicYears/Teachers.cshtml, Views/Account/Profile.cshtml, the migration and snapshot, secure test runner and test script, and this report.

### Phase 8B verification closeout

Authenticated HTTPS passed under fixture tag 9e5d0259. Verified invitation creation by an approved manager, exact Identity target, no roster grant while pending, rejection of unauthorized recipient and foreign manager actions, decline and cancellation, retry with a new invitation, duplicate prevention, concurrent approval with one success and one conflict, stale decisions, archived year guards and antiforgery. SQL and HTTPS verified that acceptance created one Active roster relationship, preserved the existing Teacher and Identity IDs and left the password hash unchanged. The fixture retained one Approved, one Declined and three Cancelled invitations.

Edge verified both invitation pages in Arabic RTL, Light and Dark, at 1440, 768 and 390 px with no observed page errors or failed local assets. See .smoke-build/teacher-links-phase8b.log. Eight migrations are recorded. No Timetables schema was created. The phase has no verification blocker. Out-of-band proof links, email delivery, request expiration and administrator account reassignment are outside this workflow.

## Phase 9 — Timetables

Added the year-scoped manager route /schools/{schoolId}/academic-years/{yearId}/timetables and linked it from each academic year. The builder shows one selected section, with a separate draft and published grid. It uses the original numbered-period grid styles and the existing MVC school shell, appearance settings and RTL layout. Sunday through Thursday each have seven numbered periods. Empty periods are valid. The period dialog offers both keyboard selection and drag-and-drop with an explicit apply step. Preview reflects unsaved edits. Publishing requires a saved draft, explicit confirmation and an Active year. Upcoming years allow drafts. Archived years and sections are read-only.

### Data and migration

Applied 20261110214254_TimetableFoundation using OrbitIdentityContext on localhost, Windows Authentication, Development and ORBIT_Development. Before application, SQL reported 27 tables, eight migrations and no timetable or legacy period tables. Reviewed the forward script at .smoke-build/timetable-foundation.sql. It creates three tables with keys, checks and indexes and inserts the EF history row. SQL confirmed 30 tables, nine migration history entries, and all five new foreign keys enabled, trusted and NO ACTION. EF reported no pending model changes.

| Table | Purpose and relationships |
| --- | --- |
| TimetableRevisions | Stores draft and publication snapshots. Guid Id is the PK. The composite school/year/section FK references Sections and SavedById references AspNetUsers. A filtered unique index permits one current draft and one current publication per section. Earlier snapshots retain their cells and actor/time. |
| TimetableCells | Stores occupied slots and display names at save time. Guid Id is the PK. Composite FKs tie each cell to its exact scoped revision and its exact TeachingAssignment, including section, subject and school teacher. Unique revision/day/period and day/period range checks enforce the grid. |
| PublishedTimetableOccupancy | Projects current published slots for conflict enforcement. The PK is school/year/section/day/period. A composite FK references the exact timetable cell and a unique school/year/teacher/day/period index enforces teacher exclusivity across sections. |

The write path uses the existing school lock inside a serializable transaction. It rechecks ownership, exact active assignments, conflicts with current drafts and published commitments, and the revision submitted by the page. Draft edits leave the published grid and occupancy intact. Publication replaces occupancy and advances the current snapshot within one transaction. Copy requires confirmation and resolves subjects against the destination section's active assignments. The original legacy timed records are browser-local. Phase 9 imports none and infers no numbered slots from them.

### Files

- Orbit.Web/Data/TimetableModels.cs and OrbitIdentityContext.cs
- Orbit.Web/Migrations/20261110214254_TimetableFoundation.cs, its Designer file and OrbitIdentityContextModelSnapshot.cs
- Orbit.Web/Controllers/AcademicYearsController.Timetables.cs
- Orbit.Web/Views/AcademicYears/Index.cshtml, Timetables.cshtml and _TimetableGrid.cshtml
- Orbit.Web/wwwroot/timetables.css and timetables.js
- tests/school-review-phase4.cjs and tests/run-school-review-phase4.ps1
- CODE-FIRST-CONTINUATION.md

### Verification

- Release build passed with zero warnings and errors. Node syntax checks passed.
- Authenticated HTTPS passed for draft save/edit, empty periods, copy of an empty draft, conflicting copy rejection, exact assignment validation, stale draft rejection, double-booking, explicit publication confirmation, concurrent publication (one success and one conflict), history, publication consistency, Upcoming and Archived restrictions, cross-school access, forged section IDs, anonymous and Teacher denial, and antiforgery.
- Edge passed in Arabic RTL, Light and Dark at 1440, 768 and 390 px. The run exercised keyboard editing and swapping, desktop drag-and-drop, preview, the mobile day picker, overflow and local requests. The first run exposed a dialog timing bug. Applying the edit during dialog form submission fixed it and the full rerun passed.
- Final log is .smoke-build/timetables-phase9.log, fixture tag 45dab8bf. Run tests/run-school-review-phase4.ps1 -Timetables against the Development app at https://localhost:5233. The existing Admin password is read through the secure interactive prompt. Test data uses isolated synthetic schools and a teacher account.

The requested manager workflow passed verification. Visual checks covered layout and interactions and did not include pixel comparison to the full original browser-local workspace. The original scheduling assistant, weekly requirements, teacher availability, teacher change requests, member timetable views, legacy reconciliation and a UI for inspecting prior revisions are outside this implementation. Published snapshots are retained in SQL. No next academic module was started.

## Phase 9B — Published Timetable Views

Added read-only published timetable links to the existing Teacher and Student dashboards. The shared Arabic RTL view reuses the numbered grid styles, mobile day picker and existing appearance settings. It presents Sunday through Thursday, seven periods per day, with explicit empty periods. Teachers see subject, teacher and section for their own entries. Students see subject and teacher for the section resolved from enrollment. The dashboard links and timetable return links use the existing routes.

### Authorization and data

- Both GET actions require the corresponding ASP.NET Core Identity role and use the signed-in Identity user ID. Responses are private and no-store.
- Teacher access requires an approved school, active roster membership and the exact active teaching assignment. Upcoming years are excluded. Archived teaching schedules remain readable while that membership and assignment are valid.
- Student access requires an approved school, enrolled membership and enrollment in an Active year, and exactly one currently effective placement in an active section and grade. Archiving the year ends student timetable access under the existing student access rules.
- School and year query parameters select only from eligible contexts. An unavailable context returns 404. Section query parameters return 400. No editing or publication routes are exposed through these views.
- The queries use current published revisions and their exact scoped cells. The revision read holds its SQL locks through the query, so a publication switch cannot expose an intermediate revision state. Draft rows do not enter the member projection.
- Reused TimetableFoundation, roster, assignment and enrollment tables. No migration or database schema change. EF reports no pending model changes and ORBIT_Development has nine applied migrations.

### Modified files

- Orbit.Web/Controllers/PublishedTimetablesController.cs
- Orbit.Web/Views/PublishedTimetables/Index.cshtml
- Orbit.Web/Views/TeacherWorkspace/Dashboard.cshtml and Orbit.Web/Views/Student/Dashboard.cshtml
- tests/school-review-phase4.cjs and tests/run-school-review-phase4.ps1
- CODE-FIRST-CONTINUATION.md

### Verification

Release build passed with zero warnings and errors. Run tests/run-school-review-phase4.ps1 -PublishedTimetables against the Development HTTPS app on localhost port 5234. The runner prompts for the existing Development Admin password and creates only isolated synthetic school and member fixtures. Output is .smoke-build/published-timetables-phase9b.log.

The first run passed the member publication and Edge assertions, then stopped on an intermittent drag assertion in the separate Phase 9 manager grid before the archived-member assertion. The focused Phase 9B rerun (fixture 1351f941) passed all member and manager HTTP assertions. It verified both dashboards in Edge Arabic RTL, Light and Dark at 1440, 768 and 390 px with no observed browser exceptions or failed local requests. It verified archived Teacher access and loss of Student access, draft invisibility, publication updates, empty periods and exclusion of a published lesson from another section. This rerun retained manager HTTP checks and skipped the separate manager browser suite.

Historical revision browsing and browser-local legacy schedules remain outside these views. Edge checks verify responsive rendering, navigation and the mobile day picker. They do not establish pixel parity with the original browser-local dashboard. No subsequent academic module was started.

## Phase 10 — Educational Channels Foundation

Implemented private school-managed educational channels based on the existing teacher ownership, shared-section and historical-read rules. The teacher creates a channel from approved assignments for one subject in one Active school year and can edit its name and description. An approved manager can transfer ownership only to a teacher assigned to every targeted section. Transfer requires confirmation and a reason and records an audit row. School, subject, year and section targets are fixed at creation.

Teachers need active school roster membership and valid assignments for every target to read an owned channel. Student access is derived from the Identity-linked annual enrollment, school roster and effective placement. Shared channels are visible to students in any eligible target section. Placement changes affect subsequent reads without materializing membership. Archived reads require the existing verified historical relationship and all writes require an Active year. School channel membership has no manual join, add or remove action. Manager reads and mutations require approved school membership. School-scoped writes share the existing serializable school lock, and edits and transfers also verify the SQL rowversion.

### Schema and migration

Applied 20261110222422_EducationalChannelsFoundation using OrbitIdentityContext on localhost, Windows Authentication, Development and ORBIT_Development. The preflight found 30 tables, nine migrations and no channel tables. The reviewed forward SQL at .smoke-build/educational-channels.sql creates four tables, their keys and indexes, and the migration history row. SQL verified 34 tables, ten applied migrations and 12 enabled, trusted NO ACTION foreign keys. EF reported no pending model changes.

| Table | Keys and relationships |
| --- | --- |
| Channels | Guid Id PK. OwnerUserId references Identity. School/year and school/subject FKs scope private school channels. StandaloneSubjectId references SubjectCatalog for the existing independent category. Rowversion protects edits. A filtered unique index prevents duplicate active school channels with the same subject and identical target set. |
| ChannelSections | ChannelId and SectionId form the PK. Composite FKs tie each target to its exact school/year section and exact school/year/channel/subject. The migration declares the latter FK explicitly against the nullable, unfiltered unique channel scope index. |
| ChannelOwnershipHistory | Guid Id PK, with FKs to the channel and the previous owner, new owner and actor in Identity. Records reason and timestamp. |
| ChannelMemberships | ChannelId and UserId form the PK with NO ACTION FKs to Channels and Identity. Supports the existing independent-channel reader contract. School membership is derived and creates no rows in this table. |

### Modified files

- Orbit.Web/Data/ChannelModels.cs, SchoolChannelAccess.cs and OrbitIdentityContext.cs
- Orbit.Web/Controllers/SchoolChannelsController.cs and Orbit.Web/Program.cs
- Orbit.Web/Migrations/20261110222422_EducationalChannelsFoundation.cs, its Designer file and OrbitIdentityContextModelSnapshot.cs
- Orbit.Web/Views/SchoolChannels/Index.cshtml, Details.cshtml and _ChannelLayout.cshtml
- Orbit.Web/Views/Account/SchoolManagement.cshtml, LearningWorkspace/TeacherStudio.cshtml and Student/Dashboard.cshtml
- tests/school-review-phase4.cjs, tests/run-school-review-phase4.ps1 and this report

### Verification

Release build completed with zero warnings and errors. The development HTTPS runner is tests/run-school-review-phase4.ps1 -SchoolChannels -TimetableDragRerun. It uses isolated synthetic fixtures and a secure prompt for the existing Development Admin password. Phase 10 and the separate Phase 9 rerun write separate logs.

- PASS, Phase 10 authenticated HTTPS (fixture 306ddc38). Concurrent requests for the same shared targets returned 302 and 409. Duplicate assignment IDs returned 400. Unknown assignment IDs returned 404. The school, teacher and student lists and details enforced their scopes. A section move revoked the old section channel, granted the new section channel, and preserved the shared channel. Retiring assignments revoked the original owner's access. Transfer failed until the replacement held every assignment and then wrote one audit row. Concurrent edits returned 302 and 409. Archived views remained readable and writes returned 409. Authorization and antiforgery checks passed. No explicit school membership rows were created.
- PASS, Phase 10 Edge. Teacher, student and manager list and detail at 1440, 768 and 390 px in Arabic RTL, Light and Dark. No overflow, page exceptions or failed local requests were observed. Log is .smoke-build/school-channels-phase10.log.
- PASS, separate Phase 9 manager rerun (fixture 9fdfde3f). The previously intermittent drag-and-drop assertion passed in the Edge manager suite along with keyboard swapping, preview and responsive checks. This result is independent of the Phase 10 gate. Log is .smoke-build/timetables-phase9-drag-rerun.log.

### Remaining scope

The foundation uses existing MVC appearance, cards and navigation. Pixel parity with the original browser-local channel hub is unverified. Independent-channel provisioning, browser-local channel import, timetable-channel linking, posts and per-post targeting, media changes, assignments, submissions and evaluations were outside this phase.

## Phase 11 — Educational Assignments

Teachers can create a draft inside a school channel, edit its title, instructions, deadline and target sections, publish the saved draft, and close a published assignment. Channel, school, year and subject are inherited from the authorized channel. Targets must belong to that channel. The channel owner must still hold the teaching assignments required for every channel target. The current eligible owner can maintain assignments after an audited channel transfer. The original creator remains recorded. The UI uses the channel layout, Arabic RTL and the existing Light and Dark styles. Lists are newest-first.

Student listing and detail require a Published assignment and a match between its target and the student's effective annual placement under the Phase 10 access rules. Draft and Closed assignments are hidden from students. An archived year preserves verified historical read access. All writes require an active channel and year, Identity Teacher role and antiforgery. The serializable school lock coordinates assignment updates with channel transfers, teaching assignment changes and year activation. SQL rowversion rejects stale edits, publication and closure. Deadlines are entered in Asia/Amman and persisted as UTC datetimeoffset. Publishing requires a future deadline.

### Schema and migration

Applied 20261110232718_EducationalAssignmentsFoundation via OrbitIdentityContext only to ORBIT_Development on localhost using Windows Authentication. The reviewed forward script at .smoke-build/educational-assignments.sql creates two tables, their constraints and indexes, and the migration history row. Preflight found 34 tables and ten migrations. After application SQL reported 36 tables, eleven migrations and four enabled, trusted NO ACTION foreign keys. EF reported no pending model changes.

| Table | Keys and relationships |
| --- | --- |
| EducationalAssignments | Guid Id PK. CreatedById references Identity. The composite school/year/channel/subject FK references the existing unfiltered channel scope index. The alternate Id/ChannelId key scopes targets. Checks enforce state/timestamp consistency and nonblank text. A rowversion protects writes. |
| AssignmentSections | AssignmentId and SectionId form the PK. The assignment/channel FK requires the same parent channel. The channel/section FK limits each target to an existing channel section. |

### Modified files

- Orbit.Web/Data/EducationalAssignment.cs, SchoolChannelAccess.cs and OrbitIdentityContext.cs
- Orbit.Web/Controllers/EducationalAssignmentsController.cs
- Orbit.Web/Migrations/20261110232718_EducationalAssignmentsFoundation.cs, its Designer and OrbitIdentityContextModelSnapshot.cs
- Orbit.Web/Views/EducationalAssignments/Index.cshtml, Details.cshtml and _DraftFields.cshtml
- Orbit.Web/Views/SchoolChannels/Details.cshtml
- tests/school-review-phase4.cjs, tests/run-school-review-phase4.ps1, PROGRESS.md and this report

### Verification

Release build completed with zero warnings and errors. The Development HTTPS test runner is tests/run-school-review-phase4.ps1 -EducationalAssignments -TimetableDragRerun against localhost port 5236. It prompts for the existing Development Admin password and creates only isolated synthetic fixtures. Phase 10 checks run on the Phase 11 host as part of the assignment suite. The timetable regression runs separately against the same host.

- PASS, Phase 11 authenticated HTTPS (fixture 9c6a073c). Covered draft creation and editing, publication and closure, invalid deadlines and section targets, concurrent edit (302 and 409), stale version rejection, publication state restrictions, student list/detail visibility, cross-school Student and School denials, forged assignment/channel IDs, placement changes, immediate loss of former owner access after assignment retirement, archived read-only, authorization and antiforgery.
- PASS, Phase 11 Edge. Teacher and Student lists and details at 1440, 768 and 390 px in Arabic RTL, Light and Dark. Keyboard navigation worked. No overflow, browser exceptions or failed local requests were observed.
- PASS, Phase 10 regression on the Phase 11 host. Verified channel management, ownership and placement changes, and Teacher, Student and manager responsive checks. Assignment and channel results share .smoke-build/educational-assignments-phase11.log.
- PASS, Phase 9 manager timetable regression on the Phase 11 host (fixture c0b2118a). Verified the HTTPS draft and publication workflow, restrictions and Edge grid interactions including drag-and-drop. Log is .smoke-build/timetables-phase11-regression.log. The separate Phase 9B member timetable suite was not rerun.
- PASS, anonymous HTTPS assignment routes redirected to login. SQL verified both table PKs, the scoped alternate key, four trusted NO ACTION foreign keys, and both trusted assignment check constraints.

### Scope and next phase

The existing MVC app has no secure attachment upload/download infrastructure, so assignments have no attachment controls. Pixel parity with the original browser-local UI was outside these checks. Submissions, grading and evaluations were not started. Phase 12 remains subject to explicit approval.

## Phase 12 — Student Assignment Submissions

The assignment details show each eligible student's own submission status. Students can submit text with optional attachments, edit text and attachments before the Amman deadline, and view their own receipt. An initial submission after the deadline stays marked Late. A published assignment stays open after its deadline until the teacher closes it. Closure and archived years block writes. A student who loses targeted placement also loses access to the submission. Currently authorized teachers retain access to historical submissions in their channels and can see student names, times, Late status, and attachment counts.

The write path reuses the serializable school lock and placement checks. A unique assignment/student index and rowversion protect duplicates and stale edits. The scoped foreign keys bind submissions to the assignment and annual enrollment, and attachments to the submission owner. Private SQL varbinary storage uses random GUIDs for attachment identifiers and commits bytes and metadata atomically with the submission. Downloads stream through the authorized action with attachment disposition and no-store headers. Uploads validate filename extension, MIME type and signature. Validation does not scan for malware or inspect document contents.

Configure Orbit:SubmissionUploads with FileCount, FileBytes, TotalBytes and RequestBytes. Defaults are 4 files, 5 MiB per file, 16 MiB total attached data and a 17 MiB multipart request. The request configuration is capped at 25 MiB.

### Migration and verification

Reviewed and applied the forward SQL for 20261111161313_StudentAssignmentSubmissions on localhost (DESKTOP-2SGK0CA), catalog ORBIT_Development, using Windows Authentication and a same-connection database and migration-baseline guard. The script adds AssignmentSubmissions, SubmissionAttachments, a scoped key on EducationalAssignments, and supporting indexes. SQL verified all three new foreign keys are enabled, trusted and NO ACTION. EF reported zero pending model changes.

Release build passed with zero warnings and errors. After building, run node tests/student-submissions-phase12.cjs from ORBIT-MVC with the local SQL Server, HTTPS development certificate, Playwright and Edge available. The runner starts its own HTTPS host, verifies the database target, creates GUID-scoped fixtures and cleans them up.

- PASS, HTTPS creation and updates, first-submit Late classification, closure and archive restrictions, Draft denial, competing creates and edits, stale versions, antiforgery, school and section isolation, and placement and teacher access revocation.
- PASS, PDF/JPEG/PNG/WebP, invalid extensions, spoofed MIME, wrong signatures, count and size limits, filename sanitization, download bytes and safe headers, and forged IDs and unauthorized downloads.
- PASS, Edge Arabic RTL at 1440 and 390 px in Light and Dark. Targeted Phase 10 channel access and Phase 11 publication, closure, and visibility regressions passed.
- PASS, the production deadline comparison with instants one tick before, exactly at and one tick after the deadline. The HTTPS suite covered before and after. The original broader Phase 10 and 11 runner was not rerun because it leaves its database fixtures behind.
- PASS, isolated fixture cleanup.

Phase 13 will require grading and evaluation rules, additive persistence for scores and feedback, teacher review and release controls, private student results, and authorization and regression coverage.

## Phase 13 — Assignment Grading, Feedback and Evaluation Release

Assignment maxima use decimal(7,2), from 0.01 to 10,000 inclusive. Existing assignments and new assignments without an explicit maximum default to 100. Only assignment drafts can change the maximum. Scores range from zero through the assignment maximum, inclusive, with two decimal places.

Each submission has at most one current evaluation. Saving changes creates or updates a working draft. Explicit confirmation releases the saved revision. Editing a published evaluation creates a draft correction and keeps the prior release visible to the student. Release and correction audit rows are the published snapshots. Evaluation and audit writes share the serializable school lock and transaction. A stale rowversion or concurrent create/release returns HTTP 409. Archived contexts allow historical reads and reject grading writes.

The application treats audit rows as append-only. SQL denies UPDATE and DELETE to public, subject to SQL Server's privileged owner/sysadmin behavior. The audit stores revision, actor, UTC time, action, and old/new score, feedback and state. Teachers see audit history only in currently authorized channels. Student views project released fields only and recheck ownership and placement. School managers require current approved membership and see a read-only school overview filtered by academic year, section at submission, evaluator, assignment and working status. While a draft correction exists, the overview also shows the last released result.

### Migration and verification

Reviewed the forward SQL for 20261111164400_AssignmentEvaluationRelease and applied it with a same-connection identity and baseline guard on localhost (DESKTOP-2SGK0CA), ORBIT_Development, using Windows Authentication. All four existing assignments were preserved and backfilled to 100. SQL verified four enabled, trusted NO ACTION foreign keys and both audit write denies. EF reported no pending model changes.

Release built with zero warnings and errors. After building, run node tests/student-submissions-phase12.cjs --evaluations from ORBIT-MVC. The runner uses the local HTTPS development certificate, Playwright, Edge and a privileged local SQL connection for cleanup of its own audit fixtures.

- PASS, score boundaries and precision, maximum validation and locking after publication, draft edits, explicit release, corrections, stable student results, private audit and UTC actor history.
- PASS, duplicate and concurrent evaluations/releases, stale publication, forged IDs, overposting, antiforgery, cross-school access, student ownership, teacher and school manager revocation, and archived read-only behavior.
- PASS, Edge Arabic RTL Light/Dark at 1440 and 390 px for student, teacher and manager. Targeted Phase 11 and 12 regressions covered publication, closure, submissions and private attachment access. Targeted Phase 10 channel access also passed. The run cleaned up its own synthetic schools and accounts.

A follow-on reporting phase could define how released assignment grades contribute to school report cards and verify access to any resulting exports.

## Phase 14 — Academic Monitoring

School management, academic years and teacher channels link to the persistent Arabic RTL monitoring overview. Managers require current approved school membership. Teachers require an active teaching assignment in the record's year and section, and in its subject when present. Teachers choose a valid teaching assignment when creating a record. Managers may record section-wide observations without a subject. Creation requires one verified effective placement in an active academic context. The original placement, kind, creator and creation time remain attached to the record when it is edited. Authorized teacher creators and school managers can edit. The same transaction persists each create/edit and its before/after audit. Archived contexts preserve authorized historical reads. Students and platform Admin receive no academic monitoring permission by role alone.

Attendance classifications are Present, Absent and Late. Behavior classifications are Positive, Concern and Neutral and carry no disciplinary action. Performance and general notes are descriptive. Lists are newest first with 25 records per page. Bulk hiding and correction were outside this workflow.

### Statistics

One opportunity is one published or closed assignment paired with an enrollment effective at publication and a single effective placement in one of the assignment's target sections. Students who joined a target later are outside that cohort. Submission rate is submitted opportunities divided by opportunities. Late rate is late submissions divided by submitted opportunities. Grade average is the arithmetic mean of the latest released score divided by its assignment maximum, shown as a percentage. Draft corrections do not enter the average. A dash indicates an empty denominator or absence of released evaluations. The year, grade, section, subject and assigned teacher filters constrain the available data, with teacher access scoped to the current section and subject. The record-type filter affects only the record list.

### Migration and verification

Reviewed and applied 20261111172341_AcademicMonitoring on localhost (DESKTOP-2SGK0CA), ORBIT_Development, using Windows Authentication and a same-connection identity and baseline guard. The migration adds two tables and a scoped placement key. SQL verified five trusted NO ACTION foreign keys. Audit rows are append-only in EF, with SQL denying UPDATE and DELETE to public. Privileged SQL maintenance remains possible. EF reported no pending model changes.

Release built with zero warnings and errors. The guarded test command is node tests/student-submissions-phase12.cjs --monitoring. HTTPS verified all four record types, manager and teacher permissions, isolation, forged inputs, antiforgery, audit and concurrency, archival and revocation, newest-first pagination, empty statistics and normalized releases across mixed maxima. Edge passed Arabic RTL Light/Dark at 1440 and 390 px. Targeted Phase 11–13 regressions and owned fixture cleanup passed.

## Phase 15 — Student Promotion and Graduation

The school management and academic-year screens link to a paged RTL workflow for approved managers. The source is Active and the destination is a same-school Upcoming year that starts after the source ends. Students require an enrolled school membership, open annual enrollment and one effective placement in an active section and grade. Promotion resolves the unique active grade at the next numeric level. Repeat keeps the same grade, with an explicit section in either case. Grade 12 defaults to Graduate, which records a school-specific graduation without a new enrollment. Enrollment in a later year at the same school requires revoking any active graduation. Exclude creates no enrollment.

The 40-student preview performs no writes. A protected ticket binds selected decisions, relevant data, school and actor for 20 minutes. Execution rechecks manager access, eligibility, versions, overlapping enrollments and destination sections under the serializable school lock. A successful retry returns the existing batch. One decision per source enrollment prevents overlapping batches. Execution records the original source placement and target placement where applicable. It leaves source enrollment and year lifecycle intact.

A correction requires a reason and confirmation while the destination is Upcoming. Corrections append a record and retain the original decision. They withdraw and close an untouched upcoming enrollment and placement, revoke a graduation, or record cancellation of an exclusion. Changed placements, later enrollments and dependent assignment, submission or monitoring data block automatic withdrawal. A correction does not automatically reopen the source decision or reactivate a withdrawn enrollment. Historical access continues through the existing enrollment and placement rules.

### Migration and verification

Applied the reviewed additive migration 20261111174254_StudentPromotionAndGraduation on localhost (DESKTOP-2SGK0CA), ORBIT_Development, using Windows Authentication and a same-connection identity and baseline guard. SQL verified eight trusted NO ACTION foreign keys and UPDATE/DELETE denies on the three append-only tables. EF reported no pending model changes.

Release built with zero warnings and errors. Run node tests/student-submissions-phase12.cjs --promotions. HTTPS covered all four outcomes, explicit destinations, duplicate and invalid selections, stale previews, concurrent batches, idempotent retry, source-history preservation, graduation and revocation, withdrawal, correction reasons and downstream dependency blocking. Manager, pending manager, teacher, student and cross-school authorization checks passed. Edge passed Arabic RTL Light/Dark at 1440 and 390 px. Academic-year, enrollment and targeted Phase 14 regressions passed, and the runner cleaned up its own fixtures.

## Phase 16 — Recruitment, Applications, Interviews and Meetings

The existing Jobs and teacher Applications routes now use SQL-backed data. Approved managers access opportunities from School Management. Drafts are private. Published opportunities at approved schools are discoverable, and closed opportunities remain available to managers and their applicants. Jobs support FullTime and PartTime. Drafts and published jobs can be edited. Closure is final. An active registered teacher with a name and qualification can apply once per job with explicit consent. The application retains a snapshot of the shared professional fields and moves from Pending through optional Review or Shortlisted to terminal Accepted or Rejected.

Recruitment interviews are linked directly from the Meetings list and application details. Legacy no-ID Meetings navigation leads eligible users to this list. Learning-meeting lookups with IDs retain their existing path. Managers can schedule multiple interviews per application, reschedule or cancel with a reason, and mark an interview complete after its end. The workflow checks real applicant overlap across schools. It has no separate interviewer or room allocation. Time input and display use Asia/Amman and storage is UTC. Online sessions use HTTPS links shown to authorized viewers while scheduled. A final application decision can happen immediately and cancels all scheduled interviews with individual audit entries in the same transaction. Acceptance creates no roster or employment assignment.

### Migration and verification

Reviewed and applied 20261111184457_RecruitmentAndInterviews on localhost (DESKTOP-2SGK0CA), ORBIT_Development, using Windows Authentication and a same-connection identity and baseline guard. SQL verified nine trusted NO ACTION foreign keys, unique teacher/opportunity applications and audit UPDATE/DELETE denies for ordinary users. EF reported no pending model changes. Opportunity, application and interview writes use rowversion checks where applicable and append-only audited transitions.

Release built with zero warnings and errors. Run node tests/student-submissions-phase12.cjs --recruitment. The guarded HTTPS suite passed lifecycle, role and tenant scope, anonymous and pending-account access, first-login restrictions, revoked membership, forged inputs, antiforgery, concurrent and duplicate applications, multiple scheduled interviews, applicant conflicts, reschedule and cancellation audits, completion, immediate and competing terminal decisions, automatic cancellation, and Meetings links. Edge passed Arabic RTL Light/Dark at 1440 and 390 px. Account, teacher and school navigation and targeted Phase 10–12 regressions passed. The runner cleaned up its owned fixtures.

Browser-local recruitment records remain outside the SQL workflow. Confirm any external meeting-link policy with pilot schools before operational rollout.

## Phase 17 — Accounts, Profiles and Notifications

Account settings preserve the role-neutral personal contact allowlist and add a teacher-only professional allowlist with rowversion checks. Student and school academic records, subject ownership, provisioning, membership and roles are outside these forms. Existing forced first-login password change remains in force.

Recovery uses Identity tokens with a default 30-minute expiry, an IP rate limit and a two-minute per-account dispatch cooldown. Valid password resets and authenticated changes invalidate prior sessions through the security stamp. Email change requires the current password and a confirmation addressed to the new mailbox. A new request replaces the old request and token digest. Confirmation rechecks uniqueness, updates email and email-based username through Identity, refreshes the current session and queues an alert to the old address when delivery is configured. Open the confirmation link while signed in. Link fragments keep tokens out of server URLs.

The notification bell and 20-item history use per-user reads, mark-one/all, and three optional categories. Security events remain enabled. A notification opening redirects only to a local destination, where the existing permission check runs again. Domain writes and deduplicated notification inserts share the same transaction. Assignment publication reaches currently targeted students, submissions reach the currently authorized channel owner, and evaluation releases and corrections reach the eligible submission owner. Recruitment alerts cover matching opted-in teachers, applications received by approved managers, applicant status changes and interview events. Private content is omitted from notification messages. Draft assignments and evaluations remain private. There is no persisted school announcement workflow to integrate.

### Mail configuration and verification

Live SMTP is opt-in through Orbit:SecurityMail with EnableSmtp, HTTPS Origin, SmtpHost, From, optional SmtpPort (default 587 STARTTLS), SmtpUser and SmtpPassword from configuration or a secret store. SMTP uses a bounded in-memory queue and a timeout. A failed or uncertain attempt is logged generically and is not automatically resent. Development PickupDirectory is outside the app root and accepts only .test recipients. The guarded tests remove their pickup files. Delivery-disabled recovery returns the same generic message for known and unknown users.

Applied reviewed additive migration 20261111192259_AccountSecurityAndNotifications to localhost (DESKTOP-2SGK0CA), ORBIT_Development, with a same-connection identity and baseline guard. SQL verified four trusted NO ACTION foreign keys and the unique recipient/event index. EF reported no pending model changes.

Release built with zero warnings and errors. Run node tests/student-submissions-phase12.cjs --accounts and --accounts-offline for guarded checks. HTTPS verified profile and preference allowlists, stale versions, first-login change, invalid and expired reset tokens, replay, session revocation, concurrent email requests, uniqueness, notification ownership and pagination, school membership revocation, rate limiting, event recipients and deduplication. Pending school registration and management denial passed. Edge passed Arabic RTL Light/Dark at desktop and mobile widths. Targeted Phase 10–13 and 16 regressions and fixture cleanup passed. Live SMTP and a privileged Admin approval transition were outside these runs.

## Phase 18 — Final audit and targeted completion

Compared the original 42-route inventory and legacy settings, learning and school workflows with the current MVC routes and Phase 1–17 evidence. Admin approval remains an implemented privileged workflow with earlier approval, rejection and stale-decision evidence. This pass added a current-role check on review reads and a transactional check before approval or rejection. The new run verified unauthorized reads and writes. A fresh privileged decision remains a deployment verification item.

School Manager, Teacher and Student Settings now open authenticated account links and keep browser appearance and language preferences without mounting the legacy demo portal. The teacher dashboard links to school channels and labels the planner unavailable. Learning meeting IDs return a localized 503 when the required schema is absent, while recruitment Meetings retains its legacy no-ID route. Missing and invalid IDs retain 404 behavior where applicable. Existing destination and role authorization checks remain in use.

One Release build passed with zero warnings and errors. node tests/student-submissions-phase12.cjs --audit passed HTTPS role gates, school isolation, settings, learning-meeting fallback and recruitment navigation. Edge passed Arabic RTL Light/Dark at 1440 and 390 px, including switching theme and following notification settings. Fixture writes and cleanup used guarded local ORBIT_Development. No persistence changes or migrations were needed. Earlier passing academic, recruitment and account evidence covers untouched workflows.

Deployment readiness remains limited to verified local workflows. Before production, verify the deployment database and hosting configuration, live SMTP with approved addresses, a privileged Admin approval, and the external interview-link policy. Legacy browser-local recruitment import and post-activation promotion corrections require separately approved data and correction policies. Planner entitlement, learning-room schema and admission, and shared exchange still require approved dependencies. Report cards and new modules were outside this audit.
