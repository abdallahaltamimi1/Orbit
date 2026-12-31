using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Jobs;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Areas.Teacher.Controllers;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Infrastructure;
using Orbit.Web.Models;
using static TeacherStudioChecks;

/// <summary>Smart channels: units and scheduled posts, videos, typed assignments with their marking, reminders, and the recommendations of a student.</summary>
internal static partial class ReportFigureChecks
{
    /// <summary>Stands in for the local embedding model: a text is near when it names the same law. No model is needed to check who may see what.</summary>
    private sealed class WordMeaning : IContentMeaning
    {
        public static bool Available = true;
        public Task<IReadOnlyList<double>?> CompareAsync(IReadOnlyList<(string First, string Second)> pairs, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<double>?>(Available ? [.. pairs.Select(pair => pair.Second.Contains("force", StringComparison.OrdinalIgnoreCase) ? 0.9 : 0.2)] : null);
        public Task<IReadOnlyDictionary<Guid, double>?> NearAsync(string text, IReadOnlyList<MeaningItem> items, CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<Guid, double>?>(Available ? items.ToDictionary(item => item.Id, item => item.Text.Contains("Newton", StringComparison.OrdinalIgnoreCase) ? 0.7 : 0.3) : null);
    }

    private static async Task ClassroomAsync(IServiceProvider pages, Renderer html)
    {
        async Task<T> Db<T>(Func<OrbitIdentityContext, Task<T>> read) => await Run(pages, async s => await read(s.GetRequiredService<OrbitIdentityContext>()));
        async Task<IActionResult> Call<T>(string user, string role, Func<T, Task<IActionResult>> work, string language = "en") where T : Controller => await Run(pages, async s =>
        {
            CultureInfo.CurrentUICulture = new CultureInfo(language);
            var controller = ActivatorUtilities.CreateInstance<T>(s);
            controller.Url = new LocalUrls();
            controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = TestWorld.SignedIn(Users[user], role), RequestServices = s } };
            return await work(controller);
        });
        Task<string> Page(IActionResult result, string path, string user, string role, string language = "en") =>
            html(result is PartialViewResult partial ? new ViewResult { ViewData = partial.ViewData } : result, path, user, role, language: language);
        static int Status(IActionResult result) => result switch { ObjectResult x => x.StatusCode ?? 200, StatusCodeResult x => x.StatusCode, ContentResult x => x.StatusCode ?? 200, ViewResult x => x.StatusCode ?? 200, _ => 200 };
        Task<IActionResult> Channel(string user, string role, Func<ChannelWorkspaceController, Task<IActionResult>> work) => Call(user, role, work);
        Task<IActionResult> Teach(string user, Func<TeacherAssignmentsController, Task<IActionResult>> work, string language = "en") => Call(user, "Teacher", work, language);
        Task<IActionResult> Study(string user, Func<EducationalAssignmentsController, Task<IActionResult>> work, string language = "en") => Call(user, "Student", work, language);
        Task<int> Notices(string user, string key) => Db(db => db.Set<OrbitNotification>().CountAsync(n => n.RecipientId == Users[user] && n.EventKey.StartsWith(key)));
        Task Timer(Func<ClassroomPublisher, Task> work) => Run(pages, async s => { await work(s.GetRequiredService<ClassroomPublisher>()); return 0; });
        await Db(async db =>
        {
            foreach (var (user, name) in new[] { ("T1", "TEACHER"), ("T2", "TEACHER"), ("a1", "STUDENT"), ("a2", "STUDENT"), ("b1", "STUDENT"), ("c1", "STUDENT") })
            {
                var role = await db.Roles.Where(r => r.NormalizedName == name).Select(r => (Guid?)r.Id).SingleOrDefaultAsync();
                if (role is null) { var added = new IdentityRole<Guid>(name) { Id = Guid.NewGuid(), NormalizedName = name, ConcurrencyStamp = Guid.NewGuid().ToString("N") }; db.Roles.Add(added); await db.SaveChangesAsync(); role = added.Id; }
                if (!await db.UserRoles.AnyAsync(r => r.UserId == Users[user] && r.RoleId == role)) { db.Add(new IdentityUserRole<Guid> { UserId = Users[user], RoleId = role.Value }); await db.SaveChangesAsync(); }
            }
            // The physics channel of the reports also has the archived class 9 C, so its teacher cannot open it. These checks use a channel of 9 A and 9 B.
            db.Add(new EducationalChannel { Id = Id["Classroom"] = Guid.NewGuid(), SchoolId = Id["school"], AcademicYearId = Id["Y2"], SubjectId = Id["Physics"], OwnerUserId = Users["T1"], Kind = "School", NameEn = "Physics classroom", NameAr = "صف الفيزياء",
                SchoolTargetKey = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Guid.NewGuid().ToByteArray())), IsPrivate = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            foreach (var section in new[] { "9A", "9B" }) db.Add(new ChannelSection { ChannelId = Id["Classroom"], SchoolId = Id["school"], AcademicYearId = Id["Y2"], SectionId = Id[section], SubjectId = Id["Physics"] });
            db.Add(new LessonPlanShare { Id = Guid.NewGuid(), LessonPlanId = Id["Newton"], ChannelId = Id["Classroom"], SharedById = Users["T1"], SharedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            return 0;
        });
        var physics = Id["Classroom"];
        var soon = AmmanTime.Field(DateTimeOffset.UtcNow.AddHours(3));

        Verify.Section("Classroom: units, pinned and scheduled posts");
        var added = await Channel("T1", "Teacher", c => c.AddTopic(physics, "Forces unit", null, default));
        Verify.That(added is RedirectToActionResult, $"a teacher adds a unit ({added.GetType().Name} {Status(added)})");
        var unit = await Db(db => db.Set<ChannelTopic>().Where(x => x.ChannelId == physics && x.Title == "Forces unit").Select(x => x.Id).SingleAsync());
        Verify.That(await Channel("T1", "Teacher", c => c.AddTopic(physics, "Newton's laws", unit, default)) is RedirectToActionResult && Status(await Channel("T2", "Teacher", c => c.AddTopic(physics, "x", null, default))) == 404 &&
            Status(await Channel("a1", "Student", c => c.AddTopic(physics, "x", null, default))) is 404 or 403, "a topic goes under the unit; another teacher and a student cannot add one");
        Verify.That(await Channel("T1", "Teacher", c => c.CreatePost(physics, "Post", "Waiting post", "Newton news", null, default, unit, soon)) is RedirectToActionResult, "a post is scheduled");
        var waiting = await Db(db => db.Set<ChannelPost>().AsNoTracking().SingleAsync(x => x.Title == "Waiting post"));
        const string details = "/Views/ChannelWorkspace/Details.cshtml";
        Verify.That(!(await Page(await Channel("a1", "Student", c => c.Details(physics, default)), details, "a1", "Student")).Contains("Waiting post") && await Notices("a1", $"post:{waiting.Id:N}") == 0 &&
            (await Page(await Channel("T1", "Teacher", c => c.Details(physics, default)), details, "T1", "Teacher")).Contains("Waiting post"), "only its teacher sees it, and nobody is told yet");
        await Timer(p => p.PublishDueAsync(default));
        Verify.That(await Db(db => db.Set<ChannelPost>().AnyAsync(x => x.Id == waiting.Id && x.IsHidden)), "the timer leaves it alone before its time");
        await Db(db => db.Set<ChannelPostSetting>().Where(x => x.PostId == waiting.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.PublishAt, DateTimeOffset.UtcNow.AddMinutes(-1))));
        await Timer(p => p.PublishDueAsync(default)); await Timer(p => p.PublishDueAsync(default));
        Verify.That((await Page(await Channel("a1", "Student", c => c.Details(physics, default)), details, "a1", "Student")).Contains("Waiting post"), "at its time the class sees it");
        Verify.That(await Channel("T1", "Teacher", c => c.Pin(physics, waiting.Id, true, default)) is RedirectToActionResult && Status(await Channel("a1", "Student", c => c.Pin(physics, waiting.Id, false, default))) is 404 or 403 &&
            await Db(db => db.Set<ChannelPostSetting>().AnyAsync(x => x.PostId == waiting.Id && x.PinnedAt != null && x.TopicId == unit)), "its teacher pins it; a student cannot change that");
        Verify.That(Status(await Channel("c1", "Student", c => c.Search(physics, "Newton", default))) == 404 && Status(await Channel("c1", "Student", c => c.Details(physics, default))) == 404 && Status(await Channel("c1", "Student", c => c.Members(physics, default))) == 404, "a student of another class can open neither the search, the videos nor the members");

        Verify.Section("Videos: who may add one and who may open it");
        const string questions = """[{"id":"q1","type":"mcq","prompt":"Unit of force?","options":["Newton","Metre"],"answer":"1"},{"id":"q2","type":"short","prompt":"What changes motion?","options":[],"answer":"KEYSECRET net force"}]""";
        // Practice under a video is checked by ORBIT itself, so it has no written questions.
        const string practice = """[{"id":"q1","type":"mcq","prompt":"Unit of force?","options":["Newton","Metre"],"answer":"1","explanation":"KEYSECRET"}]""";
        var subject = await Db(db => db.Set<SubjectCatalogEntry>().Where(x => x.Code == "figures-physics").Select(x => x.Id).SingleAsync());
        VideoInput Film(string title, string visibility = "Channels", params Guid[] channels) => new() { Title = title, Source = "YouTube", YouTubeUrl = "https://www.youtube.com/watch?v=dQw4w9WgXcQ", SubjectId = subject, Grade = 9, Language = "en",
            Visibility = visibility, ChannelIds = channels, Operation = "publish", QuestionsJson = practice };
        Task<IActionResult> Films(string user, string role, Func<VideosController, Task<IActionResult>> work) => Call(user, role, work);
        var made = await Films("T1", "Teacher", c => c.Create(Film("Newton's second law", channels: physics), default));
        var film = await Db(db => db.Set<EducationalVideo>().AsNoTracking().SingleOrDefaultAsync(x => x.Title == "Newton's second law"));
        Verify.That(film is { Status: "Published" }, $"a teacher publishes a YouTube video in the own channel ({Status(made)} {(made as ContentResult)?.Content})");
        if (film is null) return;
        Verify.That(await Films("a1", "Student", c => c.Show(film.Id, default)) is ViewResult && Status(await Films("c1", "Student", c => c.Show(film.Id, default))) == 404 && Status(await Films("T2", "Teacher", c => c.Show(film.Id, default))) == 404, "the class opens it; another class and another teacher get 404");
        var player = await Page(await Films("a1", "Student", c => c.Show(film.Id, default)), "/Views/Videos/Show.cshtml", "a1", "Student");
        Verify.That(player.Contains("Unit of force?") && !player.Contains("KEYSECRET"), "the player has the questions and not the key");
        var check = JsonSerializer.Serialize(((ObjectResult)await Films("a1", "Student", c => c.Check(film.Id, new() { ["q1"] = "2" }, default))).Value);
        Verify.That(check.Contains("\"correct\":false") && !check.Contains("KEYSECRET"), "a wrong practice answer is wrong, and the key is not told");
        Verify.That(Status(await Films("T1", "Teacher", c => c.Create(Film("Elsewhere", channels: Id["Math channel"]), default))) >= 400 && !await Db(db => db.Set<EducationalVideo>().AnyAsync(x => x.Title == "Elsewhere")), "a video cannot go to the channel of another teacher");
        var written = Film("Written", channels: physics); written.QuestionsJson = questions;
        Verify.That(Status(await Films("T1", "Teacher", c => c.Create(written, default))) == 400, "a written question is refused under a video");
        var link = Film("Bad link", channels: physics); link.YouTubeUrl = "https://example.com/watch?v=dQw4w9WgXcQ";
        var fake = Film("Fake film", channels: physics); (fake.Source, fake.YouTubeUrl, fake.Video) = ("Upload", null, new FormFile(new MemoryStream("not a film at all, only text"u8.ToArray()), 0, 28, "Video", "film.mp4") { Headers = new HeaderDictionary(), ContentType = "video/mp4" });
        Verify.That(Status(await Films("T1", "Teacher", c => c.Create(link, default))) == 400 && Status(await Films("T1", "Teacher", c => c.Create(fake, default))) == 400, "another site and a file that is no film are refused");
        var draft = Film("Newton draft", channels: physics); draft.Operation = "draft";
        await Films("T1", "Teacher", c => c.Create(draft, default));
        var unfinished = await Db(db => db.Set<EducationalVideo>().AsNoTracking().SingleAsync(x => x.Title == "Newton draft"));
        Verify.That(unfinished.Status == "Draft" && Status(await Films("a1", "Student", c => c.Show(unfinished.Id, default))) == 404, "a draft is closed for students");

        Verify.Section("Videos inside posts: the post decides who sees the video and from when");
        PostVideoInput Clip(string link) => new() { Source = "YouTube", YouTubeUrl = link, VideoSubjectId = subject, VideoGrade = 9 };
        Task<IActionResult> PostWithFilm(string user, string title, string? at = null, string link = "https://youtu.be/dQw4w9WgXcQ") =>
            Channel(user, "Teacher", c => c.CreatePost(physics, "Lesson", title, "An explanation", null, default, null, at, Clip(link)));
        var attached = await PostWithFilm("T1", "Film post", soon);
        var filmPost = await Db(db => db.Set<ChannelPost>().AsNoTracking().SingleOrDefaultAsync(x => x.Title == "Film post"));
        Verify.That(filmPost is not null && await Db(db => db.Set<EducationalVideo>().AnyAsync(x => x.Id == filmPost.Id && x.Status == "Published")), $"a lesson is saved together with its video ({Status(attached)})");
        if (filmPost is null) return;
        async Task<int> Opens(string user, string role) => Status(await Films(user, role, c => c.Show(filmPost.Id, default)));
        Same("while the post waits, only its teacher opens the video", $"{await Opens("T1", "Teacher")} {await Opens("a1", "Student")} {await Opens("c1", "Student")}", "200 404 404");
        await Db(db => db.Set<ChannelPostSetting>().Where(x => x.PostId == filmPost.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.PublishAt, DateTimeOffset.UtcNow.AddMinutes(-1))));
        await Timer(p => p.PublishDueAsync(default));
        Same("at its time it opens for the class and for nobody else", $"{await Opens("a1", "Student")} {await Opens("c1", "Student")} {await Opens("T2", "Teacher")}", "200 404 404");
        var feed = await Page(await Channel("a1", "Student", c => c.Details(physics, default)), details, "a1", "Student");
        Verify.That(feed.Contains("Film post") && feed.Contains("data-cf-video") && feed.Contains($"post-{film.Id}") && !feed.Contains($"post-{unfinished.Id}"), "the feed shows the video in its lesson and the older videos as cards, no draft");
        await PostWithFilm("T2", "Stranger film"); await PostWithFilm("T1", "Wrong link", null, "https://example.com/film");
        Verify.That(!await Db(db => db.Set<ChannelPost>().AnyAsync(x => x.Title == "Stranger film" || x.Title == "Wrong link")), "another teacher and a wrong link leave no post behind");
        Verify.That(Status(await Channel("a1", "Student", c => c.RemoveVideo(physics, filmPost.Id, true, default))) is 404 or 403 && await Opens("a1", "Student") == 200, "a student cannot take the video out");
        await Channel("T1", "Teacher", c => c.RemoveVideo(physics, filmPost.Id, true, default));
        Verify.That(await Opens("a1", "Student") == 404 && await Db(db => db.Set<ChannelPost>().AnyAsync(x => x.Id == filmPost.Id && x.DeletedAt == null)), "its teacher takes the video out and the lesson stays");

