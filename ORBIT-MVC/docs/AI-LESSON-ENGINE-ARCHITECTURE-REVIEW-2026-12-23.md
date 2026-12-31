# ORBIT lesson engine: architecture review

Date: 2026-12-23. Read-only review. No code, database or running program was changed, and no AI request or browser test was made. Nothing was implemented when it was written.

**Status**: Phase 0 is approved at the engineering and offline level. Phase 1 is approved at the same level, see [LESSON-MODEL-CONTRACTS.md](LESSON-MODEL-CONTRACTS.md). Phase 2 is approved at the same level, see [AI-LESSON-ENGINE-PHASE-2-REPORT-2026-12-23.md](AI-LESSON-ENGINE-PHASE-2-REPORT-2026-12-23.md). One hosted lesson was made with it afterwards, see [AI-LESSON-ENGINE-HOSTED-EVALUATION-2026-12-23.md](AI-LESSON-ENGINE-HOSTED-EVALUATION-2026-12-23.md). The improvements that followed are built and wait for approval, see [AI-LESSON-ENGINE-PHASE-2-IMPROVEMENTS-2026-12-23.md](AI-LESSON-ENGINE-PHASE-2-IMPROVEMENTS-2026-12-23.md). Phases 3 to 5 have not started. Phase 3 is implemented and waits for approval, see [AI-LESSON-ENGINE-PHASE-3-2026-12-23.md](AI-LESSON-ENGINE-PHASE-3-2026-12-23.md).

**How to read the labels**
- **Confirmed**: seen in the code, in a stored lesson, in the trial log or in a downloaded file.
- **Likely**: the evidence points to it, but the cause is not proven.
- **Assumption**: not measured. It says how it would be checked.

**Evidence used**: the code of `Orbit.Ai` and `Orbit.Web/Ai/TeacherStudio`, the six Create lessons stored in the trial database, the trial log, and the downloaded Word and PowerPoint files. "The latest lesson" means the Arabic Measurement and Significant Figures lesson of 14:06 on 2026-12-23 (draft `e10fdcec`), made with the newest build.

## Summary

1. ORBIT keeps a lesson as **labelled free text**, not as structured data. Every later step has to guess what each line is: a scientific claim, a classroom instruction, a question or an answer. Most defects since the first trial come from those guesses.
2. The guesses are word lists and patterns: about 91 in the engine's `Rag` folder and 83 in `TeacherStudio`. Each new lesson brings wording that the lists do not know. This is why one fix has led to the next, including mine.
3. **The latest lesson contains a wrong answer that ORBIT marked as confirmed.** This is the most serious finding. See D1.
4. The second AI reading of statements does not separate good lines from bad ones. In the latest lesson it refused 65 of the 75 lines it was given, including sentences made only of the source's own words.
5. Proposal: a typed **lesson model** as the single source of truth. The field a text is in says what it is, so ORBIT no longer has to guess. The retrieval, calculation, document and job code is kept.
6. All real evidence so far is Arabic, grade 9, physics, 45 minutes and one short source text. **No claim about general reliability can be made today.**

## 1. Current architecture and data flow

```
Teacher form
  -> background job (TeacherLessonJobHandler)
  -> TeacherStudioService.GenerateAsync      class, curriculum and quota checks
  -> CreatePlanAsync                         ORBIT chooses the phases and minutes
  -> LessonPlanText.LessonRequest            ONE long text prompt: 7 sections, about 25 line labels
  -> RagService.AskAsync
       HybridRetriever -> PromptBuilder -> model
       -> LessonVerifier (numbers, units, formulas, words, meaning)
       -> LessonContentCheck, StatementSubject
       -> second AI reading of the statements
       -> up to 2 correction rounds, then up to 2 "leave the line out" rounds
       -> still a refused line? the WHOLE lesson is thrown away and generated again (2 attempts)
  -> TeacherStudioParser, LessonTeachingText  text is parsed back into parts
  -> CompleteTeachingAsync                    asks again for a missing part (up to 3 requests)
  -> draft saved: text per section + plan     charged once
  -> AddLessonQuestionsAsync                  up to 3 rounds, 12 engine requests
Outputs, no AI:
  Word preparation  <- PreparationFromLesson  -> Ministry template
  PowerPoint        <- StudentDeckBuilder     -> PptxDeckRenderer
```

