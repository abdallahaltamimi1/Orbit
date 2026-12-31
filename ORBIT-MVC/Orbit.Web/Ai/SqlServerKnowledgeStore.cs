using System.Runtime.InteropServices;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;
using Orbit.Web.Data;

namespace Orbit.Web.Ai;

/// <summary>
/// Keeps the AI engine's documents (sources, versions, chunks) in ORBIT's own SQL Server database, in the "ai" schema.
///
/// Design notes for readers:
///  * It implements <see cref="IKnowledgeStore"/>, the small interface the AI engine depends on. The engine never knows
///    it is talking to SQL Server, so the SQLite store used by the test harness and this class are interchangeable.
///  * The store is a singleton (the AI engine services are singletons) but <see cref="OrbitIdentityContext"/> is scoped
///    to one web request. So every method opens its own short-lived scope and gets a fresh DbContext from it. This also
///    means the store can only ever talk to the database the application's existing database guard has approved.
///  * Permission rules are NOT re-written here. The SQL query only narrows the candidate rows (for speed), and then
///    <see cref="AccessPolicy.CanRead"/> - the single shared definition - decides what the caller may see.
///  * Unverified sources are never served: this production store always applies the "authorized only" rule.
/// </summary>
public sealed class SqlServerKnowledgeStore(IServiceScopeFactory scopes) : IKnowledgeStore
{
    private const int MaxSourceIdLength = 64;

