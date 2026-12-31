using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Data;

/// <summary>Phase 5.2.3: the Admin AI Management services (access, switches, curriculum, sources, ingestion, monitoring, quotas).</summary>
internal static class AdminChecks
{
    private const string FirstText = "الدرس الأول: النظام الدولي للوحدات. الكميات الأساسية في النظام الدولي هي الطول ووحدته المتر والكتلة ووحدتها الكيلوغرام والزمن ووحدته الثانية.";
    private const string SecondText = "الدرس الثاني: القياس والأرقام المعنوية. الأرقام المعنوية هي الأرقام التي تنتج من عملية القياس وتشمل رقما مقدرا واحدا.";
    private const string ThirdText = "الدرس الثالث: أخطاء القياس. الخطأ العشوائي يحدث بسبب ظروف غير متحكم بها ويقل بتكرار القياس وأخذ المتوسط.";

    public static async Task RunAsync(TestWorld w)
    {
        await AccessAndFeaturesAsync(w);
        await CurriculumAsync(w);
        await SourceLifecycleAsync(w);
        await HostedAuthorizationAsync(w);
        await CurriculumIsolationAsync(w);
        await UploadRulesAndFailuresAsync(w);
        await WorkerRecoveryAsync(w);
        await WorkerWithAiDisabledAsync(w);
        await MonitoringAndQuotasAsync(w);
    }

    // ---- 1. who may administer, and the feature switches -------------------------------------------------------------

    private static async Task AccessAndFeaturesAsync(TestWorld w)
    {
        Verify.Section("Admin AI: only an ACTIVE admin passes the server-side check");
        await w.ResetAiTablesAsync();
        Verify.That(await Run<AiAdminAccess, bool>(w, a => a.IsActiveAdminAsync(w.PlatformAdmin, default)), "an active admin is accepted");
        Verify.That(!await Run<AiAdminAccess, bool>(w, a => a.IsActiveAdminAsync(w.SuspendedAdmin, default)), "a suspended admin is refused");
        Verify.That(!await Run<AiAdminAccess, bool>(w, a => a.IsActiveAdminAsync(w.StudentA, default)), "a student is refused");
        Verify.That(!await Run<AiAdminAccess, bool>(w, a => a.IsActiveAdminAsync(Guid.NewGuid(), default)), "an unknown user is refused");
        Verify.That(await Run<AiAdminAccess, Guid?>(w, a => a.GetActiveAdminIdAsync(TestWorld.SignedIn(w.PlatformAdmin, "Admin"), default)) == w.PlatformAdmin,
            "the admin id is read from the signed-in user");
        Verify.That(await Run<AiAdminAccess, Guid?>(w, a => a.GetActiveAdminIdAsync(new System.Security.Claims.ClaimsPrincipal(), default)) is null,
            "a visitor who is not signed in has no admin id");

        Verify.Section("Admin AI: feature switches start OFF and can only narrow the deployment's master switch");
        var start = await Run<AiFeatureService, IReadOnlyList<FeatureSwitchRow>>(w, s => s.ListAsync(default));
        Verify.That(start.Count == 4 && start.All(row => !row.IsEnabled && !row.IsEffectivelyOn), "all four features start switched off");
        await Run<AiFeatureService, AiAdminResult>(w, s => s.SetAsync(w.PlatformAdmin, AiFeature.Chatbot, true, default));
        Verify.That(await Run<AiFeatureService, bool>(w, s => s.IsEnabledAsync(AiFeature.Chatbot, default)), "a switched-on feature is available when the master switch is on");
        Verify.That(!await Run<AiFeatureService, bool>(w, s => s.IsEnabledAsync(AiFeature.StudentLearning, default)), "the other features stay off");
        using (var masterOff = TestWorld.BuildServices(aiEnabled: false))
        {
            await using var scope = masterOff.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<AiFeatureService>();
            Verify.That(!await service.IsEnabledAsync(AiFeature.Chatbot, default) &&
                        !(await service.ListAsync(default)).Single(r => r.Feature == AiFeature.Chatbot).IsEffectivelyOn,
                "with the master switch off, a stored 'on' still means unavailable");
        }
        Verify.That(await AuditCountAsync(w, "FeatureEnabled") == 1, "switching a feature on is audited");
    }

    // ---- 2. curriculum ------------------------------------------------------------------------------------------------

    private static async Task CurriculumAsync(TestWorld w)
    {
        Verify.Section("Admin AI: curriculum tree rules");
        await w.ResetAiTablesAsync();
        var country = Guid.Parse((await AddNode(w, null, "Country", "JO", "الأردن", "Jordan")).Value!);
        var curriculum = Guid.Parse((await AddNode(w, country, "Curriculum", "national", "الوطني", "National")).Value!);
        var edition = Guid.Parse((await AddNode(w, curriculum, "Edition", "2026", "٢٠٢٦", "2026")).Value!);
        var grade = Guid.Parse((await AddNode(w, edition, "Grade", "9", "الصف التاسع", "Grade 9")).Value!);
        var subject = Guid.Parse((await AddNode(w, grade, "Subject", "Physics", "الفيزياء", "Physics")).Value!);
        var unit = Guid.Parse((await AddNode(w, subject, "Unit", "unit-1", "الوحدة الأولى", "Unit 1")).Value!);
        await AddNode(w, unit, "Lesson", "lesson-1", "الدرس الأول", "Lesson 1");

        var rows = await Run<AiCurriculumService, IReadOnlyList<CurriculumRow>>(w, s => s.ListAsync(default));
        Verify.That(rows.Select(r => r.Depth).SequenceEqual([0, 1, 2, 3, 4, 5, 6]) && rows[6].PathEn == "Jordan › National › 2026 › Grade 9 › Physics › Unit 1 › Lesson 1",
            "the tree lists parents before children with their path");
        Verify.That((await AddNode(w, subject, "Subject", "Chem", "كيمياء", "Chemistry")).ErrorKey == "Error.Curriculum.Parent", "a subject cannot hang below a subject");
        Verify.That((await AddNode(w, grade, "Grade", "10", "عاشر", "Grade 10")).ErrorKey == "Error.Curriculum.Parent", "a grade must have an edition parent");
        Verify.That((await AddNode(w, null, "Subject", "Orphan", "ي", "Orphan")).ErrorKey == "Error.Curriculum.Parent", "a subject needs a parent");
        Verify.That((await AddNode(w, grade, "Subject", "Physics", "فيزياء", "Physics 2")).ErrorKey == "Error.Curriculum.DuplicateCode", "a code is unique below its parent");
        Verify.That((await AddNode(w, grade, "Subject", "bad code!", "ي", "Bad")).ErrorKey == "Error.Curriculum.Code", "codes must be simple ASCII");
        Verify.That((await AddNode(w, grade, "Subject", "Math", "", "Math")).ErrorKey == "Error.Curriculum.Names", "both names are required");
        Verify.That((await AddNode(w, grade, "Course", "x", "ي", "x")).ErrorKey == "Error.Curriculum.Kind", "an unknown kind is refused");

        Verify.That(await Run<AiCurriculumService, (string, string)?>(w, s => s.ResolveSubjectAsync(unit, default)) == ("9", "Physics"),
            "a unit resolves to its grade and subject codes (the engine's filter values)");
        Verify.That(await Run<AiCurriculumService, (string, string)?>(w, s => s.ResolveSubjectAsync(grade, default)) is null, "a grade alone is too broad to attach a book to");

        Verify.That((await Run<AiCurriculumService, AiAdminResult>(w, s => s.SetActiveAsync(w.PlatformAdmin, subject, false, default))).ErrorKey == "Error.Curriculum.HasActiveChildren",
            "a node with active children cannot be deactivated");
        var lesson = rows[6].Node.Id;
        await Run<AiCurriculumService, AiAdminResult>(w, s => s.SetActiveAsync(w.PlatformAdmin, lesson, false, default));
        await Run<AiCurriculumService, AiAdminResult>(w, s => s.SetActiveAsync(w.PlatformAdmin, unit, false, default));
        Verify.That(await Run<AiCurriculumService, (string, string)?>(w, s => s.ResolveSubjectAsync(unit, default)) is null, "an inactive node cannot be used for new sources");
        Verify.That((await Run<AiCurriculumService, AiAdminResult>(w, s => s.SetActiveAsync(w.PlatformAdmin, lesson, true, default))).ErrorKey == "Error.Curriculum.ParentInactive",
            "a node cannot be activated below an inactive parent");
        await Run<AiCurriculumService, AiAdminResult>(w, s => s.SetActiveAsync(w.PlatformAdmin, unit, true, default));
        Verify.That((await Run<AiCurriculumService, AiAdminResult>(w, s => s.UpdateAsync(w.PlatformAdmin, unit, "اسم جديد", "New name", 5, default))).Ok,
            "names and order can be edited (the code stays fixed)");
        Verify.That(await AuditCountAsync(w, "CurriculumAdded") == 7, "every added node is audited");
    }

