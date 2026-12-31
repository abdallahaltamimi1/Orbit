using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Ai.Jobs;
using Orbit.Web.Ai.Records;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Areas.School.Models.AcademicYears;
using Orbit.Web.Areas.Teacher.Controllers;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Ai.Actions;

/// <summary>What the actions of a teacher share: the channels this teacher owns and may write in now.</summary>
public abstract class TeacherAction(OrbitIdentityContext db, SchoolChannelAccess access, NativePages pages) : AssistantAction
{
    protected OrbitIdentityContext Db => db;
    protected SchoolChannelAccess Access => access;
    protected NativePages Pages => pages;
    protected static bool Arabic => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
    public override AiRole Role => AiRole.Teacher;
    public override string? Page => "Nav.EducationalChannels";
    protected static ChatLink ChannelsPage => new(Say("القنوات التعليمية", "Educational channels"), "/teacher/channels");

    protected sealed record Channel(Guid Id, Guid? SchoolId, string Name);

    protected async Task<List<Channel>> ChannelsAsync(Guid userId, bool schoolOnly, CancellationToken ct)
    {
        var school = access.TeacherChannels(userId);
        var rows = await db.Set<EducationalChannel>().AsNoTracking().Where(c => c.OwnerUserId == userId && c.Status == "Active" &&
                (c.Kind == "School" && school.Contains(c.Id) && db.Set<AcademicYear>().Any(y => y.Id == c.AcademicYearId && y.Status == "Active") || !schoolOnly && c.Kind == "Independent"))
            .Select(c => new { c.Id, c.SchoolId, c.NameAr, c.NameEn }).ToListAsync(ct);
        return rows.Select(c => new Channel(c.Id, c.SchoolId, c.NameAr ?? c.NameEn)).OrderBy(c => c.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>The channel of the action. Without any channel the card says how to get one.</summary>
    protected async Task<Channel?> ChannelAsync(ActionForm form, bool schoolOnly, CancellationToken ct)
    {
        var channels = await ChannelsAsync(form.UserId, schoolOnly, ct);
        if (channels.Count == 0)
        {
            form.Block(schoolOnly ? Say("تحتاج إلى قناة مدرسية نشطة أولًا.", "You need an active school channel first.") : Say("تحتاج إلى قناة نشطة أولًا.", "You need an active channel first."), ChannelsPage);
            return null;
        }
        var chosen = form.Pick("channel", Say("القناة", "Channel"), channels.Select(c => new ActionOption(c.Id, c.Name)).ToList());
        return chosen is null ? null : channels.First(c => c.Id.ToString() == chosen.Value);
    }
}

public sealed class CreateSchoolChannelAction(OrbitIdentityContext db, SchoolChannelAccess access, NativePages pages) : TeacherAction(db, access, pages)
{
    public override string Id => "teacher.channel";
    public override string Meaning => "Create a channel for classes the teacher teaches in a school. For a public channel outside a school use teacher.public_channel.";
    public override IReadOnlyList<RecordParameter> Inputs => [new("subject", "name of the subject"), new("classes", "grade and section, for example 9 A; several separated by commas"), new("name", "name of the channel"), new("description", "description")];
    public override string Title => Say("إنشاء قناة لشُعبي", "Create a class channel");
    public override string Confirm => Say("إنشاء القناة", "Create the channel");
    public override string[][] Cues => [["create", "new ", "open a", "add ", "أنشئ", "اعمل", "افتح", "أضف", "سوي", "جديدة"], ["channel", "قناة", "قنوات"]];

    public override async Task FormAsync(ActionForm form, CancellationToken ct)
    {
        var mine = await Access.Assignments(form.UserId, ct);
        if (mine.Count == 0) { form.Block(Say("لا توجد لك تكليفات في مدرسة. يمكنك إنشاء قناة عامة بدلًا من ذلك.", "You have no teaching assignments in a school. You can create a public channel instead."), ChannelsPage); return; }
        var schools = mine.Select(a => a.SchoolId).Distinct().Count();
        var subjects = mine.GroupBy(a => a.SchoolId + "|" + a.SubjectId).ToList();
        var subject = form.Pick("subject", Say("المادة", "Subject"), subjects.Select(g => new ActionOption(g.Key, g.First().Subject + (schools > 1 ? " · " + g.First().School : ""), g.First().Subject)).ToList());
        var classes = subject is null ? [] : subjects.First(g => g.Key == subject.Value).ToList();
        var chosen = form.PickMany("classes", Say("الشعب", "Classes"), classes.Select(a => new ActionOption(a.Id, GradeNames.DisplayName(a.Grade, Arabic) + " · " + a.Section, (GradeNames.FindStandardLevel(a.Grade)?.ToString(CultureInfo.InvariantCulture) ?? a.Grade) + " " + SchoolAction.Code(a.Section))).ToList(), tidy: SchoolAction.Class);
        var preset = chosen.Count == 0 ? null : classes[0].Subject + " · " + string.Join(Say("، ", ", "), chosen.Take(3).Select(c => c.Label));
        form.Text("name", Say("اسم القناة", "Channel name"), 160, preset: preset);
        form.LongText("description", Say("الوصف", "Description"), 4000, required: false);
        form.Fact(Say("من يراها", "Who sees it"), Say("طلبة الشعب المختارة تلقائيًا.", "The students of the chosen classes, automatically."));
    }

    public override async Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct)
    {
        var input = new SchoolChannelsController.ChannelInput { Name = form["name"], Description = form["description"] };
        var result = await Pages.RunAsync<TeacherChannelsController>(nameof(TeacherChannelsController.Create), input, (page, _) => page.Create(input, form.Ids("classes"), ct));
        return result.Ok ? ActionOutcome.Done(Say("أُنشئت القناة وأصبحت متاحة لطلبة الشعب.", "The channel is ready and open to the students of the classes."), new ChatLink(form["name"], $"/channel-workspace/{result.Id()}")) : ActionOutcome.Failed(result.Message, ChannelsPage);
    }
}

/// <summary>A private channel shows its join code once on its own page, so the assistant creates public channels only.</summary>
public sealed class CreatePublicChannelAction(OrbitIdentityContext db, SchoolChannelAccess access, NativePages pages) : TeacherAction(db, access, pages)
{
    public override string Id => "teacher.public_channel";
    public override string Meaning => "Create a public channel of the teacher's own, outside a school, open to every student.";
    public override IReadOnlyList<RecordParameter> Inputs => [new("name", "name of the channel"), new("subject", "name of the subject"), new("description", "description")];
    public override string Title => Say("إنشاء قناة عامة", "Create a public channel");
    public override string Confirm => Say("إنشاء القناة", "Create the channel");
    public override string[][] Cues => [["public", "independent", "عامة", "مستقلة"], ["channel", "قناة", "قنوات"]];

