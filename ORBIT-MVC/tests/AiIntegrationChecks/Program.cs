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
    Verify.That(applied.Last().EndsWith("_Phase523AdminAiManagement"), $"the whole chain applied ({applied.Count} migrations) and the admin AI migration is the newest");
    var tables = await db.Database.SqlQueryRaw<string>(
        "SELECT TABLE_NAME AS [Value] FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = 'ai' ORDER BY TABLE_NAME").ToListAsync();
    Verify.That(tables.SequenceEqual(["AdminAudit", "CurriculumNodes", "FeatureSwitches", "IngestionJobs", "KnowledgeChunks",
            "KnowledgeSources", "QuotaRules", "SourceVersions", "StoreRevision", "UsageLog"]),
        "the 'ai' schema contains exactly the ten AI tables");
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
        """);
    await migrator.MigrateAsync();
    var upgraded = await db.Database.SqlQueryRaw<string>(
        "SELECT ApprovalStatus + '/' + CAST(IsActive AS varchar(1)) AS [Value] FROM ai.SourceVersions WHERE SourceId = 'old-book'").SingleAsync();
    Verify.That(upgraded == "Approved/1", "upgrading from 5.2.2 keeps an existing active version served (back-filled as Approved)");
    await db.Database.ExecuteSqlRawAsync("DELETE FROM ai.SourceVersions; DELETE FROM ai.KnowledgeSources;");
    Verify.That(await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM ai.FeatureSwitches").SingleAsync() == 4,
        "the feature switch rows are still there after the down/up round trip");
}
