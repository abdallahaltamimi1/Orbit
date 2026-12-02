
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Data;

if (args is ["provision-admin"])
{
    await DevelopmentAdminProvisioning.RunAsync();
    return;
}

if (args.Length != 1 || !string.Equals(args[0], OrbitAuthentication.DevelopmentDatabaseName, StringComparison.Ordinal))
    throw new ArgumentException("Supply the isolated ORBIT_Development database name.");

var connection = new SqlConnectionStringBuilder
{
    DataSource = "localhost",
    InitialCatalog = args[0],
    IntegratedSecurity = true,
    TrustServerCertificate = true
};
var services = new ServiceCollection();
services.AddLogging();
services.AddDbContext<OrbitIdentityContext>(options => options.UseSqlServer(connection.ConnectionString));
services.AddIdentityCore<OrbitUser>(options =>
{
    options.Stores.SchemaVersion = IdentitySchemaVersions.Version1;
    options.User.RequireUniqueEmail = true;
}).AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<OrbitIdentityContext>();
await using var provider = services.BuildServiceProvider();
await using var scope = provider.CreateAsyncScope();
var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
await using var transaction = await db.Database.BeginTransactionAsync();
var users = scope.ServiceProvider.GetRequiredService<UserManager<OrbitUser>>();
var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
var suffix = Guid.NewGuid().ToString("N");
var role = "Check" + suffix;
var email = $"check-{suffix}@example.test";
var password = $"Test-{Guid.NewGuid():N}!Aa1";
var user = new OrbitUser { Id = Guid.NewGuid(), UserName = email, Email = email, DisplayName = "Synthetic Identity Check" };
Require(await roles.CreateAsync(new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = role }));
Require(await users.CreateAsync(user, password));
Require(await users.AddToRoleAsync(user, role));
db.ChangeTracker.Clear();
var persisted = await users.FindByEmailAsync(email) ?? throw new InvalidOperationException("User missing.");
if (!await users.CheckPasswordAsync(persisted, password) ||
    await users.CheckPasswordAsync(persisted, "wrong") ||
    !await users.IsInRoleAsync(persisted, role) ||
    persisted.Version.Length != 8 || persisted.AccountStatus != "Active")
    throw new InvalidOperationException("Identity persistence verification failed.");
await transaction.RollbackAsync();
if (await users.FindByEmailAsync(email) is not null)
    throw new InvalidOperationException("Synthetic record was not rolled back.");
Console.WriteLine("Identity passed: user, password, wrong-password rejection, role, rowversion and rollback.");

static void Require(IdentityResult result)
{
    if (!result.Succeeded)
        throw new InvalidOperationException(string.Join(", ", result.Errors.Select(error => error.Code)));
}