    public override async Task FormAsync(ActionForm form, CancellationToken ct)
    {
        var subjects = await Db.Set<SubjectCatalogEntry>().AsNoTracking().Where(s => s.IsActive).Select(s => new { s.Id, s.NameAr, s.NameEn }).ToListAsync(ct);
        var name = form.Text("name", Say("اسم القناة", "Channel name"), 160);
        form.Pick("subject", Say("المادة", "Subject"), subjects.Select(s => new ActionOption(s.Id, Arabic ? s.NameAr ?? s.NameEn : s.NameEn, s.NameAr + "|" + s.NameEn)).OrderBy(o => o.Label, StringComparer.CurrentCulture).ToList());
        form.LongText("description", Say("الوصف", "Description"), 4000, required: false);
        form.Fact(Say("من يراها", "Who sees it"), Say("أي طالب في أوربت يستطيع الانضمام. القناة الخاصة تُنشأ من صفحة القنوات.", "Every ORBIT student can join. A private channel is created on the channels page."));
        if (name.Length > 0 && await Db.Set<EducationalChannel>().AsNoTracking().AnyAsync(c => c.OwnerUserId == form.UserId && c.Kind == "Independent" && c.Status == "Active" && (c.NameAr == name || c.NameEn == name), ct))
            form.Notice(Say("لديك قناة نشطة بالاسم نفسه.", "You already have an active channel with this name."));
    }