| Area | How it works today | Main files |
|---|---|---|
| Retrieval | Word search plus meaning search, page range bonus, one edition only, official title in the source's language. Private text cannot leave the machine | `HybridRetriever`, `PassageMerger`, `RagService` |
| Prompt and output | Free text with labels. JSON schema output exists but is used only by Prepare Lesson and quizzes | `LessonPlanText`, `KeyedDocument` |
| Scientific check | Compares wording, meaning, numbers and formulas with the source | `LessonVerifier`, `SourceSupport`, `RagService.LessonClaims` |
| Mathematical check | Calculated, not guessed | `CalculationCheck`, `ScientificCalculator`, `DerivedCalculation`, `TeacherNumericKey` |
| Questions | One per objective. The key is calculated, or answered again by the same model and compared | `TeacherStudioService.Assessment`, `TeacherKeyCheck` |
| Activity, examples | Read from labelled lines | `LessonTeachingText` |
| Strategies | Fixed phases per strategy. ORBIT owns the minutes | `TeachingStrategies`, `LessonTeachingPlan` |
| Documents | Each document parses the lesson text again | `PreparationFromLesson`, `StudentDeckBuilder` |

## 2. Confirmed architectural weaknesses

### 2.1 Root weaknesses

| # | Weakness | Evidence |
|---|---|---|
| W1 | **No structured lesson.** The draft stores text per section. The page, the slides and the preparation each depend on parsing it | `SectionsJson`; `LessonTeachingText.Content` is called again for each output |
| W2 | **The kind of a line is guessed from its words**, although the model already wrote it under a label that says it | `ClassroomLine`, `LessonClaimSupport.IsScientificStatement`, `StatesNothing` |
| W3 | **Refusal is per lesson, not per item.** One bad line can throw away a complete lesson | Latest lesson: attempt 1 was rejected for 1 remaining line, and everything was generated again |
| W4 | **"Mentioned in the source" is treated as "supported by the source".** For keys made of a quantity, it is enough that the quantity appears in any sentence | `TeacherKeyCheck.States`, line 147 |
| W5 | **An uncalibrated AI reviewer can veto.** The same model writes, reviews and answers, so its mistakes are related | Review refused 65 of 75 lines; see D2 |
| W6 | **Duplicated text rules.** The `[S#]` marker pattern is in 12 files. There are about 10 sentence splitters and 6 or more lists of negations and absolute words. They can disagree | Search of both folders |
| W7 | **Physics rules sit inside the general path** | `LessonContentCheck`, the correction prompt's unit list, `CalculationCheck` (8 dimensions, 4 relations), slide figures for only F = ma, W = Fd, v = d/t and W = mg |
| W8 | **No stored verification result.** Job status is "Completed" even when lines were dropped. Warnings are recalculated from the text at display time | `AiJobRunResult`, `AssessmentProblem`, `MissingContent` |
| W9 | **Failure reasons travel as English text.** A failed verification is returned as `NoRelevantSources`, then recognised by the word "discarded" | `RagService` line 289, `TeacherStudioService` line 629 |

### 2.2 Confirmed defects in the latest lesson

