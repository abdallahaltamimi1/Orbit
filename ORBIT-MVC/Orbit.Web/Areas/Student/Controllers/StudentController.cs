using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using Orbit.Web.Ai.Admin;

using Orbit.Web.Areas.Student.Models.StudentDashboard;
using Orbit.Web.Routing;

namespace Orbit.Web.Areas.Student.Controllers;

[Area("Student")]
[Authorize(Roles = "Student")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class StudentController(OrbitIdentityContext db, UserManager<OrbitUser> users,
    SchoolChannelAccess channelAccess, NotificationReader notificationReader, AiFeatureService aiFeatures,
    SchoolLogoStorage schoolLogos) : Controller
{
    [HttpGet(AppRoutes.StudentDashboard)]
    public async Task<IActionResult> Dashboard(CancellationToken ct)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        ViewData["AiLearningEnabled"] = await aiFeatures.IsEnabledAsync(AiFeature.StudentLearning, ct);

        var now = DateTime.UtcNow;
        var enrollments = await db.Database.SqlQuery<Enrollment>($"""
            SELECT school.Id AS SchoolId, school.Name AS School, year.Name AS AcademicYear,
                   placement.GradeNameSnapshot AS Grade, placement.SectionNameSnapshot AS Section
            FROM dbo.Students student
            JOIN dbo.StudentEnrollments enrollment ON enrollment.StudentId = student.Id
            JOIN dbo.SchoolStudents member ON member.SchoolId = enrollment.SchoolId
                AND member.Id = enrollment.SchoolStudentId AND member.StudentId = student.Id
            JOIN dbo.Schools school ON school.Id = enrollment.SchoolId
            JOIN dbo.AcademicYears year ON year.Id = enrollment.AcademicYearId AND year.SchoolId = enrollment.SchoolId
            OUTER APPLY (
                SELECT TOP (1) p.GradeNameSnapshot, p.SectionNameSnapshot
                FROM dbo.EnrollmentPlacements p
                WHERE p.SchoolId = enrollment.SchoolId AND p.AcademicYearId = enrollment.AcademicYearId
                    AND p.EnrollmentId = enrollment.Id AND p.EffectiveFrom <= {now}
                    AND (p.EffectiveTo IS NULL OR p.EffectiveTo > {now})
                ORDER BY p.EffectiveFrom DESC, p.Id
            ) placement
            WHERE student.UserId = {user.Id} AND member.Status = 'Enrolled'
                AND school.Status = 'Approved' AND year.Status = 'Active'
                AND enrollment.Status = 'Enrolled' AND enrollment.EndedAt IS NULL
                AND enrollment.EnrolledAt <= {now}
            ORDER BY school.Name, year.Name, enrollment.Id
            """).ToListAsync(ct);
        // The same verified enrollment that powers the school panel controls tour visibility.
        if (enrollments.FirstOrDefault() is { } tourSchool)
        {
            var logo = schoolLogos.Open(tourSchool.SchoolId);
            ViewData["TourSchoolHasLogo"] = logo is not null;
            logo?.Stream.Dispose();
        }
        var channelIds = channelAccess.StudentChannels(user.Id, now);
        var schoolChannels = await db.Set<EducationalChannel>().AsNoTracking()
            .Where(row => row.Status == "Active" && channelIds.Contains(row.Id))
            .OrderBy(row => row.NameAr ?? row.NameEn).Take(8)
            .Select(row => new DashboardChannel(row.Id, row.NameAr ?? row.NameEn, true)).ToListAsync(ct);
        var independentChannels = await (from channel in db.Set<EducationalChannel>().AsNoTracking()
                join member in db.Set<ChannelMembership>().AsNoTracking() on channel.Id equals member.ChannelId
                where channel.Kind == "Independent" && channel.Status == "Active" && member.UserId == user.Id &&
                      member.Status == "Active" && member.LeftAt == null && member.JoinedAt <= now
                orderby channel.NameAr ?? channel.NameEn
                select new DashboardChannel(channel.Id, channel.NameAr ?? channel.NameEn, false))
            .Take(8).ToListAsync(ct);
        var channels = schoolChannels.Concat(independentChannels).Take(8).ToList();
        var sections = channelAccess.StudentChannelSections(user.Id, now);
        var assignments = await db.Set<EducationalAssignment>().AsNoTracking()
            .Where(row => row.Status == "Published" && row.DueAt >= DateTimeOffset.UtcNow &&
                channelIds.Contains(row.ChannelId) &&
                db.Set<AssignmentSection>().Any(target => target.AssignmentId == row.Id &&
                    sections.Any(section => section.ChannelId == target.ChannelId && section.SectionId == target.SectionId)))
            .OrderBy(row => row.DueAt).ThenBy(row => row.Id).Take(8)
            .Select(row => new DashboardAssignment(row.Id, row.ChannelId, row.Title, row.DueAt)).ToListAsync(ct);
        var notifications = await notificationReader.Owned(user.Id, false).Where(row => row.ReadAt == null)
            .OrderByDescending(row => row.CreatedAt).Take(5)
            .Select(row => new DashboardNotification(row.Message, row.Destination)).ToListAsync(ct);
        var achievements = await db.StudentAchievements.AsNoTracking().Where(row => row.UserId == user.Id)
            .OrderBy(row => row.AwardedAt).Select(row => new { row.Key, row.Xp }).ToListAsync(ct);
        var completedTopics = await db.StudentLearningProgress.AsNoTracking()
            .CountAsync(row => row.UserId == user.Id && row.Understood, ct);
        // Continue learning comes from the stored per-topic progress (the same rows the learning API writes).
        var progressRows = await db.StudentLearningProgress.AsNoTracking().Where(row => row.UserId == user.Id)
            .Select(row => new { row.TopicKey, row.Understood, row.CorrectQuestions, row.UpdatedAt }).ToListAsync(ct);
        var continueTopic = LearningCatalog.Next(progressRows
            .Select(row => (row.TopicKey, row.Understood, Orbit.Web.Controllers.StudentLearningRules.ParseCorrect(row.CorrectQuestions).Length, row.UpdatedAt)).ToList());
        var lessonProgress = LearningCatalog.All.Select(topic =>
        {
            var row = progressRows.FirstOrDefault(item => item.TopicKey == topic.Key);
            return row is null ? new LessonProgress(topic, 0, null)
                : new LessonProgress(topic, LearningCatalog.Percent(topic, row.Understood,
                    Orbit.Web.Controllers.StudentLearningRules.ParseCorrect(row.CorrectQuestions).Length), row.UpdatedAt);
        }).ToList();
        var quizAttempts = await db.StudentQuizAttempts.AsNoTracking()
            .CountAsync(row => row.UserId == user.Id, ct);
        var meetings = new List<DashboardMeeting>();
        if (await db.Database.SqlQuery<int>($"""SELECT 1 AS [Value] WHERE OBJECT_ID('dbo.LearningMeetings','U') IS NOT NULL AND OBJECT_ID('dbo.MeetingRecipients','U') IS NOT NULL""").AnyAsync(ct))
        {
            meetings = await db.Database.SqlQuery<DashboardMeeting>($"""
                SELECT TOP (5) meeting.Id, meeting.Title, meeting.StartAt
                FROM dbo.LearningMeetings meeting
                JOIN dbo.MeetingRecipients recipient ON recipient.MeetingId = meeting.Id AND recipient.UserId = {user.Id}
                JOIN dbo.Channels channel ON channel.Id = meeting.ChannelId
                JOIN dbo.ChannelMemberships membership ON membership.ChannelId = channel.Id AND membership.UserId = {user.Id}
                    AND membership.Status = 'Active' AND membership.LeftAt IS NULL AND membership.JoinedAt <= {now}
                WHERE channel.Kind = 'Independent' AND channel.Status = 'Active' AND meeting.Status = 'Scheduled' AND meeting.StartAt >= {now}
                ORDER BY meeting.StartAt, meeting.Id
                """).ToListAsync(ct);
        }
        return View(new DashboardModel(user.DisplayName, enrollments, assignments, channels, notifications,
            meetings, completedTopics, quizAttempts, achievements.Sum(row => row.Xp),
            achievements.Select(row => row.Key).ToList(), continueTopic, lessonProgress));
    }




}
