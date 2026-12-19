using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Retrieval;

namespace Orbit.Ai.Tests;

/// <summary>
/// Educational AI Phase 1 (Arabic grounding fix): claim-level verification of teacher documents. Positive and negative cases: Arabic
/// paraphrases, wrong scientific claims, invented numbers, wrong equations and units, wrong citations, short-statement bypasses,
/// classroom instructions, semantic-only matches, and the evidence format that must not hide unsupported field claims.
/// </summary>
public class LessonClaimSupportTests
{
    private const string EnglishSource =
        "Newton's second law: force equals mass times acceleration, F = m a. Force is measured in newtons (N). " +
        "Example: a 2 kg trolley pulled with a force of 6 N accelerates at 3 m/s2.";
    // Real sentences of the Grade 9 Physics textbook (significant figures, pages 22-23).
    private const string ArabicRule =
        "تعد جميع الأرقام غير الصفرية التي تظهر في القياس أرقاما معنوية، أما الصفر فربما يكون معنويا أو غير معنوي. " +
        "يعتمد عدد الأرقام المعنوية في القياس على مقدار أصغر تدريج يظهر على أداة القياس.";
    private const string ArabicExample =
        "ومن الملاحظ أن نتيجة القياس تضمنت رقما مؤكدا قرئ من تدريج المسطرة مباشرة وهو (2 cm)، ورقما تقديريا مشكوكا فيه وهو (0.3).";

    private static RetrievedChunk Chunk(string id, string text, string language) =>
        new(new Chunk { Id = id, SourceId = "book", Text = text, PageStart = 22, PageEnd = 23, Version = 1 },
            new KnowledgeSource { Id = "book", Title = "Physics 9", Language = language }, 1, 1, 0);

    private static readonly IReadOnlyList<RetrievedChunk> English = [Chunk("e1", EnglishSource, "en")];
    private static readonly IReadOnlyList<RetrievedChunk> Arabic = [Chunk("a1", ArabicRule, "ar"), Chunk("a2", ArabicExample, "ar")];

    private static LessonVerifier Verifier(IEmbeddingProvider? embeddings = null,
        Func<IReadOnlyList<string>, IReadOnlyList<string>?>? translate = null) =>
        new(new SourceSupport(embeddings, embeddings is null ? null : "test"),
            (lines, _, _) => Task.FromResult(translate?.Invoke(lines)));

    private static Task<LessonVerdict> Check(string text, IReadOnlyList<RetrievedChunk> chunks, int minEvidence = 2, LessonVerifier? verifier = null) =>
        (verifier ?? Verifier()).VerifyAsync(text, "lesson", chunks, minEvidence, default);

    private const string GoodArabicEvidence = "Evidence:\n" +
        "- [S1] تعد جميع الأرقام غير الصفرية التي تظهر في القياس أرقاما معنوية\n" +
        "- [S2] نتيجة القياس تضمنت رقما مؤكدا قرئ من تدريج المسطرة مباشرة ورقما تقديريا مشكوكا فيه";

    // ---- Evidence format ---------------------------------------------------------------------------------------------

    [Fact] public async Task A_correct_arabic_plan_with_copied_evidence_is_accepted_and_keeps_markers_out_of_the_fields()
    {
        var plan = "Outcomes: - يحدد الطالب عدد الأرقام المعنوية في قياس معطى.\n" +
                   "EngagementTeacher: - يعرض المعلم مسطرة ويسأل: ما أصغر تدريج عليها؟ [S1]\n" +
                   "EngagementLearner: - يعمل الطلبة في مجموعات لقياس طول الطاولة.\n" + GoodArabicEvidence;
        var verdict = await Check(plan, Arabic);
        Assert.True(verdict.Supported, verdict.Reason);
        Assert.Equal(2, verdict.Evidence.Count);
        Assert.DoesNotContain("[S", verdict.Text[..verdict.Text.IndexOf("Evidence:", StringComparison.Ordinal)]);
        Assert.Equal(2, verdict.Evidence[1].Source);
    }

