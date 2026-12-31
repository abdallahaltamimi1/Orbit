# Manual test 4B: teacher lessons with Nemotron Super

Status 2026-12-23: the first version was tested by the owner. The teaching content, the student slides and the linked questions below are compiled, **not run**, and no PowerPoint file was opened. The scripts were only checked for syntax. No database was created and no model was called.

A separate trial with its own database and port. It holds an invented school with one teacher and one student, and the two original physics texts of the tutor trial. ORBIT on 5153, the main database and the tutor trial on 5163 are not part of it.

## Setup, once
Wait until the local lesson on 5153 has finished: the setup uses Ollama for a short time to index the texts, and both would slow each other down.

1. `& 'C:\Projects\ORBIT-tools\orbit-dev\Setup-TeacherDemo.ps1'`
   Choose a password: 10 or more characters, with upper and lower case letters, a digit and a symbol. It ends with `The teacher demo is ready.`
2. `& 'C:\Projects\ORBIT-tools\orbit-dev\Start-TeacherDemo.ps1'`
   It ends with `Ready` and `1 approved teacher, 2 approved texts`.

`Start-TeacherDemo.ps1 -Log` shows which model answered, the time, and why a lesson was refused. `-Stop` stops the trial. `Setup-TeacherDemo.ps1 -Remove` deletes it.

| Account | Use |
|---|---|
| `lesson-demo-teacher@example.test` | Creates lessons |
| `lesson-demo-student@example.test` | Same password. Only to check a shared lesson, in class 9A |

Open a **private** browser window, sign in at `https://localhost:5173/login`, then open `https://localhost:5173/teacher/lessons/test`.

Grade 9 has the Arabic text and class 9A. Grade 10 has the English text and class 10A. Choose the lesson, class and language that belong together: a class of the other grade is refused, and another language adds a translation step.

## Load the newest build
The trial copies the normal build folder when it starts, and Visual Studio locks that folder while it runs ORBIT on 5153.

1. Stop debugging in Visual Studio.
2. `dotnet build C:\Projects\ORBIT\ORBIT-MVC\Orbit.Web -c Debug -v q --nologo` must end with `0 Error(s)`.
3. `& 'C:\Projects\ORBIT-tools\orbit-dev\Start-TeacherDemo.ps1' -Stop`
4. `& 'C:\Projects\ORBIT-tools\orbit-dev\Start-TeacherDemo.ps1'`

Make a **new** lesson; the text of a saved one is not written again. One lesson uses about 8 to 25 requests, because its statements are read a second time and most questions are confirmed separately. Questions use at most 12 of them. The trial allows 200 per start.

## If the result is Rejected
`-Log` works while the trial runs. In the trial only, it has one `AI refused line` for each refused line: which check refused it, whether it is a classroom line, the reason, the line itself, and the source sentence with the most words in common. `AI rejected at lesson claim check` then counts the refused lines per reason. At most 6 can be corrected in one round; a lesson with more is refused.

## What to check in the next lesson
- Objectives and both roles are still actions («يقارن الطالب…», «راجع مع الطلاب أن…»). Only the statement inside them may have been rewritten.
- `-Log` has one line for every question that is not used: `Teacher question round` with the check's result, `Teacher question discarded` (malformed, duplicate, incorrectly assigned, not checked) or `Teacher question missing`.
- The steps of the practical activity can answer its question. `Lesson part Investigation asked again` says that ORBIT asked once more, and what is still missing.
- The slides show the explanation, definitions, law, worked example, activity, analysis, questions and summary. A rich lesson may have a few more slides than the target, because these never move to the notes. A results table needs an activity that measures something. ORBIT draws a diagram only for the relations it knows (F = ma, W = Fd, v = d/t, W = mg).

A PowerPoint is drawn from the saved lesson at each download. A lesson that was saved without concepts, examples or questions stays without them: generate a new one.

## If the result is NoRelevantSources
The same ten lesson titles exist in grade 9 (Arabic text) and grade 10 (English text). Read the beginning of the chosen line in the lesson list: it names the grade. `-Log` now shows what was really asked for:

- `Teacher lesson request`: lesson code (`newton-3`), grade, language, strategy
- `AI rejected at retrieval`: the reason with the measured value and its limit, the language of the title and of the texts

A lesson in another language than its text (grade 10 in Arabic) is searched with its official title in the text's language. Its questions usually stay unconfirmed, because an answer must stand in a sentence of the source. Use grade 9 for Arabic and grade 10 for English to test questions.

## Test questions, slides and activity
Compiled, **not run**. Use **القياس والأرقام المعنوية** in the line that begins with **grade 9**, class 9A, Arabic, 45 minutes, both documents. Do it once with **Direct instruction** and once with **Inquiry**.

| Do | Expected |
|---|---|
| Run `-Stop` | `The teacher trial was stopped (PID ...)`. ORBIT on 5153 keeps running |
| Count the confirmed questions and their objectives | One for each objective, or a warning that some have none |
| Run `-Log` | One `Teacher question round ...` line per checked question with its result, and one `Teacher question text` line with the question, its key and the independent answer |
| A question about the number of significant figures or a unit conversion | `calculated by ORBIT` in the log when the text states the rule |
| Press generate questions while an objective is open | The confirmed questions stay as they are. New ones only for the open objective |
| Count the slides | Up to 12 for 45 minutes, 8 for 30, 16 for 60. Fewer is right for a short lesson |
| Direct instruction | Explanation and example, then a practice task. No prediction slide |
| Inquiry | Question and prediction, activity, results, then the explanation |
| Read question, prediction, steps, table and analysis | All about the same change and the same measurement. Empty results table |
| Read the notes | Answers, sources, prior knowledge, and what was left out of the slides |
| Missing content on the test page | No warning only because the lesson has no formula |
| Ministry preparation in Word | Still one landscape page with the signatures |

