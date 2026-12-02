using System.Diagnostics;
using System.Security.Cryptography;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orbit.Web.Data;
using Orbit.Web.Areas.Admin.Controllers;

var safeCell = typeof(AdminInsightsController).GetMethod("SafeCell", BindingFlags.NonPublic | BindingFlags.Static)
    ?? throw new InvalidOperationException("CSV guard missing.");
foreach (var input in new[] { "=SUM(1,1)", " +CMD", "-1+2", "@name", "\t=evil" })
{
    var result = (string)safeCell.Invoke(null, [input])!;
    if (!result.StartsWith("\"'", StringComparison.Ordinal))
        throw new InvalidOperationException("CSV formula guard failed.");
}
if ((string)safeCell.Invoke(null, ["مدرسة"] )! != "\"مدرسة\"")
    throw new InvalidOperationException("Arabic CSV text changed.");
Console.WriteLine("PASS: in-memory CSV formula guard and Arabic text.");
if (args is ["--csv-only"]) return;

var builder = WebApplication.CreateBuilder([]);
builder.Logging.ClearProviders();
if (!builder.Environment.IsDevelopment() ||
    builder.Configuration["Orbit:DevelopmentDatabase"] != OrbitAuthentication.DevelopmentDatabaseName)
    throw new InvalidOperationException("Only Development / ORBIT_Development is permitted.");
builder.AddOrbitAuthentication();
await using var app = builder.Build();
await using var scope = app.Services.CreateAsyncScope();
var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
var connection = db.Database.GetDbConnection();
if (!string.Equals(connection.DataSource, "localhost", StringComparison.OrdinalIgnoreCase) ||
    connection.Database != "ORBIT_Development")
    throw new InvalidOperationException("Unexpected database target.");
var disposable = await db.Users.Where(x => x.DisplayName == "Phase 4 Disposable Admin").SingleOrDefaultAsync();
if (await db.Users.CountAsync() != (disposable is null ? 79 : 80) || await db.Set<School>().CountAsync() != 48 ||
    await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM dbo.__EFMigrationsHistory").SingleAsync() != 25)
    throw new InvalidOperationException("Baseline counts changed; no account was created.");

var users = scope.ServiceProvider.GetRequiredService<UserManager<OrbitUser>>();
var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
if (args is ["--audit-debug"])
{
    var controller = new AdminInsightsController(db, users);
    var method = typeof(AdminInsightsController).GetMethod("AuditEvents", BindingFlags.NonPublic | BindingFlags.Instance)!;
    var events = (IQueryable<AdminInsightsController.AuditEvent>)method.Invoke(controller, null)!;
    var startDate = new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
    var endDate = new DateTimeOffset(new DateTime(2026, 11, 25, 0, 0, 0, DateTimeKind.Utc));
    Console.WriteLine("All=" + await events.CountAsync());
    Console.WriteLine("School=" + await events.Where(x => x.Category == "School").CountAsync());
    Console.WriteLine("SchoolDate=" + await events.Where(x => x.Category == "School" && x.At >= startDate && x.At < endDate).CountAsync());
    Console.WriteLine(events.Where(x => x.Category == "School" && x.At >= startDate && x.At < endDate).ToQueryString());
    return;
}
if (!await roles.RoleExistsAsync("Admin")) throw new InvalidOperationException("Admin role missing.");
var id = disposable?.Id ?? Guid.NewGuid();
var email = disposable?.Email ?? $"phase4-{id:N}@example.test";
var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
var user = disposable ?? new OrbitUser { Id = id, UserName = email, Email = email, EmailConfirmed = true,
    DisplayName = "Phase 4 Disposable Admin", AccountStatus = "Active", MustChangePassword = false,
    CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
var created = disposable is not null;
try
{
    if (disposable is null)
    {
        Require(await users.CreateAsync(user, password));
        created = true;
        Require(await users.AddToRoleAsync(user, "Admin"));
    }
    else
    {
        Require(await users.RemovePasswordAsync(user));
        Require(await users.AddPasswordAsync(user, password));
    }
    if (!await users.IsInRoleAsync(user, "Admin")) throw new InvalidOperationException("Temporary role link missing.");
    var start = new ProcessStartInfo("node") { UseShellExecute = false, RedirectStandardOutput = true,
        RedirectStandardError = true, CreateNoWindow = true,
        WorkingDirectory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../")) };
    start.ArgumentList.Add("tests/admin-insights-readonly.cjs");
    start.Environment["ORBIT_INSIGHTS_ADMIN_EMAIL"] = email;
    start.Environment["ORBIT_INSIGHTS_ADMIN_PASSWORD"] = password;
    while (true)
    {
        using var test = Process.Start(start) ?? throw new InvalidOperationException("Test process did not start.");
        var stdout = test.StandardOutput.ReadToEndAsync();
        var stderr = test.StandardError.ReadToEndAsync();
        await test.WaitForExitAsync();
        Console.Write(await stdout);
        if (test.ExitCode == 0) break;
        Console.WriteLine("FAIL: HTTPS checks: " + await stderr);
        Console.WriteLine("Disposable account retained. Enter retry after approval and correction, or cleanup to remove it.");
        var choice = Console.ReadLine();
        if (!string.Equals(choice, "retry", StringComparison.OrdinalIgnoreCase)) break;
    }
}
finally
{
    if (created)
    {
        db.ChangeTracker.Clear();
        var existing = await users.FindByIdAsync(id.ToString());
        if (existing is not null) Require(await users.DeleteAsync(existing));
    }
    if (await users.FindByIdAsync(id.ToString()) is not null || await db.Users.CountAsync() != 79 ||
        await db.Set<School>().CountAsync() != 48 ||
        await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM dbo.__EFMigrationsHistory").SingleAsync() != 25)
        throw new InvalidOperationException("Disposable account cleanup or baseline verification failed.");
    Console.WriteLine("PASS: disposable Identity Admin removed; 79 users, 48 schools, 25 migrations.");
}

static void Require(IdentityResult result)
{
    if (!result.Succeeded) throw new InvalidOperationException("Identity operation failed: " +
        string.Join(",", result.Errors.Select(error => error.Code)));
}