    // P1: evidence must be a quotation of a retrieved passage. A reworded fact (here "على أصغر" without "مقدار", and a rephrased rule) is refused;
    // the same facts quoted are accepted. Before P1 the paraphrase was accepted on word coverage.
    [Fact] public async Task A_reworded_evidence_fact_is_refused_and_the_quoted_fact_is_accepted()
    {
        var plan = "Outcomes: - يحدد الطالب عدد الأرقام المعنوية.\n" +
                   "ExplanationTeacher: - يوضح المعلم أن عدد الأرقام المعنوية في القياس يعتمد على أصغر تدريج يظهر على أداة القياس.\n" +
                   "Evidence:\n- [S1] يعتمد عدد الأرقام المعنوية في القياس على أصغر تدريج يظهر على أداة القياس\n" +
                   "- [S1] جميع الأرقام غير الصفرية الظاهرة في القياس أرقام معنوية والصفر قد يكون معنويا أو غير معنوي";
        var reworded = await Check(plan, Arabic);
        Assert.False(reworded.Supported);
        Assert.Equal("evidence is not an exact quotation of a retrieved passage", reworded.Reason);
        var quoted = plan[..plan.IndexOf("Evidence:", StringComparison.Ordinal)] +
                     "Evidence:\n- [S1] يعتمد عدد الأرقام المعنوية في القياس على مقدار أصغر تدريج يظهر على أداة القياس\n" +
                     "- [S1] تعد جميع الأرقام غير الصفرية التي تظهر في القياس أرقاما معنوية، أما الصفر فربما يكون معنويا أو غير معنوي";
        Assert.True((await Check(quoted, Arabic)).Supported);
    }

    [Fact] public async Task An_incorrect_scientific_claim_in_a_field_is_refused_even_with_good_evidence()
    {
        var plan = "ExplanationTeacher: - الأصفار في القياس هي دائما أرقام معنوية.\n" + GoodArabicEvidence;
        var verdict = await Check(plan, Arabic);
        Assert.False(verdict.Supported);
        Assert.Equal("unsupported scientific statement in a field", verdict.Reason);
    }

    [Fact] public async Task An_incorrect_evidence_fact_is_refused()
    {
        var plan = "Outcomes: - يحدد الطالب عدد الأرقام المعنوية.\nEvidence:\n" +
                   "- [S1] جميع الأصفار في القياس أرقام معنوية دائما\n- [S2] نتيجة القياس تضمنت رقما مؤكدا ورقما تقديريا مشكوكا فيه";
        Assert.False((await Check(plan, Arabic)).Supported);
    }

    [Fact] public async Task Invented_numbers_and_quantities_are_refused_but_lesson_timings_are_not()
    {
        Assert.False((await Check("ClosingTeacher: - Ask students to record 12.3456 in their notebooks.\n" + EnglishEvidence, English)).Supported);
        Assert.False((await Check("ElaborationTeacher: - A 5 kg trolley is pulled with 6 N.\n" + EnglishEvidence, English)).Supported);
        Assert.True((await Check("EngagementTeacher: - Spend 20 minutes on a pair discussion of 3 questions.\n" + EnglishEvidence, English)).Supported);
        Assert.True((await Check("ElaborationTeacher: - Repeat the textbook example: a 2 kg trolley pulled with 6 N.\n" + EnglishEvidence, English)).Supported);
    }

    private const string EnglishEvidence = "Evidence:\n- [S1] Force is measured in newtons (N).\n- [S1] Force equals mass times acceleration, F = m a.";

    [Fact] public async Task Incorrect_equations_and_units_are_refused()
    {
        Assert.False((await Check("ExplanationTeacher: - Write F = m v on the board.\n" + EnglishEvidence, English)).Supported);
        Assert.False((await Check("ExplanationTeacher: - Remind them that F = mv links the quantities.\n" + EnglishEvidence, English)).Supported);
        Assert.False((await Check("ExplanationTeacher: - Force is measured in kilograms.\n" + EnglishEvidence, English)).Supported);
        Assert.True((await Check("ExplanationTeacher: - Write F = m a on the board.\n" + EnglishEvidence, English)).Supported);
    }

    // P1: a verbatim quotation cited to the wrong passage is re-attributed by ORBIT to the passage that contains it (before P1: refused).
    [Fact] public async Task A_quotation_cited_to_the_wrong_passage_is_resolved_to_its_true_passage()
    {
        var plan = "Outcomes: - يحدد الطالب عدد الأرقام المعنوية.\nEvidence:\n" +
                   "- [S2] يعتمد عدد الأرقام المعنوية في القياس على مقدار أصغر تدريج يظهر على أداة القياس\n" +
                   "- [S2] نتيجة القياس تضمنت رقما مؤكدا قرئ من تدريج المسطرة مباشرة ورقما تقديريا مشكوكا فيه";
        var verdict = await Check(plan, Arabic);
        Assert.True(verdict.Supported, verdict.Reason);
        Assert.Equal([1, 2], verdict.Evidence.Select(e => e.Source).ToArray());
        Assert.Contains("[S1] يعتمد", verdict.Text);
    }

