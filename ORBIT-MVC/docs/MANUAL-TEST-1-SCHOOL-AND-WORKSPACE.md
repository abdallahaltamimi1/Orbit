# Manual test 1: school verification and workspace redesign

Live on https://localhost:5153 since 2026-12-22. Status: **not accepted** on first test. Validation and e-mail were added afterwards: test sections E and F.

A test registration creates a real pending school in `ORBIT_Development`. Use an obviously invented name and invented documents.

## A. School registration
Page: `/school-registration/school-registration.html` (signed out)

| # | Do | Expect |
|---|---|---|
| A1 | Choose a private school and leave the license number empty | The form does not continue and shows what is missing |
| A2 | Choose a government school | License and establishment number are not requested; official evidence is |
| A3 | Attach a file over 5 MB, or a Word file | Refused with a clear message |
| A4 | Complete the form without the optional authorization letter and submit | The application is sent for review |
| A5 | Register the same school again with another email | Refused as already registered or under review |
| A6 | Sign in as the applicant and open `/school-application` | "Under review"; the details cannot be edited |

## B. Admin review
Page: `/admin/school-reviews` (platform admin)

| # | Do | Expect |
|---|---|---|
| B1 | Open the application and preview the document | Details and document appear |
| B2 | Look at Approve before saving any check | Approve is disabled |
| B3 | Confirm authorization with no letter and no note | Refused; a note is required |
| B4 | Use **Request missing information** | Applicant gets a notification and can edit |
| B5 | As the applicant, correct and choose **Resubmit application** | Returns to "under review"; the three checks are cleared |
| B6 | Save all three checks, then approve | School becomes active and the applicant can use the school workspace |
| B7 | Reject another test application with a reason | Applicant sees the reason |
| B8 | Copy a document address and open it signed in as a teacher | Access refused |

## C. Teacher and student workspace

| # | Page | Expect |
|---|---|---|
| C1 | `/teacher/lesson-workspace` | New layout; every link opens |
| C2 | `/teacher/lessons/create` and `/teacher/lessons/prepare` | All fields and lists work. Generate only if you want to test AI |
| C3 | `/teacher/lesson-workspace/studio` and `/preparations` | Saved lessons still open |
| C4 | `/student/ai-learning` | New layout; saved lessons open and resume |

Repeat C in Arabic and English, light and dark, and at phone width.

## D. Nothing else changed

| # | Do | Expect |
|---|---|---|
| D1 | Sign in as an existing school | Dashboard opens; the school is still approved |
| D2 | Open vacancies, applications and interviews | Recruitment works as before |
| D3 | Open students, classes and timetables | Same data as before |

## E. Registration validation (added after the first test)
Page: `/school-registration/school-registration.html`. The page itself is unchanged, so most messages appear after **Submit application**.
Choose the files again after each refused submission.

| # | Enter | Expect |
|---|---|---|
| E1 | Phone `abc1234567`, `12345`, `-0791234567` or `+1 202 555 0100` | Refused with a Jordanian example |
| E2 | Phone `0791234567`, `+962791234567` or `065001234` | Accepted |
| E3 | Email `school@localhost` or `name@school` | Refused |
| E4 | National number `12AB5678`, `-123456`, `123` or `000000` | Refused |
| E5 | License number `ABC` or `-55` | Refused; `2024/155` is accepted |
| E6 | Applicant name `Ahmad 123`; school name `12345` | Both refused |
| E7 | Password `abcdefghij` | Refused with the password rules |
| E8 | A document over 5 MB; a text file renamed to `.pdf` | Two different clear messages |
| E9 | Several errors at once | All reported together; typed text is kept (files and passwords must be entered again) |
| E10 | The same license or national number as another application, with a new email | Refused as a duplicate |
| E11 | Repeat E1 and E4 in the other language | Message in that language |
| E12 | In the browser tools remove `required` and `maxlength`, then submit | Still refused by the server |
| E13 | Repeat E1 and E4 on `/school-application` after an information request | Same rules |

## F. E-mail (set up with `EMAIL-SETUP.md` first)
Use real addresses you control.

| # | Do | Expect |
|---|---|---|
| F1 | Submit a school application | Applicant receives "School application received" |
| F2 | As admin, request missing information | Applicant receives the request; the note itself is only in ORBIT |
| F3 | Approve one application and reject another | One message each |
| F4 | As a school, create a teacher or student account | That person receives an account message without a password |
| F5 | As a school, invite an existing teacher | Teacher receives an invitation |
| F6 | `/account/forgot-password` | Reset link arrives; it works once and expires after 30 minutes |
| F7 | Disconnect the internet and submit an application | It is saved; the log shows a retry; the message arrives after reconnecting |
| F8 | Check the notification page after F2 and F3 | In-app notifications still appear |

## Report back
For each problem: step number, account role, language, what you saw, and a screenshot if possible.
