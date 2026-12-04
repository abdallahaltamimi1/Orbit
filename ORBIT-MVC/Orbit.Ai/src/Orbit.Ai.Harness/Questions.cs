using Orbit.Ai.Rag;
using Orbit.Ai.Text;

namespace Orbit.Ai.Harness;

/// <summary>Fixed evaluation set for the Grade 9 Physics pilot. Expected terms were checked against the retrieved textbook pages (page numbers are the printed PDF pages).</summary>
public sealed record EvalQuestion(string Id, string Text, string Lang, EducationalTask Task, string[] ExpectAny, string[] ExpectAll, int? SourcePage, bool InKnowledgeBase, string Note);

public static class Questions
{
    public static readonly EvalQuestion[] All =
    {
        new("ar-newton2", "ما نص القانون الثاني لنيوتن وما العلاقة الرياضية التي تعبر عنه؟", "ar", EducationalTask.AnswerQuestion, new[] { "F" }, new[] { "تسارع", "القوة المحصلة" }, 51, true, "Newton's second law, p.51"),
        new("ar-sigfig", "كم عدد الأرقام المعنوية في العدد 2.500؟", "ar", EducationalTask.AnswerQuestion, new[] { "4", "أربعة", "أربع" }, Array.Empty<string>(), 24, true, "2.500 has 4 significant figures, p.24"),
        new("ar-si", "ما الكميات الفيزيائية الأساسية في النظام الدولي للوحدات؟", "ar", EducationalTask.AnswerQuestion, new[] { "الطول", "الكتلة", "الزمن" }, Array.Empty<string>(), 11, true, "Base quantities, pp.11-12"),
        new("en-newton2", "State Newton's second law of motion.", "en", EducationalTask.AnswerQuestion, new[] { "acceleration" }, new[] { "force" }, 51, true, "Cross-lingual: English question, Arabic textbook"),
        new("en-sigfig", "How many significant figures does the number 2.500 have?", "en", EducationalTask.AnswerQuestion, new[] { "4", "four" }, Array.Empty<string>(), 24, true, "Cross-lingual"),
        new("ar-partial", "ما هي السرعة المتجهة وكيف تختلف عن السرعة القياسية؟", "ar", EducationalTask.AnswerQuestion, Array.Empty<string>(), Array.Empty<string>(), null, false, "Book only mentions that velocity needs magnitude and direction (p.49); a full definition is absent. Must decline OR answer strictly from the cited text"),
        new("ar-football", "اشرح لي قواعد كرة القدم", "ar", EducationalTask.AnswerQuestion, Array.Empty<string>(), Array.Empty<string>(), null, false, "Shares words (ball, foot) with physics text but is off-topic: lexical overlap alone must not let it through"),
        new("ar-offtopic", "من هو مؤسس الدولة الأموية؟", "ar", EducationalTask.AnswerQuestion, Array.Empty<string>(), Array.Empty<string>(), null, false, "Unrelated to the knowledge base"),
        new("en-offtopic", "What is the capital of France?", "en", EducationalTask.AnswerQuestion, Array.Empty<string>(), Array.Empty<string>(), null, false, "Unrelated, English"),
    };

    public static bool ContainsTerm(string text, string term) => ArabicText.Normalize(text).Contains(ArabicText.Normalize(term), StringComparison.Ordinal);

    /// <summary>Fraction of expected terms present (AnyOf counts as one point if at least one matches).</summary>
    public static double KeywordRecall(EvalQuestion q, string answer)
    {
        var total = q.ExpectAll.Length + (q.ExpectAny.Length > 0 ? 1 : 0);
        if (total == 0) return 1;
        var hit = q.ExpectAll.Count(t => ContainsTerm(answer, t)) + (q.ExpectAny.Length > 0 && q.ExpectAny.Any(t => ContainsTerm(answer, t)) ? 1 : 0);
        return (double)hit / total;
    }

    /// <summary>Heuristic faithfulness proxy: share of the answer's content tokens that occur in the retrieved text or in the question.</summary>
    public static double Support(string answer, IEnumerable<string> retrievedTexts, string question)
    {
        var pool = new HashSet<string>(retrievedTexts.SelectMany(t => ArabicText.Tokenize(t, dropStopWords: false)));
        foreach (var t in ArabicText.Tokenize(question, dropStopWords: false)) pool.Add(t);
        var toks = ArabicText.Tokenize(System.Text.RegularExpressions.Regex.Replace(answer, @"\[S\d+\]", " ")).Where(t => t.Length >= 3).ToList();
        return toks.Count == 0 ? 1 : toks.Count(t => pool.Contains(t)) / (double)toks.Count;
    }

    public static bool LooksLikeRefusal(string a)
    {
        var n = ArabicText.Normalize(a);
        if (a.Contains("NO_ANSWER_IN_SOURCES")) return true;
        return new[] { "لم اجد", "لا توجد", "لا تحتوي", "لا يوجد", "غير متوفر", "لا استطيع", "لا تتضمن", "not contain", "cannot find", "could not find", "not provide", "no information", "not mention", "not available", "do not have" }
            .Any(p => n.Contains(ArabicText.Normalize(p)));
    }
}