| # | Defect | Cause |
|---|---|---|
| D1 | **Unproven key confirmed and shown on slide 10.** Question 4 asks which measurement is more precise by the instrument's smallest division: 4.07 m, 0.052 m or equal. The key says 4.07 m. The question is underdetermined: it gives neither the instruments, their smallest divisions nor the uncertainty, so neither value can be called more accurate or more precise (corrected 2026-12-23; an earlier version of this line wrongly preferred 0.052 m) | W4 and W5. The quoted evidence is about significant figures, not about precision |
| D2 | The statement review refused 14 of 14 lines, three times in a row, including «القياس هو مقارنة كمية بوحدة متفق عليها», whose words are all in the source. The reasons changed between rounds | W5 |
| D3 | Correction rounds came back and changed nothing. ORBIT repeated the same request | No check that a correction changed the text |
| D4 | **4 of 6 phases contain the general strategy text, not lesson-specific tasks** | A regression from my last fix, see 2.4 |
| D5 | The worked example gives its answer in the "given" line («4.07 m ثلاثة أرقام معنوية») and then asks for it. It is on the student slide "حاول أولًا" | `GivesAnswer` compares wording, not the value asked for |
| D6 | The activity takes measurements but has no variables and no results table, and nothing reported it. The analysis compares with a "true value" that is not given | `Missing` asks for a table only when the strategy investigates, or when variables or columns were already written |
| D7 | Good questions for objectives 3 and 4 were refused, and weaker ones then passed | W4 and W5: strict on wording, weak on meaning |
| D8 | The deck repeats an example on slide 7 and uses slides 11 and 12 for one summary | Layout decisions are made on text length |

### 2.3 Other confirmed gaps

- **Sharing with students does not check the assessment status.** `TeacherLessonSharing` checks sources, approval and size only. The teacher must still approve the share.
- **When the AI review is unavailable, the lesson continues without it, and the teacher is not told.**
- **Rendered pagination exists but is not in use.** `LessonPreparationPagination` renders the Word file and counts pages, but the export calls it only when `LocalizedExportEnabled` is on. That switch and `PdfInfoPath` are in neither the ORBIT settings files nor the start scripts I checked. The page warning therefore comes from the estimate in `PreparationPageFit`.
- **The Word result itself is good.** I converted the four latest downloaded preparations with LibreOffice: each is one A4 landscape page, with 10 pt as the smallest text. **This does not establish Word compatibility** (corrected 2026-12-23): the latest one appeared as two pages in the owner's review. Measured afterwards in Microsoft Word 16 on this computer, all six downloads are one page with the form's own font, Traditional Arabic, and two pages when Word has to replace that font with Tahoma or Segoe UI. A device without the font is therefore a possible cause, not a proven one.
- **PowerPoint files are not checked after they are made.** `OpenXmlValidator` is used only in test projects.
- **Usage records probably undercount.** They count engine requests, not the review and correction calls inside them (read from the code, not reconciled with a bill).

### 2.4 Regressions found in recent changes

| Change | Result |
|---|---|
| `ClassroomLine` (my last fix) | **Confirmed regression.** It recognises instructions by a list of verbs and misses verbal nouns such as «توزيع», «تنظيم», «مراجعة». Those lines were judged as science, refused and dropped. This caused D4 |
| Activity rules (`Align`, `Missing`) | **Likely regression.** The three earlier lessons with an activity have variables and a table. The last two have neither. The strategies also differed, so the cause is not proven |
| Question generation | **Improved coverage, not correctness.** Questions per lesson went from 0 to 2 to 4, but D1 is among the four |
| Slide limit, one-page Word, charge once, retrieval language fix | No regression found in the stored files and logs |

The compiled checks for these changes have never been run, by your testing policy.

### 2.5 Pattern across all stored Create lessons

| Lesson | Objectives | Confirmed questions | Example | Results table | General phase text |
|---|---|---|---|---|---|
| `be1316c4` Newton 2 (older version) | 4 | 0 | No | No activity | 0 of 5 |
| `5227c2e0` Speed | 4 | 0 | Yes | Yes | 0 of 6 |
| `f0b829ee` Newton 3 | 4 | 0 | Yes | Yes | 0 of 5 |
| `223bf1db` Measurement | 4 | 2 | Yes | Yes | 0 of 5 |
| `193c1fa7` Measurement | 3 | 2 | Yes | No | 0 of 5 |
| `e10fdcec` Measurement | 4 | 4, one wrong | Yes | No | 4 of 6 |

No lesson is complete on every column. Improving one column has not kept the others.

## 3. Components to preserve

