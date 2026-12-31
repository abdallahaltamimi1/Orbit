using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model;

namespace Orbit.Web.Ai.TeacherStudio.PresentationEngine.SampleData;

/// <summary>
/// Hand-authored test data, not AI output - exercises all nine layouts so the engine can be built and
/// visually reviewed before Codex's content contract exists. Topic: kinetic and potential energy (Grade 9
/// Physics), deliberately not the "Units of Measurement" reference lesson.
/// </summary>
public static class PhysicsSample
{
    public static LessonDeckSpec Build() => new(
        new DeckMeta("الطاقة الحركية والطاقة الكامنة", "Physics", "التاسع", "ar", 45, "Official"),
        new List<SlideSpec>
        {
            new(SlideLayout.Title, new SlideNotes(3, new[] {
                "ابدأ برفع كتاب ثم إسقاطه، واسأل الطلاب: من أين أتت الطاقة التي حركت الكتاب؟",
                "اربط بأمثلة يومية: كرة متدحرجة، أرجوحة، سهم مشدود." }, CheckQuestion: "هل تمتلك الكرة الساكنة في الأعلى طاقة؟"),
                Title: new TitleContent("الطاقة الحركية والطاقة الكامنة", "Kinetic & Potential Energy",
                    "كيف تنتقل الطاقة من شكل إلى آخر؟", "zap")),

            new(SlideLayout.ObjectivesGrid, new SlideNotes(2, new[] { "اقرأ الأهداف بسرعة مع الطلاب." }),
                ObjectivesGrid: new ObjectivesGridContent("أهداف التعلّم", new[]
                {
                    new Objective("gauge", "تعريف الطاقة الحركية والطاقة الكامنة"),
                    new Objective("calculator", "حساب الطاقة الحركية بالعلاقة KE = ½mv²"),
                    new Objective("arrow-up-down", "تفسير تحول الطاقة بين الشكلين"),
                    new Objective("target", "تطبيق القوانين على مواقف حياتية"),
                })),

            new(SlideLayout.ConceptTable, new SlideNotes(6, new[] {
                "اشرح أن الطاقة الحركية تعتمد على الكتلة والسرعة، والكامنة على الارتفاع.",
                "نبّه إلى أن تربيع السرعة يعني أن تضاعف السرعة يربّع الطاقة الحركية." },
                CommonMisconception: "الخطأ الشائع: الاعتقاد أن مضاعفة السرعة تضاعف الطاقة الحركية فقط، وليس تربعها.",
                References: new[] { new Citation("S1", "فيزياء — التاسع", "pp. 40–42") }),
                ConceptTable: new ConceptTableContent("أشكال الطاقة الميكانيكية",
                    "الطاقة الميكانيكية = الطاقة الحركية + الطاقة الكامنة",
                    new List<IReadOnlyList<string>>
                    {
                        new[] { "الرمز", "وحدتها (SI)", "العلاقة", "النوع" },
                        new[] { "KE", "J", "½mv2", "طاقة حركية" },
                        new[] { "PE", "J", "mgh", "طاقة كامنة (جاذبية)" },
                        new[] { "m", "kg", "—", "الكتلة" },
                        new[] { "v", "m/s", "—", "السرعة" },
                    },
                    "ملاحظة:", "القوة g تساوي 9.8 m/s2 على سطح الأرض")),

            new(SlideLayout.Flowchart, new SlideNotes(7, new[] {
                "اربط كل مرحلة من سقوط الجسم بمقدار الطاقة الحركية والكامنة فيها.",
                "حلّ المثال خطوة بخطوة على السبورة." }, CheckQuestion: "ماذا يحدث لمجموع الطاقتين أثناء السقوط؟ (يبقى ثابتًا)"),
                Flowchart: new FlowchartContent("تحوّل الطاقة أثناء السقوط الحر",
                    new[] { new FlowchartNode("PE عالية"), new FlowchartNode("PE و KE"), new FlowchartNode("KE عالية") },
                    new[] { "سقوط", "اقتراب من الأرض" },
                    new[] {
                        new WorkedStep("مثال: كتلة 2 kg على ارتفاع 5 m"),
                        new WorkedStep("PE = m × g × h"),
                        new WorkedStep("PE = 2 × 9.8 × 5 = 98 J", IsFormula: true),
                    })),

            new(SlideLayout.WorkedExample, new SlideNotes(5, new[] {
                "حدد المعطيات أولًا، ثم طبّق العلاقة خطوة بخطوة." }, ModelAnswers: new[] { "KE = ½ × 3 × 16 = 24 J" }),
                WorkedExample: new WorkedExampleContent("مثال محلول",
                    "الكتلة m = 3 kg، السرعة v = 4 m/s", "الطاقة الحركية KE",
                    new List<WorkedStep>
                    {
                        new("العلاقة: KE = ½ m v2", IsFormula: true),
                        new("التعويض: KE = ½ × 3 × 42"),
                        new("KE = ½ × 3 × 16"),
                    }, "KE = 24 J")),

            new(SlideLayout.RealLifeScene, new SlideNotes(4, new[] { "اسأل الطلاب أين يرون كل مثال في حياتهم." }),
                RealLifeScene: new RealLifeSceneContent("أمثلة من الحياة اليومية", SceneTemplate.Row,
                    new[] {
                        new SceneIcon("compass", "أرجوحة"),
                        new SceneIcon("circle", "كرة متدحرجة"),
                        new SceneIcon("zap", "سهم مشدود"),
                    })),

            new(SlideLayout.Activity, new SlideNotes(6, new[] { "نفّذ النشاط في مجموعات ثنائية." }),
                Activity: new ActivityContent("نشاط: الكرة والمنحدر",
                    "أطلق كرة من ارتفاعات مختلفة على منحدر وسجّل المسافة التي تقطعها.",
                    new[] {
                        "اختر ثلاثة ارتفاعات مختلفة للمنحدر.",
                        "أطلق الكرة من كل ارتفاع وسجّل المسافة.",
                        "قارن بين الارتفاع والمسافة المقطوعة.",
                    })),

            new(SlideLayout.Assessment, new SlideNotes(8, new[] { "امنح الطلاب 5 دقائق للإجابة فرديًا." },
                ModelAnswers: new[] { "1) KE = ½ × 5 × 36 = 90 J", "2) PE تزداد مع الارتفاع", "3) تتحول من كامنة إلى حركية" }),
                Assessment: new AssessmentContent("أسئلة تقويم",
                    new[] {
                        new AssessmentQuestion("احسب الطاقة الحركية لجسم كتلته 5 kg وسرعته 6 m/s."),
                        new AssessmentQuestion("ماذا يحدث للطاقة الكامنة عند زيادة الارتفاع؟"),
                        new AssessmentQuestion("صف تحول الطاقة عند سقوط جسم من مبنى مرتفع."),
                    })),

            new(SlideLayout.Summary, new SlideNotes(3, new[] { "اختم بقراءة النقاط الثلاث." }),
                Summary: new SummaryContent("الخلاصة", new[] {
                    "الطاقة الحركية KE = ½mv2 تعتمد على الكتلة ومربع السرعة",
                    "الطاقة الكامنة PE = mgh تعتمد على الكتلة والارتفاع",
                    "مجموع الطاقتين (الطاقة الميكانيكية) يبقى ثابتًا دون احتكاك",
                })),
        });
}
