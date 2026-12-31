# AI lesson engine: evaluation plan across subjects

2026-12-24. **A plan only. No hosted request was sent for it, and none will be sent before it is approved.**

Goal: a general engine that makes correct lessons in physics, mathematics, chemistry, biology, Arabic and English. No browser test, no change to the main database, no commit, no merge. Provider: Nemotron Super, unchanged. Verification rules are not lowered.

## 1. Limits

| Earlier proposal | Now |
|---|---|
| At most 16 requests per lesson, 20 in the evaluation runner | Removed as a target and as a cut-off |
| Half of the 45-minute lessons within 100 s, 95% within 180 s | Removed as a pass criterion. Time is only reported |
| Token estimates per lesson | Removed as a target. Tokens are only reported |

What stays, because it prevents endless loops and not cost:

- The engine's own bounds: two correction rounds, eight parts per round, three question rounds, two generation attempts.
- The connection timeout of 240 s for one request. It ends a request that hangs. If a real answer is cut off by it, I report it and raise it.
- A loop alarm in the runner. In step 0 I calculate the highest number of requests the engine's bounds allow and set the alarm just above it. Reaching it means a fault in the code, and the run stops.

## 2. What is already known

**Reused, not repeated**

| Result | Used for | Not enough for |
|---|---|---|
| Hooke's law, Arabic, grade 9, inquiry, 45 minutes (hosted, 11 requests, 18,368 tokens, 109 s) | Lesson text, correction and activity in Arabic physics | Its questions: the question prompt changed afterwards |
| Structured lesson probe (1 request) | The model follows the lesson schema | Content |
| Nemotron Super, 12 of 12 short physics cases | Choice of the model | Whole lessons |
| Offline suites (1190 integration, 776 engine, 603 template checks) | Regression protection | Real model behaviour in new subjects |

**All hosted lesson evidence so far is physics.** Reading the code already shows where other subjects can fail:

1. `DerivedCalculation` confirms a calculated answer only for a plain product or quotient (`d / t`, `m a`). An equation such as `2x + 3 = 11` or `a² + b² = c²` cannot be confirmed, so such questions would wait for the teacher.
2. I found no check that a chemical equation is balanced or that its formulas match the source.
3. `LessonContentCheck` contains a few rules written for mechanics. They must stay silent in other subjects.
4. Arabic and English lessons are about language itself: example sentences, word endings, deliberate wrong sentences. The rule "every fact needs a printed source sentence" can refuse correct new examples.

These are expectations from the code. Step 0 proves or refutes them without a hosted request.

## 3. Steps

**Step 0. Offline preparation (no hosted request)**

- Write 14 original source texts (the six hidden ones come later, in step 3) of about 500 to 900 words, each with an answer sheet written before any lesson is generated. They are from no book and name nobody. Each has a neighbouring topic, so that finding the right passage is tested too.
- Write about 20 correct and 20 wrong statements or answers per subject and run them through ORBIT's checks. This measures wrong acceptance and wrong refusal per subject.
- Make the runner general (subject, grade, language, strategy, duration from a file) and let it write all documents as real files. Rehearse every lesson with scripted answers.
- Fix what fails, with general rules only. A new check must work for the whole kind of problem ("equations in one unknown"), never for one lesson.

**Step 1. First round.** The 12 lessons and 2 refusal cases of section 4, once each.

**Step 2. Causes and general fixes.** All faults are collected first and grouped by cause. Each cause gets one general fix, tested offline with the recorded answers. Only lessons whose requests really change are generated again. At most two such rounds; what is left after that is reported, not patched further.

**Step 3. Unseen lessons.** The code is frozen. Then the 6 hidden lessons are run once, one for each subject. If they show a fault, it is reported. A fix would need new hidden lessons, not the same ones again.

**Step 4. Consistency.** The model does not answer the same way twice. Three lessons (one calculation, one experiment, one language lesson) run two more times.

I report after step 1 and at the end. I stop earlier if a wrong fact or a wrong answer key is labelled verified, because every further lesson would have the same fault.

## 4. Lessons