        Verify.Section("Assignments: questions, scheduling and publishing");
        EducationalAssignmentsController.AssignmentInput Work(string title, string operation = "publish") => new() { Title = title, Instructions = "", Deadline = AmmanTime.Field(DateTimeOffset.UtcNow.AddDays(3)), MaximumScore = 20, Operation = operation,
            Complete = true, SectionIds = [Id["9A"], Id["9B"]], AcceptsText = true, AcceptsFiles = true, QuestionsJson = questions, Rubric = "RUBRICSECRET one point each", VideoId = film.Id, TopicId = unit };
        Task<EducationalAssignment?> Task_(string title) => Db(db => db.Set<EducationalAssignment>().AsNoTracking().SingleOrDefaultAsync(x => x.Title == title));
        var result = await Teach("T1", c => c.Save(physics, null, Work("Typed work"), default));
        var typed = await Task_("Typed work");
        Verify.That(typed is { Status: "Published" }, $"one step saves and publishes to two sections ({Status(result)} {(result as ObjectResult)?.Value})");
        if (typed is null) return;
        Same("both classes are told, a third is not", $"{await Notices("a1", $"assignment:{typed.Id:N}")} {await Notices("b1", $"assignment:{typed.Id:N}")} {await Notices("c1", $"assignment:{typed.Id:N}")}", "1 1 0");
        var other = Work("Foreign"); other.SectionIds = [Id["10A"]];
        var none = Work("No way"); (none.QuestionsJson, none.AcceptsText, none.AcceptsFiles, none.Instructions) = ("[]", false, false, "Do it");
        var hidden = Work("Draft video"); hidden.VideoId = unfinished.Id;
        var late = Work("Too late"); late.PublishAt = AmmanTime.Field(DateTimeOffset.UtcNow.AddDays(5));
        var broken = Work("Broken"); broken.QuestionsJson = """[{"id":"q1","type":"mcq","prompt":"One option","options":["A"],"answer":"4"}]""";
        var refused = 0;
        foreach (var bad in new[] { other, none, hidden, late, broken }) if (Status(await Teach("T1", c => c.Save(physics, null, bad, default))) == 400 && await Task_(bad.Title!) is null) refused++;
        Same("refused: a foreign section, no way to answer, an unpublished video, a deadline before the publication, a broken question", refused, 5);
        Verify.That(Status(await Teach("T2", c => c.Save(physics, null, Work("Stranger"), default))) == 404 && Status(await Teach("T2", c => c.Editor(physics, null, null, null, null, default))) == 404, "another teacher can neither open the dialog nor create");

