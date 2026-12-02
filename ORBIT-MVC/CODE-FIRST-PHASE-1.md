# Code First preparation · Phase 1

## Target and configuration

The proposed isolated catalog is **ORBIT_Development**. A read-only query against master on localhost resolved SQL Server 17.0.1000.7. The Windows login had VIEW ANY DATABASE and CREATE ANY DATABASE. The target catalog was absent. No query opened the target catalog and no schema or data was written.

Runtime configuration remains opt-in through the existing AddOrbitAuthentication method. It accepts Orbit__DevelopmentDatabase only in Development and only for the exact name ORBIT_Development. The provider uses localhost, Windows integrated security and TrustServerCertificate for local development. No default catalog was added to appsettings. This leaves unconfigured application startup available for public routes and leaves the established Identity cookie, role and account-state checks intact.

To select this catalog for later local application runs, set both environment settings and the catalog in the development process:

```powershell
$env:DOTNET_ENVIRONMENT = 'Development'
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Orbit__DevelopmentDatabase = 'ORBIT_Development'
```

## Tooling and files

The solution targets net10.0. Verification used .NET SDK 10.0.403. Microsoft.AspNetCore.Identity.EntityFrameworkCore, Microsoft.EntityFrameworkCore.SqlServer, Microsoft.EntityFrameworkCore.Design, and the resolved EF Core, Abstractions and Relational packages are all 10.0.14. The existing Pkcs reference remains 10.0.14. The new Design dependency is private to Orbit.Web. The local tool manifest pins dotnet-ef 10.0.14.

- [Initial migration](Orbit.Web/Migrations/20261110174047_InitialIdentity.cs)
- [Migration designer](Orbit.Web/Migrations/20261110174047_InitialIdentity.Designer.cs)
- [Context snapshot](Orbit.Web/Migrations/OrbitIdentityContextModelSnapshot.cs)
- [Guarded initial SQL script](Create-InitialIdentity-Development.sql)
- [Tool manifest](dotnet-tools.json)
- [Web project dependencies](Orbit.Web/Orbit.Web.csproj)

Scaffolding used the existing app service provider and OrbitIdentityContext. No design-time connection override, model rewrite, seed data or startup migration was added. The Release solution build passed with zero warnings and errors. EF reported SQL Server, localhost and the intended catalog, and found no pending model changes. Design-time checks rejected the proposed catalog in Production and rejected the legacy ORBIT catalog name in Development. A final master catalog query confirmed the target was still absent. The solution only defines Debug and Release configurations. The EF commands used an isolated project output configuration, while the solution verification used Release.

## Migration review

The forward migration creates seven dbo Identity tables for users, roles, user roles, user and role claims, logins, and tokens. It creates their indexes and Identity foreign keys. The rendered forward SQL adds the EF migration history table and one history row. Forward review found no drop, alter, update, delete, truncate or application seed operations. The model retains Guid keys, ORBIT user fields, rowversion and the existing 128-character login and token key lengths.

The Down method drops the seven Identity tables. It is destructive if later invoked against a populated catalog. EF generated cascade deletes on dependent Identity rows from the existing model. The hand-written design uses NO ACTION on those relationships and includes additional checks, a unique normalized-email index, and provisioning foreign keys that are not in this initial migration. The EF migration follows the current model. Review those differences before bringing any legacy data or non-Identity relationships into Code First. The migration is for a new catalog and must not be used to baseline the existing ORBIT.sql catalog.

## Database dependencies outside this migration

The existing ORBIT.sql, ORBIT-Queries.sql and database diagrams describe a larger schema with school-scoped composite foreign keys and relationships added after table creation. They were read-only references. No academic or recruitment tables were scaffolded.

| Application area | Additional table dependencies |
| --- | --- |
| Registration and profile | SubjectCatalog, UserProfiles, Students, Teachers, Schools, SchoolMemberships, SchoolRegistrationReviews and SchoolLevels. Registration GET queries SubjectCatalog when the provider is configured. The registration transaction writes profile and role-specific rows, so it cannot complete on an Identity-only catalog. |
| School access and academics | Schools, SchoolMemberships, AcademicYears, Grades, Sections, SchoolStudents, StudentEnrollments, EnrollmentPlacements, SchoolSubjects, SchoolTeachers, TeachingAssignments and TimetableCells. |
| Role dashboards, teacher discovery and activity | Students, Teachers, SubjectCatalog, school and academic membership and assignment tables, Applications, Opportunities and Notifications. |
| Teaching and meeting reads | Channels, ChannelMemberships, LearningMeetings and MeetingRecipients. |

An empty Identity catalog also has no users or roles. The migration alone cannot validate browser sign-in. A separately authorized test identity setup and reviewed follow-on schema are needed for end-to-end registration and role workflows.

## Original fresh-catalog command (historical)

The fresh-catalog command below was used in the continuation. The target now exists in an incomplete state. See [the continuation report](CODE-FIRST-CONTINUATION.md) for the recovery decision.

```powershell
sqlcmd -S localhost -E -C -d master -b -i .\Create-InitialIdentity-Development.sql
```

The reviewed SQL script refuses an existing target, issues a fixed-name CREATE DATABASE that also fails if the name is taken concurrently, and verifies the database context before applying the generated forward SQL. SQLCMD exits on error. If creation succeeds but a later batch fails, the catalog can remain. Inspect it and obtain approval before cleanup. The script will refuse to overwrite it on retry. No database creation or migration was executed during the preparation phase. The later creation attempt is recorded separately.