    [Fact] public async Task Short_statements_are_never_verified_automatically()
    {
        Assert.False((await Check("Outcomes: - Define force.\nEvidence:\n- [S1] Force.\n- [S1] newtons", English)).Supported);
        Assert.False((await Check("Outcomes: - Students have a measurement [S1].", English)).Supported);   // inline: nothing verifies
    }

    [Fact] public async Task Ordinary_classroom_instructions_need_no_citation()
    {
        var plan = "EngagementTeacher: - ما هي أهمية القياس الدقيق في حياتنا؟\n" +
                   "EngagementLearner: - يعمل الطلبة في مجموعات صغيرة ويستخدمون الوحدات المناسبة.\n" +
                   "ExplanationTeacher: - دعم: ورقة عمل مبسطة. توسع: قياسات أكثر دقة.\n" + GoodArabicEvidence;
        Assert.True((await Check(plan, Arabic)).Supported);
    }

    [Fact] public async Task Too_little_evidence_or_evidence_without_a_source_is_refused()
    {
        Assert.Equal("too little evidence", (await Check("Outcomes: - X.\nEvidence:\n- [S1] Force is measured in newtons (N).", English)).Reason);
        // P1: an exact quotation needs no marker (ORBIT assigns it); a line that is neither marked nor a quotation is still refused.
        Assert.True((await Check("Outcomes: - X.\nEvidence:\n- Force is measured in newtons.\n- [S1] Force equals mass times acceleration.", English)).Supported);
        Assert.Equal("an evidence line without a valid source",
            (await Check("Outcomes: - X.\nEvidence:\n- Force is measured in kilonewtons per metre.\n- [S1] Force equals mass times acceleration.", English)).Reason);
    }

    [Fact] public async Task Semantic_similarity_alone_never_accepts_a_statement_in_the_same_language()
    {
        // An embedder that calls everything identical (cosine 1.0): only the word anchor can stop an unrelated statement.
        var verifier = Verifier(new ConstantEmbedder());
        var plan = "ExplanationTeacher: - Heat is defined as the energy carried by moving electrons.\n" + EnglishEvidence;
        Assert.False((await Check(plan, English, verifier: verifier)).Supported);
    }

    [Fact] public async Task An_english_definition_is_linked_by_meaning_only_to_verified_arabic_evidence()
    {
        var plan = "ExplanationTeacher: - The number of significant figures is defined as depending on the smallest division of the instrument.\n" +
                   "Evidence:\n- [S1] يعتمد عدد الأرقام المعنوية في القياس على مقدار أصغر تدريج يظهر على أداة القياس\n" +
                   "- [S2] نتيجة القياس تضمنت رقما مؤكدا قرئ من تدريج المسطرة مباشرة ورقما تقديريا مشكوكا فيه";
        Assert.True((await Check(plan, Arabic, verifier: Verifier(new ConstantEmbedder()))).Supported);
        Assert.False((await Check(plan, Arabic, verifier: Verifier())).Supported);   // no embeddings: an English definition cannot be linked
    }

    // P1: evidence is copied in the source's language; a translated fact is not a quotation and is refused without spending a translation call
    // (before P1 it was translated and compared). Translations are still used for the plan's own statements.
    [Fact] public async Task Foreign_evidence_lines_are_refused_as_not_quotations_and_never_translated()
    {
        var calls = 0;
        var plan = "Outcomes: - Identify significant figures.\nEvidence:\n- [S1] The number of significant figures depends on the smallest division.\n" +
                   "- [S2] نتيجة القياس تضمنت رقما مؤكدا قرئ من تدريج المسطرة مباشرة ورقما تقديريا مشكوكا فيه";
        var translated = Verifier(translate: lines => { calls++; return ["يعتمد عدد الأرقام المعنوية في القياس على مقدار أصغر تدريج يظهر على أداة القياس"]; });
        var verdict = await Check(plan, Arabic, verifier: translated);
        Assert.False(verdict.Supported);
        Assert.Equal("evidence is not an exact quotation of a retrieved passage", verdict.Reason);
        Assert.Equal(0, calls);
    }

    // ---- Inline format (Create Lesson) -------------------------------------------------------------------------------

