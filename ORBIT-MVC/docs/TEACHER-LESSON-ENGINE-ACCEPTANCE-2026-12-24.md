# Teacher lesson engine: acceptance test and known limitations

**Decision of the owner, 2026-12-24:** provisionally accepted for teacher-reviewed use. The engine is frozen: no change without a new approval. A teacher reads every lesson before class. The rest of this document describes the state at the time of the test.

Date: 2026-12-24. Branch `orbit-mvp-integration`, nothing committed. Development is stopped. The six additional hosted lessons were not run.

## 1. State

The code of the engine is final for this test. No hosted lesson was generated with the last change (the comparison of single facts, `Orbit.Ai/Validation/FactSupport.cs`). It was only tested offline, so your lessons are its first use with the real model.

| Offline test, final code | Result |
|---|---|
| Engine | 894 passed, 0 failed, 1 skipped (RB-1) |
| Integration, isolated databases | 1191 passed, 0 failed |
| Lesson, slides and form checks | 794 passed |
| Official preparation contract | 89 passed |
| Localized Word templates | 48 passed |
| Citations | 6 passed |
| Web build | 0 errors |
| `StudentLearningChecks` | Built, not run: known random failures in the student tutor, which is out of scope |

The first run found 2 failures in the engine tests. Both were correct sentences doubted by the new comparison. The comparison was corrected, the tests were not changed, and everything was run again.

| Prepared statements and answer keys, six subjects | Before the last change | Now |
|---|---|---|
| Wrong answer keys confirmed | 0 of 36 | 0 of 36 |
| Right answer keys confirmed without a teacher | 29 of 36 | 29 of 36 |
| Wrong statements that only the AI review can stop | 34 of 84 | 2 of 84 |
| Right statements refused | 2 of 84 | 2 of 84 |
| Right statements sent to the teacher without need | not compared | 3 of 84 |

The rules were improved with these same statements, so new content will give a weaker result than 2 of 84.

## 2. What ORBIT does when it is not sure

- A statement with a doubt, an unfinished AI review or an unconfirmed answer key gives `NeedsTeacherReview`, and stands in the list "ينتظر مراجعتك".
- A section with an open item cannot be shared with students.
- A question whose key is not confirmed never reaches the slides or the worksheet.
- A teacher's correction or approval is recorded as the teacher's (`TeacherReviewed`), never as verified by ORBIT.

`Verified` means that the statement passed ORBIT's checks against the source. It is not a guarantee. The teacher should read every lesson before class.

## 3. Load this build into the trial

The trial copies the normal build folder when it starts. That folder is locked while ORBIT runs on 5153, so a build made then does not reach the trial.

1. Stop ORBIT on 5153 (stop debugging in Visual Studio).
2. `& 'C:\Projects\ORBIT-tools\orbit-dev\Start-TeacherDemo.ps1' -Stop`
3. `dotnet build C:\Projects\ORBIT\ORBIT-MVC\Orbit.Web -c Debug -v q --nologo` must end with `0 Error(s)`.
4. `& 'C:\Projects\ORBIT-tools\orbit-dev\Start-TeacherDemo.ps1'` must end with `Ready`.
5. This must print `LATEST BUILD`:

```powershell
$web='C:\Projects\ORBIT\ORBIT-MVC\Orbit.Web'; $site='C:\Projects\ORBIT-tools\orbit-dev\teacher-demo\site'; $src=(Get-ChildItem $web,'C:\Projects\ORBIT\ORBIT-MVC\Orbit.Ai\src' -Recurse -Filter *.cs | Where-Object FullName -notmatch '\\(obj|bin)\\' | Sort-Object LastWriteTime | Select-Object -Last 1).LastWriteTime; $same=-not ('Orbit.Web.dll','Orbit.Ai.dll' | Where-Object { (Get-FileHash "$web\bin\Debug\net10.0\$_").Hash -ne (Get-FileHash "$site\$_").Hash }); if ($same -and (Get-Item "$site\Orbit.Web.dll").LastWriteTime -gt $src) { 'LATEST BUILD' } else { 'OLD BUILD' }
```

6. Private window: `https://localhost:5173/login`, then `https://localhost:5173/teacher/lessons/test`.

