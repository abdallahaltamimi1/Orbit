using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Adapters;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Rendering.Pptx;
using Orbit.Web.Data;

internal static class TeacherStudioChecks
{
    public static async Task RunAsync(TestWorld world)
    {
        await world.ResetAiTablesAsync();
        Verify.Section("Teacher AI Studio: private drafts, source boundaries, editing and exports");
        var (lesson, otherLesson, sourceId) = await SeedAsync(world);
        using var enabled = TestWorld.BuildServices(true, customize: services =>
        {
            Replace<IAiQuotaPolicy>(services, new VerificationQuotaPolicy());
            Replace<IChatModelProvider>(services, new ScriptedChatProvider());
        });
        var feature = await Run(enabled, s => s.GetRequiredService<AiFeatureService>()
            .IsEnabledAsync(AiFeature.TeacherLessonStudio, default));
        Verify.That(!feature, "teacher AI starts switched off");
        // Arabic Create lessons: standard English section names written by the model are shown with the Arabic names; other headings stay.
        var named = TeacherStudioParser.LocalizeHeadings([new("Objectives", "Objectives", "x"), new("Introduction", "Introduction and Prior Knowledge", "x"),
            new("Concepts", "مفاهيم الدرس", "x"), new("Examples", "Worked problems", "x")], "Create", "ar");
        Verify.That(named[0].Heading == "الأهداف" && named[1].Heading == "التمهيد والتعلم القبلي" && named[2].Heading == "مفاهيم الدرس" &&
            named[3].Heading == "Worked problems" &&
            TeacherStudioParser.LocalizeHeadings([new("Objectives", "Objectives", "x")], "Create", "en")[0].Heading == "Objectives",
            "Arabic Create lessons show Arabic names for standard English headings; teacher wording and English lessons are unchanged");
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>()
            .SetAsync(world.PlatformAdmin, AiFeature.TeacherLessonStudio, true, default));
        using (var off = TestWorld.BuildServices(false))
            Verify.That(!await Run(off, s => s.GetRequiredService<AiFeatureService>()
                .IsEnabledAsync(AiFeature.TeacherLessonStudio, default)), "master switch still closes teacher AI");

        var input = new TeacherStudioInput { NodeId = lesson, Topic = "force mass acceleration",
            Language = "en", Workflow = "Create", Strategy = "recommend", Format = "pptx" };
        var closed = await Studio(world.Services, s => s.GenerateAsync(world.Teacher, input, default));
        Verify.That(closed.Status == "QuotaClosed", "production quota blocks teacher generation");
        var created = await Studio(enabled, s => s.GenerateAsync(world.Teacher, input, default));
        Verify.That(created.Status == "Ok" && created.Id.HasValue, $"school teacher generates a cited, structured lesson (status {created.Status})");
        if (created.Id is not { } id) return;
        var page = await Studio(enabled, s => s.GetAsync(world.Teacher, id, default));
        Verify.That(page is { SourcesReadable: true } && page.Sections.Count == 7 && page.Sources.Any(x => x.SourceId == sourceId),
            "seven sections and authorized source stamps persist");
        Verify.That(await Studio(enabled, s => s.GetAsync(world.OtherTeacher, id, default)) is null &&
            await Studio(enabled, s => s.GetAsync(new AiPrincipal(world.TeacherA.ToString(), AiRole.Teacher), id, default)) is null,
            "another teacher and a changed school context cannot open the draft");
        Verify.That(!(await Studio(enabled, s => s.ListAsync(new AiPrincipal(world.TeacherA.ToString(), AiRole.Teacher), default)))
            .Any(x => x.Id == id), "school-bound drafts disappear from the list when membership context is lost");
        var independent = await Studio(enabled, s => s.GenerateAsync(world.IndependentTeacherPrincipal, input, default));
        Verify.That(independent.Status == "Ok", "independent teacher can use approved national sources");
        var standalonePreparation = await Studio(enabled, s => s.GenerateAsync(world.IndependentTeacherPrincipal,
            new TeacherStudioInput { NodeId = lesson, Topic = input.Topic, Language = "ar",
                Workflow = "Prepare", Strategy = "cooperative", Format = "docx" }, default));
        var arabicPage = standalonePreparation.Id is { } arabicId
            ? await Studio(enabled, s => s.GetAsync(world.IndependentTeacherPrincipal, arabicId, default)) : null;
        Verify.That(standalonePreparation.Status == "Ok" && arabicPage?.Sections.Count == TeacherStudioParser.PrepareKeys.Length &&
            arabicPage.Draft.Strategy == "cooperative",
            $"independent teacher prepares a standalone Arabic lesson with a manual strategy (status {standalonePreparation.Status}, sections {arabicPage?.Sections.Count})");
        if (arabicPage is not null)
        {
            var arabicWord = enabled.GetRequiredService<TeacherStudioExport>().Word(arabicPage);
            using var document = WordprocessingDocument.Open(new MemoryStream(arabicWord), false);
            Verify.That(!new OpenXmlValidator().Validate(document).Any() &&
                document.MainDocumentPart!.Document!.Descendants<DocumentFormat.OpenXml.Wordprocessing.BiDi>().Any(),
                "Arabic Word output is valid and carries RTL paragraph direction");
        }
        var secondEdition = await Studio(enabled, s => s.GenerateAsync(world.Teacher,
            new TeacherStudioInput { NodeId = otherLesson, Topic = input.Topic, Language = input.Language,
                Workflow = input.Workflow, Strategy = input.Strategy, Format = input.Format }, default));
        Verify.That(secondEdition.Status != "Ok", "a different edition cannot borrow the first edition's source");

