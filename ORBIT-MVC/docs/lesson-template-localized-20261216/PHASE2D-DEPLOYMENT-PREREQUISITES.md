# Phase 2D renderer deployment prerequisites

Production hosting has not been identified by repository evidence. No Dockerfile, compose manifest, deployment workflow, hosting manifest or pinned server configuration was found. The production OS, renderer installation, fonts and font licenses therefore remain unknown.

## Windows deployment candidate (not verified on a production host)

- Install a pinned LibreOffice headless build and Poppler `pdfinfo` through the deployment's approved package process.
- Configure executable paths with `Orbit:TeacherStudio:PreparationTemplate:Renderer:SofficePath` and `PdfInfoPath`.
- Configure `TimeoutSeconds` as an integer from 5 through 180 (invalid/out-of-range values use the 60 second safe default).
- Optionally configure `TemporaryDirectory`; ensure the app identity can create and remove private directories there. If omitted, the OS temp root is used.
- Each render uses a GUID-named directory and isolated LibreOffice profile. Renderer concurrency is capped at two simultaneous jobs per app process.
- Supply fonts with verified redistribution rights that preserve Arabic and English layout. The existing Windows fixture results used fonts available on the local development machine; they do not establish production parity.
- Restrict child-process permissions, filesystem access, CPU/memory, document size, network access, and process lifetime. The current service enforces 10 MB DOCX input and a timeout, but external OS sandbox/resource limits still need deployment configuration.

## Linux/container deployment candidate (not verified)

- Pin a Linux LibreOffice package and Poppler package in the deployment image; test the exact image build.
- Select and pin an Arabic-capable font with a verified license; do not copy Windows system fonts without redistribution permission.
- Configure the same renderer paths, timeout and writable temporary root. Use a non-root service identity and container/process resource limits.
- Repeat the full Word-versus-LibreOffice visual/pagination comparison with the actual image and font set. Windows parity does not establish Linux parity.
- Provide writable, private, cleanup-safe storage for each unique renderer profile and output.

Neither platform is approved or production-tested. User-facing activation must remain off until the actual hosting owner confirms the target and completes platform-specific validation.
