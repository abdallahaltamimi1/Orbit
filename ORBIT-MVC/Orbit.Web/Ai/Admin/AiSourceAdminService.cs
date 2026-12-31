using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Admin;

/// <summary>
/// What the person fills in when creating or editing a source.
///  * Platform admin: Scope is Curriculum or TeacherOnly, the curriculum node is required, SchoolKind is empty.
///  * School admin:   Scope is School, SchoolKind is one of the four kinds. A curriculum node is required for
///                    CurriculumResource and EducationalMaterial, and must be empty for Policy and Instruction.
///                    Audience says WHO in the school may use the source (at least one of management, teachers, students);
///                    when it is left out the kind's conservative default is used. It is a separate idea from the kind.
/// </summary>
public sealed record SourceInput(string Title, string Scope, Guid? CurriculumNodeId, string Language, string? Publisher, string? Edition,
    string? SchoolKind = null, SourceAudience? Audience = null, string? Semester = null, string? BookType = null);

public sealed record SourceListRow(AiKnowledgeSource Source, int? ActiveVersion, int PendingVersions, string CurriculumPath, string CurriculumPathAr = "",
    TextbookApproval? Approval = null);
public sealed record SourceDetails(AiKnowledgeSource Source, string CurriculumPath, IReadOnlyList<AiSourceVersion> Versions,
    IReadOnlyList<AiIngestionJob> Jobs, IReadOnlySet<int> OriginalVersions, string CurriculumPathAr = "",
    IReadOnlyList<AiAdminAuditEntry>? Activity = null, TextbookApproval? Approval = null);

/// <summary>A private original file opened for download. The caller must dispose the stream (File() does this).</summary>
public sealed record OriginalDownload(Stream Content, string ContentType, string FileName);