    // ---- 3. the source lifecycle: upload, pending, approve, reject, revoke, retire ------------------------------------

    private static async Task SourceLifecycleAsync(TestWorld w)
    {
        Verify.Section("Admin AI: upload -> pending -> approve (the AI only sees approved versions)");
        await w.ResetAiTablesAsync();
        var node = await CreateSubjectNodeAsync(w);
        var create = await Run<AiSourceAdminService, AiAdminResult>(w, s => s.CreateAsync(w.PlatformAdmin,
            new SourceInput("Physics student book", "Curriculum", node, "ar", "NCCD", "2026"), Upload("book.txt", FirstText), default));
        var sourceId = create.Value!;
        Verify.That(create.Ok && (await JobsAsync(w)).Single() is { Status: "Queued" }, "creating a source queues one ingestion job");
        Verify.That(await StudentSeesAsync(w) == 0, "an unauthorized source is invisible to students");

        await RunNextJobAsync(w);
        var job = (await JobsAsync(w)).Single();
        var versions = await VersionsAsync(w, sourceId);
        Verify.That(job is { Status: "Succeeded", VersionNumber: 1 } && job.ChunkCount > 0 && job.FinishedAt is not null, "the job succeeds and records the chunk count");
        Verify.That(versions.Single() is { ApprovalStatus: "Pending", IsActive: false } v1 && v1.UploadedByUserId == w.PlatformAdmin, "the new version is pending and remembers who uploaded it");
        Verify.That(!File.Exists(Path.Combine(TestWorld.UploadFolder, job.Id.ToString("N") + ".upload")), "the uploaded file is deleted once the job ends");
        await using (var scope = w.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
            var original = await db.Set<AiOriginalDocument>().SingleAsync(x => x.SourceId == sourceId && x.VersionNumber == 1);
            await using var file = scope.ServiceProvider.GetRequiredService<AiUploadStorage>().OpenOriginal(original.Id);
            using var memory = new MemoryStream();
            await file.CopyToAsync(memory);
            Verify.That(original.ByteLength == memory.Length && original.Sha256 == Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(memory.ToArray()))
                && System.Text.Encoding.UTF8.GetString(memory.ToArray()) == FirstText,
                "the private original remains linked to its version with matching bytes and hash");
            Verify.That(File.Exists(Path.Combine(TestWorld.OriginalFolder, original.Id.ToString("N") + ".original")),
                "the original has a generated name outside wwwroot");
            var unsafeStorage = new AiUploadStorage(new TestEnvironment(), Options.Create(new AiIngestionOptions
            {
                OriginalDirectory = Path.Combine(new TestEnvironment().WebRootPath, "originals")
            }));
            var blocked = false;
            try { unsafeStorage.OpenOriginal(Guid.NewGuid()); }
            catch (InvalidOperationException) { blocked = true; }
            Verify.That(blocked, "a private originals path inside wwwroot is refused, even when webroot ends with a separator");
        }
        Verify.That(await StudentSeesAsync(w) == 0, "a pending version is still invisible");
        Verify.That((await Run<AiSourceAdminService, AiAdminResult>(w, s => s.RestoreAuthorizationAsync(w.PlatformAdmin, sourceId, "licence", default))).ErrorKey == "Error.Source.NotApproved",
            "restoration cannot make a never-approved source readable");

        Verify.That((await Approve(w, sourceId, 1, "  ")).ErrorKey == "Error.Source.LicenseNote", "approval needs a licence note");
        Verify.That((await Approve(w, sourceId, 9, "note")).ErrorKey == "Error.NotFound", "approving a version that does not exist is refused");
        Verify.That((await Approve(w, sourceId, 1, "MoE permission, letter 123")).Ok, "an admin can approve with a licence note");
        var source = await SourceAsync(w, sourceId);
        Verify.That(source is { Authorization: "Authorized", LicenseNote: "MoE permission, letter 123", Subject: "Physics", GradeLevel: "9" },
            "the source becomes Authorized and its filter values come from the curriculum node");
        Verify.That(await StudentSeesAsync(w) > 0, "after approval students can retrieve the text");
        Verify.That((await Approve(w, sourceId, 1, "again")).ErrorKey == "Error.Source.NotPending", "a version cannot be approved twice");