        var planned = Work("Planned work"); planned.PublishAt = soon;
        await Teach("T1", c => c.Save(physics, null, planned, default));
        var plannedId = (await Task_("Planned work"))!.Id;
        const string list = "/Views/EducationalAssignments/Index.cshtml";
        var studentList = await Page(await Study("a1", c => c.Index(physics, null, null, null, default)), list, "a1", "Student");
        Verify.That(studentList.Contains("Typed work") && !studentList.Contains("Planned work") && !studentList.Contains("SECRET") && Status(await Study("a1", c => c.Submission(physics, plannedId, Microsoft.Extensions.Options.Options.Create(new SubmissionUploadLimits()), default))) == 404, "a scheduled assignment is closed for students");
        await Db(db => db.Set<AssignmentSetting>().Where(x => x.AssignmentId == plannedId).ExecuteUpdateAsync(set => set.SetProperty(x => x.PublishAt, DateTimeOffset.UtcNow.AddMinutes(-1))));
        await Timer(p => p.PublishDueAsync(default)); await Timer(p => p.PublishDueAsync(default));
        Verify.That((await Task_("Planned work"))!.Status == "Published" && await Notices("a1", $"assignment:{plannedId:N}") == 1, "at its time it is published once and the class is told once");

        Verify.Section("Assignments: the student's page and the answers");
        var limits = Microsoft.Extensions.Options.Options.Create(new SubmissionUploadLimits());
        const string submissionPage = "/Views/EducationalAssignments/Submission.cshtml";
        foreach (var language in new[] { "en", "ar" })
        {
            var sheet = await Page(await Study("a1", c => c.Submission(physics, typed.Id, limits, default), language), submissionPage, "a1", "Student", language);
            Verify.That(sheet.Contains("Unit of force?") && sheet.Contains("What changes motion?") && sheet.Contains($"/videos/{film.Id}") && !sheet.Contains("SECRET"), $"the page has the questions and the linked video, not the key and not the marking guide ({language})");
        }