    public override async Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct)
    {
        var result = await Pages.RunAsync<ChannelWorkspaceController>(nameof(ChannelWorkspaceController.CreateIndependent), null, (page, _) => page.CreateIndependent(form["name"], form["description"], form.Id("subject"), false, ct));
        return result.Ok ? ActionOutcome.Done(Say("أُنشئت القناة العامة.", "The public channel is ready."), new ChatLink(form["name"], $"/channel-workspace/{result.Id()}")) : ActionOutcome.Failed(result.Message, ChannelsPage);
    }
}

public sealed class ChannelPostAction(OrbitIdentityContext db, SchoolChannelAccess access, NativePages pages) : TeacherAction(db, access, pages)
{
    public override string Id => "teacher.post";
    public override string Meaning => "Write a post or an announcement in one of the teacher's channels; publish it now or at a time.";
    public override IReadOnlyList<RecordParameter> Inputs => [new("channel", "name of the channel"), new("kind", "post or announcement"), new("title", "title, only when the message calls it a title"), new("text", "the text of the post; a quoted label that is not called a title belongs here"), new("publish", "now or later"), new("publishAt", "publication time")];
    public override string Title => Say("نشر منشور", "Write a post");
    public override string Confirm => Say("حفظ المنشور", "Save the post");
    public override string[][] Cues => [["post", "announce", "منشور", "إعلان", "أعلن", "انشر", "نزل "]];

    public override async Task FormAsync(ActionForm form, CancellationToken ct)
    {
        if (await ChannelAsync(form, false, ct) is null && form.Blocked) return;
        form.Pick("kind", Say("النوع", "Kind"), [new("Post", Say("منشور", "Post"), "post|منشور"), new("Announcement", Say("إعلان", "Announcement"), "announcement|إعلان")], preset: "Post");
        form.Text("title", Say("العنوان", "Title"), 160);
        form.LongText("text", Say("النص", "Text"), 10_000);
        form.Publication(draft: false);
    }

    public override async Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct)
    {
        var (channel, later) = (form.Id("channel"), form["publish"] == "later");
        var result = await Pages.RunAsync<ChannelWorkspaceController>(nameof(ChannelWorkspaceController.CreatePost), null,
            (page, _) => page.CreatePost(channel, form["kind"], form["title"], form["text"], null, ct, publishAt: later ? form["publishAt"] : null));
        var link = new ChatLink(form.Shown("channel"), $"/channel-workspace/{channel}");
        return !result.Ok ? ActionOutcome.Failed(result.Message, link) : ActionOutcome.Done(later ? Say($"سيُنشر المنشور: {form.Shown("publishAt")}.", $"The post will be published on {form.Shown("publishAt")}.") : Say("نُشر المنشور ووصل إشعار إلى الطلبة.", "The post is published and the students were notified."), link);
    }
}

public sealed class ChannelAssignmentAction(OrbitIdentityContext db, SchoolChannelAccess access, NativePages pages) : TeacherAction(db, access, pages)
{
    public override string Id => "teacher.assignment";
    public override string Meaning => "Create an assignment (homework) in one of the teacher's school channels; publish it now, at a time, or keep a draft.";
    public override IReadOnlyList<RecordParameter> Inputs => [new("channel", "name of the channel"), new("title", "title"), new("text", "instructions for the students"), new("deadline", "deadline; when only a day is named use 23:59 of that day"),
        new("score", "maximum mark"), new("classes", "grade and section, only when not all classes of the channel"), new("answers", "text, files or both"), new("publish", "now, later or draft"), new("publishAt", "publication time")];
    public override string Title => Say("إنشاء واجب", "Create an assignment");
    public override string Confirm => Say("حفظ الواجب", "Save the assignment");
    public override string[][] Cues => [["create", "add ", "new ", "assign ", "give ", "publish", "أنشئ", "أضف", "اعمل", "انشر", "نزل ", "حط ", "جديد"], ["assignment", "homework", "واجب"]];

