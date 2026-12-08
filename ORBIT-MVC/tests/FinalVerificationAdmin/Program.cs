using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Data;

if (Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") != "AreaMigrationTest" ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__Database") != OrbitAuthentication.FinalVerificationDatabaseName ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__SqlInstance") != @"(localdb)\ORBIT_FunctionalVerification_20261202" ||
    Environment.GetEnvironmentVariable("Orbit__DevelopmentDatabase") is not null)
    throw new InvalidOperationException("This fixture permits only the isolated final-verification catalog.");
var builder = WebApplication.CreateBuilder(args);
builder.AddOrbitAuthentication();
await using var app = builder.Build();
await using var scope = app.Services.CreateAsyncScope();

// The catalog is created (when missing) and brought to the current model here, so the smoke test never depends on a leftover database.
// The guard above guarantees this can only ever be the dedicated final-verification catalog.
await scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>().Database.MigrateAsync();
var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
if (!await roles.RoleExistsAsync("Admin"))
    await roles.CreateAsync(new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = "Admin" });
if (Environment.GetEnvironmentVariable("ORBIT_FINAL_PROVISION_ONLY") == "1")
{
    Console.WriteLine("Isolated catalog is ready.");
    return;
}

var email = Environment.GetEnvironmentVariable("ORBIT_FINAL_ADMIN_EMAIL") ?? throw new InvalidOperationException("Missing fixture email.");
var password = Environment.GetEnvironmentVariable("ORBIT_FINAL_ADMIN_PASSWORD") ?? throw new InvalidOperationException("Missing fixture password.");
if (!email.EndsWith("@example.test", StringComparison.Ordinal)) throw new InvalidOperationException("Fixture email required.");
var users = scope.ServiceProvider.GetRequiredService<UserManager<OrbitUser>>();
if (await users.FindByEmailAsync(email) is not null) throw new InvalidOperationException("Fixture account already exists.");
var user = new OrbitUser { Id = Guid.NewGuid(), UserName = email, Email = email, DisplayName = "Final Verification Admin" };
var created = await users.CreateAsync(user, password);
if (!created.Succeeded) throw new InvalidOperationException(string.Join(", ", created.Errors.Select(error => error.Description)));
var granted = await users.AddToRoleAsync(user, "Admin");
if (!granted.Succeeded) throw new InvalidOperationException(string.Join(", ", granted.Errors.Select(error => error.Description)));
Console.WriteLine("Isolated Admin fixture created.");
