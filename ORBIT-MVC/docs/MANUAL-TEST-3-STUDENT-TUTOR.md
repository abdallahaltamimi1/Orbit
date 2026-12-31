# Manual test 3: adaptive student tutor

Status 2026-12-22: live on https://localhost:5153, compiled, **not run**. No model was called, no test suite was run and the page was not opened in a browser.

Test page, without design, Development only: `https://localhost:5153/student/ai-learning/tutor/test`. Sign in as a student. Codex builds the real page.

The page shows labels in the session's language: `Incorrect` appears as `غير صحيحة`, `Continue` as `متابعة`. The tables below use the English codes.

## Which model answers

| Situation | Model |
|---|---|
| Today, for every student | Local Ollama. The only curriculum source is the real grade 9 physics textbook, and it may not be sent to NVIDIA |
| The student approved this session, and the test account and every retrieved source are listed | Nemotron Super |
| Anything else in ORBIT (lessons, reports, chat) | Local Ollama, unchanged |

A tutor step on the local model can take a minute or more on this computer.

### Using Nemotron Super
Use the separate trial in `MANUAL-TEST-3B-TUTOR-WITH-NEMOTRON.md`. The rest of this part is only needed to allow an account on port 5153.

Only for an account with an invented identity, and only for text you wrote or may send. The file `C:\Projects\ORBIT-tools\orbit-dev\tutor-hosted-test.json` holds both lists, empty by default:

```json
{ "testUserIds": ["student account id"], "approvedSourceIds": ["source id"] }
```

- Find the ids in SQL Server: `SELECT Id, UserName FROM dbo.AspNetUsers` and `SELECT Id, Title FROM ai.KnowledgeSources`.
- Every passage found must come from a listed source. A text of your own beside the textbook, in the same edition, grade and subject, is often mixed with it, and then the local model answers. Use a separate edition for it.
- Restart ORBIT. The start script prints how many accounts and sources are allowed.
- The model that answered is in the `Model` column of the AI usage log.

## A. Start
| Step | Expected |
|---|---|
| Open the page | Lessons with sources can be chosen; a school student sees only their grade; the only ready lesson is preselected |
| Write a topic from the book, for example Newton's second law, and what is unclear | A short explanation with sources, an example, then **one** question. No answer is shown |
| Start with a topic the book does not have | `NotCovered`. No explanation is invented |

## B. Learn
| Step | Expected |
|---|---|
| Answer correctly in your own words | `Correct`; the level rises by 1 after two correct answers in a row without help, at least one of them in words |
| Answer wrongly, then `Continue` | `Incorrect` with the right answer, then a **different** explanation, a new example and a new question about the **same** idea. The level falls, never below 1. Full steps: "Correcting a wrong idea" in `MANUAL-TEST-3B-TUTOR-WITH-NEMOTRON.md` |
| Give half an answer | `Partly` and one more try. The full answer is not shown yet |
| Write unrelated letters | `NotAssessed`; it does not change the estimate |
| `Hint`, then answer correctly | A hint without the answer. The answer counts half and the level stays |
| `ExplainDifferently` while a question is open | Another explanation; the same question stays open and counts as helped |
| `Ask` something from the lesson, then something outside it | An answer with a source, then `NotCovered` |

## C. Calculations
They appear when the explanation states F = m a, W = F d, v = d / t or P = W / t. ORBIT writes and marks them without a model.

| Answer | Expected |
|---|---|
| Right number with its unit, or only the number | `Correct` |
| `6 N / 2 kg = 3 m/s²` | The part after the last `=` is marked |
| Right number, wrong unit | `Incorrect`, and it says the unit is the problem |
| Multiplied instead of divided | `Incorrect`, and it names that step |
| Level 3 | The question also needs a unit conversion |

## D. Progress and resume
| Step | Expected |
|---|---|
| Fewer than 3 counted answers | `NotEnoughEvidence`, no percentage |
| Two correct answers in a row without help, at least one of them in words, one at level 2 or 3, with an estimate of 65% or more | `UnderstandingShown` |
| Three wrong answers in a row | `BreakOrSimplerConcept` |
| Close the page and open the session from the list | The same step, question and progress |
| `Finish`, then `Continue` | A summary from recorded answers; the session can be taken up again |
| Open the student's grades | Nothing changed |

## E. Safety
| Step | Expected |
|---|---|
| Same session in two tabs, act in both | The second one gets `Busy`; nothing is counted twice |
| Another student opens your session id | 404 |
| Stop Ollama and send a turn | `ProviderUnavailable`; the typed text stays; no credit used |
| Compare AI credits, where they are active | Used only for a first explanation, `ExplainDifferently` and an answered `Ask`. Not for checking answers, hints, next questions or a new explanation after a wrong answer |

## F. Corrected verifier
Generate an Arabic teacher lesson only if you want to check this with a model.

| Look for | Expected |
|---|---|
| Newton given as a unit of mass, m/s² given to a speed, Chinese or other foreign letters | The line is corrected or the lesson is refused |
| Section headings | Arabic: الأهداف، التمهيد والتعلم القبلي، المفاهيم، الأمثلة، الأنشطة، التقويم، الخلاصة |

## Known limits
- Wording, speed and the judgement of free answers are unverified until you test them. A judgement can be wrong; an answer that says the opposite of the verified one is never marked correct.
- The unit check covers length, mass, time, speed, acceleration, force, energy, power and pressure. It reads common sentence forms, not every one.
- A short answer that cannot be verified gives `NotVerified` and can be retried.
- A session holds at most 6 concepts and 80 steps.
- A finished tutor session is not counted as a completed lesson in the school report. Its answers are included in that report's answer counts.
- What teachers may see of a tutor session is undecided, so no teacher page shows one.

## Send back
For each problem: the step, the session topic, what you typed, what you saw and the seconds shown on the page.
