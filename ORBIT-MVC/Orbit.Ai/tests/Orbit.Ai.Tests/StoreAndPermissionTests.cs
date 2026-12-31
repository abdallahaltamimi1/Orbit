using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Data.Sqlite;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;

namespace Orbit.Ai.Tests;

public class StoreAndPermissionTests
{
    private static RetrievalFilter F(AiPrincipal p) => new(p);

    [Fact] public async Task Region_metadata_round_trips_and_legacy_chunks_remain_nullable()
    {
        using var store = new SqliteKnowledgeStore(":memory:");
        var source = T.Source("region-test");
        await store.AddVersionAsync(source, new SourceVersion { ContentHash = "fixture", PageCount = 1 },
        [
            new Chunk { Ordinal = 0, PageStart = 1, PageEnd = 1, Text = "A supported scientific paragraph with a mapped source region.",
                RegionMetadata = "[{\"Page\":1,\"Number\":0}]" },
            new Chunk { Ordinal = 1, PageStart = 1, PageEnd = 1, Text = "A legacy scientific paragraph without any mapped source region." }
        ]);
        var rows = await store.GetReadableChunksAsync(F(T.Student), false);
        Assert.Equal("[{\"Page\":1,\"Number\":0}]", rows[0].Chunk.RegionMetadata);
        Assert.Null(rows[1].Chunk.RegionMetadata);
    }