- **Retrieval**: `HybridRetriever`, edition isolation, `PassageMerger`, page hints, refusal reasons.
- **Privacy**: hosted approval lists, private text stays local, trial accounts only.
- **Deterministic checks**: `CalculationCheck`, `ScientificCalculator`, `SchoolQuantities`, `FormulaEquivalence`, `DerivedCalculation`, `TeacherNumericKey`.
- **Evidence rules** of `LessonVerifier` and `SourceSupport`, with the same thresholds.
- **Structured output support** in the provider and in `KeyedDocument`.
- **Teaching plan**: strategies, minutes decided by ORBIT, teacher editing.
- **Documents**: `LessonDeckSpec`, `PptxDeckRenderer`, native charts, the Ministry template, `LessonPreparationPagination`.
- **Operations**: job queue, quota, charge once, archive, versions, saved lessons, current routes and response codes.
- **Student tutor, quizzes, reports, video**: unchanged. The tutor shares some engine classes, so shared classes may only be added to, not changed in behaviour.

## 4. Proposed unified architecture

### 4.1 The lesson model

One versioned object. The **field decides the kind of text**, so no word list is needed to classify it.

| Part | Fields |
|---|---|
| Objective | id, verb, text, essential |
| Claim | id, text, kind (source fact, derived, assumption), evidence: passage and exact quote |
| Definition, relation | term or formula, symbols and units, evidence |
| Worked example | objective ids, given, **asked**, steps, **answer**, kept in separate fields |
| Activity (optional) | question, type, materials, steps, variables, measured quantities, table columns, reference value and its origin, conclusion as claim ids |
| Phase | strategy, minutes, teacher task, student task |
| Question | objective id, stem, options with fixed ids A to D, correct id, evidence, how the key was verified |
| Summary | claim ids only, so it cannot say anything new |
| Verification | outcome, and a list of findings per item |

Consequences:
- Teacher and student tasks are never compared with the textbook as if they were science. They get only a safety check for scientific statements hidden inside them.
- A slide cannot show an answer by accident: the slide builder receives the `asked` field, and `answer` goes only to the notes or to a solution slide.
- The preparation, slides, activity and assessment read the same fields.

**Storage**: next to the teaching plan in `AssessmentJson`, which already holds the plan without a migration. Its limit is 131,072 bytes, about 65,000 characters. **Assumption**: a 60-minute Arabic lesson fits. Phase 1 measures it. If it does not fit, I ask before any migration.

**Compatibility**: `SectionsJson` stays and is written from the model, so current pages, exports, video and Codex's contracts keep working. Old lessons are read through today's parser. A section the teacher edits by hand is marked "edited by the teacher" and is never shown as verified by AI.

### 4.2 The pipeline

| # | Stage | Responsibility | Reuses |
|---|---|---|---|
| 1 | Curriculum retrieval | Returns a source pack: passages, sentences with ids, relations, quantities. Stops here if sources are missing | `HybridRetriever`, `PassageMerger` |
| 2 | Content generation | A few structured requests, each filling some fields | `RagService`, structured output |
| 3 | Scientific verification | Claims, definitions, conclusions and explanations against their evidence | `LessonVerifier`, `SourceSupport` |
| 4 | Mathematical verification | Values, units, steps and calculated keys | the calculation classes |
| 5 | Pedagogical verification | Coverage, clarity, activity logic, strategy, leaks, repetition | `Missing`, `Mismatches`, `CanAnswer`, rewritten on fields |
| 6 | Targeted correction | Sends only failed items. Everything verified is locked | the line correction idea |
| 7 | Document generation | Model to Word and slides. No AI | existing builders and renderers |
| 8 | Artifact validation | Opens the finished files and checks them | `LessonPreparationPagination`, `OpenXmlValidator` |

Every check returns the same record: **rule, item id, severity (blocks, review, note), reason, can be corrected**. Reasons are codes, not sentences to be searched.

Rules for one subject (units, relations, figures, known false statements) move to a **subject rule set**. The general path works with none. A lesson in history or biology simply has no calculation rules to run.

### 4.3 How an answer key is confirmed

