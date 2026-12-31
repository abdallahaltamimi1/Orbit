# AI release blockers

Points that must be solved before the AI functions are released to real students. A demonstration with invented accounts is not a release.

**State on 2026-12-24:** the owner accepted the student tutor for experimental demonstration use only, and froze the teacher and the student AI engines. **Release to real students is not approved.** What still stands in the way is listed under "Before real students" at the end.

## RB-1: a false negation can pass verification in student answers

| | |
|---|---|
| Status | **Fixed, and accepted by the owner on 2026-12-24 for the experimental demonstration.** Recorded 2026-12-23. The limits below still apply |
| Was shown to be affected | The student tutor (`EducationalTask.Tutor`) and student explanations (`EducationalTask.Explain`) |
| Same comparison, not shown yet | Quiz checks (`RagService.Quiz.cs`) and every other task that is not a teacher lesson. A direct question refused this example |
| Not affected | Teacher lessons (`EducationalTask.TeacherLessonPlan`) |

**Example** (biology, written by hand for the test). The source says that the plant cell **has** a wall and that the animal cell has none. The model says «الخلية النباتية ليس لها جدار خلوي يدعمها ويحميها», "the plant cell has **no** wall". The student receives this sentence with a source marker.

**Cause**: `SourceSupport` compares a sentence with windows of 30 words. The "not" of the neighbouring sentence stands in the same window, so the added "not" looks supported. An added "always" or "unless" can pass in the same way.

**Proof**: `A_student_never_receives_a_sentence_with_an_added_negation` in `LessonFalseRejectionTests.cs` goes through the whole engine. It failed for both tasks on 2026-12-23 and is now skipped with the text "RELEASE BLOCKER RB-1", so every test run shows it.

The Skip was removed on 2026-12-24 and the test passes.

**The fix**: `SourcePolarity` compares a statement with the one source sentence that shares most of its words, not with a window of 30 words. It checks "not", "always / never / only" and "unless / without", in Arabic and English. It is used for:

| Text | Where | What happens to a refused sentence |
|---|---|---|
| Tutor | `LessonVerifier.ForStudent` | One correction by the model, then the step is not shown |
| Explanations, summaries, hints, direct answers for a student | `RagService.Polarity.cs` | The sentence is left out. Nothing is shown when no sourced sentence is left |
| Student quiz | `RagService.Quiz.cs` | The question is not used |

Teacher lessons do not use it and work as before.

**What it cannot do**

- A source line that names a common mistake counts as denied. This works by fixed phrases ("common mistake", «خطأ شائع» and similar), so another wording is read as a fact.
- It compares words, not meaning. A false sentence without any of these words is left to the other checks.
- An explanation, summary or hint in another language than its source is not compared. The tutor translates its cited lines first and compares the translation.
- It is strict: when two source sentences fit equally well and disagree, a correct sentence can be refused too.
- It checks what ORBIT tells the student. How the model marks a student's own answer that has a wrong "not" was not changed.

**Done when**

1. The skipped test runs and passes. **Done.**
2. Added and dropped "not", "always", "only" and "unless" are tested in Arabic and English, in several subjects. **Done** in `SourcePolarityTests.cs` (biology, physics, chemistry, history, grammar), through the whole engine for the tutor, explanations, summaries, hints and direct questions, and in `QuizCheckTests.cs` for the quiz. A dropped "always" or "only" is accepted on purpose: the sentence then says less than the source and is still true. A condition in its own clause ("..., unless the river was frozen") may be left out of a paraphrase, but not out of a quotation.
3. The existing tutor and quiz tests still pass. **Done.**
4. The owner has approved the result. **Done 2026-12-24, for the experimental demonstration only.** In the manual trial of Newton's first law the tutor answered correctly that a moving body needs no net force. One trial with one text supports the fix, but does not prove it for every subject.

## Answers given away by examples

Fixed 2026-12-24 (`TutorLeak`): an example or explanation may not print the answer of a waiting question or share two of its values, also in another unit. Offline checks cover 4 relations, 3 levels and 25 fixed seeds. In the accepted trial of Newton's second law the example and the calculation used different numbers. This is one case with the real model. A paraphrased answer in words is found only when one sentence holds nearly all of its words.

## Before real students

Nothing here blocks the demonstration. Each point needs a decision or work before a release.

| Point | State |
|---|---|
| Provider terms: the NVIDIA trial does not allow personal data or production use | Open. Real students need another agreement or the local model |
| Recruitment assistant | Open. Invented accounts use NVIDIA, real applicants only the local model. The consent of an application does not name AI yet. See [AI-RECRUITMENT.md](AI-RECRUITMENT.md) |
| Local model for the tutor | Slow on this computer, and not accepted in a manual tutor trial |
| Provider without response | Seen in both trials on 2026-12-24. The student gets a message and can try again |
| A student's own answer with a wrong "not" | The model marks it. No separate check |
| Definitions and general rules | Can still be worded too broadly, see [AI-SCIENTIFIC-CONTENT-LIMITATIONS.md](AI-SCIENTIFIC-CONTENT-LIMITATIONS.md) |
| Manual coverage | Arabic physics only. English, other subjects and the student quiz were not tried by hand with this version |
