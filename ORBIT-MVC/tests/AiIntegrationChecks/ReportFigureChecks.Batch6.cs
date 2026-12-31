using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Orbit.Web.Ai;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Models;
using static TeacherStudioChecks;

/// <summary>Batch 6: educational meetings, the professional portfolio, and who may use the hosted model in the normal application.</summary>
internal static partial class ReportFigureChecks
{
    private static async Task MeetingsAsync(IServiceProvider pages, Renderer html)
    {
        Verify.Section("Educational meetings: chosen students, whole channel, announcements, notifications and privacy");
        const string index = "/Views/LearningMeetings/Index.cshtml", details = "/Views/LearningMeetings/Details.cshtml";
        const string link = "https://meet.google.com/abc-defg-hij";
        var (school, math) = (Id["school"], Id["Math channel"]);
        async Task<T> Db<T>(Func<OrbitIdentityContext, Task<T>> read) => await Run(pages, async s => await read(s.GetRequiredService<OrbitIdentityContext>()));
        async Task<IActionResult> Call(string user, string role, Func<LearningMeetingsController, Task<IActionResult>> work) => await Run(pages, async s =>
        {
            CultureInfo.CurrentUICulture = new CultureInfo("en");
            var controller = ActivatorUtilities.CreateInstance<LearningMeetingsController>(s);
            controller.Url = new LocalUrls();
            controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = TestWorld.SignedIn(Users[user], role), RequestServices = s } };
            return await work(controller);
        });
        // Notifications go only to accounts that hold the role.
        await Db(async db =>
        {
            foreach (var (user, name) in new[] { ("T2", "TEACHER"), ("a1", "STUDENT"), ("a2", "STUDENT"), ("a3", "STUDENT") })
            {
                var role = await db.Roles.Where(r => r.NormalizedName == name).Select(r => r.Id).SingleAsync();
                if (!await db.UserRoles.AnyAsync(r => r.UserId == Users[user] && r.RoleId == role)) db.Add(new IdentityUserRole<Guid> { UserId = Users[user], RoleId = role });
            }
            return await db.SaveChangesAsync();
        });
        LearningMeetingsController.MeetingInput Input(string title, string? audience, params string[] students) => new()
        {
            Kind = "TeacherStudent", SchoolId = school, ChannelId = math, Title = title, ExternalUrl = link, Start = "2099-03-01T10:00", DurationMinutes = 45,
            Audience = audience, PersonIds = students.Select(key => Users[key]).ToArray(), Key = Guid.NewGuid()
        };
        async Task<Guid?> Create(LearningMeetingsController.MeetingInput input) => await Call("T2", "Teacher", c => c.Save(input, default)) is RedirectToActionResult to ? (Guid)to.RouteValues!["id"]! : null;
        Task<int> Announcements(Guid id) => Db(db => db.Set<ChannelPost>().CountAsync(p => p.Id == id && p.ChannelId == math && p.Kind == "Announcement"));
        Task<int> Notices(Guid id, string user) => Db(db => db.Set<OrbitNotification>().CountAsync(n => n.EventKey.StartsWith("meeting:" + id.ToString("N")) && n.RecipientId == Users[user]));
        Task<int> Invited(Guid id) => Db(db => db.Set<MeetingRecipient>().CountAsync(r => r.MeetingId == id));
        async Task<bool> Sees(Guid id, string user, string role = "Student") => await Call(user, role, c => c.Details(id, default)) is ViewResult;
        async Task<LearningMeetingsController.MeetingInput> Edit(Guid id, string start) => await Db(async db =>
        {
            var row = await db.Set<LearningMeeting>().SingleAsync(m => m.Id == id);
            return new LearningMeetingsController.MeetingInput { Id = id, Version = Convert.ToHexString(row.Version), Kind = row.Kind, SchoolId = row.SchoolId, ChannelId = row.ChannelId, Title = row.Title,
                Description = row.Description, ExternalUrl = row.ExternalUrl, Start = start, DurationMinutes = 45 };
        });

        // The students of a channel, only for its teacher.
        var people = (await Call("T2", "Teacher", c => c.Students(math, default)) as JsonResult)?.Value as List<LearningMeetingAccess.Person> ?? [];
        Verify.That(people.Count > 2 && people.Any(p => p.Id == Users["a1"]) && people.All(p => p.Id != Users["b1"]), "the teacher gets the students of the channel and nobody else");
        Verify.That(await Call("T1", "Teacher", c => c.Students(math, default)) is NotFoundResult && await Call("T1", "Teacher", c => c.Students(Id["Old channel"], default)) is NotFoundResult,
            "another teacher's channel and a channel of an archived year give no names");

        // What is refused.
        var before = await Db(db => db.Set<LearningMeeting>().CountAsync());
        foreach (var (why, input) in new[]
                 {
                     ("no audience", Input("x", null)), ("an empty choice", Input("x", "students")), ("a student of another class", Input("x", "students", "a1", "b1")),
                     ("a link that opens a new room for everyone", Input("x", "channel")), ("a foreign link", Input("x", "channel"))
                 })
        {
            if (why.StartsWith("a link")) input.ExternalUrl = "https://meet.google.com/new";
            if (why.StartsWith("a foreign")) input.ExternalUrl = "https://meet.google.com.example.org/abc";
            Verify.That(await Call("T2", "Teacher", c => c.Save(input, default)) is BadRequestObjectResult, "refused: " + why);
        }
        Verify.That(await Call("T1", "Teacher", c => c.Save(Input("x", "channel"), default)) is NotFoundResult && await Call("a1", "Student", c => c.Save(Input("x", "channel"), default)) is ForbidResult,
            "refused: another teacher and a student");
        Verify.That(await Db(db => db.Set<LearningMeeting>().CountAsync()) == before, "a refused request saves nothing");

        // One student.
        var single = (await Create(Input("Extra help", "students", "a1")))!.Value;
        Verify.That(await Invited(single) == 1 && await Announcements(single) == 0 && await Notices(single, "a1") == 1 && await Notices(single, "a2") == 0, "one student: one personal notification and nothing in the channel");
        Verify.That(await Sees(single, "a1") && !await Sees(single, "a2") && !await Sees(single, "manager", "School") && !await Sees(single, "T1", "Teacher"), "a classmate, the school manager and another teacher do not see it");
        Verify.That(await Call("T2", "Teacher", c => Later(c, Edit(single, "2099-03-02T11:00"))) is RedirectToActionResult && await Invited(single) == 1 && !await Sees(single, "a2"), "a new time keeps the one student: the class is not invited");
        Verify.That(await Notices(single, "a1") == 2 && await Db(db => db.Set<OrbitNotification>().AnyAsync(n => n.EventKey.StartsWith("meeting:" + single.ToString("N")) && n.Message.StartsWith("تغيّر موعد"))), "the student is told about the new time");
        await Call("T2", "Teacher", c => Later(c, Edit(single, "2099-03-02T11:00")));
        Verify.That(await Notices(single, "a1") == 2, "saving without a change notifies nobody");
        var pair = (await Create(Input("Two students", "students", "a1", "a2")))!.Value;
        Verify.That(await Invited(pair) == 2 && await Sees(pair, "a2") && !await Sees(pair, "a3"), "several students: exactly the chosen ones");
        var forStudent = await html(await Call("a1", "Student", c => c.Details(pair, default)), details, "a1", "Student");
        var forTeacher = await html(await Call("T2", "Teacher", c => c.Details(pair, default)), details, "T2", "Teacher");
        var second = people.Single(p => p.Id == Users["a2"]).Name;
        Verify.That(!forStudent.Contains(second) && !forStudent.Contains("meeting-edit") && forStudent.Contains(link) && forTeacher.Contains(second) && forTeacher.Contains("meeting-edit"), "a student can join and does not see who else was invited; the teacher sees both and can reschedule");

        // A tampered form with the number of a post that exists already.
        var foreignPost = await Db(async db =>
        {
            var row = new ChannelPost { Id = Guid.NewGuid(), ChannelId = Id["Physics channel"], AuthorId = Users["T1"], Kind = "Post", Title = "Not yours", Body = "Keep me", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
            db.Add(row); await db.SaveChangesAsync(); return row.Id;
        });
        var tampered = Input("Tampered", "channel"); tampered.Key = foreignPost;
        var other = (await Create(tampered))!.Value;
        Verify.That(other != foreignPost && await Db(db => db.Set<ChannelPost>().AnyAsync(p => p.Id == foreignPost && p.Title == "Not yours" && p.Body == "Keep me")), "a meeting can never take over an existing channel post");
        await Db(async db => { await db.Set<ChannelPost>().Where(p => p.Id == other || p.Id == foreignPost).ExecuteDeleteAsync(); await db.Set<MeetingRecipient>().Where(r => r.MeetingId == other).ExecuteDeleteAsync(); return await db.Set<LearningMeeting>().Where(m => m.Id == other).ExecuteDeleteAsync(); });

        // The whole channel.
        var form = Input("Revision", "channel");
        var wide = (await Create(form))!.Value;
        Verify.That(await Create(form) == wide && await Announcements(wide) == 1 && await Notices(wide, "a1") == 1 && await Invited(wide) == people.Count, "the same form sent twice makes one meeting, one announcement and one notification");
        await Call("T2", "Teacher", c => Later(c, Edit(wide, "2099-03-05T09:30")));
        var post = await Db(db => db.Set<ChannelPost>().AsNoTracking().SingleAsync(p => p.Id == wide));
        Verify.That(await Announcements(wide) == 1 && post.Body.Contains("2099-03-05 09:30") && !post.Body.Contains("meet.google.com") && await Notices(wide, "a1") == 2, "a new time rewrites the announcement, which does not hold the link");
        await Db(db => db.Set<MeetingRecipient>().Where(r => r.MeetingId == wide && r.UserId == Users["a3"]).ExecuteDeleteAsync());
        Verify.That(await Sees(wide, "a3") && !await Sees(wide, "b1"), "a student who joined the channel later sees a meeting of the whole channel; another class does not");
        var list = (LearningMeetingsController.MeetingIndex)((ViewResult)await Call("a3", "Student", c => c.Index(default))).Model!;
        Same("the list of that student", string.Join(",", list.Items.Select(i => i.Title)), "Revision");
        Verify.That(((LearningMeetingsController.MeetingIndex)((ViewResult)await Call("b1", "Student", c => c.Index(default))).Model!).Items.Count == 0, "the list of a student of another class is empty");
        foreach (var language in new[] { "en", "ar" })
        {
            var page = await html(await Call("T2", "Teacher", c => c.Index(default)), index, "T2", "Teacher", language: language);
            Verify.That(page.Contains(language == "ar" ? "الاجتماعات" : "Meetings") && page.Contains("href=\"/meetings\"") && page.Contains("name=\"Audience\"") && page.Contains("Extra help") && !page.Contains("name=\"Subject\""), $"({language}) the teacher's page has both tabs, the short form and the meetings");
        }
        var studentPage = await html(await Call("a1", "Student", c => c.Index(default)), index, "a1", "Student");
        Verify.That(!studentPage.Contains("href=\"/meetings\"") && !studentPage.Contains("meeting-create") && studentPage.Contains(link), "a student has no recruitment tab and no form, and can join");
        var version = await Db(async db => Convert.ToHexString((await db.Set<LearningMeeting>().SingleAsync(m => m.Id == wide)).Version));
        Verify.That(await Call("T1", "Teacher", c => c.Cancel(wide, version, default)) is NotFoundResult && await Call("T2", "Teacher", c => c.Cancel(wide, version, default)) is RedirectToActionResult, "only the organizer cancels");
        post = await Db(db => db.Set<ChannelPost>().AsNoTracking().SingleAsync(p => p.Id == wide));
        Verify.That(post.Title.Contains("cancelled") && await Announcements(wide) == 1 && await Notices(wide, "a1") == 3, "a cancellation is written into the same announcement and told once");
        Verify.That(((LearningMeetingsController.MeetingIndex)((ViewResult)await Call("a1", "Student", c => c.Index(default, "past"))).Model!).Items.Any(i => i.Id == wide && i.State == "Cancelled"), "a cancelled meeting moves to the past ones");

        static async Task<IActionResult> Later(LearningMeetingsController c, Task<LearningMeetingsController.MeetingInput> input) => await c.Save(await input, default);
    }

    private static async Task PortfolioAsync(IServiceProvider pages, Renderer html)
    {
        Verify.Section("Professional portfolio: the old texts, the editor and the preview as a school");
        const string view = "/Views/TeacherWorkspace/Profile.cshtml", editor = "/Views/Account/TeachingProfile.cshtml";
        var line = $"بكالوريوس{PortfolioText.Separator}Physics{PortfolioText.Separator}2018";
        CultureInfo.CurrentUICulture = new CultureInfo("en");
        Same("a stored choice in English", PortfolioText.Record(line), "Bachelor's degree · Physics · 2018");
        Same("a period until today", PortfolioText.Record("Teacher · 2019 - حتى الآن"), "Teacher · 2019 - Present");
        Same("a teacher's own words stay as they are", PortfolioText.Record("Ten years in Amman - and more") + "|" + PortfolioText.Show("B.Ed."), "Ten years in Amman - and more|B.Ed.");

        await Run(pages, async s => await s.GetRequiredService<OrbitIdentityContext>().Set<TeacherRecord>().Where(t => t.UserId == Users["T2"]).ExecuteUpdateAsync(set => set
            .SetProperty(t => t.Qualification, "B.Ed.").SetProperty(t => t.Education, line).SetProperty(t => t.Skills, "إدارة الصف\nOrigami").SetProperty(t => t.ShareWithSchools, false).SetProperty(t => t.ShareCV, false)));
        async Task<TeacherWorkspaceController.ProfileModel?> Open(string user, string role, bool preview, Guid? id = null) => (await Run(pages, async s =>
        {
            var controller = ActivatorUtilities.CreateInstance<TeacherWorkspaceController>(s);
            controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = TestWorld.SignedIn(Users[user], role), RequestServices = s } };
            return await controller.Profile(id, id is null ? null : Id["school"], default, preview);
        }) as ViewResult)?.Model as TeacherWorkspaceController.ProfileModel;
        var own = await Open("T2", "Teacher", false);
        var seen = await Open("T2", "Teacher", true);
        Verify.That(own is { Preview: false } && seen is { Preview: true, Discoverable: false }, "the preview knows that schools cannot find this portfolio now");
        Verify.That(await Open("manager", "School", true, own!.Id) is null, "the preview address opens nothing for a school when the portfolio is hidden");
        var shown = await html(new ViewResult { ViewData = new(new EmptyModelMetadataProvider(), new ModelStateDictionary()) { Model = seen } }, view, "T2", "Teacher");
        Verify.That(shown.Contains("Classroom management") && shown.Contains("Origami") && shown.Contains("Bachelor's degree · Physics · 2018") && shown.Contains("B.Ed.") && !shown.Contains("pf-visibility"), "the preview shows the texts in the reader's language and none of the owner's controls");

        foreach (var language in new[] { "en", "ar" })
        {
            var data = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary()) { Model = new AccountController.TeachingProfileInput { Qualification = "B.Ed.", ExperienceYears = 45, Skills = "Origami", Education = line, HasCv = true } };
            data["Subjects"] = new List<SubjectCatalogEntry>();
            var page = await html(new ViewResult { ViewData = data }, editor, "T2", "Teacher", language: language);
            Verify.That(page.Contains("<option value=\"B.Ed.\" selected") && page.Contains("<option value=\"45\" selected") && page.Contains("Origami</textarea>") && page.Contains(line + "</textarea>"), $"({language}) everything saved earlier is still in the form");
            Verify.That(new[] { "pt-Education", "pt-Positions", "pt-Certifications", "pt-bio", "name=\"cv\"", "name=\"removeCv\"", "preview=true" }.All(page.Contains), $"({language}) the dialogs, the CV and the preview are there");
        }
    }

    /// <summary>Reads made-up files. The real key file is never opened and nothing is sent.</summary>
    private static void HostedTrial()
    {
        Verify.Section("NVIDIA in the normal application: open to every teacher and student, only in Development, and only for approved texts");
        var file = Path.Combine(Path.GetTempPath(), $"orbit-approvals-{Guid.NewGuid():N}.json");
        (string Line, IConfiguration Settings, int KeyReads) Start(object? approvals, string environment = "Development", string? key = "made-up-key")
        {
            if (approvals is string text) File.WriteAllText(file, text); else if (approvals is not null) File.WriteAllText(file, JsonSerializer.Serialize(approvals)); else File.Delete(file);
            var settings = new ConfigurationManager();
            settings.AddJsonFile(Path.Combine(HostedLessonEvaluation.Repository(), "Orbit.Web", "appsettings.Development.json"));
            settings["Orbit:Ai:HostedTrial:ApprovalsFile"] = file; settings["Orbit:Ai:HostedTrial:KeyFile"] = "made-up";
            var reads = 0;
            var line = HostedTrialSettings.Apply(settings, new TrialHost(environment), _ => { reads++; return key; });
            return (line, settings, reads);
        }
        try
        {
            var account = Guid.NewGuid().ToString();
            var routes = Start(null).Settings.GetSection("Orbit:Ai:Providers:Routes").GetChildren().ToDictionary(x => x.Key, x => x.Value);
            Verify.That(new[] { "TeacherLessonPlan", "PracticeQuestions", "AnswerQuestion", "Tutor", "Explain", "Hint", "Summarize", "ReportAnalysis" }.All(task => routes[task] == "nvidia-super") && routes.Count == 8, "the eight tasks go to the approved model and nothing else does");
            var plain = Start(null).Settings;
            Same("the model, the local model and the embeddings", $"{plain["Orbit:Ai:Providers:Hosted:nvidia-super:Model"]} {plain["Orbit:Ai:Ollama:ChatModel"]} {plain["Orbit:Ai:Ollama:EmbeddingModel"]}", "nvidia/nemotron-3.5-super-vl-120b-a12b gemma3:4b bge-m3");
            Verify.That(plain["Orbit:Ai:Providers:HostedTextbookTransmissionApproved"] is null && plain["Orbit:Ai:Providers:HostedUserTextApproved"] is null, "there is no general approval for textbooks or typed text");
            Same("who may use it", string.Join("; ", plain.GetSection("Orbit:Ai:Providers:HostedAccess").GetChildren().Select(x => $"{x.Key}: {string.Join(",", x.GetChildren().Select(y => y.Value))}")),
                "Student: Tutor,Explain,AnswerQuestion,PracticeQuestions,Hint,Summarize; Teacher: TeacherLessonPlan,PracticeQuestions,AnswerQuestion");
            var production = Start(new { approvedSourceIds = new[] { "s" } }, "Production");
            Verify.That(production.Line.Contains("off") && production.KeyReads == 0 && production.Settings["ORBIT_NVIDIA_API_KEY"] is null, "off in Production, and the key is not read");
            foreach (var (why, result) in new[] { ("no file", Start(null)), ("a broken file", Start("{")), ("no account and no text", Start(new { testUserIds = Array.Empty<string>(), syntheticReports = true })) })
                Verify.That(result.Settings["ORBIT_NVIDIA_API_KEY"] == "made-up-key" && result.Line.Contains("/admin/ai/sources") && result.Settings["Orbit:Ai:Providers:HostedApprovedSourceIds:0"] is null &&
                    result.Settings["Orbit:Reports:Analysis:Enabled"] is null, $"the key works without an approved account, the line names the page for the textbooks, and report answers stay off: {why}");
            var noKey = Start(new { approvedSourceIds = new[] { "s" } }, key: null);
            Verify.That(noKey.Line.Contains("no usable key") && noKey.Settings["ORBIT_NVIDIA_API_KEY"] is null, "without the key the start-up line says so");
            var on = Start(new { testUserIds = new[] { account, "not an id" }, approvedSourceIds = new[] { "text1" } });
            Verify.That(on.Settings["Orbit:Ai:Providers:HostedApprovedSourceIds:0"] is null && on.Settings["Orbit:Reports:Analysis:Enabled"] is null,
                "the file cannot authorize a text any more; written report answers need their own approval");
            Verify.That(!on.Line.Contains("made-up-key") && !on.Line.Contains(account), "the start-up line holds neither the key nor an id");
            Verify.That(Start(new { testUserIds = new[] { account }, syntheticReports = true }).Settings["Orbit:Reports:Analysis:SyntheticDataOnly"] == "true", "written report answers are on when the owner says the data is invented");
        }
        finally { File.Delete(file); }

        // The rules that ORBIT applies when it starts, on the settings Visual Studio uses, without and with an approval.
        foreach (var approved in new[] { false, true })
        {
            var settings = new ConfigurationManager();
            var web = Path.Combine(HostedLessonEvaluation.Repository(), "Orbit.Web");
            settings.AddJsonFile(Path.Combine(web, "appsettings.json")).AddJsonFile(Path.Combine(web, "appsettings.Development.json"));
            if (approved) { settings["Orbit:Ai:Providers:HostedTestUserIds:0"] = Guid.NewGuid().ToString(); settings["ORBIT_NVIDIA_API_KEY"] = "made-up-key"; }
            var services = new ServiceCollection();
            services.AddSingleton<IConfiguration>(settings).AddLogging().AddOrbitAiIntegration(settings);
            using var provider = services.BuildServiceProvider();
            var problem = "";
            try { provider.GetRequiredService<Microsoft.Extensions.Options.IStartupValidator>().Validate(); }
            catch (Exception error) { problem = error.Message; }
            var engine = provider.GetRequiredService<Orbit.Ai.Rag.RagService>();
            Same("the models by name", string.Join("; ", new[] { (Orbit.Ai.Security.AiRole.Teacher, Orbit.Ai.Rag.EducationalTask.TeacherLessonPlan), (Orbit.Ai.Security.AiRole.Student, Orbit.Ai.Rag.EducationalTask.Tutor), (Orbit.Ai.Security.AiRole.Student, Orbit.Ai.Rag.EducationalTask.Explain) }
                .Select(x => engine.ModelNameFor(x.Item1, x.Item2))), "NVIDIA Nemotron Super; NVIDIA Nemotron Super; NVIDIA Nemotron Super");
            Verify.That(provider.GetRequiredService<Orbit.Ai.Abstractions.IEmbeddingProvider>() is { IsLocal: true, DefaultModel: "bge-m3" }, "the embeddings stay on the local bge-m3 model");
            Same($"ORBIT accepts its AI settings at start-up ({(approved ? "one approved account" : "no approval")})", problem, "");
        }
    }

    private sealed class TrialHost(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "checks";
        public string ContentRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
