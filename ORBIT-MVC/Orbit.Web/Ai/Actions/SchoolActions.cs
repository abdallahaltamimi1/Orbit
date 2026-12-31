using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Localization;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Ai.Records;
using Orbit.Web.Areas.School.Controllers;
using Orbit.Web.Areas.School.Models;
using Orbit.Web.Areas.School.Models.AcademicYears;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Resources;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Ai.Actions;

/// <summary>What the actions of a school manager share: the school of the account, its open academic years, grades and sections. Every list is read for this school only.</summary>
public abstract partial class SchoolAction(OrbitIdentityContext db, SchoolAccess schools, NativePages pages) : AssistantAction
{
    protected static readonly RecordParameter YearInput = new("year", "academic year, only when named");
    protected OrbitIdentityContext Db => db;
    protected NativePages Pages => pages;
    protected static bool Arabic => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
    public override AiRole Role => AiRole.SchoolAdmin;

    /// <summary>The school of the person. The membership is read again each time; without it the action stops.</summary>
    protected async Task<Guid?> SchoolAsync(ActionForm form, CancellationToken ct)
    {
        if (form.Person.SchoolId is { } school && await schools.IsManagerAsync(school, form.UserId, ct)) return school;
        form.Block(Say("اختر مدرستك المعتمدة من لوحة المدارس أولًا. لا تتوفر الإجراءات قبل اعتماد المدرسة.", "Actions are available once your account manages one approved school."));
        return null;
    }

    /// <summary>An academic year that is open for changes. The active one is chosen first.</summary>
    protected async Task<Guid?> YearAsync(ActionForm form, Guid school, CancellationToken ct, bool onlyActive = false)
    {
        var years = await db.Set<AcademicYear>().AsNoTracking().Where(y => y.SchoolId == school && (onlyActive ? y.Status == "Active" : y.Status != "Archived"))
            .OrderByDescending(y => y.StartDate).Select(y => new { y.Id, y.Name, y.Status }).ToListAsync(ct);
        if (years.Count == 0)
        {
            form.Block(Say("أضف سنة دراسية أولًا.", "Add an academic year first."), new ChatLink(Say("السنوات الدراسية", "Academic years"), $"/schools/{school}/academic-years"));
            return null;
        }
        var chosen = form.Pick("year", Say("السنة الدراسية", "Academic year"), years.Select(y => new ActionOption(y.Id, y.Name)).ToList(), preset: (years.FirstOrDefault(y => y.Status == "Active") ?? years[0]).Id.ToString());
        return chosen is null ? null : Guid.Parse(chosen.Value);
    }

    protected sealed record Place(Guid GradeId, Guid SectionId, string Grade, string Section, byte? Level)
    {
        public string Name => Grade + " · " + Section;
    }

    /// <summary>The active classes of a year: one entry for each section, with its grade.</summary>
    protected async Task<List<Place>> PlacesAsync(Guid school, Guid year, CancellationToken ct)
    {
        var rows = await (from section in db.Set<Section>().AsNoTracking()
                          join grade in db.Set<Grade>().AsNoTracking() on section.GradeId equals grade.Id
                          where section.SchoolId == school && section.AcademicYearId == year && section.Status == "Active" && grade.Status == "Active"
                          select new { GradeId = grade.Id, SectionId = section.Id, Grade = grade.Name, Section = section.Name, grade.NumericLevel }).ToListAsync(ct);
        return rows.Select(r => new Place(r.GradeId, r.SectionId, GradeNames.DisplayName(r.Grade, Arabic), r.Section, r.NumericLevel ?? GradeNames.FindStandardLevel(r.Grade)))
            .OrderBy(p => p.Level ?? byte.MaxValue).ThenBy(p => p.Grade).ThenBy(p => p.Section, StringComparer.CurrentCulture).ToList();
    }

    protected static List<ActionOption> Options(IEnumerable<Place> places) => places.Select(p => new ActionOption(p.SectionId, p.Name, (p.Level?.ToString(CultureInfo.InvariantCulture) ?? p.Grade) + " " + Code(p.Section))).ToList();

    /// <summary>"التاسع أ", "9A" and "grade 9 section A" all mean "9 A".</summary>
    internal static string Class(string words)
    {
        var tokens = Tokens().Matches(words).Select(m => m.Value).Where(w => !Fillers.Contains(ArabicKey(w))).ToList();
        if (tokens.Count < 2) return words;
        return GradeNames.FindStandardLevel(string.Join(' ', tokens.SkipLast(1))) is { } level ? $"{level} {Code(tokens[^1])}" : words;
    }

    /// <summary>"أ" and "A" are the same section, exactly as on the page.</summary>
    internal static string Code(string section)
    {
        var name = section.Replace("ـ", "").Trim();
        var at = Array.IndexOf(AcademicYearsController.ArabicSections, name is "ا" or "إ" ? "أ" : name is "هـ" ? "ه" : name);
        return at >= 0 ? ((char)('A' + at)).ToString() : name;
    }

    private static readonly HashSet<string> Fillers = ["شعبه", "الشعبه", "section", "والشعبه", "وشعبه"];
    private static string ArabicKey(string word) => RecordArgs.Key(word);
    [GeneratedRegex(@"\p{Nd}+|[\p{L}\p{M}ـ]+")] private static partial Regex Tokens();