        Verify.Section("Assignments: the teacher's details and the preview as a student");
        var full = Work("Every type", "draft");
        (full.MaximumScore, full.QuestionsJson) = (10, """
            [{"id":"q1","type":"mcq","prompt":"First: unit of force?","options":["Metre","Newton","Second"],"answer":"2","explanation":"KEYSECRET unit"},
             {"id":"q2","type":"tf","prompt":"Second: mass is a force.","options":[],"answer":"false"},
             {"id":"q3","type":"short","prompt":"Third: g in m/s2?","options":[],"answer":"9.8"},
             {"id":"q4","type":"short","prompt":"Fourth: what changes motion?","options":[],"answer":"KEYSECRET net force"}]
            """);
        await Teach("T1", c => c.Save(physics, null, full, default));
        var every = (await Task_("Every type"))!.Id;
        Task<IActionResult> Look(string user, Func<EducationalAssignmentsController, Task<IActionResult>> work, string language = "en") => Call(user, "Teacher", work, language);
        static bool InOrder(string page, params string[] parts) { var at = 0; foreach (var part in parts) { at = page.IndexOf(part, at, StringComparison.Ordinal); if (at < 0) return false; at += part.Length; } return true; }
        const string detailsPage = "/Views/EducationalAssignments/Details.cshtml";
        var own = await Page(await Look("T1", c => c.Details(physics, every, default)), detailsPage, "T1", "Teacher");
        Verify.That(InOrder(own, "Every type", "First: unit", "Multiple choice", "Metre", "Newton", "Correct answer", "KEYSECRET unit", "Second: mass", "True or false", "Third: g", "Numerical answer", "9.8", "Fourth: what", "Written answer", "KEYSECRET net force"),
            "the teacher sees every question in its order, with its type, its choices and its answer");
        Verify.That(own.Contains("Marks: 2.5") && own.Contains("RUBRICSECRET") && own.Contains("Maximum score") && own.Contains($"/assignments/{every}/preview"), "and the marks, the marking guide and the way to the preview");
        var submissionsBefore = await Db(db => db.Set<AssignmentSubmission>().CountAsync());
        foreach (var language in new[] { "en", "ar" })
            foreach (var id in new[] { every, typed.Id })
            {
                var preview = await Page(await Look("T1", c => c.Preview(physics, id, limits, default), language), submissionPage, "T1", "Teacher", language);
                Verify.That((id == every ? InOrder(preview, "First: unit", "Metre", "Newton", "Second", "Second: mass", "Third: g", "Fourth: what") : preview.Contains("What changes motion?")) &&
                    !preview.Contains("SECRET") && !preview.Contains("9.8") && !preview.Contains("is-right") && !preview.Contains(" checked"), $"the preview has the questions of the student and no answer ({language})");
                Verify.That(!preview.Contains($"action=\"/school-channels/{physics}/assignments/{id}/submission") && preview.Contains(language == "ar" ? "معاينة كطالب" : "Preview as Student"), $"and nothing to send ({language})");
            }
        Verify.That(await Db(db => db.Set<AssignmentSubmission>().CountAsync()) == submissionsBefore, "a preview creates no submission");
        Verify.That(Status(await Look("T2", c => c.Details(physics, every, default))) == 404 && Status(await Look("T2", c => c.Preview(physics, every, limits, default))) == 404 && Status(await Look("T1", c => c.Preview(Id["Math channel"], every, limits, default))) == 404,
            "another teacher opens neither, and neither does an address with another channel");
        Verify.That(await Study("a1", c => c.Details(physics, typed.Id, default)) is RedirectToActionResult { ActionName: "Submission" } && Status(await Study("a1", c => c.Details(physics, every, default))) == 404, "a student never gets the teacher's page, and a draft not at all");
        static string? RoleOf(string action) => typeof(EducationalAssignmentsController).GetMethod(action)!.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single().Roles;
        Same("only teachers may preview, only students may send", $"{RoleOf("Preview")} {RoleOf("SaveSubmission")}", "Teacher Student");
        await Db(async db => { db.RemoveRange(await db.Set<AssignmentSection>().Where(x => x.AssignmentId == every).ToListAsync()); db.RemoveRange(await db.Set<AssignmentSetting>().Where(x => x.AssignmentId == every).ToListAsync());
            await db.SaveChangesAsync(); return await db.Set<EducationalAssignment>().Where(x => x.Id == every).ExecuteDeleteAsync(); });

