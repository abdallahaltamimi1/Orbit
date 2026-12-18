using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using Orbit.Ai.Security;

namespace Orbit.Ai.Knowledge;

/// <summary>
/// File-backed (or in-memory) store used by the harness and as the reference implementation of <see cref="IKnowledgeStore"/>.
/// It is deliberately separate from the ORBIT SQL Server database and from EF Core migrations: no shared schema is touched.
/// </summary>
public sealed class SqliteKnowledgeStore : IKnowledgeStore, IDisposable
{
    private readonly SqliteConnection _db;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly bool _requireAuthorized;

    /// <param name="requireAuthorized">Production behaviour: unverified sources are invisible. The pilot harness sets false and says so in its output.</param>
    public SqliteKnowledgeStore(string path, bool requireAuthorized = true)
    {
        _requireAuthorized = requireAuthorized;
        _db = new SqliteConnection(path == ":memory:" ? "Data Source=:memory:" : $"Data Source={path}");
        _db.Open();
        Exec("""
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS sources(id TEXT PRIMARY KEY, title TEXT, subject TEXT, grade TEXT, language TEXT, publisher TEXT, edition TEXT,
                scope INTEGER, owner_school TEXT, owner_user TEXT, authorization INTEGER, license_note TEXT, retired INTEGER DEFAULT 0);
            CREATE TABLE IF NOT EXISTS versions(source_id TEXT, number INTEGER, content_hash TEXT, ingested_at TEXT, is_active INTEGER, page_count INTEGER, embedding_model TEXT, notes TEXT,
                PRIMARY KEY(source_id, number));
            CREATE TABLE IF NOT EXISTS chunks(id TEXT PRIMARY KEY, source_id TEXT, version INTEGER, ordinal INTEGER, page_start INTEGER, page_end INTEGER, heading TEXT, text TEXT, embedding BLOB);
            CREATE INDEX IF NOT EXISTS ix_chunks_source ON chunks(source_id, version);
            CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value INTEGER);
            INSERT OR IGNORE INTO meta VALUES('revision', 0);
            """);
        using var columns = _db.CreateCommand();
        columns.CommandText = "PRAGMA table_info(sources)";
        using var reader = columns.ExecuteReader();
        var hasEditionId = false;
        var hasSchoolKind = false;
        var hasAudience = false;
        while (reader.Read())
        {
            hasEditionId |= reader.GetString(1) == "curriculum_edition_id";
            hasSchoolKind |= reader.GetString(1) == "school_kind";
            hasAudience |= reader.GetString(1) == "audience";
        }
        reader.Close();
        if (!hasEditionId) Exec("ALTER TABLE sources ADD COLUMN curriculum_edition_id TEXT");
        if (!hasSchoolKind) Exec("ALTER TABLE sources ADD COLUMN school_kind TEXT");
        if (!hasAudience)
        {
            // Keeps what every existing school source could already read: learning material for management, teachers and students,
            // everything else (policies, instructions, no kind) for management and teachers only. Other scopes use their own rules.
            Exec("ALTER TABLE sources ADD COLUMN audience INTEGER NOT NULL DEFAULT 0");
            Exec("UPDATE sources SET audience = CASE WHEN school_kind IN ('CurriculumResource','EducationalMaterial') THEN 7 ELSE 3 END WHERE scope = 1");
        }
        using var chunkColumns = _db.CreateCommand();
        chunkColumns.CommandText = "PRAGMA table_info(chunks)";
        using var chunkReader = chunkColumns.ExecuteReader();
        var hasRegionMetadata = false;
        while (chunkReader.Read()) hasRegionMetadata |= chunkReader.GetString(1) == "region_metadata";
        chunkReader.Close();
        if (!hasRegionMetadata) Exec("ALTER TABLE chunks ADD COLUMN region_metadata TEXT");
    }

    public async Task<KnowledgeSource?> GetSourceAsync(string sourceId, CancellationToken ct = default)
        => (await ListSourcesAsync(ct)).FirstOrDefault(s => s.Id == sourceId);