    protected static string Roster(Guid school, Guid year) => $"/schools/{school}/academic-years/{year}/roster";
    protected static string Classes(Guid school, Guid year) => $"/schools/{school}/academic-years/{year}/sections";
}

/// <summary>One new student with an account, exactly like "issue an account" on the roster page.</summary>
public sealed class RegisterStudentAction(OrbitIdentityContext db, SchoolAccess schools, NativePages pages) : SchoolAction(db, schools, pages)
{
    public override string Id => "school.student";
    public override string Meaning => "Register one new student with an account and place the student in a class. For many students use school.import.";
    public override IReadOnlyList<RecordParameter> Inputs => [new("name", "full name of the student"), new("email", "e-mail of the student"), new("class", "grade and section, for example 9 A"), YearInput];
    public override string Title => Say("تسجيل طالب", "Register a student");
    public override string Confirm => Say("تأكيد التسجيل", "Confirm registration");
    public override string? Page => "Nav.AcademicYears";
    public override string[][] Cues => [["register", "enroll", "enrol ", "add ", "create", "new ", "سجل", "تسجيل", "أضف", "ضيف", "أنشئ", "جديد"], ["student ", "pupil", "طالب ", "طالبة", "طالبا"]];

    public override async Task FormAsync(ActionForm form, CancellationToken ct)
    {
        if (await SchoolAsync(form, ct) is not { } school) return;
        var name = form.Text("name", Say("اسم الطالب الكامل", "Full name"), 160, min: 3);
        var email = form.Email("email", Say("البريد الإلكتروني", "E-mail"));
        if (await YearAsync(form, school, ct) is not { } year) return;
        var places = await PlacesAsync(school, year, ct);
        if (places.Count == 0) { form.Block(Say("لا توجد شعب نشطة في هذه السنة. أنشئ شعبة أولًا.", "This year has no active sections. Create a section first."), new ChatLink(Say("الصفوف والشعب", "Classes and sections"), Classes(school, year))); return; }
        form.Pick("class", Say("الصف والشعبة", "Class"), Options(places), tidy: Class);
        // The same two rules as on the page, said before the confirmation instead of after it.
        if (email.Length > 0 && await Db.Users.AsNoTracking().AnyAsync(u => u.NormalizedEmail == email.ToUpper() || u.NormalizedUserName == email.ToUpper(), ct))
            form.Problem(Say("هذا البريد مستخدم لحساب آخر. اكتب بريدًا مختلفًا.", "This e-mail already belongs to an account. Use a different one."));
        if (name.Length > 0 && await (from member in Db.Set<SchoolStudent>() join record in Db.Set<StudentRecord>() on member.StudentId equals record.Id where member.SchoolId == school && record.FullName == name select member.Id).AnyAsync(ct))
            form.Problem(Say("يوجد في مدرستك سجل بهذا الاسم. راجع السجل قبل إنشاء حساب آخر.", "Your school already has a record with this name. Check it before you create another account."));
        form.Fact(Say("ما سيحدث", "What will happen"), Say("إنشاء حساب بكلمة مرور مؤقتة، وقيد الطالب في الشعبة.", "An account with a temporary password is created and the student is enrolled in the class."));
    }

    public override async Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct)
    {
        var (school, year) = (form.Person.SchoolId!.Value, form.Id("year"));
        var place = (await PlacesAsync(school, year, ct)).First(p => p.SectionId == form.Id("class"));
        string? download = null;
        var input = new IssueStudentInput { Name = form["name"], Email = form["email"], GradeId = place.GradeId, SectionId = place.SectionId, Confirmed = true };
        var result = await Pages.RunAsync<AcademicYearsController>(nameof(AcademicYearsController.IssueStudent), input, async (page, services) =>
        {
            var answer = await page.IssueStudent(school, year, input, services.GetRequiredService<RoleManager<IdentityRole<Guid>>>(), ct);
            if (answer is ViewResult { Model: IssuedStudent issued }) download = page.KeepForDownload(issued, services.GetRequiredService<IMemoryCache>());
            return answer;
        });
        var roster = new ChatLink(Say("قائمة الطلبة", "Student roster"), Roster(school, year));
        return !result.Ok ? ActionOutcome.Failed(result.Message, roster)
            : ActionOutcome.Done(Say($"سُجّل الطالب في {place.Name}. نزّل كلمة المرور المؤقتة من البطاقة خلال 10 دقائق.", $"The student is registered in {place.Name}. Download the temporary password from the card within 10 minutes."), roster)
                with { Once = download is null ? null : new(Say("تنزيل كلمة المرور المؤقتة", "Download the temporary password"), download) };
    }
}

