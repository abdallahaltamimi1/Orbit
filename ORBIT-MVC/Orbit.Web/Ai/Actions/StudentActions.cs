using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Ai.Jobs;
using Orbit.Web.Ai.Records;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Areas.School.Models.AcademicYears;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Models;
using static Orbit.Web.ServerText;
using Orbit.Web.Routing;

namespace Orbit.Web.Ai.Actions;

/// <summary>What a personal lesson and a learning session share: the grade and subject, the topic and what the student already knows.</summary>
public abstract class StudentLearningAction(AiFeatureService features, StudentAiLearningService learning, AiCurriculumService curriculum, NativePages pages) : AssistantAction
{
    protected static bool Arabic => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
    protected static ChatLink LearningPage => new(Say("مساحة التعلّم", "Learning workspace"), "/student/ai-learning");
    protected static readonly RecordParameter[] Shared = [new("subject", "school subject and grade, for example physics 9, only when named"), new("topic", "topic of the lesson"), new("prior", "first (new to the topic), basics or challenge"), new("language", "ar or en")];
    public override AiRole Role => AiRole.Student;
    public override string? Page => "Nav.Learn";

    protected async Task<bool> PlaceAsync(ActionForm form, CancellationToken ct)
    {
        if (!await features.IsEnabledAsync(AiFeature.StudentLearning, ct)) { form.Block(Say("التعلّم الذكي غير متاح الآن.", "AI learning is not available right now."), LearningPage); return false; }
        var places = (await learning.WithSourceAvailabilityAsync(form.Person.Who, StudentCurriculumChoices.Build(await curriculum.ListAsync(ct), null), ct)).Where(c => c.HasApprovedSources).ToList();
        if (places.Count == 0) { form.Block(Say("لا توجد مواد جاهزة لبدء درس بعد.", "No subject is ready for a lesson yet."), LearningPage); return false; }
        var own = await learning.SchoolGradeAsync(form.Person.Who, ct);
        var options = places.DistinctBy(c => (c.GradeCode, c.SubjectCode)).OrderByDescending(c => c.GradeCode == own).ThenBy(c => GradeNames.FindStandardLevel(c.GradeNameAr) ?? 99).ThenBy(c => c.Subject(Arabic), StringComparer.CurrentCulture)
            .Select(c => (Choice: c, Level: GradeNames.FindStandardLevel(c.GradeNameAr)?.ToString(CultureInfo.InvariantCulture) ?? c.GradeNameEn))
            .Select(x => new ActionOption($"{x.Choice.GradeCode}|{x.Choice.SubjectCode}", $"{x.Choice.Subject(Arabic)} · {x.Choice.Grade(Arabic)}", $"{x.Choice.SubjectNameAr} {x.Choice.GradeNameAr}|{x.Choice.SubjectNameEn} {x.Choice.GradeNameEn}|{x.Choice.SubjectNameEn} {x.Level}|{x.Choice.SubjectNameAr} {x.Level}")).ToList();
        // "Physics" alone means the student's own grade.
        var named = options.Where(o => o.Value.StartsWith(own + "|", StringComparison.Ordinal)).ToList();
        if (own is not null && ActionForm.Match(form.Said("subject"), options) is null && ActionForm.Match(form.Said("subject"), named) is { } mine) form.Put("subject", mine.Value);
        form.Pick("subject", Say("المادة والصف", "Subject and grade"), options);
        form.Text("topic", Say("موضوع الدرس", "Topic"), 150, min: 2);
        return true;
    }

    protected static void Common(ActionForm form)
    {
        form.Pick("prior", Say("معرفتك بالموضوع", "What you know already"), [new(PriorKnowledge.First, Say("أتعلمه لأول مرة", "Learning this for the first time"), "first|new"), new(PriorKnowledge.Basics, Say("أعرف الأساسيات", "I know the basics"), "basics"), new(PriorKnowledge.Challenge, Say("أريد تحديًا", "Challenge me"), "challenge|تحدي")], preset: PriorKnowledge.First);
        form.Pick("language", Say("لغة الدرس", "Language"), [new("ar", "العربية", "arabic|عربي|ar"), new("en", "English", "english|إنجليزي|الإنجليزية|en")], preset: Say("ar", "en"));
        // The same agreement as beside the button of the learning page.
        form.Fact(Say("الخصوصية", "Privacy"), Say("بالتأكيد توافق على إرسال نص الدرس وإجاباتك إلى خدمة ذكاء اصطناعي خارجية. لا تكتب اسمك أو أي معلومات شخصية.", "By confirming you agree that the text of the lesson and your answers are sent to an external AI service. Do not write your name or other personal information."));
        form.Fact(Say("الرصيد", "Credits"), Say("يُستخدم رصيد الذكاء الاصطناعي حسب باقتك.", "AI credits are used as your plan says."));
    }

