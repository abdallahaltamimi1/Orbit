using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Orbit.Web.Commercial.Payments;
using Orbit.Web.Commercial.Payments.Jopacc;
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

        // The one place a real gateway replaces the simulated one: configuration selects which IPaymentProvider
        // implementation is registered. Nothing else in the commercial system references either concrete type
        // directly - every caller only ever sees IPaymentProvider. PaymentProviderSelection fails closed: the
        // simulated provider (which approves every payment) is only allowed in Development and the isolated
        // AreaMigrationTest environment; anywhere else an unset value switches online checkout off.
        var providerName = PaymentProviderSelection.Resolve(configuration["Orbit:Commercial:PaymentProvider"], environment);
        if (providerName == PaymentProviderSelection.JopaccSandbox)
        {
            // Defense in depth: even if this were ever misconfigured in Production, registration itself refuses
            // to proceed - the same "refuse, don't silently fall back" rule the database guards in
            // OrbitAuthentication already use. Production online payments stay disabled (UnavailablePaymentProvider)
            // until a real, documented go-live decision replaces this whole guard.
            if (!environment.IsEnvironment("AreaMigrationTest") ||
                !Data.OrbitAuthentication.IsIsolatedJopaccSandbox(
                    configuration["Orbit:AreaMigrationTest:Database"], configuration["Orbit:AreaMigrationTest:SqlInstance"]))
                throw new InvalidOperationException(
                    "The JoPACC Sandbox payment provider requires its exact isolated AreaMigrationTest database and LocalDB instance.");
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
        else if (providerName == PaymentProviderSelection.Simulated)
        {
            services.AddScoped<IPaymentProvider, SimulatedPaymentProvider>();
        }
        else
        {
            // No real provider configured outside development: checkout is refused before any payment starts.
            services.AddScoped<IPaymentProvider, UnavailablePaymentProvider>();
        }

        services.AddScoped<CommercialCheckoutService>();
        services.AddScoped<CommercialSubscriptionLifecycleService>();
        return services;
    }
}
