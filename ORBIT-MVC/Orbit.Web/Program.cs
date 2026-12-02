using Orbit.Web.Data;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllersWithViews();
builder.AddOrbitAuthentication();
builder.Services.AddScoped<SchoolAccess>();
builder.Services.AddScoped<NotificationWriter>();
builder.Services.AddScoped<NotificationReader>();
builder.Services.AddScoped<SubscriptionEntitlements>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<PublicationClock>();
builder.Services.AddSingleton<SecurityMail>();
builder.Services.AddSingleton<ISecurityMail>(services => services.GetRequiredService<SecurityMail>());
builder.Services.AddHostedService<SecurityMail>(services => services.GetRequiredService<SecurityMail>());
builder.Services.AddScoped<SchoolChannelAccess>();
builder.Services.AddScoped<ExamGradeQueries>();
builder.Services.AddScoped<AcademicMonitoringQueries>();
builder.Services.AddScoped<StudentPromotionPlan>();
builder.Services.AddScoped<SubmissionRequestLimit>();
builder.Services.AddOptions<SubmissionUploadLimits>().BindConfiguration("Orbit:SubmissionUploads")
    .Validate(limits => limits.FileCount is >= 1 and <= 10 && limits.FileBytes > 0 &&
        limits.FileBytes <= limits.TotalBytes && limits.TotalBytes < limits.RequestBytes && limits.RequestBytes <= SubmissionUploadLimits.MaxRequestBytes)
    .ValidateOnStart();
builder.Services.AddAntiforgery(options => options.HeaderName = "RequestVerificationToken");
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("account-recovery", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(15) }));
    options.AddPolicy("contact", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error/500");
    app.UseHsts();
}

app.UseStaticFiles();
// Branded 403/404/429/500 pages for browser requests. The status code is preserved; API clients keep their bare status.
app.UseWhen(context => !context.Request.Path.StartsWithSegments("/api"),
    branch => branch.UseStatusCodePagesWithReExecute("/error/{0}"));
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true &&
        context.Items.ContainsKey(typeof(OrbitUser)) &&
        !string.Equals(context.Request.Path, "/account/change-password", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(context.Request.Path, "/logout", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.Redirect("/account/change-password");
        return;
    }
    await next();
});
app.UseAuthorization();
app.MapControllers();
app.Run();