        var edit = page!.Sections.ToList();
        edit[0] = edit[0] with { Body = "Teacher-edited objective for force <script>alert(1)</script>." };
        var version = Convert.ToHexString(page.Draft.Version);
        Verify.That((await Studio(enabled, s => s.SaveAsync(world.Teacher, id, edit, version, default))).Status == "Ok",
            "teacher edits are saved with a version check");
        Verify.That((await Studio(enabled, s => s.SaveAsync(world.Teacher, id, edit, version, default))).Status == "InvalidOrBusy",
            "a stale edit cannot overwrite a newer draft");
        page = await Studio(enabled, s => s.GetAsync(world.Teacher, id, default));
        if (page is null) return;
        var regenerated = await Studio(enabled, s => s.RegenerateAsync(world.Teacher, id, "Concepts",
            Convert.ToHexString(page.Draft.Version), default));
        page = await Studio(enabled, s => s.GetAsync(world.Teacher, id, default));
        if (page is null) return;
        Verify.That(regenerated.Status == "Ok" && page.Sections[0].Body.Contains("Teacher-edited objective"),
            "regenerating one section preserves the teacher's other edits");
        var reordered = page.Sections.Reverse().ToList();
        Verify.That((await Studio(enabled, s => s.SaveAsync(world.Teacher, id, reordered,
            Convert.ToHexString(page.Draft.Version), default))).Status == "Ok", "section order is editable");
        page = await Studio(enabled, s => s.GetAsync(world.Teacher, id, default));
        if (page is null) return;
        var duplicate = await Studio(enabled, s => s.DuplicateAsync(world.Teacher, id, default));
        Verify.That(duplicate.Id.HasValue && duplicate.Id != id, "an owned draft can be duplicated privately");

        var exporter = enabled.GetRequiredService<TeacherStudioExport>();
        var word = exporter.Word(page);
        var slides = PptxDeckRenderer.Render(TeacherStudioDeckAdapter.Build(page, page.Draft.SubjectCode, page.Draft.GradeCode));
        using (var doc = WordprocessingDocument.Open(new MemoryStream(word), false))
            Verify.That(!new OpenXmlValidator().Validate(doc).Any() &&
                doc.MainDocumentPart!.Document!.InnerText.Contains("Teacher-edited objective"),
                "Word is valid Open XML and contains the final edit");
        using (var ppt = PresentationDocument.Open(new MemoryStream(slides), false))
            Verify.That(ppt.PresentationPart!.SlideMasterParts.All(x => x.SlideLayoutParts.Any() && x.SlideLayoutParts.All(y => y.SlideMasterPart == x)),
                "every slide layout links back to its master, or Microsoft PowerPoint refuses the file (the schema check does not see it)");
        using (var ppt = PresentationDocument.Open(new MemoryStream(slides), false))
            Verify.That(!new OpenXmlValidator().Validate(ppt).Any() &&
                ppt.PresentationPart!.SlideParts.Any(x => x.Slide!.InnerText.Contains("Teacher-edited objective")),
                "PowerPoint is valid Open XML and contains the final edit: " +
                string.Join("; ", new OpenXmlValidator().Validate(ppt).Take(3).Select(x => x.Description)));
        var longBody = "START_SENTINEL " + new string('x', 2100) + " END_SENTINEL";
        var longSections = page.Sections.ToList();
        longSections[0] = longSections[0] with { Body = longBody };
        using (var longPpt = PresentationDocument.Open(new MemoryStream(PptxDeckRenderer.Render(
            TeacherStudioDeckAdapter.Build(page with { Sections = longSections }, page.Draft.SubjectCode, page.Draft.GradeCode))), false))
            Verify.That(longPpt.PresentationPart!.SlideParts.Any(x => x.Slide!.InnerText.Contains("END_SENTINEL")) &&
                !new OpenXmlValidator().Validate(longPpt).Any(), "long final edits continue onto later slides without truncation");