| Level | Condition | Student outputs |
|---|---|---|
| Calculated | ORBIT computes the answer from the question's values and a relation or rule in the source | Included |
| Stated | **One source statement contains both what is asked and the answer**, and it does not support another option | Included |
| Teacher review | Anything else that is plausible | Not included until the teacher accepts it |
| Refused | Contradicts the source, two correct options, missing information, or the stem gives the answer | Never |

D1 would not reach "Stated": no source sentence links the smallest division to 4.07 m.

This is stricter. **Expect more questions marked for teacher review at first, mainly conceptual ones.** They are kept for the teacher and never shown as confirmed.

### 4.4 The role of the AI review

It remains, with three changes:
1. It sees one item with its own quote and answers fixed questions, instead of judging a list of lines.
2. It can send an item to teacher review, but it cannot delete a line that the deterministic checks prove word for word.
3. It must first pass a small set of labelled correct and wrong statements. Until then its result is a note only.

This does not lower a threshold. The deterministic limits stay the same, and unproven items lose their "verified" label instead of passing.

### 4.5 General validation rules

| Area | Rule on the model |
|---|---|
| Science | Every claim has a quote. A derived claim names what it comes from. An assumption is shown as one. Explanations, examples and keys are compared for contradictions |
| Objectives | Every essential objective has a claim and a question or observable task. A missing one is asked for alone |
| Questions | One correct option, fixed ids, enough information, no hidden condition, no answer in the stem |
| Examples | The value asked for must not be in `given` or `asked`. Steps must produce the answer |
| Activities | Only when the objectives or strategy need one. Steps measure the variables in the question. Any measurement requires an empty table. "Nearer to the true value" requires a reference value |
| Strategies | Every phase has a lesson-specific task. The lead strategy sets the order in all documents |
| Slides | Count from minutes and content: 6 to 8, 8 to 12, 12 to 16. No empty, repeated or one-line slide. Answers only after the task or in notes |
| Word | A4 landscape, one rendered page, signatures on it, 10 pt target and 8 pt minimum. Otherwise an explicit warning |

### 4.6 Outcomes and failure handling

| Outcome | Meaning | What the teacher can do |
|---|---|---|
| Verified | Every required check passed | Export and share |
| Needs teacher review | Usable, with a list of items to look at | Export for the teacher. Share after accepting or removing the items |
| Assessment incomplete | An essential objective has no confirmed question | As above, and "create missing questions" |
| No curriculum source | Nothing suitable was found | No lesson, no charge, a clear reason |
| Science not verified | Essential content failed after the corrections | No export or sharing. Verified parts are kept for a retry, no charge |
| Document problem | The lesson is fine, a file is not | Create that file again, no AI request |

The outcome is stored with the lesson and returned next to the current codes, so Codex can add it when ready.

**Correction limits**: at most 2 rounds per item. Stop when an item comes back unchanged or the same reason repeats. Never regenerate the whole lesson because of one item. A hard request and time limit applies to each lesson.

## 5. Required changes and priorities

| Priority | Change | Solves |
|---|---|---|
| **P0** | Key rule from 4.3 | D1, D7, W4 |
| **P0** | AI review no longer vetoes proven lines. Stop unchanged corrections | D2, D3, W5 |
| **P0** | Stored outcome, and a check before sharing | W8, sharing gap |
| **P1** | Lesson model, adapter for old lessons, sections written from it | W1, W2, D4 |
| **P1** | Structured generation in parts, correction per item | W3 |
| **P1** | Activity, example and strategy rules on fields | D5, D6 |
| **P1** | Recorded lessons as regression fixtures | Repeated regressions |
| **P2** | Slides and preparation read the model | D8, W1 |
| **P2** | Rendered page count and file checks in use | Pagination and PowerPoint gaps |
| **P2** | Subject rule sets, one shared text helper, reason codes | W6, W7, W9 |
| **P3** | Remove the old text path for new lessons after acceptance | Maintenance |

`ClassroomLine` and `RestrictiveWording` are not extended further. The model replaces them for new lessons.

## 6. Representative evaluation matrix

Two separate suites.

