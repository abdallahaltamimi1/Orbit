# AI scientific content: decision and known limitations

**Decision, 2026-12-23.** The owner approved the Student Adaptive AI Tutor for the **experimental demonstration**. The core manual scenarios for Newton's third law and for Work and Power passed. The approval comes with the two content limitations below. It is not an approval for real student records or for sending textbook text to NVIDIA.

Both sentences were written by the hosted experimental model in the owner's trial sessions of 2026-12-22 (isolated demo database, original trial text), and both passed source verification.

## 1. Definition of mechanical work

| | |
|---|---|
| Shown to the student | «الشغل هو القوة التي تحرك جسمًا مسافة في اتجاهها، ويقاس بالجول [S1].» |
| Problem | It says that work **is a force**. Work is not a force. Its unit in the same sentence, the joule, is not a unit of force. |
| Source text | «تبذل القوة شغلًا عندما تحرك جسمًا مسافة في اتجاهها» and `W = F d` |
| Accurate wording | الشغل الذي تبذله قوة ثابتة يساوي مقدار القوة مضروبًا في المسافة التي يتحركها الجسم في اتجاه القوة، ويقاس بالجول. |

## 2. Mass and force, too broad

| | |
|---|---|
| Shown to the student | «لا تحدد الكتلة مقدار القوة، بل تحدد مدى تسارع كل جسم.» |
| Problem | True only for the two forces of one action and reaction pair. As a general rule it is wrong: the weight of an object depends on its mass, and the acceleration depends on the net force as well as on the mass. |
| Accurate wording | في زوج الفعل ورد الفعل تتساوى القوتان في المقدار مهما اختلفت الكتلتان. ويتسارع الجسم الأقل كتلة أكثر عندما تكون هاتان القوتان هما القوتين المحصلتين على الجسمين. |

## Why verification did not stop them

The verifier compares words, meaning, numbers, units and formulas with the source. Both sentences reuse the source's own words. It does not check that a definition names the right **kind** of quantity, or that a rule keeps the **condition** it was stated with.

## What this means now

- A teacher should review AI text before students use it, definitions and general rules first. This applies to teacher lessons too: they use the same verifier.
- Nothing was loosened. The tutor was not changed.
- Since 2026-12-23 **teacher lessons** refuse these two statements and their close variants (`LessonContentCheck`), and the model is asked to rewrite the sentence. This covers only these two mistakes. Other definitions and rules still need the teacher's review.
