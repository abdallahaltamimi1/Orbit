# NVIDIA NIM: setup and manual evaluation

Status 2026-12-22: evaluated by the owner. **Nemotron Super is approved as the primary experimental model.** ORBIT routes only the student tutor to it, within the limits below.

| Model | Result | Decision |
|---|---|---|
| Nemotron Super | 12 of 12, average 5.03 s, 14 requests | Approved, experimental |
| Nemotron Lightning | 9 of 12. Wrong units passed the old verifier; failed refusal of uncovered content and report analysis | Evaluation only |
| GLM Flash | No result reported | Evaluation only |

The wrong units, the Chinese words and the English headings from these runs are now regression cases in `EducationalContentCheckTests.cs` (compiled, not run).

## What protects ORBIT now
- Only `nvidia-super` can be selected, and only for the tutor. The other two entries stay `EvaluationOnly`; ORBIT refuses to start if one is selected.
- The tutor sends something to NVIDIA only when the student approved that session **and** the student account and every retrieved source are listed in `tutor-hosted-test.json`. Both lists are empty, so today nothing is sent and the local model answers. See `MANUAL-TEST-3-STUDENT-TUTOR.md`.
- The start script loads the encrypted key for the ORBIT process. It is never in Git or in a log.
- The evaluation sends 12 invented physics cases per model. It has no database connection.
- Two switches stay off: textbook text to a hosted provider, and text typed by users to a hosted provider.
- The NVIDIA trial is for evaluation only. Do not type a real name, school, student answer or textbook passage in it.

## Models

| Name in the tool | Model | JSON | Reasoning |
|---|---|---|---|
| `super` | `nvidia/nemotron-3.5-super-vl-120b-a12b` | Schema sent | Off (`reasoning_effort: none`) |
| `glm` | `z-ai/glm-5.3-flash` | Asked in text, then checked | No documented switch; 4,000 extra tokens allowed |
| `lightning` | `nvidia/nemotron-3.5-lightning-30b-a3b` | Asked in text, then checked | Off (`enable_thinking: false`) |

Reasoning text is measured, dropped and never shown as an answer. To use another model, change `Model` in its entry under `Orbit:Ai:Providers:Hosted`.

## Steps

1. Create a key at build.nvidia.com yourself, then store it. The input is hidden and encrypted for your Windows account, outside Git.
```powershell
& C:\Projects\ORBIT-tools\orbit-dev\Set-NvidiaKey.ps1
```
2. See everything that would be sent. No request is made.
```powershell
& C:\Projects\ORBIT-tools\orbit-dev\Test-NvidiaModels.ps1 -Action Plan
```
3. Check the key with one short request per model.
```powershell
& C:\Projects\ORBIT-tools\orbit-dev\Test-NvidiaModels.ps1 -Action Check
```
4. Run the cases for one model first.
```powershell
& C:\Projects\ORBIT-tools\orbit-dev\Test-NvidiaModels.ps1 -Action Run -Model super
```
5. Repeat with `glm` and `lightning`. A result page opens after each run, saved in `C:\Projects\ORBIT-tools\orbit-dev\nvidia-evaluation`.
6. Optional: one question of your own, invented text only.
```powershell
& C:\Projects\ORBIT-tools\orbit-dev\Test-NvidiaModels.ps1 -Action Ask -Model super -Text "Explain inertia with one simple example."
```

Remove the key with `Set-NvidiaKey.ps1 -Remove`.

A run needs about 12 to 30 requests per model and stops at 40. The entries wait 2 seconds between requests. NVIDIA does not publish a fixed limit; see your account page. Ctrl+C stops the run and still saves what finished.

## Reading the result
- `PASS`: the automatic checks passed (JSON, fields, language, known answer). It does **not** mean the content is good.
- `FAIL`: the reason is written next to it. For L1 and L2 it is the decision of ORBIT's own lesson verification.
- `ERROR`: no usable answer from the service.
- Score every answer 1 to 4 for correctness, language and usefulness.

| Error | Meaning | What to do |
|---|---|---|
| `Unauthorized` | Key wrong or expired | Store it again |
| `ModelNotFound` | The model was withdrawn or renamed | Check its page, change `Model` |
| `RateLimited` | Too many requests | Wait, then run again |
| `Rejected` | The request or the remaining credits were refused | Read the message |
| `Timeout`, `Unavailable` | Slow or busy service | Try later; count it as a reliability problem |

## Suggested bar for choosing a model
- No scientific mistake in an answer marked `PASS`.
- At least 9 of 10 JSON answers valid.
- Arabic a grade 9 student can read, without mixed languages.
- N1 refuses, E1 and E2 are judged correctly.
- Middle tutor time (T1 to T3) under 10 seconds.
- Better than the local model on the same work. If none is, keep the local one.

## After you choose
Send the result page and the chosen model. Moving a model from evaluation to ORBIT is a separate step that needs your approval and a check of the terms: the trial does not cover real students.

## Not verified
Real answers, Arabic quality, speed, limits and the exact error replies of the service.
