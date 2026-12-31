# Teacher workspace, batch 6 (2026-12-25)

Uncommitted. No migration, no change to the main database, no hosted AI request, no browser test. The AI engines were not changed.

## 1. Professional portfolio

- Editor: `/account/teaching-profile`. Preview as a school sees it: `/teacher-profile/teacher-profile.html?preview=true` (last saved version; only the owner can open the preview).
- The table `Teachers` is unchanged. Skills are stored one per line. Education, experience and certificates are stored one record per line, parts joined with " · ". `Models/PortfolioText.cs` has the lists and the wording in both languages. Choices are stored in Arabic and shown in the reader's language.
- Text written before this batch is kept as it is. A qualification that is not in the list stays selected.
- The dialogs only change the form. Nothing is stored before "Save changes".
- Fault fixed: a block pasted in the wrong place in `profile.js` stopped the script as soon as a teacher had one skill, and the photo dialog no longer showed the file name.

## 2. Meetings

- One menu entry, Meetings / الاجتماعات. Teacher: educational meetings and recruitment interviews. School: interviews and the existing school meetings. Student: only the own educational meetings.
- A teacher's meeting is for chosen students or for the whole channel. The audience is always stated; an empty list of students is refused.
- Privacy fault fixed: the old edit form sent no students, and the server read that as "everybody", so a new time for one student would have invited the class. The audience of an existing meeting now never widens.
- A meeting for a whole channel has one announcement whose Id is the Id of the meeting. That makes a second one impossible and needs no migration. A new time or a cancellation rewrites it. The meeting link is only on the meeting page, never in the post.
- A student who joins the channel later also sees a meeting for the whole channel. That student gets no notification for the time before.
- A student never sees who else was invited. A school manager does not see a teacher's educational meetings.
- ORBIT does not create Google Meet rooms. The button opens Google Meet, and the teacher pastes the link. `meet.google.com/new` is refused, because it opens another room for each person.

## 3. NVIDIA in the normal application

| Task | Provider for an approved account and text | Everybody else |
|---|---|---|
| Teacher lesson (plan, questions, answers) | NVIDIA Nemotron Super | local gemma4:12b |
| Student tutor | NVIDIA Nemotron Super, after the student also agrees in the session | local gemma4:12b |
| Written answers of the report assistant | NVIDIA Nemotron Super, only with "invented schools" switched on | calculated answers without a model |
| Embeddings and search | local bge-m3 | local bge-m3 |

- `Ai/HostedTrialSettings.cs` reads `tutor-hosted-test.json` and the encrypted key in `C:\Projects\ORBIT-tools\orbit-dev` at start-up. Development only. Without an approved account the key is not read.
- `Set-NvidiaTrial.ps1` in that folder changes the approvals. It refuses accounts that are not `example.test`, and refuses written report answers when an approved account's school contains anyone else, or for a platform administrator.
- When NVIDIA does not answer, lessons and the tutor report the failure. They do not change to another model.
- The local model of Visual Studio starts changed from gemma3:4b to gemma4:12b, the model of the approved trials. It is slower on this computer: a lesson can take 20 minutes or more.
- NVIDIA may take up to 3 minutes for one call (before: 1 minute).
- The live written answer of the report assistant is still a PENDING acceptance check.

## 4. Limits

- Replaced on 2026-12-25: whether a textbook may be sent to NVIDIA follows from its one approval in the knowledge base (`/admin/ai/sources`). The licence basis chosen there decides: written permission, owned, open licence and public domain include NVIDIA; "The permission covers ORBIT only" does not. An approval without a basis stays inside ORBIT until it is updated. There is no separate authorization and no list in the settings.
- Records use one line each and share the limits of the existing columns: 1000 characters for education, 1000 for experience, 2000 for certificates.
- Layout, dark mode and phone width were not looked at in a browser.

Checks: `tests/AiIntegrationChecks/ReportFigureChecks.Batch6.cs`. Deferred features: `ORBIT-REPORTING-ROADMAP-2026-12-24.md`.