`-Log` also saves its lines in `teacher-demo\logs\last-log.txt`, which shows the Arabic correctly in Notepad.

## Test the eight fixes
Compiled, **not run**. Use Arabic **القانون الثالث لنيوتن** in the line that begins with **grade 9** (9A) first, then one lesson about something else.

| Do | Expected |
|---|---|
| Read every statement about the net force and about action and reaction | Only action and reaction act on two different bodies |
| Look at the number of confirmed questions | More than zero. `-Log` has one line per question: `confirmed`, or why not |
| Look for "not in the source", «لا توجد مواد» and similar in the lesson, slides, preparation and Word file | None. What is absent is named on the test page and in the notes of the title slide |
| Activity slide and «مصدر النشاط» in the lesson | "Suggested activity" unless the text itself describes its steps. No results are given |
| **Inquiry** | Lesson, preparation and slides: investigation first, explanation after it |
| **Direct instruction** | Explanation and example first, activity after it |
| Direct instruction **and** Inquiry together | The investigation comes first in all three |
| Worked example | A complete question, then its solution on the next slide. No sentence twice |
| Ministry preparation in Word | One landscape page with the signatures. Long text is smaller (8 to 12 pt); the form is unchanged |

## Test the review list (Phase 0)

Load the newest build first (see above). Then create one lesson and open its page.

1. If something could not be confirmed, a list "ينتظر مراجعتك" stands above the questions. Each item says why.
2. Try to share a section that has an item in the list. ORBIT refuses and says why.
3. Correct one item (edit the section or the question and save) and accept another. Both leave the list.
4. Share again. Only confirmed questions reach the class.
5. Open a lesson from before. It opens and downloads as always. Its generated questions are in the list once, because they were made before the current answer check.
6. Open the preparation in Word on the computer where you saw two pages. If Word shows a font other than Traditional Arabic, the form's font is missing there.

## Test the student slides

| Do | Expected |
|---|---|
| Choose the grade 9 lesson | Only class 9A is offered |
| Create **القانون الثاني لنيوتن**, 9A, Arabic, 45 minutes, **Inquiry**, both documents | `Completed`. The page shows the number of confirmed questions and, if anything is absent, its name |
| Read Concepts, Examples and «النشاط العملي» on the lesson page | Real explanations, definitions, the law with symbols and units, a solution with numbers, and an activity with materials and steps. «القوة المحصلة», never «المحتلة» |
| Open the PowerPoint in PowerPoint itself | No repair message. Question with prediction, activity, an empty results table with its analysis, then explanation, example, assessment, summary |
| Worked example | The problem is alone on one slide and its solution is on the next |
| Diagram and chart | Shapes can be moved. Right-click the chart, Edit Data: the numbers open. For 12 N and 4 kg the line passes through that point |
| Read every slide, then the notes | No teacher role, time, level note or answer on a slide. They are in the notes |
| Same lesson with **Direct instruction** | Explanation and example come first, the activity later |
| Open the Ministry preparation | Same template and layout. One new line in the closing stage names the number of questions and their objectives |
| Delete all questions of a lesson, then download the PowerPoint and Word again | No assessment slide. A note in the speaker notes of the title slide and in the Word lesson, and a warning on the test page |
| Share a lesson that includes the slides, open it as the student | The slides have no speaker notes |
| Grade 10, **Newton's third law**, 10A, English | Left-to-right slides. No chart, because ORBIT draws one only for a relation it knows |

Please send `-Log` and the file for anything that looks wrong.

## Test the lesson itself
| Do | Expected |
|---|---|
| Grade 9, **القانون الثاني لنيوتن**, class 9A, Arabic, 45 minutes, AI recommendation, both documents. Create | A complete lesson with a strategy, a reason, `45/45`, and both documents Ready |
| Run `-Log` | `AI provider nvidia-super` lines with `nvidia/nemotron-3.5-super-vl-120b-a12b` |
| Read the Arabic | No English words except symbols, units and formulas |
| Open the preparation and the PowerPoint, download both | The same objectives, activities and times as the lesson. The log shows no new `AI provider` line for them |
| Choose **Inquiry** yourself, same lesson | Other phases, roles and activities |
| Change two times, keep 45, save. Then make the preparation again | Outdated, then updated without AI |
| Lesson page: regenerate one section | Only that section changes |
| Lesson page: generate questions | Questions with confirmed answers. Unconfirmed ones are left out |
| Lesson page: share with "فيزياء 9A", then sign in as the student in another private window | The student sees the lesson without the teacher's role and level notes |
| Grade 9, **الشغل** | Work is never called a force |
| Grade 10, **Newton's third law**, class 10A, English | A complete English lesson |

A lesson that fails verification twice is refused, not shown. Please send the `-Log` lines for that case.

## Privacy
Nemotron receives a request only when the signed-in account is the invented teacher **and** every passage comes from the two approved texts. Anything else is answered by the local model. Type only invented text in "Additional instructions": it is sent to NVIDIA. The account's name and email, the school and the class are not put in the request.
