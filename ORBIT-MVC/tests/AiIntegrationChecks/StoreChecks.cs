using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Retrieval;
using Orbit.Ai.Security;
using Orbit.Web.Data;

/// <summary>
/// Runs the same questions the Orbit.Ai "store conformance" tests ask of the SQLite store, but against
/// SqlServerKnowledgeStore, plus checks that only make sense for SQL Server (constraints, transactions, tenant rules).
/// </summary>
internal static class StoreChecks
{
    private const string PhysicsText =
        "الدرس الأول: النظام الدولي للوحدات. الكميات الأساسية في النظام الدولي هي الطول ووحدته المتر والكتلة ووحدتها الكيلوغرام والزمن ووحدته الثانية. " +
        "تستخدم البادئات مثل كيلو وميلي للتعامل مع الكميات الكبيرة والصغيرة جدا. \f" +
        "الدرس الثاني: القياس والأرقام المعنوية. الأرقام المعنوية هي الأرقام التي تنتج من عملية القياس وتشمل رقما مقدرا واحدا. " +
        "عند الضرب نحتفظ بعدد من الأرقام المعنوية يساوي أقل عدد في الأرقام المعطاة. \f" +
        "الدرس الثالث: أخطاء القياس. الخطأ العشوائي يحدث بسبب ظروف غير متحكم بها ويقل بتكرار القياس وأخذ المتوسط.";