    protected async Task<(Guid? Session, string Message)> CreateAsync(ActionForm form, string way, string? length, CancellationToken ct)
    {
        var setup = new LessonSetup { Place = form["subject"], Topic = form["topic"], Mode = way, Prior = form["prior"], LessonLanguage = form["language"], Length = length };
        var result = await pages.RunAsync<StudentAiLearningController>(nameof(StudentAiLearningController.CreateSession), setup, (page, _) => page.CreateSession(setup, ct));
        var session = result.Ok && JsonSerializer.SerializeToElement(result.Model).TryGetProperty("sessionId", out var id) && id.TryGetGuid(out var found) ? found : (Guid?)null;
        return (session, result.Message);
    }
}

public sealed class PersonalLessonAction(AiFeatureService features, StudentAiLearningService learning, AiCurriculumService curriculum, NativePages pages, AiJobService jobs) : StudentLearningAction(features, learning, curriculum, pages)
{
    private readonly NativePages _pages = pages;
    public override string Id => "student.lesson";
    public override string Meaning => "Create a personal lesson for the student: an explanation or a quick review of a topic, to read and keep. For studying together with the assistant use student.session.";
    public override IReadOnlyList<RecordParameter> Inputs => [.. Shared, new("way", "explanation or review")];
    public override string Title => Say("إنشاء درس لي", "Create a lesson for me");
    public override string Confirm => Say("بدء الإنشاء", "Start creating");
    public override string[][] Cues => [["create", "generate", "make ", "prepare", "new ", "أنشئ", "اعمل", "جهز", "سوي", "حضر"], ["lesson", "review", "درس", "مراجعة"]];

    public override async Task FormAsync(ActionForm form, CancellationToken ct)
    {
        if (!await PlaceAsync(form, ct)) return;
        form.Pick("way", Say("طريقة الشرح", "Way"), [new(LessonSetup.Explanation, Say("شرح الدرس", "Lesson explanation"), "explanation|شرح"), new(LessonSetup.Review, Say("مراجعة سريعة", "Quick review"), "review|مراجعة")], preset: LessonSetup.Explanation);
        Common(form);
    }

    public override async Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct)
    {
        var (session, message) = await CreateAsync(form, form["way"], null, ct);
        if (session is not { } id) return ActionOutcome.Failed(message, LearningPage);
        return JobOutcome.Of(await jobs.SubmitAsync(_pages.User, StudentLessonJobHandler.KindName, form.Key.ToString("N"), JsonSerializer.SerializeToElement(new { sessionId = id }), ct), new ChatLink(Say("افتح الدرس", "Open the lesson"), $"/student/ai-learning/{id}"));
    }
}

public sealed class LearnTogetherAction(AiFeatureService features, StudentAiLearningService learning, AiCurriculumService curriculum, NativePages pages) : StudentLearningAction(features, learning, curriculum, pages)
{
    public override string Id => "student.session";
    public override string Meaning => "Start an interactive learning session on a topic, when the student wants to study together with the assistant or a tutor: one idea at a time with questions.";
    public override IReadOnlyList<RecordParameter> Inputs => Shared;
    public override string Title => Say("جلسة «تعلّم معي»", "\"Learn with me\" session");
    public override string Confirm => Say("تجهيز الجلسة", "Prepare the session");
    public override string[][] Cues => [["session", "learn with me", "tutor", "study with me", "جلسة", "تعلم معي", "ادرس معي", "درسني"]];

    public override async Task FormAsync(ActionForm form, CancellationToken ct) { if (await PlaceAsync(form, ct)) Common(form); }

    public override async Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct)
    {
        var (session, message) = await CreateAsync(form, LessonSetup.LearnTogether, null, ct);
        return session is { } id ? ActionOutcome.Done(Say("الجلسة جاهزة. افتحها لتبدأ.", "Your session is ready. Open it to begin."), new ChatLink(Say("ابدأ التعلّم", "Start learning"), $"/student/ai-learning/tutor?session={id}")) : ActionOutcome.Failed(message, LearningPage);
    }
}