    [Fact] public async Task Inline_decorative_markers_are_removed_and_unsupported_definitions_refused()
    {
        var ok = await Check("Concepts: - Force is measured in newtons (N) [S1].\nActivities: - Pull a toy trolley across the desk [S1].", English);
        Assert.True(ok.Supported, ok.Reason);
        Assert.Contains("across the desk.", ok.Text);
        Assert.Contains("newtons (N) [S1]", ok.Text);
        Assert.False((await Check("Concepts: - Force is measured in newtons (N) [S1].\n- Friction is always equal to weight [S1].", English)).Supported);
        Assert.False((await Check("Concepts: - Force is measured in newtons (N) [S1].\n- Heat is defined as moving electrons.", English)).Supported);
    }

    [Fact] public void Arabic_indic_digits_inside_markers_are_read_without_an_exception()
    {
        var (text, cited) = RagService.ValidateCitations("القوة تساوي الكتلة في التسارع [S١]. وأيضا [S۲].", 2);
        Assert.Contains("[S1]", text); Assert.Contains("[S2]", text);
        Assert.Equal([1, 2], cited.Order());
        Assert.Equal("[S1, S2] نص ١٢", RagService.AsciiMarkerDigits("[S١, S٢] نص ١٢"));
    }

    [Fact] public void Questions_and_instructions_are_not_scientific_statements()
    {
        Assert.False(LessonClaimSupport.IsScientificStatement("ما هي أهمية الأرقام المعنوية؟"));
        Assert.False(LessonClaimSupport.IsScientificStatement("- يستخدم الطلبة الوحدات المناسبة ويطبقون القواعد."));
        Assert.True(LessonClaimSupport.IsScientificStatement("- القياس هو عملية مقارنة كمية بوحدة."));
        Assert.True(LessonClaimSupport.IsScientificStatement("Force is measured in newtons."));
        Assert.False(LessonClaimSupport.IsScientificStatement("- Write F = m a on the board."));
    }

    // ---- Through the engine ------------------------------------------------------------------------------------------

    [Fact] public async Task The_engine_returns_verified_evidence_and_an_unmarked_plan()
    {
        var store = new SqliteKnowledgeStore(":memory:");
        var opts = T.Opts();
        var ingest = new Orbit.Ai.Ingestion.IngestionService(new Orbit.Ai.Ingestion.IDocumentTextExtractor[] { new Orbit.Ai.Ingestion.PlainTextExtractor() },
            store, opts, NullLogger<Orbit.Ai.Ingestion.IngestionService>.Instance);
        await ingest.IngestAsync(T.Admin, T.Source("book", lang: "en"), T.Text(EnglishSource + " Mass is measured in kilograms."), "book.txt");
        var chat = new FakeChat { Reply = _ => "Outcomes: - Calculate force from mass and acceleration [S1].\n" + EnglishEvidence };
        var rag = new RagService(new HybridRetriever(store, opts), chat, opts, NullLogger<RagService>.Instance);
        var answer = await rag.AskAsync(new AiRequest(T.Teacher, EducationalTask.TeacherLessonPlan, "PREPARE lesson: force.", "Physics", "9", "en",
            RetrievalQuery: "force mass acceleration newtons"));
        Assert.Equal(AnswerStatus.Grounded, answer.Status);
        Assert.Equal(2, answer.Evidence?.Count);
        Assert.StartsWith("Outcomes: - Calculate force from mass and acceleration.", answer.Text);
        Assert.Contains(answer.Citations, c => c.Cited);
        var system = chat.Requests.First().Messages[0].Content;
        Assert.DoesNotContain("Strategies", system); Assert.DoesNotContain("Reflection", system);
    }

    // ---- Final evaluation additions: contradictions, lesson scope, Arabic instructions ---------------------------------

    private const string ZeroRule = "الأصفار في نهاية الرقم الصحيح دون وجود فاصلة عشرية ليست أرقاما معنوية.";

    [Fact] public void Word_preserving_contradictions_conflict_with_the_aligned_passage()
    {
        string? Conflict(string statement) => SourceSupport.Conflicts(statement, SourceSupport.ContentTerms(statement), ZeroRule);
        Assert.Null(Conflict("الأصفار في نهاية الرقم الصحيح دون وجود فاصلة عشرية ليست أرقاما معنوية"));
        Assert.Equal("condition", Conflict("الأصفار في نهاية الرقم الصحيح ليست أرقاما معنوية"));          // dropped "without a decimal point"
        Assert.Equal("negation", Conflict("الأصفار في نهاية الرقم الصحيح دون وجود فاصلة عشرية أرقام معنوية")); // dropped "not"
        Assert.Equal("absolute", Conflict("الأصفار دائما ليست أرقاما معنوية دون وجود فاصلة"));               // added "always"
    }

