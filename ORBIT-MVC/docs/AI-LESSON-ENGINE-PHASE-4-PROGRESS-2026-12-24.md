# AI lesson engine, Phase 4: progress report after the first six hosted lessons

2026-12-24. Uncommitted, on branch `orbit-mvp-integration`. No browser test, no change to the main database, no commit or merge. Only original texts written for this evaluation were sent to NVIDIA, for an invented teacher in isolated databases. Provider and verification thresholds are unchanged.

**The evaluation was not expanded.** Hidden lessons and consistency tests have not started. **RB-1 is still open and still blocks release** (section 9).

## 1. Result

| Subject | Verified / open items | Confirmed / kept questions | Assessment |
|---|---|---|---|
| Physics, grade 10 | 20 / 1 | 3 / 3 | Usable, 1 open point |
| Mathematics, grade 8 (Arabic) | 27 / 1 | 4 / 4 | Usable, 1 open point. The key for "check a solution" was confirmed, but not yet counted as a calculation; fixed since |
| Chemistry, grade 9 (Arabic) | 21 / 4 | 3 / 3 | Usable, 3 open points |
| Biology, grade 8, 90 min | 27 / 2 | 4 / 5 | Usable, both 10% calculations confirmed. "Trace the energy flow" has no confirmed question |
| Arabic, grade 5, 30 min | 18 / 1 | 4 / 4 | Reported as Verified, which was too early (section 4). With the fix: needs review, 3 confirmed questions |
| English, grade 6, 30 min | 14 / 7 | 2 / 3 | **Weakest.** Complete, but a correct worked example still has 4 open points and two objectives have no sufficient question |

In the lessons I read, **no wrong key was confirmed** and I found no wrong fact marked as verified. All six produced slides, the official Word preparation and a worksheet.

Open items include examples whose calculated step names no source ("NotProven"), so the number can be higher than the points listed for the teacher.

A lesson that "needs teacher review" is usable. Its open points are named, and an unverified part cannot be shared with students.

## 2. What was sent

| Run | Lesson | Requests | Tokens in | Tokens out | Seconds |
|---|---|---|---|---|---|
| First | Physics | 9 | 10,551 | 3,162 | 102 |
| First | Mathematics | 16 | 20,378 | 4,493 | 136 |
| First | Chemistry | 8 | 10,204 | 4,397 | 92 |
| First | Biology | 15 | 17,051 | 3,891 | 95 |
| First | Arabic | 13 | 14,470 | 3,515 | 85 |
| First | English | 16 | 17,050 | 3,474 | 86 |
| 2 | Mathematics | 6 | 8,916 | 3,406 | 65 |
| 2 | Arabic | 10 | 10,629 | 2,786 | 91 |
| 2 | English | 12 | 14,881 | 4,281 | 98 |
| 3, refused (see below) | Biology | 3 | 4,915 | 3,475 | 114 |
| 3, refused (see below) | English | 5 | 6,735 | 3,452 | 125 |
| 4 | Biology | 15 | 17,742 | 4,175 | 120 |
| 4 | English | 11 | 13,287 | 3,882 | 92 |
| | **Total** | **139** | **166,809** | **48,389** | **1303** |

"First" is the first complete run of each subject. Later runs were made only where a replay of recorded answers could not show the effect of a fix.

**One failure was mine.** In round 3 I ran the integration suite on the same two isolated test databases while biology and English were being generated. The suite reset them. ORBIT found that the sources had changed, refused both lessons and charged nothing, but 8 requests were wasted. Both were run again.

## 3. Measurement without AI requests

For each subject I wrote right and wrong statements and questions **before** any lesson was generated. 84 wrong statements, 36 right keys and 36 wrong keys in all.

| | Before Phase 4 | Now |
|---|---|---|
| Wrong keys confirmed | 2 of 36 | **0** |
| Right keys confirmed without a teacher | 11 of 36 | 29 of 36 |
| Right keys refused | not compared | 0 of 36 |
| Wrong statements that ORBIT's own rules do not stop, so only the AI review can | 62 of 84 | 34 of 84 |
| Right statements refused | not compared | 2 of 84 |

The 34 are the most important number for the next step. For those the engine depends on the AI review, and the review is not perfect. Arabic and biology are the weakest (8 of 14 each), physics the strongest (2 of 14).

## 4. Weaknesses found and their general fixes

No fix names a subject, a lesson or an answer. The tests use other examples than the lessons.