Ollama must be running. Each lesson uses about 8 to 25 requests to NVIDIA; the trial allows 200 per start. The trial holds two original physics texts only, so it cannot test the other five subjects.

## 4. Acceptance test

| # | Lesson | Look at |
|---|---|---|
| 1 | Grade 9, 9A, Arabic, القانون الثاني لنيوتن, 45 minutes, Inquiry, both documents | Facts, worked example, investigation before explanation |
| 2 | Grade 10, 10A, English, Newton's third law, 45 minutes, Direct instruction, both documents | English text, explanation before activity |
| 3 | Grade 9, 9A, Arabic, القياس والأرقام المعنوية, 30 minutes, Direct instruction, both documents | Calculated answers, slide count |

For each lesson:

| Step | Accept when |
|---|---|
| Read all statements and the example | No wrong fact is shown as verified |
| Solve every confirmed question yourself | Every key is right and there is only one right choice |
| Compare questions with objectives | Each question measures its objective, or the lesson says that an objective is open |
| Read the review list | Every item has an understandable reason |
| Share a section with an open item | ORBIT refuses |
| Correct one item, accept another | Both leave the list, and the lesson is not called `Verified` |
| Open the PowerPoint | No repair message, no answer on a student slide |
| Open the preparation in Word | One page, same Ministry form |
| Open a shared lesson as the student | No teacher notes and no unconfirmed question |

One wrong confirmed key, or one wrong fact shown as verified, is a failure. Too many items to review is a weakness, not a failure. For anything wrong, run `Start-TeacherDemo.ps1 -Log` and keep the file.

## 5. Known limitations

**Release blocker**
- RB-1: in the student tutor an added "not" could pass the check. Fixed later on 2026-12-24 and accepted for the experimental demonstration only. See `AI-RELEASE-BLOCKERS.md`.

**Correctness**
- Two prepared wrong statements are still seen only by the AI review: a consumer named as the wrong level of a food chain, and two atom counts exchanged. A changed condition or relation in new wording can pass in the same way.
- The sources and the answer sheets were written by Claude. A teacher of each subject has not checked them.
- The checks compare with the source. A mistake in the source itself is not found.

**More work for the teacher than needed**
- English one-word examples ("walk", "walked") and lines such as "Students know verbs such as ..." are doubted although they are right.
- A right sentence with other wording is sometimes doubted (5 of 217 statements accepted in earlier lessons).
- "Which sentence is in the past simple?" and questions about a printed food chain usually stay unconfirmed.
- The link between a question and its objective compares words. It can be wrong when objectives share most of their words.

**Documents**
- 30-minute lessons can have more than 8 slides (English 11 for the teacher, Arabic 9). Repeated definitions are not merged.
- An Arabic correction can print "الصواب: الصواب أن".
- For Codex: numbers and bullets on the left of Arabic slides, small text, much empty space.

**Operation**
- A process killed between saving and charging leaves a saved lesson that was not charged.
- Hosted evaluations and integration tests can still use the same isolated test database, so they must not run at the same time. The main database is not involved.
- Three privacy points of the school reports stay open; see `AI-CANCELLATION-RELIABILITY-2026-12-23.md`.

**Not done, waiting for a decision**
- The improvements for English examples, question alignment, slide condensation and separate evaluation databases were designed and not written.
- Hidden lessons and consistency tests were not run.

## 6. Fixes after the first acceptance test (2026-12-24)

1. A correction request repeats the field rules of the parts it corrects.
2. A correction that loses the calculation, most steps, or all materials, variables, columns or analysis is not used. The original stays, not verified.
3. An example whose situation holds its result, or whose calculated answer has no right calculation, is not used on slides or in the preparation. In a saved lesson it stays on the lesson page.
4. An activity needs two different instructions, and a results table when students measure. Otherwise it is incomplete and not on the slides.
5. Questions about "Y increases or decreases as Z increases while X is constant" are decided from the source sentence with the same condition (`RelationAnswerValidator`).

Checks: `SavedLessonChecks` (with the saved lesson as fixture) and the correction tests in `StructuredLessonTests`. The new correction request was never sent to the real model. The Word exporter was not changed, because the two pages were not reproduced.