    [Fact] public async Task A_contradiction_made_of_the_passage_words_is_refused_as_evidence()
    {
        var chunks = new[] { Chunk("z1", ZeroRule + " " + ArabicRule, "ar"), Chunk("z2", ArabicExample, "ar") };
        var plan = "Outcomes: - يحدد الطالب الأرقام المعنوية.\nEvidence:\n- [S1] الأصفار في نهاية الرقم الصحيح ليست أرقاما معنوية\n" +
                   "- [S2] نتيجة القياس تضمنت رقما مؤكدا قرئ من تدريج المسطرة مباشرة ورقما تقديريا مشكوكا فيه";
        Assert.False((await Check(plan, chunks)).Supported);
    }

    [Fact] public async Task Evidence_and_numbers_from_another_lesson_are_refused_when_the_lesson_pages_are_known()
    {
        static RetrievedChunk Paged(string id, string text, int page) =>
            new(new Chunk { Id = id, SourceId = "book", Text = text, PageStart = page, PageEnd = page, Version = 1 },
                new KnowledgeSource { Id = "book", Title = "Physics 9", Language = "ar" }, 1, 1, 0);
        var chunks = new[] { Paged("p22", ArabicExample, 22), Paged("p23", ArabicRule, 23), Paged("p18", "قطعت سلمى مسافة 60 km في زمن 70 min لزيارة جرش.", 18) };
        var lesson = new PageHint("book", 19, 29);
        var evidence = "Evidence:\n- [S2] تعد جميع الأرقام غير الصفرية التي تظهر في القياس أرقاما معنوية\n" +
                       "- [S1] نتيجة القياس تضمنت رقما مؤكدا قرئ من تدريج المسطرة مباشرة ورقما تقديريا مشكوكا فيه";
        var inLesson = await Verifier().VerifyAsync("Outcomes: - يحدد الطالب الأرقام المعنوية.\n" + evidence, "lesson", chunks, 2, default, lesson);
        Assert.True(inLesson.Supported, inLesson.Reason);
        var otherLessonEvidence = await Verifier().VerifyAsync("Outcomes: - X.\nEvidence:\n- [S3] قطعت سلمى مسافة 60 km في زمن 70 min لزيارة جرش\n" +
            "- [S1] نتيجة القياس تضمنت رقما مؤكدا قرئ من تدريج المسطرة مباشرة ورقما تقديريا مشكوكا فيه", "lesson", chunks, 2, default, lesson);
        Assert.Equal("evidence outside the selected lesson", otherLessonEvidence.Reason);
        var otherLessonExample = await Verifier().VerifyAsync("ElaborationTeacher: - يحسب الطلبة سرعة سلمى التي قطعت 60 km.\n" + evidence, "lesson", chunks, 2, default, lesson);
        Assert.False(otherLessonExample.Supported);
    }

    [Fact] public void A_numbered_section_heading_is_not_an_invented_number_but_a_real_one_still_is()
    {
        // The numbered Prepare contract has ten headings; "10)" is layout. A quantity or count in the text is still checked.
        var source = Chunk("s1", "Force is measured in newtons. Mass is measured in kilograms.", "en");
        Assert.Null(LessonClaimSupport.CheckSymbols("10) ExplanationLearner Force is measured in newtons. [S1]", "force", [source]));
        Assert.Null(LessonClaimSupport.CheckSymbols("١٠) ExplanationLearner Force is measured in newtons. [S1]", "force", [source]));
        Assert.Equal("invented number", LessonClaimSupport.CheckSymbols("10) ExplanationLearner Force is measured in 45 newtons. [S1]", "force", [source]));
        Assert.Equal("invented number", LessonClaimSupport.CheckSymbols("Force is measured in newtons in 10 steps. [S1]", "force", [source]));
    }

