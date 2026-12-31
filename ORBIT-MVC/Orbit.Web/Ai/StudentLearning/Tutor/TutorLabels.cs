namespace Orbit.Web.Ai.StudentLearning.Tutor;

/// <summary>
/// The words for every code in <see cref="TutorView"/>, in the language of the session, so no page has to show "Reteach" or "NotEnoughEvidence"
/// inside an Arabic lesson. The codes themselves stay English: pages decide by them.
/// </summary>
public static class TutorLabels
{
    private static readonly (string Code, string Ar, string En)[] All =
    [
        // Steps and states
        ("Explain", "شرح", "Explanation"), ("Reteach", "شرح جديد", "New explanation"), ("Example", "مثال", "Example"), ("Question", "سؤال", "Question"), ("Feedback", "ملاحظات على إجابتك", "Feedback"),
        ("Summary", "ملخص", "Summary"), ("StudentQuestion", "سؤالك", "Your question"), ("TutorAnswer", "إجابة", "Answer"), ("NotCovered", "خارج موضوع الدرس", "Outside the lesson"),
        ("Teaching", "شرح الفكرة", "Teaching"), ("WaitingForAnswer", "بانتظار إجابتك", "Waiting for your answer"), ("Completed", "مكتملة", "Completed"), ("SourcesChanged", "تغيرت مصادر الدرس", "The lesson's sources changed"),
        // Results
        ("Correct", "صحيحة", "Correct"), ("Partly", "صحيحة جزئيًا", "Partly correct"), ("Incorrect", "غير صحيحة", "Incorrect"), ("NotAssessed", "لم تُقيَّم", "Not assessed"),
        // Kinds of question
        ("short", "بكلماتك", "In your own words"), ("num", "مسألة حسابية", "Calculation"), ("reflect", "للتفكير، دون تقييم", "To think about, not scored"),
        // Concepts and estimated understanding
        ("Current", "الفكرة الحالية", "Current idea"), ("Started", "بدأت", "Started"), ("Done", "ظهر الفهم", "Understanding shown"),
        ("NotEnoughEvidence", "لا توجد إجابات كافية بعد", "Not enough answers yet"), ("Developing", "يتطور", "Developing"), ("Good", "جيد", "Good"), ("Strong", "قوي", "Strong"),
        ("LevelNumber", "المستوى", "Level"), ("BreakOrSimplerConcept", "خذ استراحة قصيرة أو اختر فكرة أبسط.", "Take a short break or choose a simpler idea."), ("UnderstandingShown", "أظهرت إجاباتك فهمًا لهذه الفكرة.", "Your answers show that you understand this idea."),
        // Wrong ideas
        ("Misconception", "فكرة للتصحيح", "Idea to correct"), ("Gap", "الفكرة التي تحتاج إلى تصحيح", "The idea to correct"), ("CorrectAnswer", "الإجابة الصحيحة", "Correct answer"),
        ("Open", "تحتاج إلى تصحيح", "To be corrected"), ("Rechecking", "قيد التحقق", "Being checked again"), ("Corrected", "صُححت", "Corrected"),
        // Actions
        ("Continue", "متابعة", "Continue"), ("Answer", "إرسال الإجابة", "Send answer"), ("Hint", "تلميح", "Hint"), ("ExplainDifferently", "شرح أبسط", "Explain more simply"), ("AnotherExample", "مثال آخر", "Another example"),
        ("Ask", "اسأل سؤالًا", "Ask a question"), ("Focus", "الانتقال إلى فكرة أخرى", "Move to another idea"), ("Finish", "إنهاء الجلسة", "Finish"), ("Retry", "إعادة المحاولة", "Try again"),
        // The page of interactive learning
        ("IdeaOf", "الفكرة {0} من {1}", "Idea {0} of {1}"), ("Progress", "تقدمك في الدرس", "Your progress in the lesson"), ("Relation", "العلاقة", "The relation"), ("YourTurn", "دورك الآن", "Your turn"),
        ("Check", "تحقق من إجابتي", "Check my answer"), ("TypeAnswer", "اكتب إجابتك هنا", "Write your answer here"), ("TypeNumber", "الناتج مع وحدته، مثل 6 N", "Result with its unit, like 6 N"),
        ("GivenAnswer", "إجابتك", "Your answer"), ("ResultCorrect", "إجابة صحيحة", "Correct"), ("ResultPartly", "إجابتك صحيحة جزئيًا", "Partly correct"), ("ResultIncorrect", "ليست هذه الإجابة", "Not quite"), ("ResultNotAssessed", "لم أتمكن من تقييم إجابتك", "Your answer could not be assessed"),
        ("ToIdea", "الفكرة التالية", "Next idea"), ("ToQuestion", "سؤال جديد", "New question"), ("ToSummary", "عرض ملخص الدرس", "Show the lesson summary"), ("ToReteach", "اشرحها لي بطريقة أبسط", "Explain it more simply"),
        ("More", "المزيد", "More"), ("FinishNow", "إنهاء الدرس وعرض الملخص", "Finish and show the summary"), ("AskHere", "اسأل عن هذه الفكرة", "Ask about this idea"), ("Send", "إرسال السؤال", "Send question"),
        ("Opening", "أُجهّز درسك: الشرح ثم مثال ثم سؤال لك", "Preparing your lesson: an explanation, an example, then a question for you"), ("Writing", "أُجهّز الخطوة التالية", "Preparing the next step"), ("Simplifying", "أُجهّز شرحًا أبسط ومثالًا جديدًا", "Preparing a simpler explanation and a new example"),
        ("Checking", "أقرأ إجابتك", "Reading your answer"), ("Answering", "أُجهّز الجواب", "Preparing the answer"), ("Wait", "قد يستغرق هذا نحو دقيقة.", "This can take about a minute."),
        ("SummaryTitle", "أنهيت الدرس. هذه خلاصته", "You finished the lesson. Here is what to remember"), ("AnsweredWell", "إجاباتك الصحيحة: {0} من {1}", "Your correct answers: {0} of {1}"), ("GeneralSource", "المصدر: شرح عام للموضوع، وليس من كتاب مدرسي.", "Source: a general explanation of the topic, not from a schoolbook."), ("Sources", "المصادر", "Sources"),
        ("Practise", "تدريب اختياري", "Optional practice"), ("PractiseNote", "سؤالان للتأكد من فهمك للدرس كله. لا يؤثر التدريب في علاماتك المدرسية.", "Two questions to check the whole lesson. Practice does not affect your school grades."), ("PractisePreparing", "أُجهّز أسئلة التدريب وأتحقق من إجاباتها", "Preparing practice questions and checking their answers"), ("ToPractice", "افتح التدريب", "Open the practice"),
        ("KeepLearning", "سؤال إضافي", "One more question"), ("NewLesson", "درس جديد", "New lesson"), ("Agree", "أوافق وأتابع", "Agree and continue"), ("Privacy", "لا تكتب اسمك أو أي معلومات شخصية.", "Do not write your name or other personal information.")
    ];

    private static readonly IReadOnlyDictionary<string, string> Arabic = All.ToDictionary(l => l.Code, l => l.Ar), English = All.ToDictionary(l => l.Code, l => l.En);

    public static IReadOnlyDictionary<string, string> For(bool arabic) => arabic ? Arabic : English;
}
