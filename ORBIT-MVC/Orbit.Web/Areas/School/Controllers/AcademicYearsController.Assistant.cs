using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Orbit.Web.Areas.School.Models.AcademicYears;

namespace Orbit.Web.Areas.School.Controllers;

public sealed partial class AcademicYearsController
{
    /// <summary>
    /// The page shows a new temporary password on the screen once. The assistant must not write it into a conversation, so it is kept for one download by this manager,
    /// exactly like the passwords of an import. Returns the address of the download.
    /// </summary>
    [NonAction]
    internal string KeepForDownload(IssuedStudent issued, IMemoryCache cache)
    {
        var actor = Guid.Parse(users.GetUserId(User)!);
        var csv = "\uFEFFEmail,TemporaryPassword\r\n\"" + SafeCsv(issued.Email).Replace("\"", "\"\"") + "\",\"" + issued.Password + "\"\r\n";
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        cache.Set(CredentialsKey(token), new IssuedCredentials(actor, issued.SchoolId, issued.YearId, Encoding.UTF8.GetBytes(csv)), TimeSpan.FromMinutes(10));
        return $"/schools/{issued.SchoolId}/academic-years/{issued.YearId}/roster/import/credentials/{token}";
    }
}