    [Fact] public void The_section_ordinal_exemption_cannot_carry_a_scientific_number_past_the_checks()
    {
        // Step 2 review: the exemption removes only a 1-12 ordinal that starts the sentence and is followed by a word.
        var source = Chunk("s1", "Force is measured in newtons. Mass is measured in kilograms.", "en");
        // A quantity after an ordinal is still a quantity, and is refused when the source does not contain it.
        Assert.Equal("unsupported quantity", LessonClaimSupport.CheckSymbols("11. Force equals 25 N for this cart. [S1]", "force", [source]));
        // "10) kg ..." reads as a quantity, not a heading: the number is checked.
        Assert.Equal("invented number", LessonClaimSupport.CheckSymbols("10) kg is the mass of the cart. [S1]", "force", [source]));
        // Beyond twelve it is not a section ordinal of any ORBIT contract.
        Assert.Equal("invented number", LessonClaimSupport.CheckSymbols("13) Students measure the force in newtons. [S1]", "force", [source]));
        // A decimal at the start is a value, not an ordinal.
        Assert.Equal("invented number", LessonClaimSupport.CheckSymbols("12.5 Force is measured in newtons. [S1]", "force", [source]));
        // Two numbers: only the leading ordinal is exempt; an invented count later in the sentence is still refused.
        Assert.Equal("invented number", LessonClaimSupport.CheckSymbols("9) ExplanationTeacher Force is measured in newtons by 35 students. [S1]", "force", [source]));
        // An ordinal not at the start of the sentence is an ordinary number.
        Assert.Equal("invented number", LessonClaimSupport.CheckSymbols("Force is measured in newtons: 11) times. [S1]", "force", [source]));
        // A formula after an ordinal is still checked.
        Assert.Equal("unsupported formula", LessonClaimSupport.CheckSymbols("3) Explanation F = m v [S1]", "force", [source]));
    }

    [Fact] public async Task A_quoted_formula_copied_from_the_textbook_is_supported()
    {
        // The textbook's extracted text: "F = ma∑" (the ∑ of ∑F lands after the formula in the PDF text).
        var newton = Chunk("n1", "ونعبر عنه رياضيا بالعلاقة الآتية: F = ma∑ حيث: F)∑( القوة المحصلة المؤثرة في الجسم.", "ar");
        Assert.Null(LessonClaimSupport.CheckSymbols("- [S1] “F = ma”", "x", [newton]));
        Assert.Equal("unsupported formula", LessonClaimSupport.CheckSymbols("- [S1] “F = mv”", "x", [newton]));
    }

    [Fact] public async Task Evidence_items_written_on_one_line_are_checked_one_by_one()
    {
        var plan = "Outcomes: - يحدد الطالب الأرقام المعنوية.\nEvidence: - [S1] تعد جميع الأرقام غير الصفرية التي تظهر في القياس أرقاما معنوية " +
                   "- [S2] نتيجة القياس تضمنت رقما مؤكدا قرئ من تدريج المسطرة مباشرة ورقما تقديريا مشكوكا فيه";
        var verdict = await Check(plan, Arabic);
        Assert.True(verdict.Supported, verdict.Reason);
        Assert.Equal(2, verdict.Evidence.Count);
    }

    [Fact] public void An_arabic_teacher_request_whose_caller_owns_the_structure_gets_its_rules_in_arabic()
    {
        // Opt-in (RequestOwnsStructure): Prepare Lesson's keyed contract. The default prompt is guarded by PromptRegressionTests.
        var request = new AiRequest(T.Teacher, EducationalTask.TeacherLessonPlan, "تحضير درس: القياس.", "Physics", "9", "ar", RequestOwnsStructure: true);
        var system = PromptBuilder.Build(request, "ar", [Chunk("a1", ArabicRule, "ar")], 5500)[0].Content;
        Assert.Contains(PromptBuilder.ArabicTeacherTask, system);
        Assert.DoesNotContain("RULES (mandatory)", system);
        Assert.DoesNotContain("seven numbered heading lines", system);   // the caller's request names the structure, not the engine
        Assert.Contains("RULES (mandatory)", PromptBuilder.Build(request with { ResponseLanguage = "en" }, "en", [Chunk("e1", EnglishSource, "en")], 5500)[0].Content);
    }

    [Fact] public void A_teacher_request_without_the_opt_in_keeps_the_existing_create_lesson_prompt_in_both_languages()
    {
        foreach (var (language, input, source) in new[] { ("ar", "تحضير درس: القياس.", ArabicRule), ("en", "Create a lesson plan: measurement.", EnglishSource) })
        {
            var request = new AiRequest(T.Teacher, EducationalTask.TeacherLessonPlan, input, "Physics", "9", language);
            var system = PromptBuilder.Build(request, language, [Chunk("c", source, language)], 5500)[0].Content;
            Assert.Contains("RULES (mandatory)", system);
            Assert.Contains("seven numbered heading lines", system);
            Assert.DoesNotContain(PromptBuilder.ArabicTeacherTask, system);
        }
    }

