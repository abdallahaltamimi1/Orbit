using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Retrieval;
using Orbit.Ai.Security;

namespace Orbit.Ai.Tests;

/// <summary>Phase 5.2.5: what the engine adds for the floating chat (a read-only chat task, bounded history, global-only reads, one edition per answer).</summary>
public class ChatEngineTests
{
    private const string Question = "ما هي الأرقام المعنوية؟";

    private static RagService Rag(HybridRetriever r, IChatModelProvider chat) => new(r, chat, T.Opts(), NullLogger<RagService>.Instance);
    private static AiRequest Chat(AiPrincipal who, string text, IReadOnlyList<ChatMessage>? history = null, bool globalOnly = false) =>
        new(who, EducationalTask.Chat, text, History: history, GlobalOnly: globalOnly, SingleEdition: true);

    [Fact] public async Task Chat_prompt_is_read_only_and_describes_the_role()
    {
        var (_, r, _) = await T.SeedAsync();
        var chat = new FakeChat();
        await Rag(r, chat).AskAsync(Chat(T.Teacher, Question));
        var system = chat.Requests.Single().Messages[0].Content;
        Assert.Contains("a teacher", system);
        Assert.Contains("READ-ONLY", system);
        Assert.DoesNotContain("never give the final answer", system);   // only students get the assessment rule

        await Rag(r, chat).AskAsync(Chat(T.Student, Question));
        var student = chat.Requests.Last().Messages[0].Content;
        Assert.Contains("a school student", student);
        Assert.Contains("never give the final answer to an exam", student);

        await Rag(r, chat).AskAsync(Chat(T.Admin, Question));
        Assert.Contains("platform administrator", chat.Requests.Last().Messages[0].Content);
        await Rag(r, chat).AskAsync(Chat(T.SchoolAdminA, Question));
        Assert.Contains("school administrator", chat.Requests.Last().Messages[0].Content);
    }

    [Fact] public async Task History_is_sent_in_order_and_is_bounded()
    {
        var (_, r, _) = await T.SeedAsync();
        var chat = new FakeChat();
        var history = Enumerable.Range(0, 20).Select(i => new ChatMessage(i % 2 == 0 ? ChatRole.User : ChatRole.Assistant, (Question + i).PadRight(5000))).ToList();
        await Rag(r, chat).AskAsync(Chat(T.Student, Question, history));
        var messages = chat.Requests.Single().Messages;
        Assert.Equal(1 + 6 + 1, messages.Count);                       // system + at most 6 earlier messages + the new question
        Assert.Equal(ChatRole.System, messages[0].Role);
        Assert.Equal(ChatRole.User, messages[^1].Role);
        Assert.All(messages.Skip(1).Take(6), m => Assert.True(m.Content.Length <= 1500));
    }

    [Fact] public void A_follow_up_is_searched_together_with_the_previous_question()
    {
        var history = new[] { new ChatMessage(ChatRole.User, Question), new ChatMessage(ChatRole.Assistant, "…") };
        Assert.Equal(Question + " وماذا عن الضرب؟", RagService.RetrievalText(Chat(T.Student, "وماذا عن الضرب؟", history)));
        Assert.Equal("سؤال", RagService.RetrievalText(Chat(T.Student, "سؤال")));
    }

    [Fact] public async Task Global_only_chat_never_reads_school_or_private_material()
    {
        var (store, _, _) = await T.SeedAsync(scope: SourceScope.School, school: "schoolA");
        // A platform admin can normally read every school's sources (support work) ...
        Assert.NotEmpty(await store.GetReadableChunksAsync(new RetrievalFilter(T.Admin), false));
        // ... but the admin's CHAT asks for global sources only.
        Assert.Empty(await store.GetReadableChunksAsync(new RetrievalFilter(T.Admin, GlobalOnly: true), false));
        var (global, _, _) = await T.SeedAsync();
        Assert.NotEmpty(await global.GetReadableChunksAsync(new RetrievalFilter(T.Admin, GlobalOnly: true), false));
    }

    [Fact] public async Task Global_only_chat_answers_from_global_sources_and_refuses_when_only_a_school_source_exists()
    {
        var (_, r, _) = await T.SeedAsync(scope: SourceScope.School, school: "schoolA");
        var chat = new FakeChat();
        var answer = await Rag(r, chat).AskAsync(Chat(T.Admin, Question, globalOnly: true));
        Assert.Equal(AnswerStatus.NoRelevantSources, answer.Status);
        Assert.Empty(chat.Requests);   // the model never saw the school's text
    }

    [Fact] public void Only_the_edition_of_the_best_match_is_kept()
    {
        RetrievedChunk Item(string id, string? edition) => new(new Chunk { Id = id, Text = id }, new KnowledgeSource { Id = id, CurriculumEditionId = edition }, 1, 1, 0);
        var kept = RagService.KeepOneEdition([Item("policy", null), Item("a1", "ed-2026"), Item("b1", "ed-2027"), Item("a2", "ed-2026")]);
        Assert.Equal(["policy", "a1", "a2"], kept.Select(c => c.Chunk.Id));   // policy has no edition and stays; 2027 is dropped
        Assert.Equal(2, RagService.KeepOneEdition([Item("x", null), Item("y", null)]).Count);
    }

    [Fact] public async Task Single_edition_chat_never_sends_two_editions_to_the_model()
    {
        var store = new SqliteKnowledgeStore(":memory:");
        var opts = T.Opts();
        var ingest = new Orbit.Ai.Ingestion.IngestionService(new Orbit.Ai.Ingestion.IDocumentTextExtractor[] { new Orbit.Ai.Ingestion.PlainTextExtractor() }, store, opts, NullLogger<Orbit.Ai.Ingestion.IngestionService>.Instance);
        foreach (var (id, edition) in new[] { ("book26", "ed-2026"), ("book27", "ed-2027") })
        {
            var source = T.Source(id);
            source.CurriculumEditionId = edition;
            await ingest.IngestAsync(T.Admin, source, T.Text(T.ArabicPhysics), id + ".txt");
        }
        var chat = new FakeChat();
        await new RagService(new HybridRetriever(store, opts), chat, opts, NullLogger<RagService>.Instance).AskAsync(Chat(T.Student, Question));
        var system = chat.Requests.Single().Messages[0].Content;
        Assert.Contains("Title book26", system);
        Assert.DoesNotContain("Title book27", system);
    }
}
