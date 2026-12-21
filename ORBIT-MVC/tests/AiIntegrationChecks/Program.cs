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
    await world.PrepareAsync();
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
    if (args.Contains("--quizzes"))
    {
        await QuizChecks.RunAsync(world);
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
    await SchemaChecksAsync(world);
    await StoreChecks.RunAsync(world);
    await StoreChecks.RetrievalAsync(world);
    await PrincipalChecks.RunAsync(world);
    await CompositionChecks.RunAsync(world);
    await AdminChecks.RunAsync(world);
    await SchoolChecks.RunAsync(world);
    await ChatChecks.RunAsync(world);
    await StudentAiLearningChecks.RunAsync(world);
    await TeacherStudioChecks.RunAsync(world);
    await PrepareStep2Checks.RunAsync(world);
    await AiCoreStep4Checks.RunAsync(world);
    await AiCoreStep5Checks.RunAsync(world);
    await AiCoreStep6Checks.RunAsync();
    await CurriculumExtractionChecks.RunAsync(world);
    await RecordsChecks.RunAsync(world);
    await TeacherWorkflowChecks.RunAsync(world);
    await StudentLessonChecks.RunAsync(world);
    await QuizChecks.RunAsync(world);
    await AiJobChecks.RunAsync(world);
    await VideoChecks.RunAsync(world);
    await PiperChecks.RunAsync(world);
    await AdminSecurityChecks.RunAsync();
}
catch (Exception ex)
{
    Verify.That(false, $"unexpected exception: {ex.GetType().Name}: {ex.Message}");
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
        Verify.That(tables.SequenceEqual(new[] { "AdminAudit", "AiJobs", "CreditLedgers", "CreditPackages", "CreditTransactions", "CurriculumExtractions", "CurriculumNodes", "FeatureSwitches", "IngestionJobs", "KnowledgeChunks",
                "KnowledgeSources", "LearningQuizAttempts", "LearningSessions", "OriginalDocuments", "QuotaRules", "ServicePricing", "SourceVersions", "StoreRevision", "TeacherStudioDrafts", "UsageLog"}
                .Append("ChatConversations").Order(StringComparer.Ordinal)),
            "the 'ai' schema contains exactly the twenty-one AI and commercial credit tables (AiJobs: AI Job service; LearningQuizAttempts: AI quizzes; ChatConversations: persistent assistant conversations)");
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