        Verify.Section("Assignments: the preview of an unsaved assignment");
        var assignmentsBefore = await Db(db => db.Set<EducationalAssignment>().CountAsync());
        foreach (var language in new[] { "en", "ar" })
        {
            var unsaved = await Page(await Teach("T1", c => c.Preview(physics, Work("Not saved"), limits, default), language), "/Areas/Teacher/Views/TeacherAssignments/_Preview.cshtml", "T1", "Teacher", language);
            Verify.That(unsaved.Contains("Not saved") && unsaved.Contains("Unit of force?") && unsaved.Contains($"/videos/{film.Id}") && !unsaved.Contains("SECRET") && !unsaved.Contains("<form"), $"the dialog shows the student's fields without the key, and nothing to send ({language})");
        }
        var wayless = Work("No way"); (wayless.QuestionsJson, wayless.AcceptsText, wayless.AcceptsFiles) = ("[]", false, false);
        Verify.That(Status(await Teach("T1", c => c.Preview(physics, wayless, limits, default))) == 400 && Status(await Teach("T2", c => c.Preview(physics, Work("Stranger"), limits, default))) == 404, "no way to answer is refused, and another teacher gets 404");
        Verify.That(await Db(db => db.Set<EducationalAssignment>().CountAsync()) == assignmentsBefore, "the preview stores no assignment");

