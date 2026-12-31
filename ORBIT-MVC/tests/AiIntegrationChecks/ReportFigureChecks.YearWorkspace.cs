using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Areas.School.Controllers;
using Orbit.Web.Areas.School.Models.AcademicYears;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>The academic year workspace with its four tabs, the end of student invitations, and the student file from template to accounts.</summary>
internal static partial class ReportFigureChecks
{
    private static async Task YearWorkspaceAsync(IServiceProvider pages, Renderer html)
    {
        Verify.Section("Academic years: one workspace, no student invitations, the student file");
        // One memory for all calls, as in the running application. The temporary data of the last call is kept to read its message.
        var temp = new Dictionary<string, object?>();
        async Task<IActionResult> Call(Func<AcademicYearsController, IServiceProvider, Task<IActionResult>> work, string user = "manager", string language = "en") => await Run(pages, async s =>
        {
            CultureInfo.CurrentUICulture = new CultureInfo(language);
            var http = new DefaultHttpContext { User = TestWorld.SignedIn(Users[user], "School"), RequestServices = s };
            http.Request.Scheme = "https";
            var controller = ActivatorUtilities.CreateInstance<AcademicYearsController>(s);
            controller.ControllerContext = new ControllerContext { HttpContext = http, RouteData = new() };
            controller.TempData = new TempDataDictionary(http, s.GetRequiredService<ITempDataProvider>());
            var result = await work(controller, s);
            temp = controller.TempData.ToDictionary(x => x.Key, x => x.Value);
            return result;
        });
        async Task<string> States() => await Run(services, async s => string.Join(",", await s.GetRequiredService<OrbitIdentityContext>().Set<AcademicYear>().OrderBy(y => y.Id).Select(y => y.Status).ToListAsync()));
        const string views = "/Areas/School/Views/AcademicYears/";
        var (school, active, coming) = (Id["school"], Id["Y2"], Id["Y3"]);
        var before = await States();

        foreach (var language in new[] { "en", "ar" })
        {
            var tabs = new (string View, Func<AcademicYearsController, Task<IActionResult>> Work)[]
            {
                ("Sections", c => c.Index(school, null, null, default)), ("Teachers", c => c.Teachers(school, active, null, default)), ("Timetables", c => c.Timetables(school, active, null, default))
            };
            foreach (var (view, work) in tabs)
            {
                var text = await html(await Call((c, _) => work(c), language: language), views + view + ".cshtml", language: language);
                Verify.That(text.Contains("id=\"year-select\"") && text.Contains($"/academic-years/{active}/roster") && text.Contains($"/academic-years/{active}/teachers") && text.Contains($"/academic-years/{active}/timetables") && text.Contains($"value=\"{coming}\""),
                    $"{view} ({language}): the year list and the four tabs of the same year");
            }
        }
        foreach (var tab in new[] { "roster", "teachers", "timetables" })
            Verify.That(await Call((c, _) => c.Index(school, coming, tab, default)) is LocalRedirectResult { Url: var to } && to.EndsWith($"/academic-years/{coming}/{tab}", StringComparison.Ordinal), $"another year keeps the tab {tab}");
        Verify.That(await Call((c, _) => c.Index(school, coming, "//evil.test", default)) is ViewResult, "an unknown tab opens the grades and sections");
        Verify.That(await States() == before, "looking at another year activates nothing");

        var web = typeof(AcademicYearsController).Assembly;
        Verify.That(web.GetType("Orbit.Web.Controllers.StudentLinksController") is null && web.GetTypes().SelectMany(t => t.GetMethods()).SelectMany(m => m.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute), true).Cast<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>())
            .All(a => a.Template?.Contains("student-links", StringComparison.OrdinalIgnoreCase) != true), "no address sends or accepts a student invitation");
        Verify.That(await Run(services, async s => await s.GetRequiredService<OrbitIdentityContext>().Set<StudentLinkInvitation>().CountAsync()) >= 0, "the old invitation records can still be read");

        // ---- The student file ---------------------------------------------------------------------------------------------------------------
        async Task<int> Accounts() => await Run(services, async s => await s.GetRequiredService<OrbitIdentityContext>().Users.CountAsync());
        Microsoft.Extensions.Localization.IStringLocalizer<Orbit.Web.Resources.SchoolPagesResource> Words(IServiceProvider s) => s.GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizer<Orbit.Web.Resources.SchoolPagesResource>>();
        Microsoft.Extensions.Caching.Memory.IMemoryCache Memory(IServiceProvider s) => s.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>();
        var file = (FileContentResult)await Call((c, s) => c.ImportTemplate(school, active, Words(s), default));
        using (var book = SpreadsheetDocument.Open(new MemoryStream(file.FileContents), false))
        {
            Verify.That(!new OpenXmlValidator().Validate(book).Any(), "the template is a valid workbook");
            var sheet = book.WorkbookPart!.WorksheetParts.SelectMany(p => p.Worksheet!.Descendants<DataValidation>()).ToList();
            Verify.That(sheet.Count == 2, "grade and section are chosen from lists");
        }
        IFormFile Upload(byte[] bytes) => new FormFile(new MemoryStream(bytes), 0, bytes.Length, "workbook", "students.xlsx");
        byte[] Filled(params string[][] rows)
        {
            using var stream = new MemoryStream();
            stream.Write(file.FileContents);
            using (var book = SpreadsheetDocument.Open(stream, true))
            {
                var first = (WorksheetPart)book.WorkbookPart!.GetPartById(book.WorkbookPart.Workbook!.Descendants<Sheet>().First().Id!);
                var data = first.Worksheet!.GetFirstChild<SheetData>()!;
                for (var r = 0; r < rows.Length; r++)
                {
                    var number = (uint)(r + 2);
                    data.Elements<Row>().FirstOrDefault(x => x.RowIndex?.Value == number)?.Remove();
                    var row = new Row { RowIndex = number };
                    for (var i = 0; i < 4; i++)
                        if (rows[r][i].Length > 0) row.Append(new Cell { CellReference = $"{(char)('A' + i)}{number}", DataType = CellValues.InlineString, InlineString = new InlineString(new Text(rows[r][i])) });
                    data.Append(row);
                }
                first.Worksheet.Save();
            }
            return stream.ToArray();
        }
        var empty = await StudentExcelImport.Read(Upload(file.FileContents), default);
        Verify.That(empty.Rows is null && empty.Error == "Empty", $"the empty template is recognised and has no students yet ({empty.Error})");

        async Task<(string Token, ImportPreviewPage Page)> Review(params string[][] rows)
        {
            var sent = (LocalRedirectResult)await Call((c, s) => c.ImportStudents(school, active, Upload(Filled(rows)), Words(s), Memory(s), default));
            if (temp.TryGetValue("RosterImportError", out var refused)) throw new InvalidOperationException("The file was refused: " + refused);
            var token = sent.Url.Split('/')[^1];
            return (token, (ImportPreviewPage)((ViewResult)await Call((c, s) => c.ImportPreview(school, active, token, Words(s), Memory(s), default))).Model!);
        }
        var accounts = await Accounts();
        var taken = await Run(services, async s => (await s.GetRequiredService<OrbitIdentityContext>().Users.FirstAsync(u => u.Id == Users["a1"])).Email!);
        var (badToken, bad) = await Review(["New One", "new.one@example.test", "9", "A"], ["", "x@example.test", "9", "A"], ["No Mail", "", "9", "A"], ["Wrong Place", "wrong@example.test", "9", "Z"], ["Taken Mail", taken, "9", "A"], ["Twice", "twice@example.test", "9", "A"], ["Twice B", "twice@example.test", "9", "A"]);
        Verify.That(bad.Rows.Count == 7 && bad.Ready == 2 &&
            bad.Rows.Single(r => r.Name == "No Mail").Problems.Count == 0 &&
            bad.Rows.Where(r => r.Name is not ("New One" or "No Mail")).All(r => r.Problems.Count == 1), "the preview names the problem of each row: " + string.Join(" / ", bad.Rows.Select(r => $"{r.Number} {string.Join("+", r.Problems)}")));
        Verify.That(await Call((c, s) => c.ConfirmImport(school, active, badToken, true, Roles(s), Words(s), Memory(s), default)) is LocalRedirectResult { Url: var again } && again.EndsWith(badToken, StringComparison.Ordinal) && await Accounts() == accounts,
            "a file with a problem creates nobody, not even the valid row");
        var shown = await html(new ViewResult { ViewData = Model(bad) }, views + "ImportPreview.cshtml");
        Verify.That(shown.Contains("wrong@example.test") && !shown.Contains("roster/import/confirm"), "the preview offers no confirmation while a row has a problem");

        var (good, ready) = await Review(["Import Alpha", "import.alpha@example.test", "9", "A"], ["Import Beta", "import.beta@example.test", "9", "b"]);
        Verify.That(ready.Ready == 2 && await Accounts() == accounts && (await html(new ViewResult { ViewData = Model(ready) }, views + "ImportPreview.cshtml")).Contains("roster/import/confirm"), "a good file waits for the confirmation, and nobody is created before it");
        Verify.That(await Call((c, s) => c.ImportPreview(school, coming, good, Words(s), Memory(s), default)) is LocalRedirectResult && temp.ContainsKey("RosterImportError"), "the uploaded rows belong to the year they were sent for");
        Verify.That(await Call((c, s) => c.ConfirmImport(school, active, good, false, Roles(s), Words(s), Memory(s), default)) is LocalRedirectResult && await Accounts() == accounts, "without the confirmation nothing happens");
        await Call((c, s) => c.ConfirmImport(school, active, good, true, Roles(s), Words(s), Memory(s), default));
        Verify.That(await Accounts() == accounts + 2 && temp.TryGetValue("RosterImportDone", out var done) && done is string, "the confirmation creates both students");
        var key = ((string)temp["RosterImportDone"]!).Split('|')[1];
        Verify.That(await Run(services, async s => await s.GetRequiredService<OrbitIdentityContext>().Users.CountAsync(u => u.Email!.StartsWith("import.") && u.MustChangePassword)) == 2, "both must choose their own password at the first sign-in");
        Verify.That(await Call((c, s) => c.ConfirmImport(school, active, good, true, Roles(s), Words(s), Memory(s), default)) is LocalRedirectResult && await Accounts() == accounts + 2, "the same file cannot be confirmed twice");
        Verify.That(await Call((c, s) => c.ImportCredentials(school, active, key, Memory(s), default)) is FileContentResult csv && Encoding.UTF8.GetString(csv.FileContents).Contains("import.alpha@example.test") &&
            await Call((c, s) => c.ImportCredentials(school, active, key, Memory(s), default)) is NotFoundResult, "the temporary passwords can be downloaded once");
        // The later checks count the students of the invented school, so the two imported ones leave the test database again.
        await Run(services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            var added = await db.Users.Where(u => u.Email!.StartsWith("import.")).Select(u => u.Id).ToListAsync();
            var records = await db.Set<StudentRecord>().Where(r => r.UserId != null && added.Contains(r.UserId.Value)).Select(r => r.Id).ToListAsync();
            var enrolled = await db.Set<StudentEnrollment>().Where(e => records.Contains(e.StudentId)).Select(e => e.Id).ToListAsync();
            await db.Set<EnrollmentPlacement>().Where(p => enrolled.Contains(p.EnrollmentId)).ExecuteDeleteAsync();
            await db.Set<StudentEnrollment>().Where(e => enrolled.Contains(e.Id)).ExecuteDeleteAsync();
            await db.Set<SchoolStudent>().Where(m => records.Contains(m.StudentId)).ExecuteDeleteAsync();
            await db.Set<StudentRecord>().Where(r => records.Contains(r.Id)).ExecuteDeleteAsync();
            await db.Set<UserProfile>().Where(p => added.Contains(p.UserId)).ExecuteDeleteAsync();
            await db.UserRoles.Where(r => added.Contains(r.UserId)).ExecuteDeleteAsync();
            return await db.Users.Where(u => added.Contains(u.Id)).ExecuteDeleteAsync();
        });
        Verify.That(await Accounts() == accounts, "the imported test students are gone again");
    }

    private static Microsoft.AspNetCore.Identity.RoleManager<Microsoft.AspNetCore.Identity.IdentityRole<Guid>> Roles(IServiceProvider s) =>
        s.GetRequiredService<Microsoft.AspNetCore.Identity.RoleManager<Microsoft.AspNetCore.Identity.IdentityRole<Guid>>>();
}