    public async Task<KnowledgeSource?> GetSourceAsync(string sourceId, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();

        var row = await db.Set<AiKnowledgeSource>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == sourceId && !x.IsRetired, ct);
        return row is null ? null : ToSource(row);
    }

    public async Task<IReadOnlyList<KnowledgeSource>> ListSourcesAsync(CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();

        var rows = await db.Set<AiKnowledgeSource>().AsNoTracking()
            .Where(x => !x.IsRetired).OrderBy(x => x.Title).ThenBy(x => x.Id).ToListAsync(ct);
        return rows.Select(ToSource).ToList();
    }

    public async Task<IReadOnlyList<SourceVersion>> ListVersionsAsync(string sourceId, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();

        var rows = await db.Set<AiSourceVersion>().AsNoTracking()
            .Where(x => x.SourceId == sourceId).OrderBy(x => x.Number).ToListAsync(ct);
        return rows.Select(ToVersion).ToList();
    }

    /// <summary>
    /// Saves a new version of a source as a PENDING version. Everything happens in ONE transaction: either the whole new
    /// version is stored, or nothing changes. (IKnowledgeStore's general contract says "then make it active"; ORBIT's
    /// decision is stricter: a version becomes active only when an administrator approves it, see Phase 5.2.3.)
    /// </summary>
    public async Task<SourceVersion> AddVersionAsync(KnowledgeSource source, SourceVersion version,
        IReadOnlyList<Chunk> chunks, CancellationToken ct = default)
    {
        var ownerSchoolId = ParseOptionalGuid(source.OwnerSchoolId, "OwnerSchoolId");
        var ownerUserId = ParseOptionalGuid(source.OwnerUserId, "OwnerUserId");
        var curriculumEditionId = ParseOptionalGuid(source.CurriculumEditionId, "CurriculumEditionId");
        if (string.IsNullOrWhiteSpace(source.Id) || source.Id.Length > MaxSourceIdLength)
            throw new ArgumentException($"A source id must be 1 to {MaxSourceIdLength} characters.", nameof(source));

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // Step 1: bump the revision first. This locks the single revision row until we commit, so two uploads can never
        // run at the same time and choose the same version number.
        await BumpRevisionAsync(db, ct);

        // Step 2: create the source, or update the descriptive fields of the existing one.
        var now = DateTimeOffset.UtcNow;
        var row = await db.Set<AiKnowledgeSource>().SingleOrDefaultAsync(x => x.Id == source.Id, ct);
        if (row is null)
        {
            row = new AiKnowledgeSource
            {
                Id = source.Id, Scope = source.Scope.ToString(), OwnerSchoolId = ownerSchoolId, OwnerUserId = ownerUserId,
                CurriculumEditionId = curriculumEditionId, SchoolKind = source.SchoolKind?.ToString(),
                // Only school sources have an audience. An existing source keeps its audience when a new version arrives:
                // only the school manager's explicit change (AiSourceAdminService.ChangeAudienceAsync) may alter it.
                Audience = source.Scope == SourceScope.School ? source.Audience : SourceAudience.None,
                Authorization = source.Authorization.ToString(), LicenseNote = source.LicenseNote, CreatedAt = now
            };
            db.Add(row);
        }
        else
        {
            // Who may read a source (its scope and owner) is fixed when it is created. Allowing a new upload to change it
            // could move one school's material into another school's reach. Authorization is also left alone here: only
            // an explicit administrator action (a later step) may change it.
            if (row.Scope != source.Scope.ToString() || row.OwnerSchoolId != ownerSchoolId || row.OwnerUserId != ownerUserId ||
                row.CurriculumEditionId != curriculumEditionId || row.SchoolKind != source.SchoolKind?.ToString())
                throw new InvalidOperationException("The scope, owner, school classification and curriculum edition of an existing AI source cannot be changed by a new version.");
        }
        row.Title = source.Title;
        row.Subject = source.Subject;
        row.GradeLevel = source.GradeLevel;
        row.Language = source.Language;
        row.Publisher = source.Publisher;
        row.Edition = source.Edition;
        row.IsRetired = false;
        row.UpdatedAt = now;

        // Step 3: the next version number. The new version is stored as PENDING and is NOT active: every version needs a
        // fresh authorization by an administrator (AiSourceAdminService.ApproveVersionAsync) before AI may use it. Until
        // then the previously approved version, if any, keeps being served.
        var lastNumber = await db.Set<AiSourceVersion>().Where(x => x.SourceId == source.Id)
            .MaxAsync(x => (int?)x.Number, ct) ?? 0;
        version.Number = lastNumber + 1;
        version.IsActive = false;

        db.Add(new AiSourceVersion
        {
            SourceId = source.Id, Number = version.Number, ContentHash = version.ContentHash, IngestedAt = version.IngestedAt,
            IsActive = false, PageCount = version.PageCount, EmbeddingModel = version.EmbeddingModel, Notes = version.Notes,
            ApprovalStatus = "Pending"
        });

        // Step 4: the chunks. Their ids follow the same "sourceId:version:ordinal" pattern as the SQLite store.
        foreach (var chunk in chunks)
        {
            chunk.Version = version.Number;
            chunk.Id = $"{source.Id}:{version.Number}:{chunk.Ordinal}";
            db.Add(new AiKnowledgeChunk
            {
                Id = chunk.Id, SourceId = source.Id, Version = version.Number, Ordinal = chunk.Ordinal,
                PageStart = chunk.PageStart, PageEnd = chunk.PageEnd, Heading = chunk.Heading, Text = chunk.Text,
                RegionMetadata = chunk.RegionMetadata,
                Embedding = chunk.Embedding is null ? null : MemoryMarshal.AsBytes(chunk.Embedding.AsSpan()).ToArray()
            });
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return version;
    }

    /// <summary>Hides a source from everyone. Nothing is deleted, so old versions stay available for audit.</summary>
    public async Task RetireSourceAsync(string sourceId, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        await BumpRevisionAsync(db, ct);
        var now = DateTimeOffset.UtcNow;
        await db.Set<AiKnowledgeSource>().Where(x => x.Id == sourceId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.IsRetired, true).SetProperty(x => x.UpdatedAt, now), ct);

        await transaction.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<KnowledgeSource>> GetReadableSourcesAsync(RetrievalFilter filter, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        return await FindReadableSourcesAsync(db, filter, ct);
    }

    /// <summary>
    /// Returns the text of every active chunk the caller may read. Permission is decided on the source rows first, so
    /// the text of a source the caller may not read is never even queried.
    /// </summary>
    public async Task<IReadOnlyList<(Chunk Chunk, KnowledgeSource Source)>> GetReadableChunksAsync(
        RetrievalFilter filter, bool includeEmbeddings, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();

        var sources = await FindReadableSourcesAsync(db, filter, ct);
        if (sources.Count == 0) return [];
        var sourcesById = sources.ToDictionary(x => x.Id);
        var sourceIds = sourcesById.Keys.ToList();

        // Only chunks of the ACTIVE version of each readable source. Embeddings are large, so they are loaded only on request.
        var activeChunks = db.Set<AiKnowledgeChunk>().AsNoTracking().Where(chunk =>
            sourceIds.Contains(chunk.SourceId) &&
            db.Set<AiSourceVersion>().Any(v => v.SourceId == chunk.SourceId && v.Number == chunk.Version && v.IsActive));
        var rows = includeEmbeddings
            ? await activeChunks.OrderBy(x => x.SourceId).ThenBy(x => x.Ordinal).ToListAsync(ct)
            : await activeChunks.OrderBy(x => x.SourceId).ThenBy(x => x.Ordinal).Select(x => new AiKnowledgeChunk
            {
                Id = x.Id, SourceId = x.SourceId, Version = x.Version, Ordinal = x.Ordinal, PageStart = x.PageStart,
                PageEnd = x.PageEnd, Heading = x.Heading, Text = x.Text, RegionMetadata = x.RegionMetadata
            }).ToListAsync(ct);

        return rows.Select(row => (ToChunk(row), sourcesById[row.SourceId])).ToList();
    }

    public async Task<long> GetRevisionAsync(CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        return await db.Set<AiStoreRevision>().AsNoTracking().Select(x => x.Revision).SingleAsync(ct);
    }

    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The one place that decides which sources a caller can read.
    /// Part 1 (SQL) cheaply drops rows that can never be readable. Part 2 (AccessPolicy) makes the real decision, so the
    /// permission rules exist in exactly one place and cannot drift apart from the SQLite store's rules.
    /// </summary>
    private static async Task<List<KnowledgeSource>> FindReadableSourcesAsync(OrbitIdentityContext db, RetrievalFilter filter, CancellationToken ct)
    {
        var caller = filter.Principal;
        if (caller.Role == AiRole.Anonymous) return [];
        if (filter.CurriculumEditionId is not null && !Guid.TryParse(filter.CurriculumEditionId, out _)) return [];

        var query = db.Set<AiKnowledgeSource>().AsNoTracking().Where(x => !x.IsRetired && x.Authorization == "Authorized");
        if (filter.CurriculumEditionId is not null)
        {
            var editionId = Guid.Parse(filter.CurriculumEditionId);
            query = query.Where(x => x.CurriculumEditionId == editionId);
        }
        if (filter.SourceIds is not null)
        {
            var wantedIds = filter.SourceIds.ToList();
            query = query.Where(x => wantedIds.Contains(x.Id));
        }
        // "Global only" (the platform admin's chat): school and teacher-private material is never even a candidate.
        if (filter.GlobalOnly) query = query.Where(x => x.Scope == "Curriculum" || x.Scope == "TeacherOnly");
        if (caller.Role != AiRole.PlatformAdmin)
        {
            // Everyone may reach national material; schools and teachers only their own. Platform admins skip this step.
            Guid? callerSchool = Guid.TryParse(caller.SchoolId, out var schoolId) ? schoolId : null;
            Guid? callerUser = Guid.TryParse(caller.UserId, out var userId) ? userId : null;
            query = query.Where(x => x.Scope == "Curriculum" || x.Scope == "TeacherOnly" ||
                (callerSchool != null && x.OwnerSchoolId == callerSchool) ||
                (callerUser != null && x.OwnerUserId == callerUser));
        }

        var rows = await query.OrderBy(x => x.Id).ToListAsync(ct);
        var candidates = rows.Select(ToSource).ToList();
        // A school's learning material also has a place (subject, grade, year, classes), which AccessPolicy compares with the classes of the caller.
        var places = await SchoolMaterialScope.PlacesAsync(db, candidates.Where(source => source.Scope == SourceScope.School).Select(source => source.Id).ToList(), ct);
        foreach (var source in candidates) source.Place = places.GetValueOrDefault(source.Id);
        // It is found only by a request that names it: the Knowledge Base chat and every search over "everything I may read" keep working without it.
        if (filter.SourceIds is null) candidates.RemoveAll(source => source.Place is not null);
        var classes = candidates.Any(source => source.Place is not null) ? await SchoolMaterialScope.ClassesAsync(db, caller, ct) : null;
        return candidates
            .Where(source => AccessPolicy.CanRead(caller, source, requireAuthorized: true, classes))
            .Where(source => filter.Subject is null || source.Subject.Equals(filter.Subject, StringComparison.OrdinalIgnoreCase))
            .Where(source => filter.GradeLevel is null || source.GradeLevel.Equals(filter.GradeLevel, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    /// <summary>Also used by the admin service, so every change to readable AI content goes through one place.</summary>
    internal static async Task BumpRevisionAsync(OrbitIdentityContext db, CancellationToken ct)
    {
        var changed = await db.Database.ExecuteSqlRawAsync("UPDATE [ai].[StoreRevision] SET [Revision] = [Revision] + 1 WHERE [Id] = 1", ct);
        if (changed != 1) throw new InvalidOperationException("The AI storage revision row is missing. Apply the AI storage migration.");
    }

    private static Guid? ParseOptionalGuid(string? text, string fieldName)
    {
        if (text is null) return null;
        if (Guid.TryParse(text, out var value)) return value;
        throw new ArgumentException($"{fieldName} must be a GUID because it refers to an ORBIT school or user.");
    }

    private static KnowledgeSource ToSource(AiKnowledgeSource row) => new()
    {
        Id = row.Id, Title = row.Title, Subject = row.Subject, GradeLevel = row.GradeLevel, Language = row.Language,
        Publisher = row.Publisher, Edition = row.Edition, CurriculumEditionId = row.CurriculumEditionId?.ToString(),
        Scope = Enum.Parse<SourceScope>(row.Scope),
        SchoolKind = Enum.TryParse<SchoolSourceKind>(row.SchoolKind, out var kind) ? kind : null,
        // AccessPolicy reads the audience (not the kind) to decide who in the school may use the source.
        Audience = row.Audience,
        OwnerSchoolId = row.OwnerSchoolId?.ToString(), OwnerUserId = row.OwnerUserId?.ToString(),
        Authorization = Enum.Parse<AuthorizationStatus>(row.Authorization), LicenseNote = row.LicenseNote
    };

    private static SourceVersion ToVersion(AiSourceVersion row) => new()
    {
        Number = row.Number, ContentHash = row.ContentHash, IngestedAt = row.IngestedAt, IsActive = row.IsActive,
        PageCount = row.PageCount, EmbeddingModel = row.EmbeddingModel, Notes = row.Notes
    };

    private static Chunk ToChunk(AiKnowledgeChunk row)
    {
        if (row.Embedding is { Length: > 0 } && row.Embedding.Length % sizeof(float) != 0)
            throw new InvalidDataException($"The stored embedding of chunk {row.Id} is corrupt.");
        return new Chunk
        {
            Id = row.Id, SourceId = row.SourceId, Version = row.Version, Ordinal = row.Ordinal, PageStart = row.PageStart,
            PageEnd = row.PageEnd, Heading = row.Heading, Text = row.Text, RegionMetadata = row.RegionMetadata,
            Embedding = row.Embedding is null ? null : MemoryMarshal.Cast<byte, float>(row.Embedding).ToArray()
        };
    }
}
