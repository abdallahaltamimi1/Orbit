# AI Recruitment Assistant

State on 2026-12-29: on for every school in Development. Production refuses to start with it switched on. No migration.

## What it does

A school opens one of its own published jobs and presses **Compare applicants**. Every open application (at most 20) is compared with the requirements of the job.

```
job page -> RecruitmentController.Suggest (School role, only the manager of this school, anti-forgery, rate limit)
         -> ApplicantEvidenceReader    application, plus the portfolio and CV only while the teacher shares them, plus public lessons
         -> ApplicantComparison        fixed rules, no AI
         -> ApplicantAi.ReadAsync      one request per applicant: records in other words that match a requirement
         -> CandidateSuggestion.Of     a fixed rule chooses at most one applicant
         -> ApplicantAi.ExplainAsync   one request: which application is strongest, and why
         -> CandidateSuggestion.Confirm   the model can only withdraw the suggestion, never replace it
```

Nobody is suggested when the evidence is not sufficient, when two applicants are equal, when a reading failed, or when the rule and the model disagree. Nothing is stored except the usage log, no application status changes, and the school decides.

## Who may use it, and where the records are read

There is no list of accounts. Existing and new schools, teachers, jobs and applications work without any preparation.

| Applicant's account | Read by | Setting in `Orbit:Recruitment:Ai` |
|---|---|---|
| Ends with `@example.test` (an invented demo account) | NVIDIA Nemotron Super | `Provider`, `ExternalAllowed` |
| Every other account, or a teacher without an account | ORBIT's own Ollama model (`Orbit:Ai:Ollama:ChatModel`) on this computer | `LocalProvider` |
| Invited by the school, so without the consent of an application | No AI, fixed rules only | |

- `example.test` is reserved for tests, so no real person can have such an address. The rule is `ApplicantPrivacy.IsInvented`.
- The explanation holds the records of several applicants. One real applicant is enough to keep it on the local model.
- A model counts as local only when its address is this computer or a trusted host. Otherwise the fixed rules stay.
- Names, places, dates, employers, contact details and personal characteristics are removed before **both** models.
- **Never put a real person's CV into an `example.test` account.** ORBIT would treat it as invented.

Why: the NVIDIA trial excludes personal data and production use, and the applicants agreed only to share their record with the school.

## Quota and usage log

Every request asks the shared quota first and writes one `ai.UsageLog` row with the task `Recruitment`, for both models. A comparison of n applicants needs n + 1 requests, and at most twice as many when answers are corrected. Development has no request limit, so each comparison of demo accounts uses the NVIDIA allowance.

## Manual test

1. Build in Visual Studio and start ORBIT. Ollama must be running for real applicants (`gemma3:4b`).
2. Teacher: fill in the portfolio, share it with schools and apply to a published job. Use two teachers.
3. School: open the job and press **Compare applicants**, in Arabic and in English.
4. Expect: demo accounts take seconds. Real accounts take longer, and the page says that they are read inside ORBIT.
5. The application status must be unchanged afterwards.

## Limits

- The local model runs without a graphics card, one applicant after the other, 2 minutes per answer and 8 minutes in total. With many real applicants the time can end. The page then keeps the fixed rules and suggests nobody.
- The quality of the local model for this task has not been measured. Its answers pass the same server checks as those of Nemotron.
- Five live requests to Nemotron were made with two invented applicants. That is too little for an accuracy rate.

## Before Production

1. A provider agreement that covers personal data, or measured quality and speed of a local model.
2. The consent of the application must name the reading by AI.
3. A production quota and a price. The production quota is closed at present.
4. More capacity: the shared AI service takes 8 requests at a time.

## To change the rule later

When an agreement and the consent exist, the decision is in one place: `ApplicantAi.ModelFor`.
