using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Commercial;

/// <summary>
/// Reads purchased extensions and lists currently purchasable storage packages.
/// Historical capacity purchases remain available to billing and refund records.
/// </summary>
public sealed class CommercialExtensionService(OrbitIdentityContext db)
{
    public async Task<int> ExtraCapacityAsync(string ownerKind, Guid ownerId, string kind, CancellationToken ct) =>
        await (from purchased in db.Set<CommercialPurchasedExtension>().AsNoTracking()
               join def in db.Set<CommercialExtensionPackageDef>().AsNoTracking() on purchased.PackageDefId equals def.Id
               where purchased.OwnerKind == ownerKind && purchased.OwnerId == ownerId &&
                     purchased.CancelledAt == null && def.Kind == kind
               select purchased.QuantityPurchased * def.Quantity).SumAsync(ct);

    public async Task<IReadOnlyList<CommercialExtensionPackageDef>> AvailablePackagesAsync(string ownerKind, CancellationToken ct) =>
        await db.Set<CommercialExtensionPackageDef>().AsNoTracking()
            .Where(x => x.IsActive && x.Kind == "Storage" &&
                x.MonthlyPriceCents > 0 && x.AnnualPriceCents > 0 &&
                (long)x.MonthlyPriceCents * 10 == x.AnnualPriceCents &&
                (x.AppliesToOwnerKind == "Any" || x.AppliesToOwnerKind == ownerKind))
            .OrderBy(x => x.Kind).ToListAsync(ct);

    public async Task<IReadOnlyList<(CommercialPurchasedExtension Purchase, CommercialExtensionPackageDef Package)>>
        ActivePurchasesAsync(string ownerKind, Guid ownerId, CancellationToken ct) =>
        await (from purchased in db.Set<CommercialPurchasedExtension>().AsNoTracking()
               join def in db.Set<CommercialExtensionPackageDef>().AsNoTracking() on purchased.PackageDefId equals def.Id
               where purchased.OwnerKind == ownerKind && purchased.OwnerId == ownerId && purchased.CancelledAt == null
               select new ValueTuple<CommercialPurchasedExtension, CommercialExtensionPackageDef>(purchased, def))
            .ToListAsync(ct);

    /// <summary>Server-side price for N units of a package def, by billing interval. Never trust a client-sent price.</summary>
    public static int PriceCents(CommercialExtensionPackageDef def, int unitsPurchased, string billingInterval) =>
        unitsPurchased * (billingInterval == "Annual" ? def.AnnualPriceCents : def.MonthlyPriceCents);

    /// <summary>Real bytes actually stored for this owner, summed from ORBIT's existing file-storage tables -
    /// not an estimate, not a counter maintained on the side (which could drift from reality), but the same
    /// content a later DELETE would actually remove. TeacherCvs/SubmissionAttachments/ChannelPostFiles are the
    /// only tables in ORBIT today where a Teacher/Student/School-owned file's bytes are durably stored; the AI
    /// engine's own ingested originals (ai.IngestionJobs) are platform knowledge-base content, never a
    /// Teacher/School/Student's own file, so they are deliberately excluded from this owner-quota calculation.</summary>
    public async Task<long> UsedStorageBytesAsync(string ownerKind, Guid ownerId, CancellationToken ct)
    {
        switch (ownerKind)
        {
            case "Teacher":
            {
                var cv = await (from record in db.Set<TeacherRecord>().AsNoTracking()
                                 join file in db.Set<TeacherCv>().AsNoTracking() on record.Id equals file.TeacherId
                                 where record.UserId == ownerId
                                 select (long?)file.Size).SumAsync(ct) ?? 0;
                // Only the teacher's own Independent channels - a post the same teacher writes into a School
                // channel is billed to that School's quota instead (see the "School" case), never both, since
                // ChannelWorkspaceController.CreatePost resolves exactly one storage owner per post the same way.
                var posts = await (from channel in db.Set<EducationalChannel>().AsNoTracking()
                                    join post in db.Set<ChannelPost>().AsNoTracking() on channel.Id equals post.ChannelId
                                    join file in db.Set<ChannelPostFile>().AsNoTracking() on post.Id equals file.PostId
                                    where channel.Kind == "Independent" && channel.OwnerUserId == ownerId
                                    select (long?)file.Size).SumAsync(ct) ?? 0;
                // Videos belong to the teacher who uploads them, whichever channels they are shown in.
                var videos = 0L;
                if (await ClassroomAvailability.IsReadyAsync(db, ct))
                {
                    var own = db.Set<EducationalVideo>().AsNoTracking().Where(video => video.OwnerUserId == ownerId && video.Status != "Removed");
                    videos = (await own.SumAsync(video => (long?)video.Size, ct) ?? 0) +
                        (await db.Set<EducationalVideoFile>().AsNoTracking().Where(file => own.Any(video => video.Id == file.VideoId)).SumAsync(file => (long?)file.Size, ct) ?? 0);
                }
                return cv + posts + videos;
            }
            case "Student":
            {
                return await (from record in db.Set<StudentRecord>().AsNoTracking()
                               join file in db.Set<SubmissionAttachment>().AsNoTracking() on record.Id equals file.StudentId
                               where record.UserId == ownerId
                               select (long?)file.Size).SumAsync(ct) ?? 0;
            }
            case "School":
            {
                return await (from channel in db.Set<EducationalChannel>().AsNoTracking()
                               join post in db.Set<ChannelPost>().AsNoTracking() on channel.Id equals post.ChannelId
                               join file in db.Set<ChannelPostFile>().AsNoTracking() on post.Id equals file.PostId
                               where channel.Kind == "School" && channel.SchoolId == ownerId
                               select (long?)file.Size).SumAsync(ct) ?? 0;
            }
            default: return 0;
        }
    }
}
