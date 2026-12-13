# Phase 3.3 integration notes

> **⚠ Superseded (noted 2026-12-13, nothing below this line was changed).** These are Phase 3.3-era coordination
> notes between parallel Student/Teacher Workspace branches. The areas they describe (navigation, workspace shells,
> channels, profile) have since gone through further redesigns documented in `ORBIT-MVC/PROGRESS.md` (see its
> "Documentation catch-up" entry) and `ORBIT-MVC/docs/DEVELOPMENT-STATUS.md`. Kept only as a historical record of
> that integration step.

- **My Resources** is now in the Teacher sidebar after Lesson Planner in `ORBIT-MVC/Orbit.Web/Models/WorkspaceNavigation.cs`, with `Nav.MyResources` in both `SharedResource` languages. The shell resolves navigation labels through `SharedResource`. Claude's Student Workspace branch does not edit those three files at its observed `44f8a89` head; its `WorkspaceResource` changes remain separate.
- The Student Workspace branch edits `workspace-shell.css`, account/profile, settings, notifications, and its own student views. This branch edits a separate `phase33-workspace.css` plus shared channel and assignment views. Its recruitment and teacher profile changes do not overlap Claude's current file list. Recheck branch heads before integration because parallel work may continue.
- The shared timetable presentation remains Phase 3.4. Teacher dashboard links to the existing timetable route.
- Shared account, settings, and notification views remain owned by the Student Workspace branch. Existing routes are linked from the Teacher Workspace.
- Phase 4 profile candidates: structured credentials, verified achievements, and a dedicated public portfolio control. Current profile uses only stored identity fields and public independent channel contributions; no unsupported ratings or metrics are displayed.
- AI Lesson Studio stays separate from the manual Lesson Planner. AI generation and approved Word, PDF, and PowerPoint generation requirements remain Phase 5 work.
- Deferred official exams, grades, reports, and lesson preparation monitoring remain in backend code but are not linked from the Teacher Workspace.