    public static async Task RunAsync(TestWorld w)
    {
        var store = w.Services.GetRequiredService<IKnowledgeStore>();

        Verify.Section("Store: who can read what (permissions are enforced by the query)");
        await w.ResetAiTablesAsync();
        await IngestAsync(w, w.Admin, Source("curriculum"), PhysicsText);
        var everyone = new[] { w.Student, w.OtherSchoolStudent, w.Teacher, w.SchoolManager, w.Admin };
        var allCanRead = true;
        foreach (var person in everyone) allCanRead &= (await store.GetReadableChunksAsync(new RetrievalFilter(person), false)).Count > 0;
        Verify.That(allCanRead, "national curriculum is readable by every signed-in role");
        Verify.That((await store.GetReadableChunksAsync(new RetrievalFilter(AiPrincipal.Anonymous), false)).Count == 0,
            "an anonymous caller reads nothing");

        await w.ResetAiTablesAsync();
        await IngestAsync(w, w.SchoolManager, Source("school-a-guide", SourceScope.School, ownerSchool: w.SchoolA), PhysicsText);
        Verify.That(await CountAsync(store, w.Student) > 0, "a student of school A reads school A's material");
        Verify.That(await CountAsync(store, w.SchoolManager) > 0, "the manager of school A reads school A's material");
        Verify.That(await CountAsync(store, w.Admin) > 0, "a platform admin reads school material");
        Verify.That(await CountAsync(store, w.OtherSchoolStudent) == 0, "a student of school B reads NOTHING of school A");
        Verify.That((await store.GetReadableSourcesAsync(new RetrievalFilter(w.OtherSchoolStudent))).Count == 0,
            "school B cannot even list school A's source");
        var widened = new RetrievalFilter(w.OtherSchoolStudent, SourceIds: ["school-a-guide"]);
        Verify.That((await store.GetReadableChunksAsync(widened, false)).Count == 0,
            "naming a forbidden source id in the filter cannot widen access");

        await w.ResetAiTablesAsync();
        await IngestAsync(w, w.Admin, Source("teacher-guide", SourceScope.TeacherOnly), PhysicsText);
        Verify.That(await CountAsync(store, w.Student) == 0, "teacher-only material is hidden from students");
        Verify.That(await CountAsync(store, w.Teacher) > 0, "teacher-only material is visible to teachers");

        await w.ResetAiTablesAsync();
        await IngestAsync(w, w.Teacher, Source("my-notes", SourceScope.TeacherPrivate, ownerUser: w.TeacherA, ownerSchool: w.SchoolA), PhysicsText);
        Verify.That(await CountAsync(store, w.Teacher) > 0, "a teacher's private upload is visible to its owner");
        Verify.That(await CountAsync(store, w.OtherTeacher) == 0, "a colleague at the same school cannot read it");
        Verify.That(await CountAsync(store, w.Student) == 0, "a student cannot read it");
        Verify.That(await CountAsync(store, w.Admin) == 0, "not even a platform admin can read a teacher's private upload");

        await w.ResetAiTablesAsync();
        await store.AddVersionAsync(Source("unverified", authorized: false), new SourceVersion { ContentHash = "h" },
            [new Chunk { Ordinal = 0, PageStart = 1, PageEnd = 1, Text = "نص غير موثق" }]);
        Verify.That(await CountAsync(store, w.Student) == 0 && await CountAsync(store, w.Admin) == 0,
            "an Unverified source is never served, not even to a platform admin");

        Verify.Section("Store: versioning, retirement, revision counter");
        await w.ResetAiTablesAsync();
        var revisionAtStart = await store.GetRevisionAsync();
        var first = await IngestAsync(w, w.Admin, Source("physics"), "نص قديم عن الحرارة والطاقة الحرارية في المواد الصلبة والسائلة والغازية.");
        var revisionAfterFirst = await store.GetRevisionAsync();
        var second = await IngestAsync(w, w.Admin, Source("physics"), "نص جديد عن الضوء والانعكاس والانكسار في المرايا والعدسات الرقيقة.");
        var versions = await store.ListVersionsAsync("physics");
        Verify.That(first.Version.Number == 1 && second.Version.Number == 2, "versions are numbered 1, 2, ...");
        Verify.That(versions.Select(v => v.IsActive).SequenceEqual([false, true]), "only the newest version is active");
        var visible = await store.GetReadableChunksAsync(new RetrievalFilter(w.Student), false);
        Verify.That(visible.Count > 0 && visible.All(c => c.Chunk.Version == 2 && !c.Chunk.Text.Contains("الحرارة")),
            "the old version's text can no longer be retrieved");
        Verify.That(revisionAfterFirst > revisionAtStart && await store.GetRevisionAsync() > revisionAfterFirst,
            "every write moves the revision counter (search caches rely on it)");

        var again = await IngestAsync(w, w.Admin, Source("physics"), "نص جديد عن الضوء والانعكاس والانكسار في المرايا والعدسات الرقيقة.");
        Verify.That(again.Unchanged && (await store.ListVersionsAsync("physics")).Count == 2, "identical content is not stored as a new version");

        var revisionBeforeRetire = await store.GetRevisionAsync();
        await store.RetireSourceAsync("physics");
        Verify.That(await CountAsync(store, w.Student) == 0 && await store.GetSourceAsync("physics") is null,
            "a retired source disappears for everyone");
        Verify.That((await store.ListVersionsAsync("physics")).Count == 2, "retiring deletes nothing: the versions remain for audit");
        Verify.That(await store.GetRevisionAsync() > revisionBeforeRetire, "retiring moves the revision counter");

        Verify.Section("Store: a new version is pending and needs fresh authorization");
        await w.ResetAiTablesAsync();
        await IngestAsync(w, w.Admin, Source("fresh-auth"), "نص أول عن القياس والوحدات الدولية والكميات الأساسية في الفيزياء.");
        await store.AddVersionAsync(Source("fresh-auth"), new SourceVersion { ContentHash = "second" }, [Chunk(0, "نص ثان مختلف تماما عن الضوء والمرايا")]);
        var freshVersions = await ReadVersionsAsync(w, "fresh-auth");
        Verify.That(freshVersions[1] is { Number: 2, IsActive: false, ApprovalStatus: "Pending" }, "the new version is stored as Pending and inactive");
        var stillServed = await store.GetReadableChunksAsync(new RetrievalFilter(w.Student), false);
        Verify.That(stillServed.Count > 0 && stillServed.All(c => c.Chunk.Version == 1),
            "until it is approved, users keep getting the previously approved version");

        Verify.Section("Store: tenant isolation and source authorization cannot be changed through a new version");
        await w.ResetAiTablesAsync();
        await IngestAsync(w, w.SchoolManager, Source("school-a-doc", SourceScope.School, ownerSchool: w.SchoolA), PhysicsText);
        var movedToSchoolB = Source("school-a-doc", SourceScope.School, ownerSchool: w.SchoolB);
        await Verify.ThrowsAsync<InvalidOperationException>(
            () => store.AddVersionAsync(movedToSchoolB, new SourceVersion { ContentHash = "x" }, [Chunk(0, "نص")]),
            "re-uploading with a different owner school is refused");
        var widenedScope = Source("school-a-doc", SourceScope.Curriculum);
        await Verify.ThrowsAsync<InvalidOperationException>(
            () => store.AddVersionAsync(widenedScope, new SourceVersion { ContentHash = "x" }, [Chunk(0, "نص")]),
            "re-uploading with a wider scope is refused");
        Verify.That(await CountAsync(store, w.OtherSchoolStudent) == 0 && (await store.ListVersionsAsync("school-a-doc")).Count == 1,
            "after the refused attempts nothing changed");
        var downgraded = Source("school-a-doc", SourceScope.School, ownerSchool: w.SchoolA, authorized: false);
        await store.AddVersionAsync(downgraded, new SourceVersion { ContentHash = "y" }, [Chunk(0, "نص جديد تماما عن القياس")]);
        Verify.That((await store.GetSourceAsync("school-a-doc"))!.Authorization == AuthorizationStatus.Authorized,
            "a new version does not change the stored authorization");

        Verify.Section("Store: embeddings and atomic writes");
        await w.ResetAiTablesAsync();
        float[] vector = [0.25f, -1.5f, 3.125f, 0f];
        await store.AddVersionAsync(Source("vectors"), new SourceVersion { ContentHash = "v" }, [Chunk(0, "نص مع متجه", vector)]);
        await ActivateAsync(w, "vectors", 1);
        var withVectors = await store.GetReadableChunksAsync(new RetrievalFilter(w.Student), includeEmbeddings: true);
        var withoutVectors = await store.GetReadableChunksAsync(new RetrievalFilter(w.Student), includeEmbeddings: false);
        Verify.That(withVectors.Single().Chunk.Embedding!.SequenceEqual(vector), "an embedding survives the round trip unchanged");
        Verify.That(withoutVectors.Single().Chunk.Embedding is null, "embeddings are not loaded unless requested");

        var revisionBeforeFailure = await store.GetRevisionAsync();
        await Verify.ThrowsAsync<DbUpdateException>(
            () => store.AddVersionAsync(Source("vectors"), new SourceVersion { ContentHash = "broken" }, [Chunk(0, "نص جيد"), Chunk(1, "   ")]),
            "a version containing a blank chunk is rejected by the database");
        var afterFailure = await store.ListVersionsAsync("vectors");
        Verify.That(afterFailure.Count == 1 && afterFailure[0].IsActive && await store.GetRevisionAsync() == revisionBeforeFailure,
            "the failed upload left no trace: the old version is still the active one");

        Verify.Section("Database rules that hold even if application code is wrong");
        await w.ResetAiTablesAsync();
        await RefusedByRuleAsync(w, """
            INSERT ai.KnowledgeSources (Id, Title, Subject, GradeLevel, Language, Scope, [Authorization], IsRetired, CreatedAt, UpdatedAt)
            VALUES ('no-licence', 'T', 'S', '9', 'ar', 'Curriculum', 'Authorized', 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())
            """, "'Authorized' without a licence note is refused");
        await RefusedByRuleAsync(w, """
            INSERT ai.KnowledgeSources (Id, Title, Subject, GradeLevel, Language, Scope, [Authorization], IsRetired, CreatedAt, UpdatedAt)
            VALUES ('no-owner', 'T', 'S', '9', 'ar', 'School', 'Unverified', 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())
            """, "a School-scope source without an owner school is refused");
        await RefusedByRuleAsync(w, $"""
            INSERT ai.KnowledgeSources (Id, Title, Subject, GradeLevel, Language, Scope, OwnerSchoolId, [Authorization], IsRetired, CreatedAt, UpdatedAt)
            VALUES ('ghost-school', 'T', 'S', '9', 'ar', 'School', '{Guid.NewGuid()}', 'Unverified', 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())
            """, "a source owned by a school that does not exist is refused");
        await RefusedByRuleAsync(w, """
            INSERT ai.KnowledgeSources (Id, Title, Subject, GradeLevel, Language, Scope, [Authorization], IsRetired, CreatedAt, UpdatedAt)
            VALUES ('bad-scope', 'T', 'S', '9', 'ar', 'Everyone', 'Unverified', 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())
            """, "an unknown scope value is refused");
        await store.AddVersionAsync(Source("two-active"), new SourceVersion { ContentHash = "a" }, [Chunk(0, "نص")]);
        await ActivateAsync(w, "two-active", 1);
        await RefusedByRuleAsync(w, """
            INSERT ai.SourceVersions (SourceId, Number, ContentHash, IngestedAt, IsActive, PageCount, ApprovalStatus, ReviewedAt)
            VALUES ('two-active', 2, 'b', SYSDATETIMEOFFSET(), 1, 1, 'Approved', SYSDATETIMEOFFSET())
            """, "a second active version of the same source is refused");
        await RefusedByRuleAsync(w, """
            INSERT ai.SourceVersions (SourceId, Number, ContentHash, IngestedAt, IsActive, PageCount, ApprovalStatus)
            VALUES ('two-active', 3, 'c', SYSDATETIMEOFFSET(), 1, 1, 'Pending')
            """, "a version that is still pending can never be active");
        await RefusedByRuleAsync(w, """
            INSERT ai.KnowledgeChunks (Id, SourceId, Version, Ordinal, PageStart, PageEnd, Text)
            VALUES ('orphan', 'two-active', 99, 0, 1, 1, N'text')
            """, "a chunk of a version that does not exist is refused");
        await RefusedByRuleAsync(w, "INSERT ai.StoreRevision (Id, Revision) VALUES (2, 0)",
            "the revision table can only ever hold its single row");
        await Verify.ThrowsAsync<ArgumentException>(
            () => store.AddVersionAsync(Source("long-" + new string('x', 70)), new SourceVersion { ContentHash = "x" }, [Chunk(0, "نص")]),
            "a source id longer than the column is refused up front instead of being silently cut");
    }

