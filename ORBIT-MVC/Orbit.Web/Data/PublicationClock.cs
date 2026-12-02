using System.Globalization;

namespace Orbit.Web.Data;

// Only the dedicated final-verification host accepts a request-scoped clock override.
public sealed class PublicationClock(IWebHostEnvironment environment, IConfiguration configuration,
    IHttpContextAccessor accessor)
{
    public DateTimeOffset UtcNow
    {
        get
        {
            var database = configuration["Orbit:AreaMigrationTest:Database"];
            var instance = configuration["Orbit:AreaMigrationTest:SqlInstance"];
            if (environment.IsEnvironment("AreaMigrationTest") &&
                ((database == OrbitAuthentication.FinalVerificationDatabaseName &&
                  instance == @"(localdb)\ORBIT_FunctionalVerification_20261202") ||
                 (database == OrbitAuthentication.Phase6IntegratedDatabaseName &&
                  instance == @"(localdb)\ORBIT_Phase6_Integrated_20261203")) &&
                DateTimeOffset.TryParseExact(accessor.HttpContext?.Request.Headers["X-Orbit-Verification-UtcNow"],
                    "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fixedTime) &&
                fixedTime.Offset == TimeSpan.Zero)
                return fixedTime;
            return DateTimeOffset.UtcNow;
        }
    }
}