**A. Deterministic regression checks**: no AI, no network, repeatable. They use recorded model outputs, including the known failures D1 to D8, plus deliberately damaged lessons: wrong unit, swapped option, two correct options, answer in the stem, invented results, missing reference value, contradiction between example and key.

**B. Real-model evaluation**: only when you run or approve it.

| # | Type | Language, source | Grade | Strategy | Min | Purpose |
|---|---|---|---|---|---|---|
| 1 | Conceptual physics | ar, ar | 9 | Direct | 45 | No calculation, no forced activity |
| 2 | Mathematical physics | ar, ar | 9 | Problem-based | 45 | Values, units, steps |
| 3 | Experimental physics | ar, ar | 9 | Inquiry | 60 | Variables, table, conclusion |
| 4 | Mathematical physics | en, en | 10 | Direct + cooperative | 45 | English path |
| 5 | Experimental physics | en, en | 10 | Discovery | 60 | English activity |
| 6 | Conceptual physics | **ar, en** | 10 | Discussion | 45 | Cross-language retrieval and keys |
| 7 | Conceptual physics | **en, ar** | 9 | Flipped | 30 | The other direction, short lesson |
| 8 | Pure mathematics | ar, ar | 8 | Problem-based + differentiation | 45 | No physical units |
| 9 | Biology or earth science | ar, ar | 7 | Cooperative + game | 45 | No formula |
| 10 | History or civics | ar, ar | 8 | Discussion + brainstorming | 45 | No formula, no experiment |
| 11 | Language lesson | en, en | 6 | Game | 30 | Very different content |
| 12 | Chemistry | ar, ar | 10 | Inquiry + cooperative | 60 | Other units and safety |
| 13 | Missing source | ar, none | 9 | Any | 45 | Must refuse clearly |
| 14 | Thin or contradictory source | ar, ar | 9 | Any | 45 | Must ask for review |

Each generating row runs 3 times, because the model does not give the same answer twice. **At least 4 rows stay hidden from development**: their texts are written after the code is frozen, and no code change is allowed between writing and running them. That tests your success criterion directly.

Rows 8 to 12 need **new, original synthetic texts**. Your current instruction is not to add subjects, so they need your approval. No textbook text would be sent to NVIDIA.

## 7. Measurable acceptance criteria

**Suite A**: 100% pass, and every damaged lesson is caught.

**Suite B**

| Area | Criterion |
|---|---|
| Wrong science or key labelled verified | **0** in all runs, judged by a person who knows the subject |
| Good items refused | At most 10% of a labelled set of correct items |
| Objective coverage | 100% of essential objectives confirmed, or the lesson is not labelled Verified |
| Usable lessons | At least 90% end as Verified or Needs teacher review when a proper source exists |
| Fully verified | At least 70% in the first acceptance round. A starting target, to adjust after the baseline |
| Activity | 100% have a matching question, variables, steps and empty table when they measure. No invented result |
| Unneeded activity | 0 in rows 1, 10 and 11 |
| Answer leakage | 0 in slides and student copies |
| Strategy | 100% of phases have a lesson-specific task |
| Slides | Count in range, file opens, no empty or repeated slide |
| Word | One rendered page with signatures and at least 8 pt, or an explicit warning |
| Time, 45 minutes | Half of the lessons within 100 s, 95% within 180 s |
| AI requests | Typical 10 or fewer, never more than 16, all recorded |
| Failure handling | Rows 13 and 14 give the right outcome every time, with no charge for a failed lesson |
| Unseen lessons | The hidden rows meet the same criteria with **no code change** |

14 rows cannot prove reliability for every lesson. Even 36 lessons without a wrong key would still allow a true rate of up to about 8%. Teacher review remains part of the design.

## 8. Effort and risks

These are my working times for writing and compiling, without your review and manual tests. They are estimates.

| Phase | Size | My time |
|---|---|---|
| 0. Safety corrections | Small | Under 1 hour |
| 1. Model, adapter, fixtures | Medium | 1 to 2 hours |
| 2. Generation and verification | Large | 2 to 3 hours |
| 3. Documents and file checks | Medium | 1 to 2 hours |
| 4. Subject rules and cleanup | Medium | About 1 hour |
| 5. Evaluation | Mostly your runs and subject review | Depends on you |