        Verify.Section("Admin AI: a NEW version needs fresh authorization");
        await UploadAndRunAsync(w, sourceId, "book-v2.txt", SecondText);
        Verify.That(await StudentTextAsync(w, "الأرقام المعنوية") == 0 && await StudentTextAsync(w, "النظام الدولي") > 0,
            "while version 2 is pending, students still get version 1");
        await Approve(w, sourceId, 2, "Second edition permission");
        var afterSecond = await VersionsAsync(w, sourceId);
        Verify.That(afterSecond.Count(v => v.IsActive) == 1 && afterSecond.Single(v => v.IsActive).Number == 2, "approving switches the single active version to 2");
        Verify.That(await StudentTextAsync(w, "الأرقام المعنوية") > 0 && await StudentTextAsync(w, "النظام الدولي") == 0, "now students get version 2 only");

        Verify.Section("Admin AI: reject, revoke, restore, edit, retire");
        await UploadAndRunAsync(w, sourceId, "book-v3.txt", ThirdText);
        Verify.That((await Reject(w, sourceId, 3, " ")).ErrorKey == "Error.Source.Reason", "rejecting needs a reason");
        Verify.That((await Reject(w, sourceId, 3, "Scan quality is poor")).Ok, "a pending version can be rejected");
        Verify.That((await VersionsAsync(w, sourceId)).Single(v => v.Number == 3) is { ApprovalStatus: "Rejected", ReviewNote: "Scan quality is poor", IsActive: false },
            "the rejection is kept with its reason");
        Verify.That((await Approve(w, sourceId, 3, "x")).ErrorKey == "Error.Source.NotPending", "a rejected version cannot be approved");

        Verify.That((await Run<AiSourceAdminService, AiAdminResult>(w, s => s.RevokeAuthorizationAsync(w.PlatformAdmin, sourceId, "", default))).ErrorKey == "Error.Source.Reason", "revoking needs a reason");
        await Run<AiSourceAdminService, AiAdminResult>(w, s => s.RevokeAuthorizationAsync(w.PlatformAdmin, sourceId, "Licence withdrawn", default));
        Verify.That(await StudentSeesAsync(w) == 0, "revoking authorization hides the source immediately");
        await Run<AiSourceAdminService, AiAdminResult>(w, s => s.RestoreAuthorizationAsync(w.PlatformAdmin, sourceId, "Licence renewed", default));
        Verify.That(await StudentSeesAsync(w) > 0, "restoring authorization (with a new licence note) serves the active version again");

        var edit = new SourceInput("Physics student book (2nd ed.)", "Curriculum", node, "ar", null, null);
        Verify.That((await Run<AiSourceAdminService, AiAdminResult>(w, s => s.UpdateAsync(w.PlatformAdmin, sourceId, edit, default))).Ok && (await SourceAsync(w, sourceId)).Title.EndsWith("(2nd ed.)"), "details can be edited");
        Verify.That((await Run<AiSourceAdminService, AiAdminResult>(w, s => s.UpdateAsync(w.PlatformAdmin, sourceId, edit with { Scope = "TeacherOnly" }, default))).ErrorKey == "Error.Source.ScopeFixed", "the scope cannot be changed after creation");
        Verify.That((await Run<AiSourceAdminService, AiAdminResult>(w, s => s.UpdateAsync(w.PlatformAdmin, sourceId, edit with { CurriculumNodeId = Guid.NewGuid() }, default))).ErrorKey == "Error.Source.Node", "an unknown curriculum node is refused");

        await Run<AiSourceAdminService, AiAdminResult>(w, s => s.RetireAsync(w.PlatformAdmin, sourceId, default));
        Verify.That(await StudentSeesAsync(w) == 0 && (await Run<AiSourceAdminService, IReadOnlyList<SourceListRow>>(w, s => s.ListAsync(default))).Count == 0, "a retired source disappears from users and from the list");