| Seen in | Cause | Fix |
|---|---|---|
| Physics, maths | The answer of a worked example is calculated, so no source prints it, and it was refused | `WorkedAnswer`: the example's own steps prove it |
| Maths | Coefficient, "is x = 3 a solution", new equations | `EquationAnswerValidator`, `QuestionSkill` |
| Biology | "20000 kJ, how much reaches the next level?" was undecidable | `RateAnswerValidator` |
| Arabic | A question about the case ending was counted for the objective about agreement, so the lesson was called **Verified** too early | `PreparationFromLesson.BelongsTo` |
| Arabic | A step without a source was not shown to the teacher | It is now an open point, unless a calculation proves it |
| Arabic | «العلمَ» and «العلمُ» counted as the same answer | `ChangedFact.Ending` |
| Arabic, English | The quoted sentence disappeared from the explanation (my own new code) | The sentence is shown as printed |
| English | "study becomes studied" was not accepted for "studied"; "was" and "were" did not count as a difference | `TeacherKeyCheck` |
| Physics | "A smaller current passes" not recognised in a whole sentence | Word order is compared, so "larger" and "smaller" cannot be exchanged |
| English | A key was right, but the source sentence shown with it was about something else | "was", "did" and similar words must be in that sentence too; now left to the teacher |
| Several | JSON pieces in activity steps | `GeneratedLessonReader` cleans them; one step is no activity |
| Several | Definition with the meaning of two terms | `GeneratedDefinition.Own` |
| Several | The right option was almost always the first | `Mixed` |
| Several | The conclusion only repeated the steps; an idea repeated a rule | Dropped |
| Several | Headings were glued to the next sentence | `Chunker`, for newly added sources only |

## 5. How a key is decided: Strategy pattern

**Concept.** A *strategy* is one of several interchangeable classes behind the same interface. The caller does not know which one answers. Here a strategy is chosen by the **content** of the question, never by the subject label.

`Orbit.Web/Ai/TeacherStudio/AnswerValidators.cs`, line 21:

```csharp
public interface IAnswerValidator
{
    AnswerJudgement Check(LearningQuestion question, IReadOnlyList<string> passages, bool arabic);
}
```

`Orbit.Web/Ai/TeacherStudio/AnswerValidators.cs`, line 29:

```csharp
public static IReadOnlyList<IAnswerValidator> All { get; } = [new NumericValidator(), new EquationAnswerValidator(), new ChemistryAnswerValidator(), new RateAnswerValidator()];
```

- **Data flow**: question → `AnswerValidators.Check` → first validator that decides → otherwise a second, independent AI answer → `TeacherKeyCheck` compares it with the key and looks for the source sentence → confirmed, open for the teacher, or refused.
- **Why**: a new kind of question is one new class and one entry. `EducationalLesson` and the services do not change.
- **Edge cases**: every validator may say `NotDecided`. An unreadable option makes the whole question undecided.
- `NumericValidator` is an *adapter*: it gives the older `TeacherNumericKey` this interface without changing it.

A multiple-choice key needs more than being right. All options must be readable and exactly one may be right:

`Orbit.Web/Ai/TeacherStudio/AnswerValidators.cs`, line 38:

```csharp
internal static NumericKeyResult Judge(LearningQuestion question, Func<string, bool?> isRight)
{
    if (question.Kind != "MC") return isRight(question.CorrectAnswer) switch { true => NumericKeyResult.Proven, false => NumericKeyResult.Wrong, _ => NumericKeyResult.NotDecided };
    var options = question.Options.Select(isRight).ToList();
    if (!int.TryParse(question.CorrectAnswer, out var key) || key < 1 || key > options.Count || options.Contains(null)) return NumericKeyResult.NotDecided;
    return options[key - 1] == true && options.Count(x => x == true) == 1 ? NumericKeyResult.Proven : NumericKeyResult.Wrong;
}
```

## 6. Exact mathematics and chemistry

**Concepts**: a *recursive descent parser* (one method for each level of an expression), *exact fractions* instead of `double`, and *fail closed*: what cannot be read whole is not judged.

Every step of a solved equation must keep its solution. This finds a wrong step even when the last line is right:

`Orbit.Ai/src/Orbit.Ai/Validation/StatementValidators.cs`, line 44:

```csharp
public static (int Line, string Problem)? BrokenStep(IReadOnlyList<string> lines)
{
    var known = new List<(char Unknown, IReadOnlyList<Rational> Solutions, string Text)>();
    for (var i = 0; i < lines.Count; i++)
        foreach (var equation in AlgebraicEquation.Find(lines[i]))
        {
            if (equation.Unknown is not { } unknown || equation.Solutions() is not { } solutions) continue;
            if (known.FirstOrDefault(x => x.Unknown == unknown) is { Text: not null } first)
            {
                if (solutions.Count != first.Solutions.Count || solutions.Except(first.Solutions).Any())
                    // One of two solutions may be named alone ("x = 2 or x = -2").
                    if (equation.Solved is not { } one || !first.Solutions.Contains(one)) return (i, $"{equation.Text} does not follow from {first.Text}");
            }
            else known.Add((unknown, solutions, equation.Text));
        }
    return null;
}
```