    public override async Task FormAsync(ActionForm form, CancellationToken ct)
    {
        var channel = await ChannelAsync(form, true, ct);
        if (form.Blocked) return;
        form.Text("title", Say("العنوان", "Title"), 160);
        form.LongText("text", Say("التعليمات", "Instructions"), 8000);
        var classes = channel is null ? [] : await (from target in Db.Set<ChannelSection>().AsNoTracking() join section in Db.Set<Section>().AsNoTracking() on target.SectionId equals section.Id join grade in Db.Set<Grade>().AsNoTracking() on section.GradeId equals grade.Id
                                                    where target.ChannelId == channel.Id orderby grade.NumericLevel, section.Name select new { section.Id, Grade = grade.Name, Section = section.Name }).ToListAsync(ct);
        form.PickMany("classes", Say("الشعب", "Classes"), classes.Select(c => new ActionOption(c.Id, GradeNames.DisplayName(c.Grade, Arabic) + " · " + c.Section, (GradeNames.FindStandardLevel(c.Grade)?.ToString(CultureInfo.InvariantCulture) ?? c.Grade) + " " + SchoolAction.Code(c.Section))).ToList(),
            all: true, tidy: SchoolAction.Class);
        var (_, at) = form.Publication();
        form.When("deadline", Say("آخر موعد للتسليم", "Deadline"), after: AmmanTime.TryRead(at, out var publishAt) ? publishAt : null);
        form.Number("score", Say("العلامة القصوى", "Maximum mark"), 1, 1000, (int)EducationalAssignment.DefaultMaximumScore);
        form.PickMany("answers", Say("طريقة التسليم", "Students submit"), [new("text", Say("نص", "Text"), "text|written|كتابة|نص"), new("files", Say("ملفات", "Files"), "files|file|ملف|ملفات")], all: true, tidy: words => new ChatWords(words).Has(["both", "كلاهما", "الاثنين"]) ? "text\nfiles" : words);
    }

    public override async Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct)
    {
        var (channel, way, answers) = (form.Id("channel"), form["publish"], form.Many("answers"));
        var input = new EducationalAssignmentsController.AssignmentInput { Title = form["title"], Instructions = form["text"], Deadline = form["deadline"], MaximumScore = int.Parse(form["score"], CultureInfo.InvariantCulture), SectionIds = form.Ids("classes"),
            Complete = true, Operation = way == "draft" ? "draft" : "publish", PublishAt = way == "later" ? form["publishAt"] : null, AcceptsText = answers.Contains("text"), AcceptsFiles = answers.Contains("files") };
        var result = await Pages.RunAsync<TeacherAssignmentsController>(nameof(TeacherAssignmentsController.Save), input, (page, _) => page.Save(channel, null, input, ct));
        var link = new ChatLink(Say("واجبات القناة", "Assignments of the channel"), $"/school-channels/{channel}/assignments");
        if (!result.Ok) return ActionOutcome.Failed(result.Message, link);
        return ActionOutcome.Done(way switch { "later" => Say($"سيُنشر الواجب: {form.Shown("publishAt")}.", $"The assignment will be published on {form.Shown("publishAt")}."), "draft" => Say("حُفظ الواجب كمسودة.", "The assignment is saved as a draft."), _ => Say("نُشر الواجب ووصل إشعار إلى الطلبة.", "The assignment is published and the students were notified.") }, link);
    }
}

public sealed class TeacherMeetingAction(OrbitIdentityContext db, SchoolChannelAccess access, LearningMeetingAccess meetings, NativePages pages) : TeacherAction(db, access, pages)
{
    public override string Id => "teacher.meeting";
    public override string Meaning => "Schedule an online meeting with all students of one of the teacher's channels.";
    public override IReadOnlyList<RecordParameter> Inputs => [new("channel", "name of the channel"), .. MeetingFields.Inputs];
    public override string Title => Say("جدولة اجتماع", "Schedule a meeting");
    public override string Confirm => Say("جدولة الاجتماع", "Schedule the meeting");
    public override string? Page => "Nav.Meetings";
    public override string[][] Cues => [["meeting", "online class", "اجتماع", "لقاء", "حصة أونلاين"], ["schedule", "create", "add ", "arrange", "set up", "new ", "جدول", "أنشئ", "اعمل", "رتب", "أضف", "حدد"]];