        Verify.Section("Admin AI: only global sources, and every change is audited");
        await using (var scope = w.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
            db.Add(new AiKnowledgeSource { Id = "school-doc", Title = "School doc", Subject = "Physics", GradeLevel = "9", Language = "ar", Scope = "School",
                OwnerSchoolId = w.SchoolA, Audience = Orbit.Ai.Knowledge.SourceAudience.Management, Authorization = "Unverified", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        Verify.That((await Run<AiSourceAdminService, AiAdminResult>(w, s => s.RetireAsync(w.PlatformAdmin, "school-doc", default))).ErrorKey == "Error.NotFound", "a school's source cannot be managed from the global admin pages");
        Verify.That((await Run<AiSourceAdminService, AiAdminResult>(w, s => s.CreateAsync(w.PlatformAdmin,
            new SourceInput("X", "School", node, "ar", null, null), Upload("x.txt", FirstText), default))).ErrorKey == "Error.Source.Scope", "only Curriculum and TeacherOnly can be created here");
        foreach (var action in new[] { "SourceCreated", "VersionUploaded", "VersionApproved", "VersionRejected", "AuthorizationRevoked", "AuthorizationRestored", "SourceEdited", "SourceRetired" })
            Verify.That(await AuditCountAsync(w, action) >= 1, $"audit row exists for {action}");
        await using (var scope = w.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
            (await db.Set<AiAdminAuditEntry>().FirstAsync()).Action = "Tampered";
            await Verify.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(), "audit history cannot be edited (append-only)");
        }
    }

    // ---- 4. upload validation and failures ----------------------------------------------------------------------------

    // ---- 3b. the same approval: may a textbook be sent to the hosted model ----

    private static async Task HostedAuthorizationAsync(TestWorld w)
    {
        Verify.Section("Admin AI: one approval decides also whether a textbook may be sent to NVIDIA");
        await w.ResetAiTablesAsync();
        var node = await CreateSubjectNodeAsync(w);
        async Task<string> Add(string scope, string text)
        {
            var id = (await Run<AiSourceAdminService, AiAdminResult>(w, s => s.CreateAsync(w.PlatformAdmin, new SourceInput("Book", scope, node, "ar", null, null), Upload("b.txt", text), default))).Value!;
            await RunNextJobAsync(w);
            return id;
        }
        string one = await Add("Curriculum", FirstText), two = await Add("Curriculum", SecondText), teacherOnly = await Add("TeacherOnly", ThirdText);
        async Task<string?> ApproveAs(string id, int version, string? basis, string note = "Letter 12") =>
            (await Run<AiSourceAdminService, AiAdminResult>(w, s => s.ApproveVersionAsync(w.PlatformAdmin, id, version, note, default, basis))).ErrorKey;
        async Task<TextbookApproval> State(string id) => (await ListSourcesAsync(w)).Single(x => x.Source.Id == id).Approval!;
        // What the engine itself may send: read the way a request does it, through the knowledge store.
        async Task<string> Sent()
        {
            await StudentSeesAsync(w);
            var list = w.Services.GetRequiredService<IOptions<AiOptions>>().Value.Providers.HostedApprovedSourceIds;
            return string.Join(" ", new[] { (one, "one"), (two, "two"), (teacherOnly, "teacher") }.Where(x => list.Contains(x.Item1)).Select(x => x.Item2));
        }
        Verify.That(await Sent() == "", "a textbook that waits for approval is not sent");
        Verify.That(await ApproveAs(one, 1, "") == "Error.Source.Basis" && await ApproveAs(one, 1, "Other") == "Error.Source.Basis" && await ApproveAs(one, 1, "Owned", " ") == "Error.Source.LicenseNote" && await Sent() == "",
            "a missing or unknown basis and a missing note stop the approval");
        Verify.That(await ApproveAs(one, 1, "Owned") is null && await Sent() == "one" && await StudentTextAsync(w, "النظام الدولي") > 0, "one approval opens the textbook for ORBIT and for NVIDIA, without a restart");
        Verify.That(await State(one) is { External: true, Basis: "Owned", At: not null }, "the page of the book shows the basis");
        Verify.That(await ApproveAs(two, 1, HostedTextbooks.OrbitOnly) is null && await Sent() == "one" && await State(two) is { External: false, Basis: HostedTextbooks.OrbitOnly }, "a permission for ORBIT only never opens the external model");
        Verify.That(await ApproveAs(teacherOnly, 1, "Owned") is null && await Sent() == "one" && await State(teacherOnly) is { External: false, Basis: null }, "teacher-only material is approved without a basis and never sent");
        await Run<AiSourceAdminService, AiAdminResult>(w, s => s.UpdateAsync(w.PlatformAdmin, teacherOnly, new SourceInput("Book", "Curriculum", node, "ar", null, null), default));
        Verify.That(await Sent() == "one", "changing its scope to a textbook later does not open it");

        Verify.That(await ApproveAs(two, 1, "WrittenPermission") is null && await Sent() == "one two" && await ApproveAs(one, 1, HostedTextbooks.OrbitOnly) is null && await Sent() == "two" && await StudentTextAsync(w, "النظام الدولي") > 0,
            "updating the approval opens and closes the sending, and the book stays in the knowledge base");
        await UploadAndRunAsync(w, two, "v2.txt", ThirdText);
        Verify.That(await Sent() == "two", "a version that waits for review changes nothing");
        await Approve(w, two, 2, "v2 [Owned]: New edition");
        Verify.That(await Sent() == "" && await State(two) is { External: false, Basis: null, At: not null }, "an approval without a basis, also an old one, stays inside ORBIT, and a note cannot imitate a basis");
        await ApproveAs(two, 2, "OpenLicence");
        Verify.That(await Sent() == "two" && await ApproveAs(two, 1, "Owned") == "Error.Source.NotPending", "the new version is approved by itself; an old version cannot be approved again");
        await Run<AiSourceAdminService, AiAdminResult>(w, s => s.RevokeAuthorizationAsync(w.PlatformAdmin, two, "Licence withdrawn", default));
        Verify.That(await Sent() == "", "withdrawing the licence stops the sending");
        await Run<AiSourceAdminService, AiAdminResult>(w, s => s.RestoreAuthorizationAsync(w.PlatformAdmin, two, "Licence renewed", default));
        Verify.That(await Sent() == "", "restoring it without a basis does not restore the sending");
        await ApproveAs(two, 2, "OpenLicence");
        Verify.That(await Sent() == "two", "approving it again does");
        await Run<AiSourceAdminService, AiAdminResult>(w, s => s.RetireAsync(w.PlatformAdmin, two, default));
        Verify.That(await Sent() == "", "a retired book is not sent");
        await using (var scope = w.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
            var now = DateTimeOffset.UtcNow;
            db.Add(new AiKnowledgeSource { Id = "school-file", Title = "School file", Subject = "Physics", GradeLevel = "9", Language = "ar", Scope = "School", OwnerSchoolId = w.SchoolA,
                Audience = Orbit.Ai.Knowledge.SourceAudience.Management, Authorization = "Unverified", CreatedAt = now, UpdatedAt = now });
            await db.SaveChangesAsync();
            db.Add(new AiSourceVersion { SourceId = "school-file", Number = 1, ContentHash = "x", IngestedAt = now, PageCount = 1 });
            await db.SaveChangesAsync();
        }
        var school = await Run<AiSourceAdminService, AiAdminResult>(w, s => s.ApproveVersionAsync(new AiPrincipal(w.SchoolAdminA.ToString(), AiRole.SchoolAdmin, w.SchoolA.ToString()), "school-file", 1, "Approved by the school", default, "Owned"));
        await StudentSeesAsync(w);
        Verify.That(school.Ok && w.Services.GetRequiredService<IOptions<AiOptions>>().Value.Providers.HostedApprovedSourceIds.Count == 0, "a school's own document is approved for the school and never sent, whatever the request says");
        using var configured = TestWorld.BuildServices(true, new Dictionary<string, string?> { ["Orbit:Ai:Providers:HostedApprovedSourceIds:0"] = one });
        await configured.GetRequiredService<IKnowledgeStore>().GetReadableChunksAsync(new RetrievalFilter(w.Student), false);
        Verify.That(configured.GetRequiredService<IOptions<AiOptions>>().Value.Providers.HostedApprovedSourceIds.Count == 0, "a list in the settings opens nothing");
    }

    private static async Task CurriculumIsolationAsync(TestWorld w)
    {
        Verify.Section("Admin AI: curriculum edition isolation during retrieval");
        await w.ResetAiTablesAsync();
        var firstSubject = await CreateSubjectNodeAsync(w);
        Guid curriculum;
        await using (var scope = w.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
            curriculum = await db.Set<AiCurriculumNode>().Where(x => x.Kind == "Curriculum").Select(x => x.Id).SingleAsync();
        }
        var secondEdition = Guid.Parse((await AddNode(w, curriculum, "Edition", "2027", "٢٠٢٧", "2027")).Value!);
        var secondGrade = Guid.Parse((await AddNode(w, secondEdition, "Grade", "9", "التاسع", "Grade 9")).Value!);
        var secondSubject = Guid.Parse((await AddNode(w, secondGrade, "Subject", "Physics", "الفيزياء", "Physics")).Value!);
        foreach (var (node, content) in new[] { (firstSubject, FirstText), (secondSubject, SecondText) })
        {
            var id = (await Run<AiSourceAdminService, AiAdminResult>(w, s => s.CreateAsync(w.PlatformAdmin,
                new SourceInput("Physics", "Curriculum", node, "ar", null, null), Upload("edition.txt", content), default))).Value!;
            await RunNextJobAsync(w);
            await Approve(w, id, 1, "Permission to publish");
        }
        var store = w.Services.GetRequiredService<IKnowledgeStore>();
        var firstEdition = (await SourceAsync(w, (await ListSourcesAsync(w)).Single(x => x.Source.CurriculumNodeId == firstSubject).Source.Id)).CurriculumEditionId;
        var first = await store.GetReadableChunksAsync(new RetrievalFilter(w.Student, "Physics", "9", CurriculumEditionId: firstEdition.ToString()), false);
        var second = await store.GetReadableChunksAsync(new RetrievalFilter(w.Student, "Physics", "9", CurriculumEditionId: secondEdition.ToString()), false);
        Verify.That(first.Count == 1 && first[0].Chunk.Text == FirstText && second.Count == 1 && second[0].Chunk.Text == SecondText,
            "equal grade and subject codes do not mix text from different editions");
    }

    // ---- 4. upload validation and failures ----------------------------------------------------------------------------

    private static async Task UploadRulesAndFailuresAsync(TestWorld w)
    {
        Verify.Section("Admin AI: upload validation and safe failures");
        await w.ResetAiTablesAsync();
        var node = await CreateSubjectNodeAsync(w);
        SourceInput Input(string title = "Book") => new(title, "Curriculum", node, "ar", null, null);
        Task<AiAdminResult> TryCreate(UploadedFile file) => Run<AiSourceAdminService, AiAdminResult>(w, s => s.CreateAsync(w.PlatformAdmin, Input(), file, default));

        Verify.That((await TryCreate(Upload("virus.exe", "MZ"))).ErrorKey == "Error.Upload.Type", "only .pdf and .txt are accepted");
        Verify.That((await TryCreate(new UploadedFile("empty.txt", 0, new MemoryStream()))).ErrorKey == "Error.Upload.Size", "an empty file is refused");
        Verify.That((await TryCreate(new UploadedFile("huge.txt", 26L * 1024 * 1024, new MemoryStream([1])))).ErrorKey == "Error.Upload.Size", "a file above the size limit is refused");
        Verify.That((await TryCreate(Upload("fake.pdf", "this is not a pdf"))).ErrorKey == "Error.Upload.NotPdf", "a .pdf that does not start with %PDF- is refused");
        Verify.That((await TryCreate(Upload("a.txt", FirstText) with { FileName = "../../etc/passwd.txt" })).Ok, "a path-like file name is harmless (only the job id names the stored file)");
        Verify.That((await JobsAsync(w)).Single().FileName == "passwd.txt", "only the bare file name is kept");
        await w.ResetAiTablesAsync();
        node = await CreateSubjectNodeAsync(w);

        // A file that passes the first-bytes check but is not a readable PDF: the job must fail with a SAFE message.
        var broken = await Run<AiSourceAdminService, AiAdminResult>(w, s => s.CreateAsync(w.PlatformAdmin, Input("Broken"), Upload("broken.pdf", "%PDF-1.4 garbage garbage"), default));
        await RunNextJobAsync(w);
        var failed = (await JobsAsync(w)).Single();
        Verify.That(broken.Ok && failed.Status == "Failed" && !string.IsNullOrWhiteSpace(failed.ErrorMessage) && failed.FinishedAt is not null, "an unreadable PDF ends as a Failed job with a message");
        Verify.That(!failed.ErrorMessage!.Contains('\\') && !failed.ErrorMessage.Contains("   at "), "the failure message contains no path or stack trace");
        Verify.That((await VersionsAsync(w, broken.Value!)).Count == 0 && !File.Exists(Path.Combine(TestWorld.UploadFolder, failed.Id.ToString("N") + ".upload")),
            "a failed job stores no version and leaves no file behind");

        // A REAL (tiny) PDF goes through the same job path: this exercises the PDF reader, not just plain text.
        await w.ResetAiTablesAsync();
        node = await CreateSubjectNodeAsync(w);
        var pdfSource = await Run<AiSourceAdminService, AiAdminResult>(w, s => s.CreateAsync(w.PlatformAdmin, Input("Tiny PDF"), TinyPdf(), default));
        await RunNextJobAsync(w);
        var pdfJob = (await JobsAsync(w)).Single();
        Verify.That(pdfJob is { Status: "Succeeded", ChunkCount: > 0 } && (await VersionsAsync(w, pdfSource.Value!)).Single().ApprovalStatus == "Pending",
            $"a real PDF is read and stored as a pending version (job: {pdfJob.Status} {pdfJob.ErrorMessage} chunks={pdfJob.ChunkCount})");

        // Re-uploading identical text after approval creates no new version.
        await w.ResetAiTablesAsync();
        node = await CreateSubjectNodeAsync(w);
        await w.ResetAiTablesAsync();
        node = await CreateSubjectNodeAsync(w);
        var sourceId = (await Run<AiSourceAdminService, AiAdminResult>(w, s => s.CreateAsync(w.PlatformAdmin, Input(), Upload("a.txt", FirstText), default))).Value!;
        await RunNextJobAsync(w);
        await Approve(w, sourceId, 1, "permission");
        await UploadAndRunAsync(w, sourceId, "same.txt", FirstText);
        Verify.That((await VersionsAsync(w, sourceId)).Count == 1 && (await JobsAsync(w)).First().Warnings!.Contains("identical"), "identical content is reported and not stored again");

        // The requester must STILL be an active admin when the job runs.
        var jobId = Guid.NewGuid();
        await w.Services.GetRequiredService<AiUploadStorage>().SaveAsync(jobId, new MemoryStream(Encoding.UTF8.GetBytes(SecondText)), default);
        await using (var scope = w.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
            db.Add(new AiIngestionJob { Id = jobId, SourceId = sourceId, FileName = "late.txt", FileSizeBytes = 10, Status = "Queued", RequestedByUserId = w.SuspendedAdmin, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<AiIngestionRunner>().RunAsync(jobId, default);
        }
        Verify.That((await JobsAsync(w)).Single(j => j.Id == jobId) is { Status: "Failed", ErrorMessage: "Error.Ingestion.NotAdmin" }, "a job whose requester lost admin rights is not run");

        // Capacity: with at most one open job, the second upload is refused.
        await w.ResetAiTablesAsync();
        using var small = TestWorld.BuildServices(aiEnabled: true, new() { ["Orbit:Ai:Ingestion:MaxOpenJobs"] = "1" });
        node = await CreateSubjectNodeAsync(w);
        await using var busyScope = small.CreateAsyncScope();
        var busyService = busyScope.ServiceProvider.GetRequiredService<AiSourceAdminService>();
        var first = await busyService.CreateAsync(w.PlatformAdmin, Input("One"), Upload("one.txt", FirstText), default);
        var second = await busyService.CreateAsync(w.PlatformAdmin, Input("Two"), Upload("two.txt", SecondText), default);
        Verify.That(first.Ok && second.ErrorKey == "Error.Upload.Busy", "too many open jobs: the next upload is refused");
        Verify.That((await ListSourcesAsync(w)).Count == 1, "the refused upload created no source");
    }

    // ---- 5. the background worker repairs the job table on start -------------------------------------------------------

    private static async Task WorkerRecoveryAsync(TestWorld w)
    {
        Verify.Section("Admin AI: the worker recovers jobs after a restart");
        await w.ResetAiTablesAsync();
        var node = await CreateSubjectNodeAsync(w);
        var sourceId = (await Run<AiSourceAdminService, AiAdminResult>(w, s => s.CreateAsync(w.PlatformAdmin,
            new SourceInput("Recovery book", "Curriculum", node, "ar", null, null), Upload("r.txt", FirstText), default))).Value!;

        // Simulate a crash: one job was Running, one Queued with its file, one Queued whose file is gone.
        var queuedWithFile = (await JobsAsync(w)).Single().Id;   // created above, file present, status Queued
        var running = Guid.NewGuid();
        var queuedWithoutFile = Guid.NewGuid();
        await using (var scope = w.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
            foreach (var (id, status) in new[] { (running, "Running"), (queuedWithoutFile, "Queued") })
                db.Add(new AiIngestionJob { Id = id, SourceId = sourceId, FileName = "x.txt", FileSizeBytes = 1, Status = status, RequestedByUserId = w.PlatformAdmin, CreatedAt = DateTimeOffset.UtcNow.AddMinutes(1) });
            await db.SaveChangesAsync();
        }

        var worker = ActivatorUtilities.CreateInstance<AiIngestionWorker>(w.Services);
        await worker.StartAsync(default);
        for (var wait = 0; wait < 100; wait++)
        {
            var jobs = await JobsAsync(w);
            if (jobs.All(j => j.Status is "Succeeded" or "Failed")) break;
            await Task.Delay(200);
        }
        await worker.StopAsync(default);
        var final = await JobsAsync(w);
        Verify.That(final.Single(j => j.Id == running) is { Status: "Failed", ErrorMessage: "Error.Ingestion.Interrupted" }, "a job that was Running during a crash is marked Failed (interrupted)");
        Verify.That(final.Single(j => j.Id == queuedWithoutFile) is { Status: "Failed", ErrorMessage: "Error.Ingestion.FileMissing" }, "a queued job whose file is gone is marked Failed");
        Verify.That(final.Single(j => j.Id == queuedWithFile).Status == "Succeeded", "a queued job with its file is picked up and completed by the worker");
    }

    // ---- 5b. the worker with AI switched off: maintenance only, no model call, no job lost ---------------------------------

    /// <summary>A model that fails the check if it is ever called: it counts every chat, stream or embedding call.</summary>
    private sealed class CountingModel : IChatModelProvider, IEmbeddingProvider
    {
        public int Calls;
        public string Name => "counting";
        public bool IsLocal => true;
        public string DefaultModel => "counting-embed";
        public Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken cancellationToken = default) { Calls++; throw new InvalidOperationException("the chat model must not be called while AI is off"); }
        public IAsyncEnumerable<string> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default) { Calls++; throw new InvalidOperationException("the chat model must not be called while AI is off"); }
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default) => Task.FromResult(new ProviderHealth(true, "0", [], null));
        public Task<EmbeddingResult> EmbedAsync(IReadOnlyList<string> inputs, string? model = null, CancellationToken cancellationToken = default) { Calls++; throw new InvalidOperationException("the embedding model must not be called while AI is off"); }
    }

