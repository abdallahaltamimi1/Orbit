using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Models;
using Orbit.Web.Areas.Student.Models.StudentDashboard;
using static TeacherStudioChecks;

/// <summary>Batch 7: the student workspace. Likes and comments, meetings, Book Exchange, achievements and the sidebar.</summary>
internal static partial class ReportFigureChecks
{
    private static async Task StudentWorkspaceAsync(IServiceProvider pages, Renderer html)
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
        await Db(async db =>
        {
            // Focused student checks can run before the other page fixtures create roles.
            foreach (var name in new[] { "TEACHER", "STUDENT" })
                if (!await db.Roles.AnyAsync(r => r.NormalizedName == name))
                    db.Add(new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = name, NormalizedName = name });
            await db.SaveChangesAsync();
            foreach (var (user, name) in new[] { ("T1", "TEACHER"), ("T2", "TEACHER"), ("a1", "STUDENT"), ("a2", "STUDENT"), ("b1", "STUDENT") })
            {
                var role = await db.Roles.Where(r => r.NormalizedName == name).Select(r => r.Id).SingleAsync();
                if (!await db.UserRoles.AnyAsync(r => r.UserId == Users[user] && r.RoleId == role)) db.Add(new IdentityUserRole<Guid> { UserId = Users[user], RoleId = role });
            }
            return await db.SaveChangesAsync();
        });
        Task<IActionResult> Channel(string user, Func<ChannelWorkspaceController, Task<IActionResult>> work, string role = "Student") => Call(user, role, work);
        Task<IActionResult> Exchange(string user, Func<ExchangeController, Task<IActionResult>> work, string language = "en") => Call(user, "Student", work, language);
        Task<int> Notices(string user, string key) => Db(db => db.Set<OrbitNotification>().CountAsync(n => n.RecipientId == Users[user] && n.EventKey.StartsWith(key)));

        Verify.Section("Students: likes and comments in a channel");
        const string details = "/Views/ChannelWorkspace/Details.cshtml";
        var (math, news) = (Id["Math channel"], Id["News"]);
        Task<int> Likes(Guid post) => Db(db => db.Set<ChannelPostLike>().CountAsync(x => x.PostId == post));
        var before = await Likes(news);
        Verify.That(await Channel("a1", c => c.Like(math, news, default)) is RedirectToActionResult && await Channel("a1", c => c.Like(math, news, default)) is RedirectToActionResult && await Likes(news) == before + 1, "a student of the class likes a post, and a second like adds nothing");
        await Channel("a1", c => c.Unlike(math, news, default));
        Verify.That(await Likes(news) == before, "the like is taken back");
        await Channel("a1", c => c.Like(math, news, default));
        Same("like, unlike and like again tell the author once", await Notices("T2", $"post-like:{news:N}:{Users["a1"]:N}"), 1);
        Verify.That(await Channel("a1", c => c.Comment(math, news, "My question", null, default)) is RedirectToActionResult, "a student writes a comment");
        var comment = await Db(db => db.Set<ChannelComment>().AsNoTracking().SingleAsync(x => x.PostId == news && x.Body == "My question"));
        Same("the author is told about the comment", await Notices("T2", $"post-comment:{comment.Id:N}"), 1);
        Verify.That(await Channel("a2", c => c.EditComment(math, news, comment.Id, "Changed", Convert.ToHexString(comment.Version), default)) is NotFoundResult && await Channel("a2", c => c.DeleteComment(math, news, comment.Id, Convert.ToHexString(comment.Version), true, default)) is NotFoundResult, "a classmate cannot change or delete it");
        Verify.That(await Channel("a1", c => c.EditComment(math, news, comment.Id, "My better question", Convert.ToHexString(comment.Version), default)) is RedirectToActionResult, "the own comment is edited");
        var page = await html(await Channel("a1", c => c.Details(math, default)), details, "a1", "Student");
        Verify.That(page.Contains("My better question") && page.Contains($"/posts/{news}/unlike") && page.Contains($"/posts/{news}/comments\"") && page.Contains("data-cf-filter") && !page.Contains("cf-join"), "the page shows the comment, the own like, the comment form and the tabs");
        var version = await Db(db => db.Set<ChannelComment>().Where(x => x.Id == comment.Id).Select(x => x.Version).SingleAsync());
        Verify.That(await Channel("a1", c => c.DeleteComment(math, news, comment.Id, Convert.ToHexString(version), true, default)) is RedirectToActionResult && await Db(db => db.Set<ChannelComment>().AnyAsync(x => x.Id == comment.Id && x.DeletedAt != null)), "the own comment is deleted");
        Verify.That(await Channel("b1", c => c.Like(math, news, default)) is NotFoundResult && await Channel("b1", c => c.Comment(math, news, "x", null, default)) is NotFoundResult && await Channel("b1", c => c.Details(math, default)) is NotFoundResult, "a student of another class can neither read, like nor comment");
        Verify.That(await Channel("b1", c => c.Like(Id["Physics channel"], news, default)) is NotFoundResult, "a post cannot be liked through the address of another channel");
        Verify.That(await Channel("a1", c => c.Like(math, Id["Hidden lesson"], default)) is NotFoundResult, "a hidden post cannot be liked");

        async Task<Guid> Post(Guid channel, string author) => await Db(async db =>
        {
            var row = new ChannelPost { Id = Guid.NewGuid(), ChannelId = channel, AuthorId = Users[author], Kind = "Post", Title = "Batch 7", Body = "Text", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
            db.Add(row); await db.SaveChangesAsync(); return row.Id;
        });
        var archived = await Post(Id["Old channel"], "T1");
        Verify.That(await Channel("a1", c => c.Like(Id["Old channel"], archived, default)) is NotFoundResult && await Channel("a1", c => c.Comment(Id["Old channel"], archived, "x", null, default)) is NotFoundResult, "a channel of an archived year takes no likes and no comments");

        // The case that was broken: a public channel of a teacher, opened by a student who never joined it.
        var open = await Db(async db =>
        {
            var row = new EducationalChannel { Id = Guid.NewGuid(), OwnerUserId = Users["T2"], Kind = "Independent", NameEn = "Open physics", NameAr = "فيزياء للجميع", DescriptionEn = "Revision", IsPrivate = false, StandaloneSubjectId = Id["figures-physics"], CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            db.Add(row); await db.SaveChangesAsync(); return row.Id;
        });
        var openPost = await Post(open, "T2");
        Verify.That(await Channel("b1", c => c.Like(open, openPost, default)) is NotFoundResult && await Channel("b1", c => c.Comment(open, openPost, "x", null, default)) is NotFoundResult, "a public channel: who has not joined cannot interact");
        page = await html(await Channel("b1", c => c.Details(open, default)), details, "b1", "Student");
        Verify.That(page.Contains("id=\"cf-join\"") && page.Contains($"/channel-workspace/{open}/join") && !page.Contains($"/posts/{openPost}/comments\""), "the page now offers to join in place of buttons that do nothing");
        const string list = "/Views/ChannelWorkspace/Index.cshtml";
        var before7 = await html(await Channel("b1", c => c.Index(default)), list, "b1", "Student");
        Verify.That(before7.Contains($"/channel-workspace/{open}/join") && before7.Contains(Id["Physics channel"].ToString()) && !before7.Contains(math.ToString()), "the list has the own school channel, offers the public one, and hides the channel of another class");
        await Channel("b1", c => c.Join(open, null, default));
        Verify.That(await Channel("b1", c => c.Like(open, openPost, default)) is RedirectToActionResult && await Channel("b1", c => c.Comment(open, openPost, "Thanks", null, default)) is RedirectToActionResult && await Likes(openPost) == 1, "after joining, likes and comments work");
        page = await html(await Channel("b1", c => c.Details(open, default)), details, "b1", "Student", language: "ar");
        Verify.That(!page.Contains("id=\"cf-join\"") && page.Contains("فيزياء للجميع") && page.Contains($"/posts/{openPost}/comments\""), "a member has the comment form, in Arabic too");
        await Channel("T2", c => c.Comment(open, openPost, "You are welcome", null, default), "Teacher");
        Verify.That(await Db(db => db.Set<OrbitNotification>().CountAsync(n => n.RecipientId == Users["T2"] && n.Destination == $"/channel-workspace/{open:D}#post-{openPost:D}")) == 2, "the author is told about the like and the comment of the student, not about the own comment");

        Verify.Section("Students: the meetings page");
        const string meetings = "/Views/LearningMeetings/Index.cshtml";
        async Task Meeting(string title, string audience, params string[] who) => Verify.That(await Call<LearningMeetingsController>("T2", "Teacher", c => c.Save(new()
        {
            Kind = "TeacherStudent", SchoolId = Id["school"], ChannelId = math, Title = title, ExternalUrl = "https://meet.google.com/abc-defg-hij", Start = "2099-04-01T10:00", DurationMinutes = 45,
            Audience = audience, PersonIds = who.Select(key => Users[key]).ToArray(), Key = Guid.NewGuid()
        }, default)) is RedirectToActionResult, $"the meeting \"{title}\" is planned");
        await Meeting("Only for you", "students", "a1");
        await Meeting("For the class", "channel");
        var teacher = await Db(db => db.Users.Where(u => u.Id == Users["T2"]).Select(u => u.DisplayName).SingleAsync());
        page = await html(await Call<LearningMeetingsController>("a1", "Student", c => c.Index(default)), meetings, "a1", "Student");
        Verify.That(new[] { "Only for you", "For the class", teacher!, "Individual invitation", "Whole channel", "2099", "https://meet.google.com/abc-defg-hij" }.All(page.Contains) && !page.Contains("Selected students"), "title, teacher, channel, kind of invitation, date and Join");
        page = await html(await Call<LearningMeetingsController>("a2", "Student", c => c.Index(default)), meetings, "a2", "Student", language: "ar");
        Verify.That(page.Contains("For the class") && !page.Contains("Only for you") && page.Contains("الاجتماعات"), "a classmate does not see the personal invitation");

        Verify.Section("Students: Book Exchange");
        const string exchange = "/Views/Exchange/Index.cshtml", book = "/Views/Exchange/Details.cshtml";
        var newForm = await Exchange("a1", c => c.New(default));
        var formEn = await html(newForm, "/Views/Exchange/Form.cshtml", "a1", "Student", language: "en");
        var formAr = await html(newForm, "/Views/Exchange/Form.cshtml", "a1", "Student", language: "ar");
        Verify.That(formEn.Contains("Sale price (JOD)") && formEn.Contains("Loan period (days)") && formEn.Contains("Gift") &&
            formAr.Contains("سعر البيع") && formAr.Contains("إعارة") && formAr.Contains("إهداء") && !formAr.Contains("تبرع"),
            "the new listing form has Sale, Loan and Gift in English and Arabic");
        ExchangeController.ListingInput Book(string title, Guid? school) => new() { SchoolId = school, Title = title, Description = "Clean copy", Governorate = "Amman", GradeLevel = 9, CatalogSubjectId = Id["figures-physics"], Contact = "0790000000", ContactConsent = true };
        async Task<Guid> Offer(string user, ExchangeController.ListingInput input) => (Guid)((RedirectToActionResult)await Exchange(user, c => c.Create(input, null, default))).RouteValues!["id"]!;
        var physics = await Offer("a1", Book("Physics 9", null));
        var own = await Offer("a1", Book("School copy", Id["school"]));
        var sale = Book("Sale copy", null); sale.Type = "sale"; sale.Price = 7.50m;
        var saleId = await Offer("a1", sale);
        var loan = Book("Loan copy", null); loan.Type = "lend"; loan.LoanDays = 14; loan.ReturnTerms = "Return within two weeks";
        var loanId = await Offer("a1", loan);
        var trade = Book("Retired type", null); trade.Type = "exchange";
        Verify.That(!formEn.Contains("value=\"exchange\"") && !formAr.Contains("value=\"exchange\"") &&
            await Exchange("a1", c => c.Index("exchange", null, null, false, null, null, null, default)) is BadRequestResult &&
            await Exchange("a1", c => c.Create(trade, null, default)) is BadRequestObjectResult &&
            await Exchange("a1", c => c.Update(physics, trade, null, default)) is BadRequestObjectResult,
            "retired listings cannot be selected, filtered, created or converted to");
        var missingPrice = Book("Missing price", null); missingPrice.Type = "sale";
        var paidLoan = Book("Paid loan", null); paidLoan.Type = "lend"; paidLoan.Price = 1m; paidLoan.LoanDays = 7; paidLoan.ReturnTerms = "One week";
        var paidGift = Book("Paid gift", null); paidGift.Price = 1m;
        Verify.That(await Exchange("a1", c => c.Create(missingPrice, null, default)) is BadRequestObjectResult &&
            await Exchange("a1", c => c.Create(paidLoan, null, default)) is BadRequestObjectResult &&
            await Exchange("a1", c => c.Create(paidGift, null, default)) is BadRequestObjectResult,
            "sale needs a price; loans and gifts stay free");
        Verify.That((await Browse("b1")).Contains($"/exchange/{saleId}") && (await Browse("b1")).Contains($"/exchange/{loanId}"),
            "sale and loan books appear to eligible students");
        var bad = Book("Call 0790000000", null);
        Verify.That(await Exchange("a1", c => c.Create(bad, null, default)) is BadRequestObjectResult, "a phone number in the public title is refused");
        async Task<string> Browse(string user, string? search = null, byte? grade = null, bool mine = false, string language = "en") => await html(await Exchange(user, c => c.Index(null, null, search, mine, grade, null, null, default), language), exchange, user, "Student", language: language);
        Verify.That((await Browse("b1")).Contains("Physics 9") && (await Browse("b1", "Physics 9", 9)).Contains($"/exchange/{physics}") && !(await Browse("b1", "Physics 9", 8)).Contains($"/exchange/{physics}\""), "browsing, searching and filtering");
        Verify.That(new[] { await Browse("b1"), await html(await Exchange("b1", c => c.Details(physics, default)), book, "b1", "Student") }.All(x => !x.Contains("0790000000")), "the contact of the owner is not shown before a request is accepted");
        Verify.That(await Exchange("b1", c => c.RequestItem(physics, "0791111111", "For my brother", true, default)) is RedirectToActionResult && await Exchange("b1", c => c.RequestItem(physics, null, null, true, default)) is ConflictObjectResult && await Exchange("a1", c => c.RequestItem(physics, null, null, true, default)) is NotFoundResult, "one request for each student, and none for the own book");
        var request = await Db(db => db.Set<ExchangeRequest>().AsNoTracking().SingleAsync(x => x.ListingId == physics));
        Same("the owner is told about the request", await Notices("a1", $"exchange:{request.Id:N}:requested"), 1);
        Verify.That((await Browse("a1")).Contains($"/requests/{request.Id}/decision") && !(await Browse("a1")).Contains("0791111111") && (await Browse("b1")).Contains("Physics 9"), "the owner sees the incoming request without the contact, and the student the outgoing one");
        var stamp = Convert.ToHexString(request.Version);
        Verify.That(await Exchange("b1", c => c.Decide(physics, request.Id, "Accepted", stamp, default)) is NotFoundResult && await Exchange("a2", c => c.Decide(physics, request.Id, "Accepted", stamp, default)) is NotFoundResult, "only the owner decides");
        Verify.That(await Exchange("a1", c => c.Decide(physics, request.Id, "Accepted", stamp, default)) is RedirectToActionResult && await Exchange("a1", c => c.Decide(physics, request.Id, "Rejected", stamp, default)) is NotFoundResult, "the owner accepts once");
        Same("the student is told about the answer", await Notices("b1", $"exchange:{request.Id:N}:decided"), 1);
        Verify.That((await html(await Exchange("b1", c => c.Details(physics, default)), book, "b1", "Student")).Contains("0790000000"), "after that the student sees the contact");
        Verify.That((await Browse("a1", mine: true, language: "ar")).Contains("الفيزياء") && (await Browse("a1", mine: true)).Contains(">Physics</option>"), "subjects are in the language of the page");
        var stranger = await Db(async db => await db.Users.Where(u => u.Id == Users["T3"]).Select(u => u.Id).SingleAsync());
        Verify.That(stranger != default && await Exchange("T3", c => c.Details(own, default)) is NotFoundResult && await Exchange("T3", c => c.Index(null, null, null, false, null, null, null, default)) is ViewResult { Model: ExchangeController.ExchangeIndex seen } && seen.Listings.All(x => x.SchoolId is null), "who is not a student of the school sees only the books without a school");

        ViewResult DashboardFor(IReadOnlyList<Enrollment> enrollments)
        {
            var data = new Microsoft.AspNetCore.Mvc.ViewFeatures.ViewDataDictionary(
                new Microsoft.AspNetCore.Mvc.ModelBinding.EmptyModelMetadataProvider(),
                new Microsoft.AspNetCore.Mvc.ModelBinding.ModelStateDictionary())
            { Model = new DashboardModel("Learner", enrollments, [], [], [], [], 0, 0, 0, [], null) };
            data["TourSchoolHasLogo"] = true;
            return new ViewResult { ViewData = data };
        }
        const string dashboard = "/Areas/Student/Views/Student/Dashboard.cshtml";
        var withSchool = await html(DashboardFor([new Enrollment(Id["school"], "Cedar School", "2026", "9", "A")]), dashboard, "a1", "Student", "/student/dashboard");
        var withoutSchool = await html(DashboardFor([]), dashboard, "a1", "Student", "/student/dashboard");
        Verify.That(withSchool.Contains("Cedar School") && withSchool.Contains("sd-tour") && withSchool.Contains($"/schools/{Id["school"]}/logo") &&
            !withoutSchool.Contains("sd-tour") && !withSchool.Contains("href=\"/student/timetable\""),
            "the school tour card needs enrollment, while the schedule is absent from quick links");

        await ProgressAsync(pages, Db, html);
        SidebarChecks(pages);
    }

    private static async Task ProgressAsync(IServiceProvider pages, Func<Func<OrbitIdentityContext, Task<int>>, Task<int>> db, Renderer html)
    {
        Verify.Section("Students: points, levels, badges and challenges come from recorded activities");
        var rules = new StudentRewardOptions();
        static DateTimeOffset On(int day, int hour = 9) => new(2026, 12, day, hour, 0, 0, TimeSpan.Zero);
        var now = On(23, 12);   // a Wednesday; the week began on Sunday the 20th
        var farm = Enumerable.Range(1, 5).Select(i => ($"farm{i}", "arabic", On(13, 8 + i)));
        var post = Guid.NewGuid();
        var facts = new StudentFacts
        {
            Sessions = [("L1", "physcis", On(20)), ("L1", "physcis", On(21)), ("L2", "physics", On(21)), ("L3", "chemistry", On(22)), .. farm],
            Submissions = [(On(21), false), (On(22), false), (On(22), true)],
            Answered = [(post, On(21)), (post, On(22))],
            Awards = [new StudentAchievement { Key = "lab-explorer", Xp = 20, AwardedAt = On(1) }],
            Activity = [On(20), On(21), On(21, 10), On(22)]
        };
        var result = StudentProgress.Calculate(facts, rules, now);
        int Total(string key) => result.Sources.Single(x => x.Key == key).Total;
        Same("the same lesson twice counts once, and at most three lessons in a day", Total("session"), 6 * 20);
        Same("a late assignment gives nothing", Total("assignment"), 2 * 30);
        Same("two answered comments under one post count once", Total("participation"), 5);
        Same("challenges: sessions of two weeks and the assignments of this week", Total("challenge"), 3 * 50);
        Same("the stored achievement keeps its points", Total("earlier"), 20);
        Same("points, level and next level", $"{result.Xp} {result.Level} {result.LevelStart} {result.NextLevel}", "355 3 300 700");
        Same("days in a row: until yesterday the run is still open", result.Streak, 3);
        Same("after two days without activity it is over", StudentProgress.Calculate(facts, rules, On(24, 12)).Streak, 0);
        Same("completed lessons", result.CompletedLessons, 8);
        Same("badges", string.Join(",", result.Badges.Where(x => x.Earned).Select(x => x.Key)), "science,lab");
        Same("challenges of this week", string.Join(",", result.Challenges.Select(x => $"{x.Key} {x.Shown}/{x.Target}")), "sessions 3/3,assignments 2/2,days 3/4");
        Same("many answered comments in one week stop at the limit", StudentProgress.Calculate(new() { Answered = Enumerable.Range(0, 12).Select(_ => (Guid.NewGuid(), On(21))).ToList() }, rules, now).Xp, 25);
        var none = StudentProgress.Calculate(new(), rules, now);
        Verify.That(none is { Xp: 0, Level: 1, NextLevel: 100, Streak: 0, EarnedBadges: 0, LevelPercent: 0 }, "no activity: zero everywhere, level 1");
        var top = StudentProgress.Calculate(new() { Awards = [new StudentAchievement { Key = "x", Xp = 1500 }] }, rules, now);
        Verify.That(top is { Level: 5, NextLevel: null, LevelPercent: 100 }, "the highest level has no next one");
        // Late in the evening in UTC it is already the next day in Jordan.
        Same("the day is the day in Jordan", StudentProgress.Calculate(new() { Activity = [On(22, 22)] }, rules, On(23, 6)).Streak, 1);
        Verify.That(rules.IsValid() && !new StudentRewardOptions { Level3 = 50 }.IsValid(), "levels that do not rise are refused at start-up");
        var file = new ConfigurationManager();
        file.AddJsonFile(Path.Combine(HostedLessonEvaluation.Repository(), "Orbit.Web", "appsettings.json"));
        Verify.That(file.GetSection("Orbit:StudentRewards").Get<StudentRewardOptions>() is { Level5: 1500, AssignmentXp: 30 } fromFile && fromFile.IsValid(), "the rules in appsettings.json are read and valid");

        // The same from the database. The two lessons need no real textbook here, so the test database does not check that link for them.
        var (user, math) = (Users["a2"], Id["Math channel"]);
        var earlier = await Read("a2");
        await db(async x =>
        {
            await x.Database.ExecuteSqlRawAsync("ALTER TABLE ai.LearningSessions NOCHECK CONSTRAINT ALL");
            AiLearningSession Lesson(string topic, int correct, bool done) => new() { Id = Guid.NewGuid(), StudentUserId = user, CurriculumEditionId = Guid.NewGuid(), CurriculumNodeId = Guid.NewGuid(), GradeCode = "9", SubjectCode = "physics", Topic = topic,
                Stage = done ? "Master" : "Learn", CorrectCount = correct, AttemptCount = Math.Max(correct, 1), CreatedAt = On(20), LastActivityAt = On(20), CompletedAt = done ? On(20) : null };
            x.AddRange(Lesson("Finished", 2, true), Lesson("Clicked through", 0, true), Lesson("Started", 1, false));
            x.Add(new StudentAchievement { UserId = user, Key = "first-quiz", Xp = 30, AwardedAt = On(1) });
            var question = new ChannelComment { Id = Guid.NewGuid(), PostId = Id["News"], AuthorId = user, Body = "Why?", CreatedAt = On(20), UpdatedAt = On(20) };
            x.Add(question); await x.SaveChangesAsync();
            x.Add(new ChannelComment { Id = Guid.NewGuid(), PostId = Id["News"], AuthorId = Users["T2"], ParentId = question.Id, Body = "Because.", CreatedAt = On(20), UpdatedAt = On(20) });
            for (var i = 0; i < 4; i++) x.Add(new ChannelComment { Id = Guid.NewGuid(), PostId = Id["Fractions intro"], AuthorId = user, Body = "Hello", CreatedAt = On(20), UpdatedAt = On(20) });
            return await x.SaveChangesAsync();
        });
        async Task<StudentProgress> Read(string key) => await Run(pages, async s => await new StudentProgressReader(s.GetRequiredService<OrbitIdentityContext>(), Microsoft.Extensions.Options.Options.Create(rules)).ReadAsync(Users[key], now, default));
        var stored = await Read("a2");
        var onTime = await db(x => (from row in x.Set<AssignmentSubmission>() join student in x.Set<StudentRecord>() on row.StudentId equals student.Id where student.UserId == user && !row.Late select row).CountAsync());
        Same("one finished lesson counts; a lesson clicked through without a correct answer and an open one do not", stored.Sources.Single(x => x.Key == "session").Count - earlier.Sources.Single(x => x.Key == "session").Count, 1);
        Same("one comment that the teacher answered counts; four unanswered ones do not", stored.Sources.Single(x => x.Key == "participation").Count - earlier.Sources.Single(x => x.Key == "participation").Count, 1);
        Same("assignments on time", stored.Sources.Single(x => x.Key == "assignment").Count, onTime);
        Verify.That(stored.Awards.Count == 1 && (await Read("a2")).Xp == stored.Xp && await db(x => x.StudentAchievements.CountAsync(a => a.UserId == user)) == 1, "reading twice gives the same points and writes nothing");
        Verify.That((await Read("b1")).Awards.Count == 0, "another student has only their own achievements");

        var written = On(20);
        // Later checks count the comments of this class: take the ones made here away again.
        await db(async x =>
        {
            await x.Set<ChannelComment>().Where(c => c.ParentId != null && x.Set<ChannelComment>().Any(q => q.Id == c.ParentId && q.AuthorId == user)).ExecuteDeleteAsync();
            return await x.Set<ChannelComment>().Where(c => c.AuthorId == user && c.CreatedAt == written).ExecuteDeleteAsync();
        });
        const string view = "/Views/Public/Achievements.cshtml";
        var reader = new Func<IServiceProvider, StudentProgressReader>(s => new(s.GetRequiredService<OrbitIdentityContext>(), Microsoft.Extensions.Options.Options.Create(rules)));
        foreach (var (language, texts) in new[] { ("en", new[] { "My achievements", "Beginner", "Knowledge Pioneer", "Science Explorer", "Week of Excellence", "First quiz", "Locked", "Complete 3 learning sessions" }), ("ar", ["إنجازاتي", "مبتدئ", "رائد المعرفة", "مستكشف العلوم", "أسبوع التميز", "أول اختبار", "مقفل", "أكمل 3 جلسات تعلم"]) })
        {
            var page = await html(await Run(pages, async s =>
            {
                var controller = ActivatorUtilities.CreateInstance<PublicController>(s);
                controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = TestWorld.SignedIn(user, "Student"), RequestServices = s } };
                return await controller.Achievements(reader(s), default);
            }), view, "a2", "Student", language: language);
            Verify.That(texts.All(page.Contains) && !Regex.IsMatch(page, @"Progress\.[A-Z]"), $"({language}) the page has every text");
        }
    }

    private static void Same(string what, int actual, int expected) => Same(what, $"{actual}", $"{expected}");

    private static void SidebarChecks(IServiceProvider pages)
    {
        Verify.Section("Students: the sidebar");
        var groups = WorkspaceNavigation.For("student", null).Groups;
        Same("groups and order", string.Join(" | ", groups.Select(g => $"{g.HeadingKey}: {string.Join(",", g.Items.Select(i => i.Key))}")),
            "NavGroup.Learning: Nav.Home,Nav.Timetable,Nav.Learn,Nav.Lab,Nav.MyChannels,Nav.Meetings | NavGroup.Activities: Nav.Exchange | NavGroup.General: Nav.Profile,Nav.Settings");
        var actions = pages.GetRequiredService<IActionDescriptorCollectionProvider>().ActionDescriptors.Items.OfType<ControllerActionDescriptor>().ToList();
        foreach (var item in groups.SelectMany(g => g.Items).Concat(WorkspaceNavigation.EnrolledStudentPages))
        {
            var action = actions.FirstOrDefault(a => a.AttributeRouteInfo?.Template == item.Href.TrimStart('/') && (a.ActionConstraints ?? []).OfType<Microsoft.AspNetCore.Mvc.ActionConstraints.HttpMethodActionConstraint>().All(m => m.HttpMethods.Contains("GET")));
            Verify.That(action is not null && action.EndpointMetadata.OfType<AuthorizeAttribute>().All(a => a.Roles is null || a.Roles.Split(',').Contains("Student")), $"{item.Href} exists and a student may open it");
        }
        foreach (var (address, key) in new[] { ("/channel-workspace/1", "Nav.MyChannels"), ("/school-channels/1/assignments", "Nav.MyChannels"), ("/student/timetable", "Nav.Timetable"), ("/exchange/new", "Nav.Exchange"), ("/meetings/learning/1", "Nav.Meetings") })
            Same($"{address} marks", WorkspaceNavigation.Current(groups, address)?.Key, key);
    }
}
