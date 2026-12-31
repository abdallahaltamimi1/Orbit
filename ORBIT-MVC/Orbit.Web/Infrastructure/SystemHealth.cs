using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Jobs;
using Orbit.Web.Commercial.Payments;
using Orbit.Web.Data;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Infrastructure;

/// <param name="Status">Healthy: confirmed now or in the last 24 hours. Unhealthy: off, not set up or failing. Unknown: set up, but nothing confirms it.</param>
/// <param name="Facts">Label and value pairs. They never hold an address, a key, a person or the text of a request.</param>
public sealed record ServiceHealth(string Name, string Icon, string Status, string Summary, IReadOnlyList<(string Label, string Value)> Facts);

public sealed record TechnicalError(DateTimeOffset At, string Source, string Subject, string Problem);

public sealed record SystemHealthView(IReadOnlyList<ServiceHealth> Ai, IReadOnlyList<ServiceHealth> Services, IReadOnlyList<TechnicalError> Errors);

/// <summary>
/// What the System Health page shows about the services around ORBIT. It never asks a model anything. The only live call is to the local Ollama server, for
/// its version and its list of installed models. NVIDIA, the mail server and the payment providers are never contacted: their state comes from the
/// settings and from what ORBIT recorded when they were last really used.
/// </summary>
public sealed class SystemHealth(OrbitIdentityContext db, AiHealthService ollama, AiFeatureService features, IOptions<AiOptions> ai, IOptions<AiJobOptions> jobs,
    IConfiguration configuration, ISecurityMail mail, PaymentProviders payments, RecentErrors recentErrors, ILogger<SystemHealth> log)
{
    public const string Healthy = "Healthy", Unavailable = "Unhealthy", NotVerified = "Unknown";
    private static readonly TimeSpan Recent = TimeSpan.FromHours(24), OllamaWait = TimeSpan.FromSeconds(3), StuckInLine = TimeSpan.FromMinutes(30);
    private const int ErrorDays = 30, ErrorRows = 20;

    // Answers of a job that are decisions or limits, not technical faults.
    private static readonly string[] NotTechnical = ["Rejected", "NoSources", "NoRelevantSources", "CustomNoSources", "SourcesChanged", "SourcesUnavailable",
        "QuotaClosed", "InsufficientCredits", "Limit", "Invalid", "NotFound", "AccessChanged", "AssignmentMismatch", "GradeMismatch", "InvalidCurriculum",
        "TextbookNotApproved", "SchoolMaterialPrivate", "PersonalDetails", "ExternalNotAllowed", "ConsentNeeded", "SchoolMaterialsOnly", "SchoolSourcesChanged"];
    private static readonly string[] FailedRequests = ["ProviderUnavailable", "Timeout", "ModelMissing", "Error"];

    public async Task<SystemHealthView> ReadAsync(CancellationToken ct)
    {
        var enabled = ollama.Describe().MasterEnabled;
        var local = OllamaAsync(ct);   // waits for the network while the database is read
        var hosted = await PartAsync("NVIDIA", "sparkles", () => NvidiaAsync(enabled, ct), ct);
        var queue = await PartAsync(Say("مهام الذكاء الاصطناعي", "AI jobs"), "clock", () => JobsAsync(enabled, ct), ct);
        var services = new List<ServiceHealth> { Mail() };
        foreach (var provider in payments.All)
            services.Add(await PartAsync(PaymentName(provider.ProviderName), "card", () => PaymentAsync(provider.ProviderName, ct), ct));
        List<TechnicalError> errors = [];
        try { errors = await ErrorsAsync(ct); }
        catch (Exception error) when (!ct.IsCancellationRequested) { log.LogWarning("The recorded errors could not be read: {Error}", error.GetType().Name); }
        return new([await local, hosted, queue], services, errors);
    }

    /// <summary>One part that cannot be read is shown as not verified. The rest of the page stays useful.</summary>
    private async Task<ServiceHealth> PartAsync(string name, string icon, Func<Task<ServiceHealth>> read, CancellationToken ct)
    {
        try { return await read(); }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("The recorded state of a service could not be read: {Error}", error.GetType().Name);
            return new(name, icon, NotVerified, Say("تعذّرت قراءة السجلات الآن.", "Its records could not be read now."), []);
        }
    }

    private async Task<ServiceHealth> OllamaAsync(CancellationToken ct)
    {
        const string name = "Ollama", icon = "sparkles";
        var settings = ollama.Describe();
        List<(string, string)> facts = [(Say("نموذج المحادثة", "Chat model"), settings.ChatModel)];
        // Any other default provider is a hosted one, and a health page must not contact it.
        if (!string.Equals(ai.Value.Providers.Chat, AiProviderOptions.OllamaName, StringComparison.OrdinalIgnoreCase))
            return new(name, icon, NotVerified, Say("ليس المزوّد الافتراضي، لذلك لم يُفحص.", "It is not the default provider, so it was not checked."), facts);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(OllamaWait);
        AiHealthReport? report = null;
        try { report = await ollama.CheckAsync(wait.Token); }
        catch (Exception) when (!ct.IsCancellationRequested) { /* no answer in time: shown as unavailable */ }
        if (report is not { Reachable: true })
            return new(name, icon, Unavailable, Say("الخادم المحلي لا يستجيب.", "The local server does not answer."), facts);
        if (report.Version is { } version) facts.Add((Say("الإصدار", "Version"), version));
        facts.Add((Say("النماذج المثبّتة", "Installed models"), report.InstalledModelCount.ToString()));
        if (!report.ChatModelInstalled) return new(name, icon, Unavailable, Say("الخادم يعمل، لكن نموذج المحادثة غير مثبّت.", "The server runs, but the chat model is not installed."), facts);
        if (report.EmbeddingModelInstalled == false) return new(name, icon, Unavailable, Say("الخادم يعمل، لكن نموذج البحث غير مثبّت.", "The server runs, but the search model is not installed."), facts);
        return new(name, icon, Healthy, Say("الخادم يستجيب والنماذج المطلوبة مثبّتة.", "The server answers and the required models are installed."), facts);
    }

    private async Task<ServiceHealth> NvidiaAsync(bool enabled, CancellationToken ct)
    {
        const string name = "NVIDIA", icon = "sparkles";
        var options = ai.Value.Providers;
        // The database, not the engine's list: that list is brought up to date by the next AI request.
        var textbooks = (await Orbit.Web.Ai.HostedTextbooks.ReadAsync(db, ct)).Count(x => x.Value.External);
        var used = options.Hosted.Where(x => x.Key.StartsWith("nvidia", StringComparison.OrdinalIgnoreCase) && !x.Value.EvaluationOnly).ToList();
        if (used.Count == 0) return new(name, icon, Unavailable, Say("غير مُعدّ.", "Not set up."), []);
        var models = used.Select(x => x.Value.Model).ToList();
        var routes = options.Routes.Count(route => used.Any(x => x.Key.Equals(route.Value, StringComparison.OrdinalIgnoreCase)));
        var last = await db.Set<AiUsageRecord>().AsNoTracking().Where(x => x.Model != null && models.Contains(x.Model)).MaxAsync(x => (DateTimeOffset?)x.At, ct);
        List<(string, string)> facts =
        [
            (Say("النموذج", "Model"), string.Join(", ", models)),
            (Say("المهام الموجّهة إليه", "Tasks sent to it"), routes.ToString()),
            (Say("يفهم أسئلة المساعد", "Reads the assistant's questions"), used.Any(x => x.Key == configuration["Orbit:Ai:Assistant:Provider"]) ? Say("نعم", "Yes") : Say("لا", "No")),
            (Say("متاح لـ", "Open to"), options.HostedAccess.Count == 0 ? Say("لا أحد", "Nobody")
                : string.Join(Say("، ", ", "), options.HostedAccess.Keys.Select(role => role == "Teacher" ? Say("كل المعلمين", "All teachers") : Say("كل الطلبة", "All students")))),
            (Say("الكتب المعتمدة لـ NVIDIA", "Textbooks approved for NVIDIA"), options.HostedTextbookTransmissionApproved ? Say("كل المنهاج", "The whole curriculum") : textbooks.ToString()),
            (Say("آخر إجابة مسجلة", "Last recorded answer"), When(last))
        ];
        if (!enabled || !options.HostedAllowed) return new(name, icon, Unavailable, Say("موقوف في الإعدادات.", "Switched off in the settings."), facts);
        // Only whether a key exists is read here. Its value goes nowhere.
        if (used.All(x => string.IsNullOrWhiteSpace(configuration[x.Value.ApiKeySetting])))
            return new(name, icon, Unavailable, Say("لا يوجد مفتاح، فتُرفض دروس المعلمين وجلسات المعلم الذكي.", "No key, so teacher lessons and tutor sessions are refused."), facts);
        if (!options.HostedTextbookTransmissionApproved && textbooks == 0)
            return new(name, icon, Unavailable, Say("لا يوجد كتاب يشمل اعتماده NVIDIA، فتكون دروس المعلمين دروسًا عامة غير مستندة إلى كتاب، وتُرفض جلسات المعلم الذكي. حدّث اعتماد الكتاب من صفحة الكتب في قاعدة المعرفة.", "No textbook is approved for NVIDIA, so teacher lessons are general lessons without a textbook, and tutor sessions are refused. Update the approval of a book on the textbooks page of the knowledge base."), facts);
        return IsRecent(last)
            ? new(name, icon, Healthy, Say("أجاب خلال آخر 24 ساعة.", "It answered in the last 24 hours."), facts)
            : new(name, icon, NotVerified, Say("مُعدّ، ولا توجد إجابة حديثة تؤكد عمله. هذه الصفحة لا تتصل به.", "Set up, but no recent answer confirms it. This page never contacts it."), facts);
    }

    private async Task<ServiceHealth> JobsAsync(bool enabled, CancellationToken ct)
    {
        var name = Say("مهام الذكاء الاصطناعي", "AI jobs");
        const string icon = "clock";
        var now = DateTimeOffset.UtcNow;
        DateTimeOffset week = now.AddDays(-7), late = now - StuckInLine, stale = now - jobs.Value.StaleAfter;
        var rows = db.Set<AiJob>().AsNoTracking();
        var waiting = await rows.CountAsync(x => x.Status == AiJobStatus.Queued, ct);
        var running = await rows.CountAsync(x => x.Status == AiJobStatus.Running, ct);
        // A long line behind a running job is normal. A line that nothing works on, or a job without a heartbeat, is not.
        var stuck = await rows.AnyAsync(x => x.Status == AiJobStatus.Running && (x.HeartbeatAt ?? x.StartedAt ?? x.CreatedAt) < stale, ct)
            || running == 0 && await rows.AnyAsync(x => x.Status == AiJobStatus.Queued && x.CreatedAt < late, ct);
        var last = await rows.Where(x => x.Status == AiJobStatus.Completed).MaxAsync(x => x.FinishedAt, ct);
        List<(string, string)> facts =
        [
            (Say("بالانتظار", "Waiting"), waiting.ToString()), (Say("قيد التنفيذ", "Running"), running.ToString()),
            (Say("اكتملت خلال 7 أيام", "Completed in 7 days"), (await rows.CountAsync(x => x.Status == AiJobStatus.Completed && x.FinishedAt >= week, ct)).ToString()),
            (Say("لم تكتمل خلال 7 أيام", "Failed in 7 days"), (await rows.CountAsync(x => x.Status == AiJobStatus.Failed && x.FinishedAt >= week, ct)).ToString()),
            (Say("آخر مهمة مكتملة", "Last completed job"), When(last))
        ];
        foreach (var row in await features.ListAsync(ct)) facts.Add((FeatureName(row.Feature.ToString()), row.IsEffectivelyOn ? Say("مفعّلة", "On") : Say("موقوفة", "Off")));
        if (!enabled) return new(name, icon, Unavailable, Say("الذكاء الاصطناعي موقوف في الإعدادات.", "AI is switched off in the settings."), facts);
        if (stuck) return new(name, icon, Unavailable, Say("توجد مهمة متوقفة.", "A job is stuck."), facts);
        return running > 0 || IsRecent(last)
            ? new(name, icon, Healthy, Say("المهام تعمل دون توقف.", "Jobs are being processed."), facts)
            : new(name, icon, NotVerified, Say("لا توجد مهمة متوقفة، ولا مهمة مكتملة خلال آخر 24 ساعة.", "Nothing is stuck, and no job completed in the last 24 hours."), facts);
    }

    private ServiceHealth Mail()
    {
        var name = Say("البريد الإلكتروني", "Email");
        const string icon = "mail";
        if (!mail.Available) return new(name, icon, Unavailable, Say("غير مُعدّ، فلا تُرسل أي رسالة.", "Not set up, so no message is sent."), []);
        if (mail is not SecurityMail { UsesServer: true } server)
            return new(name, icon, NotVerified, Say("وضع الاختبار: تُحفظ الرسائل في مجلد ولا تُرسل.", "Test mode: messages are saved to a folder and not sent."), []);
        List<(string, string)> facts = [(Say("آخر محاولة منذ تشغيل التطبيق", "Last attempt since the app started"), When(server.LastDelivery?.At))];
        return server.LastDelivery switch
        {
            null => new(name, icon, NotVerified, Say("مُعدّ، ولم تُرسل أي رسالة منذ تشغيل التطبيق.", "Set up, but no message was sent since the app started."), facts),
            { Accepted: true } => new(name, icon, Healthy, Say("قبل خادم البريد آخر رسالة.", "The mail server accepted the last message."), facts),
            _ => new(name, icon, Unavailable, Say("فشل إرسال آخر رسالة.", "The last message could not be sent."), facts)
        };
    }

    private async Task<ServiceHealth> PaymentAsync(string provider, CancellationToken ct)
    {
        var name = PaymentName(provider);
        const string icon = "card";
        if (provider == PaymentProviderSelection.Unavailable) return new(name, icon, Unavailable, Say("الدفع الإلكتروني غير مُعدّ.", "Online payment is not set up."), []);
        var week = DateTimeOffset.UtcNow.AddDays(-7);
        var rows = db.Set<CommercialPayment>().AsNoTracking().Where(x => x.Provider == provider);
        var last = await rows.Where(x => x.Status == "Succeeded").MaxAsync(x => x.CompletedAt, ct);
        List<(string, string)> facts =
        [
            (Say("آخر دفعة ناجحة", "Last successful payment"), When(last)),
            (Say("بانتظار الإكمال", "Pending"), (await rows.CountAsync(x => x.Status == "Pending", ct)).ToString()),
            (Say("فشلت خلال 7 أيام", "Failed in 7 days"), (await rows.CountAsync(x => x.Status == "Failed" && x.CreatedAt >= week, ct)).ToString())
        ];
        if (provider == PaymentProviderSelection.Simulated) return new(name, icon, Healthy, Say("محاكاة داخل ORBIT، دون أموال حقيقية.", "A simulation inside ORBIT, without real money."), facts);
        return IsRecent(last)
            ? new(name, icon, Healthy, Say("نجحت دفعة تجريبية خلال آخر 24 ساعة.", "A sandbox payment succeeded in the last 24 hours."), facts)
            : new(name, icon, NotVerified, Say("مُعدّ في الوضع التجريبي، ولا توجد دفعة حديثة تؤكد عمله.", "Set up in sandbox mode, but no recent payment confirms it."), facts);
    }

    private async Task<List<TechnicalError>> ErrorsAsync(CancellationToken ct)
    {
        var since = DateTimeOffset.UtcNow.AddDays(-ErrorDays);
        var failedJobs = await db.Set<AiJob>().AsNoTracking()
            .Where(x => x.Status == AiJobStatus.Failed && x.FinishedAt >= since && (x.ErrorCode == null || !NotTechnical.Contains(x.ErrorCode)))
            .OrderByDescending(x => x.FinishedAt).Take(ErrorRows).Select(x => new { At = x.FinishedAt!.Value, x.Kind, x.ErrorCode }).ToListAsync(ct);
        var failedRequests = await db.Set<AiUsageRecord>().AsNoTracking().Where(x => x.At >= since && FailedRequests.Contains(x.Status))
            .OrderByDescending(x => x.At).Take(ErrorRows).Select(x => new { x.At, x.Task, x.Status }).ToListAsync(ct);
        var failedPayments = await db.Set<CommercialPayment>().AsNoTracking().Where(x => x.Status == "Failed" && x.CreatedAt >= since)
            .OrderByDescending(x => x.CreatedAt).Take(ErrorRows).Select(x => new { At = x.CompletedAt ?? x.CreatedAt, x.Provider }).ToListAsync(ct);
        return recentErrors.List().Select(x => new TechnicalError(x.At, Say("التطبيق", "Application"), x.Area, x.Error))
            .Concat(failedJobs.Select(x => new TechnicalError(x.At, Say("مهمة ذكاء اصطناعي", "AI job"), x.Kind, Problem(x.ErrorCode))))
            .Concat(failedRequests.Select(x => new TechnicalError(x.At, Say("طلب ذكاء اصطناعي", "AI request"), x.Task, Problem(x.Status))))
            .Concat(failedPayments.Select(x => new TechnicalError(x.At, Say("الدفع", "Payment"), PaymentName(x.Provider), Say("لم تكتمل الدفعة", "The payment failed"))))
            .OrderByDescending(x => x.At).Take(ErrorRows).ToList();
    }

    private static string Problem(string? code) => code switch
    {
        "Timeout" => Say("انتهت المهلة", "Timed out"),
        "ProviderUnavailable" => Say("خدمة النموذج لم تستجب", "The model service did not answer"),
        "ProviderKey" => Say("المفتاح ناقص أو مرفوض", "The key is missing or was refused"),
        "ProviderBusy" => Say("حد الطلبات لدى الخدمة", "The service limited the requests"),
        "ModelMissing" => Say("النموذج غير مثبّت", "The model is not installed"),
        "InvalidModelOutput" or "LessonIncomplete" => Say("إجابة النموذج غير صالحة", "The model's answer was not usable"),
        "Interrupted" => Say("توقف التطبيق أثناء التنفيذ", "The app stopped while it ran"),
        null or "" or "Error" => Say("خطأ غير متوقع", "Unexpected error"),
        _ => code
    };

    private static string FeatureName(string feature) => feature switch
    {
        "Chatbot" => Say("المساعد العائم", "Floating chatbot"),
        "StudentLearning" => Say("تعلّم الطلبة", "Student AI learning"),
        "TeacherLessonStudio" => Say("استوديو دروس المعلم", "Teacher lesson studio"),
        "SchoolWorkspace" => Say("مساحة المدرسة", "School AI workspace"),
        _ => feature
    };

    private static string PaymentName(string provider) => provider switch
    {
        PaymentProviderSelection.PayPalSandbox => Say("الدفع: PayPal (تجريبي)", "Payments: PayPal (sandbox)"),
        PaymentProviderSelection.JopaccSandbox => Say("الدفع: JoPACC (تجريبي)", "Payments: JoPACC (sandbox)"),
        PaymentProviderSelection.Simulated => Say("الدفع: محاكاة", "Payments: simulation"),
        PaymentProviderSelection.Unavailable => Say("الدفع", "Payments"),
        _ => provider
    };

    private static bool IsRecent(DateTimeOffset? at) => at >= DateTimeOffset.UtcNow - Recent;
    private static string When(DateTimeOffset? at) => at is { } time ? time.UtcDateTime.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + " UTC" : Say("لا يوجد", "None");

    /// <summary>When this process started, for the page.</summary>
    public static DateTimeOffset StartedAt { get; } = Process.GetCurrentProcess().StartTime.ToUniversalTime();
}

/// <summary>
/// The last errors the application logged since it started, kept in memory for the health page. Only the time, the part of the program and the kind of
/// exception are kept. The message is left out on purpose, because it can name a person or hold a value.
/// </summary>
public sealed class RecentErrors : ILoggerProvider
{
    private const int Kept = 20;
    private readonly Queue<Entry> entries = new();

    public sealed record Entry(DateTimeOffset At, string Area, string Error);

    public IReadOnlyList<Entry> List() { lock (entries) return entries.Reverse().ToList(); }
    public ILogger CreateLogger(string categoryName) => new Writer(this, categoryName[(categoryName.LastIndexOf('.') + 1)..]);
    public void Dispose() { }

    private void Add(Entry entry)
    {
        lock (entries)
        {
            entries.Enqueue(entry);
            if (entries.Count > Kept) entries.Dequeue();
        }
    }

    private sealed class Writer(RecentErrors owner, string area) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level is LogLevel.Error or LogLevel.Critical;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            // A visitor who closed the page is not a fault.
            if (IsEnabled(level) && exception is not OperationCanceledException) owner.Add(new(DateTimeOffset.UtcNow, area, exception?.GetType().Name ?? id.Name ?? level.ToString()));
        }
    }
}
