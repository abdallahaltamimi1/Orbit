using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Chat;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Orbit.Web.Data;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Ai;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Knowledge;

namespace Orbit.Web.Ai;

/// <summary>The "Orbit:Ai:Enabled" master switch. It is false unless somebody turns it on in configuration.</summary>
public sealed class AiFeatureOptions
{
    public bool Enabled { get; set; }
}

/// <summary>
/// Answers one question: "may AI features be offered right now?". Every future AI page, menu item and chatbot widget must
/// ask this gate first and behave as if the feature does not exist (HTTP 404, no menu entry) while it says no.
/// </summary>
public sealed class AiFeatureGate(IOptions<AiFeatureOptions> options)
{
    public bool IsEnabled => options.Value.Enabled;
}

/// <summary>
/// Checks the AI settings at application start-up, but only when AI is switched on. A wrong value then stops the
/// application immediately with a clear message, instead of failing later in front of a student. The upper limits are
/// "resource limits from day one": a typing mistake cannot ask the server for hours of generation or huge prompts.
/// </summary>
public sealed class AiOptionsValidator(IOptions<AiFeatureOptions> feature) : IValidateOptions<AiOptions>
{
    public ValidateOptionsResult Validate(string? name, AiOptions options)
    {
        if (!feature.Value.Enabled) return ValidateOptionsResult.Success;

        var problems = new List<string>();
        var ollama = options.Ollama;
        var rag = options.Rag;

        if (!Uri.TryCreate(ollama.BaseUrl, UriKind.Absolute, out var url) ||
            (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
            problems.Add("Orbit:Ai:Ollama:BaseUrl must be an absolute http or https address.");
        else if (url.UserInfo.Length > 0)
            problems.Add("Orbit:Ai:Ollama:BaseUrl must not contain a user name or password. Credentials never belong in configuration.");

        foreach (var entry in ollama.TrustedLocalHosts)
            if (Orbit.Ai.Security.ProviderLocality.EntryProblem(entry) is { } trustProblem) problems.Add("Orbit:Ai:Ollama:TrustedLocalHosts: " + trustProblem + ".");
        if (string.IsNullOrWhiteSpace(ollama.ChatModel)) problems.Add("Orbit:Ai:Ollama:ChatModel is required.");
        if (ollama.MaxConcurrentRequests is < 1 or > 8) problems.Add("Orbit:Ai:Ollama:MaxConcurrentRequests must be between 1 and 8.");
        if (ollama.ChatTimeout < TimeSpan.FromSeconds(1) || ollama.ChatTimeout > TimeSpan.FromMinutes(15))
            problems.Add("Orbit:Ai:Ollama:ChatTimeout must be between 1 second and 15 minutes.");
        if (ollama.EmbedTimeout < TimeSpan.FromSeconds(1) || ollama.EmbedTimeout > TimeSpan.FromMinutes(5))
            problems.Add("Orbit:Ai:Ollama:EmbedTimeout must be between 1 second and 5 minutes.");
        if (ollama.ContextTokens is < 512 or > 32768) problems.Add("Orbit:Ai:Ollama:ContextTokens must be between 512 and 32768.");
        if (ollama.MaxOutputTokens is < 16 or > 4096) problems.Add("Orbit:Ai:Ollama:MaxOutputTokens must be between 16 and 4096.");
        // Step 5: provider selection. Names only (no secrets live in these options). Anything other than the built-in local "ollama" may send
        // prompts off the server, so it needs the explicit HostedAllowed switch; textbook passages additionally need HostedTextbookTransmissionApproved
        // (enforced per request by the engine).
        var providers = options.Providers;
        foreach (var (setting, provider) in new[] { ("Orbit:Ai:Providers:Chat", providers.Chat) }
                     .Concat(providers.Routes.Select(route => ($"Orbit:Ai:Providers:Routes:{route.Key}", route.Value))))
        {
            if (string.IsNullOrWhiteSpace(provider) || !System.Text.RegularExpressions.Regex.IsMatch(provider, "^[a-z][a-z0-9-]{1,30}$"))
                problems.Add($"{setting} must be a provider name such as 'ollama' (lower-case letters, digits and '-').");
            else if (provider != AiProviderOptions.OllamaName && !providers.HostedAllowed)
                problems.Add($"{setting} selects '{provider}'. Providers other than the local 'ollama' need Orbit:Ai:Providers:HostedAllowed=true, which requires approval.");
        }
        // Step 6: hosted entries. No secret may live in these options; ApiKeySetting is the NAME of a user secret / environment variable.
        if (providers.ExternalBudgetUsd < 0) problems.Add("Orbit:Ai:Providers:ExternalBudgetUsd cannot be negative.");
        foreach (var (hostedName, hosted) in providers.Hosted)
        {
            var prefix = $"Orbit:Ai:Providers:Hosted:{hostedName}";
            if (!System.Text.RegularExpressions.Regex.IsMatch(hostedName, "^[a-z][a-z0-9-]{1,30}$") || hostedName == AiProviderOptions.OllamaName)
                problems.Add($"{prefix}: the name must be lower-case letters, digits and '-', and not 'ollama'.");
            if (hosted.Kind is not (HostedProviderOptions.GeminiKind or HostedProviderOptions.OpenAiCompatibleKind))
                problems.Add($"{prefix}:Kind must be 'gemini' or 'openai-compatible'.");
            if (!Uri.TryCreate(hosted.BaseUrl, UriKind.Absolute, out var hostedUrl) || hostedUrl.Scheme != Uri.UriSchemeHttps || hostedUrl.UserInfo.Length > 0 || hostedUrl.Query.Length > 0)
                problems.Add($"{prefix}:BaseUrl must be an https address without credentials or query string.");
            if (string.IsNullOrWhiteSpace(hosted.Model)) problems.Add($"{prefix}:Model is required.");
            if (!System.Text.RegularExpressions.Regex.IsMatch(hosted.ApiKeySetting, "^[A-Za-z_][A-Za-z0-9_:]{2,80}$") ||
                !System.Text.RegularExpressions.Regex.IsMatch(hosted.ApiKeySetting, "(API_?KEY|ApiKey)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                problems.Add($"{prefix}:ApiKeySetting must be the NAME of a user secret or environment variable ending in API_KEY (never the key itself).");
            if (providers.ExternalBudgetUsd == 0 && !hosted.RequireFreeModel)
                problems.Add($"{prefix}:RequireFreeModel must stay true while Orbit:Ai:Providers:ExternalBudgetUsd is 0.");
            if (hosted.Timeout < TimeSpan.FromSeconds(5) || hosted.Timeout > TimeSpan.FromMinutes(15)) problems.Add($"{prefix}:Timeout must be between 5 seconds and 15 minutes.");
            if (hosted.MaxRetries is < 0 or > 3) problems.Add($"{prefix}:MaxRetries must be between 0 and 3.");
            if (hosted.MinRequestIntervalMs is < 0 or > 120000) problems.Add($"{prefix}:MinRequestIntervalMs must be between 0 and 120000.");
            // G1/G2 settings.
            if (hosted.ReasoningEffort is not ("" or "low" or "medium" or "high")) problems.Add($"{prefix}:ReasoningEffort must be empty, low, medium or high.");
            if (hosted.MaxTokensParameter is not ("max_tokens" or "max_completion_tokens")) problems.Add($"{prefix}:MaxTokensParameter must be max_tokens or max_completion_tokens.");
            if (hosted.ReasoningTokenAllowance is < 0 or > 16000) problems.Add($"{prefix}:ReasoningTokenAllowance must be between 0 and 16000.");
            if (hosted.TokensPerMinute is < 0 or > 10_000_000) problems.Add($"{prefix}:TokensPerMinute must be between 0 and 10000000.");
            if (hosted.Headers.Keys.Any(h => h.Contains("auth", StringComparison.OrdinalIgnoreCase) || h.Contains("key", StringComparison.OrdinalIgnoreCase)))
                problems.Add($"{prefix}:Headers may not carry credentials.");
        }
        foreach (var task in providers.Routes.Keys)
            if (!Enum.TryParse<Orbit.Ai.Rag.EducationalTask>(task, ignoreCase: true, out _))
                problems.Add($"Orbit:Ai:Providers:Routes has an unknown task '{task}'.");
        if (rag.TopK is < 1 or > 20) problems.Add("Orbit:Ai:Rag:TopK must be between 1 and 20.");
        if (rag.MaxContextChars is < 500 or > 20000) problems.Add("Orbit:Ai:Rag:MaxContextChars must be between 500 and 20000.");
        if (rag.ChunkTargetChars is < 200 or > 4000) problems.Add("Orbit:Ai:Rag:ChunkTargetChars must be between 200 and 4000.");
        if (rag.ChunkOverlapChars < 0 || rag.ChunkOverlapChars >= rag.ChunkTargetChars)
            problems.Add("Orbit:Ai:Rag:ChunkOverlapChars must be at least 0 and smaller than ChunkTargetChars.");

        return problems.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(problems);
    }
}

public static class AiServiceRegistration
{
    /// <summary>The services behind the Admin AI Management pages (Phase 5.2.3). They are only reachable from /admin/ai/*.</summary>
    private static void AddAdminManagement(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AiIngestionOptions>().BindConfiguration(AiIngestionOptions.SectionName)
            .Validate(o => o.MaxFileBytes is >= 1024 * 1024 and <= 100L * 1024 * 1024 && o.MaxOpenJobs is >= 1 and <= 50 &&
                           o.MaxOpenJobsPerSchool is >= 1 and <= 50 &&
                           o.MaxJobDuration >= TimeSpan.FromMinutes(1) && o.MaxJobDuration <= TimeSpan.FromHours(2),
                "Orbit:Ai:Ingestion limits are out of range (file 1-100 MB, open jobs 1-50, open jobs per school 1-50, job duration 1 minute-2 hours).")
            .ValidateOnStart();

        services.AddScoped<AiAdminAccess>();
        // Phase 5.2.4: the school workspace reuses everything below; only the access check is school-specific.
        services.TryAddScoped<SchoolAccess>();   // Program.cs registers it too; this keeps the AI services self-contained
        services.AddScoped<SchoolAiAccess>();
        services.AddScoped<AiFeatureService>();
        services.AddScoped<AiCurriculumService>();
        // Reads a textbook's table of contents and proposes units and lessons for an admin to review (drafts only; see the service).
        services.AddScoped<AiCurriculumExtractionService>();
        services.AddScoped<AiSourceAdminService>();
        services.AddScoped<AiQuotaService>();
        services.AddScoped<AiUsageReportService>();
        services.AddScoped<AiHealthService>();
        services.AddSingleton<AiUploadStorage>();
        services.AddSingleton<AiIngestionQueue>();
        services.AddScoped<AiIngestionRunner>();

        // The worker needs a database, so it starts only where one is configured (the same rule as the other background services).
        if (configuration["Orbit:DevelopmentDatabase"] is not null || configuration["Orbit:AreaMigrationTest:Database"] is not null)
            services.AddHostedService<AiIngestionWorker>();
    }

    /// <summary>
    /// Background AI jobs (AI Job service): slow generations run outside the web request, with idempotency, cancellation, time limits
    /// and recovery after a restart. Each kind of work is one <see cref="Jobs.IAiJobHandler"/> that reuses its existing workflow service.
    /// </summary>
    private static void AddJobs(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<Jobs.AiJobOptions>().BindConfiguration(Jobs.AiJobOptions.SectionName)
            .Validate(o => o.MaxConcurrentJobs is >= 1 and <= 8 && o.MaxOpenJobsPerUser is >= 1 and <= 20 && o.MaxOpenJobsPerSchool is >= 1 and <= 200 &&
                           o.MaxDuration >= TimeSpan.FromSeconds(1) && o.MaxDuration <= TimeSpan.FromHours(2) &&
                           o.HeartbeatInterval >= TimeSpan.FromMilliseconds(100) && o.StaleAfter > o.HeartbeatInterval * 2 &&
                           o.PollInterval >= TimeSpan.FromMilliseconds(100) && o.PollInterval <= TimeSpan.FromMinutes(5) &&
                           o.MaxAttempts is >= 1 and <= 10 && o.RetentionDays is >= 1 and <= 365,
                "Orbit:Ai:Jobs limits are out of range (concurrent 1-8, open per user 1-20, per school 1-200, duration up to 2 hours, " +
                "StaleAfter more than two heartbeats, attempts 1-10, retention 1-365 days).")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<Jobs.AiJobSignal>();
        services.AddSingleton<Jobs.AiJobProcessor>();
        services.AddScoped<Jobs.AiJobIdentity>();
        services.AddScoped<Jobs.AiJobService>();
        services.AddScoped<Jobs.IAiJobHandler, Jobs.TeacherLessonJobHandler>();
        services.AddScoped<Jobs.IAiJobHandler, Jobs.StudentLessonJobHandler>();
        services.AddScoped<Jobs.IAiJobHandler, Jobs.StudentQuizJobHandler>();
        // Educational video (one more job kind per role): verified lesson scenes -> local narration -> FFmpeg. Off unless Orbit:Ai:Video:Enabled.
        services.AddOptions<Video.VideoOptions>().BindConfiguration(Video.VideoOptions.SectionName)
            .Validate(o => o.Width is >= 320 and <= 1920 && o.Height is >= 240 and <= 1080 && o.MaxScenes is >= 1 and <= 60 &&
                           o.MaxNarrationChars is >= 100 and <= 4000 && !string.IsNullOrWhiteSpace(o.FontName) &&
                           o.Voices.Keys.All(k => k is "ar" or "en") && o.Voices.Values.All(v => v.Engine is "sapi" or "piper" &&
                               v.LengthScale is >= 0.5 and <= 2.0 && v.SentenceSilence is >= 0 and <= 2.0),
                "Orbit:Ai:Video settings are out of range (size up to 1920x1080, 1-60 scenes, voices only for 'ar'/'en' with engine 'sapi' or 'piper', " +
                "LengthScale 0.5-2, SentenceSilence 0-2 s).")
            .ValidateOnStart();
        services.AddSingleton<Video.VideoStorage>();
        services.AddSingleton<Video.FfmpegTool>();
        services.AddSingleton<Video.ISpeechSynthesizer, Video.ConfiguredSpeechSynthesizer>();
        services.AddScoped<Video.LessonVideoRenderer>();
        services.AddScoped<Jobs.IAiJobHandler, Video.TeacherLessonVideoJobHandler>();
        services.AddScoped<Jobs.IAiJobHandler, Video.StudentLessonVideoJobHandler>();
        // Same rule as the ingestion worker: only where a database is configured.
        if (configuration["Orbit:DevelopmentDatabase"] is not null || configuration["Orbit:AreaMigrationTest:Database"] is not null)
            services.AddHostedService<Jobs.AiJobWorker>();
    }

    /// <summary>The floating chatbot (Phase 5.2.5). It reuses the engine, the principal resolver, the quota policy and the usage log registered above.</summary>
    private static void AddChat(IServiceCollection services)
    {
        services.AddOptions<ChatOptions>().BindConfiguration(ChatOptions.SectionName)
            .Validate(o => o.MaxMessageChars is >= 50 and <= 2000 && o.MaxStoredTurns is >= 2 and <= 100 &&
                           o.MaxHistoryMessagesForModel is >= 0 and <= 12 && o.IdleMinutes is >= 1 and <= 240 &&
                           o.MaxAgeMinutes >= o.IdleMinutes && o.MaxAgeMinutes <= 1440 && o.MaxConversationsPerUser is >= 1 and <= 10 &&
                           o.MaxActiveRequests is >= 1 and <= 100 && o.MessagesPerMinute is >= 1 and <= 120,
                "Orbit:Ai:Chat limits are out of range (message 50-2000 characters, history 0-12 messages, idle 1-240 minutes, ...).")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ChatConversationPersistence>();   // durable owner-only copy in ai.ChatConversations (PersistConversations)
        services.AddSingleton<ChatConversationStore>();   // working copy in memory: see ChatConversationStore for the retention rules
        services.AddSingleton<ChatCapacity>();
        services.AddScoped<ChatNavigator>();
        services.AddScoped<AiChatService>();
        AddRecords(services);
    }

    /// <summary>
    /// Role-Based AI: read-only record tools (one class each), the role-to-tool registry and the assistant that routes and words answers.
    /// Off unless Orbit:Ai:Records:Enabled is set, which start-up allows only in Development and AreaMigrationTest (see Program.cs).
    /// </summary>
    private static void AddRecords(IServiceCollection services)
    {
        services.AddOptions<Records.RecordOptions>().BindConfiguration(Records.RecordOptions.SectionName)
            .Validate(o => o.PageSize is >= 5 and <= 50, "Orbit:Ai:Records:PageSize must be between 5 and 50.").ValidateOnStart();
        services.TryAddScoped<SchoolChannelAccess>();
        services.AddScoped<Records.RecordScopes>();
        foreach (var tool in new[]
                 {
                     typeof(Records.PlatformOverviewTool), typeof(Records.PlatformSchoolsTool), typeof(Records.PlatformSchoolSummaryTool), typeof(Records.PlatformAccountsTool), typeof(Records.PlatformSystemTool),
                     typeof(Records.SchoolOverviewTool), typeof(Records.SchoolTeachersTool), typeof(Records.SchoolClassesTool), typeof(Records.SchoolStudentsTool),
                     typeof(Records.SchoolAttendanceTool), typeof(Records.SchoolTimetableTool), typeof(Records.SchoolStudentResultsTool),
                     typeof(Records.TeacherClassesTool), typeof(Records.TeacherScheduleTool), typeof(Records.TeacherLessonPlansTool), typeof(Records.TeacherAssignmentsTool), typeof(Records.TeacherAssignmentRosterTool),
                     typeof(Records.TeacherRosterTool), typeof(Records.TeacherStudentProgressTool),
                     typeof(Records.StudentScheduleTool), typeof(Records.StudentSubjectsTool), typeof(Records.StudentAssignmentsTool), typeof(Records.StudentMaterialsTool),
                     typeof(Records.StudentProgressTool), typeof(Records.StudentLessonsTool)
                 })
            services.AddScoped(typeof(Records.IRecordTool), tool);
        services.AddScoped<Records.RecordToolRegistry>();
        services.AddScoped<Records.RecordAssistant>();
    }

    /// <summary>Start-up guard: records answers may be switched on only in Development and the isolated AreaMigrationTest environment.</summary>
    public static IServiceCollection CheckAiRecordsEnvironment(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        if (configuration.GetValue<bool>(Records.RecordOptions.SectionName + ":Enabled") && !environment.IsDevelopment() && !environment.IsEnvironment("AreaMigrationTest"))
            throw new InvalidOperationException(Records.RecordOptions.SectionName + ":Enabled is permitted only in Development and AreaMigrationTest.");
        return services;
    }

    /// <summary>
    /// Plugs the AI engine into ORBIT. Registering services does NOT expose anything: there are no controllers, pages or
    /// menu items for AI yet, and nothing here contacts Ollama until a request asks for it.
    ///
    /// What gets registered (all through ASP.NET Core dependency injection, the same way as every other ORBIT service):
    ///  * the engine itself (Ollama provider, ingestion, retrieval, RAG) from Orbit.Ai, behind provider-neutral interfaces;
    ///  * SqlServerKnowledgeStore as the engine's IKnowledgeStore, so documents live in ORBIT's SQL Server database;
    ///  * AiPrincipalResolver, which turns the signed-in user into the engine's AiPrincipal;
    ///  * SqlServerAiUsageLog and ClosedAiQuotaPolicy, the usage record and the (for now) fail-closed quota.
    /// </summary>
    public static IServiceCollection AddOrbitAiIntegration(this IServiceCollection services, IConfiguration configuration)
    {
        // The master switch and its gate.
        services.AddOptions<AiFeatureOptions>().BindConfiguration(AiOptions.SectionName);
        services.AddSingleton<AiFeatureGate>();

        // The engine. No store path is given, so the engine's SQLite store is NOT registered; ours is registered below.
        services.AddOrbitAi(configuration);
        services.AddSingleton<IValidateOptions<AiOptions>, AiOptionsValidator>();
        services.AddOptions<AiOptions>().ValidateOnStart();

        // ORBIT-specific parts. Singletons for things that hold no per-request state, scoped for things that use the DbContext.
        services.AddSingleton<IKnowledgeStore, SqlServerKnowledgeStore>();
        services.AddScoped<IAiPrincipalResolver, AiPrincipalResolver>();
        services.AddScoped<IAiUsageLog, SqlServerAiUsageLog>();
        services.AddSingleton<IAiQuotaPolicy, ClosedAiQuotaPolicy>();
        // The other half of entitlement (see IAiUsageConfirmation): a no-op unless CreditAwareAiSetup replaces
        // it, so every AI service can depend on it unconditionally without caring whether credits are wired up.
        services.AddSingleton<IAiUsageConfirmation, NullAiUsageConfirmation>();

        AddAdminManagement(services, configuration);
        AddChat(services);
        services.AddScoped<StudentAiLearningService>();
        services.AddScoped<TeacherStudioService>();
        AddJobs(services, configuration);
        services.AddScoped<TeacherLessonSharing>();
        services.AddSingleton<TeacherStudioExport>();
        // Create Lesson / Prepare Lesson pages: shared entry check, curriculum choices, and the official Word template filler.
        services.AddScoped<TeacherStudioAccess>();
        // Teaching assignments are read through the same service the planner and channels use (Program.cs registers it too; TryAdd keeps one).
        services.TryAddScoped<Orbit.Web.Data.SchoolChannelAccess>();
        services.AddScoped<TeacherLessonCatalog>();
        services.AddSingleton<LessonPreparationTemplate>();
        // Phase 2C: picks lesson-preparation-ar.docx or -en.docx by the draft's saved language and reuses the engine above (no fallback).
        services.AddSingleton<LocalizedPreparationTemplates>();
        services.AddSingleton<LessonPreparationPagination>();
        return services;
    }
}