    public async Task<IReadOnlyList<KnowledgeSource>> ListSourcesAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return ReadSources("SELECT * FROM sources WHERE retired=0"); } finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<SourceVersion>> ListVersionsAsync(string sourceId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            using var c = _db.CreateCommand(); c.CommandText = "SELECT number,content_hash,ingested_at,is_active,page_count,embedding_model,notes FROM versions WHERE source_id=$s ORDER BY number"; c.Parameters.AddWithValue("$s", sourceId);
            using var r = c.ExecuteReader(); var list = new List<SourceVersion>();
            while (r.Read()) list.Add(new SourceVersion { Number = r.GetInt32(0), ContentHash = r.GetString(1), IngestedAt = DateTimeOffset.Parse(r.GetString(2)), IsActive = r.GetInt32(3) == 1, PageCount = r.GetInt32(4), EmbeddingModel = r.IsDBNull(5) ? null : r.GetString(5), Notes = r.IsDBNull(6) ? null : r.GetString(6) });
            return list;
        }
        finally { _gate.Release(); }
    }

    public async Task<SourceVersion> AddVersionAsync(KnowledgeSource s, SourceVersion v, IReadOnlyList<Chunk> chunks, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            using var tx = _db.BeginTransaction();
            Run(tx, "INSERT INTO sources(id,title,subject,grade,language,publisher,edition,scope,owner_school,owner_user,authorization,license_note,retired,curriculum_edition_id,school_kind,audience) VALUES($id,$t,$su,$g,$l,$p,$e,$sc,$os,$ou,$a,$ln,0,$ce,$sk,$au) " +
                "ON CONFLICT(id) DO UPDATE SET title=$t,subject=$su,grade=$g,language=$l,publisher=$p,edition=$e,scope=$sc,owner_school=$os,owner_user=$ou,authorization=$a,license_note=$ln,retired=0,curriculum_edition_id=$ce,school_kind=$sk,audience=$au",
                ("$id", s.Id), ("$t", s.Title), ("$su", s.Subject), ("$g", s.GradeLevel), ("$l", s.Language), ("$p", s.Publisher), ("$e", s.Edition), ("$sc", (int)s.Scope), ("$os", s.OwnerSchoolId), ("$ou", s.OwnerUserId), ("$a", (int)s.Authorization), ("$ln", s.LicenseNote), ("$ce", s.CurriculumEditionId), ("$sk", s.SchoolKind?.ToString()), ("$au", (int)s.Audience));
            using (var c = _db.CreateCommand()) { c.Transaction = tx; c.CommandText = "SELECT COALESCE(MAX(number),0) FROM versions WHERE source_id=$s"; c.Parameters.AddWithValue("$s", s.Id); v.Number = Convert.ToInt32(c.ExecuteScalar()) + 1; }
            Run(tx, "UPDATE versions SET is_active=0 WHERE source_id=$s", ("$s", s.Id));
            v.IsActive = true;
            Run(tx, "INSERT INTO versions VALUES($s,$n,$h,$at,1,$pc,$em,$no)", ("$s", s.Id), ("$n", v.Number), ("$h", v.ContentHash), ("$at", v.IngestedAt.ToString("O")), ("$pc", v.PageCount), ("$em", v.EmbeddingModel), ("$no", v.Notes));
            foreach (var ch in chunks)
            {
                ch.Version = v.Number; ch.Id = $"{s.Id}:{v.Number}:{ch.Ordinal}";
                Run(tx, "INSERT INTO chunks(id,source_id,version,ordinal,page_start,page_end,heading,text,embedding,region_metadata) VALUES($id,$s,$v,$o,$ps,$pe,$h,$t,$e,$r)", ("$id", ch.Id), ("$s", s.Id), ("$v", v.Number), ("$o", ch.Ordinal), ("$ps", ch.PageStart), ("$pe", ch.PageEnd), ("$h", ch.Heading), ("$t", ch.Text), ("$e", ch.Embedding is null ? null : MemoryMarshal.AsBytes(ch.Embedding.AsSpan()).ToArray()), ("$r", ch.RegionMetadata));
            }
            Run(tx, "UPDATE meta SET value=value+1 WHERE key='revision'");
            tx.Commit();
            return v;
        }
        finally { _gate.Release(); }
    }

    public async Task RetireSourceAsync(string sourceId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { using var tx = _db.BeginTransaction(); Run(tx, "UPDATE sources SET retired=1 WHERE id=$s", ("$s", sourceId)); Run(tx, "UPDATE meta SET value=value+1 WHERE key='revision'"); tx.Commit(); } finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<KnowledgeSource>> GetReadableSourcesAsync(RetrievalFilter filter, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return FilterReadable(filter); } finally { _gate.Release(); }
    }

    private List<KnowledgeSource> FilterReadable(RetrievalFilter filter) => ReadSources("SELECT * FROM sources WHERE retired=0")
        .Where(s => AccessPolicy.CanRead(filter.Principal, s, _requireAuthorized))
        .Where(s => filter.Subject is null || s.Subject.Equals(filter.Subject, StringComparison.OrdinalIgnoreCase))
        .Where(s => filter.GradeLevel is null || s.GradeLevel.Equals(filter.GradeLevel, StringComparison.OrdinalIgnoreCase))
        .Where(s => filter.CurriculumEditionId is null || s.CurriculumEditionId == filter.CurriculumEditionId)
        .Where(s => filter.SourceIds is null || filter.SourceIds.Contains(s.Id))
        .Where(s => !filter.GlobalOnly || s.Scope is SourceScope.Curriculum or SourceScope.TeacherOnly)
        .ToList();

    public async Task<IReadOnlyList<(Chunk Chunk, KnowledgeSource Source)>> GetReadableChunksAsync(RetrievalFilter filter, bool includeEmbeddings, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            // Permission is decided on source rows first; chunk text of unreadable sources is never queried.
            var readable = FilterReadable(filter).ToDictionary(s => s.Id);
            var result = new List<(Chunk, KnowledgeSource)>();
            foreach (var (id, src) in readable)
            {
                using var c = _db.CreateCommand();
                c.CommandText = $"SELECT c.id,c.version,c.ordinal,c.page_start,c.page_end,c.heading,c.text,c.region_metadata{(includeEmbeddings ? ",c.embedding" : "")} FROM chunks c JOIN versions v ON v.source_id=c.source_id AND v.number=c.version WHERE c.source_id=$s AND v.is_active=1 ORDER BY c.ordinal";
                c.Parameters.AddWithValue("$s", id);
                using var r = c.ExecuteReader();
                while (r.Read())
                {
                    var ch = new Chunk { Id = r.GetString(0), SourceId = id, Version = r.GetInt32(1), Ordinal = r.GetInt32(2), PageStart = r.GetInt32(3), PageEnd = r.GetInt32(4), Heading = r.IsDBNull(5) ? null : r.GetString(5), Text = r.GetString(6), RegionMetadata = r.IsDBNull(7) ? null : r.GetString(7) };
                    if (includeEmbeddings && !r.IsDBNull(8)) ch.Embedding = MemoryMarshal.Cast<byte, float>((byte[])r[8]).ToArray();
                    result.Add((ch, src));
                }
            }
            return result;
        }
        finally { _gate.Release(); }
    }

    public async Task<long> GetRevisionAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { using var c = _db.CreateCommand(); c.CommandText = "SELECT value FROM meta WHERE key='revision'"; return Convert.ToInt64(c.ExecuteScalar()); } finally { _gate.Release(); }
    }

    private List<KnowledgeSource> ReadSources(string sql)
    {
        using var c = _db.CreateCommand(); c.CommandText = sql;
        using var r = c.ExecuteReader(); var list = new List<KnowledgeSource>();
        while (r.Read())
            list.Add(new KnowledgeSource
            {
                Id = r.GetString(r.GetOrdinal("id")), Title = r.GetString(r.GetOrdinal("title")), Subject = r.GetString(r.GetOrdinal("subject")), GradeLevel = r.GetString(r.GetOrdinal("grade")),
                Language = r.GetString(r.GetOrdinal("language")), Publisher = Str(r, "publisher"), Edition = Str(r, "edition"), Scope = (SourceScope)r.GetInt32(r.GetOrdinal("scope")),
                OwnerSchoolId = Str(r, "owner_school"), OwnerUserId = Str(r, "owner_user"), Authorization = (AuthorizationStatus)r.GetInt32(r.GetOrdinal("authorization")), LicenseNote = Str(r, "license_note"),
                CurriculumEditionId = Str(r, "curriculum_edition_id"),
                SchoolKind = Enum.TryParse<SchoolSourceKind>(Str(r, "school_kind"), out var kind) ? kind : null,
                Audience = (SourceAudience)r.GetInt32(r.GetOrdinal("audience"))
            });
        return list;
    }

    private static string? Str(SqliteDataReader r, string col) { var i = r.GetOrdinal(col); return r.IsDBNull(i) ? null : r.GetString(i); }
    private void Exec(string sql) { using var c = _db.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); }
    private void Run(SqliteTransaction tx, string sql, params (string, object?)[] p)
    {
        using var c = _db.CreateCommand(); c.Transaction = tx; c.CommandText = sql;
        foreach (var (k, v) in p) c.Parameters.AddWithValue(k, v ?? DBNull.Value);
        c.ExecuteNonQuery();
    }
    public void Dispose() { _db.Dispose(); _gate.Dispose(); }
}
