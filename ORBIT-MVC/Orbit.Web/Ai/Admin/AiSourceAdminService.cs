using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Admin;

/// <summary>What the admin fills in when creating or editing a source. Only global scopes are managed here (Curriculum, TeacherOnly).</summary>
public sealed record SourceInput(string Title, string Scope, Guid CurriculumNodeId, string Language, string? Publisher, string? Edition);

public sealed record SourceListRow(AiKnowledgeSource Source, int? ActiveVersion, int PendingVersions, string CurriculumPath);
public sealed record SourceDetails(AiKnowledgeSource Source, string CurriculumPath, IReadOnlyList<AiSourceVersion> Versions,
    IReadOnlyList<AiIngestionJob> Jobs, IReadOnlySet<int> OriginalVersions);

/// <summary>
/// Everything an administrator does with global knowledge sources: create, upload versions, edit details, authorize,
/// reject, revoke and retire. Rules enforced here (and again by database constraints):
///  * only global scopes (Curriculum, TeacherOnly) and only by a platform admin (AccessPolicy.CanManage);
///  * an upload never goes live by itself: it is a PENDING version until an admin approves it with a licence note;
///  * approving makes that version the single active one in one transaction;
///  * every change writes an audit row in the same transaction, and moves the revision counter so search caches refresh.
/// </summary>
public sealed class AiSourceAdminService(OrbitIdentityContext db, AiCurriculumService curriculum, AiUploadStorage storage,
    AiIngestionQueue queue, IOptions<AiIngestionOptions> options)
{
    private static readonly string[] GlobalScopes = ["Curriculum", "TeacherOnly"];
    private static readonly string[] AllowedExtensions = [".pdf", ".txt"];
    private static readonly string[] AllowedLanguages = ["ar", "en"];

    // ---- reading --------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<SourceListRow>> ListAsync(CancellationToken ct)
    {
        var sources = await db.Set<AiKnowledgeSource>().AsNoTracking()
            .Where(x => !x.IsRetired && GlobalScopes.Contains(x.Scope)).OrderBy(x => x.Title).ToListAsync(ct);
        var versions = await db.Set<AiSourceVersion>().AsNoTracking().ToListAsync(ct);
        var paths = await curriculum.ListAsync(ct);
        return sources.Select(source => new SourceListRow(source,
            versions.FirstOrDefault(v => v.SourceId == source.Id && v.IsActive)?.Number,
            versions.Count(v => v.SourceId == source.Id && v.ApprovalStatus == "Pending"),
            paths.FirstOrDefault(p => p.Node.Id == source.CurriculumNodeId)?.PathEn ?? "")).ToList();
    }

    public async Task<SourceDetails?> GetAsync(string sourceId, CancellationToken ct)
    {
        var source = await db.Set<AiKnowledgeSource>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == sourceId && !x.IsRetired && GlobalScopes.Contains(x.Scope), ct);
        if (source is null) return null;
        var versions = await db.Set<AiSourceVersion>().AsNoTracking().Where(x => x.SourceId == sourceId).OrderByDescending(x => x.Number).ToListAsync(ct);
        var jobs = await db.Set<AiIngestionJob>().AsNoTracking().Where(x => x.SourceId == sourceId).OrderByDescending(x => x.CreatedAt).Take(10).ToListAsync(ct);
        var originalVersions = (await db.Set<AiOriginalDocument>().AsNoTracking().Where(x => x.SourceId == sourceId)
            .Select(x => x.VersionNumber).ToListAsync(ct)).ToHashSet();
        var path = (await curriculum.ListAsync(ct)).FirstOrDefault(p => p.Node.Id == source.CurriculumNodeId)?.PathEn ?? "";
        return new SourceDetails(source, path, versions, jobs, originalVersions);
    }

    public Task<List<AiIngestionJob>> RecentJobsAsync(int count, CancellationToken ct) =>
        db.Set<AiIngestionJob>().AsNoTracking().OrderByDescending(x => x.CreatedAt).Take(count).ToListAsync(ct);

    // ---- creating and uploading -----------------------------------------------------------------------------------

    /// <summary>Creates the source (still Unverified, so invisible to users) and queues the first upload for ingestion.</summary>
    public async Task<AiAdminResult> CreateAsync(Guid adminId, SourceInput input, UploadedFile file, CancellationToken ct)
    {
        var problem = await CheckInputAsync(input, ct) ?? CheckFile(file) ?? await CheckCapacityAsync(ct);
        if (problem is not null) return AiAdminResult.Fail(problem);
        var (grade, subject, editionId) = (await curriculum.ResolveIdentityAsync(input.CurriculumNodeId, ct))!.Value;

        var now = DateTimeOffset.UtcNow;
        var source = new AiKnowledgeSource
        {
            // A random id: admins never type ids, and ids are not guessable from titles.
            Id = Guid.NewGuid().ToString("N"), Title = input.Title.Trim(), Subject = subject, GradeLevel = grade,
            Language = input.Language, Publisher = Clean(input.Publisher), Edition = Clean(input.Edition), Scope = input.Scope,
            Authorization = "Unverified", CurriculumNodeId = input.CurriculumNodeId,
            CurriculumEditionId = editionId, CreatedAt = now, UpdatedAt = now
        };
        db.Add(source);
        AiAdminAudit.Record(db, adminId, "SourceCreated", "Source", source.Id, $"{source.Title} ({source.Scope})");
        return await QueueUploadAsync(adminId, source.Id, file, ct);
    }

    /// <summary>Queues a new file for an existing source. It becomes a pending version that needs fresh authorization.</summary>
    public async Task<AiAdminResult> AddVersionAsync(Guid adminId, string sourceId, UploadedFile file, CancellationToken ct)
    {
        var problem = CheckFile(file) ?? await CheckCapacityAsync(ct);
        if (problem is not null) return AiAdminResult.Fail(problem);
        if (await FindManagedAsync(adminId, sourceId, ct) is null) return AiAdminResult.Fail("Error.NotFound");
        AiAdminAudit.Record(db, adminId, "VersionUploaded", "Source", sourceId, file.FileName.Truncate(200));
        return await QueueUploadAsync(adminId, sourceId, file, ct);
    }

    /// <summary>Saves the file, then the job row (plus anything already added to the context) in one SaveChanges, then wakes the worker.</summary>
    private async Task<AiAdminResult> QueueUploadAsync(Guid adminId, string sourceId, UploadedFile file, CancellationToken ct)
    {
        var job = new AiIngestionJob
        {
            Id = Guid.NewGuid(), SourceId = sourceId, FileName = Path.GetFileName(file.FileName).Truncate(260), FileSizeBytes = file.Length,
            Status = "Queued", RequestedByUserId = adminId, CreatedAt = DateTimeOffset.UtcNow
        };
        await storage.SaveAsync(job.Id, file.Content, ct);
        try
        {
            db.Add(job);
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            storage.Delete(job.Id);   // no job row, so nobody would ever clean this file
            throw;
        }
        queue.Enqueue(job.Id);
        return AiAdminResult.Success(sourceId);
    }

    // ---- editing --------------------------------------------------------------------------------------------------

    /// <summary>Changes title, language, publisher, edition and curriculum node. The scope cannot change (see SqlServerKnowledgeStore).</summary>
    public async Task<AiAdminResult> UpdateAsync(Guid adminId, string sourceId, SourceInput input, CancellationToken ct)
    {
        var problem = await CheckInputAsync(input, ct);
        if (problem is not null) return AiAdminResult.Fail(problem);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlServerKnowledgeStore.BumpRevisionAsync(db, ct);
        var source = await FindManagedAsync(adminId, sourceId, ct);
        if (source is null) return AiAdminResult.Fail("Error.NotFound");
        if (source.Scope != input.Scope) return AiAdminResult.Fail("Error.Source.ScopeFixed");
        var (grade, subject, editionId) = (await curriculum.ResolveIdentityAsync(input.CurriculumNodeId, ct))!.Value;
        if (source.CurriculumEditionId != editionId &&
            await db.Set<AiSourceVersion>().AnyAsync(version => version.SourceId == sourceId, ct))
            return AiAdminResult.Fail("Error.Source.CurriculumFixed");
        source.Title = input.Title.Trim();
        source.Subject = subject;
        source.GradeLevel = grade;
        source.Language = input.Language;
        source.Publisher = Clean(input.Publisher);
        source.Edition = Clean(input.Edition);
        source.CurriculumNodeId = input.CurriculumNodeId;
        source.CurriculumEditionId = editionId;
        source.UpdatedAt = DateTimeOffset.UtcNow;
        AiAdminAudit.Record(db, adminId, "SourceEdited", "Source", sourceId, source.Title);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return AiAdminResult.Success();
    }

    // ---- authorization and versions -------------------------------------------------------------------------------

    /// <summary>
    /// The "fresh authorization" step. Marks the version approved, makes it the only active version, and records the
    /// licence note on the source. From this moment the AI may use this text.
    /// </summary>
    public async Task<AiAdminResult> ApproveVersionAsync(Guid adminId, string sourceId, int versionNumber, string? licenseNote, CancellationToken ct)
    {
        var note = Clean(licenseNote);
        if (note is null || note.Length > 1000) return AiAdminResult.Fail("Error.Source.LicenseNote");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlServerKnowledgeStore.BumpRevisionAsync(db, ct);
        var source = await FindManagedAsync(adminId, sourceId, ct);
        var version = await db.Set<AiSourceVersion>().SingleOrDefaultAsync(x => x.SourceId == sourceId && x.Number == versionNumber, ct);
        if (source is null || version is null) return AiAdminResult.Fail("Error.NotFound");
        if (version.ApprovalStatus != "Pending") return AiAdminResult.Fail("Error.Source.NotPending");

        // Only one version may be active: switch the old one off first, then the new one on.
        await db.Set<AiSourceVersion>().Where(x => x.SourceId == sourceId && x.IsActive)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.IsActive, false), ct);
        version.ApprovalStatus = "Approved";
        version.IsActive = true;
        version.ReviewedByUserId = adminId;
        version.ReviewedAt = DateTimeOffset.UtcNow;
        source.Authorization = "Authorized";
        source.LicenseNote = note;
        source.UpdatedAt = DateTimeOffset.UtcNow;
        AiAdminAudit.Record(db, adminId, "VersionApproved", "Source", sourceId, $"v{versionNumber}: {note}");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return AiAdminResult.Success();
    }

    /// <summary>Rejects a pending version. It is kept for audit but can never be served.</summary>
    public async Task<AiAdminResult> RejectVersionAsync(Guid adminId, string sourceId, int versionNumber, string? reason, CancellationToken ct)
    {
        var text = Clean(reason);
        if (text is null || text.Length > 1000) return AiAdminResult.Fail("Error.Source.Reason");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlServerKnowledgeStore.BumpRevisionAsync(db, ct);
        if (await FindManagedAsync(adminId, sourceId, ct) is null) return AiAdminResult.Fail("Error.NotFound");
        var version = await db.Set<AiSourceVersion>().SingleOrDefaultAsync(x => x.SourceId == sourceId && x.Number == versionNumber, ct);
        if (version is null) return AiAdminResult.Fail("Error.NotFound");
        if (version.ApprovalStatus != "Pending") return AiAdminResult.Fail("Error.Source.NotPending");

        version.ApprovalStatus = "Rejected";
        version.ReviewedByUserId = adminId;
        version.ReviewedAt = DateTimeOffset.UtcNow;
        version.ReviewNote = text;
        AiAdminAudit.Record(db, adminId, "VersionRejected", "Source", sourceId, $"v{versionNumber}: {text}");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return AiAdminResult.Success();
    }

    /// <summary>Immediately hides the whole source from AI (for example when a licence is withdrawn). Versions stay stored.</summary>
    public async Task<AiAdminResult> RevokeAuthorizationAsync(Guid adminId, string sourceId, string? reason, CancellationToken ct)
    {
        var text = Clean(reason);
        if (text is null || text.Length > 400) return AiAdminResult.Fail("Error.Source.Reason");
        return await ChangeSourceAsync(adminId, sourceId, "AuthorizationRevoked", text, source => source.Authorization = "Unverified", ct);
    }

    /// <summary>Turns a revoked source back on. It needs a new licence note and an approved active version to serve anything.</summary>
    public async Task<AiAdminResult> RestoreAuthorizationAsync(Guid adminId, string sourceId, string? licenseNote, CancellationToken ct)
    {
        var note = Clean(licenseNote);
        if (note is null || note.Length > 1000) return AiAdminResult.Fail("Error.Source.LicenseNote");
        return await ChangeSourceAsync(adminId, sourceId, "AuthorizationRestored", note, source =>
        {
            source.Authorization = "Authorized";
            source.LicenseNote = note;
        }, ct);
    }

    /// <summary>Retires the source: it disappears from users and from this list. Nothing is deleted.</summary>
    public Task<AiAdminResult> RetireAsync(Guid adminId, string sourceId, CancellationToken ct) =>
        ChangeSourceAsync(adminId, sourceId, "SourceRetired", null, source => source.IsRetired = true, ct);

    /// <summary>The shared shape of the small source-level changes: lock, load, change, audit, save, refresh caches.</summary>
    private async Task<AiAdminResult> ChangeSourceAsync(Guid adminId, string sourceId, string action, string? detail,
        Action<AiKnowledgeSource> change, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlServerKnowledgeStore.BumpRevisionAsync(db, ct);
        var source = await FindManagedAsync(adminId, sourceId, ct);
        if (source is null) return AiAdminResult.Fail("Error.NotFound");
        // Check under the same revision lock as the change. A pending or revoked version may never
        // become readable merely because the source licence was restored.
        if (action == "AuthorizationRestored" && !await db.Set<AiSourceVersion>().AnyAsync(version =>
            version.SourceId == sourceId && version.IsActive && version.ApprovalStatus == "Approved" &&
            version.ReviewedAt != null, ct)) return AiAdminResult.Fail("Error.Source.NotApproved");
        change(source);
        source.UpdatedAt = DateTimeOffset.UtcNow;
        AiAdminAudit.Record(db, adminId, action, "Source", sourceId, detail);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return AiAdminResult.Success();
    }

    // ---- checks ---------------------------------------------------------------------------------------------------

    /// <summary>Loads a tracked, non-retired source the admin may manage; null when missing or not manageable.</summary>
    private async Task<AiKnowledgeSource?> FindManagedAsync(Guid adminId, string sourceId, CancellationToken ct)
    {
        var source = await db.Set<AiKnowledgeSource>().SingleOrDefaultAsync(x => x.Id == sourceId && !x.IsRetired, ct);
        if (source is null || !GlobalScopes.Contains(source.Scope)) return null;
        // The shared permission rule decides, exactly as in the AI engine: global sources belong to platform admins.
        var asEngineSource = new KnowledgeSource { Id = source.Id, Scope = Enum.Parse<SourceScope>(source.Scope) };
        return AccessPolicy.CanManage(AiAdminAccess.PrincipalFor(adminId), asEngineSource) ? source : null;
    }

    private async Task<string?> CheckInputAsync(SourceInput input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Trim().Length > 300) return "Error.Source.Title";
        if (!GlobalScopes.Contains(input.Scope)) return "Error.Source.Scope";
        if (!AllowedLanguages.Contains(input.Language)) return "Error.Source.Language";
        if ((input.Publisher?.Trim().Length ?? 0) > 200 || (input.Edition?.Trim().Length ?? 0) > 100) return "Error.Source.Text";
        return await curriculum.ResolveIdentityAsync(input.CurriculumNodeId, ct) is null ? "Error.Source.Node" : null;
    }

    private string? CheckFile(UploadedFile file)
    {
        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(extension)) return "Error.Upload.Type";
        if (file.Length <= 0 || file.Length > options.Value.MaxFileBytes) return "Error.Upload.Size";
        // A ".pdf" name proves nothing, so look at the first bytes: real PDFs start with "%PDF-".
        if (extension == ".pdf" && !StartsWithPdfMarker(file.Content)) return "Error.Upload.NotPdf";
        return null;
    }

    private static bool StartsWithPdfMarker(Stream content)
    {
        var marker = new byte[5];
        var read = content.Read(marker, 0, marker.Length);
        content.Position = 0;
        return read == 5 && marker.SequenceEqual("%PDF-"u8.ToArray());
    }

    /// <summary>Refuses new uploads while too many are already waiting or running.</summary>
    private async Task<string?> CheckCapacityAsync(CancellationToken ct) =>
        await db.Set<AiIngestionJob>().CountAsync(x => x.Status == "Queued" || x.Status == "Running", ct) >= options.Value.MaxOpenJobs
            ? "Error.Upload.Busy" : null;

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
