# ORBIT MVC functional backend readiness audit

> **Update, 2026-12-15 (Claude Code):** F01's own "Resolved" update above is independently confirmed (same
> source lines re-read for this note). The owner has also reclassified F02/F03 as AI Phase 4 remediation
> targets, not blockers to starting Phase 4 work (see `docs/TECHNICAL-BACKEND-AUDIT.md`). **F04 is now resolved
> structurally** (AI Phase 4, steps 1-3): `IAiQuotaPolicy`/`IAiUsageConfirmation` now wire to
> `AiCreditLedgerService` for the four priced services, charge-on-success only, verified 16/16 in
> `tests/AiCreditEntitlementChecks` - see `docs/AI-COMMERCIAL-INTEGRATION-PLAN-2026-12-15.md`'s own "Resolved"
> update for the exact mapping/policy. Opt-in and isolated-catalog-only; production AI stays off by default,
> unaffected.

**Date:** 2026-12-15. **Scope:** representative user actions and business flow in `C:\Projects\ORBIT` at `596f7d6` plus its current uncommitted consolidation changes. This audit read controllers, services, and recent verification reports. It did not run the application, change data, or repeat existing test suites. Only this report was added. Production AI and real payments remain disabled.

## Critical workflow trace

| Workflow | Backend connection and persistence evidence | Assessment |
|---|---|---|
| School setup; academic years | `AcademicYearsController.Save` and `Activate` authorize the school, write inside serializable transactions, and preserve one active year. School membership and role flows are covered in the existing isolated verification reports. | Connected. Semester is not modeled; this is an open product decision, not a newly reported defect. |
| Grades, sections, subjects | `AcademicYearsController.Classes` creates/maintains grade and section rows; `Teaching.AdoptSubject` and `CreateCustomSubject` persist school subjects. | Connected; **F01 resolved:** sections are not commercially capped. |
| Student enrollment | `IssueStudent` and `SaveEnrollment` create/link accounts, enrollments and placements under school/year checks. Student links and Excel import use the same eligibility check. | Connected; **F01 resolved:** student additions are not commercially capped. |
| Teacher assignments | `SaveAssignment` checks active school/year/subject/section, retires replaced assignments, writes history, and creates the related school channel in one transaction. It refuses replacing an assignment used by timetable cells. | Connected; **F01 resolved:** teacher additions are not commercially capped. |
| Timetables and attendance | `SaveTimetable` persists draft/published revisions and occupancy. Teacher Studio's delivery flow has prior real UI evidence of reading a published timetable and attendance record. Attendance navigation remains intentionally hidden for MVP. | Connected for approved visible workflows; attendance UI is deferred. |
| Learning content and Teacher Studio | Create, edit, regenerate, persistence, exports, and planner handoff have prior real workflow evidence. Prepare uses the official template and source checks. | **F02/F03** affect real-model use; static and scripted success does not close them. |
| Meetings and announcements | Meeting Save validates the audience, persists meeting/recipients and notifications in a transaction. Announcement Save/Publish persists status, target audience and attachments. Prior isolated checks cover role/school boundaries. | Connected in representative paths. |
| Subscriptions, checkout, invoices, entitlements | Checkout calls server-priced order/payment services; a verified success applies the subscription effect and issues an invoice. The isolated commercial suite passed 63/63 after consolidation. JoPACC Sandbox remains isolated; production still uses Simulated. | Connected for tested commercial flows; **F04** disconnects purchased AI credits from AI access. |
| Administration | School and Admin controllers call persisted curriculum, pricing, refund, source authorization and audit services. The isolated AI integration suite passed 726/726 and the combined migration chain applied. | Connected in the inspected paths. |

## Actionable P0 and P1 findings

### F01 — Resolved P0: core school operations stopped at paid quantity caps

The [approved commercial rules](COMMERCIAL-BUSINESS-RULES-2026-12-14.md) make classes, students, teachers and manual lessons unrestricted core operations. `SubscriptionEntitlements.CanAddTeacher`, `CanAddStudent`, and `CanAddSections` no longer compare counts with plan limits. Approved-school status, school-scoped year and section targets, and positive section requests remain checked. The manual, invitation, and Excel callers retain their authorization, school/year, and input checks. Public pricing, school subscription, and Admin plan views no longer present student, teacher, section, or per-class counts as commercial caps; public and school subscription views no longer offer capacity add-ons for those core operations.