    private static async Task WorkerWithAiDisabledAsync(TestWorld w)
    {
        Verify.Section("Admin AI: with AI switched off the worker only repairs the job table - no model call, no job lost");
        await w.ResetAiTablesAsync();
        var node = await CreateSubjectNodeAsync(w);
        var sourceId = (await Run<AiSourceAdminService, AiAdminResult>(w, s => s.CreateAsync(w.PlatformAdmin,
            new SourceInput("Gate book", "Curriculum", node, "ar", null, null), Upload("gate.txt", FirstText), default))).Value!;
        var queuedWithFile = (await JobsAsync(w)).Single().Id;   // created by the upload above: file stored, status Queued
        var running = Guid.NewGuid();
        var queuedWithoutFile = Guid.NewGuid();
        await using (var scope = w.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
            foreach (var (id, status) in new[] { (running, "Running"), (queuedWithoutFile, "Queued") })
                db.Add(new AiIngestionJob { Id = id, SourceId = sourceId, FileName = "x.txt", FileSizeBytes = 1, Status = status, RequestedByUserId = w.PlatformAdmin, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        // 1) A worker started while AI is OFF, with a model that records every call.
        var model = new CountingModel();
        using (var closed = TestWorld.BuildServices(aiEnabled: false, customize: services =>
        {
            services.AddSingleton<IChatModelProvider>(model);
            services.AddSingleton<IEmbeddingProvider>(model);
        }))
        {
            Verify.That(!closed.GetRequiredService<AiFeatureGate>().IsEnabled, "the second container really has AI switched off");
            var worker = ActivatorUtilities.CreateInstance<AiIngestionWorker>(closed);
            await worker.StartAsync(default);
            for (var wait = 0; wait < 50; wait++)
            {
                var jobs = await JobsAsync(w);
                if (jobs.Single(j => j.Id == running).Status != "Running" && jobs.Single(j => j.Id == queuedWithoutFile).Status != "Queued") break;
                await Task.Delay(100);
            }
            await Task.Delay(500);   // give a wrongly started job every chance to begin
            await worker.StopAsync(default);

            var final = await JobsAsync(w);
            Verify.That(model.Calls == 0, "AI off: no chat or embedding model call was made");
            Verify.That(final.Single(j => j.Id == queuedWithFile).Status == "Queued", "AI off: a waiting job stays Queued (not started, not failed, not lost)");
            Verify.That(await UploadExistsAsync(w, queuedWithFile), "AI off: the waiting job keeps its uploaded file");
            Verify.That(final.Single(j => j.Id == running) is { Status: "Failed", ErrorMessage: "Error.Ingestion.Interrupted" }, "AI off: maintenance still repairs a job that was Running during a crash");
            Verify.That(final.Single(j => j.Id == queuedWithoutFile) is { Status: "Failed", ErrorMessage: "Error.Ingestion.FileMissing" }, "AI off: maintenance still fails a queued job whose file is gone");

            // 2) Even a direct call to the runner (defence in depth) starts nothing while AI is off.
            await using (var scope = closed.CreateAsyncScope())
                await scope.ServiceProvider.GetRequiredService<AiIngestionRunner>().RunAsync(queuedWithFile, default);
            Verify.That(model.Calls == 0 && (await JobsAsync(w)).Single(j => j.Id == queuedWithFile).Status == "Queued",
                "AI off: the runner itself refuses to start a job (still Queued, still no model call)");
        }

        // 3) AI switched back ON (a worker with the normal container): the same job is picked up and completed.
        var open = ActivatorUtilities.CreateInstance<AiIngestionWorker>(w.Services);
        await open.StartAsync(default);
        for (var wait = 0; wait < 100 && (await JobsAsync(w)).Single(j => j.Id == queuedWithFile).Status is "Queued" or "Running"; wait++) await Task.Delay(200);
        await open.StopAsync(default);
        Verify.That((await JobsAsync(w)).Single(j => j.Id == queuedWithFile).Status == "Succeeded", "AI back on: the job that waited while AI was off is processed and completes");
    }

    private static async Task<bool> UploadExistsAsync(TestWorld w, Guid jobId)
    {
        await using var scope = w.Services.CreateAsyncScope();
        return scope.ServiceProvider.GetRequiredService<AiUploadStorage>().Exists(jobId);
    }

    // ---- 6. health, usage, quotas -------------------------------------------------------------------------------------

    private static async Task MonitoringAndQuotasAsync(TestWorld w)
    {
        Verify.Section("Admin AI: health and configuration view");
        var options = new AiOptions();
        options.Ollama.BaseUrl = "http://someone:secret@ai-host:11434/private/path";
        options.Ollama.ChatModel = "gemma3:4b";
        options.Ollama.EmbeddingModel = "bge-m3";
        HealthFake healthy = new(new ProviderHealth(true, "0.9", ["gemma3:4b", "bge-m3:latest"], null));
        HealthFake partial = new(new ProviderHealth(true, "0.9", ["other:1b"], null));
        HealthFake down = new(new ProviderHealth(false, null, [], "connection refused"));
        AiHealthService Health(IChatModelProvider chat) => new(chat, Options.Create(options), Options.Create(new AiFeatureOptions { Enabled = true }), Options.Create(new AiIngestionOptions()));

        var ok = await Health(healthy).CheckAsync(default);
        Verify.That(ok is { Reachable: true, ChatModelInstalled: true, EmbeddingModelInstalled: true, InstalledModelCount: 2 }, "an installed chat and embedding model are both recognised (a bare name matches :latest)");
        var missing = await Health(partial).CheckAsync(default);
        Verify.That(missing is { Reachable: true, ChatModelInstalled: false, EmbeddingModelInstalled: false }, "missing models are reported");
        Verify.That((await Health(down).CheckAsync(default)) is { Reachable: false, Error: "connection refused" }, "an unreachable service is reported with its short error");
        var view = Health(healthy).Describe();
        Verify.That(view.Endpoint == "http://ai-host:11434" && !view.Endpoint.Contains("secret") && !view.Endpoint.Contains("private"),
            "the endpoint is shown without user name, password or path");

        Verify.Section("Admin AI: usage summary");
        await w.ResetAiTablesAsync();
        await using (var scope = w.Services.CreateAsyncScope())
        {
            var log = scope.ServiceProvider.GetRequiredService<IAiUsageLog>();
            var student = w.Student;
            await log.RecordAsync(new AiUsageEntry(student.UserId, student.SchoolId, AiRole.Student, EducationalTask.Hint, AnswerStatus.Grounded, "m", TimeSpan.FromMilliseconds(100), 2, DateTimeOffset.UtcNow));
            await log.RecordAsync(new AiUsageEntry(student.UserId, student.SchoolId, AiRole.Student, EducationalTask.Hint, AnswerStatus.Timeout, "m", TimeSpan.FromMilliseconds(300), 0, DateTimeOffset.UtcNow));
            await log.RecordAsync(new AiUsageEntry(w.Teacher.UserId, w.Teacher.SchoolId, AiRole.Teacher, EducationalTask.TeacherLessonPlan, AnswerStatus.Grounded, "m", TimeSpan.FromMilliseconds(200), 3, DateTimeOffset.UtcNow));
        }
        var summary = await Run<AiUsageReportService, AiUsageSummary>(w, s => s.SummaryAsync(30, default));
        Verify.That(summary is { Total: 3, Failures: 1, AverageMilliseconds: 200 }, "totals, failures and the average latency are counted");
        Verify.That(summary.ByRole.Single(r => r.Name == "Student").Count == 2 && summary.ByStatus.Single(r => r.Name == "Grounded").Count == 2 && summary.ByDay.Single().Count == 3,
            "the summary groups by role, status and day");
        Verify.That((await Run<AiUsageReportService, AiUsageSummary>(w, s => s.SummaryAsync(0, default))).Total == 0, "a window that excludes everything shows nothing");

        Verify.Section("Admin AI: quota rules (stored, safe default = no access)");
        await w.ResetAiTablesAsync();
        Task<AiAdminResult> Save(QuotaInput input) => Run<AiQuotaService, AiAdminResult>(w, s => s.SaveAsync(w.PlatformAdmin, input, default));
        Verify.That((await Run<AiQuotaService, List<AiQuotaRule>>(w, s => s.ListAsync(default))).Count == 0, "no rule exists by default (and no rule means no access)");
        var rule = new QuotaInput(null, "Student", "Free", "StudentLearning", "Day", 25);
        Verify.That((await Save(rule)).Ok, "a rule can be created with the admin's own number");
        Verify.That((await Save(rule)).ErrorKey == "Error.Quota.Duplicate", "the same role/plan/feature/period cannot be defined twice");
        Verify.That((await Save(rule with { Role = "Hacker" })).ErrorKey == "Error.Quota.Values", "an unknown role is refused");
        Verify.That((await Save(rule with { Feature = "Everything", Plan = "Pro" })).ErrorKey == "Error.Quota.Values", "an unknown feature is refused");
        Verify.That((await Save(rule with { Plan = "Pro", MaxRequests = -1 })).ErrorKey == "Error.Quota.Limit", "a negative limit is refused");
        Verify.That((await Save(rule with { Plan = "Pro", MaxRequests = 2_000_000 })).ErrorKey == "Error.Quota.Limit", "an absurd limit is refused");
        var stored = (await Run<AiQuotaService, List<AiQuotaRule>>(w, s => s.ListAsync(default))).Single();
        Verify.That((await Save(new QuotaInput(stored.Id, "Student", "Free", "StudentLearning", "Day", 40))).Ok &&
                    (await Run<AiQuotaService, List<AiQuotaRule>>(w, s => s.ListAsync(default))).Single().MaxRequests == 40, "only the number of an existing rule changes");
        Verify.That((await Save(new QuotaInput(stored.Id, "Teacher", "Free", "StudentLearning", "Day", 40))).ErrorKey == "Error.Quota.Values", "the identity of a rule cannot be edited");
        await Run<AiQuotaService, AiAdminResult>(w, s => s.DeleteAsync(w.PlatformAdmin, stored.Id, default));
        Verify.That((await Run<AiQuotaService, List<AiQuotaRule>>(w, s => s.ListAsync(default))).Count == 0 && await AuditCountAsync(w, "QuotaDeleted") == 1, "a rule can be deleted and the deletion is audited");
        Verify.That(!await w.Services.GetRequiredService<IAiQuotaPolicy>().TryConsumeAsync(w.Student, EducationalTask.AnswerQuestion),
            "the live quota policy still refuses everything (enforcement arrives in Step 5.2.8)");
    }

    // ---- helpers ------------------------------------------------------------------------------------------------------

    /// <summary>Runs one call in its own request-like scope, so each call sees the database fresh (no cached entities).</summary>
    private static async Task<TResult> Run<TService, TResult>(TestWorld w, Func<TService, Task<TResult>> call) where TService : notnull
    {
        await using var scope = w.Services.CreateAsyncScope();
        return await call(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private static UploadedFile Upload(string name, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return new UploadedFile(name, bytes.Length, new MemoryStream(bytes));
    }

    /// <summary>A minimal valid PDF with one page of English text (no xref table: the reader rebuilds it).</summary>
    private static UploadedFile TinyPdf()
    {
        const string text = "The international system of units uses the metre, the kilogram and the second as base units for length, mass and time.";
        var stream = $"BT /F1 12 Tf 72 700 Td ({text}) Tj ET";
        string[] objects =
        [
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>",
            $"<</Length {stream.Length}>>\nstream\n{stream}\nendstream",
            "<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>"
        ];
        // A correct cross-reference table (the byte position of every object) makes this a fully valid PDF file.
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xrefStart = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<</Root 1 0 R/Size {objects.Length + 1}>>\nstartxref\n{xrefStart}\n%%EOF\n");
        var bytes = Encoding.ASCII.GetBytes(pdf.ToString());
        return new UploadedFile("tiny.pdf", bytes.Length, new MemoryStream(bytes));
    }

    private static Task<AiAdminResult> AddNode(TestWorld w, Guid? parent, string kind, string code, string ar, string en) =>
        Run<AiCurriculumService, AiAdminResult>(w, s => s.AddAsync(w.PlatformAdmin, new CurriculumNodeInput(parent, kind, code, ar, en, 0), default));

    private static async Task<Guid> CreateSubjectNodeAsync(TestWorld w)
    {
        var country = Guid.Parse((await AddNode(w, null, "Country", "JO", "الأردن", "Jordan")).Value!);
        var curriculum = Guid.Parse((await AddNode(w, country, "Curriculum", "national", "الوطني", "National")).Value!);
        var edition = Guid.Parse((await AddNode(w, curriculum, "Edition", "2026", "٢٠٢٦", "2026")).Value!);
        var grade = Guid.Parse((await AddNode(w, edition, "Grade", "9", "التاسع", "Grade 9")).Value!);
        return Guid.Parse((await AddNode(w, grade, "Subject", "Physics", "الفيزياء", "Physics")).Value!);
    }

    private static Task<AiAdminResult> Approve(TestWorld w, string sourceId, int version, string note) =>
        Run<AiSourceAdminService, AiAdminResult>(w, s => s.ApproveVersionAsync(w.PlatformAdmin, sourceId, version, note, default));

    private static Task<AiAdminResult> Reject(TestWorld w, string sourceId, int version, string reason) =>
        Run<AiSourceAdminService, AiAdminResult>(w, s => s.RejectVersionAsync(w.PlatformAdmin, sourceId, version, reason, default));

    private static async Task UploadAndRunAsync(TestWorld w, string sourceId, string fileName, string text)
    {
        await Run<AiSourceAdminService, AiAdminResult>(w, s => s.AddVersionAsync(w.PlatformAdmin, sourceId, Upload(fileName, text), default));
        await RunNextJobAsync(w);
    }

    /// <summary>Runs the oldest queued job by hand (the same code the background worker runs).</summary>
    private static async Task RunNextJobAsync(TestWorld w)
    {
        var next = (await JobsAsync(w)).Where(j => j.Status == "Queued").OrderBy(j => j.CreatedAt).First();
        await Run<AiIngestionRunner, bool>(w, async runner => { await runner.RunAsync(next.Id, default); return true; });
    }

    private static async Task<List<AiIngestionJob>> JobsAsync(TestWorld w)
    {
        await using var scope = w.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>().Set<AiIngestionJob>().AsNoTracking().OrderByDescending(j => j.CreatedAt).ToListAsync();
    }

    private static async Task<List<AiSourceVersion>> VersionsAsync(TestWorld w, string sourceId)
    {
        await using var scope = w.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>().Set<AiSourceVersion>().AsNoTracking()
            .Where(v => v.SourceId == sourceId).OrderBy(v => v.Number).ToListAsync();
    }

    private static async Task<AiKnowledgeSource> SourceAsync(TestWorld w, string sourceId)
    {
        await using var scope = w.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>().Set<AiKnowledgeSource>().AsNoTracking().SingleAsync(s => s.Id == sourceId);
    }

    private static Task<IReadOnlyList<SourceListRow>> ListSourcesAsync(TestWorld w) => Run<AiSourceAdminService, IReadOnlyList<SourceListRow>>(w, s => s.ListAsync(default));

    private static async Task<int> AuditCountAsync(TestWorld w, string action)
    {
        await using var scope = w.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>().Set<AiAdminAuditEntry>().CountAsync(a => a.Action == action);
    }

    /// <summary>How many chunks a student of school A can read right now (what the AI could use).</summary>
    private static async Task<int> StudentSeesAsync(TestWorld w) =>
        (await w.Services.GetRequiredService<IKnowledgeStore>().GetReadableChunksAsync(new RetrievalFilter(w.Student), false)).Count;

    private static async Task<int> StudentTextAsync(TestWorld w, string word) =>
        (await w.Services.GetRequiredService<IKnowledgeStore>().GetReadableChunksAsync(new RetrievalFilter(w.Student), false)).Count(c => c.Chunk.Text.Contains(word));

    private sealed class HealthFake(ProviderHealth health) : IChatModelProvider
    {
        public string Name => "fake";
        public bool IsLocal => true;
        public Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public IAsyncEnumerable<string> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default) => Task.FromResult(health);
    }
}
