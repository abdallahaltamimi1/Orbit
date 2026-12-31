using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Reports;

namespace Orbit.Web.Controllers;

public sealed partial class AcademicMonitoringController
{
    public sealed record Work(Guid Id, Guid SectionId, string Title, string Teacher, string Subject, string Class,
        DateTimeOffset Published, Guid? ChannelId, DateTimeOffset? Due, DateTime? Scheduled, string? Instructions = null)
    {
        public int Expected { get; init; }
        public int Received { get; init; }
        public int Late { get; init; }
        public int Missing { get; init; }
        public int Absent { get; init; }
    }

    public sealed record Submission(Guid StudentId, string Name, DateTimeOffset? SubmittedAt, bool Late, bool Due);
    public sealed record Activity(string Kind, Guid Id, Guid ChannelId, Guid SectionId, DateTimeOffset At, string Title, string Person, string Class, string Subject);

    private async Task<IActionResult> Operations(Overview page, Actor actor, int skip, CancellationToken ct)
    {
        var f = page.Filter;
        var school = page.SchoolId;
        var now = DateTimeOffset.UtcNow;
        var startAt = f.From is { } start ? ReportContext.StartOf(start) : DateTimeOffset.MinValue;
        var before = f.To is { } end && end < DateOnly.MaxValue ? ReportContext.StartOf(end.AddDays(1)) : DateTimeOffset.MaxValue;
        var arabic = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
        var classes = from section in db.Set<Section>()
                      join grade in db.Set<Grade>() on section.GradeId equals grade.Id
                      where section.SchoolId == school && grade.SchoolId == school && section.AcademicYearId == f.YearId &&
                          (f.GradeId == null || section.GradeId == f.GradeId) && (f.SectionId == null || section.Id == f.SectionId)
                      select new { section.Id, Name = grade.Name + " · " + section.Name };
        var subjects = db.Set<SchoolSubject>().Where(s => s.SchoolId == school && (f.SubjectId == null || s.Id == f.SubjectId))
            .Select(s => new { s.Id, Name = arabic ? s.NameAr ?? s.Name : s.NameEn ?? s.Name });
        var roster = from member in db.Set<SchoolTeacher>()
                     join teacher in db.Set<TeacherRecord>() on member.TeacherId equals teacher.Id
                     where member.SchoolId == school
                     select new { member.Id, teacher.UserId, teacher.FullName };
        var channels = db.Set<EducationalChannel>().Where(c => c.Kind == "School" && c.SchoolId == school && c.AcademicYearId == f.YearId);
        if (!actor.Manager)
        {
            var mine = channelAccess.TeacherChannels(actor.Id);
            channels = channels.Where(c => mine.Contains(c.Id));
        }

        // One row per target section, even when a publication has no submissions yet.
        var assignments = from a in db.Set<EducationalAssignment>()
                          join channel in channels on a.ChannelId equals channel.Id
                          join target in db.Set<AssignmentSection>() on new { AssignmentId = a.Id, a.ChannelId } equals new { target.AssignmentId, target.ChannelId }
                          join section in classes on target.SectionId equals section.Id
                          join subject in subjects on a.SubjectId equals subject.Id
                          join author in db.Users on a.CreatedById equals author.Id
                          where a.SchoolId == school && a.AcademicYearId == f.YearId && a.PublishedAt != null &&
                              a.PublishedAt <= now && (a.Status == "Published" || a.Status == "Closed") &&
                              (f.TeacherId == null || roster.Any(t => t.Id == f.TeacherId && t.UserId == a.CreatedById))
                          select new { a.Id, a.Title, a.ChannelId, target.SectionId, a.DueAt, a.Instructions, At = a.PublishedAt!.Value,
                              Teacher = roster.Where(t => t.UserId == a.CreatedById).Select(t => t.FullName).FirstOrDefault() ?? author.DisplayName,
                              Class = section.Name, Subject = subject.Name };
        var opportunities = metrics.Opportunities(school, now).Where(o => o.AcademicYearId == f.YearId);
        if (page.Tab == "assignments")
        {
            var published = assignments.Where(a => a.At >= startAt && a.At < before);
            if (f.AssignmentId is Guid id)
            {
                if (!actor.Manager || f.SectionId is not Guid sectionId) return NotFound();
                var work = await published.Where(a => a.Id == id && a.SectionId == sectionId)
                    .Select(a => new Work(a.Id, a.SectionId, a.Title, a.Teacher, a.Subject, a.Class, a.At, a.ChannelId, a.DueAt, null, a.Instructions))
                    .SingleOrDefaultAsync(ct);
                if (work is null) return NotFound();
                var students = await (from o in opportunities
                                      join student in db.Set<StudentRecord>() on o.StudentId equals student.Id
                                      where o.AssignmentId == id && o.SectionId == sectionId
                                      orderby o.Submitted, o.Late descending, student.FullName, student.Id
                                      select new Submission(student.Id, student.FullName, o.SubmittedAt, o.Late, o.Due))
                                      .Skip(skip).Take(PageSize + 1).ToListAsync(ct);
                return View(page with { WorkItems = [work], Submissions = students.Take(PageSize).ToList(), HasNext = students.Count > PageSize });
            }
            var list = await published.OrderByDescending(a => a.At).ThenBy(a => a.Id).ThenBy(a => a.SectionId)
                .Skip(skip).Take(PageSize + 1)
                .Select(a => new Work(a.Id, a.SectionId, a.Title, a.Teacher, a.Subject, a.Class, a.At, a.ChannelId, a.DueAt, null, null)).ToListAsync(ct);
            var ids = list.Take(PageSize).Select(a => a.Id).Distinct().ToArray();
            var counts = await opportunities.Where(o => ids.Contains(o.AssignmentId))
                .GroupBy(o => new { o.AssignmentId, o.SectionId })
                .Select(g => new { g.Key.AssignmentId, g.Key.SectionId, Total = g.Count(), Received = g.Count(o => o.Submitted),
                    Late = g.Count(o => o.Late), Missing = g.Count(o => o.Due && !o.Submitted) })
                .ToDictionaryAsync(x => (x.AssignmentId, x.SectionId), ct);
            var items = list.Take(PageSize).Select(a => counts.TryGetValue((a.Id, a.SectionId), out var n)
                ? a with { Expected = n.Total, Received = n.Received, Late = n.Late, Missing = n.Missing } : a).ToList();
            return View(page with { WorkItems = items, HasNext = list.Count > PageSize });
        }

        var ready = await exams.Ready(ct);
        var teaching = monitoring.Teaching(school, actor.Id, actor.Manager);
        var assessments = from exam in db.Set<ExamAssessment>()
                          join section in classes on exam.SectionId equals section.Id
                          join subject in subjects on exam.SubjectId equals subject.Id
                          join teacher in roster on exam.SchoolTeacherId equals teacher.Id
                          where exam.SchoolId == school && exam.AcademicYearId == f.YearId && exam.State == "Published" &&
                              exam.PublishedAt != null && exam.PublishedAt >= startAt && exam.PublishedAt < before && exam.PublishedAt <= now &&
                              (f.TeacherId == null || teacher.Id == f.TeacherId) &&
                              (actor.Manager || (teacher.UserId == actor.Id && teaching.Any(t => t.Id == exam.AssignmentId)))
                          select new { exam.Id, exam.Title, exam.SectionId, exam.ScheduledAt, At = exam.PublishedAt!.Value,
                              Teacher = teacher.FullName, Class = section.Name, Subject = subject.Name };
        if (page.Tab == "assessments")
        {
            if (!ready) return View(page with { ExamsAvailable = false });
            var list = await assessments.OrderByDescending(a => a.At).ThenBy(a => a.Id).Skip(skip).Take(PageSize + 1)
                .Select(a => new Work(a.Id, a.SectionId, a.Title, a.Teacher, a.Subject, a.Class, a.At, null, null, a.ScheduledAt, null)).ToListAsync(ct);
            var ids = list.Take(PageSize).Select(a => a.Id).ToArray();
            var marks = await db.Set<ExamMark>().Where(m => m.SchoolId == school && m.AcademicYearId == f.YearId && ids.Contains(m.AssessmentId))
                .GroupBy(m => m.AssessmentId).Select(g => new { Id = g.Key, Total = g.Count(),
                    Recorded = g.Count(m => m.State == "Recorded"), Absent = g.Count(m => m.State == "Absent") })
                .ToDictionaryAsync(x => x.Id, ct);
            var items = list.Take(PageSize).Select(a => marks.TryGetValue(a.Id, out var n)
                ? a with { Expected = n.Total, Received = n.Recorded, Absent = n.Absent, Missing = n.Total - n.Recorded - n.Absent } : a).ToList();
            return View(page with { WorkItems = items, HasNext = list.Count > PageSize });
        }

        // Dates in the feed apply to the event, including submissions to older assignments.
        var events = assignments.Where(a => a.At >= startAt && a.At < before)
            .Select(a => new { Kind = "Assignment", a.Id, a.SectionId, a.At, a.Title, Person = a.Teacher, a.Class, a.Subject, a.ChannelId, Tie = a.Id });
        var submissions = from o in opportunities
                          join a in assignments on new { Id = o.AssignmentId, o.SectionId } equals new { a.Id, a.SectionId }
                          join student in db.Set<StudentRecord>() on o.StudentId equals student.Id
                          where o.SubmittedAt >= startAt && o.SubmittedAt < before && o.SubmittedAt <= now
                          select new { Kind = "Submission", a.Id, a.SectionId, At = o.SubmittedAt!.Value, a.Title,
                              Person = student.FullName, a.Class, a.Subject, a.ChannelId, Tie = student.Id };
        events = events.Concat(submissions);
        if (ready)
            events = events.Concat(assessments.Select(a => new { Kind = "Assessment", a.Id, a.SectionId,
                a.At, a.Title, Person = a.Teacher, a.Class, a.Subject, ChannelId = Guid.Empty, Tie = a.Id }));
        var posts = from p in db.Set<ChannelPost>()
                    join channel in channels on p.ChannelId equals channel.Id
                    join target in db.Set<ChannelSection>() on channel.Id equals target.ChannelId
                    join section in classes on target.SectionId equals section.Id
                    join subject in subjects on target.SubjectId equals subject.Id
                    join author in db.Users on p.AuthorId equals author.Id
                    where target.SchoolId == school && target.AcademicYearId == f.YearId && target.SubjectId == channel.SubjectId &&
                        !p.IsHidden && p.DeletedAt == null && p.CreatedAt >= startAt && p.CreatedAt < before && p.CreatedAt <= now &&
                        (f.TeacherId == null || roster.Any(t => t.Id == f.TeacherId && t.UserId == channel.OwnerUserId))
                    select new { Kind = p.Kind == "Lesson" ? "Lesson" : "Post", Id = channel.Id, target.SectionId, At = p.CreatedAt,
                        Title = p.Title == "" ? channel.NameAr ?? channel.NameEn : p.Title, Person = author.DisplayName,
                        Class = section.Name, Subject = subject.Name, p.ChannelId, Tie = p.Id };
        var feed = await events.Concat(posts).OrderByDescending(e => e.At).ThenBy(e => e.Kind).ThenBy(e => e.Id)
            .ThenBy(e => e.SectionId).ThenBy(e => e.Tie).Skip(skip).Take(PageSize + 1)
            .Select(e => new Activity(e.Kind, e.Id, e.ChannelId, e.SectionId, e.At, e.Title, e.Person, e.Class, e.Subject)).ToListAsync(ct);
        return View(page with { Events = feed.Take(PageSize).ToList(), HasNext = feed.Count > PageSize, ExamsAvailable = ready });
    }
}