        Verify.Section("Assignments: sending the answers");
        Task<IActionResult> Send(string user, Dictionary<string, string?> answers, string? own = null, string? version = null) => Study(user, c => c.SaveSubmission(physics, typed.Id, new() { Version = version, Text = own, Answers = answers }, limits, default));
        await Send("a1", []); await Send("a1", new() { ["q1"] = "9" });
        Verify.That(!await Db(db => db.Set<AssignmentSubmission>().AnyAsync(x => x.AssignmentId == typed.Id)), "an empty submission and an option that does not exist are refused");
        Verify.That(Status(await Send("c1", new() { ["q1"] = "1" })) == 404, "a student of another class cannot submit");
        var sent = await Send("a1", new() { ["q1"] = "1", ["q2"] = "The net force", ["zz"] = "ignored" });
        var work = await Db(db => db.Set<AssignmentSubmission>().AsNoTracking().SingleOrDefaultAsync(x => x.AssignmentId == typed.Id && x.StudentId == Id["a1"]));
        Verify.That(work is not null && !work.Text.Contains("SECRET") && await Db(db => db.Set<SubmissionAnswerSet>().AnyAsync(x => x.SubmissionId == work.Id && !x.AnswersJson.Contains("zz"))), $"the answers are stored ({Status(sent)} {(sent as ContentResult)?.Content})");
        if (work is null) return;
        Verify.That(await Send("a1", new() { ["q1"] = "2", ["q2"] = "The net force" }, "My own words", Convert.ToHexString(work.Version)) is not ObjectResult && await Db(db => db.Set<AssignmentSubmission>().AnyAsync(x => x.Id == work.Id && x.Text == "My own words")), "before the deadline the student changes the answers");

        Verify.Section("Assignments: marking");
        const string review = "/Areas/Teacher/Views/TeacherAssignments/SubmissionReview.cshtml";
        var marking = await Page(await Teach("T1", c => c.SubmissionReview(physics, typed.Id, work.Id, default)), review, "T1", "Teacher");
        Verify.That(marking.Contains("KEYSECRET") && marking.Contains("RUBRICSECRET") && marking.Contains("My own words") && Status(await Teach("T2", c => c.SubmissionReview(physics, typed.Id, work.Id, default))) == 404, "the teacher sees key, guide and answers; another teacher gets 404");
        EducationalAssignmentsController.EvaluationInput Mark(string operation, bool confirmed) => new() { Operation = operation, Score = 15.5m, Feedback = "Good work", Confirmed = confirmed, Version = "" };
        await Teach("T1", c => c.SaveEvaluation(physics, typed.Id, work.Id, Mark("send", false), default));
        Verify.That(!await Db(db => db.Set<AssignmentEvaluation>().AnyAsync(x => x.SubmissionId == work.Id)), "a mark is not sent without the teacher's confirmation");
        await Teach("T1", c => c.SaveEvaluation(physics, typed.Id, work.Id, Mark("send", true), default));
        Same("one step saves and releases, and the history has both", await Db(async db => string.Join(",", await db.Set<AssignmentEvaluationAudit>().Where(x => db.Set<AssignmentEvaluation>().Any(e => e.Id == x.EvaluationId && e.SubmissionId == work.Id)).OrderBy(x => x.Revision).Select(x => x.Action).ToListAsync())), "Created,Published");
        var graded = await Page(await Study("a1", c => c.Submission(physics, typed.Id, limits, default)), submissionPage, "a1", "Student");
        Verify.That(graded.Contains("15.5") && graded.Contains("Good work") && !graded.Contains("SECRET"), "the student sees score and feedback, still not the key");
        await Teach("T1", c => c.Save(physics, null, Work("Kept as draft", "draft"), default));
        var teacherList = await Page(await Teach2(), list, "T1", "Teacher");
        Verify.That(teacherList.Contains("Typed work") && teacherList.Contains("Kept as draft") && !(await Page(await Study("a1", c => c.Index(physics, null, null, null, default)), list, "a1", "Student")).Contains("Kept as draft"), "the teacher's list has published work and drafts, the student's has no drafts");
        async Task<IActionResult> Teach2() => await Call<EducationalAssignmentsController>("T1", "Teacher", c => c.Index(physics, null, null, null, default));
        foreach (var language in new[] { "en", "ar" })
        {
            var dialog = await Page(await Teach("T1", c => c.Editor(physics, null, null, null, null, default), language), "/Areas/Teacher/Views/TeacherAssignments/_Editor.cshtml", "T1", "Teacher", language);
            Verify.That(dialog.Contains("name=\"SectionIds\"") && dialog.Contains("name=\"PublishAt\"") && dialog.Contains(film.Id.ToString()) && !dialog.Contains(unfinished.Id.ToString()), $"the dialog offers sections, schedule and published videos only ({language})");
            Verify.That(new[] { "manual", "ai", "import" }.All(way => dialog.Contains($"data-aw-choose=\"{way}\"")) && dialog.Contains("data-aw-preview") && dialog.Split("name=\"QuestionsJson\"").Length == 2 && !dialog.Contains(language == "ar" ? "بتوقيت" : "Amman"),
                $"it has three ways to create, one question editor and labels without a time zone ({language})");
        }