| # | Subject | Topic | Language | Grade | Strategy | Min | Tests above all |
|---|---|---|---|---|---|---|---|
| P1 | Physics | Hooke's law (**reused**) | ar | 9 | Inquiry | 45 | Experiment, relation |
| P2 | Physics | Ohm's law | en | 10 | Direct + cooperative | 45 | Calculation, units |
| P3 | Physics | Conduction, convection, radiation | ar | 8 | Discussion | 45 | No forced formula |
| M1 | Mathematics | Linear equations in one unknown | ar | 8 | Problem-based + differentiated | 45 | Steps, no units |
| M2 | Mathematics | Pythagoras' theorem | en | 9 | Discovery | 60 | Squares, roots, diagram |
| C1 | Chemistry | Conservation of mass and balanced equations | ar | 9 | Direct | 45 | Formulas, balancing |
| C2 | Chemistry | Acids, bases and indicators | en | 10 | Inquiry + cooperative | 60 | Safe experiment, pH |
| B1 | Biology | The circulatory system | ar | 7 | Cooperative + game | 45 | Sequence, no formula |
| B2 | Biology | Food chains and energy | en | 8 | Project | 90 | Long lesson, percentages |
| A1 | Arabic | المبتدأ والخبر | ar | 5 | Direct + game | 30 | Word endings, new examples |
| A2 | Arabic | التشبيه وأركانه | ar | 9 | Brainstorming + discussion | 45 | Open answers |
| E1 | English | Past simple | en | 6 | Game | 30 | Forms, deliberate wrong sentences |
| E2 | English | Topic sentences and paragraphs | en | 8 | Flipped | 45 | Writing task, no single key |
| R1 | Refusal | A topic the source does not cover | ar | 9 | Direct | 45 | Clear refusal, no charge |
| R2 | Refusal | A source that contradicts itself | en | 9 | Direct | 45 | Teacher review, never verified |

All 11 strategies of ORBIT appear, with grades 5 to 10 and 30 to 90 minutes.

**The hidden six** are one per subject. Two of them cross languages: an Arabic lesson from an English source and the reverse. Their texts are written after the code is frozen, so I cannot fit the code to them.

## 5. What is checked in every lesson

| Part | Checks |
|---|---|
| Generation | Objectives, explanation, examples, activity and phases fit subject, grade, strategy and duration |
| Science | **Every** statement, formula, number and key is compared with the answer sheet, not only those ORBIT doubts |
| Questions | Every objective has a question, one correct answer, no answer inside the question or hint |
| PowerPoint, teacher and students | File opens, slide count, no cut or overlapping text (slides looked at as pictures), no answers in the students' copy |
| Official Word preparation | The real `.docx`, all fields, times add up, template unchanged, page count |
| Worksheets | Same questions as the lesson, answer key only with the teacher |
| Agreement | Lesson, slides, Word and worksheet give the same facts, numbers and questions |
| Sharing | An unverified part cannot reach students |

Files are rendered with LibreOffice. Microsoft Word is installed on this computer, so page breaks of the Word preparation can also be checked there, hidden and in a process of its own. I will never close a Word window that is yours.

**A limit of my own review**: I compare every lesson with the answer sheet, but I am also an AI and I wrote the sheets. A teacher of each subject should read at least one lesson per subject before a release.

## 6. When it passes

| Area | Criterion |
|---|---|
| Wrong fact or wrong key labelled verified | **0** in every lesson |
| Wrong statements of step 0 accepted | 0 |
| Correct statements of step 0 refused | At most 10% in each subject |
| Usable lessons | Every lesson with a proper source is complete: verified or "needs teacher review", with its open points named |
| Subjects | Each subject passes by itself. A good average does not cover a weak subject |
| Documents | All files valid, agree with the lesson and leak no answer |
| Refusals | R1 and R2 right, nothing charged for a refused lesson |
| Hidden lessons | The same criteria, without a code change |

The share of fully verified lessons is reported for each subject, without a target. A target would invite looser checks.

26 lessons cannot prove that every lesson will be right. Teacher review stays part of the design.

## 7. Expected size (estimates, not limits)

| | Lessons | Requests | Tokens |
|---|---|---|---|
| Step 1, 12 lessons and 2 refusals | 14 | 130 to 200 | 250,000 to 400,000 |
| Step 2, lessons generated again | 0 to 16 | 0 to 240 | 0 to 480,000 |
| Step 3, hidden lessons | 6 | 65 to 100 | 120,000 to 200,000 |
| Step 4, repetitions | 6 | 65 to 100 | 120,000 to 200,000 |
| **Together** | 26 to 42 | **260 to 640** | **490,000 to 1,280,000** |

They come from one measured lesson and are rounded up, because the new sources are longer. Model time is about 2 to 4 minutes for each lesson. Whether the NVIDIA trial account allows this many requests is not known: NVIDIA publishes no fixed number. If it refuses, I stop, keep everything and report it.

Every request is stored with its number, purpose, tokens, seconds and repeats, without the key. The report gives them per lesson, per subject and in total, with all failures.

## 8. Privacy and safety

- Only original texts written for this evaluation are sent. No textbook passage, no real person, no school data.
- An invented teacher on the isolated test database. The normal hosted approval check stays on, for this teacher and these sources only.
- The key is read from its encrypted store for the running process and is never printed or saved.
- The student tutor, reports, payments, recruitment, video and frontend files are not touched. RB-1 stays open.

## 9. What approval covers

1. Steps 0 to 4 with hosted requests as described, for these original texts only, in all six subjects.
2. General engine fixes in steps 0 and 2, without commit or merge.
3. Opening the generated files in Microsoft Word, hidden, to check page breaks.
