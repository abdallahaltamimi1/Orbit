# Reports Stage 1: the 16 school reports, checked and corrected

2026-12-24. Uncommitted. No database migration, no change to the main database, no AI request, no browser test. Both AI engines are untouched.

## How it was checked
`tests/AiIntegrationChecks/ReportFigureChecks.cs` builds an invented school in the isolated test database: 3 years, 5 classes, 16 students, 4 teachers (two with the same name), 6 assignments, 2 vacancies, tutor lessons. Every expected number was worked out by hand from that data, not copied from a report. The same checks ran before and after the corrections.

| Run | Passed | Failed |
|---|---|---|
| New checks, old code | 48 | 46 |
| New checks, corrected code | 94 | 0 |
| Integration parts 3, 4 and 5 (4 includes the new checks) | 563 | 0 |
| Build of `Orbit.Web` | 0 errors | 0 warnings |

Parts 1 and 2 and the engine tests were not repeated: nothing they cover was changed. One expected value was wrong in the new checks and was corrected (tutor lessons of 9 A in a week when no other class used the tutor).

Run them alone from a copy inside the repository: `AiIntegrationChecks --report-figures`.

## Defects corrected
| # | Report | Before | Now |
|---|---|---|---|
| 1 | Recruitment, applications | Always empty: vacancies were joined to the school's subjects, but they name a subject of the common list | All vacancies and applications |
| 2 | Shared lessons | Two teachers with the same name counted as one | Counted by account |
| 3 | Participation, class engagement | Sorting by class mixed the classes of one grade | Grade, then class |
| 4 | Several | A filter that the report does not offer still narrowed the figures | Ignored |
| 5 | All | A class of another year, a teacher of another school or an unknown status gave a silent, empty report | 400 with one clear message for page, Excel, PDF and analysis |
| 6 | All with subject or teacher | Offered everybody in the school | Only real teaching assignments that fit the chosen year, grade, class and subject |
| 7 | All | 6.25 was shown as 6.2 | 6.3, as in Excel |
| 8 | Class engagement | AI lessons were 0 when a subject was chosen | Empty, because they are not recorded per subject |
| 9 | Participation, class engagement | "Not recorded" when a filter matched nobody | "Empty" |
| 10 | Participation over time, learning topics | Lessons after midnight on the first day of a year were lost (UTC day) | Days of Amman |
| 11 | All with search | Nothing said that the figures ignore the search | A note, also in the files |
| 12 | Exports | File name could have the date of the day before | Date of Amman (read, not covered by a check) |

## Privacy points closed
| Point | Rule now |
|---|---|
| AI lessons of a named student | Removed from the participation report. Using the tutor no longer makes a student "active" either, because that would tell the same |
| Comparing two periods or two days | Numbers in steps of five, rates in steps of ten. Weeks are never cut into days. No tutor numbers in class engagement when a period is chosen |
| Everybody right or everybody wrong | A rate is never below 10 or above 90, and needs at least ten answers. The exact number of correct answers no longer leaves the server |
| Small groups | As before: at least five students, also not by subtraction. Now also for the lesson counts of classes and weeks. The list of lessons is the same for every class |

## Still open
- Rounding makes a comparison much less precise. It cannot rule out every conclusion: a number can still step over a multiple of five, and one very active student can give most answers of a group.
- The PDF has no charts. The Excel file has their values on a sheet of its own.
- Five reports (registrations, classes, years, participation over time, learning topics) hold no name that would show a leak between schools in the boundary test. They were checked by their figures and by reading.
- Not tested: the pages in a browser, a real school with many records, and rate limits by real requests.
- Not part of Stage 1: teacher reports, reports about one student or one teacher, semester and multiple choice filters, AI explanations.

## Manual acceptance
Follow [MANUAL-TEST-2-SCHOOL-REPORTS.md](MANUAL-TEST-2-SCHOOL-REPORTS.md) after building and restarting ORBIT.