    /// <summary>Retrieval through the real HybridRetriever on top of the SQL store: the search cache follows the revision counter.</summary>
    public static async Task RetrievalAsync(TestWorld w)
    {
        Verify.Section("Retrieval on SQL Server (HybridRetriever + SqlServerKnowledgeStore)");
        await w.ResetAiTablesAsync();
        var retriever = w.Services.GetRequiredService<HybridRetriever>();
        await IngestAsync(w, w.SchoolManager, Source("school-a-physics", SourceScope.School, ownerSchool: w.SchoolA), PhysicsText);

        var question = "ما هي الأرقام المعنوية";
        var own = await retriever.RetrieveAsync(question, new RetrievalFilter(w.Student));
        var foreign = await retriever.RetrieveAsync(question, new RetrievalFilter(w.OtherSchoolStudent));
        Verify.That(own.Sufficient && own.Chunks.Any(c => c.Chunk.Text.Contains("الأرقام المعنوية")),
            "a student of school A finds the answer in school A's material");
        Verify.That(!foreign.Sufficient && foreign.Chunks.Count == 0,
            "a student of school B gets no chunk at all from school A (nothing could reach a prompt)");

        await IngestAsync(w, w.SchoolManager, Source("school-a-physics", SourceScope.School, ownerSchool: w.SchoolA),
            "نص جديد كليا عن الكهرباء والتيار والمقاومة والجهد في الدوائر الكهربائية البسيطة.");
        var afterUpdate = await retriever.RetrieveAsync(question, new RetrievalFilter(w.Student));
        Verify.That(!afterUpdate.Chunks.Any(c => c.Chunk.Text.Contains("الأرقام المعنوية")),
            "after a new version the retriever no longer returns the old text (cache follows the revision)");
    }

