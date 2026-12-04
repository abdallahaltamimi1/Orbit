# ORBIT AI — end-to-end demonstration results (Phase 5.1)

Run on the development laptop, CPU-only, against local Ollama 0.40.21 and the isolated SQLite store. No ORBIT database, no external AI service and no `ORBIT_Development` access was involved. The full transcripts quote the textbook and are kept outside Git (`C:\Projects\ORBIT-Verification\phase5\out\`); this file summarises them without reproducing book text.

Reproduce: `Orbit.Ai.Harness demo --pdf <book.pdf> --store <db> --model gemma3:4b --embed-model bge-m3 --cpu --report <md>`, then `tasks --model gemma4:12b …` (see README).

## Scripted demo — `gemma3:4b` + `bge-m3`: 26 checks passed, 0 failed

| Area | Check | Result |
|---|---|---|
| Connectivity | Ollama reachable, version and installed models listed | pass |
| Ingestion | 92-page PDF → 91 pages with text, 152 chunks, 152 embedded (bge-m3), one active version; page 4 flagged "no text layer" | pass |
| Permissions | Student sees the curriculum book through the permission-filtered view | pass |
| Arabic answers | Newton's second law; significant figures of 2.500; SI base quantities — grounded, cited, expected facts present, cited page overlaps the true page | 3/3 |
| English answers on the Arabic book | Newton's second law; significant figures — grounded, cited, answered in English (no translation step; bge-m3 bridges languages) | 2/2 |
| Outside the knowledge base | Unrelated Arabic and English questions → declined by the retrieval gate in 0.1 s with **no model call** | 2/2 |
| Shares words with the book but off-topic ("rules of football") | Passed the gate; the model refused with the sentinel; no citations shown | pass |
| Partially covered topic (vector velocity vs speed) | Answered only from one cited page (p.49), flagged "weak grounding 0.43" — **manual review recommended** | pass, flagged |
| Educational tasks | explanation, practice, hint, summary, teacher lesson prep — each returned grounded text with sources | 5 pass on the *weak* criterion — see below |
| Role boundary | Student asking for the teacher lesson-plan feature → rejected | pass |
| Tenant boundary | Same-school student retrieves a school-private note; other school's student cannot (filtered before ranking) | 2/2 |
| Failure handling | Ollama not running (4.5 s, Arabic message, no exception); model not installed (`ModelMissing`); timeout (`Timeout`, 1 s); user cancellation (`Cancelled`) | 4/4 |

## What the manual review of the task outputs found

The scripted checks for the five educational tasks only required "grounded + cited". Reading the outputs showed that was too weak, so a stricter `tasks` command was added (task-shape checks).

| Task | `gemma3:4b` (demo) | `gemma4:12b` (task checks) |
|---|---|---|
| Lesson explanation | fine | pass (1.5 k characters, 0.86 grounding) |
| Practice questions | **answer key contains arithmetic errors** (e.g. a rectangle-area answer off by about 1.6) | pass; questions and key match the cited pages |
| Hint | **revealed the final answer** it was told not to give | pass — hints only, no final value |
| Lesson summary | acceptable | pass after prompt fix (7 bullets; first try gave 11) |
| Teacher lesson plan | **one paragraph, no objectives/activity/check questions** | failed first try; **pass after prompt fix** — four sections present, cited, grounding 0.64 |

Consequences recorded in the design:
1. `gemma3:4b` is for development only; `gemma4:12b` (or better) for any user-facing pilot.
2. Generated practice answer keys and lesson-plan questions **must be reviewed by a teacher** — even in the 12B plan one check question wrote "m/s" for an acceleration. A calculator-based verifier for numeric answer keys is a follow-up.
3. Task prompts were tightened (lesson plan: four named sections; summary: at most 7 bullets). Only `lesson-plan` and `summary` were re-run after the change; `explain`, `practice` and `hint` were run once with the earlier wording (which did not change for them).
4. A "hint must not contain the answer" rule cannot be guaranteed by prompting alone; the harness check is specific to one problem. A generic answer-leak filter is open work.

## Not demonstrated

* Streaming responses, conversation memory, images/figures, OCR for scanned pages.
* Behaviour under concurrent users (requests are serialised by design).
* Results with a second subject, a second school, or Semester 2 material (not available).
