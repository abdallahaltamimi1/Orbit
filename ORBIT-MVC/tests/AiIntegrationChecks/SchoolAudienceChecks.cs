using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Areas.School.Controllers;
using Orbit.Web.Data;

/// <summary>
/// Audience-based knowledge access: WHO in the school may use a source is the manager's explicit choice (management, teachers,
/// students), separate from what the document IS (its classification). These checks run the real services and the real database.
/// </summary>
internal static partial class SchoolChecks
{
    private const string AudienceText = "مذكرة الحضور المدرسي: يبدأ الدوام الساعة الثامنة صباحا وينتهي الساعة الثانية ظهرا من الأحد إلى الخميس.";

    private static async Task AudienceAsync(TestWorld w)
    {
        Verify.Section("Audience: defaults, validation and who may change it");
        await w.ResetAiTablesAsync();
        var tree = await BuildCurriculumAsync(w);
        var manager = w.SchoolManager;
        const SourceAudience staff = SourceAudience.Management | SourceAudience.Teachers;

        async Task<AiKnowledgeSource> Row(string id)
        {
            await using var scope = w.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>().Set<AiKnowledgeSource>().AsNoTracking().SingleAsync(x => x.Id == id);
        }

        // Defaults: the classification only suggests a starting audience; nothing more.
        // A school may only have a few unfinished uploads at a time, so each upload is processed before the next one starts.
        async Task<string> Make(string title, string kind, Guid? node) { var id = await CreateAsync(w, manager, title, kind, node, AudienceText); await RunAllJobsAsync(w); return id; }
        var policy = await Make("Hours policy", "Policy", null);
        var instruction = await Make("Duty guide", "Instruction", null);
        var material = await Make("Physics notes", "EducationalMaterial", tree.Unit1);
        var resource = await Make("Scheme of work", "CurriculumResource", tree.Subject1);
        Verify.That((await Row(policy)).Audience == staff && (await Row(instruction)).Audience == staff,
            "new policies and instructions default to school management and teachers");
        Verify.That((await Row(material)).Audience == SourceAudienceDefaults.All && (await Row(resource)).Audience == SourceAudienceDefaults.All,
            "new curriculum resources and educational materials default to management, teachers and students");

        // The manager may choose differently at creation: a policy for students too, learning material for teachers only.
        var openPolicy = await Run<AiSourceAdminService, AiAdminResult>(w, s => s.CreateAsync(manager,
            new SourceInput("Open policy", "School", null, "ar", null, null, "Policy", SourceAudience.Teachers | SourceAudience.Students), Upload("open.txt", AudienceText), default));
        var teacherNotes = await Run<AiSourceAdminService, AiAdminResult>(w, s => s.CreateAsync(manager,
            new SourceInput("Teacher notes", "School", tree.Unit1, "ar", null, null, "EducationalMaterial", SourceAudience.Teachers), Upload("tn.txt", AudienceText), default));
        await RunAllJobsAsync(w);
        Verify.That((await Row(openPolicy.Value!)) is { SchoolKind: "Policy", Audience: SourceAudience.Teachers | SourceAudience.Students } &&
                    (await Row(teacherNotes.Value!)) is { SchoolKind: "EducationalMaterial", Audience: SourceAudience.Teachers },
            "the chosen audience is stored, and the classification stays what it was (they are separate)");

        // Validation: at least one audience, only the three known ones.
        foreach (var bad in new[] { SourceAudience.None, (SourceAudience)8, (SourceAudience)15 })
            Verify.That((await Run<AiSourceAdminService, AiAdminResult>(w, s => s.CreateAsync(manager,
                new SourceInput("Bad", "School", null, "ar", null, null, "Policy", bad), Upload("b.txt", AudienceText), default))).ErrorKey == "Error.Source.Audience",
                $"creating a source with audience value {(int)bad} is refused");
        Verify.That((await Run<AiSourceAdminService, AiAdminResult>(w, s => s.ChangeAudienceAsync(manager, policy, SourceAudience.None, default))).ErrorKey == "Error.Source.Audience" &&
                    (await Run<AiSourceAdminService, AiAdminResult>(w, s => s.ChangeAudienceAsync(manager, policy, (SourceAudience)9, default))).ErrorKey == "Error.Source.Audience" &&
                    (await Row(policy)).Audience == staff, "changing to no audience or an unknown bit is refused and leaves the source as it was");
        Verify.That(!SourceAudienceDefaults.TryParse(null, out _) && !SourceAudienceDefaults.TryParse([], out _) && !SourceAudienceDefaults.TryParse(["Everyone"], out _) &&
                    !SourceAudienceDefaults.TryParse(["7"], out _) && !SourceAudienceDefaults.TryParse(["teachers"], out _) &&
                    SourceAudienceDefaults.TryParse(["Teachers", "Students", "Teachers"], out var parsed) && parsed == (SourceAudience.Teachers | SourceAudience.Students),
            "form values: no value, unknown names, numbers and wrong case are refused; exact names are combined");
        Verify.That((await Run<AiSourceAdminService, AiAdminResult>(w, s => s.CreateAsync(w.PlatformAdmin,
            new SourceInput("Global", "Curriculum", tree.Subject1, "ar", null, null, null, SourceAudience.Students), Upload("g.txt", AudienceText), default))).ErrorKey == "Error.Source.Audience",
            "a national source cannot be given an audience (its scope decides)");

        // Who may change it: only the school's own manager.
        Verify.That(Denied(await Run<AiSourceAdminService, AiAdminResult>(w, s => s.ChangeAudienceAsync(w.OtherSchoolManager, policy, SourceAudienceDefaults.All, default))),
            "another school's manager cannot change the audience");
        Verify.That(Denied(await Run<AiSourceAdminService, AiAdminResult>(w, s => s.ChangeAudienceAsync(w.Teacher, policy, SourceAudienceDefaults.All, default))) &&
                    Denied(await Run<AiSourceAdminService, AiAdminResult>(w, s => s.ChangeAudienceAsync(w.Student, policy, SourceAudienceDefaults.All, default))),
            "a teacher and a student cannot change it");
        Verify.That(Denied(await Run<AiSourceAdminService, AiAdminResult>(w, s => s.ChangeAudienceAsync(w.Admin, policy, SourceAudienceDefaults.All, default))),
            "the platform admin's pages cannot change a school's audience");
        Verify.That((await Row(policy)).Audience == staff, "after all those attempts the audience is unchanged");
        // The school workspace page switch must be on for the controller to exist at all.
        await Run<AiFeatureService, AiAdminResult>(w, s => s.SetAsync(w.PlatformAdmin, AiFeature.SchoolWorkspace, true, default));
        var teacherCall = await Controller(w, TestWorld.SignedIn(w.TeacherA, "Teacher"), c => c.ChangeAudience(w.SchoolA, policy, ["Students"], default));
        var otherManagerCall = await Controller(w, TestWorld.SignedIn(w.SchoolAdminB, "School"), c => c.ChangeAudience(w.SchoolA, policy, ["Students"], default));
        var nothingChosen = await Controller(w, TestWorld.SignedIn(w.SchoolAdminA, "School"), c => c.ChangeAudience(w.SchoolA, policy, [], default));
        Verify.That(teacherCall is ForbidResult && otherManagerCall is ForbidResult && nothingChosen is BadRequestObjectResult && (await Row(policy)).Audience == staff,
            "through the controller: a teacher and another school's manager get 403, an empty choice gets 400, nothing changes");

        // ---- every audience combination x every kind of reader ----------------------------------------------------------
        Verify.Section("Audience: all seven combinations, same school and other schools, effective immediately");
        foreach (var id in new[] { policy, instruction, material, resource, openPolicy.Value!, teacherNotes.Value! })
            await Approve(w, manager, id, 1, "Approved for the audience checks");
        var otherTeacher = new AiPrincipal(Guid.NewGuid().ToString(), AiRole.Teacher, w.SchoolB.ToString());
        var readers = new (string Name, AiPrincipal Who, SourceAudience Needs, bool SameSchool)[]
        {
            ("manager of the school", manager, SourceAudience.Management, true), ("teacher of the school", w.Teacher, SourceAudience.Teachers, true),
            ("student of the school", w.Student, SourceAudience.Students, true), ("student of another school", w.OtherSchoolStudent, SourceAudience.Students, false),
            ("manager of another school", w.OtherSchoolManager, SourceAudience.Management, false), ("teacher of another school", otherTeacher, SourceAudience.Teachers, false),
            ("independent student", w.Independent, SourceAudience.Students, false), ("independent teacher", w.IndependentTeacherPrincipal, SourceAudience.Teachers, false)
        };
        var store = w.Services.GetRequiredService<IKnowledgeStore>();
        foreach (var combination in Enumerable.Range(1, 7).Select(bits => (SourceAudience)bits))   // all seven non-empty combinations
        {
            var changed = await Run<AiSourceAdminService, AiAdminResult>(w, s => s.ChangeAudienceAsync(manager, material, combination, default));
            var wrong = new List<string>();
            foreach (var (name, who, needs, sameSchool) in readers)
            {
                var canRead = (await store.GetReadableChunksAsync(new RetrievalFilter(who), false)).Any(c => c.Source.Id == material);
                if (canRead != (sameSchool && combination.HasFlag(needs))) wrong.Add(name);
            }
            Verify.That(changed.Ok && wrong.Count == 0, $"audience {combination}: exactly the chosen roles of the owning school read it" + (wrong.Count > 0 ? " (wrong: " + string.Join(", ", wrong) + ")" : ""));
        }
        // The platform admin keeps the existing rule for school sources; the audience does not widen or narrow it.
        Verify.That((await store.GetReadableChunksAsync(new RetrievalFilter(w.Admin), false)).Any(c => c.Source.Id == material), "the platform admin's existing access rule is unchanged");

        // Edition isolation is a separate filter and still applies on top of the audience.
        await Run<AiSourceAdminService, AiAdminResult>(w, s => s.ChangeAudienceAsync(manager, material, SourceAudienceDefaults.All, default));
        var edition1 = tree.Edition1.ToString(); var edition2 = tree.Edition2.ToString();
        Verify.That((await store.GetReadableChunksAsync(new RetrievalFilter(w.Student, CurriculumEditionId: edition1, SourceIds: [material]), false)).Count > 0 &&
                    (await store.GetReadableChunksAsync(new RetrievalFilter(w.Student, CurriculumEditionId: edition2, SourceIds: [material]), false)).Count == 0,
            "a source stays inside its own curriculum edition whatever its audience (the check saved sessions and drafts use)");

        // ---- audit, immediate effect, and states that must stay closed --------------------------------------------------
        Verify.Section("Audience: audit trail, revoked and pending sources, revoked access");
        await using (var scope = w.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
            var audits = await db.Set<AiAdminAuditEntry>().Where(a => a.Action == "AudienceChanged" && a.TargetId == material).OrderBy(a => a.At).ToListAsync();
            Verify.That(audits.Count >= 7 && audits.All(a => a.AdminUserId == w.SchoolAdminA && a.Detail!.Contains("->")),
                $"every audience change is audited with the manager who made it and the before/after values ({audits.Count} rows, e.g. '{audits.FirstOrDefault()?.Detail}')");
        }
        var auditBefore = await AuditCountAsync(w, "AudienceChanged");
        await Run<AiSourceAdminService, AiAdminResult>(w, s => s.ChangeAudienceAsync(manager, material, SourceAudienceDefaults.All, default));
        Verify.That(await AuditCountAsync(w, "AudienceChanged") == auditBefore, "saving the same audience again writes no audit row");

        var revisionBefore = await store.GetRevisionAsync();
        await Run<AiSourceAdminService, AiAdminResult>(w, s => s.ChangeAudienceAsync(manager, material, SourceAudience.Teachers, default));
        Verify.That(await store.GetRevisionAsync() > revisionBefore, "an audience change moves the knowledge revision (chat conversations and caches follow it)");
        Verify.That(!(await TextsAsync(w, w.Student)).Contains(AudienceText) || (await store.GetReadableChunksAsync(new RetrievalFilter(w.Student), false)).All(c => c.Source.Id != material),
            "a student loses the source on the very next request after the change");

        // A pending version, a revoked source and a retired source stay closed whatever the audience says.
        var pendingOnly = await CreateAsync(w, manager, "Pending notes", "EducationalMaterial", tree.Unit1, AudienceText);
        await RunAllJobsAsync(w);
        await Run<AiSourceAdminService, AiAdminResult>(w, s => s.ChangeAudienceAsync(manager, pendingOnly, SourceAudienceDefaults.All, default));
        Verify.That((await store.GetReadableChunksAsync(new RetrievalFilter(manager), false)).All(c => c.Source.Id != pendingOnly) &&
                    (await store.GetReadableChunksAsync(new RetrievalFilter(w.Student), false)).All(c => c.Source.Id != pendingOnly),
            "an unapproved (pending) source is not served to anybody, even with every audience selected");
        await Run<AiSourceAdminService, AiAdminResult>(w, s => s.ChangeAudienceAsync(manager, resource, SourceAudienceDefaults.All, default));
        Verify.That((await store.GetReadableChunksAsync(new RetrievalFilter(w.Student), false)).Any(c => c.Source.Id == resource), "control: the approved resource is served to students");
        await Run<AiSourceAdminService, AiAdminResult>(w, s => s.RevokeAuthorizationAsync(manager, resource, "Out of date", default));
        await Run<AiSourceAdminService, AiAdminResult>(w, s => s.ChangeAudienceAsync(manager, resource, SourceAudience.Students, default));
        Verify.That((await store.GetReadableChunksAsync(new RetrievalFilter(w.Student), false)).All(c => c.Source.Id != resource),
            "a revoked source stays closed even after its audience is edited");
        Verify.That(Denied(await Run<AiSourceAdminService, AiAdminResult>(w, s => s.ChangeAudienceAsync(w.SchoolManager, "no-such-source", staff, default))), "an unknown source id is simply not found");
    }
}
