using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Text;

namespace Orbit.Ai.Tests;

/// <summary>
/// P3: unreadable extracted text is detected span by span and is never quotable as evidence. Excerpts are the Grade 9 Physics textbook as
/// ORBIT extracted it (existing fixture: ai.KnowledgeChunks of the national textbook), kept short.
/// </summary>
public class TextReadabilityTests
{
    // p. 15 (prefixes table): columns cut into fragments.
    private const string PrefixTable = "البادئات es) على أن تدل إحدى مضا بادئات الوح بين الشمس ولكن باستخ الكربون m) الطريقة الع عند است n ، حي 10 × A الطول المو باستخدام ال ئات ز ا ام التع fix عفا دات وأق دام لمي خدا جي صو";
    // p. 12-13: a readable rule followed by the flattened units table.
    private const string UnitsRuleThenTable = "الوحدة التي تضرب في نفسها مرة أو أكثر تكتب باستخدام الأسس المناسبة، فمثلا 3 m) ≡ m × m × .(m -3 " +
        "كلفن ) أمبير ) مول e) قنديلة ذ المؤتمر ) قرارا با سمية الفر ماد سبع ك جدول (1) كميات أس ي يمكن ميات م حدات قيا ات المشتقة";
    // p. 51: clean prose (with a word split by extraction, "تسار ع").
    private const string NewtonSecondLaw = "«يتناسب تسار ع الجسم طرديا مع القوة المحصلة المؤثرة فيه». ونعبر عنه رياضيا بالعلاقة الآتية: F = ma∑ حيث القوة المحصلة المؤثرة في الجسم، وتقاس بوحدة النيوتن.";
    // p. 56-57: a clean paragraph, then a neighbouring column cut into fragments.
    private const string Mixed = "وفي عام 1971م أجرى رائد الفضاء ديفيد سكوت التجربة نفسها على سطح القمر، حيث لا يوجد هواء. فأسقط سكوت مطرقة كتلتها (1.32 kg) وريشة كتلتها (50 g) من الارتفاع نفسه وفي اللحظة نفسها. " +
        "ال القوى، ويوص ونة خاصية تص عد زوال القوة الم ية المرونة على ال ه، وعند زوال ال فهم هذا السلوك";

    private static RetrievedChunk C(string text) =>
        new(new Chunk { Id = "book:1:" + text.GetHashCode(), SourceId = "book", Version = 1, Ordinal = -1, PageStart = 12, PageEnd = 15, Text = text },
            new KnowledgeSource { Id = "book", Title = "Physics 9", Language = "ar" }, 1, 1, 0);

    [Fact] public void Scrambled_tables_are_unreadable_and_prose_is_readable()
    {
        Assert.True(TextReadability.UnreadableShare(PrefixTable) > 0.4, TextReadability.UnreadableShare(PrefixTable).ToString());
        Assert.Equal(0, TextReadability.UnreadableShare(NewtonSecondLaw));
    }

    [Fact] public void A_passage_is_judged_span_by_span()
    {
        var mask = TextReadability.UnreadableMask(Mixed);
        var scott = Mixed.IndexOf("ديفيد سكوت", StringComparison.Ordinal);
        var column = Mixed.IndexOf("زوال القوة الم", StringComparison.Ordinal);
        Assert.False(mask[scott]);
        Assert.True(mask[column]);
    }

    [Fact] public void A_quotation_of_scrambled_text_is_not_evidence_but_one_of_clean_text_in_the_same_passage_is()
    {
        IReadOnlyList<RetrievedChunk> passages = [C(Mixed)];
        var clean = QuoteResolver.Resolve("فأسقط سكوت مطرقة كتلتها (1.32 kg) وريشة كتلتها (50 g) من الارتفاع نفسه", passages, _ => true, [1]);
        Assert.Equal(QuoteResolver.Kind.Resolved, clean.Kind);
        var scrambled = QuoteResolver.Resolve("ويوص ونة خاصية تص عد زوال القوة الم ية المرونة على ال ه", passages, _ => true, [1]);
        Assert.Equal(QuoteResolver.Kind.Unreadable, scrambled.Kind);
    }

    [Fact] public async Task The_verifier_refuses_evidence_quoted_from_a_scrambled_table()
    {
        // Recorded gemma3:4b evidence (Step 3, SI units): copied character for character from the flattened units table.
        IReadOnlyList<RetrievedChunk> passages = [C(UnitsRuleThenTable), C(NewtonSecondLaw)];
        var verifier = new LessonVerifier(new SourceSupport(null, null), (_, _, _) => Task.FromResult<IReadOnlyList<string>?>(null));
        var verdict = await verifier.VerifyAsync("Outcomes: - يحدد الطالب الوحدات.\nEvidence:\n" +
            "- [S1] قرارا با سمية الفر ماد سبع ك جدول (1) كميات أس ي يمكن ميات م حدات قيا\n" +
            "- [S2] يتناسب تسارع الجسم طرديا مع القوة المحصلة المؤثرة فيه", "النظام الدولي للوحدات", passages, 2, default);
        Assert.False(verdict.Supported);
        Assert.Equal("evidence quotes unreadable source text", verdict.Reason);
    }

    [Fact] public void Function_words_units_and_labels_are_not_fragments_but_cut_pieces_are()
    {
        foreach (var token in new[] { "في", "من", "لا", "و", "m)", "N),", "(kg", "(أ)", "/4(أ)،", "10", "F", "=", "القوة" })
            Assert.False(TextReadability.IsFragment(token), token);
        foreach (var token in new[] { "حي", "ز", "الع", "المو", "es)", "(Pre" })
            Assert.True(TextReadability.IsFragment(token), token);
    }

    [Fact] public void A_worked_example_with_units_in_brackets_is_readable()
    {
        const string example = "الذي بذلته قوة الدفع. المعطيات: (F = 60 N), (d = 5 m) المطلوب: حساب الشغل. الحل: أستخدم العلاقة WF = F d فيكون الشغل 300 J.";
        Assert.Equal(0, TextReadability.UnreadableShare(example));
    }
}