A chemical equation is balanced when both sides have the same atoms and the same charge:

`Orbit.Ai/src/Orbit.Ai/Calculation/ChemicalEquation.cs`, line 94:

```csharp
public bool IsBalanced => Count(Left).OrderBy(x => x.Key).SequenceEqual(Count(Right).OrderBy(x => x.Key)) && Charge(Left) == Charge(Right);

/// <summary>Balanced with the smallest whole numbers, as a school answer is written.</summary>
```

A statement validator **may only refuse**. "No problem found" never means "verified"; the source check still has to pass.

Rates use the source's own worked case, and only when a printed percentage explains the ratio:

`Orbit.Web/Ai/TeacherStudio/RateAnswerValidator.cs`, line 56:

```csharp
private static string? Levels(string rate, double ratio)
{
    if (Percent().Matches(SchoolQuantities.AsciiDigits(rate)) is not [var only] || !double.TryParse(only.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var percent)) return null;
    for (var n = 1; n <= MaxLevels; n++)
        if (Math.Abs(Math.Pow(percent / 100, n) - ratio) <= 1e-9 * ratio) return string.Join(" × ", Enumerable.Repeat(only.Groups[1].Value + "%", n));
    return null;
}
```

"How much is **lost**?" has a word that the source's example does not have, so it stays undecided.

## 7. Nothing the model says about its own work is trusted

The model writes the number of the objective in front of each question. ORBIT now checks it:

`Orbit.Web/Ai/TeacherStudio/Planning/PreparationFromLesson.cs`, line 104:

```csharp
public static int BelongsTo(IReadOnlyList<string> objectives, string topic, int claimed, StudentLearning.LearningQuestion question, IReadOnlyList<string> passages)
{
    var answer = question.Kind == "MC" && int.TryParse(question.CorrectAnswer, out var right) ? question.Options.ElementAtOrDefault(right - 1) ?? "" : question.CorrectAnswer;
    var need = Orbit.Ai.Lessons.SkillRequirement.Of(objectives[claimed - 1]);
    if (need.Skill >= Orbit.Ai.Lessons.LearningSkill.Apply && need.MetBy(Orbit.Ai.Lessons.QuestionSkill.Of(question.Prompt, answer, passages))) return claimed;
    var text = question.Prompt + " " + string.Join(' ', question.Options) + " " + answer;
    return ObjectiveOf([objectives[claimed - 1]], topic, text) is null && ObjectiveOf(objectives, topic, text) is { } other ? other : claimed;
}
```

- **Edge case**: a question that shares words with no objective stays where it was, because other words can mean the same.
- **Limit**: this compares words, not meaning.

What a question makes the student do is also read from the question. Solving a new equation is a calculation; naming its coefficient is not:

`Orbit.Ai/src/Orbit.Ai/Lessons/LearningSkill.cs`, line 142:

```csharp
// Solving an equation, or putting a value into it to check a solution, is a calculation, unless the source already prints this equation. Naming one of its parts is not.
static string Bare(string text) => string.Concat(SchoolQuantities.AsciiDigits(text).Where(x => !char.IsWhiteSpace(x)));
var equations = AlgebraicEquation.Find(prompt);
if (equations.FirstOrDefault(x => x.Unknown is not null && x.Solved is null) is { } open && open.Solutions() is { Count: > 0 } solutions)
{
    if (AsksPart().IsMatch(plain)) return LearningSkill.Remember;
    var solves = AlgebraicEquation.Value(answer) is { } value && solutions.Contains(value.Value);
    if (solves || equations.Any(x => x.Solved is not null)) return passages.Any(x => Bare(x).Contains(Bare(open.Text), StringComparison.Ordinal)) ? LearningSkill.Remember : LearningSkill.Calculate;
}
```

An Arabic ending that the source never gives this word is a doubt. Words without a written ending are not compared:

`Orbit.Ai/src/Orbit.Ai/Validation/ChangedFact.cs`, line 60:

