using Orbit.Web.Ai;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Commercial;
using Orbit.Web.Data;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
// Localization (LOCALIZATION-CONTRACT.md): .resx resources, Arabic (default) and English, culture chosen by cookie only.
builder.Services.AddLocalization();
builder.Services.AddControllersWithViews()
    .AddViewLocalization()
    .AddDataAnnotationsLocalization(options =>
        options.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(Orbit.Web.Resources.SharedResource)));
builder.Services.Configure<Microsoft.AspNetCore.Builder.RequestLocalizationOptions>(options =>
{
    var cultures = Orbit.Web.Models.OrbitCulture.Supported.Select(code => new System.Globalization.CultureInfo(code)).ToList();
    options.DefaultRequestCulture = new Microsoft.AspNetCore.Localization.RequestCulture(Orbit.Web.Models.OrbitCulture.Default);
    options.SupportedCultures = cultures;
    options.SupportedUICultures = cultures;
    options.RequestCultureProviders = [new Microsoft.AspNetCore.Localization.CookieRequestCultureProvider()];
});
builder.AddOrbitAuthentication();
builder.Services.AddScoped<SchoolAccess>();
builder.Services.AddSingleton<SchoolLogoStorage>();
builder.Services.AddScoped<NotificationWriter>();
builder.Services.AddScoped<SchoolAnnouncementService>();
if (builder.Configuration["Orbit:DevelopmentDatabase"] is not null ||
    builder.Configuration["Orbit:AreaMigrationTest:Database"] is not null)
    builder.Services.AddHostedService<SchoolAnnouncementPublisher>();
builder.Services.AddScoped<NotificationReader>();
builder.Services.AddScoped<SubscriptionEntitlements>();
builder.Services.AddOrbitCommercialSystem(builder.Configuration, builder.Environment);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<PublicationClock>();
builder.Services.AddSingleton<SecurityMail>();
builder.Services.AddSingleton<ISecurityMail>(services => services.GetRequiredService<SecurityMail>());
builder.Services.AddHostedService<SecurityMail>(services => services.GetRequiredService<SecurityMail>());
builder.Services.AddScoped<SchoolChannelAccess>();
builder.Services.AddScoped<LearningMeetingAccess>();
builder.Services.AddScoped<ExamGradeQueries>();
builder.Services.AddScoped<AcademicMonitoringQueries>();
builder.Services.AddScoped<StudentPromotionPlan>();
builder.Services.AddScoped<SubmissionRequestLimit>();
builder.Services.AddOptions<SubmissionUploadLimits>().BindConfiguration("Orbit:SubmissionUploads")
    .Validate(limits => limits.FileCount is >= 1 and <= 10 && limits.FileBytes > 0 &&
        limits.FileBytes <= limits.TotalBytes && limits.TotalBytes < limits.RequestBytes && limits.RequestBytes <= SubmissionUploadLimits.MaxRequestBytes)
    .ValidateOnStart();
// AI engine (Phase 5.2.1/5.2.2). Registration only: nothing is exposed until "Orbit:Ai:Enabled" is true AND a workflow uses it.
builder.Services.AddOrbitAiIntegration(builder.Configuration);
// Local owner use has no commercial quota; this opt-in cannot start outside Development.
builder.Services.AddDevelopmentAiIfRequested(builder.Configuration, builder.Environment);
// Role-Based AI (records answers): may be switched on only in Development and AreaMigrationTest; production keeps it off.
builder.Services.CheckAiRecordsEnvironment(builder.Configuration, builder.Environment);
// Isolated verification stand-ins (allow quota + scripted model): only in the AreaMigrationTest environment, otherwise start-up fails.
builder.Services.AddVerificationAiIfRequested(builder.Configuration, builder.Environment);
// AI Phase 4 step 3: wires AI quota to the commercial AI-credit ledger. Opt-in, isolated-catalog-only (see CreditAwareAiSetup).
builder.Services.AddCreditAwareAiIfRequested(builder.Configuration, builder.Environment);
builder.Services.AddAntiforgery(options => options.HeaderName = "RequestVerificationToken");
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("account-recovery", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(15) }));
    // The chatbot: a limit per signed-in person (falls back to the address), so one person cannot flood the AI service.
    options.AddPolicy("ai-chat", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = Math.Clamp(builder.Configuration.GetValue("Orbit:Ai:Chat:MessagesPerMinute", 20), 1, 120), Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy("contact", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();
app.Services.GetRequiredService<SchoolLogoStorage>().ValidateAndImportLegacy();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error/500");
    app.UseHsts();
}

app.UseStaticFiles();
app.UseRequestLocalization();
// Branded 403/404/429/500 pages for browser requests. The status code is preserved; API clients keep their bare status.
app.UseWhen(context => !context.Request.Path.StartsWithSegments("/api"),
    branch => branch.UseStatusCodePagesWithReExecute("/error/{0}"));
app.UseRouting();
app.UseAuthentication();
// After authentication on purpose: the chatbot limit is per signed-in person, so the limiter must already know who the person is.
app.UseRateLimiter();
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
