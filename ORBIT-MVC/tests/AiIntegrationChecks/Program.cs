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
    await using var scope = world.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
    var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();
    Verify.That(!db.Database.HasPendingModelChanges(), "the EF model matches the latest migration snapshot");
    Verify.That(applied.Last().EndsWith("_AdminTextbookMetadata"), $"the whole chain applied ({applied.Count} migrations) and the textbook metadata migration is the newest");
    var tables = await db.Database.SqlQueryRaw<string>(
        "SELECT TABLE_NAME AS [Value] FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = 'ai' ORDER BY TABLE_NAME").ToListAsync();
    Verify.That(tables.SequenceEqual(["AdminAudit", "CurriculumNodes", "FeatureSwitches", "IngestionJobs", "KnowledgeChunks",
            "KnowledgeSources", "LearningSessions", "OriginalDocuments", "QuotaRules", "SourceVersions", "StoreRevision", "TeacherStudioDrafts", "UsageLog"]),
        "the 'ai' schema contains exactly the thirteen AI tables");
    Verify.That(await db.Database.SqlQueryRaw<int>("SELECT CAST(Revision AS int) AS [Value] FROM ai.StoreRevision").SingleAsync() == 0,
        "the revision row is seeded by the migration");
    Verify.That(await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM ai.FeatureSwitches WHERE IsEnabled = 0").SingleAsync() == 4,
        "the four feature switches are seeded and OFF");

    // Upgrade path: go back to the 5.2.2 shape, store a version the OLD way (active, no approval column), upgrade again.
    var previous = applied.Single(name => name.EndsWith("_Phase52AiStorage"));
    var migrator = db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
    await migrator.MigrateAsync(previous);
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
    var adminMigration = applied.Single(name => name.EndsWith("_Phase523AdminAiManagement"));
    await migrator.MigrateAsync(adminMigration);
    await db.Database.ExecuteSqlRawAsync("""
        INSERT ai.CurriculumNodes (Id,ParentId,Kind,Code,NameAr,NameEn,SortOrder,IsActive,CreatedAt,UpdatedAt)
        VALUES ('8A606DD8-DFE1-47B7-80BB-D36D4684CE11',NULL,'Grade','9',N'التاسع','Grade 9',0,1,SYSDATETIMEOFFSET(),SYSDATETIMEOFFSET()),
               ('8A606DD8-DFE1-47B7-80BB-D36D4684CE12','8A606DD8-DFE1-47B7-80BB-D36D4684CE11','Subject','Physics',N'الفيزياء','Physics',0,1,SYSDATETIMEOFFSET(),SYSDATETIMEOFFSET());
        UPDATE ai.KnowledgeSources SET CurriculumNodeId = '8A606DD8-DFE1-47B7-80BB-D36D4684CE12' WHERE Id = 'old-book';
        """);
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
    var beforeAudience = applied.Single(name => name.EndsWith("_Phase527TeacherAiStudio"));
    await migrator.MigrateAsync(beforeAudience);
    await db.Database.ExecuteSqlInterpolatedAsync($"""
        INSERT ai.KnowledgeSources (Id, Title, Subject, GradeLevel, Language, Scope, OwnerSchoolId, SchoolKind, [Authorization], LicenseNote, IsRetired, CreatedAt, UpdatedAt)
        VALUES ('a-policy', 'P', 'General', 'General', 'ar', 'School', {world.SchoolA}, 'Policy', 'Unverified', NULL, 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()),
               ('a-instruction', 'I', 'General', 'General', 'ar', 'School', {world.SchoolA}, 'Instruction', 'Authorized', 'note', 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()),
               ('a-nokind', 'N', 'General', 'General', 'ar', 'School', {world.SchoolA}, NULL, 'Authorized', 'note', 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()),
               ('a-resource', 'R', 'General', 'General', 'ar', 'School', {world.SchoolA}, 'CurriculumResource', 'Authorized', 'note', 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()),
               ('a-material', 'M', 'General', 'General', 'ar', 'School', {world.SchoolA}, 'EducationalMaterial', 'Unverified', NULL, 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()),
               ('a-national', 'G', 'Physics', '9', 'ar', 'Curriculum', NULL, NULL, 'Authorized', 'note', 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()),
               ('a-teacheronly', 'T', 'Physics', '9', 'ar', 'TeacherOnly', NULL, NULL, 'Authorized', 'note', 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
        """);
    await migrator.MigrateAsync();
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

    await db.Database.ExecuteSqlRawAsync("DELETE FROM ai.SourceVersions; DELETE FROM ai.KnowledgeSources;");
    Verify.That(await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM ai.FeatureSwitches").SingleAsync() == 4,
        "the feature switch rows are still there after the down/up round trip");
}
