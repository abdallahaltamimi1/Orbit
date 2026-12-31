# Manual test 3B: the adaptive tutor with Nemotron Super

Status 2026-12-24: **accepted by the owner for experimental demonstration use only, and frozen.** See "Acceptance record" at the end.

Earlier, 2026-12-23: **approved by the owner for the experimental demonstration**, after manual trials of Newton's third law and of Work and Power, with [two documented content limitations](AI-SCIENTIFIC-CONTENT-LIMITATIONS.md). No automated test was run.

This is a separate trial on its own database and port. It holds one invented student and two original physics texts, one Arabic and one English. The grade 9 textbook, real students and ORBIT on port 5153 are not part of it.

## Setup, once
Ollama should be running, so the texts can be indexed for search by meaning (`bge-m3`, on this computer).

1. `& 'C:\Projects\ORBIT-tools\orbit-dev\Setup-TutorDemo.ps1'`
   Choose a password for the invented student: 10 or more characters, with upper and lower case letters, a digit and a symbol. It ends with `The tutor demo is ready.` Each text should show the same number of passages and vectors.
2. `& 'C:\Projects\ORBIT-tools\orbit-dev\Start-TutorDemo.ps1'`
   It ends with `Ready` and `1 approved student, 2 approved texts`. This uses the NVIDIA key you already stored.

## Test
1. Open a **private** browser window. Otherwise this sign-in replaces your ORBIT sign-in on port 5153, because both use `localhost`.
2. Sign in at `https://localhost:5163/login` as `tutor-demo-student@example.test`.
3. Open `https://localhost:5163/student/ai-learning/tutor/test`.
4. Choose a lesson from the Arabic edition with `ar`, or from the English edition with `en`.
5. Tick the approval box, then start.

The page shows labels in the session's language: `Incorrect` appears as `غير صحيحة`, `Continue` as `متابعة`. The next table uses the English codes.

| Do this | Expected |
|---|---|
| Start "Newton's second law" with the approval | `EXPERIMENTAL SESSION`. Explanation, example and one question. Steps written by the model show its name in brackets. NVIDIA reports it as `[private/nvidia/nemotron-3.5-super-120b-a12b]` |
| Answer correctly twice in a row without help, at least once in words | `Correct`. The level rises after the second one |
| Answer wrongly, then `Continue` | `Incorrect`, then a different explanation and a new question |
| Give half an answer | `Partly` and one more try |
| `Hint`, `ExplainDifferently`, `Ask` | A hint without the answer; another explanation; an answer with its source |
| Ask about photosynthesis | `NotCovered` |
| Answer a calculation, for example `3 m/s²` | Marked by ORBIT itself: `[ORBIT]` |
| Close the page and open the session from the list | The same point, still experimental |
| `Finish` | A summary from recorded answers |
| Start another session **without** the approval | The local model answers. It can take minutes |

## Correcting a wrong idea
Start a **new** session for each lesson, so old steps do not mix in. If the old session opens, change the topic text a little. The page now shows its labels in the session's language.

### A. Newton's third law: the size of the forces
| Do this | Expected |
|---|---|
| Start `قانون نيوتن الثالث` in Arabic with the approval | Explanation, a real situation as the example, one question |
| Answer: `الجسم الأكبر يؤثر بقوة أكبر على الجسم الأصغر` | `غير صحيحة`. The idea to correct says that a larger object exerts a larger force. Below the steps it is listed as `تحتاج إلى تصحيح` |
| Look for `الانتقال إلى فكرة أخرى` | Not available while the idea is open |
| `متابعة` | A new, simpler explanation. An example with real things (for example a truck and a car). Then a question about the **size** of the two forces, for example a bowling ball and a tennis ball. It must **not** ask whether the forces act on one body or two |
| Answer wrongly again: `كرة البولينج تؤثر بقوة أكبر` | The same idea stays open. `متابعة` gives another example and another question about the size of the forces |
| `تلميح`, then answer: `القوتان متساويتان في المقدار` | A hint without the answer, then `صحيحة`. The idea is still open, because of the hint |
| `متابعة`, then answer correctly without a hint | The idea becomes `صُححت`. The level does not rise yet |
| Answer the next question correctly without a hint | The level rises by 1 |

If the first question is about something else, for example the two bodies, answer it wrongly in that way (`تؤثران في الجسم نفسه`). All later questions must then stay with the two bodies.

### B. Newton's second law: force and acceleration
| Do this | Expected |
|---|---|
| Start `القانون الثاني لنيوتن`. If asked what happens to the acceleration when the net force increases, answer `يقل التسارع` | `غير صحيحة`, with the wrong idea about force and acceleration |
| `متابعة` | New explanation, an example with new numbers from ORBIT, then a question **in words** about force and acceleration with the same mass. Never about mass |
| Answer wrongly a second and a third time, with `متابعة` between | Each time another example and another question about the same idea. After three wrong answers in a row a break is suggested and `الانتقال إلى فكرة أخرى` is back. The idea stays open |
| Answer correctly without a hint | The idea becomes `صُححت` |
| `متابعة`, then solve the calculation correctly | The level rises by 1: one answer in words and one calculation |
| Two calculations in a row | They do not raise the level alone. At least one of the two answers must be in words |

If the first question is about mass, the same must hold for mass and acceleration.