| Risk | Level | Protection |
|---|---|---|
| Nemotron handles a small schema but not a larger one. Its 12 approved evaluation cases were small | Medium | One approved probe before Phase 2. If it fails, use smaller parts or the labelled format, read into the same model |
| More questions go to teacher review | High at first | Shown clearly, measured, and improved through better evidence, not looser rules |
| Old and new lessons behave differently | Medium | Adapter, old path kept until acceptance, one switch |
| Teacher edits no longer match the model | Medium | The edited part is read again and marked as edited |
| Student tutor affected through shared classes | Medium, serious | Only additions to shared classes, plus the existing tutor checks |
| Uncommitted work is large (35 changed engine and studio files, plus new ones) | High | I recommend a local checkpoint commit before Phase 1, if you approve it |
| Checks are compiled but never run | High | Running Suite A needs your permission. It uses no AI, browser or database |

## 9. Performance and AI requests

| | Latest lesson (measured) | Earlier lesson `193c1fa7` (measured) | Proposed (estimate) |
|---|---|---|---|
| Provider requests | 25 | 8 | 7 to 10 typical, 16 maximum |
| Input tokens | 56,054 | 18,496 | 20,000 to 30,000 |
| Output tokens | 4,559 | 1,913 | 4,000 to 5,500 |
| Model time | 117 s | 62 s | 60 to 90 s |
| Total time | 168 s | not compared | 80 to 120 s |

In the latest lesson, 12 of the 25 requests were reviews and corrections that mostly changed nothing. About 40 s more went to 10 full comparisons with the source. The proposal compares each item once and repeats only changed items.

Typical proposed requests: 1 for objectives and explanation, 1 for examples and activity, 1 for phases, 1 for questions, 1 for independent answers, 1 for the review, and 1 to 4 for corrections. Word and PowerPoint need none.

The earlier lesson was cheaper because it was less complete (2 questions, no table). A complete lesson will not cost 8 requests.

## 10. Phased plan

Each phase ends with a build, a short report and your approval.

**Phase 0. Safety corrections.** The key rule, the review without veto, stopping unchanged corrections, the stored outcome and the check before sharing.
*Done when*: the recorded question of D1 is not confirmed, a sentence fully taken from the source is not removed by the AI review, and sharing an incomplete lesson gives a clear message.

**Phase 1. Lesson model.** The types, the adapter for old lessons, storage without a migration, and fixtures from the stored lessons.
*Done when*: all six stored Create lessons load into the model, current pages receive the same section format, and D1 to D8 each have a check.

**Phase 2. Generation, verification, correction.** One approved schema probe, structured parts, the four check stages on fields, and correction per item.
*Done when*: a failed item never causes a full regeneration, every item has a stored result, and the request limit holds in Suite A with a simulated model.

**Phase 3. Documents and files.** Preparation and slides from the model, rendered page count, file validation, and leak and repetition checks.
*Done when*: every fixture gives valid files within the slide range, and the page result comes from a rendered file or is labelled as an estimate.

**Phase 4. Generalisation.** Subject rule sets, one text helper, reason codes, and new lessons off the old text path.
*Done when*: the general path contains no physics rule and works with an empty rule set.

**Phase 5. Real evaluation.** Suite B in the isolated trial, run by you or with your approval, hidden rows last.
*Done when*: section 7 is met, including the hidden lessons with no code change.

## What you would be approving

1. The lesson model as the single source of truth, with sections kept for compatibility.
2. The stricter key rule, accepting more questions marked for teacher review at first.
3. The AI review as an advisor, not a veto over lines proven by the source.
4. The phase order, starting with Phase 0.

**Decisions that can wait until their phase**: a checkpoint commit (before Phase 1), running Suite A (Phase 1), one schema probe with synthetic text (Phase 2), and new synthetic texts for other subjects (Phase 5).
