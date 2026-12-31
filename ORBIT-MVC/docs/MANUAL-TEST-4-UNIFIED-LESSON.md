# Manual test 4: the unified lesson creator

Status 2026-12-23: compiled, **not run**. No lesson was generated and no test was executed.

For the faster trial with Nemotron Super see [test 4B](MANUAL-TEST-4B-TEACHER-LESSON-WITH-NEMOTRON.md).

Runs on `https://localhost:5153` with the local model (`gemma4:12b`). Nothing is sent to NVIDIA. One lesson takes about 20 to 30 minutes. The AI recommendation adds one short request. Your lessons are saved in the main database under your own teacher account.

Test page without design: `https://localhost:5153/teacher/lessons/test` (sign in as a teacher).

## A. Phases, no AI (2 minutes)
| Do | Expected |
|---|---|
| Choose "My choice", tick **Direct instruction**, 45 minutes, preview | 5 phases: 6, 14, 11, 9, 5 minutes. Total 45 |
| Tick **Inquiry** instead, preview | Other phase names and other teacher and student roles |
| Tick **Cooperative** and **Brainstorming**, preview | 6 phases, both strategies appear, total 45 |
| Type only a custom strategy, preview | One phase carries its name |
| Six strategies, 10 minutes, preview | Refused: the lesson is too short |

## B. One lesson with both documents
1. Choose a grade 9 physics lesson and, for a school teacher, the class. Keep "AI recommendation". Available resources: `spring scale, board`. Tick both documents. Create.
2. Wait. You may leave the page: the job continues, and the lesson appears under "Saved lesson" later.

| Check | Expected |
|---|---|
| Strategy line | The strategy, a reason, and `[Ai]` or `[Rules]`. `[Rules]` means that the model's recommendation could not be used and ORBIT's fixed rules chose |
| Times | `45/45` |
| Phases | Text about this lesson. "General wording" marks a phase the model did not write |
| Lesson page | Objectives, introduction, concepts, examples, activities with times and roles, resources, levels, assessment, summary, sources |
| `preparation` | Ready. Same objectives, activities and strategy as the lesson; stage times add up to 45 |
| Official Word file | Same landscape Ministry form as before |
| `pptx` | Ready. Phase overview, then one slide per phase. The teacher's role is only in the speaker notes |

## C. Editing
| Do | Expected |
|---|---|
| Change two times so the total stays 45, save phases | Saved. Preparation shows "outdated" |
| Make the total 50, save | Refused, nothing changed |
| "Make or try again: preparation" | Updated to the new times. No AI job |
| Edit the preparation on its own page, change the lesson, make the preparation again, answer Cancel | Refused, your edit is kept |
| The same, answer OK | Updated from the lesson. Your reflection is kept |
| Tick another strategy, replace | New phases with general wording. Regenerate **Activities** on the lesson page (AI) to have them written for this lesson |

## D. A document fails
Archive the preparation, change a phase, then make the preparation again. Expected: a clear message, and the lesson stays open and complete. Restore it and try again: it works, with no new lesson.

## E. Existing work
| Do | Expected |
|---|---|
| Open an old lesson and an old preparation | They open, edit and download as before |
| Share the new lesson with a class | Students see their tasks, without the teacher's role and without the level notes |
| Open the lesson's address as another teacher | Not found |

Please review definitions and general rules before using a lesson: see [known content limitations](AI-SCIENTIFIC-CONTENT-LIMITATIONS.md).
