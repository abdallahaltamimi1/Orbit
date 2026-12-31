using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.RateLimiting;
using Orbit.Web.PublicSite;

namespace Orbit.Web.Controllers;

/// <summary>The one door of the public website's assistant. It is open to visitors, so it is narrow: a short question in,
/// a published answer out. It is given no account, action or AI service.</summary>
[ApiController, AllowAnonymous]
public sealed class PublicAssistantController(PublicAssistant assistant) : ControllerBase
{
    private const int MaxBodyBytes = 4_096;

    [HttpPost("/api/public-assistant")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("public-assistant")]
    [RequestSizeLimit(MaxBodyBytes), RefuseLargeBody]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public ActionResult<PublicAssistant.Reply> Ask(Question question)
    {
        if (string.IsNullOrWhiteSpace(question.Topic) && string.IsNullOrWhiteSpace(question.Text)) return BadRequest();
        return assistant.Answer(question.Topic, question.Text);
    }

    public sealed record Question(
        [StringLength(40)] string? Topic,
        [StringLength(PublicAssistant.MaxQuestionLength)] string? Text);

    /// <summary>Answers "too large" before the body is read. Without it the size limit surfaces as a server error.</summary>
    private sealed class RefuseLargeBodyAttribute : Attribute, IResourceFilter
    {
        public void OnResourceExecuting(ResourceExecutingContext context)
        {
            if (context.HttpContext.Request.ContentLength > MaxBodyBytes)
                context.Result = new StatusCodeResult(StatusCodes.Status413PayloadTooLarge);
        }

        public void OnResourceExecuted(ResourceExecutedContext context) { }
    }
}
