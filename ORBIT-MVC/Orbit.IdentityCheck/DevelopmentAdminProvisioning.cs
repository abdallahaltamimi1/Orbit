using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Orbit.Web.Data;

internal static class DevelopmentAdminProvisioning
{
    public static async Task RunAsync()
    {
        var builder = WebApplication.CreateBuilder([]);
        if (!builder.Environment.IsDevelopment() ||
            !string.Equals(builder.Configuration["Orbit:DevelopmentDatabase"], OrbitAuthentication.DevelopmentDatabaseName, StringComparison.Ordinal))
            throw new InvalidOperationException("Admin provisioning requires Development and the ORBIT_Development catalog.");
        if (Console.IsInputRedirected)
            throw new InvalidOperationException("Admin provisioning requires an interactive terminal.");

        builder.AddOrbitAuthentication();
        await using var app = builder.Build();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<OrbitUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();

        const string email = OrbitAuthentication.DevelopmentAdminEmail;
        var password = ReadPassword("New development Admin password: ");
        if (password != ReadPassword("Confirm password: "))
            throw new InvalidOperationException("Passwords do not match.");

        await using var transaction = await db.Database.BeginTransactionAsync();
        if (await users.FindByEmailAsync(email) is not null || await users.FindByNameAsync(email) is not null)
            throw new InvalidOperationException("The dedicated development Admin identity is already in use.");

        var user = new OrbitUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            DisplayName = "Development Admin"
        };
        Require(await users.CreateAsync(user, password));
        if (!await roles.RoleExistsAsync("Admin"))
            Require(await roles.CreateAsync(new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = "Admin" }));

        Require(await users.AddToRoleAsync(user, "Admin"));
        await transaction.CommitAsync();
        Console.WriteLine($"Created development Admin: {email}");
    }

    private static string ReadPassword(string prompt)
    {
        Console.Write(prompt);
        var characters = new List<char>();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return new string(characters.ToArray());
            }
            if (key.Key == ConsoleKey.Escape)
                throw new OperationCanceledException("Admin provisioning cancelled.");
            if (key.Key == ConsoleKey.Backspace && characters.Count > 0)
                characters.RemoveAt(characters.Count - 1);
            else if (!char.IsControl(key.KeyChar))
                characters.Add(key.KeyChar);
        }
    }

    private static void Require(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join(", ", result.Errors.Select(error => error.Code)));
    }
}
