using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.PublicSite;

/// <summary>The first name that the page companion may say. It comes only from the signed-in account, never from the browser.
/// A visitor who is not signed in has no name here, so the companion greets them without one.</summary>
public sealed class VisitorName(UserManager<OrbitUser> users, DbContextOptions<OrbitIdentityContext> options)
{
    // A title is not a name: "Dr. Sara Ahmad" is greeted as "Sara".
    private static readonly HashSet<string> Titles = new(StringComparer.OrdinalIgnoreCase)
        { "dr", "mr", "mrs", "ms", "miss", "prof", "eng", "د", "أ", "ا", "م", "السيد", "السيدة", "الأستاذ", "الأستاذة", "الدكتور", "الدكتورة", "المهندس", "المهندسة" };

    // These words belong to the word after them: "عبد الله" and "Abu Bakr" are one first name.
    private static readonly HashSet<string> Prefixes = new(StringComparer.OrdinalIgnoreCase)
        { "عبد", "أبو", "ابو", "أم", "abd", "abdul", "abdel", "abu", "umm" };

    public async Task<string?> FirstNameAsync(ClaimsPrincipal visitor)
    {
        var hasDatabase = options.Extensions.Any(extension => extension.Info.IsDatabaseProvider);
        if (visitor.Identity?.IsAuthenticated != true || !hasDatabase) return null;
        return FirstName((await users.GetUserAsync(visitor))?.DisplayName);
    }

    public static string? FirstName(string? displayName)
    {
        var words = (displayName ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SkipWhile(word => Titles.Contains(word.TrimEnd('.'))).ToList();
        if (words.Count == 0) return null;
        return words.Count > 1 && Prefixes.Contains(words[0]) ? words[0] + " " + words[1] : words[0];
    }
}
