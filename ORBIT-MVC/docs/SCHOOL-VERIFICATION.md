# School registration and ORBIT verification

This is ORBIT platform verification, not government licensing. The pages must keep saying so.

## Flow
1. The school applies at `/school-registration/school-registration.html`. The account and school stay Pending.
2. The platform admin opens **Review Application** from `/admin/school-reviews`, reads the details, previews the private documents and saves three checks: school legitimacy, submitted information, applicant authorization.
3. The admin approves, rejects with a reason, or requests missing information.
4. The applicant is notified and follows the application at `/school-application`. The form is editable only while information is requested. Resubmitting clears the three checks.

## Rules (server side)
- Private and foreign schools need a license number, a national establishment number and the license document. Government schools need institutional evidence only.
- The authorization letter is optional. Without it, the admin must write how the applicant's authority was established.
- Approval needs all three checks, the required data and document, and no unanswered request (`SchoolReviewController.Decide`).
- One application per school: name + governorate + directorate, license number and establishment number are unique among applications that are not rejected.
- Documents live in the database. Only an active platform admin and the applicant can open them.
- Schools approved before this workflow have no application row and are unaffected. An older pending request can be completed by its applicant.

Field rules and messages: `SCHOOL-REGISTRATION-VALIDATION-CONTRACT.md`. E-mail: `EMAIL-SETUP.md`.

## For the design pass
Views: `Views/Account/SchoolRegistration.cshtml`, `Views/SchoolApplication/Index.cshtml`, `Areas/Admin/Views/SchoolReview/{Index,Details}.cshtml`. Page CSS: `wwwroot/admin/school-review.css`.
Keep: field names, form actions, `data-for-type`, `data-review`, `data-step`, `data-o-*`, `data-application-status`, the hidden `version` field and the `disabled` state of Approve.

## Test
`tests/school-application-workflow.cjs`, against an isolated copy only.