/// <summary>
/// Many students from an Excel file. The file goes straight to the import of the roster page, inside this server: it is read, checked and kept there for 20 minutes.
/// The assistant keeps only the number of that import, so neither the file nor a name in it can reach a model.
/// </summary>
public sealed class ImportStudentsAction(OrbitIdentityContext db, SchoolAccess schools, NativePages pages) : SchoolAction(db, schools, pages)
{
    private const int MaxShown = 8;
    private const string Token = "token", TokenYear = "tokenYear";
    public override string Id => "school.import";
    public override string Meaning => "Register many students from an attached Excel file.";
    public override IReadOnlyList<RecordParameter> Inputs => [YearInput];
    public override string Title => Say("تسجيل طلبة من ملف Excel", "Register students from Excel");
    public override string Confirm => Say("تسجيل الطلبة", "Register the students");
    public override string? Page => "Nav.AcademicYears";
    public override bool TakesFile => true;
    public override string[][] Cues => [["excel", "xlsx", "file", "sheet", "import", "students", "bulk", "اكسل", "إكسل", "ملف", "استيراد", "استورد", "طلاب", "طلبة", "الطلاب", "الطلبة"], ["register", "enroll", "add ", "import", "upload", "سجل", "تسجيل", "أضف", "ضيف", "استورد", "استيراد", "ارفع"]];

    public override async Task FormAsync(ActionForm form, CancellationToken ct)
    {
        if (await SchoolAsync(form, ct) is not { } school || await YearAsync(form, school, ct) is not { } year) return;
        if (form.Kept.TryGetValue(TokenYear, out var tokenYear) && tokenYear != year.ToString()) form.Kept.Clear();
        var hint = Say("ملف xlsx بالقالب الجاهز. يبقى الملف داخل ORBIT ولا يُرسل إلى أي خدمة خارجية.", "An xlsx file in the ready template. The file stays inside ORBIT and is not sent to any outside service.");
        ImportPreviewPage? preview = null;
        if (form.Kept.TryGetValue(Token, out var token))
        {
            var read = await Pages.RunAsync<AcademicYearsController>(nameof(AcademicYearsController.ImportPreview), null,
                (page, services) => page.ImportPreview(school, year, token, services.GetRequiredService<IStringLocalizer<SchoolPagesResource>>(), services.GetRequiredService<IMemoryCache>(), ct), changes: false);
            preview = read.Model as ImportPreviewPage;
            if (preview is null) { form.Kept.Clear(); form.Notice(read.Message); }
        }
        form.File("file", Say("ملف الطلبة", "Student file"), preview is null ? null : Say($"الصفوف المقروءة: {preview.Rows.Count}", $"{preview.Rows.Count} rows read"), hint);
        if (preview is null) { form.Link(new(Say("تنزيل القالب الجاهز", "Download the template"), Roster(school, year) + "/import/template")); return; }

        var wrong = preview.Rows.Where(r => r.Problems.Count > 0).ToList();
        form.Fact(Say("عدد الطلبة", "Students"), RecordArgs.Number(preview.Rows.Count));
        form.Fact(Say("صفوف سليمة", "Rows without a problem"), RecordArgs.Number(preview.Ready));
        if (wrong.Count == 0)
            foreach (var place in preview.Rows.GroupBy(r => GradeNames.DisplayName(r.Grade, Arabic) + " · " + r.Section).OrderBy(g => g.Key).Take(MaxShown)) form.Fact(place.Key, RecordArgs.Number(place.Count()));
        else
        {
            form.Problem(Say($"{wrong.Count} من الصفوف فيها مشكلة. صحّح الملف ثم أرفقه من جديد: يُسجَّل الجميع معًا أو لا يُسجَّل أحد.", $"{wrong.Count} rows have a problem. Correct the file and attach it again: all students are registered together, or none."));
            foreach (var row in wrong.Take(MaxShown)) form.Problem(Say($"الصف {row.Number}: ", $"Row {row.Number}: ") + string.Join(Say("، ", "; "), row.Problems));
            form.Link(new(Say("كل الصفوف", "All rows"), $"{Roster(school, year)}/import/preview/{token}"));
        }
    }

    public override async Task<string?> AttachAsync(ActionForm form, IFormFile file, CancellationToken ct)
    {
        var (school, year) = (form.Person.SchoolId!.Value, form.Id("year"));
        if (year == Guid.Empty) return Say("اختر السنة الدراسية أولًا.", "Choose the academic year first.");
        var result = await Pages.RunAsync<AcademicYearsController>(nameof(AcademicYearsController.ImportStudents), null,
            (page, services) => page.ImportStudents(school, year, file, services.GetRequiredService<IStringLocalizer<SchoolPagesResource>>(), services.GetRequiredService<IMemoryCache>(), ct), changes: false);
        form.Kept.Clear();
        if (!result.Ok || result.Url is not { } url) return result.Message;
        form.Kept[Token] = url[(url.LastIndexOf('/') + 1)..];
        form.Kept[TokenYear] = year.ToString();
        return null;
    }

    public override async Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct)
    {
        var (school, year) = (form.Person.SchoolId!.Value, form.Id("year"));
        var result = await Pages.RunAsync<AcademicYearsController>(nameof(AcademicYearsController.ConfirmImport), null, (page, services) => page.ConfirmImport(school, year, form.Kept[Token], true,
            services.GetRequiredService<RoleManager<IdentityRole<Guid>>>(), services.GetRequiredService<IStringLocalizer<SchoolPagesResource>>(), services.GetRequiredService<IMemoryCache>(), ct));
        var roster = new ChatLink(Say("قائمة الطلبة", "Student roster"), Roster(school, year));
        if (!result.Ok) return ActionOutcome.Failed(result.Message, roster);
        // The page goes back to its preview when a row has a problem by now. Nothing was saved then.
        if (result.Values.GetValueOrDefault("done") is not string done || done.Split('|') is not [var count, var credentials])
            return ActionOutcome.Failed(Say("تغيّرت بيانات المدرسة منذ المعاينة، ولم يُسجَّل أحد. راجع البطاقة.", "The school's records changed since the preview, and nobody was registered. Check the card."), roster);
        form.Kept.Clear();
        return ActionOutcome.Done(Say($"سُجّل {count} من الطلبة. نزّل كلمات المرور المؤقتة من البطاقة خلال 10 دقائق.", $"{count} students are registered. Download the temporary passwords from the card within 10 minutes."), roster)
            with { Once = new(Say("تنزيل كلمات المرور المؤقتة", "Download the temporary passwords"), $"{Roster(school, year)}/import/credentials/{credentials}") };
    }
}

