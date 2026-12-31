using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Models;

/// <summary>
/// The compact header that every page of a channel shows (Views/Shared/Channel/_ChannelHead.cshtml): the name, the subject, the classes, the year,
/// the teacher, the tabs, and the settings dialog. The page that asks for it has already checked that the reader may open the channel.
/// </summary>
public sealed record ChannelHeader(EducationalChannel Channel, string Teacher)
{
    public string? School { get; init; }
    public string? Year { get; init; }
    public string? Subject { get; init; }
    /// <summary>The classes of a school channel, as "grade · section". Empty for an independent channel.</summary>
    public IReadOnlyList<string> Sections { get; init; } = [];
    /// <summary>Assignments have their own page, which school managers do not use.</summary>
    public bool HasAssignments { get; init; }
    public bool HasPlans { get; init; }
    /// <summary>The teacher who owns the channel changes its name and description.</summary>
    public bool CanEdit { get; init; }
    /// <summary>The teachers to whom a school manager may transfer the channel. Empty for everybody else.</summary>
    public IReadOnlyList<SchoolChannelAccess.TransferCandidateRow> TransferTo { get; init; } = [];
    /// <summary>How many students the channel has. A number only, never their names.</summary>
    public int Members { get; init; }
    public bool CanOpenSettings => CanEdit || TransferTo.Count > 0;

    public string Name => OrbitCulture.Code == "ar" ? Channel.NameAr ?? Channel.NameEn : Channel.NameEn;
    public string? Description => OrbitCulture.Code == "ar" ? Channel.DescriptionAr ?? Channel.DescriptionEn : Channel.DescriptionEn ?? Channel.DescriptionAr;

    public static async Task<ChannelHeader> ReadAsync(OrbitIdentityContext db, SchoolChannelAccess access, EducationalChannel channel,
        ClaimsPrincipal user, Guid actorId, CancellationToken ct)
    {
        var arabic = OrbitCulture.Code == "ar";
        var teacher = await db.Users.AsNoTracking().Where(x => x.Id == channel.OwnerUserId).Select(x => x.DisplayName).SingleOrDefaultAsync(ct) ?? "";
        if (channel.Kind != "School")
        {
            var entry = await db.Set<SubjectCatalogEntry>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == channel.StandaloneSubjectId, ct);
            return new(channel, teacher)
            {
                Members = await db.Set<ChannelMembership>().CountAsync(x => x.ChannelId == channel.Id && x.Status == "Active" && x.LeftAt == null, ct),
                Subject = entry is null ? null : arabic ? entry.NameAr ?? entry.NameEn : entry.NameEn
            };
        }

        var year = await db.Set<AcademicYear>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == channel.AcademicYearId, ct);
        var isStudent = user.IsInRole("Student") && !user.IsInRole("Teacher") && !user.IsInRole("School");
        // A student sees the own class only. Which other classes share the channel stays with its teachers and managers.
        var own = isStudent ? await access.StudentChannelSections(actorId, DateTime.UtcNow, channel.Id).Select(x => x.SectionId).ToListAsync(ct) : [];
        // The server checks both rules again when the form of the dialog arrives (SchoolChannelsController.Manage).
        var writable = channel.Status == "Active" && year?.Status == "Active";
        return new(channel, teacher)
        {
            School = await db.Set<School>().AsNoTracking().Where(x => x.Id == channel.SchoolId).Select(x => x.Name).SingleOrDefaultAsync(ct),
            Year = year?.Name,
            // Members of a school channel are the enrolled students of the classes it is for.
            Members = await access.StudentChannelSections(null, DateTime.UtcNow, channel.Id).Select(x => x.UserId).Distinct().CountAsync(ct),
            Subject = await db.Set<SchoolSubject>().AsNoTracking().Where(x => x.Id == channel.SubjectId)
                .Select(x => arabic ? x.NameAr ?? x.Name : x.NameEn ?? x.Name).SingleOrDefaultAsync(ct),
            Sections = await (from target in db.Set<ChannelSection>()
                              join section in db.Set<Section>() on target.SectionId equals section.Id
                              join grade in db.Set<Grade>() on section.GradeId equals grade.Id
                              where target.ChannelId == channel.Id && (!isStudent || own.Contains(section.Id))
                              orderby grade.NumericLevel, grade.Name, section.Name
                              select grade.Name + " · " + section.Name).ToListAsync(ct),
            HasAssignments = !user.IsInRole("School"),
            HasPlans = isStudent,
            CanEdit = writable && user.IsInRole("Teacher") && channel.OwnerUserId == actorId,
            TransferTo = writable && user.IsInRole("School") ? await access.TransferCandidates(channel.Id, ct) : [],
        };
    }
}