/// <summary>Public channels only. A private channel needs its code, which is entered on the page of the channel.</summary>
public sealed class JoinChannelAction(OrbitIdentityContext db, NativePages pages) : AssistantAction
{
    public override string Id => "student.join";
    public override AiRole Role => AiRole.Student;
    public override string Meaning => "Join a public channel of a teacher.";
    public override IReadOnlyList<RecordParameter> Inputs => [new("channel", "name of the channel or of its teacher")];
    public override string Title => Say("الانضمام إلى قناة عامة", "Join a public channel");
    public override string Confirm => Say("الانضمام", "Join");
    public override string? Page => "Nav.MyChannels";
    public override string[][] Cues => [["join", "انضم", "انضمام", "اشترك في", "ضمني"], ["channel", "قناة", "قنوات"]];

    public override async Task FormAsync(ActionForm form, CancellationToken ct)
    {
        var open = await (from channel in db.Set<EducationalChannel>().AsNoTracking() join teacher in db.Users.AsNoTracking() on channel.OwnerUserId equals teacher.Id
                          where channel.Kind == "Independent" && channel.Status == "Active" && !channel.IsPrivate && teacher.AccountStatus == "Active"
                              && !db.Set<ChannelMembership>().Any(m => m.ChannelId == channel.Id && m.UserId == form.UserId && m.Status == "Active" && m.LeftAt == null)
                          select new { channel.Id, channel.NameAr, channel.NameEn, Teacher = teacher.DisplayName }).Take(300).ToListAsync(ct);
        if (open.Count == 0) { form.Block(Say("لا توجد قنوات عامة أخرى للانضمام إليها.", "There are no other public channels to join."), new ChatLink(Say("قنواتي", "My channels"), "/channel-workspace")); return; }
        form.Pick("channel", Say("القناة", "Channel"), open.Select(c => new ActionOption(c.Id, $"{c.NameAr ?? c.NameEn} · {c.Teacher}", $"{c.NameAr}|{c.NameEn}")).OrderBy(o => o.Label, StringComparer.CurrentCulture).ToList());
    }

    public override async Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct)
    {
        var id = form.Id("channel");
        var result = await pages.RunAsync<ChannelWorkspaceController>(nameof(ChannelWorkspaceController.Join), null, (page, _) => page.Join(id, null, ct));
        return result.Ok ? ActionOutcome.Done(Say("انضممت إلى القناة.", "You joined the channel."), new ChatLink(form.Shown("channel"), $"/channel-workspace/{id}")) : ActionOutcome.Failed(result.Message, new ChatLink(Say("قنواتي", "My channels"), "/channel-workspace"));
    }
}

public sealed class ReadNotificationsAction(NotificationReader notifications, NativePages pages) : AssistantAction
{
    public override string Id => "student.notifications";
    public override bool ChangesExisting => true;
    public override AiRole Role => AiRole.Student;
    public override string Meaning => "Mark all notifications of the student as read.";
    public override IReadOnlyList<RecordParameter> Inputs => [];
    public override string Title => Say("تعليم الإشعارات كمقروءة", "Mark notifications as read");
    public override string Confirm => Say("تعليم الكل كمقروء", "Mark all as read");
    public override string[][] Cues => [["notification", "إشعار", "الإشعارات"], ["read", "clear", "مقروء", "اقرأ"]];

    public override async Task FormAsync(ActionForm form, CancellationToken ct)
    {
        var unread = await Unread(form.UserId).CountAsync(ct);
        if (unread == 0) form.Block(Say("لا توجد إشعارات غير مقروءة.", "You have no unread notifications."), Link);
        else form.Fact(Say("إشعارات غير مقروءة", "Unread notifications"), RecordArgs.Number(unread));
    }

    private static ChatLink Link => new(Say("الإشعارات", "Notifications"), AppRoutes.Notifications);
    private IQueryable<OrbitNotification> Unread(Guid user) => notifications.Owned(user, manager: false).Where(n => n.ReadAt == null);

    public override async Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct)
    {
        var result = await pages.RunAsync<ActivityController>(nameof(ActivityController.ReadAll), null, (page, _) => page.ReadAll(ct));
        return result.Ok ? ActionOutcome.Done(Say("كل إشعاراتك مقروءة الآن.", "All your notifications are marked as read."), Link) : ActionOutcome.Failed(result.Message, Link);
    }
}