public sealed class CreateGradesAction(OrbitIdentityContext db, SchoolAccess schools, NativePages pages) : SchoolAction(db, schools, pages)
{
    public override string Id => "school.grades";
    public override string Meaning => "Add grades (1 to 12) to the school, without sections. When sections are named too, use school.sections.";
    public override IReadOnlyList<RecordParameter> Inputs => [new("grades", "grade numbers separated by commas, for example 7,8,9")];
    public override string Title => Say("إضافة صفوف", "Add grades");
    public override string Confirm => Say("إضافة الصفوف", "Add the grades");
    public override string? Page => "Nav.AcademicYears";
    public override string[][] Cues => [["create", "add ", "new ", "أنشئ", "أضف", "ضيف", "جديد"], ["grade", "classes", "صف ", "صفوف", "الصف "]];

    public override async Task FormAsync(ActionForm form, CancellationToken ct)
    {
        if (await SchoolAsync(form, ct) is not { } school) return;
        var stored = await Db.Set<Grade>().AsNoTracking().Where(g => g.SchoolId == school).Select(g => new { g.Name, g.NumericLevel }).ToListAsync(ct);
        var have = stored.Select(g => (int?)(g.NumericLevel ?? GradeNames.FindStandardLevel(g.Name))).ToHashSet();
        var missing = Enumerable.Range(1, 12).Where(level => !have.Contains(level)).ToList();
        if (missing.Count == 0) { form.Block(Say("كل الصفوف من 1 إلى 12 موجودة في مدرستك.", "Your school already has all grades from 1 to 12."), new ChatLink(Say("السنوات الدراسية", "Academic years"), $"/schools/{school}/academic-years")); return; }
        form.PickMany("grades", Say("الصفوف", "Grades"), missing.Select(level => new ActionOption(level.ToString(CultureInfo.InvariantCulture), GradeNames.StandardName(level, Arabic))).ToList(),
            hint: Say("لا تظهر الصفوف الموجودة في مدرستك.", "Grades that your school already has are not listed."), tidy: words => GradeNames.FindStandardLevel(words)?.ToString(CultureInfo.InvariantCulture) ?? words);
        var year = await Db.Set<AcademicYear>().AsNoTracking().Where(y => y.SchoolId == school && y.Status != "Archived").OrderByDescending(y => y.Status == "Active").ThenByDescending(y => y.StartDate).Select(y => (Guid?)y.Id).FirstOrDefaultAsync(ct);
        if (year is null) form.Block(Say("أضف سنة دراسية أولًا.", "Add an academic year first."), new ChatLink(Say("السنوات الدراسية", "Academic years"), $"/schools/{school}/academic-years"));
        form.Found = year;
    }

    public override async Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct)
    {
        var (school, year) = (form.Person.SchoolId!.Value, (Guid)form.Found!);
        var levels = form.Many("grades").Select(int.Parse).ToArray();
        var result = await Pages.RunAsync<AcademicYearsController>(nameof(AcademicYearsController.CreateGrades), null, (page, _) => page.CreateGrades(school, year, levels, null, ct));
        var link = new ChatLink(Say("الصفوف والشعب", "Classes and sections"), Classes(school, year));
        return result.Ok ? ActionOutcome.Done(Say("أُضيفت الصفوف: ", "Grades added: ") + form.Shown("grades") + ".", link) : ActionOutcome.Failed(result.Message, link);
    }
}

public sealed class CreateSectionsAction(OrbitIdentityContext db, SchoolAccess schools, NativePages pages) : SchoolAction(db, schools, pages)
{
    public override string Id => "school.sections";
    public override string Meaning => "Create sections (classes) of one grade in an academic year. It also adds the grade when the school does not have it yet.";
    public override IReadOnlyList<RecordParameter> Inputs => [new("grade", "one grade, for example 9"), new("sections", "section letters as the message writes them, separated by commas, for example A,B or أ,ب"), YearInput];
    public override string Title => Say("إنشاء شعب", "Create sections");
    public override string Confirm => Say("إنشاء الشعب", "Create the sections");
    public override string? Page => "Nav.AcademicYears";
    public override string[][] Cues => [["create", "add ", "new ", "أنشئ", "أضف", "ضيف", "افتح", "جديد"], ["section", "شعبة", "شعب ", "شعبتين"]];