    // ---- helpers ----------------------------------------------------------------------------------------------------

    private static KnowledgeSource Source(string id, SourceScope scope = SourceScope.Curriculum, Guid? ownerSchool = null,
        Guid? ownerUser = null, bool authorized = true) => new()
    {
        Id = id, Title = "Title " + id, Subject = "Physics", GradeLevel = "9", Language = "ar", Scope = scope,
        // Phase 5.2.4: school sources carry a kind. These older checks use learner-visible material, as before.
        SchoolKind = scope == SourceScope.School ? SchoolSourceKind.EducationalMaterial : null,
        Audience = scope == SourceScope.School ? SourceAudienceDefaults.All : SourceAudience.None,
        OwnerSchoolId = ownerSchool?.ToString(), OwnerUserId = ownerUser?.ToString(),
        Authorization = authorized ? AuthorizationStatus.Authorized : AuthorizationStatus.Unverified,
        LicenseNote = authorized ? "Test licence note" : null
    };

    private static Chunk Chunk(int ordinal, string text, float[]? embedding = null) =>
        new() { Ordinal = ordinal, PageStart = 1, PageEnd = 1, Text = text, Embedding = embedding };

    /// <summary>
    /// Ingests text and then plays the role of the approval step (the admin service does this in production, for global
    /// sources). The store alone always leaves a new version Pending; these checks need it served, so they approve it here.
    /// </summary>
    private static async Task<IngestionResult> IngestAsync(TestWorld w, AiPrincipal actor, KnowledgeSource source, string text)
    {
        var result = await w.Services.GetRequiredService<IngestionService>()
            .IngestAsync(actor, source, new MemoryStream(Encoding.UTF8.GetBytes(text)), source.Id + ".txt");
        if (!result.Unchanged) await ActivateAsync(w, source.Id, result.Version.Number);
        return result;
    }

