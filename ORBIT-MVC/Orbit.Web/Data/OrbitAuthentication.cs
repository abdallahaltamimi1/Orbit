using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public static class OrbitAuthentication
{
    public const string DevelopmentDatabaseName = "ORBIT_Development";
    public const string DevelopmentAdminEmail = "orbit-dev-admin@example.test";
    public const string AreaMigrationTestDatabaseName = "ORBIT_AreaMigration_Test";
    public const string FinalVerificationDatabaseName = "ORBIT_FinalVerification_20261202";
    public const string Phase5RegistrationDatabaseName = "ORBIT_Phase5_Registration_20261202";
    public const string Phase6IntegratedDatabaseName = "ORBIT_Phase6_Integrated_20261203";
    // Phase 5.2.4 browser/HTTP verification of the School AI Workspace (created and filled by tests/SchoolAiUiFixture).
    public const string Phase524SchoolAiDatabaseName = "ORBIT_Phase524_SchoolAi_20261205";
    // Dedicated, guard-compatible Phase 5.2.7 verification catalog; never points at ORBIT_Development.
    public const string Phase527TeacherAiDatabaseName = "ORBIT_Phase527_TeacherAi_20261205";
    // Phase 5.2.9 real-model (Ollama) verification: fictional accounts and the pilot book live only in this catalog.
    public const string Phase529RealAiDatabaseName = "ORBIT_Phase529_RealAi_20261205";
    // Phase 4 commercial system (orders, payments, invoices, AI credits): isolated verification only, never ORBIT_Development.
    public const string Phase4CommercialDatabaseName = "ORBIT_Phase4Commercial_20261214";
    // Set only after the dedicated local instance and its restricted identity are verified.
    private const string ApprovedAreaMigrationTestSqlInstance = @"(localdb)\ORBIT_AreaMigration_Test";
    private const string DedicatedFinalVerificationSqlInstance = @"(localdb)\ORBIT_FunctionalVerification_20261202";
    private const string DedicatedPhase5SqlInstance = @"(localdb)\ORBIT_Phase5_Registration_20261202";
    private const string DedicatedPhase6SqlInstance = @"(localdb)\ORBIT_Phase6_Integrated_20261203";
    private const string DedicatedPhase524SqlInstance = @"(localdb)\ORBIT_Phase524_SchoolAi_20261205";
    private const string DedicatedPhase527SqlInstance = @"(localdb)\ORBIT_Phase527_TeacherAi_20261205";
    private const string DedicatedPhase529SqlInstance = @"(localdb)\ORBIT_Phase529_RealAi_20261205";
    private const string DedicatedPhase4CommercialSqlInstance = @"(localdb)\ORBIT_Phase4Commercial_20261214";

    public static void AddOrbitAuthentication(this WebApplicationBuilder builder)
    {
        var database = builder.Configuration["Orbit:DevelopmentDatabase"];
        var testDatabase = builder.Configuration["Orbit:AreaMigrationTest:Database"];
        var testInstance = builder.Configuration["Orbit:AreaMigrationTest:SqlInstance"];
        var testEnvironment = builder.Environment.IsEnvironment("AreaMigrationTest");
        if (database is not null && (testDatabase is not null || testInstance is not null))
            throw new InvalidOperationException("Development and AreaMigrationTest database selectors cannot be combined.");
        if (!testEnvironment && (testDatabase is not null || testInstance is not null))
            throw new InvalidOperationException("AreaMigrationTest database settings require the AreaMigrationTest environment.");

        if (testEnvironment)
        {
            if (database is not null ||
                !(string.Equals(testDatabase, AreaMigrationTestDatabaseName, StringComparison.Ordinal) ||
                  string.Equals(testDatabase, FinalVerificationDatabaseName, StringComparison.Ordinal) ||
                  string.Equals(testDatabase, Phase5RegistrationDatabaseName, StringComparison.Ordinal) ||
                  string.Equals(testDatabase, Phase6IntegratedDatabaseName, StringComparison.Ordinal) ||
                  string.Equals(testDatabase, Phase524SchoolAiDatabaseName, StringComparison.Ordinal) ||
                  string.Equals(testDatabase, Phase527TeacherAiDatabaseName, StringComparison.Ordinal) ||
                  string.Equals(testDatabase, Phase529RealAiDatabaseName, StringComparison.Ordinal) ||
                  string.Equals(testDatabase, Phase4CommercialDatabaseName, StringComparison.Ordinal)) ||
                string.IsNullOrWhiteSpace(testInstance) ||
                !testInstance.StartsWith(@"(localdb)\", StringComparison.OrdinalIgnoreCase) ||
                !(string.Equals(testDatabase, AreaMigrationTestDatabaseName, StringComparison.Ordinal) &&
                  string.Equals(testInstance, ApprovedAreaMigrationTestSqlInstance, StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(testDatabase, FinalVerificationDatabaseName, StringComparison.Ordinal) &&
                  string.Equals(testInstance, DedicatedFinalVerificationSqlInstance, StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(testDatabase, Phase5RegistrationDatabaseName, StringComparison.Ordinal) &&
                  string.Equals(testInstance, DedicatedPhase5SqlInstance, StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(testDatabase, Phase6IntegratedDatabaseName, StringComparison.Ordinal) &&
                  string.Equals(testInstance, DedicatedPhase6SqlInstance, StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(testDatabase, Phase524SchoolAiDatabaseName, StringComparison.Ordinal) &&
                  string.Equals(testInstance, DedicatedPhase524SqlInstance, StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(testDatabase, Phase527TeacherAiDatabaseName, StringComparison.Ordinal) &&
                  string.Equals(testInstance, DedicatedPhase527SqlInstance, StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(testDatabase, Phase529RealAiDatabaseName, StringComparison.Ordinal) &&
                  string.Equals(testInstance, DedicatedPhase529SqlInstance, StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(testDatabase, Phase4CommercialDatabaseName, StringComparison.Ordinal) &&
                  string.Equals(testInstance, DedicatedPhase4CommercialSqlInstance, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("An explicitly approved local AreaMigrationTest SQL instance and exact test database are required.");
        }
        else if (database is not null && (!builder.Environment.IsDevelopment() ||
            !string.Equals(database, DevelopmentDatabaseName, StringComparison.Ordinal)))
            throw new InvalidOperationException("Only an isolated ORBIT development database is permitted.");

        builder.Services.AddDbContext<OrbitIdentityContext>(options =>
        {
            if (testEnvironment)
            {
                var testConnection = new SqlConnectionStringBuilder
                {
                    DataSource = testInstance, InitialCatalog = testDatabase, IntegratedSecurity = true,
                    TrustServerCertificate = true
                };
                options.UseSqlServer(testConnection.ConnectionString);
                return;
            }
            if (database is null) return;
            var connection = new SqlConnectionStringBuilder
            {
                DataSource = "localhost", InitialCatalog = database, IntegratedSecurity = true,
                TrustServerCertificate = true
            };
            options.UseSqlServer(connection.ConnectionString);
        });
        builder.Services.AddIdentity<OrbitUser, IdentityRole<Guid>>(options =>
        {
            options.Stores.SchemaVersion = IdentitySchemaVersions.Version1;
            options.User.RequireUniqueEmail = true;
            options.Password.RequiredLength = 10;
            options.Lockout.MaxFailedAccessAttempts = 5;
        }).AddEntityFrameworkStores<OrbitIdentityContext>().AddDefaultTokenProviders();

        builder.Services.Configure<Microsoft.AspNetCore.Identity.DataProtectionTokenProviderOptions>(options =>
            options.TokenLifespan = TimeSpan.FromSeconds(Math.Clamp(builder.Configuration.GetValue("Orbit:SecurityMail:TokenLifetimeSeconds", 1800), 1, 1800)));

        builder.Services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = "__Host-ORBIT";
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.LoginPath = "/login";
            options.AccessDeniedPath = "/access-denied";
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.Events = new CookieAuthenticationEvents { OnValidatePrincipal = ValidateAccount };
        });
    }

    private static async Task ValidateAccount(CookieValidatePrincipalContext context)
    {
        await SecurityStampValidator.ValidatePrincipalAsync(context);
        if (context.Principal is null) return;
        var users = context.HttpContext.RequestServices.GetRequiredService<UserManager<OrbitUser>>();
        var user = await users.GetUserAsync(context.Principal);
        if (user?.MustChangePassword == true) context.HttpContext.Items[typeof(OrbitUser)] = true;
        var identity = context.HttpContext.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<IdentityOptions>>().Value;
        var stamp = context.Principal.FindFirst(identity.ClaimsIdentity.SecurityStampClaimType)?.Value;
        if (user is null || user.AccountStatus != "Active" || stamp != user.SecurityStamp)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        }
    }
}