    public override async Task FormAsync(ActionForm form, CancellationToken ct)
    {
        if (await SchoolAsync(form, ct) is not { } school || await YearAsync(form, school, ct) is not { } year) return;
        var grades = (await Db.Set<Grade>().AsNoTracking().Where(g => g.SchoolId == school).Select(g => new { g.Id, g.Name, g.NumericLevel, g.Status }).ToListAsync(ct))
            .Select(g => (g.Id, g.Name, g.Status, Level: (int?)(g.NumericLevel ?? GradeNames.FindStandardLevel(g.Name)))).ToList();
        var options = grades.Where(g => g.Status == "Active").Select(g => (Order: g.Level ?? 99, Option: new ActionOption(g.Id, GradeNames.DisplayName(g.Name, Arabic), g.Level?.ToString(CultureInfo.InvariantCulture))))
            .Concat(Enumerable.Range(1, 12).Where(level => grades.All(g => g.Level != level)).Select(level => (Order: level, Option: new ActionOption("new:" + level, GradeNames.StandardName(level, Arabic) + Say(" (جديد)", " (new)"), level.ToString(CultureInfo.InvariantCulture)))))
            .OrderBy(o => o.Order).Select(o => o.Option).ToList();
        var grade = form.Pick("grade", Say("الصف", "Grade"), options, tidy: words => GradeNames.FindStandardLevel(words)?.ToString(CultureInfo.InvariantCulture) ?? words);
        var gradeId = Guid.TryParse(grade?.Value, out var id) ? id : Guid.Empty;
        var taken = (await Db.Set<Section>().AsNoTracking().Where(s => s.SchoolId == school && s.AcademicYearId == year && s.GradeId == gradeId).Select(s => s.Name).ToListAsync(ct)).Select(Code).ToHashSet();
        form.PickMany("sections", Say("الشعب", "Sections"), Enumerable.Range(0, 26).Select(i => (Code: ((char)('A' + i)).ToString(), Arabic: AcademicYearsController.ArabicSections[i])).Where(s => !taken.Contains(s.Code))
            .Select(s => new ActionOption(s.Code, s.Code + " (" + s.Arabic + ")", s.Code + "|" + s.Arabic)).ToList(), hint: Say("لا تظهر الشعب الموجودة في هذا الصف.", "Sections that this grade already has are not listed."),
            tidy: words => Code(words.Split(' ', StringSplitOptions.RemoveEmptyEntries)[^1]));
        if (grade is not null && gradeId == Guid.Empty) form.Notice(Say("هذا الصف غير موجود في مدرستك وسيُضاف مع الشعب.", "Your school does not have this grade yet. It is added together with the sections."));
    }

    public override async Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct)
    {
        var (school, year) = (form.Person.SchoolId!.Value, form.Id("year"));
        Guid? grade = Guid.TryParse(form["grade"], out var id) ? id : null;
        byte? level = grade is null ? byte.Parse(form["grade"]["new:".Length..], CultureInfo.InvariantCulture) : null;
        var result = await Pages.RunAsync<AcademicYearsController>(nameof(AcademicYearsController.CreateSections), null, (page, _) => page.CreateSections(school, year, grade, level, form.Many("sections"), null, true, ct));
        var link = new ChatLink(Say("الصفوف والشعب", "Classes and sections"), Classes(school, year));
        return result.Ok ? ActionOutcome.Done(Say("أُنشئت الشعب ", "Sections created: ") + string.Join(Say("، ", ", "), form.Many("sections")) + Say(" في ", " in ") + form.Shown("grade").Replace(Say(" (جديد)", " (new)"), "") + ".", link) : ActionOutcome.Failed(result.Message, link);
    }
}

public sealed class AssignTeacherAction(OrbitIdentityContext db, SchoolAccess schools, NativePages pages) : SchoolAction(db, schools, pages)
{
    public override string Id => "school.teacher";
    public override string Meaning => "Assign a teacher of the school to teach one subject in one class. Not for ending or changing an assignment.";
    public override IReadOnlyList<RecordParameter> Inputs => [new("teacher", "name of the teacher"), new("subject", "name of the subject"), new("class", "grade and section, for example 9 A"), YearInput];
    public override string Title => Say("تكليف معلم", "Assign a teacher");
    public override string Confirm => Say("تأكيد التكليف", "Confirm assignment");
    public override string? Page => "Nav.Subjects";
    public override string[][] Cues => [["assign ", "allocate", "give ", "كلف", "تكليف", "وزع", "أسند", "إسناد", "عين "], ["teacher", "معلم", "استاذ", "أستاذ", "مدرس "]];

