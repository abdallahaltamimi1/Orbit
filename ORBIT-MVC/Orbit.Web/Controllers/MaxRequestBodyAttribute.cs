using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Orbit.Web.Controllers;

/// <summary>
/// Refuses a request whose declared body is larger than the limit, with a clean "413 Payload Too Large", BEFORE MVC starts
/// reading it. (The built-in size limit only throws while the body is being read, which the site's error page turns into a 500.)
/// A request that does not declare its size is refused too, because its size could not be trusted.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class MaxRequestBodyAttribute(int maxBytes) : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var declared = context.HttpContext.Request.ContentLength;
        if (declared is null || declared > maxBytes) context.Result = new StatusCodeResult(StatusCodes.Status413PayloadTooLarge);
    }

    public void OnResourceExecuted(ResourceExecutedContext context) { }
}
