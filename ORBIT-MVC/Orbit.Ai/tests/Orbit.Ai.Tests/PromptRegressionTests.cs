using System.Security.Cryptography;
using System.Text;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Retrieval;

namespace Orbit.Ai.Tests;

/// <summary>
/// Guards the prompts that existing ORBIT workflows depend on. Each hash below was captured from the engine as it was BEFORE the
/// Educational AI Phase 1 recovery (baseline 1ca3b8c). If a change alters the exact text sent to the model for a normal request - most
/// importantly Create Lesson, whose seven-section structure lives in the engine's task text - this test fails and names the case.
/// The recovered Phase 1 prompts are only used when a caller opts in with <see cref="AiRequest.RequestOwnsStructure"/>.
/// </summary>
public class PromptRegressionTests
{
    private const string Source = "Significant figures are the certain digits plus one estimated digit. A ruler reading of 2.5 cm has two significant figures.";

    private static IReadOnlyList<RetrievedChunk> Chunks(string language) =>
    [
        new(new Chunk { Id = "c1", SourceId = "book", Text = Source, PageStart = 22, PageEnd = 23, Version = 1 },
            new KnowledgeSource { Id = "book", Title = "Physics 9", Language = language }, 1, 1, 0)
    ];

    private static string Hash(AiRequest request, string language)
    {
        var messages = PromptBuilder.Build(request, language, Chunks(language), 5500);
        var text = string.Join("\n---\n", messages.Select(m => $"{m.Role}:{m.Content}"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private static AiRequest Req(EducationalTask task, string input, string language) =>
        new(T.Teacher, task, input, "Physics", "9", language);

    // Captured from the unmodified baseline engine.
    private static readonly Dictionary<string, string> Expected = new()
    {
        ["create-lesson-en"] = "BD3A32FF55F0D5510914BFC57D8A48C48CEC01D6257061C3706B10D098CF892B",
        ["create-lesson-ar"] = "5306C0FDB4D2B24145788D19355B305DD4DB98D458B0D9090F0FEE35944567BC",
        ["prepare-lesson-numbered-en"] = "C55552C815BF941B7BF1038BDA12DF4A2FE173DA302B74C119DAFBDFC0B2EE6F",
        ["prepare-lesson-numbered-ar"] = "989BAE339F47F78E27B3567409D934B2C71DA653BFD2DCBFE0B509149F3C48D0",
        ["chat-en"] = "139699B5FEBE5477B9114720650961A4C78839BF7D45216574B6B15D41FB1205",
        ["chat-ar"] = "6699588B84C36AF12B55A4A5CCD53973817AF07689DD8331369054EA0739B367",
        ["answer-question-en"] = "6D5A957B073657E96B7372EB5F035D7C9AEFEE04F74D6410D9D9E4869CDA3EA1",
        ["answer-question-ar"] = "BA21A6E6618F088410E27492DB826C52BF4BB3D9F5DE337E5812A933A493BFC4",
        ["practice-questions-en"] = "2A863C7470BA7EE434BDF400BDD536303601146A105E368992DA88B9CA8F475E",
        ["explain-ar"] = "68ED043C574EDCE699710634A70139C04B3EDF6498FC99D61E3E0AD064D5F061",
    };

    [Fact] public void Existing_prompts_are_byte_for_byte_unchanged()
    {
        var actual = new Dictionary<string, string>
        {
            ["create-lesson-en"] = Hash(Req(EducationalTask.TeacherLessonPlan, "Create a lesson plan: significant figures. Include components: objectives.", "en"), "en"),
            ["create-lesson-ar"] = Hash(Req(EducationalTask.TeacherLessonPlan, "إنشاء خطة درس: الأرقام المعنوية. المكونات: الأهداف.", "ar"), "ar"),
            ["prepare-lesson-numbered-en"] = Hash(Req(EducationalTask.TeacherLessonPlan, "Prepare a lesson: write the TEN preparation sections 1. Outcomes ... 10. Closing (learner action).", "en"), "en"),
            ["prepare-lesson-numbered-ar"] = Hash(Req(EducationalTask.TeacherLessonPlan, "تحضير درس: اكتب الأقسام العشرة 1. النتاجات ... 10. الغلق (دور المتعلم).", "ar"), "ar"),
            ["chat-en"] = Hash(Req(EducationalTask.Chat, "What is a significant figure?", "en"), "en"),
            ["chat-ar"] = Hash(Req(EducationalTask.Chat, "ما هو الرقم المعنوي؟", "ar"), "ar"),
            ["answer-question-en"] = Hash(Req(EducationalTask.AnswerQuestion, "How many significant figures in 2.5 cm?", "en"), "en"),
            ["answer-question-ar"] = Hash(Req(EducationalTask.AnswerQuestion, "كم رقما معنويا في 2.5 cm؟", "ar"), "ar"),
            ["practice-questions-en"] = Hash(Req(EducationalTask.PracticeQuestions, "significant figures", "en"), "en"),
            ["explain-ar"] = Hash(Req(EducationalTask.Explain, "اشرح الأرقام المعنوية", "ar"), "ar"),
        };
        var changed = actual.Where(pair => Expected[pair.Key] != pair.Value).Select(pair => $"{pair.Key}={pair.Value}").ToList();
        Assert.True(changed.Count == 0, "prompt changed for: " + string.Join(" ; ", changed));
    }
}