    public override async Task FormAsync(ActionForm form, CancellationToken ct)
    {
        if (await SchoolAsync(form, ct) is not { } school || await YearAsync(form, school, ct) is not { } year) return;
        var teachers = await (from link in Db.Set<SchoolTeacher>().AsNoTracking() join record in Db.Set<TeacherRecord>().AsNoTracking() on link.TeacherId equals record.Id
                              where link.SchoolId == school && link.Status == "Active" orderby record.FullName select new { link.Id, record.FullName }).ToListAsync(ct);
        var subjects = await Db.Set<SchoolSubject>().AsNoTracking().Where(s => s.SchoolId == school && s.Status == "Active").Select(s => new { s.Id, s.Name, s.NameAr, s.NameEn }).ToListAsync(ct);
        var places = await PlacesAsync(school, year, ct);
        if (teachers.Count == 0) { form.Block(Say("لا يوجد معلمون نشطون في مدرستك.", "Your school has no active teachers."), new ChatLink(Say("المعلمون", "Teachers"), $"/schools/{school}/academic-years/{year}/teachers")); return; }
        if (subjects.Count == 0) { form.Block(Say("لم تعتمد المدرسة أي مادة بعد.", "The school has not adopted a subject yet."), new ChatLink(Say("المواد", "Subjects"), $"/schools/{school}/subjects")); return; }
        if (places.Count == 0) { form.Block(Say("لا توجد شعب نشطة في هذه السنة.", "This year has no active sections."), new ChatLink(Say("الصفوف والشعب", "Classes and sections"), Classes(school, year))); return; }
        form.Pick("teacher", Say("المعلم", "Teacher"), teachers.Select(t => new ActionOption(t.Id, t.FullName)).ToList());
        var subject = form.Pick("subject", Say("المادة", "Subject"), subjects.Select(s => new ActionOption(s.Id, (Arabic ? s.NameAr : s.NameEn) ?? s.Name, string.Join('|', new[] { s.Name, s.NameAr, s.NameEn }.OfType<string>()))).OrderBy(o => o.Label).ToList());
        var place = form.Pick("class", Say("الصف والشعبة", "Class"), Options(places), tidy: Class);
        if (subject is null || place is null) return;
        var (subjectId, sectionId) = (Guid.Parse(subject.Value), Guid.Parse(place.Value));
        var current = await (from row in Db.Set<TeachingAssignment>().AsNoTracking() join link in Db.Set<SchoolTeacher>().AsNoTracking() on row.SchoolTeacherId equals link.Id join record in Db.Set<TeacherRecord>().AsNoTracking() on link.TeacherId equals record.Id
                             where row.SchoolId == school && row.AcademicYearId == year && row.SectionId == sectionId && row.SubjectId == subjectId && row.Status == "Active" select record.FullName).FirstOrDefaultAsync(ct);
        if (current is null) return;
        form.Problem(Say($"{current} يدرّس هذه المادة في هذه الشعبة حاليًا. تغيير التكليف القائم يتم من صفحة المعلمين.", $"{current} already teaches this subject in this class. An existing assignment is changed on the teachers page."));
        form.Link(new(Say("المعلمون", "Teachers"), $"/schools/{school}/academic-years/{year}/teachers"));
    }

    public override async Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct)
    {
        var (school, year) = (form.Person.SchoolId!.Value, form.Id("year"));
        var place = (await PlacesAsync(school, year, ct)).First(p => p.SectionId == form.Id("class"));
        var input = new AssignmentInput { GradeId = place.GradeId, SectionId = place.SectionId, SubjectId = form.Id("subject"), Confirmed = true };
        var result = await Pages.RunAsync<AcademicYearsController>(nameof(AcademicYearsController.SaveAssignment), input, (page, _) => page.SaveAssignment(school, year, form.Id("teacher"), input, ct));
        var link = new ChatLink(Say("تكليفات المعلم", "The teacher's assignments"), $"/schools/{school}/academic-years/{year}/teachers/{form.Id("teacher")}");
        return result.Ok ? ActionOutcome.Done(Say($"كُلّف {form.Shown("teacher")} بتدريس {form.Shown("subject")} في {place.Name}.", $"{form.Shown("teacher")} now teaches {form.Shown("subject")} in {place.Name}."), link) : ActionOutcome.Failed(result.Message, link);
    }
}

public sealed class TransferChannelAction(OrbitIdentityContext db, SchoolAccess schools, SchoolChannelAccess access, NativePages pages) : SchoolAction(db, schools, pages)
{
    public override string Id => "school.channel";
    public override bool ChangesExisting => true;
    public override string Meaning => "Move an educational channel of the school to another teacher.";
    public override IReadOnlyList<RecordParameter> Inputs => [new("channel", "name of the channel"), new("teacher", "name of the new teacher"), new("reason", "reason for the change")];
    public override string Title => Say("نقل قناة إلى معلم آخر", "Move a channel to another teacher");
    public override string Confirm => Say("نقل القناة", "Move the channel");
    public override string? Page => "Nav.SchoolChannels";
    public override string[][] Cues => [["transfer", "move ", "change the owner", "انقل", "نقل", "حول "], ["channel", "قناة", "قنوات"]];

    public override async Task FormAsync(ActionForm form, CancellationToken ct)
    {
        if (await SchoolAsync(form, ct) is not { } school) return;
        var channels = await SchoolChannelsAsync(Db, school, ct);
        if (channels.Count == 0) { form.Block(Say("لا توجد قنوات نشطة في السنة الحالية.", "The active year has no channels."), new ChatLink(Say("قنوات المدرسة", "School channels"), $"/school-channels?schoolId={school}")); return; }
        var channel = form.Pick("channel", Say("القناة", "Channel"), channels);
        List<ActionOption> teachers = channel is null ? [] : (await access.TransferCandidates(Guid.Parse(channel.Value), ct)).Select(t => new ActionOption(t.Id, t.Name)).ToList();
        form.Pick("teacher", Say("المعلم الجديد", "New teacher"), teachers, hint: Say("المعلمون المكلفون بكل شعب القناة.", "Teachers who are assigned to all sections of the channel."));
        form.Text("reason", Say("السبب", "Reason"), 500);
        if (channel is not null && teachers.Count == 0) form.Problem(Say("لا يوجد معلم آخر مكلف بكل شعب هذه القناة.", "No other teacher is assigned to all sections of this channel."));
    }

