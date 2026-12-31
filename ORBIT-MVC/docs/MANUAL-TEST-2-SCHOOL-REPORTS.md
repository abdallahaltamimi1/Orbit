# Manual test 2: school reports

Status 2026-12-24: checked offline with an invented school ([results](REPORTS-STAGE-1-2026-12-24.md)), **not tested in a browser**. Stop ORBIT on 5153, build and start it first, otherwise the old reports run. Sign in as a school manager. The numbers below are for the demo schools on 2026-12-22, read with separate queries; they change when you add data.

The page `https://localhost:5153/reports/test` is a plain test page without design. It exists only on the development computer. Codex builds the real pages at `/reports`.

## Expected numbers, year 2026/2027

| Figure | Horizon Science Academy | Cedar Bridge Primary |
|---|---|---|
| Students: enrolled | 16 | 7 |
| Teachers | 3 | 2 |
| Teaching: active assignments | 7 | 3 |
| Classes: sections | 9 | 7 |
| Timetables: periods | 1 | 1 |
| Assignments: published or closed | 4 | 4 |
| Submissions stored | 4 | 3 |
| Shared lessons | 6 (3 plans, 3 posts) | 5 (2 plans, 3 posts) |
| Vacancies / applications / interviews | 2 / 2 / 2 | 2 / 1 / 1 |

## A. Open and calculate
| Step | Expected |
|---|---|
| Open `/reports/test` as the Horizon manager | 16 report names, no error |
| Open each report | Figures match the table above |
| Open `years` | 2025/2026, 2026/2027, 2027/2028. No change figure for the first and the upcoming year |
| Open `workload` | A teacher whose classes have no published timetable shows "-" for periods, not 0 |
| Open `learning-topics` | `NotRecorded`: no AI lesson was made inside a school yet |
| `learning-topics` once lessons exist | A lesson with fewer than five students shows its name and dashes. There is no date filter |
| Open `recruitment` and `applications` | Two vacancies in each school. Before Stage 1 both reports were always empty |
| Open `participation` | No column about the AI tutor |
| Open `assignments` | An assignment that is not due yet has dashes for expected, submitted and rate, and its students under "Not due yet". It is not in the rate |
| Open `participation`, `class-engagement` and `participation-trend` with the same year | The same students, active students, active student rate and comments at the top of all three |
| Open Academic Monitoring (المتابعة الأكاديمية) | The active year is chosen. Submission rate, late rate and "not due yet" are the same as in `participation` |

## B. Filters
| Step | Expected |
|---|---|
| `students`: choose a grade, then a class | Only those students; figures and chart change too |
| Search part of a name, with and without the hamza | Same student found; the figures above the table do not change |
| Sort by name, then descending | Order reverses; empty values stay last |
| Page size 5, page 2 | Rows 6 to 10; the total stays the same |
| Choose the year 2025/2026 | 3 students, none currently enrolled |
| `teaching`: choose a class, press OK, open the teacher list | Only teachers of that class |
| Keep that teacher and choose a class they do not teach | A clear refusal. Go back and clear the teacher |
| `participation`: sort by class | The students of one class stand together |
| From date after the To date | A clear refusal |

## C. Files
| Step | Expected |
|---|---|
| Filter `students`, then Excel | Data, Summary and Chart data sheets; the filtered rows on all pages; right to left in Arabic |
| Same for PDF | Landscape A4, readable Arabic, heading repeated on each page |
| Language set to English, then export | English headings, left to right |

## D. Permissions
| Step | Expected |
|---|---|
| Open `/reports/students/data` as teacher, student and admin | No access |
| Signed out | Sign-in page |
| As the Horizon manager, add `?school=` with Cedar's id | No access |
| As the Horizon manager, add `?year=` with a Cedar year id | Not found |
| Add `?section=` with a Cedar class id | A refusal, the same as for an id that does not exist |

## E. Questions, without AI
On the test page ask each question. Expected: the right report, its calculated figures and `Unavailable` or `NotEnoughData`. No written explanation.

| Question | Report |
|---|---|
| Which students are participating most? | `participation` |
| Which classes have lower engagement? | `class-engagement` |
| Which concepts are students struggling with? | `learning-topics` |
| How has participation changed over time? | `participation-trend` |
| How are teaching workloads distributed? | `workload` |
| How many students were absent? | `NoMatchingReport` |

Also stop Ollama and open three reports: they must work the same.

## Limits you should know
- Participation means submissions and channel comments. Use of the AI tutor is not part of it. It is not achievement or attendance.
- Learning difficulty is recorded per lesson, not per concept. That comes with the adaptive tutor.
- Registration months use the day the data was saved in ORBIT.
- PDF has the table and figures, not the charts. It stops at 1,000 rows and Excel at 20,000, with a message.
- Exports are limited to 20 per minute per person.