        var preparation = await Studio(enabled, s => s.ContinueAsPreparationAsync(world.Teacher, id, default));
        var prepared = preparation.Id is { } preparationId
            ? await Studio(enabled, s => s.GetAsync(world.Teacher, preparationId, default)) : null;
        Verify.That(preparation.Status == "Ok" && prepared?.Sections.Count == TeacherStudioParser.PrepareKeys.Length,
            "Create Lesson continues into a separate editable Prepare Lesson draft");
        if (preparation.Id is { } planDraftId)
        {
            var plan = await Studio(enabled, s => s.SaveToPlannerAsync(world.Teacher, planDraftId, default));
            Verify.That(plan.Status == "Ok" && plan.Id.HasValue, "prepared content enters the existing manual planner as a private draft");
        }
        await Run(world.Services, s => s.GetRequiredService<AiSourceAdminService>()
            .RevokeAuthorizationAsync(world.PlatformAdmin, sourceId, "verification withdrawal", default));
        Verify.That((await Studio(enabled, s => s.GetAsync(world.Teacher, id, default)))?.SourcesReadable == false,
            "revocation immediately blocks stored content and exports");
        Verify.That((await Studio(enabled, s => s.RegenerateAsync(world.Teacher, id, "Concepts", "stale", default))).Status == "SourcesChanged",
            "revoked content cannot be regenerated");
    }

    internal static async Task<(Guid Lesson, Guid OtherLesson, string Source)> SeedAsync(TestWorld world)
    {
        async Task<Guid> Node(Guid? parent, string kind, string code) => Guid.Parse((await Run(world.Services,
            s => s.GetRequiredService<AiCurriculumService>().AddAsync(world.PlatformAdmin,
                new CurriculumNodeInput(parent, kind, code, code, code, 0), default))).Value!);
        var country = await Node(null, "Country", "JO");
        var curriculum = await Node(country, "Curriculum", "national");
        var edition = await Node(curriculum, "Edition", "2026");
        var subject = await Node(await Node(edition, "Grade", "9"), "Subject", "Physics");
        var lesson = await Node(await Node(subject, "Unit", "motion"), "Lesson", "force");
        var other = await Node(await Node(await Node(await Node(curriculum, "Edition", "2027"), "Grade", "9"), "Subject", "Physics"), "Unit", "motion");
        var otherLesson = await Node(other, "Lesson", "force");
        var text = "Newton's second law: force equals mass times acceleration. Force is measured in newtons. " +
                   "An activity can compare acceleration at different masses with the same applied force.";
        var upload = new UploadedFile("physics.txt", Encoding.UTF8.GetByteCount(text),
            new MemoryStream(Encoding.UTF8.GetBytes(text)));
        var created = await Run(world.Services, s => s.GetRequiredService<AiSourceAdminService>()
            .CreateAsync(world.Admin, new SourceInput("Approved physics", "Curriculum", subject, "en", null, null), upload, default));
        var jobs = await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>()
            .Set<AiIngestionJob>().AsNoTracking().ToListAsync());
        foreach (var job in jobs) await Run(world.Services, async s => { await s.GetRequiredService<AiIngestionRunner>().RunAsync(job.Id, default); return true; });
        await Run(world.Services, s => s.GetRequiredService<AiSourceAdminService>()
            .ApproveVersionAsync(world.Admin, created.Value!, 1, "permission on file", default));
        return (lesson, otherLesson, created.Value!);
    }

    internal static async Task<TResult> Studio<TResult>(IServiceProvider root, Func<TeacherStudioService, Task<TResult>> work) =>
        await Run(root, s => work(s.GetRequiredService<TeacherStudioService>()));
    internal static async Task<TResult> Run<TResult>(IServiceProvider root, Func<IServiceProvider, Task<TResult>> work)
    {
        await using var scope = root.CreateAsyncScope();
        return await work(scope.ServiceProvider);
    }
    internal static void Replace<T>(IServiceCollection services, T instance) where T : class
    {
        foreach (var prior in services.Where(x => x.ServiceType == typeof(T)).ToList()) services.Remove(prior);
        services.AddSingleton(instance);
    }
}