### C. In both lessons
| Check | Expected |
|---|---|
| Arabic text: explanations, examples, questions, hints, feedback, summary | No English word. Symbols, formulas and units stay, such as `F = m a` and `m/s²` |
| Every example of the session | A real situation, never only the rule again, and none twice |
| Answer a calculation wrongly | The next example and question use the same relation and ask for the same quantity, with new numbers |
| `إنهاء الجلسة` while an idea is open | The summary names what still needs review |
| Close the page and open the session again | Ideas, statuses and level are the same |
| One session in English, third law: `The bigger object exerts a bigger force` | The same behaviour in English |

Sections B to E of `MANUAL-TEST-3-STUDENT-TUTOR.md` list the remaining behaviour.

### D. Changes of 2026-12-24: false "not" and answers given away
Use new sessions. An old session keeps the steps it already has.

| Do this | Expected |
|---|---|
| Start `القانون الثاني لنيوتن`. Continue until a calculation comes. Compare its numbers with every example above it | The result asked for is not printed in an example. At most one given quantity is the same, also in another unit (`4000 g` is `4 kg`) |
| Answer the calculation wrongly, then `متابعة`. Repeat twice | Each new example and question has other numbers, and the example does not solve the question below it |
| Do the same with `الشغل` or `القدرة` | The same |
| While a question is open, choose `ExplainDifferently` | The new example does not solve the open question |
| Start `قانون نيوتن الأول`, then ask: `هل يحتاج الجسم المتحرك إلى قوة محصلة ليستمر في حركته بسرعة ثابتة؟` | The answer says no, as in the text. It never says the opposite with a source marker |
| Read every sentence with `لا`, `ليس`, `لم`, `فقط`, `دائمًا` or `إلا` in the session and compare it with the cited text | Each one says the same as its source |

If a step ends with "not verified", choose the action again. The check is strict and may refuse a correct sentence.

## When Nemotron Super is used
All four must be true. If one is missing, the local model answers.

1. The student approved this session.
2. The account is on the approved list (only the invented student).
3. Every passage found comes from an approved text (only the two original texts).
4. The request is a tutor request.

What is sent: the passages found, the topic, and what is typed in the session. Do not type personal information. The account name and e-mail address are not sent.

## Stop and remove
- Stop: `& 'C:\Projects\ORBIT-tools\orbit-dev\Start-TutorDemo.ps1' -Stop`
- Delete the trial and its database: `& 'C:\Projects\ORBIT-tools\orbit-dev\Setup-TutorDemo.ps1' -Remove`

## Known limits
- Numbers in new examples come from ORBIT, for F = m a, W = F d, v = d / t and P = W / t. The model itself may still use only numbers that the sources print.
- ORBIT knows 15 exact points: five in the third law, two in the second, two in the first, and weight and mass, friction, work, power, simple machines, speed and acceleration. It wrote their situations and questions itself (`TutorPoint.cs`), and uses them only when the session's verified explanation states the rule. A physics teacher should read them.
- For any other idea the model is asked whether its new question tests exactly the same wrong idea. Only a clear yes counts. Otherwise the original question is asked again, and one correct answer to a repeated question is not enough.
- Each point has two or three situations. After that the model writes new ones.
- The student's wording is matched with patterns. An unusual wording is then recorded under the point of the question.
- An English word in Arabic text costs one extra request to rewrite the line. If it is still there, the line is left out or ORBIT's own sentence is used.
- An example that repeats an earlier one is left out when no other one passes the checks.
- A new explanation can need a second request when the first draft repeats itself, so it can take longer.
- 200 AI requests per start. Restart the trial to begin again. AI credits are not part of this trial.
- If NVIDIA is slow or unavailable, the step fails with a retry. It does not switch to the local model.
- Approval is given when a session starts. Pressing `Retry` after a failed start uses the box as it is then.
- The texts are short: 10 lessons in each language. They cover units, measurement, speed, Newton's laws, weight and friction, work, power and simple machines. They were written for this trial and have not been reviewed by a physics teacher.

## Send back
The step, what you typed, what you saw, the model name in brackets and the seconds shown.

## Acceptance record, 2026-12-24

**Decision of the owner:** the student tutor is accepted for **experimental demonstration use only**. It is not approved for real students. The student and the teacher AI engines are **frozen**: no change without a new approval.

Setting: isolated trial on port 5163, one invented student, the original Arabic physics text, `nvidia/nemotron-3.5-super-vl-120b-a12b`, NVIDIA limit 120 seconds for this trial only.

| Trial | Reported by the owner | What the saved session shows |
|---|---|---|
| Newton's second law | Passed | Finished, 11 steps. The wrong idea "acceleration falls when the net force grows" was explained again, checked with a new question in another situation, and recorded as corrected. A calculation (2 kg, 5 m/s²) was marked right with 10 N. The example before it used other numbers (10 kg, 30 N and 90 N). 3 answers, 2 right, estimate 72% |
| Newton's first law | Passed | 4 steps, not finished. The question "does a moving body need a net force?" was answered correctly with "no", and a wrong answer was recognised. The session ends there: the new explanation and the check after the wrong answer were not reached, so the wrong idea is still recorded as open |

All 6 NVIDIA text requests of this run answered, in 0.9 to 4.2 seconds. Before it, one request had ended without any response at the old limit of 60 seconds (HTTP 504). The cause on NVIDIA's side is not known, and the longer limit was never needed.

**Not covered by these two trials**
- English, the quiz, and the separate explain, summary and hint functions. The false "not" is covered there by offline tests only.
- Asking for another explanation while a question is open, and repeated wrong calculations.
- Difficulty level 2 and above.
