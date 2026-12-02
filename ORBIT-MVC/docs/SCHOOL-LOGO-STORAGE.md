# School logo storage

Set `Orbit__SchoolLogos__Directory` to an **absolute directory outside the app deployment and `wwwroot`**. Production startup fails if the setting is absent, relative, inside the deployment tree, or unwritable. Grant the app identity read/write/create/delete access to this directory; do not serve it with static-file middleware. Each logo is named from the school GUID plus `.png`, `.jpg`, or `.webp`. The database stores the school record, not an arbitrary file path.

## Deployment

- **Single instance:** use a persistent local volume outside release directories, for example `D:\OrbitData\school-logos`. Preserve the same path across releases.
- **Multiple instances:** use one shared filesystem directory that supports atomic same-directory rename and consistent reads. Give every instance the same configured path and permissions. A per-instance disk is not suitable for this feature. No cloud service is required.
- Before switching from Phase 5, copy existing `Orbit.Web/App_Data/school-logos` files to the persistent directory without deleting the source. Startup also imports any legacy files present under the current content root, verifies their hashes, and refuses conflicting copies. Keep the legacy directory available until the copied files and endpoint responses are verified.
- Back up the configured directory **with** the database. Restore both to the same point in time. A database-only restore can leave missing logos; a file-only restore can leave unreferenced files. The logo endpoint exposes only files for Approved schools.
- The app writes a unique temporary file and atomically renames it, then removes a failed registration's logo. Interrupted temporary files older than one day are moved into `.quarantine` at startup, never silently deleted. Final files without a matching school record remain inaccessible and should be reconciled against a database backup before any manual cleanup.

The upload endpoint still applies the existing 5 MB, extension, declared MIME type, and file-signature checks. Responses add `X-Content-Type-Options: nosniff`. No schema migration or external storage dependency is needed.