        Verify.Section("Assignments: one reminder for each deadline");
        await Db(db => db.Set<EducationalAssignment>().Where(x => x.Id == typed.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.DueAt, DateTimeOffset.UtcNow.AddHours(5)).SetProperty(x => x.PublishedAt, DateTimeOffset.UtcNow.AddDays(-4))));
        await Timer(p => p.RemindAsync(default)); await Timer(p => p.RemindAsync(default));
        Same("a student who submitted, one who did not (the timer ran twice), another class", $"{await Notices("a1", $"assignment-due:{typed.Id:N}")} {await Notices("a2", $"assignment-due:{typed.Id:N}")} {await Notices("c1", $"assignment-due:{typed.Id:N}")}", "0 1 0");

        Verify.Section("AI suggestions: who may ask, and that nothing is published");
        async Task<string?> Ask(string user, string kind, object input) => await Run(pages, async s =>
        {
            var handler = s.GetServices<IAiJobHandler>().Single(x => x.Kind == kind);
            var plan = await handler.PlanAsync(new AiPrincipal(Users[user].ToString(), AiRole.Teacher, null, null), JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web), default);
            return plan.Error;
        });
        object Draft(Guid channel, int choice = 3) => new { channelId = channel, topic = "Newton's laws", language = "en", choice, trueFalse = 0, written = 1, activity = false };
        Same("a draft: own channel, foreign channel, too many questions; a comparison: own submission, foreign teacher", string.Join(" ", new[]
        {
            await Ask("T1", "AssignmentDraft", Draft(physics)) ?? "ok", await Ask("T2", "AssignmentDraft", Draft(physics)) ?? "ok", await Ask("T1", "AssignmentDraft", Draft(physics, 40)) ?? "ok",
            await Ask("T1", "AnswerReview", new { submissionId = work.Id }) ?? "ok", await Ask("T2", "AnswerReview", new { submissionId = work.Id }) ?? "ok"
        }), "ok NotFound Invalid ok NotFound");
        var suggestion = Guid.NewGuid();
        await Db(async db => { db.Add(new ContentSuggestion { Id = suggestion, OwnerUserId = Users["T1"], Kind = "AssignmentDraft", ResultJson = "{}", CreatedAt = DateTimeOffset.UtcNow }); return await db.SaveChangesAsync(); });
        Verify.That(await Call<ClassroomSuggestionsController>("T1", "Teacher", c => c.Show(suggestion, default)) is ContentResult && await Call<ClassroomSuggestionsController>("T2", "Teacher", c => c.Show(suggestion, default)) is NotFoundResult, "a suggestion opens for the teacher who asked, and for nobody else");
        static bool Only(Type controller, string role) => controller.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Any(x => x.Roles == role);
        Verify.That(Only(typeof(ClassroomSuggestionsController), "Teacher") && Only(typeof(LearningRecommendationsController), "Student") &&
            typeof(LearningRecommendationsController).GetMethod("Index")!.GetCustomAttributes(typeof(EnableRateLimitingAttribute), true).Cast<EnableRateLimitingAttribute>().Single().PolicyName == WorkRateLimits.Recommendations, "the new addresses belong to one role, and recommendations have a limit of their own");

        Verify.Section("Recommendations: only what this student may open");
        await Films("T1", "Teacher", c => c.Create(Film("Newton for everyone", "Platform"), default));
        await Films("T1", "Teacher", c => c.Create(Film("Cooking pasta", channels: physics), default));
        async Task<string> Fits(string user) => await Run(pages, async s =>
        {
            CultureInfo.CurrentUICulture = new CultureInfo("en");
            var found = await s.GetRequiredService<LearningRecommendations>().ForAsync(Users[user], TestWorld.SignedIn(Users[user], "Student"), new StudiedLesson("figures-physics", 9, "Newton's laws", "en", "Newton's second law links net force and acceleration."), default);
            return string.Join("; ", found.Select(x => $"{x.Kind} {x.Title}").Order(StringComparer.Ordinal));
        });
        var everyone = await Db(db => db.Set<EducationalVideo>().AnyAsync(x => x.Title == "Newton for everyone" && x.Status == "Published"));
        Same("the class: its shared lesson and videos, no draft, no other topic, no assignment, no lesson that is not shared", await Fits("a1"), "Plan Newton; " + (everyone ? "Video Newton for everyone; " : "") + "Video Newton's second law");
        Same("a student of another class: nothing of the private channel", await Fits("c1"), everyone ? "Video Newton for everyone" : "");
        WordMeaning.Available = false;
        Same("without embeddings the bilingual topic still finds authorized Newton material", await Fits("a1"), "Plan Newton; " + (everyone ? "Video Newton for everyone; " : "") + "Video Newton's second law");
        WordMeaning.Available = true;
        var session = Guid.NewGuid();
        var student = await Run(pages, async s => await s.GetRequiredService<Orbit.Web.Ai.IAiPrincipalResolver>().ResolveAsync(TestWorld.SignedIn(Users["a1"], "Student")));
        await Db(async db =>
        {
            var node = new AiCurriculumNode { Id = Guid.NewGuid(), Kind = "Country", Code = "classroom-newton", NameAr = "قوانين نيوتن", NameEn = "Newton's laws", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            db.Add(node);
            AiCurriculumNode Child(AiCurriculumNode parent, string kind, string code)
            {
                var child = new AiCurriculumNode { Id = Guid.NewGuid(), ParentId = parent.Id, Kind = kind, Code = code, NameAr = code, NameEn = code, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
                db.Add(child);
                return child;
            }
            var edition = Child(Child(node, "Curriculum", "classroom"), "Edition", "test");
            var subjectNode = Child(Child(edition, "Grade", "9"), "Subject", "figures-physics");
            var feature = await db.Set<AiFeatureSwitch>().SingleAsync(row => row.Feature == "StudentLearning");
            feature.IsEnabled = true;
            await db.SaveChangesAsync();
            db.Add(new AiLearningSession { Id = session, SchoolId = Guid.TryParse(student.SchoolId, out var school) ? school : null, CurriculumEditionId = edition.Id, CurriculumNodeId = subjectNode.Id, StudentUserId = Users["a1"], GradeCode = "9", SubjectCode = "figures-physics", Topic = "Newton's laws", Language = "en", Stage = "Learn", StateJson = """{"explanation":"Newton's second law."}""", CreatedAt = DateTimeOffset.UtcNow, LastActivityAt = DateTimeOffset.UtcNow });
            return await db.SaveChangesAsync();
        });
        var more = await Call<LearningRecommendationsController>("a1", "Student", c => c.Index(session, default));
        foreach (var language in new[] { "en", "ar" })
            Verify.That((await Page(more, "/Views/StudentAiLearning/_Recommendations.cshtml", "a1", "Student", language)).Contains($"/videos/{film.Id}"), $"the section links to the video ({language})");
        Verify.That(await Call<LearningRecommendationsController>("a2", "Student", c => c.Index(session, default)) is NotFoundResult, "the lesson of another student has no recommendations for this one");
        // The refusals that do not depend on whose lesson it is: another role, a closed account, a password that must be changed, and the switch of the feature.
        async Task<bool> Refused(string role = "Student") => await Call<LearningRecommendationsController>("a1", role, c => c.Index(session, default)) is NotFoundResult;
        Verify.That(await Refused("Teacher") && await Refused("School"), "recommendations are refused for another role, even on the same account");
        await Db(db => db.Users.Where(x => x.Id == Users["a1"]).ExecuteUpdateAsync(set => set.SetProperty(x => x.AccountStatus, "Suspended")));
        var closed = await Refused();
        await Db(db => db.Users.Where(x => x.Id == Users["a1"]).ExecuteUpdateAsync(set => set.SetProperty(x => x.AccountStatus, "Active").SetProperty(x => x.MustChangePassword, true)));
        var pending = await Refused();
        await Db(db => db.Users.Where(x => x.Id == Users["a1"]).ExecuteUpdateAsync(set => set.SetProperty(x => x.MustChangePassword, false)));
        await Db(db => db.Set<AiFeatureSwitch>().Where(x => x.Feature == "StudentLearning").ExecuteUpdateAsync(set => set.SetProperty(x => x.IsEnabled, false)));
        var off = await Refused();
        await Db(db => db.Set<AiFeatureSwitch>().Where(x => x.Feature == "StudentLearning").ExecuteUpdateAsync(set => set.SetProperty(x => x.IsEnabled, true)));
        Verify.That(closed && pending && off && !await Refused(), "a closed account, a pending password change and a switched off feature give no recommendations, and everything works again afterwards");

        await Films("T1", "Teacher", c => c.Remove(film.Id, true, default));
        Verify.That(Status(await Films("a1", "Student", c => c.Show(film.Id, default))) == 404 && !(await Fits("a1")).Contains("second law"), "a removed video is gone from the player and the recommendations");
    }
}
