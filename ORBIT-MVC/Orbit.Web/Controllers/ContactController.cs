using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Orbit.Web.Controllers;

[ApiController]
public sealed class ContactController(IWebHostEnvironment environment) : ControllerBase
{
    [HttpPost("/api/contact")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("contact")]
    [RequestSizeLimit(16_384)]
    public async Task<IActionResult> Submit(ContactInput input, CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment())
            return StatusCode(StatusCodes.Status503ServiceUnavailable);

        var name = input.Name.Trim();
        var email = input.Email.Trim();
        var message = input.Message.Trim();
        if (name.Length < 2 || message.Length < 10 || !new EmailAddressAttribute().IsValid(email))
            return BadRequest();

        // The development inbox is private to the workspace and outside wwwroot.
        var inbox = Path.Combine(environment.ContentRootPath, "App_Data", "contact");
        Directory.CreateDirectory(inbox);
        var destination = Path.Combine(inbox, $"{Guid.NewGuid():N}.json");
        var pending = destination + ".tmp";
        await System.IO.File.WriteAllTextAsync(pending,
            JsonSerializer.Serialize(new { Name = name, Email = email, Message = message, ReceivedAt = DateTimeOffset.UtcNow }),
            cancellationToken);
        System.IO.File.Move(pending, destination);
        return NoContent();
    }

    public sealed record ContactInput(
        [Required, StringLength(120, MinimumLength = 2)] string Name,
        [Required, EmailAddress, StringLength(254)] string Email,
        [Required, StringLength(2000, MinimumLength = 10)] string Message);
}