    internal static async Task<List<ActionOption>> SchoolChannelsAsync(OrbitIdentityContext db, Guid school, CancellationToken ct) =>
        (await (from channel in db.Set<EducationalChannel>().AsNoTracking() join year in db.Set<AcademicYear>().AsNoTracking() on channel.AcademicYearId equals year.Id
                where channel.Kind == "School" && channel.SchoolId == school && channel.Status == "Active" && year.Status == "Active" select new { channel.Id, channel.NameAr, channel.NameEn }).ToListAsync(ct))
        .Select(c => new ActionOption(c.Id, c.NameAr ?? c.NameEn, c.NameEn)).OrderBy(o => o.Label).ToList();

    public override async Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct)
    {
        var id = form.Id("channel");
        var version = await Db.Set<EducationalChannel>().AsNoTracking().Where(c => c.Id == id).Select(c => c.Version).SingleAsync(ct);
        var input = new SchoolChannelsController.ChannelInput { Operation = "transfer", NewOwnerId = form.Id("teacher"), Reason = form["reason"], Version = Convert.ToHexString(version), Confirmed = true };
        var result = await Pages.RunAsync<SchoolChannelsController>(nameof(SchoolChannelsController.Manage), input, (page, _) => page.Manage(id, input, ct));
        var link = new ChatLink(form.Shown("channel"), $"/channel-workspace/{id}");
        return result.Ok ? ActionOutcome.Done(Say($"نُقلت القناة إلى {form.Shown("teacher")}.", $"The channel now belongs to {form.Shown("teacher")}."), link) : ActionOutcome.Failed(result.Message, link);
    }
}

public sealed class SchoolAnnouncementAction(OrbitIdentityContext db, SchoolAccess schools, NativePages pages) : SchoolAction(db, schools, pages)
{
    public override string Id => "school.announcement";
    public override string Meaning => "Write a school announcement for teachers, students, grades or classes; publish it now, at a time, or keep a draft.";
    public override IReadOnlyList<RecordParameter> Inputs => [new("title", "title, only when the message calls it a title"), new("text", "the text of the announcement; a quoted label that is not called a title belongs here"), new("audience", "teachers, students, everyone, a grade such as 9 or a class such as 9 A; several separated by commas"),
        new("publish", "now, later or draft"), new("publishAt", "publication time")];
    public override string Title => Say("إعلان مدرسي", "School announcement");
    public override string Confirm => Say("حفظ الإعلان", "Save the announcement");
    public override string? Page => "Nav.SchoolAnnouncements";
    public override string[][] Cues => [["announce", "إعلان", "أعلن", "عمم", "تعميم"]];

    public override async Task FormAsync(ActionForm form, CancellationToken ct)
    {
        if (await SchoolAsync(form, ct) is not { } school) return;
        form.Text("title", Say("العنوان", "Title"), 160);
        form.LongText("text", Say("نص الإعلان", "Text"), 10_000);
        var year = await Db.Set<AcademicYear>().AsNoTracking().Where(y => y.SchoolId == school && y.Status == "Active").Select(y => (Guid?)y.Id).FirstOrDefaultAsync(ct);
        var places = year is null ? [] : await PlacesAsync(school, year.Value, ct);
        List<ActionOption> audience = [new("Teacher", Say("كل المعلمين", "All teachers"), "teachers|teacher|staff|المعلمين|معلمين|المعلمون|الأساتذة"), new("Student", Say("كل الطلبة", "All students"), "students|student|الطلاب|طلاب|الطلبة|طلبة"),
            .. places.GroupBy(p => p.GradeId).Select(g => new ActionOption("grade:" + g.Key, g.First().Grade, g.First().Level?.ToString(CultureInfo.InvariantCulture))),
            .. Options(places).Select(o => o with { Value = "section:" + o.Value })];
        form.PickMany("audience", Say("لمن", "For"), audience, tidy: words => new ChatWords(words).Has(["everyone", "everybody", "all ", "whole school", "الجميع", "الكل", "المدرسة كلها"]) ? "Teacher\nStudent" : GradeNames.FindStandardLevel(words)?.ToString(CultureInfo.InvariantCulture) ?? Class(words));
        form.Publication();
    }

    public override async Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct)
    {
        var (school, audience, way) = (form.Person.SchoolId!.Value, form.Many("audience"), form["publish"]);
        Guid[] Of(string kind) => audience.Where(a => a.StartsWith(kind, StringComparison.Ordinal)).Select(a => Guid.Parse(a[kind.Length..])).ToArray();
        var input = new SchoolAnnouncementsController.AnnouncementInput { Title = form["title"], Content = form["text"], TargetKinds = audience.Where(a => a is "Teacher" or "Student").ToArray(), GradeIds = Of("grade:"), SectionIds = Of("section:"),
            PublishNow = way == "now", Schedule = way == "later" ? form["publishAt"] : null };
        var result = await Pages.RunAsync<SchoolAnnouncementsController>(nameof(SchoolAnnouncementsController.Save), input, (page, _) => page.Save(school, input, ct));
        if (!result.Ok) return ActionOutcome.Failed(result.Message, new ChatLink(Say("الإعلانات", "Announcements"), "/school-announcements"));
        return ActionOutcome.Done(way switch { "later" => Say($"جُدول الإعلان: {form.Shown("publishAt")}.", $"The announcement is scheduled for {form.Shown("publishAt")}."), "draft" => Say("حُفظ الإعلان كمسودة.", "The announcement is saved as a draft."), _ => Say("نُشر الإعلان.", "The announcement is published.") },
            new ChatLink(Say("افتح الإعلان", "Open the announcement"), $"/school-announcements/{result.Id()}"));
    }
}

