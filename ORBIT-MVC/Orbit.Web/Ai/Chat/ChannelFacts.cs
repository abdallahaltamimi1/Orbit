using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Records;
using Orbit.Web.Data;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Ai.Chat;

/// <summary>
/// Which class channels have a published assignment. A teacher sees the own channels (<see cref="SchoolChannelAccess.TeacherChannels"/>), a manager the channels of the
/// school the server resolved. Only active channels of an active year count. Independent channels have no assignments in ORBIT, so they are not part of it.
/// </summary>
public sealed class ChannelFacts(OrbitIdentityContext db, SchoolAccess schools, SchoolChannelAccess channels)
{
    private const int MaxNames = 4;
    private sealed record Row(Guid Id, string Name, int Published, int Drafts);

    /// <returns>Null when the person has no such channels to read.</returns>
    public async Task<PlatformAnswer?> AssignmentsAsync(AiPrincipal who, Guid userId, string? show, string? search, ChatLink? page, CancellationToken ct)
    {
        var active = db.Set<EducationalChannel>().AsNoTracking().Where(c => c.Kind == "School" && c.Status == "Active" && db.Set<AcademicYear>().Any(y => y.Id == c.AcademicYearId && y.Status == "Active"));
        if (who.Role == AiRole.Teacher) { var own = channels.TeacherChannels(userId); active = active.Where(c => own.Contains(c.Id)); }
        else if (who.Role == AiRole.SchoolAdmin && Guid.TryParse(who.SchoolId, out var school) && await schools.IsManagerAsync(school, userId, ct)) active = active.Where(c => c.SchoolId == school);
        else return null;
        var arabic = Say("ar", "en") == "ar";
        var rows = (await active.Select(c => new
        {
            c.Id, c.NameAr, c.NameEn,
            Published = db.Set<EducationalAssignment>().Count(a => a.ChannelId == c.Id && a.Status != "Draft"),
            Drafts = db.Set<EducationalAssignment>().Count(a => a.ChannelId == c.Id && a.Status == "Draft")
        }).ToListAsync(ct)).Select(c => new Row(c.Id, arabic && !string.IsNullOrWhiteSpace(c.NameAr) ? c.NameAr : c.NameEn, c.Published, c.Drafts)).OrderBy(c => c.Name, StringComparer.CurrentCulture).ToList();

        IReadOnlyList<ChatLink> pages = page is null ? [] : [page];
        var teacher = who.Role == AiRole.Teacher;
        if (rows.Count == 0) return new(teacher ? Say("لا توجد لديك قنوات صفية نشطة.", "You have no active class channels.") : Say("لا توجد قنوات صفية نشطة في المدرسة.", "The school has no active class channels."), pages);

        if (search is not null)
        {
            var (match, several) = RecordArgs.Resolve(search, rows, r => r.Name);
            if (match is null && several.Count == 0) return new(Say("لم أجد قناة بهذا الاسم ضمن قنواتك.", "I could not find a channel with that name among yours."), pages);
            rows = match is null ? [.. several] : [match];
        }
        if (rows.Count == 1)
        {
            var one = rows[0];
            var drafts = one.Drafts > 0 ? Say($"\nمسودات لم تُنشر: {one.Drafts}.", $"\nDrafts not published: {one.Drafts}.") : "";
            return new((one.Published == 0 ? Say($"لا يوجد واجب منشور في «{one.Name}».", $"There is no published assignment in \"{one.Name}\".")
                : Say($"الواجبات المنشورة في «{one.Name}»: {one.Published}.", $"Published assignments in \"{one.Name}\": {one.Published}.")) + drafts, [LinkTo(one)]);
        }

        var (with, without) = (rows.Where(r => r.Published > 0).ToList(), rows.Where(r => r.Published == 0).ToList());
        var lines = new List<string>
        {
            without.Count == 0 ? Say($"يوجد واجب منشور في كل القنوات الصفية ({rows.Count}).", $"Every class channel has a published assignment ({rows.Count} of {rows.Count}).")
                : with.Count == 0 ? Say($"لا يوجد واجب منشور في أي من القنوات الصفية ({rows.Count}).", $"None of the {rows.Count} class channels has a published assignment.")
                : Say($"يوجد واجب منشور في {with.Count} من {rows.Count} قنوات صفية، وليس فيها كلها.", $"{with.Count} of {rows.Count} class channels have a published assignment, so not all of them.")
        };
        if (show == "with" && with.Count > 0) lines.Add(Say("فيها واجب: ", "With an assignment: ") + Names(with, r => $"{r.Name} ({r.Published})"));
        else if (without.Count > 0 && with.Count > 0) lines.Add(Say("بلا واجب منشور: ", "Without one: ") + Names(without, r => r.Name));
        if (without.Count(r => r.Drafts > 0) is > 0 and var waiting) lines.Add(Say($"قنوات بلا واجب منشور وفيها مسودة: {waiting}.", $"Channels without one that have a draft: {waiting}."));
        var named = show == "with" ? with : without;
        return new(string.Join('\n', lines), [.. named.Take(2).Select(LinkTo), .. pages]);
    }

    private static ChatLink LinkTo(Row channel) => new(channel.Name, $"/school-channels/{channel.Id}/assignments");

    private static string Names(IReadOnlyList<Row> rows, Func<Row, string> name) => string.Join(Say("، ", ", "), rows.Take(MaxNames).Select(name))
        + (rows.Count > MaxNames ? Say($"، و{rows.Count - MaxNames} غيرها", $", and {rows.Count - MaxNames} more") : "") + ".";
}
