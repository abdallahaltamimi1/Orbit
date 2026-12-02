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
            if (environment.IsEnvironment("AreaMigrationTest") &&
                configuration["Orbit:AreaMigrationTest:Database"] == OrbitAuthentication.FinalVerificationDatabaseName &&
                configuration["Orbit:AreaMigrationTest:SqlInstance"] == @"(localdb)\ORBIT_FunctionalVerification_20261202" &&
                DateTimeOffset.TryParseExact(accessor.HttpContext?.Request.Headers["X-Orbit-Verification-UtcNow"],
                    "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fixedTime) &&
                fixedTime.Offset == TimeSpan.Zero)
                return fixedTime;
            return DateTimeOffset.UtcNow;
        }
    }
}