    public override async Task FormAsync(ActionForm form, CancellationToken ct)
    {
        var channel = await ChannelAsync(form, false, ct);
        if (form.Blocked) return;
        MeetingFields.Read(form);
        if (channel is null) return;
        form.Found = channel.SchoolId;
        await MeetingFields.CountAsync(form, meetings, "TeacherStudent", channel.SchoolId, channel.Id, ct);
    }

    public override Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct) => MeetingFields.SaveAsync(form, Pages, "TeacherStudent", (Guid?)form.Found, form.Id("channel"), "channel", ct);
}

/// <summary>A lesson written by the existing lesson engine as a background job. The assistant only fills in the form of the lesson page and starts the job.</summary>
public sealed class CreateLessonAction(OrbitIdentityContext db, SchoolChannelAccess access, NativePages pages, TeacherStudioAccess studio, TeacherLessonCatalog catalog, AiJobService jobs) : TeacherAction(db, access, pages)
{
    public override string Id => "teacher.lesson";
    public override string Meaning => "Generate a complete lesson with the lesson engine of ORBIT, for the teacher to review.";
    public override IReadOnlyList<RecordParameter> Inputs => [new("subject", "subject and grade, for example physics 9"), new("topic", "title of the lesson"), new("minutes", "length in minutes"), new("language", "ar or en"), new("wishes", "what the teacher asks for in the lesson")];
    public override string Title => Say("إنشاء درس", "Create a lesson");
    public override string Confirm => Say("بدء الإنشاء", "Start creating");
    public override string? Page => "Nav.Lessons";
    public override string[][] Cues => [["create", "generate", "prepare", "make ", "write ", "new ", "أنشئ", "حضر", "جهز", "اعمل", "سوي", "اكتب"], ["lesson", "درس"]];

    public override async Task FormAsync(ActionForm form, CancellationToken ct)
    {
        var page = new ChatLink(Say("مساحة الدروس", "Lesson workspace"), "/teacher/lesson-workspace");
        if (await studio.EnterAsync(Pages.User, ct) is not { } who) { form.Block(Say("إنشاء الدروس غير متاح لحسابك الآن.", "Creating lessons is not available for your account right now."), page); return; }
        var books = await catalog.BuildAsync(who, ct);
        if (!books.HasGrades) { form.Block(Say("لا توجد كتب معتمدة لإنشاء درس منها بعد.", "There is no approved textbook to create a lesson from yet."), page); return; }
        var names = books.Subjects.ToDictionary(s => s.Code, s => (s.Ar, s.En));
        var grade = form.Pick("subject", Say("المادة والصف", "Subject and grade"), books.Grades.Select(g => (Grade: g, Name: names[g.Subject])).Select(x => new ActionOption(x.Grade.Id, Arabic ? $"{x.Name.Ar} · {x.Grade.Ar}" : $"{x.Name.En} · {x.Grade.En}",
            $"{x.Name.Ar} {x.Grade.Ar}|{x.Name.En} {x.Grade.En}|{x.Name.En} {Level(x.Grade)}|{x.Name.Ar} {Level(x.Grade)}")).ToList());
        var units = grade is null ? [] : books.Units.Where(u => u.Parent.ToString() == grade.Value).Select(u => u.Id).ToHashSet();
        var lessons = books.Lessons.Where(l => units.Contains(l.Parent)).ToList();
        // A title that is exactly a lesson of the textbook means that lesson.
        if (form.Said("lesson").Length == 0 && RecordArgs.Key(form.Said("topic")) is { Length: > 0 } key && lessons.Where(l => RecordArgs.Key(l.Ar) == key || RecordArgs.Key(l.En) == key).ToList() is [var same]) form.Put("lesson", same.Id.ToString());
        var lesson = lessons.Count == 0 ? null : form.Pick("lesson", Say("درس من الكتاب", "Lesson of the textbook"), lessons.Select(l => new ActionOption(l.Id, Arabic ? l.Ar : l.En, l.Ar + "|" + l.En)).ToList(), required: false, hint: Say("اتركه فارغًا لتكتب عنوانًا من عندك.", "Leave it empty to write a title of your own."));
        if (lesson is null) form.Text("topic", Say("عنوان الدرس", "Title of the lesson"), TeacherLessonOptions.MaxLessonTitleLength, min: 2);
        form.Number("minutes", Say("المدة بالدقائق", "Minutes"), 10, 240, 45);
        form.Pick("language", Say("لغة الدرس", "Language"), [new("ar", "العربية", "arabic|عربي|ar"), new("en", "English", "english|إنجليزي|الإنجليزية|en")], preset: Say("ar", "en"));
        form.LongText("wishes", Say("ملاحظات للدرس", "Notes for the lesson"), TeacherLessonOptions.MaxInstructionsLength, required: false, hint: Say("لا تكتب أسماء طلبة أو معلومات شخصية.", "Do not write names of students or personal information."));
        form.Fact(Say("الرصيد", "Credits"), Say("يُستخدم رصيد الذكاء الاصطناعي عند نجاح الإنشاء فقط.", "AI credits are used only when the lesson is created."));
        form.Fact(Say("ما سيحدث", "What will happen"), Say("يُحفظ الدرس كمسودة لتراجعها. لا يُنشر شيء للطلبة.", "The lesson is saved as a draft for you to review. Nothing is published to students."));
    }