    [Fact] public void Existing_sqlite_chunk_table_gets_nullable_region_column()
    {
        var path = Path.Combine(Path.GetTempPath(), $"orbit-phase1-{Guid.NewGuid():N}.db");
        try
        {
            using (var connection = new SqliteConnection($"Data Source={path}"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE chunks(id TEXT PRIMARY KEY, source_id TEXT, version INTEGER, ordinal INTEGER, page_start INTEGER, page_end INTEGER, heading TEXT, text TEXT, embedding BLOB)";
                command.ExecuteNonQuery();
            }
            using (var store = new SqliteKnowledgeStore(path)) { }
            using (var reopened = new SqliteConnection($"Data Source={path}"))
            {
                reopened.Open();
                using var inspect = reopened.CreateCommand();
                inspect.CommandText = "PRAGMA table_info(chunks)";
                using var reader = inspect.ExecuteReader();
                var found = false;
                while (reader.Read()) found |= reader.GetString(1) == "region_metadata" && reader.GetInt32(3) == 0;
                Assert.True(found);
            }
        }
        finally { SqliteConnection.ClearAllPools(); File.Delete(path); }
    }

    [Fact] public async Task Curriculum_is_readable_by_every_authenticated_role_but_not_anonymous()
    {
        var (store, _, _) = await T.SeedAsync();
        foreach (var p in new[] { T.Student, T.StudentB, T.Teacher, T.SchoolAdminA, T.Admin })
            Assert.NotEmpty(await store.GetReadableChunksAsync(F(p), false));
        Assert.Empty(await store.GetReadableChunksAsync(F(AiPrincipal.Anonymous), false));
    }

    [Fact] public async Task Unverified_sources_are_invisible_in_production_mode_but_visible_in_pilot_mode()
    {
        var (prod, _, _) = await T.SeedAsync(authorized: false, requireAuthorized: true);
        Assert.Empty(await prod.GetReadableChunksAsync(F(T.Student), false));
        var (pilot, _, _) = await T.SeedAsync(authorized: false, requireAuthorized: false);
        Assert.NotEmpty(await pilot.GetReadableChunksAsync(F(T.Student), false));
    }

    [Fact] public async Task School_scoped_source_is_isolated_between_schools()
    {
        var (store, _, _) = await T.SeedAsync(scope: SourceScope.School, school: "schoolA");
        Assert.NotEmpty(await store.GetReadableChunksAsync(F(T.Student), false));
        Assert.NotEmpty(await store.GetReadableChunksAsync(F(T.SchoolAdminA), false));
        Assert.Empty(await store.GetReadableChunksAsync(F(T.StudentB), false));
    }

    [Theory]
    [InlineData(SchoolSourceKind.Policy)]
    [InlineData(SchoolSourceKind.Instruction)]
    public async Task School_policies_and_instructions_are_staff_only(SchoolSourceKind kind)
    {
        var (store, _, _) = await T.SeedAsync(scope: SourceScope.School, school: "schoolA", schoolKind: kind);
        Assert.Empty(await store.GetReadableChunksAsync(F(T.Student), false));            // students of the same school: no
        Assert.NotEmpty(await store.GetReadableChunksAsync(F(T.Teacher), false));         // staff of the same school: yes
        Assert.NotEmpty(await store.GetReadableChunksAsync(F(T.SchoolAdminA), false));
        Assert.Empty(await store.GetReadableChunksAsync(F(T.StudentB), false));           // other school: never
        Assert.Empty(await store.GetReadableChunksAsync(F(new AiPrincipal("t9", AiRole.Teacher, "schoolB")), false));
    }

    [Theory]
    [InlineData(SchoolSourceKind.CurriculumResource)]
    [InlineData(SchoolSourceKind.EducationalMaterial)]
    public async Task School_learning_material_is_readable_by_students_of_that_school_only(SchoolSourceKind kind)
    {
        var (store, _, _) = await T.SeedAsync(scope: SourceScope.School, school: "schoolA", schoolKind: kind);
        Assert.NotEmpty(await store.GetReadableChunksAsync(F(T.Student), false));
        Assert.NotEmpty(await store.GetReadableChunksAsync(F(T.Teacher), false));
        Assert.Empty(await store.GetReadableChunksAsync(F(T.StudentB), false));
    }

    [Fact] public void A_school_source_without_an_audience_reads_nothing_even_for_its_own_school()
    {
        var source = T.Source("x", scope: SourceScope.School, school: "schoolA");
        source.Audience = SourceAudience.None;
        Assert.False(AccessPolicy.CanRead(T.Student, source));
        Assert.False(AccessPolicy.CanRead(T.Teacher, source));
        Assert.False(AccessPolicy.CanRead(T.SchoolAdminA, source));
    }

    /// <summary>All seven non-empty audiences x the three school roles of the owning school: exactly the chosen roles may read.</summary>
    [Theory]
    [InlineData(SourceAudience.Management)]
    [InlineData(SourceAudience.Teachers)]
    [InlineData(SourceAudience.Students)]
    [InlineData(SourceAudience.Management | SourceAudience.Teachers)]
    [InlineData(SourceAudience.Management | SourceAudience.Students)]
    [InlineData(SourceAudience.Teachers | SourceAudience.Students)]
    [InlineData(SourceAudience.Management | SourceAudience.Teachers | SourceAudience.Students)]
    public void The_chosen_audience_decides_who_in_the_school_may_read(SourceAudience audience)
    {
        var source = T.Source("x", scope: SourceScope.School, school: "schoolA", schoolKind: SchoolSourceKind.Policy, audience: audience);
        Assert.Equal(audience.HasFlag(SourceAudience.Management), AccessPolicy.CanRead(T.SchoolAdminA, source));
        Assert.Equal(audience.HasFlag(SourceAudience.Teachers), AccessPolicy.CanRead(T.Teacher, source));
        Assert.Equal(audience.HasFlag(SourceAudience.Students), AccessPolicy.CanRead(T.Student, source));
        // Whatever the audience, other schools never read it; the platform admin keeps its existing school-source rule.
        Assert.False(AccessPolicy.CanRead(T.StudentB, source));
        Assert.False(AccessPolicy.CanRead(new AiPrincipal("t9", AiRole.Teacher, "schoolB"), source));
        Assert.True(AccessPolicy.CanRead(T.Admin, source));
    }

    [Fact] public void The_kind_does_not_decide_the_audience_but_only_suggests_a_default()
    {
        Assert.Equal(SourceAudience.Management | SourceAudience.Teachers, SourceAudienceDefaults.For(SchoolSourceKind.Policy));
        Assert.Equal(SourceAudience.Management | SourceAudience.Teachers, SourceAudienceDefaults.For(SchoolSourceKind.Instruction));
        Assert.Equal(SourceAudienceDefaults.All, SourceAudienceDefaults.For(SchoolSourceKind.CurriculumResource));
        Assert.Equal(SourceAudienceDefaults.All, SourceAudienceDefaults.For(SchoolSourceKind.EducationalMaterial));
        // A policy may be opened to students and learning material may be kept for staff: the classification stays the same.
        var policyForStudents = T.Source("p", scope: SourceScope.School, school: "schoolA", schoolKind: SchoolSourceKind.Policy, audience: SourceAudience.Students);
        var materialForTeachers = T.Source("m", scope: SourceScope.School, school: "schoolA", schoolKind: SchoolSourceKind.EducationalMaterial, audience: SourceAudience.Teachers);
        Assert.True(AccessPolicy.CanRead(T.Student, policyForStudents));
        Assert.False(AccessPolicy.CanRead(T.Student, materialForTeachers));
    }

    [Fact] public void An_audience_must_use_only_the_three_known_values_and_at_least_one()
    {
        Assert.False(SourceAudienceDefaults.IsValid(SourceAudience.None));
        Assert.False(SourceAudienceDefaults.IsValid((SourceAudience)8));
        Assert.False(SourceAudienceDefaults.IsValid((SourceAudience)15));
        Assert.True(SourceAudienceDefaults.IsValid(SourceAudience.Teachers));
    }

    [Fact] public async Task The_audience_survives_storage_and_applies_to_every_read()
    {
        var (store, _, _) = await T.SeedAsync(scope: SourceScope.School, school: "schoolA", schoolKind: SchoolSourceKind.Policy, audience: SourceAudience.Students);
        Assert.Equal(SourceAudience.Students, (await store.GetSourceAsync("phys"))!.Audience);
        Assert.NotEmpty(await store.GetReadableChunksAsync(F(T.Student), false));
        Assert.Empty(await store.GetReadableChunksAsync(F(T.Teacher), false));
        Assert.Empty(await store.GetReadableChunksAsync(F(T.SchoolAdminA), false));
    }

    [Fact] public async Task School_kind_survives_storage()
    {
        var (store, _, _) = await T.SeedAsync(scope: SourceScope.School, school: "schoolA", schoolKind: SchoolSourceKind.Policy);
        Assert.Equal(SchoolSourceKind.Policy, (await store.GetSourceAsync("phys"))!.SchoolKind);
    }

    [Fact] public async Task Teacher_only_material_is_hidden_from_students()
    {
        var (store, _, _) = await T.SeedAsync(scope: SourceScope.TeacherOnly);
        Assert.Empty(await store.GetReadableChunksAsync(F(T.Student), false));
        Assert.NotEmpty(await store.GetReadableChunksAsync(F(T.Teacher), false));
    }

    [Fact] public async Task Teacher_private_upload_is_visible_only_to_its_owner()
    {
        var (store, _, _) = await T.SeedAsync(scope: SourceScope.TeacherPrivate, user: "t1", school: "schoolA");
        Assert.NotEmpty(await store.GetReadableChunksAsync(F(T.Teacher), false));
        Assert.Empty(await store.GetReadableChunksAsync(F(T.Teacher2), false));   // same school, different teacher
        Assert.Empty(await store.GetReadableChunksAsync(F(T.Student), false));
    }

    [Fact] public async Task Source_id_filter_cannot_widen_access()
    {
        var (store, _, _) = await T.SeedAsync(scope: SourceScope.School, school: "schoolA");
        var f = new RetrievalFilter(T.StudentB, SourceIds: new[] { "phys" });
        Assert.Empty(await store.GetReadableChunksAsync(f, false));
    }

    [Fact] public async Task New_version_replaces_old_and_old_text_is_no_longer_retrievable()
    {
        var (store, _, ingest) = await T.SeedAsync(text: "نص قديم عن الحرارة والطاقة الحرارية في المواد الصلبة والسائلة والغازية.");
        var res = await ingest.IngestAsync(T.Admin, T.Source("phys"), T.Text("نص جديد عن الضوء والانعكاس والانكسار في المرايا والعدسات الرقيقة."), "phys.txt");
        Assert.Equal(2, res.Version.Number);
        var versions = await store.ListVersionsAsync("phys");
        Assert.Equal(new[] { false, true }, versions.Select(v => v.IsActive));
        var chunks = await store.GetReadableChunksAsync(F(T.Student), false);
        Assert.All(chunks, c => { Assert.Equal(2, c.Chunk.Version); Assert.DoesNotContain("الحرارة", c.Chunk.Text); });
    }

    [Fact] public async Task Identical_content_is_not_versioned_again()
    {
        var (_, _, ingest) = await T.SeedAsync();
        var again = await ingest.IngestAsync(T.Admin, T.Source("phys"), T.Text(T.ArabicPhysics), "phys.txt");
        Assert.True(again.Unchanged);
        Assert.Equal(1, again.Version.Number);
    }

    [Fact] public async Task Retired_source_disappears()
    {
        var (store, _, _) = await T.SeedAsync();
        var before = await store.GetRevisionAsync();
        await store.RetireSourceAsync("phys");
        Assert.Empty(await store.GetReadableChunksAsync(F(T.Student), false));
        Assert.True(await store.GetRevisionAsync() > before);
    }

    [Fact] public async Task Only_authorised_roles_can_manage_sources()
    {
        var store = new SqliteKnowledgeStore(":memory:");
        var ingest = new IngestionService(new IDocumentTextExtractor[] { new PlainTextExtractor() }, store, T.Opts(), NullLogger<IngestionService>.Instance);
        async Task<AiErrorKind> Try(AiPrincipal p, KnowledgeSource s)
        {
            var ex = await Assert.ThrowsAnyAsync<AiProviderException>(() => ingest.IngestAsync(p, s, T.Text(T.ArabicPhysics), "a.txt"));
            return ex.Kind;
        }
        Assert.Equal(AiErrorKind.Rejected, await Try(T.Student, T.Source("a")));
        Assert.Equal(AiErrorKind.Rejected, await Try(T.Teacher, T.Source("a")));                                   // curriculum is platform-admin only
        Assert.Equal(AiErrorKind.Rejected, await Try(T.SchoolAdminA, T.Source("b", scope: SourceScope.School, school: "schoolB")));
        Assert.Equal(AiErrorKind.Rejected, await Try(T.Teacher2, T.Source("c", scope: SourceScope.TeacherPrivate, user: "t1")));
        // positive cases
        await ingest.IngestAsync(T.SchoolAdminA, T.Source("d", scope: SourceScope.School, school: "schoolA"), T.Text(T.ArabicPhysics), "d.txt");
        await ingest.IngestAsync(T.Teacher, T.Source("e", scope: SourceScope.TeacherPrivate, user: "t1", school: "schoolA"), T.Text(T.ArabicPhysics), "e.txt");
    }

    [Fact] public async Task Unsupported_or_empty_documents_are_rejected()
    {
        var store = new SqliteKnowledgeStore(":memory:");
        var ingest = new IngestionService(new IDocumentTextExtractor[] { new PlainTextExtractor() }, store, T.Opts(), NullLogger<IngestionService>.Instance);
        await Assert.ThrowsAsync<AiProviderException>(() => ingest.IngestAsync(T.Admin, T.Source("x"), T.Text("x"), "x.exe"));
        await Assert.ThrowsAsync<AiProviderException>(() => ingest.IngestAsync(T.Admin, T.Source("x"), T.Text("   "), "x.txt"));
    }

    [Fact] public async Task Embedding_failure_during_ingestion_keeps_the_document_with_a_warning()
    {
        var emb = new FakeEmbedder { Fail = true };
        var store = new SqliteKnowledgeStore(":memory:");
        var ingest = new IngestionService(new IDocumentTextExtractor[] { new PlainTextExtractor() }, store, T.Opts(o => o.Ollama.EmbeddingModel = "m"), NullLogger<IngestionService>.Instance, emb);
        var res = await ingest.IngestAsync(T.Admin, T.Source("p"), T.Text(T.ArabicPhysics), "p.txt");
        Assert.True(res.ChunkCount > 0); Assert.Equal(0, res.EmbeddedCount);
        Assert.Contains(res.Warnings, w => w.Contains("lexical"));
        Assert.Null(res.Version.EmbeddingModel);
    }

    [Fact] public async Task Embeddings_round_trip_through_the_store()
    {
        var emb = new FakeEmbedder();
        var (store, _, _) = await T.SeedAsync(emb: emb, cfg: o => o.Ollama.EmbeddingModel = "m");
        var chunks = await store.GetReadableChunksAsync(F(T.Student), true);
        Assert.All(chunks, c => Assert.Equal(64, c.Chunk.Embedding!.Length));
    }
}
