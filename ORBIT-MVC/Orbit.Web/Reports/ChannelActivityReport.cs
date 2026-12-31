using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Reports;

/// <summary>The former monitoring channel totals, available only in the school's reporting scope.</summary>
public sealed class ChannelActivityReport(OrbitIdentityContext db) : SchoolReport(db, "channel-activity",
    ("نشاط القنوات التعليمية", "Educational channel activity"),
    ("المنشورات والدروس وتعليقات الطلبة حسب القناة.", "Posts, lessons and student comments by channel."),
    ReportFilterType.Year, ReportFilterType.Grade, ReportFilterType.Section, ReportFilterType.Subject,
    ReportFilterType.Teacher, ReportFilterType.DateRange)
{
    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        if (c.Year is not { Status: "Active" or "Archived" } year)
            return new ReportData { Columns = [], Rows = [], Recorded = false };
        var q = c.Query;
        var targets = from target in Db.Set<ChannelSection>()
                      join section in Db.Set<Section>() on target.SectionId equals section.Id
                      where target.SchoolId == c.SchoolId && target.AcademicYearId == year.Id &&
                          section.SchoolId == c.SchoolId && section.AcademicYearId == year.Id &&
                          (q.Grade == null || section.GradeId == q.Grade) && (q.Section == null || section.Id == q.Section)
                      select target.ChannelId;
        var channels = Db.Set<EducationalChannel>().Where(channel => channel.Kind == "School" &&
            channel.SchoolId == c.SchoolId && channel.AcademicYearId == year.Id &&
            (q.Subject == null || channel.SubjectId == q.Subject) &&
            ((q.Grade == null && q.Section == null) || targets.Contains(channel.Id)) &&
            (q.Teacher == null || Db.Set<SchoolTeacher>().Any(member => member.Id == q.Teacher &&
                member.SchoolId == c.SchoolId && Db.Set<TeacherRecord>().Any(teacher =>
                    teacher.Id == member.TeacherId && teacher.UserId == channel.OwnerUserId))));
        var visible = Db.Set<ChannelPost>().Where(p => !p.IsHidden && p.DeletedAt == null &&
            channels.Any(channel => channel.Id == p.ChannelId));
        var posts = await visible.Where(p => p.CreatedAt >= c.FromUtc && p.CreatedAt < c.BeforeUtc)
            .GroupBy(p => p.ChannelId).Select(g => new { Id = g.Key, Count = g.Count(),
                Lessons = g.Count(p => p.Kind == "Lesson"), Last = g.Max(p => p.CreatedAt) }).ToDictionaryAsync(p => p.Id, ct);
        var comments = await (from comment in Db.Set<ChannelComment>()
                              join post in visible on comment.PostId equals post.Id
                              where comment.DeletedAt == null && comment.CreatedAt >= c.FromUtc && comment.CreatedAt < c.BeforeUtc &&
                                  Db.Set<StudentRecord>().Any(s => s.UserId == comment.AuthorId && Db.Set<SchoolStudent>()
                                      .Any(m => m.StudentId == s.Id && m.SchoolId == c.SchoolId))
                              group comment by post.ChannelId into g
                              select new { Id = g.Key, Count = g.Count(), Students = g.Select(x => x.AuthorId).Distinct().Count(),
                                  Last = g.Max(x => x.CreatedAt) }).ToDictionaryAsync(x => x.Id, ct);
        var rows = await channels.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
            .Select(x => new { x.Id, x.NameAr, x.NameEn, x.Status }).ToListAsync(ct);
        return new ReportData
        {
            Columns =
            [
                new("channel", c.T("القناة", "Channel")), new("status", c.T("الحالة", "Status"), ReportValueKind.Status),
                new("posts", c.T("المنشورات", "Posts"), ReportValueKind.Number), new("lessons", c.T("الدروس", "Lessons"), ReportValueKind.Number),
                new("comments", c.T("تعليقات الطلبة", "Student comments"), ReportValueKind.Number),
                new("students", c.T("الطلبة المتفاعلون", "Students commenting"), ReportValueKind.Number),
                new("last", c.T("آخر نشاط", "Last activity"))
            ],
            Rows = rows.Select(row =>
            {
                var content = posts.GetValueOrDefault(row.Id);
                var activity = comments.GetValueOrDefault(row.Id);
                var last = new[] { content?.Last, activity?.Last }.Max();
                return Row($"/channel-workspace/{row.Id}", ("channel", c.Arabic ? row.NameAr ?? row.NameEn : row.NameEn),
                    ("status", Label(c, row.Status)), ("posts", content?.Count ?? 0), ("lessons", content?.Lessons ?? 0),
                    ("comments", activity?.Count ?? 0), ("students", activity?.Students ?? 0),
                    ("last", last is { } at ? Controllers.EducationalAssignmentsController.LocalDeadline(at).Replace('T', ' ') : null));
            }).ToList()
        };
    }
}