    /// <summary>Test shortcut for "an administrator approved this version": switches the old active version off and this one on.</summary>
    internal static async Task ActivateAsync(TestWorld w, string sourceId, int versionNumber)
    {
        await ExecuteAsync(w, $"""
            UPDATE ai.SourceVersions SET IsActive = 0 WHERE SourceId = '{sourceId}';
            UPDATE ai.SourceVersions SET IsActive = 1, ApprovalStatus = 'Approved', ReviewedAt = SYSDATETIMEOFFSET()
            WHERE SourceId = '{sourceId}' AND Number = {versionNumber};
            """);
    }

    private static async Task<List<AiSourceVersion>> ReadVersionsAsync(TestWorld w, string sourceId)
    {
        await using var scope = w.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        return await db.Set<AiSourceVersion>().AsNoTracking().Where(x => x.SourceId == sourceId).OrderBy(x => x.Number).ToListAsync();
    }

    private static async Task<int> CountAsync(IKnowledgeStore store, AiPrincipal who) =>
        (await store.GetReadableChunksAsync(new RetrievalFilter(who), false)).Count;

    /// <summary>
    /// Passes only when SQL Server refuses the statement because of a database RULE (constraint, unique index, foreign key).
    /// A typing mistake in the SQL ("Incorrect syntax ...") must not count as a pass, so the message is checked too.
    /// </summary>
    private static async Task RefusedByRuleAsync(TestWorld w, string sql, string description)
    {
        try
        {
            await ExecuteAsync(w, sql);
            Verify.That(false, description + " (the statement was accepted!)");
        }
        catch (SqlException ex)
        {
            var isRule = ex.Message.Contains("constraint", StringComparison.OrdinalIgnoreCase) ||
                         ex.Message.Contains("unique index", StringComparison.OrdinalIgnoreCase);
            Verify.That(isRule, isRule ? description : description + " (not a database rule: " + ex.Message + ")");
        }
    }

    internal static async Task ExecuteAsync(TestWorld w, string sql)
    {
        await using var scope = w.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        await db.Database.ExecuteSqlRawAsync(sql);
    }
}