    private static string Level(CatalogGrade grade) => GradeNames.FindStandardLevel(grade.Ar.Split('·')[0])?.ToString(CultureInfo.InvariantCulture) ?? grade.En;

    public override async Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct)
    {
        Guid? lesson = Guid.TryParse(form["lesson"], out var id) ? id : null;
        var post = new LessonFormPost { NodeId = lesson, GradeId = form.Id("subject"), CustomLessonTitle = lesson is null ? form["topic"] : null, DurationMinutes = int.Parse(form["minutes"], CultureInfo.InvariantCulture), Language = form["language"],
            Components = [.. TeacherLessonOptions.DefaultComponents], Instructions = form["wishes"] };
        var checkedForm = await Pages.RunAsync<TeacherLessonsController>(nameof(TeacherLessonsController.JobInput), post, (page, _) => page.JobInput("create", post, ct));
        if (!checkedForm.Ok || checkedForm.Model is not TeacherStudioInput input) return ActionOutcome.Failed(checkedForm.Message, new ChatLink(Say("مساحة الدروس", "Lesson workspace"), "/teacher/lesson-workspace"));
        var sent = await jobs.SubmitAsync(Pages.User, TeacherLessonJobHandler.KindName, form.Key.ToString("N"), JsonSerializer.SerializeToElement(input, AiJobJson.Options), ct);
        return JobOutcome.Of(sent, new ChatLink(Say("مساحة الدروس", "Lesson workspace"), "/teacher/lesson-workspace"));
    }
}

/// <summary>What the job service answered, as the end of an action.</summary>
internal static class JobOutcome
{
    public static ActionOutcome Of(AiJobSubmitResult sent, ChatLink page) => sent.Job is { } job && sent.Status is "Queued" or "Existing" or "AlreadyRunning"
        ? ActionOutcome.Done(Say("بدأ الإنشاء.", "It has started.")) with { Job = sent.Job!.Id }
        : ActionOutcome.Failed(sent.Status == "Limit" ? Say("لديك طلبات أخرى قيد التنفيذ. انتظر حتى تنتهي ثم حاول مجددًا.", "You have other requests in progress. Wait until they finish, then try again.") : Say("لم يبدأ الإنشاء، ولم يُستخدم رصيدك. حاول من الصفحة.", "It did not start and no credits were used. Try it on the page."), page);
}