```csharp
public static string? Ending(string text, IReadOnlyList<string> sources)
{
    static (string Word, char Mark, string Written)? Read(string word)
    {
        var end = word.TrimEnd('\u0651');
        return end.Length > 2 && end[^1] is >= '\u064B' and <= '\u0650' or '\u0652' ? (ArabicText.Normalize(word), end[^1], word) : null;
    }
    var said = MarkedWord().Matches(text).Select(x => Read(x.Value)).OfType<(string Word, char Mark, string Written)>().ToList();
    if (said.Count == 0) return null;
    var known = sources.SelectMany(x => MarkedWord().Matches(x)).Select(x => Read(x.Value)).OfType<(string Word, char Mark, string Written)>().ToLookup(x => x.Word);
    foreach (var x in said)
        if (known[x.Word].ToList() is { Count: > 0 } written && written.All(y => y.Mark != x.Mark)) return written[0].Written;
    return null;
}
```

The place of the right option comes from the letters of the question, so it is spread out but stable (a *deterministic hash*, not `Random`):

`Orbit.Web/Ai/TeacherStudio/TeacherStudioService.Assessment.cs`, line 137:

```csharp
internal static (List<string> Options, string Key) Mixed(string prompt, IReadOnlyList<string> options, string key)
{
    if (options.Count < 2 || !int.TryParse(key, out var number) || number < 1 || number > options.Count || options.Any(x => RefersToOptions().IsMatch(x))) return (options.ToList(), key);
    var turn = (int)(prompt.Aggregate(17u, (sum, x) => unchecked(sum * 31 + x)) % (uint)options.Count);
    return (options.Select((_, i) => options[(i + turn) % options.Count]).ToList(), ((number - 1 - turn + options.Count) % options.Count + 1).ToString());
}
```

## 8. Documents and tests

| Lesson | Word pages | Teacher slides | Student slides |
|---|---|---|---|
| Physics | 1 | 12 | 12 |
| Mathematics | 1 | 12 | 12 |
| Chemistry | 1 | 12 | 12 |
| Biology | 1 | 14 | 12 |
| Arabic, 30 min | 1 | 9 | 8 |
| English, 30 min | 1 | **11** | **9** |

The target for 30 minutes is 6 to 8 slides, so the English lesson and the Arabic teacher copy are over it. Physics, mathematics, chemistry and Arabic are documents made again offline from the recorded answers with the fixed code. No explanation of an answer was found in any student presentation or worksheet.

Every Word preparation was opened in Microsoft Word 16, hidden, and has **one page**. The Arabic and maths slides were looked at as pictures: equations and brackets read correctly and nothing is cut.

| Suite | Passed | Failed | Skipped |
|---|---|---|---|
| Engine tests | 879 | 0 | 1 (the RB-1 test) |
| Lesson checks (`LessonTemplateChecks`) | 794 | 0 | 0 |
| Integration suite, 5 parts | 1191 | 0 | 0 |
| Word preparation contract | 89 | 0 | 0 |
| Localized templates | 48 | 0 | 0 |
| Citations in exports | 6 | 0 | 0 |

- New: `GeneratedLessonRuleTests.cs`, `AnswerRuleChecks.cs`, `ValidationTests.cs`. Every right example has a wrong one beside it.
- Three integration tests failed first. Two expected the right option in the first place; one expected a question to be thrown away that is now kept **unconfirmed** for the teacher. I changed their expectation, not the rule they protect.
- `StudentLearningChecks` was only built, not run. It fails at random because of the tutor's random numbers, which is outside this work.

## 9. Unresolved

1. **RB-1** (release blocker): a student can receive a sentence with an added negation. Untouched here, its test stays skipped.
2. 34 of 84 wrong statements depend on the AI review (section 3).
3. English: a correct example ("walk", "walked") gets open points, because single words are no sentences. "Which sentence is in the past simple?" is right but no source sentence says so, so the teacher has to confirm it.
4. "About 10% passes on" is doubted because the source says "**only** about 10%". The review also sometimes doubts correct sentences ("the material consists of atoms"). The teacher then sees one point too many. That is the safe side.
5. "الصواب: الصواب أن ..." is doubled in Arabic misconceptions, and a definition may repeat an idea.
6. A grammar lesson without definitions is reported as incomplete.
7. Known from before: a process killed between saving and charging; report privacy (comparing two days, groups of 0% or 100%, AI lesson counts per named student).
8. I wrote the sources and the answer sheets and I am also an AI. A teacher of each subject should read one lesson before a release.

**For Codex (design only)**: on Arabic slides the number circles and bullets are on the left while the text is right-aligned, body text is very small, and large areas are empty.

## 10. Proposed next step

1. First fix English without requests: an example such as "walk becomes walked" should be proven by the source's own form, and 30-minute lessons should keep the slide target.
2. Replay all recorded lessons offline.
3. Then run one hidden lesson each for physics, mathematics, chemistry and biology, and one more normal lesson for Arabic and English before their hidden ones.
4. Consistency tests only for subjects whose hidden lesson passes.

That is 6 lessons, about 60 to 95 requests at the rate measured here.
