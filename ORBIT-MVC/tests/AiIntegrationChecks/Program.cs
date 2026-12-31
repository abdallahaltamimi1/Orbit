using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Data;

// Phase 5.2.1 + 5.2.2 verification: AI services wired into ASP.NET Core and the SQL Server AI storage.
// It runs ONLY against the isolated LocalDB database named in TestWorld and never touches ORBIT_Development.
Console.WriteLine("ORBIT Phase 5.2 AI integration checks");
var world = new TestWorld();
try
{
    if (args.Contains("--navigation"))
    {
        await NavigationChecks.RunAsync();
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        foreach (var failure in Verify.Failures) Console.WriteLine("  FAILED: " + failure);
        return Verify.Failures.Count;
    }
    if (args.Contains("--assistant-live")) return await ReportFigureChecks.ActionsLiveAsync(args);   // twelve requests with invented sentences, only with --send; no database
    if (args.Contains("--lab-live")) return await LabChecks.LiveAsync(args);   // the laboratory tutor with invented readings, only with --send; no database
    if (args.Contains("--cv-live")) return await CvChecks.LiveAsync(args);   // two requests with invented CVs, only with --send; no database
    if (args.Contains("--cv"))   // invented CVs and a stand-in model; no database
    {
        await CvChecks.RunAsync();
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--applicant"))   // invented applicants and fixed rules; no database and no model
    {
        ApplicantAnalysisChecks.Run();
        await CandidateSuggestionChecks.RunAsync();
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        foreach (var failure in Verify.Failures) Console.WriteLine("  FAILED: " + failure);
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--scheduling-engine"))   // Smart Academic Scheduling: solvers, checks and the reading of instructions; no database and no model
    {
        SchedulingChecks.RunEngine();
        foreach (var failure in Verify.Failures) Console.WriteLine("  FAILED: " + failure);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    await world.PrepareAsync();
    if (args.Contains("--scheduling"))   // the same feature through the real controller, on the isolated database
    {
        await SchedulingChecks.RunWorkflowAsync(world);
        foreach (var failure in Verify.Failures) Console.WriteLine("  FAILED: " + failure);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--admin-security")) { await AdminSecurityChecks.RunAsync(); foreach (var failure in Verify.Failures) Console.WriteLine("  FAILED: " + failure); return Verify.Failures.Count; }
    if (args.Contains("--hosted-lesson")) return await HostedLessonEvaluation.RunAsync(world, args);   // one lesson, see the class; offline unless --send
    if (args.Contains("--school-growth"))
    {
        await SchoolGrowthChecks.RunAsync(world);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--piper"))
    {
        // Real Piper narration (needs C:\Projects\ORBIT-tools\piper-2023.11.14-2); writes samples under ai-video-20261220\piper-samples.
        await PiperChecks.RunAsync(world);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        foreach (var failure in Verify.Failures) Console.WriteLine("  FAILED: " + failure);
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--video"))
    {
        // Educational video only (real FFmpeg; writes test videos and frames under C:\Projects\ORBIT-Verification\ai-video-20261220).
        await VideoChecks.RunAsync(world);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        foreach (var failure in Verify.Failures) Console.WriteLine("  FAILED: " + failure);
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--tutor-numeric"))
    {
        await NumericTutorChecks.RunAsync(world);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--quizzes"))
    {
        await QuizChecks.RunAsync(world);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        foreach (var failure in Verify.Failures) Console.WriteLine("  FAILED: " + failure);
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--cancellation"))
    {
        // Cancellation, shutdown and database failures only; the full run below includes them too.
        await CancellationChecks.RunAsync(world);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        foreach (var failure in Verify.Failures) Console.WriteLine("  FAILED: " + failure);
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--general-lessons"))
    {
        await GeneralLessonChecks.RunAsync(world);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        foreach (var failure in Verify.Failures) Console.WriteLine("  FAILED: " + failure);
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--student-live")) return await StudentGeneralChecks.LiveAsync(world, args[Array.IndexOf(args, "--student-live") + 1]);   // real hosted model, invented student
    if (args.Contains("--student-general"))
    {
        await StudentGeneralChecks.RunAsync(world);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        foreach (var failure in Verify.Failures) Console.WriteLine("  FAILED: " + failure);
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--curriculum-gate"))
    {
        // Which requests of a student become a lesson. Scripted models; the full run below includes it too.
        await CurriculumGateChecks.RunAsync(world);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        foreach (var failure in Verify.Failures) Console.WriteLine("  FAILED: " + failure);
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--chat"))
    {
        // The chatbot only: its boundaries, conversations and the questions about a school. Scripted models; the full run below includes it too.
        await ChatChecks.RunAsync(world);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        foreach (var failure in Verify.Failures) Console.WriteLine("  FAILED: " + failure);
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--materials"))
    {
        // The schools' own learning materials: who may read them, which source answers, and what may leave ORBIT. Scripted models; the full run below includes it too.
        await LearningMaterialChecks.RunAsync(world);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        foreach (var failure in Verify.Failures) Console.WriteLine("  FAILED: " + failure);
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--lab"))
    {
        // The physics laboratory only; the full run below includes it too.
        await LabChecks.RunAsync(world);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        foreach (var failure in Verify.Failures) Console.WriteLine("  FAILED: " + failure);
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--jobs"))
    {
        // AI Job service only (fast focused run); the full run below includes it too.
        await AiJobChecks.RunAsync(world);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        foreach (var failure in Verify.Failures) Console.WriteLine("  FAILED: " + failure);
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--teacher-workflow"))
    {
        // Stage 3 only: the records world (school, classes, channel, students) and the teacher workflow checks on top of it.
        await RecordsChecks.RunAsync(world);
        await TeacherWorkflowChecks.RunAsync(world);
        if (args.Contains("--student-lessons")) await StudentLessonChecks.RunAsync(world);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--boundaries"))
    {
        // Who can reach what through the report, lesson plan, tutor and test page controllers; uses the school of the records checks.
        await RecordsChecks.RunAsync(world);
        await ControllerBoundaryChecks.RunAsync(world);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--hosted-report")) return await ReportFigureChecks.HostedAsync(world, args);   // at most five requests, see the method; offline unless --send
    if (args.Contains("--smart-live")) return await ReportFigureChecks.SmartLiveAsync(world, args);   // AI Reports: at most twelve requests, see the method; offline unless --send
    if (args.Contains("--report-figures") || args.Contains("--school-pages") || args.Contains("--classroom") || args.Contains("--actions"))
    {
        // The 16 school reports against an invented school whose figures were worked out by hand.
        await ReportFigureChecks.RunAsync(world, args.Contains("--school-pages"), args.Contains("--assistant"), args.Contains("--classroom"), args.Contains("--actions"));
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--assistant-roles-live")) return await ReportFigureChecks.AssistantRolesLiveAsync(world, args);   // the four roles with the real model, at most eight requests, only with --send
    if (args.Contains("--assistant-coverage"))   // the chat for all four roles, with a stand-in model
    {
        await ReportFigureChecks.AssistantCoverageAsync(world);
        foreach (var failure in Verify.Failures) Console.WriteLine("  FAILED: " + failure);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--smart-acceptance"))
    {
        // The questions of the acceptance test, and requests nobody prepared for. Stand-in model only.
        await ReportFigureChecks.SmartAcceptanceAsync(world);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--smart-findings"))
    {
        // What AI Reports finds and advises by itself, for one group, no data, equal values and few records. Stand-in model only.
        await ReportFigureChecks.SmartFindingsAsync(world);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--smart-general"))
    {
        // Any question to AI Reports: with a stand-in model, with --model and a real one on this computer, or with --hosted --send and the hosted one.
        if (args.Contains("--model") || args.Contains("--hosted")) return await ReportFigureChecks.SmartGeneralLiveAsync(world, args);
        await ReportFigureChecks.SmartGeneralAsync(world);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--smart-roles"))
    {
        // The same reports for teachers and the platform admin. No model outside this computer is asked.
        await ReportFigureChecks.SmartRolesAsync(world);
        await ReportFigureChecks.SmartStoryAsync();
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--smart-reports"))
    {
        // "AI Reports" (/reports/ai): requests, figures, access and the checks of the written text. No model outside this computer is asked.
        await ReportFigureChecks.SmartReportsAsync(world);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    if (args.Contains("--student-workspace"))
    {
        await ReportFigureChecks.RunAsync(world, studentWorkspaceOnly: true);
        Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed.");
        return Verify.Failures.Count == 0 ? 0 : 1;
    }
    // The full suite, in five parts that need nothing from each other. Without --part all of them run one after another.
    bool Runs(int part) => TestWorld.Part == 0 || TestWorld.Part == part;
    if (Runs(1))
    {
        await SchemaChecksAsync(world);
        await StoreChecks.RunAsync(world);
        await StoreChecks.RetrievalAsync(world);
        await PrincipalChecks.RunAsync(world);
        await CompositionChecks.RunAsync(world);
        await AdminChecks.RunAsync(world);
        await SchoolChecks.RunAsync(world);
        await LearningMaterialChecks.RunAsync(world);
        await ChatChecks.RunAsync(world);
    }
    if (Runs(2))
    {
        await StudentAiLearningChecks.RunAsync(world);
        await TeacherStudioChecks.RunAsync(world);
        await PrepareStep2Checks.RunAsync(world);
        await AiCoreStep4Checks.RunAsync(world);
        await AiCoreStep5Checks.RunAsync(world);
        await GeneralLessonChecks.RunAsync(world);
        await StudentGeneralChecks.RunAsync(world);
        await CurriculumGateChecks.RunAsync(world);
        // The save, edit, regenerate and copy paths of a lesson, with everything they are built on.
        if (args.Contains("--teacher-studio")) { Console.WriteLine($"{Verify.Passed} passed, {Verify.Failures.Count} failed."); return Verify.Failures.Count == 0 ? 0 : 1; }
        await AiCoreStep6Checks.RunAsync();
        await CurriculumExtractionChecks.RunAsync(world);
    }
    if (Runs(3))
    {
        await RecordsChecks.RunAsync(world);
        await TeacherWorkflowChecks.RunAsync(world);
        await StudentLessonChecks.RunAsync(world);
        await LabChecks.RunAsync(world);
        await QuizChecks.RunAsync(world);
        await ControllerBoundaryChecks.RunAsync(world);
    }
    if (Runs(4))
    {
        await VideoChecks.RunAsync(world);
        await ReportFigureChecks.RunAsync(world);
    }
    if (Runs(5))
    {
        await AiJobChecks.RunAsync(world);
        await CancellationChecks.RunAsync(world);
        await PiperChecks.RunAsync(world);
        await AdminSecurityChecks.RunAsync();
    }
}
catch (Exception ex)
{
    Verify.That(false, $"unexpected exception: {ex.GetType().Name}: {ex.Message} {ex.InnerException?.Message}");
    Console.WriteLine(ex.StackTrace?.Split('\n').FirstOrDefault(line => line.Contains("Orbit") || line.Contains("Checks")));
}
finally
{
    if (world.Services is not null) await world.Services.DisposeAsync();
}

Console.WriteLine($"\n{Verify.Passed} passed, {Verify.Failures.Count} failed.");
foreach (var failure in Verify.Failures) Console.WriteLine("  FAILED: " + failure);
return Verify.Failures.Count == 0 ? 0 : 1;

static async Task SchemaChecksAsync(TestWorld world)
{
    Verify.Section("Migration on a fresh isolated database");
    await using (var scope = world.Services.CreateAsyncScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();
        var known = db.Database.GetMigrations().ToList();
        Verify.That(!db.Database.HasPendingModelChanges(), "the EF model matches the latest migration snapshot");
        // Not "the newest migration is X": newer migrations keep arriving. What matters is that the WHOLE chain applied, nothing is
        // pending, and the textbook metadata migration is part of it.
        Verify.That(applied.SequenceEqual(known) && applied.Any(name => name.EndsWith("_AdminTextbookMetadata")),
            $"the whole chain applied ({applied.Count} migrations) with nothing pending, and the textbook metadata migration is part of it");
        var tables = await db.Database.SqlQueryRaw<string>(
            "SELECT TABLE_NAME AS [Value] FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = 'ai' ORDER BY TABLE_NAME").ToListAsync();
        Verify.That(tables.Order(StringComparer.Ordinal).SequenceEqual(new[] { "AdminAudit", "AiJobs", "CreditLedgers", "CreditPackages", "CreditTransactions", "CurriculumExtractions", "CurriculumNodes", "FeatureSwitches", "IngestionJobs", "KnowledgeChunks",
                "KnowledgeSources", "LearningQuizAttempts", "LearningSessions", "OriginalDocuments", "QuotaRules", "ServicePricing", "SourceVersions", "StoreRevision", "TeacherStudioDrafts", "UsageLog"}
                .Append("ChatConversations").Append("ContentEmbeddings").Append("ContentSuggestions")
                .Append("SchoolMaterials").Append("SchoolMaterialSections").Append("SchoolMaterialSettings").Append("SmartReports").Order(StringComparer.Ordinal)),
            "the 'ai' schema contains exactly the twenty-seven AI and commercial credit tables (AiJobs: AI Job service; LearningQuizAttempts: AI quizzes; ChatConversations: persistent assistant conversations; ContentEmbeddings and ContentSuggestions: smart channels; SchoolMaterial...: learning materials of the schools; SmartReports: kept AI reports)");
        Verify.That(await db.Database.SqlQueryRaw<int>("SELECT CAST(Revision AS int) AS [Value] FROM ai.StoreRevision").SingleAsync() == 0,
            "the revision row is seeded by the migration");
        Verify.That(await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM ai.FeatureSwitches WHERE IsEnabled = 0").SingleAsync() == 4,
            "the four feature switches are seeded and OFF");
    }

    await UpgradePathChecksAsync();
}

/// <summary>
/// Upgrade path from older database shapes. It runs on its OWN throw-away database (same dedicated test instance) and only ever
/// migrates UP, one step at a time: the newest migrations (for example SchoolSubjectMetadata) refuse a rollback on purpose, so a
/// rollback is never used to recreate an old shape. Each old shape is built by migrating a fresh database up to that point.
/// </summary>
static async Task UpgradePathChecksAsync()
{
    await using var db = TestWorld.CreateUpgradeContext();
    try
    {
        await db.Database.EnsureDeletedAsync();   // safe: the name is derived from the dedicated test instance's constants
        var migrator = db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
        var all = db.Database.GetMigrations().ToList();
        string Step(string suffix) => all.Single(name => name.EndsWith(suffix));

        // 5.2.2 shape: store a version the OLD way (active, no approval column).
        await migrator.MigrateAsync(Step("_Phase52AiStorage"));
        await db.Database.ExecuteSqlRawAsync("""
            INSERT ai.KnowledgeSources (Id, Title, Subject, GradeLevel, Language, Scope, [Authorization], LicenseNote, IsRetired, CreatedAt, UpdatedAt)
            VALUES ('old-book', 'Old', 'Physics', '9', 'ar', 'Curriculum', 'Authorized', 'old licence', 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
            INSERT ai.SourceVersions (SourceId, Number, ContentHash, IngestedAt, IsActive, PageCount)
            VALUES ('old-book', 1, 'h', SYSDATETIMEOFFSET(), 1, 1);
            INSERT ai.KnowledgeSources (Id, Title, Subject, GradeLevel, Language, Scope, [Authorization], LicenseNote, IsRetired, CreatedAt, UpdatedAt)
            VALUES ('unverified-book', 'Unverified', 'Physics', '9', 'ar', 'Curriculum', 'Unverified', NULL, 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()),
                   ('revoked-book', 'Revoked', 'Physics', '9', 'ar', 'Curriculum', 'Unverified', 'old licence', 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
            INSERT ai.SourceVersions (SourceId, Number, ContentHash, IngestedAt, IsActive, PageCount)
            VALUES ('unverified-book', 1, 'h', SYSDATETIMEOFFSET(), 1, 1),
                   ('revoked-book', 1, 'h', SYSDATETIMEOFFSET(), 1, 1),
                   ('old-book', 2, 'h2', SYSDATETIMEOFFSET(), 0, 1);
            """);
        // Build an old-style Grade > Subject tree before the new curriculum hierarchy arrives.
        await migrator.MigrateAsync(Step("_Phase523AdminAiManagement"));
        await db.Database.ExecuteSqlRawAsync("""
            INSERT ai.CurriculumNodes (Id,ParentId,Kind,Code,NameAr,NameEn,SortOrder,IsActive,CreatedAt,UpdatedAt)
            VALUES ('8A606DD8-DFE1-47B7-80BB-D36D4684CE11',NULL,'Grade','9',N'التاسع','Grade 9',0,1,SYSDATETIMEOFFSET(),SYSDATETIMEOFFSET()),
                   ('8A606DD8-DFE1-47B7-80BB-D36D4684CE12','8A606DD8-DFE1-47B7-80BB-D36D4684CE11','Subject','Physics',N'الفيزياء','Physics',0,1,SYSDATETIMEOFFSET(),SYSDATETIMEOFFSET());
            UPDATE ai.KnowledgeSources SET CurriculumNodeId = '8A606DD8-DFE1-47B7-80BB-D36D4684CE12' WHERE Id = 'old-book';
            """);
        // Stop right before the audience migration and store school sources the OLD way (a school row is needed for the owner link).
        await migrator.MigrateAsync(Step("_Phase527TeacherAiStudio"));
        var school = Guid.NewGuid();
        db.Set<School>().Add(new School { Id = school, Name = "Upgrade school", NormalizedName = "UPGRADE SCHOOL", Type = "Public", Location = "Amman", Contact = "contact", Status = "Approved" });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT ai.KnowledgeSources (Id, Title, Subject, GradeLevel, Language, Scope, OwnerSchoolId, SchoolKind, [Authorization], LicenseNote, IsRetired, CreatedAt, UpdatedAt)
            VALUES ('a-policy', 'P', 'General', 'General', 'ar', 'School', {school}, 'Policy', 'Unverified', NULL, 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()),
                   ('a-instruction', 'I', 'General', 'General', 'ar', 'School', {school}, 'Instruction', 'Authorized', 'note', 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()),
                   ('a-nokind', 'N', 'General', 'General', 'ar', 'School', {school}, NULL, 'Authorized', 'note', 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()),
                   ('a-resource', 'R', 'General', 'General', 'ar', 'School', {school}, 'CurriculumResource', 'Authorized', 'note', 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()),
                   ('a-material', 'M', 'General', 'General', 'ar', 'School', {school}, 'EducationalMaterial', 'Unverified', NULL, 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()),
                   ('a-national', 'G', 'Physics', '9', 'ar', 'Curriculum', NULL, NULL, 'Authorized', 'note', 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()),
                   ('a-teacheronly', 'T', 'Physics', '9', 'ar', 'TeacherOnly', NULL, NULL, 'Authorized', 'note', 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
            """);
        // Upgrade to the newest shape and check what happened to the old data.
        await migrator.MigrateAsync();

        var legacyEdition = await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM ai.KnowledgeSources WHERE Id='old-book' AND CurriculumEditionId='8A606DD8-DFE1-47B7-80BB-D36D4684CE03'").SingleAsync();
        Verify.That(legacyEdition == 1, "existing grade trees and linked sources move under an unassigned legacy edition without losing identity");
        var upgraded = await db.Database.SqlQueryRaw<string>(
            "SELECT ApprovalStatus + '/' + CAST(IsActive AS varchar(1)) AS [Value] FROM ai.SourceVersions WHERE SourceId = 'old-book' AND Number = 1").SingleAsync();
        Verify.That(upgraded == "Approved/1", "upgrading from 5.2.2 keeps an existing active version served (back-filled as Approved)");
        var pending = await db.Database.SqlQueryRaw<string>(
            "SELECT SourceId + '/' + CAST(Number AS varchar(2)) + '/' + ApprovalStatus + '/' + CAST(IsActive AS varchar(1)) AS [Value] FROM ai.SourceVersions WHERE ApprovalStatus = 'Pending' ORDER BY SourceId, Number").ToListAsync();
        Verify.That(pending.SequenceEqual(["old-book/2/Pending/0", "revoked-book/1/Pending/0", "unverified-book/1/Pending/0"]),
            "revoked, unverified and inactive historical versions remain pending and inactive");
        // Audience migration: every existing school source keeps EXACTLY the readers its classification gave it before; nobody is added.
        var audiences = await db.Database.SqlQueryRaw<string>(
            "SELECT Id + '=' + CAST(Audience AS varchar(2)) AS [Value] FROM ai.KnowledgeSources WHERE Id LIKE 'a-%' ORDER BY Id").ToListAsync();
        Verify.That(audiences.SequenceEqual(["a-instruction=3", "a-material=7", "a-national=0", "a-nokind=3", "a-policy=3", "a-resource=7", "a-teacheronly=0"]),
            "the audience migration keeps every existing permission: learning material = management+teachers+students, policies/instructions/unclassified = management+teachers only, other scopes 0");
        static async Task<bool> Refused(OrbitIdentityContext context, string sql)
        {
            try { await context.Database.ExecuteSqlRawAsync(sql); return false; }
            catch (Exception) { return true; }
        }
        Verify.That(await Refused(db, "UPDATE ai.KnowledgeSources SET Audience = 0 WHERE Id = 'a-policy'") &&
                    await Refused(db, "UPDATE ai.KnowledgeSources SET Audience = 8 WHERE Id = 'a-policy'") &&
                    await Refused(db, "UPDATE ai.KnowledgeSources SET Audience = 4 WHERE Id = 'a-national'"),
            "the database refuses a school source with no audience, an unknown audience bit, and an audience on a national source");
        Verify.That(await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM ai.FeatureSwitches").SingleAsync() == 4,
            "the feature switch rows are all there after the step-by-step upgrade");

        // The rollback protection of the school subject metadata migration is intentional (a rollback would lose school data).
        var subjectMetadata = all.Single(name => name.EndsWith("_SchoolSubjectMetadataAndCatalog"));
        Exception? refusal = null;
        try { await migrator.MigrateAsync(all[all.IndexOf(subjectMetadata) - 1]); }
        catch (Exception ex) { refusal = ex; }
        Verify.That(refusal is InvalidOperationException && refusal.Message.Contains("data-preserving rollback"),
            "rolling back past the school subject metadata migration is refused on purpose (this throw-away database is dropped afterwards)");
    }
    finally
    {
        await db.Database.EnsureDeletedAsync();   // the dedicated instance must hold no other database when the checks end
    }
}
