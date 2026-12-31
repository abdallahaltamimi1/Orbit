# Participation: one calculation for Academic Monitoring and the reports

2026-12-24. The first version of this document found that the same rules were written twice and gave different results in some cases. The owner approved one shared calculation. This is the result. Uncommitted, no migration, no change to the main database.

## One place
`Orbit.Web/Data/ParticipationMetrics.cs` calculates everything. It is used by Academic Monitoring and by the reports `assignments`, `participation`, `class-engagement` and `participation-trend`. The copies in `AcademicMonitoringQueries.Opportunities` and `SchoolReport.ExpectedWork` are gone.

## Definitions
| Figure | Rule |
|---|---|
| Expected | One per student and assignment: published or closed, its deadline has passed, and the student was in that class when it was published. Also when the student left later |
| Submission rate | Submissions of those same assignments / expected |
| Late submission rate | Late submissions / submissions, of those same assignments |
| Not due yet | The same pairs whose deadline has not passed, and how many are already submitted. Never in a rate |
| Active student | At least one submission or channel comment in the period, by the day it was done |
| Active student rate | Active students / students who were in the scope during the period |
| Comments | Number of channel comments that were not deleted |

There is no combined score. AI tutor activity is not in any of these figures. Its group numbers and their protection did not change.

## The same rules everywhere
- **Year**: the active one, or a chosen earlier one. Academic Monitoring no longer adds all years together.
- **Class**: the class of that time. After a change of class, earlier work stays with the earlier class. A student who changed class is one student in the totals.
- **Former students** count for the time they were there. The student report shows their status.
- **Dates**: days of Amman. A chosen period means the day of publication for the submission rate, and the day of the submission or comment for activity. The notes in each report say so.
- **Deadline**: it has passed at the moment when a new submission would be marked late.
- **Rounding**: one decimal, halves up. 0% is a measured zero, a dash means that there is nothing to calculate.

## Two different questions
- *Did the students do the work that was due?* Submission rate, by assignment.
- *When were students active?* Student Engagement Trends, by day. It also counts submissions for assignments that are not due yet, so its number of submissions can be higher.

## Decisions to know about
- An assignment that a teacher closes before its deadline counts as "not due yet" until the deadline.
- A student who left between publication and deadline is still expected to submit.
- An active student who has no class appears in the section comparison under "Not placed", so that its totals match the other reports.
- The average of released evaluations in Academic Monitoring covers all released evaluations of the chosen year, also of assignments that are not due yet.

## Open
The owner will name the page that gets the three tabs. Academic Monitoring is not assumed to be it.