/// <summary>
/// The one workflow for managing knowledge sources, used by BOTH the platform admin pages (global sources) and the school
/// workspace (that school's own sources): create, upload versions, edit, approve, reject, revoke, restore, retire, retry
/// a failed job and download an original. Every method takes the ACTING PRINCIPAL (built on the server from the signed-in
/// account, never from a form), and the rules below are the same for everyone:
///  * tenant isolation lives in ONE place, <see cref="ManagedSources"/>: a platform admin only ever sees global sources,
///    a school admin only ever sees the sources owned by their own school, everybody else sees nothing;
///  * the shared <see cref="AccessPolicy.CanManage"/> rule is applied on top of it (defence in depth);
///  * an upload never goes live by itself: it is a PENDING version until the owner approves it with a note;
///  * approving makes that version the single active one in one transaction;
///  * every change writes an audit row in the same transaction, and moves the revision counter so search caches refresh.
/// </summary>
public sealed partial class AiSourceAdminService(OrbitIdentityContext db, AiCurriculumService curriculum, AiUploadStorage storage,
    AiIngestionQueue queue, IOptions<AiIngestionOptions> options)
{
    private static readonly string[] GlobalScopes = ["Curriculum", "TeacherOnly"];
    private const string SchoolScope = "School";
    private static readonly string[] AllowedExtensions = [".pdf", ".txt"];
    private static readonly string[] AllowedLanguages = ["ar", "en"];

    /// <summary>
    /// Filter values for sources that are not tied to a curriculum item (school policies and instructions). The engine's
    /// subject and grade filters never ask for "General", so these documents are never mixed into a subject lesson.
    /// </summary>
    private const string GeneralCode = "General";

    // ---- who may see and manage what ------------------------------------------------------------------------------

    /// <summary>
    /// THE tenant boundary of the whole workflow. Every read and every change starts from this query, so another school's
    /// source (or a global source, for a school admin) can never be reached: it is simply not in the result.
    /// </summary>
    private IQueryable<AiKnowledgeSource> ManagedSources(AiPrincipal actor)
    {
        var sources = db.Set<AiKnowledgeSource>().Where(x => !x.IsRetired);
        if (actor.Role == AiRole.PlatformAdmin)
            return sources.Where(x => GlobalScopes.Contains(x.Scope));
        if (actor.Role == AiRole.SchoolAdmin && Guid.TryParse(actor.SchoolId, out var schoolId))
            return sources.Where(x => x.Scope == SchoolScope && x.OwnerSchoolId == schoolId);
        return sources.Where(_ => false);   // students, teachers, visitors and school admins without one clear school
    }

    /// <summary>Loads a tracked, non-retired source the actor may manage; null when missing or not manageable.</summary>
    private async Task<AiKnowledgeSource?> FindManagedAsync(AiPrincipal actor, string sourceId, CancellationToken ct)
    {
        var source = await ManagedSources(actor).SingleOrDefaultAsync(x => x.Id == sourceId, ct);
        if (source is null) return null;
        // The shared permission rule decides as well, exactly as in the AI engine.
        var asEngineSource = new KnowledgeSource
        {
            Id = source.Id, Scope = Enum.Parse<SourceScope>(source.Scope), OwnerSchoolId = source.OwnerSchoolId?.ToString()
        };
        return AccessPolicy.CanManage(actor, asEngineSource) ? source : null;
    }

    private static Guid ActorId(AiPrincipal actor) => Guid.Parse(actor.UserId);

    // ---- reading --------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<SourceListRow>> ListAsync(AiPrincipal actor, CancellationToken ct, bool learningMaterial = false)
    {
        var sources = await ManagedSources(actor).AsNoTracking().OrderBy(x => x.Title).ToListAsync(ct);
        // Learning material has its own page (see AiSourceAdminService.Materials.cs), so the Knowledge Base shows its own documents only.
        var materials = await MaterialIdsAsync(actor, ct);
        sources.RemoveAll(source => materials.Contains(source.Id) != learningMaterial);
        var sourceIds = sources.Select(x => x.Id).ToList();
        var versions = await db.Set<AiSourceVersion>().AsNoTracking().Where(v => sourceIds.Contains(v.SourceId)).ToListAsync(ct);
        var paths = await curriculum.ListAsync(ct);
        var approvals = actor.Role == AiRole.PlatformAdmin ? await HostedTextbooks.ReadAsync(db, ct) : null;
        return sources.Select(source =>
        {
            var path = paths.FirstOrDefault(p => p.Node.Id == source.CurriculumNodeId);
            return new SourceListRow(source,
                versions.FirstOrDefault(v => v.SourceId == source.Id && v.IsActive)?.Number,
                versions.Count(v => v.SourceId == source.Id && v.ApprovalStatus == "Pending"),
                path?.PathEn ?? "", path?.PathAr ?? "", approvals?.GetValueOrDefault(source.Id));
        }).ToList();
    }

    public async Task<SourceDetails?> GetAsync(AiPrincipal actor, string sourceId, CancellationToken ct)
    {
        var source = await ManagedSources(actor).AsNoTracking().SingleOrDefaultAsync(x => x.Id == sourceId, ct);
        if (source is null) return null;
        var versions = await db.Set<AiSourceVersion>().AsNoTracking().Where(x => x.SourceId == sourceId).OrderByDescending(x => x.Number).ToListAsync(ct);
        var jobs = await db.Set<AiIngestionJob>().AsNoTracking().Where(x => x.SourceId == sourceId).OrderByDescending(x => x.CreatedAt).Take(10).ToListAsync(ct);
        var originalVersions = (await db.Set<AiOriginalDocument>().AsNoTracking().Where(x => x.SourceId == sourceId)
            .Select(x => x.VersionNumber).ToListAsync(ct)).ToHashSet();
        var activity = await db.Set<AiAdminAuditEntry>().AsNoTracking().Where(x => x.TargetKind == "Source" && x.TargetId == sourceId)
            .OrderByDescending(x => x.At).Take(10).ToListAsync(ct);
        var path = (await curriculum.ListAsync(ct)).FirstOrDefault(p => p.Node.Id == source.CurriculumNodeId);
        return new SourceDetails(source, path?.PathEn ?? "", versions, jobs, originalVersions, path?.PathAr ?? "", activity,
            actor.Role == AiRole.PlatformAdmin ? (await HostedTextbooks.ReadAsync(db, ct)).GetValueOrDefault(sourceId) : null);
    }

    /// <summary>The newest ingestion jobs of the sources this actor manages (never anyone else's).</summary>
    public async Task<List<AiIngestionJob>> RecentJobsAsync(AiPrincipal actor, int count, CancellationToken ct, bool learningMaterial = false)
    {
        var managedIds = ManagedSources(actor).Select(source => source.Id);
        var materials = (await MaterialIdsAsync(actor, ct)).ToList();
        return await db.Set<AiIngestionJob>().AsNoTracking().Where(job => managedIds.Contains(job.SourceId) && materials.Contains(job.SourceId) == learningMaterial)
            .OrderByDescending(x => x.CreatedAt).Take(count).ToListAsync(ct);
    }

    // ---- creating and uploading -----------------------------------------------------------------------------------

    /// <summary>Checks a file before the wizard creates missing curriculum nodes.</summary>
    public async Task<AiAdminResult> CheckUploadAsync(Guid adminId, UploadedFile file, CancellationToken ct)
    {
        var problem = CheckFile(file) ?? await CheckCapacityAsync(Platform(adminId), ct);
        return problem is null ? AiAdminResult.Success() : AiAdminResult.Fail(problem);
    }

    /// <summary>Creates the source (still Unverified, so invisible to users) and queues the first upload for ingestion.</summary>
    public async Task<AiAdminResult> CreateAsync(AiPrincipal actor, SourceInput input, UploadedFile file, CancellationToken ct)
    {
        var problem = await CheckInputAsync(actor, input, ct) ?? CheckFile(file) ?? await CheckCapacityAsync(actor, ct);
        if (problem is not null) return AiAdminResult.Fail(problem);
        var (grade, subject, editionId) = await ResolveClassificationAsync(input.CurriculumNodeId, ct);

        var now = DateTimeOffset.UtcNow;
        var source = new AiKnowledgeSource
        {
            // A random id: people never type ids, and ids are not guessable from titles.
            Id = Guid.NewGuid().ToString("N"), Title = input.Title.Trim(), Subject = subject, GradeLevel = grade,
            Language = input.Language, Publisher = Clean(input.Publisher), Edition = Clean(input.Edition), Scope = input.Scope,
            Semester = Clean(input.Semester), BookType = Clean(input.BookType),
            // The owner comes from the server-side principal, never from the form.
            OwnerSchoolId = input.Scope == SchoolScope ? Guid.Parse(actor.SchoolId!) : null,
            SchoolKind = input.SchoolKind,
            // Global sources have no audience (their scope decides); a school source gets the manager's choice or the kind's default.
            Audience = input.Scope == SchoolScope ? input.Audience ?? DefaultAudience(input.SchoolKind) : SourceAudience.None,
            Authorization = "Unverified", CurriculumNodeId = input.CurriculumNodeId,
            CurriculumEditionId = editionId, CreatedAt = now, UpdatedAt = now
        };
        db.Add(source);
        AiAdminAudit.Record(db, ActorId(actor), "SourceCreated", "Source", source.Id,
            $"{source.Title} ({source.Scope}){(source.Scope == SchoolScope ? ", audience: " + source.Audience : "")}");
        return await QueueUploadAsync(actor, source.Id, file, ct);
    }

    /// <summary>Queues a new file for an existing source. It becomes a pending version that needs fresh authorization.</summary>
    public async Task<AiAdminResult> AddVersionAsync(AiPrincipal actor, string sourceId, UploadedFile file, CancellationToken ct)
    {
        var problem = CheckFile(file) ?? await CheckCapacityAsync(actor, ct);
        if (problem is not null) return AiAdminResult.Fail(problem);
        if (await FindManagedAsync(actor, sourceId, ct) is null) return AiAdminResult.Fail("Error.NotFound");
        AiAdminAudit.Record(db, ActorId(actor), "VersionUploaded", "Source", sourceId, file.FileName.Truncate(200));
        return await QueueUploadAsync(actor, sourceId, file, ct);
    }

    /// <summary>Saves the file, then the job row (plus anything already added to the context) in one SaveChanges, then wakes the worker.</summary>
    private async Task<AiAdminResult> QueueUploadAsync(AiPrincipal actor, string sourceId, UploadedFile file, CancellationToken ct)
    {
        var job = new AiIngestionJob
        {
            Id = Guid.NewGuid(), SourceId = sourceId, FileName = Path.GetFileName(file.FileName).Truncate(260), FileSizeBytes = file.Length,
            Status = "Queued", RequestedByUserId = ActorId(actor), CreatedAt = DateTimeOffset.UtcNow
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

    /// <summary>
    /// Puts a failed job back in the queue. Only jobs that failed for a temporary reason (interrupted, or timed out) and
    /// whose uploaded file is still kept can be retried; a bad file would simply fail again, so it must be re-uploaded.
    /// </summary>
    public async Task<AiAdminResult> RetryJobAsync(AiPrincipal actor, Guid jobId, CancellationToken ct)
    {
        var job = await db.Set<AiIngestionJob>().SingleOrDefaultAsync(x => x.Id == jobId, ct);
        // A job of a source the actor cannot manage looks exactly like a job that does not exist.
        if (job is null || await FindManagedAsync(actor, job.SourceId, ct) is null) return AiAdminResult.Fail("Error.NotFound");
        if (!AiIngestionFailure.CanRetry(job, DateTimeOffset.UtcNow)) return AiAdminResult.Fail("Error.Ingestion.NotRetryable");
        if (!storage.Exists(job.Id)) return AiAdminResult.Fail("Error.Ingestion.FileMissing");
        var busy = await CheckCapacityAsync(actor, ct);
        if (busy is not null) return AiAdminResult.Fail(busy);

        job.Status = "Queued";
        job.ErrorMessage = null;
        job.Warnings = null;
        job.StartedAt = null;
        job.FinishedAt = null;
        AiAdminAudit.Record(db, ActorId(actor), "IngestionRetried", "Source", job.SourceId, job.FileName.Truncate(200));
        await db.SaveChangesAsync(ct);
        queue.Enqueue(job.Id);
        return AiAdminResult.Success(job.SourceId);
    }

    // ---- editing --------------------------------------------------------------------------------------------------

    /// <summary>
    /// Changes title, language, publisher, edition and curriculum node. The scope and (for school sources) the
    /// classification cannot change: both decide who may read the text, and widening that needs a new source.
    /// </summary>
    public async Task<AiAdminResult> UpdateAsync(AiPrincipal actor, string sourceId, SourceInput input, CancellationToken ct)
    {
        var problem = await CheckInputAsync(actor, input, ct);
        if (problem is not null) return AiAdminResult.Fail(problem);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlServerKnowledgeStore.BumpRevisionAsync(db, ct);
        var source = await FindManagedAsync(actor, sourceId, ct);
        // The place of a material (subject, grade, year, classes) is changed by UpdateMaterialAsync only.
        if (source is null || (await MaterialIdsAsync(actor, ct)).Contains(sourceId)) return AiAdminResult.Fail("Error.NotFound");
        if (source.Scope != input.Scope) return AiAdminResult.Fail("Error.Source.ScopeFixed");
        if (source.SchoolKind != input.SchoolKind) return AiAdminResult.Fail("Error.Source.KindFixed");
        var (grade, subject, editionId) = await ResolveClassificationAsync(input.CurriculumNodeId, ct);
        if (source.CurriculumEditionId != editionId &&
            await db.Set<AiSourceVersion>().AnyAsync(version => version.SourceId == sourceId, ct))
            return AiAdminResult.Fail("Error.Source.CurriculumFixed");
        source.Title = input.Title.Trim();
        source.Subject = subject;
        source.GradeLevel = grade;
        source.Language = input.Language;
        source.Publisher = Clean(input.Publisher);
        source.Edition = Clean(input.Edition);
        // Older edit forms do not provide textbook metadata; keep the stored values in that case.
        if (input.Semester is not null) source.Semester = Clean(input.Semester);
        if (input.BookType is not null) source.BookType = Clean(input.BookType);
        source.CurriculumNodeId = input.CurriculumNodeId;
        source.CurriculumEditionId = editionId;
        source.UpdatedAt = DateTimeOffset.UtcNow;
        AiAdminAudit.Record(db, ActorId(actor), "SourceEdited", "Source", sourceId, source.Title);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return AiAdminResult.Success();
    }

    /// <summary>
    /// Changes WHO in the school may use a school source. Only the school's own manager can do it (the same "managed sources"
    /// rule as every other change). It is saved together with its audit row and a revision bump in one transaction, so the very
    /// next AI request of every person already sees the new audience; nothing is cached.
    /// </summary>
    public async Task<AiAdminResult> ChangeAudienceAsync(AiPrincipal actor, string sourceId, SourceAudience audience, CancellationToken ct)
    {
        if (!SourceAudienceDefaults.IsValid(audience)) return AiAdminResult.Fail("Error.Source.Audience");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlServerKnowledgeStore.BumpRevisionAsync(db, ct);
        var source = await FindManagedAsync(actor, sourceId, ct);
        if (source is null || source.Scope != SchoolScope) return AiAdminResult.Fail("Error.NotFound");
        if (source.Audience == audience) return AiAdminResult.Success();   // nothing to change, nothing to audit
        var before = source.Audience;
        source.Audience = audience;
        source.UpdatedAt = DateTimeOffset.UtcNow;
        AiAdminAudit.Record(db, ActorId(actor), "AudienceChanged", "Source", sourceId, $"{before} -> {audience}");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return AiAdminResult.Success();
    }

    private static SourceAudience DefaultAudience(string? kind) =>
        SourceAudienceDefaults.For(Enum.TryParse<SchoolSourceKind>(kind, out var parsed) ? parsed : null);

    // ---- authorization and versions -------------------------------------------------------------------------------

    /// <summary>
    /// The "fresh authorization" step. Marks the version approved, makes it the only active version, and records the
    /// licence note on the source. From this moment the AI may use this text.
    /// This is the only approval in ORBIT: for a curriculum textbook the licence basis also decides whether the hosted model may read it
    /// (<see cref="HostedTextbooks"/>). An approved textbook can be approved again to correct its licence or its basis.
    /// </summary>
    /// <param name="basis">One of <see cref="HostedTextbooks.Bases"/>. Without it the textbook stays inside ORBIT. Ignored for every other kind of source.</param>
    public async Task<AiAdminResult> ApproveVersionAsync(AiPrincipal actor, string sourceId, int versionNumber, string? licenseNote, CancellationToken ct, string? basis = null)
    {
        var note = Clean(licenseNote);
        if (note is null || note.Length > 1000) return AiAdminResult.Fail("Error.Source.LicenseNote");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlServerKnowledgeStore.BumpRevisionAsync(db, ct);
        var source = await FindManagedAsync(actor, sourceId, ct);
        var version = await db.Set<AiSourceVersion>().SingleOrDefaultAsync(x => x.SourceId == sourceId && x.Number == versionNumber, ct);
        if (source is null || version is null) return AiAdminResult.Fail("Error.NotFound");
        // School documents and teacher-only material have no basis to choose: they are never sent outside.
        if (actor.Role != AiRole.PlatformAdmin || source.Scope != "Curriculum") basis = null;
        else if (basis is not null && !HostedTextbooks.Bases.Contains(basis)) return AiAdminResult.Fail("Error.Source.Basis");
        var again = basis is not null && version is { ApprovalStatus: "Approved", IsActive: true };
        if (version.ApprovalStatus != "Pending" && !again) return AiAdminResult.Fail("Error.Source.NotPending");

        // Only one version may be active: switch the old one off first, then the new one on.
        await db.Set<AiSourceVersion>().Where(x => x.SourceId == sourceId && x.IsActive && x.Number != versionNumber)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.IsActive, false), ct);
        version.ApprovalStatus = "Approved";
        version.IsActive = true;
        version.ReviewedByUserId = ActorId(actor);
        version.ReviewedAt = DateTimeOffset.UtcNow;
        source.Authorization = "Authorized";
        source.LicenseNote = note;
        source.UpdatedAt = DateTimeOffset.UtcNow;
        AiAdminAudit.Record(db, ActorId(actor), "VersionApproved", "Source", sourceId, HostedTextbooks.Describe(versionNumber, basis, note));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return AiAdminResult.Success();
    }

    /// <summary>Rejects a pending version. It is kept for audit but can never be served.</summary>
    public async Task<AiAdminResult> RejectVersionAsync(AiPrincipal actor, string sourceId, int versionNumber, string? reason, CancellationToken ct)
    {
        var text = Clean(reason);
        if (text is null || text.Length > 1000) return AiAdminResult.Fail("Error.Source.Reason");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlServerKnowledgeStore.BumpRevisionAsync(db, ct);
        if (await FindManagedAsync(actor, sourceId, ct) is null) return AiAdminResult.Fail("Error.NotFound");
        var version = await db.Set<AiSourceVersion>().SingleOrDefaultAsync(x => x.SourceId == sourceId && x.Number == versionNumber, ct);
        if (version is null) return AiAdminResult.Fail("Error.NotFound");
        if (version.ApprovalStatus != "Pending") return AiAdminResult.Fail("Error.Source.NotPending");

        version.ApprovalStatus = "Rejected";
        version.ReviewedByUserId = ActorId(actor);
        version.ReviewedAt = DateTimeOffset.UtcNow;
        version.ReviewNote = text;
        AiAdminAudit.Record(db, ActorId(actor), "VersionRejected", "Source", sourceId, $"v{versionNumber}: {text}");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return AiAdminResult.Success();
    }

    /// <summary>Immediately hides the whole source from AI (for example when a licence is withdrawn). Versions stay stored.</summary>
    public async Task<AiAdminResult> RevokeAuthorizationAsync(AiPrincipal actor, string sourceId, string? reason, CancellationToken ct)
    {
        var text = Clean(reason);
        if (text is null || text.Length > 400) return AiAdminResult.Fail("Error.Source.Reason");
        return await ChangeSourceAsync(actor, sourceId, "AuthorizationRevoked", text, source => source.Authorization = "Unverified", ct);
    }

    /// <summary>Turns a revoked source back on. It needs a new licence note and an approved active version to serve anything.</summary>
    public async Task<AiAdminResult> RestoreAuthorizationAsync(AiPrincipal actor, string sourceId, string? licenseNote, CancellationToken ct)
    {
        var note = Clean(licenseNote);
        if (note is null || note.Length > 1000) return AiAdminResult.Fail("Error.Source.LicenseNote");
        return await ChangeSourceAsync(actor, sourceId, "AuthorizationRestored", note, source =>
        {
            source.Authorization = "Authorized";
            source.LicenseNote = note;
        }, ct);
    }

    /// <summary>Retires the source: it disappears from users and from this list. Nothing is deleted.</summary>
    public Task<AiAdminResult> RetireAsync(AiPrincipal actor, string sourceId, CancellationToken ct) =>
        ChangeSourceAsync(actor, sourceId, "SourceRetired", null, source => source.IsRetired = true, ct);

    /// <summary>The shared shape of the small source-level changes: lock, load, change, audit, save, refresh caches.</summary>
    private async Task<AiAdminResult> ChangeSourceAsync(AiPrincipal actor, string sourceId, string action, string? detail,
        Action<AiKnowledgeSource> change, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlServerKnowledgeStore.BumpRevisionAsync(db, ct);
        var source = await FindManagedAsync(actor, sourceId, ct);
        if (source is null) return AiAdminResult.Fail("Error.NotFound");
        // Check under the same revision lock as the change. A pending or revoked version may never
        // become readable merely because the source licence was restored.
        if (action == "AuthorizationRestored" && !await db.Set<AiSourceVersion>().AnyAsync(version =>
            version.SourceId == sourceId && version.IsActive && version.ApprovalStatus == "Approved" &&
            version.ReviewedAt != null, ct)) return AiAdminResult.Fail("Error.Source.NotApproved");
        change(source);
        source.UpdatedAt = DateTimeOffset.UtcNow;
        AiAdminAudit.Record(db, ActorId(actor), action, "Source", sourceId, detail);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return AiAdminResult.Success();
    }

    // ---- downloading originals ------------------------------------------------------------------------------------

    /// <summary>
    /// Opens the retained original of one version, but only for a source the actor manages. The file name on disk comes
    /// from the database id, never from the request, so a crafted URL cannot reach any other file.
    /// </summary>
    public async Task<OriginalDownload?> OpenOriginalAsync(AiPrincipal actor, string sourceId, int versionNumber, CancellationToken ct)
    {
        if (!await ManagedSources(actor).AnyAsync(x => x.Id == sourceId, ct)) return null;
        var original = await db.Set<AiOriginalDocument>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.SourceId == sourceId && x.VersionNumber == versionNumber, ct);
        if (original is null) return null;
        try
        {
            return new OriginalDownload(storage.OpenOriginal(original.Id),
                original.FileExtension == ".pdf" ? "application/pdf" : "text/plain",
                $"orbit-source-{versionNumber}{original.FileExtension}");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    // ---- checks ---------------------------------------------------------------------------------------------------

    /// <summary>Title, language and length rules are shared; the scope rules differ for platform and school admins.</summary>
    private async Task<string?> CheckInputAsync(AiPrincipal actor, SourceInput input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Trim().Length > 300) return "Error.Source.Title";
        if (!AllowedLanguages.Contains(input.Language)) return "Error.Source.Language";
        if ((input.Publisher?.Trim().Length ?? 0) > 200 || (input.Edition?.Trim().Length ?? 0) > 100) return "Error.Source.Text";
        if (!string.IsNullOrEmpty(input.Semester) && input.Semester is not ("First" or "Second" or "FullYear")) return "Error.Source.Text";
        if (!string.IsNullOrEmpty(input.BookType) && input.BookType is not ("StudentBook" or "Workbook" or "TeacherGuide")) return "Error.Source.Text";
        return actor.Role switch
        {
            AiRole.PlatformAdmin => await CheckGlobalInputAsync(input, ct),
            AiRole.SchoolAdmin => await CheckSchoolInputAsync(actor, input, ct),
            _ => "Error.NotFound"
        };
    }

    private async Task<string?> CheckGlobalInputAsync(SourceInput input, CancellationToken ct)
    {
        if (!GlobalScopes.Contains(input.Scope)) return "Error.Source.Scope";
        if (input.SchoolKind is not null) return "Error.Source.Kind";
        if (input.Audience is not null) return "Error.Source.Audience";   // global sources are governed by their scope
        return await IsUsableNodeAsync(input.CurriculumNodeId, ct) ? null : "Error.Source.Node";
    }

    private async Task<string?> CheckSchoolInputAsync(AiPrincipal actor, SourceInput input, CancellationToken ct)
    {
        if (input.Scope != SchoolScope) return "Error.Source.Scope";
        // A school admin with no single, clear school cannot own sources (fail closed for several schools).
        if (!Guid.TryParse(actor.SchoolId, out _)) return "Error.School.NoSchool";
        // Compare with the known names: Enum.TryParse would also accept numbers such as "7".
        if (input.SchoolKind is null || !Enum.GetNames<SchoolSourceKind>().Contains(input.SchoolKind)) return "Error.Source.Kind";

        // Learning material belongs somewhere in the curriculum; school rules and instructions belong nowhere in it.
        // This depends on the classification only; who may read the source is the separate audience below.
        if (input.Audience is { } audience && !SourceAudienceDefaults.IsValid(audience)) return "Error.Source.Audience";
        var needsCurriculum = AccessPolicy.BelongsToCurriculum(Enum.Parse<SchoolSourceKind>(input.SchoolKind));
        if (!needsCurriculum) return input.CurriculumNodeId is null ? null : "Error.Source.NodeNotAllowed";
        return await IsUsableNodeAsync(input.CurriculumNodeId, ct) ? null : "Error.Source.Node";
    }

    private async Task<bool> IsUsableNodeAsync(Guid? nodeId, CancellationToken ct) =>
        nodeId is not null && await curriculum.ResolveIdentityAsync(nodeId.Value, ct) is not null;

    /// <summary>
    /// Grade code, subject code and edition id for a source. A curriculum node supplies them (edition included, so two
    /// editions never mix). Without a node (school policies) the "General" values are used and there is no edition.
    /// </summary>
    private async Task<(string Grade, string Subject, Guid? EditionId)> ResolveClassificationAsync(Guid? nodeId, CancellationToken ct)
    {
        if (nodeId is null) return (GeneralCode, GeneralCode, null);
        var (grade, subject, editionId) = (await curriculum.ResolveIdentityAsync(nodeId.Value, ct))!.Value;
        return (grade, subject, editionId);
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

    /// <summary>
    /// Refuses new uploads while too many are already waiting or running: first for the whole server, then (for a school)
    /// for that school alone, so one busy school cannot use up every slot and block the others.
    /// </summary>
    private async Task<string?> CheckCapacityAsync(AiPrincipal actor, CancellationToken ct)
    {
        var open = db.Set<AiIngestionJob>().Where(x => x.Status == "Queued" || x.Status == "Running");
        if (await open.CountAsync(ct) >= options.Value.MaxOpenJobs) return "Error.Upload.Busy";
        if (actor.Role == AiRole.SchoolAdmin && Guid.TryParse(actor.SchoolId, out var schoolId))
        {
            var schoolOpen = await open.CountAsync(job => db.Set<AiKnowledgeSource>()
                .Any(source => source.Id == job.SourceId && source.OwnerSchoolId == schoolId), ct);
            if (schoolOpen >= options.Value.MaxOpenJobsPerSchool) return "Error.Upload.SchoolBusy";
        }
        return null;
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    // ---- platform-admin convenience overloads -----------------------------------------------------------------------
    // The Admin pages authenticate the admin themselves (AdminAiControllerBase), so they pass only an id. These overloads
    // turn it into the engine-side principal and call the actor-based methods above, so there is still only one workflow.

    private static AiPrincipal Platform(Guid adminId) => AiAdminAccess.PrincipalFor(adminId);

    public Task<IReadOnlyList<SourceListRow>> ListAsync(CancellationToken ct) => ListAsync(Platform(Guid.Empty), ct);
    public Task<SourceDetails?> GetAsync(string sourceId, CancellationToken ct) => GetAsync(Platform(Guid.Empty), sourceId, ct);
    public Task<List<AiIngestionJob>> RecentJobsAsync(int count, CancellationToken ct) => RecentJobsAsync(Platform(Guid.Empty), count, ct);
    public Task<AiAdminResult> CreateAsync(Guid adminId, SourceInput input, UploadedFile file, CancellationToken ct) => CreateAsync(Platform(adminId), input, file, ct);
    public Task<AiAdminResult> AddVersionAsync(Guid adminId, string sourceId, UploadedFile file, CancellationToken ct) => AddVersionAsync(Platform(adminId), sourceId, file, ct);
    public Task<AiAdminResult> UpdateAsync(Guid adminId, string sourceId, SourceInput input, CancellationToken ct) => UpdateAsync(Platform(adminId), sourceId, input, ct);
    public Task<AiAdminResult> ApproveVersionAsync(Guid adminId, string sourceId, int versionNumber, string? licenseNote, CancellationToken ct, string? basis = null) => ApproveVersionAsync(Platform(adminId), sourceId, versionNumber, licenseNote, ct, basis);
    public Task<AiAdminResult> RejectVersionAsync(Guid adminId, string sourceId, int versionNumber, string? reason, CancellationToken ct) => RejectVersionAsync(Platform(adminId), sourceId, versionNumber, reason, ct);
    public Task<AiAdminResult> RevokeAuthorizationAsync(Guid adminId, string sourceId, string? reason, CancellationToken ct) => RevokeAuthorizationAsync(Platform(adminId), sourceId, reason, ct);
    public Task<AiAdminResult> RestoreAuthorizationAsync(Guid adminId, string sourceId, string? licenseNote, CancellationToken ct) => RestoreAuthorizationAsync(Platform(adminId), sourceId, licenseNote, ct);
    public Task<AiAdminResult> RetireAsync(Guid adminId, string sourceId, CancellationToken ct) => RetireAsync(Platform(adminId), sourceId, ct);
    public Task<OriginalDownload?> OpenOriginalAsync(string sourceId, int versionNumber, CancellationToken ct) => OpenOriginalAsync(Platform(Guid.Empty), sourceId, versionNumber, ct);
}
