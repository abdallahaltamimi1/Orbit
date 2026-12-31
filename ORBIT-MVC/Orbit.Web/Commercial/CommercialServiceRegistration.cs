using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Orbit.Web.Commercial.Payments;
using Orbit.Web.Commercial.Payments.Jopacc;
using Orbit.Web.Commercial.Payments.PayPal;
using Orbit.Web.Commercial.Payments.Simulation;

namespace Orbit.Web.Commercial;

public static class CommercialServiceRegistration
{
    public static IServiceCollection AddOrbitCommercialSystem(this IServiceCollection services,
        IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddScoped<Data.SubscriptionActivationService>();
        services.AddScoped<CommercialExtensionService>();
        services.AddScoped<CommercialOrderService>();
        services.AddScoped<CommercialInvoiceService>();
        services.AddScoped<CommercialRefundService>();
        services.AddScoped<CommercialAdminConfigService>();
        services.AddScoped<CommercialCurrencyRateService>();
        services.AddScoped<AiCreditLedgerService>();

        // Configuration selects which IPaymentProvider implementations are registered (one, or a comma-separated list of
        // real ones). Nothing else in the commercial system references a concrete type: callers use PaymentProviders.
        // PaymentProviderSelection fails closed: the simulated provider and the sandboxes are never available in
        // Production, where an unset value switches online checkout off.
        var online = 0;
        foreach (var providerName in PaymentProviderSelection.ResolveAll(configuration["Orbit:Commercial:PaymentProvider"], environment))
            switch (providerName)
            {
                case PaymentProviderSelection.PayPalSandbox: if (AddPayPalSandbox(services, configuration, environment)) online++; break;
                case PaymentProviderSelection.JopaccSandbox: AddJopaccSandbox(services, configuration, environment); online++; break;
                case PaymentProviderSelection.Simulated: services.AddScoped<IPaymentProvider, SimulatedPaymentProvider>(); online++; break;
            }
        // No usable provider: checkout is refused before any payment starts. It never falls back to the simulated one.
        if (online == 0) services.AddScoped<IPaymentProvider, UnavailablePaymentProvider>();
        services.AddScoped<PaymentProviders>();

        services.AddScoped<CommercialCheckoutService>();
        services.AddScoped<CommercialSubscriptionLifecycleService>();
        return services;
    }

    /// <summary>False when PayPal is selected but this computer has no readable credential file. ORBIT then starts without online payment.</summary>
    private static bool AddPayPalSandbox(IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var section = configuration.GetSection("Orbit:Commercial:PayPal");
        var settings = section.Get<PayPalOptions>() ?? new PayPalOptions();
        services.Configure<PayPalOptions>(section);
        if (string.IsNullOrWhiteSpace(settings.ClientId) && string.IsNullOrWhiteSpace(settings.Secret) &&
            environment.IsDevelopment() && !string.IsNullOrWhiteSpace(settings.CredentialFile))
        {
            if (PayPalCredentialFile.Read(settings.CredentialFile) is not { } stored)
            {
                Console.Error.WriteLine("PayPal Sandbox is off: its credential file is missing or belongs to another Windows account. Run Set-PayPalSandbox.ps1 and start ORBIT again.");
                return false;
            }
            (settings.ClientId, settings.Secret) = stored;
            services.PostConfigure<PayPalOptions>(options => (options.ClientId, options.Secret) = stored);
        }
        settings.Validate(environment);
        services.AddSingleton<PayPalTokenCache>();
        services.AddHttpClient<PayPalApiClient>((provider, client) =>
        {
            var options = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<PayPalOptions>>().Value;
            client.BaseAddress = options.ApiBase;
            client.Timeout = TimeSpan.FromSeconds(Math.Clamp(options.TimeoutSeconds, 5, 60));
        }).RedactLoggedHeaders(["Authorization"]);
        services.AddScoped<IPaymentProvider, PayPalSandboxPaymentProvider>();
        return true;
    }

    private static void AddJopaccSandbox(IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        // Defense in depth: registration itself refuses anything but the approved sandbox databases, the same "refuse,
        // don't silently fall back" rule OrbitAuthentication uses. Production stays impossible.
        var allowed = environment.IsEnvironment("AreaMigrationTest")
            ? Data.OrbitAuthentication.IsJopaccSandboxDatabase(
                configuration["Orbit:AreaMigrationTest:Database"], configuration["Orbit:AreaMigrationTest:SqlInstance"])
            : environment.IsDevelopment() && Data.OrbitAuthentication.IsJopaccSandboxDatabase(
                configuration["Orbit:DevelopmentDatabase"], "localhost");
        if (!allowed)
            throw new InvalidOperationException(
                "The JoPACC Sandbox payment provider requires the local development database or an approved isolated one.");
        services.Configure<JopaccOptions>(configuration.GetSection("Orbit:Commercial:Jopacc"));
        services.AddHttpClient<JopaccApiClient>((provider, client) =>
        {
            var options = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<JopaccOptions>>().Value;
            if (string.IsNullOrWhiteSpace(options.BaseUrl))
                throw new InvalidOperationException("Orbit:Commercial:Jopacc:BaseUrl is not configured.");
            client.BaseAddress = new Uri(options.BaseUrl);
            client.Timeout = TimeSpan.FromSeconds(Math.Max(1, options.TimeoutSeconds));
        });
        services.AddScoped<IPaymentProvider, JopaccSandboxPaymentProvider>();
        services.AddScoped<JopaccPendingPaymentReconciler>();
        services.AddHostedService<JopaccReconciliationBackgroundService>();
    }
}
