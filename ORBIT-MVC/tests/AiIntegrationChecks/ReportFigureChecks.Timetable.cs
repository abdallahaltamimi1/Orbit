using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Areas.School.Controllers;
using Orbit.Web.Areas.School.Models.AcademicYears;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>The school timetable: one grid, conflicts found by the server, a draft that starts from the publication, and who sees what.</summary>
internal static partial class ReportFigureChecks
{
    private static async Task TimetableAsync(IServiceProvider pages, Renderer html)
    {
        Verify.Section("Timetable: draft and publication, conflicts, and what teachers and students see");
        const string view = "/Areas/School/Views/AcademicYears/Timetables.cshtml";
        var (school, year, nineA, nineB) = (Id["school"], Id["Y2"], Id["9A"], Id["9B"]);
        async Task<IActionResult> Call(Func<AcademicYearsController, Task<IActionResult>> work, string user = "manager", string role = "School", string language = "en") => await Run(pages, async s =>
        {
            CultureInfo.CurrentUICulture = new CultureInfo(language);
            var controller = ActivatorUtilities.CreateInstance<AcademicYearsController>(s);
            controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = TestWorld.SignedIn(Users[user], role), RequestServices = s } };
            controller.Url = new LocalUrls();
            return await work(controller);
        });
        async Task<TimetablePage> Page(Guid section, string? tab = null) => (TimetablePage)((ViewResult)await Call(c => c.Timetables(school, year, section, default, tab))).Model!;
        static Guid?[] Slots(params (int Slot, Guid Assignment)[] cells) { var all = new Guid?[35]; foreach (var (slot, id) in cells) all[slot] = id; return all; }
        async Task<IActionResult> Post(Guid section, string operation, Guid?[]? slots = null, bool confirmed = true, string user = "manager")
        {
            var now = await Page(section);
            return await Call(c => c.SaveTimetable(school, year, section, new() { Operation = operation, DraftId = now.Draft?.Id, PublicationId = now.Published?.Id, Confirmed = confirmed, Slots = slots ?? [] }, default), user);
        }
        async Task<int> Revisions() => await Run(pages, async s => await s.GetRequiredService<OrbitIdentityContext>().Set<TimetableRevision>().CountAsync());

        // 9 A is published: physics on Sunday 1 (0) and Tuesday 2 (15), mathematics on Sunday 2 (1).
        var before = (await Page(nineA)).Published!.Id;
        Verify.That(await Post(nineA, "restore", confirmed: false) is BadRequestObjectResult && await Post(nineB, "restore") is BadRequestObjectResult, "a draft from the publication needs a confirmation and a publication");
        Verify.That(await Post(nineA, "restore") is RedirectToActionResult { RouteValues: { } to } && Equals(to["view"], "draft") && Equals(to["sectionId"], nineA), "the draft is made from the publication, and the draft of the same section opens");
        var copied = await Page(nineA);
        Verify.That(copied.DraftCells.Count == 3 && copied.Changes.Count == 0 && copied.Published!.Id == before, "the draft is a copy without a difference, and the publication is the same one");
        Verify.That(await Post(nineA, "save", Slots((0, Id["T1-9A"]), (1, Id["T2-9A"]), (16, Id["T1-9A"]))) is RedirectToActionResult, "a changed draft is saved");
        copied = await Page(nineA);
        Same("the periods that differ: one left, one new", string.Join(" ", copied.Changes.Order()), "15 16");
        Verify.That(copied.PublishedCells.Any(c => c is { DayNumber: 2, PeriodNumber: 2 }) && copied.PublishedCells.Count == 3, "the publication does not change while the draft is edited");

        // T1 teaches physics in 9 A and 9 B.
        var count = await Revisions();
        var refused = await Post(nineB, "save", Slots((0, Id["T1-9B"]), (15, Id["T1-9B"]), (16, Id["T1-9B"]), (20, Id["T1-9B"]))) as ConflictObjectResult;
        var why = refused?.Value as string ?? "";
        Verify.That(new[] { "Ahmad Nasser", "Sunday, period 1", "Tuesday, period 2", "Tuesday, period 3", "Grade 9 · A", "(published)", "(draft)" }.All(why.Contains) && !why.Contains("period 7"), "a teacher in two classes: every period is named, with the other class and whether it is published: " + why);
        Verify.That(await Post(nineB, "save", Slots((2, Id["T2-9A"]))) is BadRequestObjectResult && await Post(Id["10A"], "save", Slots((2, Id["T2-10A"]))) is BadRequestObjectResult, "an assignment of another class and an ended one are refused");
        Verify.That(await Post(nineB, "save", new Guid?[36]) is BadRequestObjectResult && await Post(nineB, "generate", Slots()) is BadRequestObjectResult, "a grid of another size and an unknown action are refused");
        Verify.That(await Post(Id["9C"], "save", Slots()) is ConflictObjectResult, "an archived class is read-only");
        Verify.That(await Revisions() == count, "a refused request saves nothing");
        Verify.That(await Post(nineB, "save", Slots((20, Id["T1-9B"]), (21, Id["T1-9B"]))) is RedirectToActionResult, "several free periods are saved in one go");

        // One grid at a time, in both languages.
        foreach (var language in new[] { "en", "ar" })
        {
            var draft = await html(await Call(c => c.Timetables(school, year, nineA, default), language: language), view, language: language);
            var published = await html(await Call(c => c.Timetables(school, year, nineA, default, "published"), language: language), view, language: language);
            Verify.That(draft.Contains("data-tt-panel=\"published\" class=\"o-stack\" hidden") && !draft.Contains("data-tt-panel=\"draft\" hidden") && published.Contains("data-tt-panel=\"draft\" hidden") && !published.Contains("class=\"o-stack\" hidden"),
                $"({language}) only the chosen timetable is open");
            Verify.That(draft.Contains("id=\"tt-allocate\"") && draft.Contains("\"assignments\":[") && draft.Contains("\"busy\":[") && draft.Contains("Grade 9 · B") && draft.Contains("sp-changed") && draft.Contains("data-o-confirm=") && draft.Contains("id=\"publish-button\""),
                $"({language}) bulk allocation, the busy periods, the changed periods and the confirmed publication are there");
            Verify.That(draft.Contains(language == "ar" ? "تغييرات غير منشورة: 2" : "Unpublished changes: 2"), $"({language}) the number of unpublished changes is said");
        }
        var archived = (TimetablePage)((ViewResult)await Call(c => c.Timetables(school, Id["Y1"], null, default))).Model!;
        Verify.That(archived.Year.Id == Id["Y1"] && archived.Selected?.Id == Id["9A-old"] && !(await html(await Call(c => c.Timetables(school, Id["Y1"], null, default)), view)).Contains("tt-allocate"), "an archived year can be read and not changed");

        // Who sees what. 9 B has a draft only.
        async Task<PublishedTimetablesController.TimetablePage> Seen(string user, string role) => await Run(pages, async s =>
        {
            var controller = ActivatorUtilities.CreateInstance<PublishedTimetablesController>(s);
            controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = TestWorld.SignedIn(Users[user], role), RequestServices = s } };
            return (PublishedTimetablesController.TimetablePage)((ViewResult)(role == "Teacher" ? await controller.Teacher(null, null, default) : await controller.Student(null, null, default))).Model!;
        });
        static string Periods(PublishedTimetablesController.TimetablePage page) => string.Join(" ", page.Periods.Select(p => $"{p.SectionName}:{p.DayNumber}/{p.PeriodNumber}:{p.SubjectName}").Order(StringComparer.Ordinal));
        Same("a teacher sees the own published periods, not the drafts", Periods(await Seen("T1", "Teacher")), "A:0/1:Physics A:2/2:Physics");
        Verify.That(await Seen("b1", "Student") is { Published: false, Periods.Count: 0 }, "a student of a class with a draft only sees nothing of it");
        Verify.That(await Call(c => c.Timetables(school, year, nineA, default), "T1", "Teacher") is ForbidResult && await Post(nineA, "publish", user: "a1") is ForbidResult, "drafts and publishing are for the managers of the school");

        Verify.That(await Post(nineA, "publish", confirmed: false) is BadRequestObjectResult, "publishing needs a confirmation");
        Verify.That(await Post(nineA, "publish") is RedirectToActionResult { RouteValues: { } after } && Equals(after["view"], "published"), "after publishing the published timetable opens");
        Same("the teacher now sees the new publication", Periods(await Seen("T1", "Teacher")), "A:0/1:Physics A:2/3:Physics");
        Same("and the student the timetable of the class", Periods(await Seen("a1", "Student")), "9A:0/1:Physics 9A:0/2:Mathematics 9A:2/3:Physics");
        Verify.That((await Page(nineA)).Changes.Count == 0 && await Run(pages, async s => await s.GetRequiredService<OrbitIdentityContext>().Set<TimetableRevision>().AnyAsync(r => r.Id == before && r.Published && !r.Current)), "the earlier publication stays as history");
    }

    private static async Task CreateLessonPageAsync(Renderer html)
    {
        Verify.Section("Create lesson: a short form, every option kept in a dialog of the same form");
        var (grade, unit) = (Guid.NewGuid(), Guid.NewGuid());
        var catalog = new LessonCatalog([new("PHY", "الفيزياء", "Physics")], [new(grade, "PHY", "الصف التاسع", "Grade 9")], [new(unit, grade, "القوى", "Forces")], [new(Guid.NewGuid(), unit, "قانون نيوتن", "Newton's law")], [new(Guid.NewGuid(), "Grade 9 A", grade)]);
        var fields = typeof(LessonFormPost).GetProperties().Select(p => p.Name).ToList();
        foreach (var language in new[] { "ar", "en" })
        {
            var form = new TeacherStudioFormState { Language = language, Instructions = "keep me", Errors = new() { ["Strategy"] = "Field.Strategy" } };
            var text = await html(new ViewResult { ViewData = new(new Microsoft.AspNetCore.Mvc.ModelBinding.EmptyModelMetadataProvider(), new()) { Model = new TeacherLessonFormPage("Create", catalog, form, null, null, language) } }, "/Views/TeacherLessons/Create.cshtml", "T1", "Teacher", "/teacher/lessons/create", language: language);
            var (start, end) = (text.IndexOf("id=\"tl-form\"", StringComparison.Ordinal), text.LastIndexOf("</form>", StringComparison.Ordinal));
            var inside = start >= 0 && end > start ? text[start..end] : "";
            // The files are chosen on the lesson page after the content is approved, so the form asks for everything except them.
            Same($"({language}) every field of the lesson request is in the form, except the files", string.Join(" ", fields.Where(f => !inside.Contains($"name=\"{f}\""))), nameof(LessonFormPost.Outputs));
            Verify.That(new[] { "strategy", "components", "phases", "more" }.All(d => inside.Contains($"id=\"tl-dialog-{d}\"")) && inside.Contains("keep me") && inside.Contains("id=\"tl-submit\""), $"({language}) four dialogs inside the form, with what was typed, and the button");
        }
    }
}