**Verification:** Release build succeeded with 0 warnings and 0 errors; 7 focused isolated school-growth checks passed, covering free-plan eligibility, a section request above the former cap, unapproved-school denial, cross-school target isolation, and invalid input. The existing 20 subscription policy checks passed. These checks exercise the shared entitlement service, not complete browser journeys; paid-school and above-cap student/teacher HTTP flows were not executed. Storage, premium-feature, and AI usage restrictions were not changed. The follow-up legacy cleanup keeps historical package definitions and billing records but excludes capacity packages from purchase listings and rejects new or unpaid capacity checkout attempts at the service boundary. Eight focused isolated commercial checks then passed for student, teacher, and section package rejection, storage availability, and unchanged order, payment, and invoice counts. The historical payment and pending-confirmation paths were reviewed in code but not executed end to end in this focused check.

### F02 — P0 for AI Pilot: Student Practice cannot complete with the real model

The [Phase 3 real-model evidence](<C:/Projects/ORBIT-Verification/phase529/phase3-real-ai/PHASE3-FINAL-EVIDENCE-2026-12-15.md>) records 0/2 completed Student practice journeys and zero accepted question/key pairs across repeated diagnostics. `StudentAiLearningService.PracticeAsync` parses two generated questions, rejects bad deterministic keys, calls an independent source-backed answer path for other keys, and returns `InvalidModelOutput` after two rejected attempts. This protects grading but leaves the learner unable to reach practice, answer submission, or completion. The AI Pilot is already NO-GO; production AI is off.

**Fix:** implement the approved model-independent practice architecture: source-linked question stems, deterministic numerical keys, independent non-numerical validation, and safe retry/recovery. **Acceptance:** at least 95% real-model Student workflow completion on frozen and separate unseen Arabic/English cases, 100% independently verified persisted keys, zero incorrect grading keys, with the final AI release thresholds applied separately.

### F03 — P1: Teacher Prepare is unreliable on realistic source sets

The same Phase 3 run passed Teacher Create end to end but failed Teacher Prepare T05 after two source-grounding rejections and 353 seconds; no draft or planner handoff was created. Earlier isolated UI verification succeeded with a deliberately expanded six-chunk fixture, so the workflow is connected, but its success depends on source coverage and model behavior. The official template is present in this local workspace; it is not the observed T05 cause.

**Fix:** generate and verify bounded sections, retain progress and a recoverable draft on failure, improve source selection, and preserve Create/edit/regenerate/export behavior. **Acceptance:** at least 95% completed real-model Teacher workflows on varied authorized lessons, grounded sections, no unsupported final draft, and the approved latency budget.

### F04 — P1 before AI monetization: purchased AI credits do not grant AI access

The checkout offers and persists AI-credit packages through `AiCreditLedgerService`, while `AddOrbitAiIntegration` registers `ClosedAiQuotaPolicy` and Student/Teacher AI requests call that separate quota gate. The [AI–commercial integration plan](AI-COMMERCIAL-INTEGRATION-PLAN-2026-12-15.md) confirms that no production AI call consumes the credit ledger and that the task-to-price mapping and charge point remain undecided. A buyer can therefore hold credits without a connected usable AI service. Production AI being disabled is an approved safety state; this becomes a functional defect if AI credits are sold or AI is enabled before the integration is complete.

**Fix:** agree the task/service mapping and debit policy; wire entitlement and credit accounting only after an independently verified successful AI result, with failure/idempotency tests. **Acceptance:** no purchase claims usable AI access while the gate is closed; once approved for activation, each eligible Student/Teacher task consumes the intended owner's balance exactly once, failures do not charge, and cross-school balances never mix.

## Scope and evidence limits

Official exams, grades, grade-based reports and attendance navigation are intentionally hidden; their absence is not counted as a defect. Semester/directorate modeling remains an owner decision. Real payments and production AI are disabled by policy. This was a focused code and report audit, not a fresh browser or database execution; the prior isolated test results support connectivity but do not establish production readiness. No additional P0/P1 issue was substantiated in the sampled meeting, announcement, timetable, assignment, invoice, or Admin paths.