    private sealed class ConstantEmbedder : IEmbeddingProvider
    {
        public string Name => "constant"; public bool IsLocal => true; public string DefaultModel => "test";
        public Task<EmbeddingResult> EmbedAsync(IReadOnlyList<string> inputs, string? model = null, CancellationToken ct = default) =>
            Task.FromResult(new EmbeddingResult(inputs.Select(_ => new float[] { 1, 0, 0 }).ToList(), "test", Name, TimeSpan.Zero));
    }

    // ---- Step 4: proven false positives fixed without weakening the checks ---------------------------------------------

    [Fact]
    public void The_contract_s_Arabic_support_and_extension_labels_are_structure_not_content()
    {
        Assert.Equal("يوضح المعلم أن الصفر قد يكون معنويا", LessonClaimSupport.StripLabel("- دعم: يوضح المعلم أن الصفر قد يكون معنويا"));
        Assert.Equal("مثال أصعب للطلبة", LessonClaimSupport.StripLabel("- توسع: مثال أصعب للطلبة"));
        Assert.Equal("مثال أصعب", LessonClaimSupport.StripLabel("إثراء: مثال أصعب"));
        Assert.Equal("a guided worksheet", LessonClaimSupport.StripLabel("- Support: a guided worksheet"));
        // Only the contract's own labels: an ordinary Arabic word before a colon is content and stays.
        Assert.Equal("القوة: مؤثر يغير حالة الجسم", LessonClaimSupport.StripLabel("القوة: مؤثر يغير حالة الجسم"));
    }

    [Fact]
    public async Task An_Arabic_support_step_is_judged_on_its_claim_not_on_its_label()
    {
        // The same supported rule, once with the contract's «دعم:» label: both are judged alike (before Step 4 the label was an extra
        // unsupported word in the Arabic sentence only).
        const string fields = "ExplanationTeacher:\n- دعم: يعتمد عدد الأرقام المعنوية في القياس على مقدار أصغر تدريج يظهر على أداة القياس.\n";
        var labelled = await Check(fields + GoodArabicEvidence, Arabic);
        var plain = await Check(fields.Replace("دعم: ", "") + GoodArabicEvidence, Arabic);
        Assert.Equal(plain.Supported, labelled.Supported);
        Assert.True(labelled.Supported, labelled.Reason);
        // Safety unchanged: an unsupported claim behind the label is still refused.
        var wrong = await Check("ExplanationTeacher:\n- دعم: الصفر هو دايما رقم معنوي في كل قياس.\n" + GoodArabicEvidence, Arabic);
        Assert.False(wrong.Supported);
    }

    [Fact]
    public async Task A_formula_cited_to_the_wrong_passage_is_resolved_by_its_symbols_and_an_invented_one_refused()
    {
        IReadOnlyList<RetrievedChunk> chunks =
        [
            Chunk("p1", "A trolley on a track is pulled by a string and its motion is recorded by the students in a table.", "en"),
            Chunk("p2", EnglishSource, "en")
        ];
        var verdict = await Check("Outcomes:\n- Apply the rule to a trolley.\nEvidence:\n- [S1] F = m a\n- [S2] Force is measured in newtons (N).", chunks);
        // P1: "F = m a" is printed only in S2, so the citation is resolved to S2 (before P1: refused as a wrong citation).
        Assert.True(verdict.Supported, verdict.Reason);
        Assert.Equal(2, verdict.Evidence[0].Source);
        var invented = await Check("Outcomes:\n- Apply the rule.\nEvidence:\n- [S1] P = m v\n- [S2] Force is measured in newtons (N).", chunks);
        Assert.Equal("evidence: unsupported formula", invented.Reason);
    }

    // ---- P1: deterministic citation resolution ------------------------------------------------------------------------