public sealed class SchoolMeetingAction(OrbitIdentityContext db, SchoolAccess schools, LearningMeetingAccess access, NativePages pages) : SchoolAction(db, schools, pages)
{
    public override string Id => "school.meeting";
    public override string Meaning => "Schedule an online meeting for the staff of the school or for the students of one channel.";
    public override IReadOnlyList<RecordParameter> Inputs => [new("with", "staff, or the name of a channel"), .. MeetingFields.Inputs];
    public override string Title => Say("جدولة اجتماع", "Schedule a meeting");
    public override string Confirm => Say("جدولة الاجتماع", "Schedule the meeting");
    public override string? Page => "Nav.Meetings";
    public override string[][] Cues => [["meeting", "اجتماع", "لقاء"], ["schedule", "create", "add ", "arrange", "set up", "new ", "جدول", "أنشئ", "اعمل", "رتب", "أضف", "حدد"]];

    public override async Task FormAsync(ActionForm form, CancellationToken ct)
    {
        if (await SchoolAsync(form, ct) is not { } school) return;
        List<ActionOption> with = [new("Staff", Say("المعلمون والإدارة", "Teachers and management"), "staff|teachers|all teachers|المعلمين|معلمين|كل المعلمين|الموظفين|الهيئة التدريسية"), .. await TransferChannelAction.SchoolChannelsAsync(Db, school, ct)];
        var chosen = form.Pick("with", Say("مع", "With"), with);
        MeetingFields.Read(form);
        if (chosen is not null) await MeetingFields.CountAsync(form, access, chosen.Value == "Staff" ? "Staff" : "Classroom", school, chosen.Value == "Staff" ? null : Guid.Parse(chosen.Value), ct);
    }

    public override Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct) => MeetingFields.SaveAsync(form, Pages, form["with"] == "Staff" ? "Staff" : "Classroom", form.Person.SchoolId, form["with"] == "Staff" ? null : form.Id("with"), null, ct);
}

/// <summary>The part of a meeting that school managers and teachers fill in the same way.</summary>
internal static class MeetingFields
{
    public static readonly RecordParameter[] Inputs = [new("title", "title or topic of the meeting"), new("start", "start time"), new("minutes", "length in minutes"), new("link", "Google Meet or Zoom link"), new("description", "description")];

    public static void Read(ActionForm form)
    {
        form.Text("title", Say("العنوان", "Title"), 150);
        form.When("start", Say("الموعد", "Start"));
        form.Number("minutes", Say("المدة بالدقائق", "Minutes"), 15, 1440, 45);
        form.Url("link", Say("رابط الاجتماع", "Meeting link"), Say("رابط غرفة في Google Meet أو Zoom.", "A room link from Google Meet or Zoom."), LearningMeetingsController.ValidExternalLink);
        form.LongText("description", Say("الوصف", "Description"), 3000, required: false);
    }

    public static async Task CountAsync(ActionForm form, LearningMeetingAccess access, string kind, Guid? school, Guid? channel, CancellationToken ct)
    {
        var scope = await access.Organizable(form.UserId, kind, school, channel, ct);
        if (scope is null) { form.Problem(Say("لا يمكنك تنظيم اجتماع هنا الآن.", "You cannot organise a meeting here right now.")); return; }
        var invited = (await access.Eligible(scope, ct)).Count(id => id != form.UserId);
        form.Fact(Say("عدد المدعوين", "People invited"), RecordArgs.Number(invited));
        if (invited == 0) form.Problem(Say("لا يوجد أحد لدعوته بعد.", "There is nobody to invite yet."));
    }

    public static async Task<ActionOutcome> SaveAsync(ActionForm form, NativePages pages, string kind, Guid? school, Guid? channel, string? audience, CancellationToken ct)
    {
        var input = new LearningMeetingsController.MeetingInput { Kind = kind, SchoolId = school, ChannelId = channel, Title = form["title"], Description = form["description"], Start = form["start"],
            DurationMinutes = int.Parse(form["minutes"], CultureInfo.InvariantCulture), ExternalUrl = form["link"], Audience = audience, Key = form.Key };
        var result = await pages.RunAsync<LearningMeetingsController>(nameof(LearningMeetingsController.Save), input, (page, _) => page.Save(input, ct));
        return result.Ok ? ActionOutcome.Done(Say($"جُدول الاجتماع: {form.Shown("start")}، ووصل إشعار إلى المدعوين.", $"The meeting is scheduled for {form.Shown("start")} and the people invited were notified."), new ChatLink(Say("افتح الاجتماع", "Open the meeting"), $"/meetings/learning/{result.Id()}"))
            : ActionOutcome.Failed(result.Message, new ChatLink(Say("الاجتماعات", "Meetings"), "/meetings/learning"));
    }
}
