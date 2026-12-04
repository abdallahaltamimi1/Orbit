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
    Verify.That(applied.Last().EndsWith("_Phase52AiStorage"), $"the whole chain applied ({applied.Count} migrations) and the AI storage migration is the newest");
    var tables = await db.Database.SqlQueryRaw<string>(
        "SELECT TABLE_NAME AS [Value] FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = 'ai' ORDER BY TABLE_NAME").ToListAsync();
    Verify.That(tables.SequenceEqual(["KnowledgeChunks", "KnowledgeSources", "SourceVersions", "StoreRevision", "UsageLog"]),
        "the 'ai' schema contains exactly the five AI tables");
    Verify.That(await db.Database.SqlQueryRaw<int>("SELECT CAST(Revision AS int) AS [Value] FROM ai.StoreRevision").SingleAsync() == 0,
        "the revision row is seeded by the migration");
}