    [Fact] public void Extraction_noise_is_ignored_but_rewording_is_not()
    {
        const string passage = "يتناسب تسار ع الجسم طرديًا مع القوة المحصلة المؤثرة فيه، ونعبر عنه رياضيا بالعلاقة الآتية.";
        Assert.True(QuoteResolver.Matches(QuoteResolver.Key("«يتناسب تسارع الجسم طرديا مع القوة المحصلة المؤثرة فيه»").Key, passage));
        Assert.False(QuoteResolver.Matches(QuoteResolver.Key("يتناسب تسارع الجسم عكسيا مع القوة المحصلة المؤثرة فيه").Key, passage));
        Assert.False(QuoteResolver.Matches(QuoteResolver.Key("Acceleration is proportional to the net force").Key, passage));
    }

    [Fact] public void A_left_out_parenthetical_is_allowed_but_never_a_left_out_negation()
    {
        Assert.True(QuoteResolver.Matches(QuoteResolver.Key("نتيجة القياس تضمنت رقما مؤكدا قرئ من تدريج المسطرة مباشرة ورقما تقديريا مشكوكا فيه").Key, ArabicExample));
        const string rule = "الأصفار في نهاية الرقم الصحيح دون وجود فاصلة عشرية ليست أرقاما معنوية في القياس.";
        Assert.False(QuoteResolver.Matches(QuoteResolver.Key("الأصفار في نهاية الرقم الصحيح أرقاما معنوية في القياس").Key, rule));
        Assert.False(QuoteResolver.Matches(QuoteResolver.Key("الأصفار في نهاية الرقم الصحيح دون وجود فاصلة عشرية أرقاما معنوية").Key, rule));
    }

    [Fact] public async Task An_ambiguous_quotation_is_never_guessed()
    {
        IReadOnlyList<RetrievedChunk> twice = [Chunk("x1", ArabicRule, "ar"), Chunk("x2", ArabicRule + " نص إضافي", "ar"), Chunk("x3", ArabicExample, "ar")];
        const string quote = "يعتمد عدد الأرقام المعنوية في القياس على مقدار أصغر تدريج يظهر على أداة القياس";
        var example = "- [S3] نتيجة القياس تضمنت رقما مؤكدا قرئ من تدريج المسطرة مباشرة ورقما تقديريا مشكوكا فيه";
        var ambiguous = await Check($"Outcomes: - X.\nEvidence:\n- {quote}\n{example}", twice);
        Assert.Equal("evidence quotation matches several passages", ambiguous.Reason);
        var cited = await Check($"Outcomes: - X.\nEvidence:\n- [S2] {quote}\n{example}", twice);
        Assert.True(cited.Supported, cited.Reason);
        Assert.Equal(2, cited.Evidence[0].Source);
    }

    [Fact] public async Task A_valid_quotation_never_proves_the_plans_own_claims()
    {
        var plan = "ExplanationTeacher: - الأصفار في القياس هي دائما أرقام معنوية.\n" + GoodArabicEvidence;
        var verdict = await Check(plan, Arabic);
        Assert.False(verdict.Supported);
        Assert.StartsWith("unsupported scientific statement", verdict.Reason);
    }

    [Fact] public void Extraction_noise_inside_the_passage_is_skipped_but_distant_text_is_never_stitched()
    {
        // Real Grade 9 extraction: a neighbouring column ("فيها صفرا") and the English term sit inside the sentence; the clean quotation resolves.
        const string noisy = "عندما تكون القوة المحصلة المؤثرة تعرف القوة Force بأنها مؤثر قد يغير حالة الجسم الحركية أو فيها صفرا شكله أو كليهما، فمثلا عندما أدفع جسما.";
        Assert.True(QuoteResolver.Matches(QuoteResolver.Key("تعرف القوة بأنها مؤثر قد يغير حالة الجسم الحركية أو شكله أو كليهما.").Key, noisy));
        // A changed word is not noise: «كلاهما معا» is not in the passage.
        Assert.False(QuoteResolver.Matches(QuoteResolver.Key("تعرف القوة بأنها مؤثر قد يغير حالة الجسم الحركية أو شكله أو كلاهما معا").Key, noisy));
        // Two true fragments far apart in a passage are not one quotation.
        var far = "القوة المحصلة تساوي صفرا عندما يكون الجسم ساكنا. " + string.Concat(Enumerable.Repeat("نص طويل عن موضوع آخر في الكتاب المدرسي. ", 4)) + "ويتحرك الجسم بتسارع ثابت في خط مستقيم.";
        Assert.False(QuoteResolver.Matches(QuoteResolver.Key("القوة المحصلة تساوي صفرا ويتحرك الجسم بتسارع ثابت في خط مستقيم").Key, far));
    }
}
