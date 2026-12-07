# ORBIT security checklist

- Keep ASP.NET Core Identity, anti-forgery, role and school authorization, and subscription enforcement intact.
- Validate untrusted input at the server boundary and avoid exposing secrets or personal data in logs.
- Use the existing database guards. Do not apply migrations or write to `ORBIT_Development` without task-specific approval.
- Review the affected endpoint and its tests; use an isolated database for database-backed checks.
- Follow the approval gates and AI security rules in `AGENTS.md`.
