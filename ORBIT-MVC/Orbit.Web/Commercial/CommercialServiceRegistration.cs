using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Commercial.Payments;
using Orbit.Web.Commercial.Payments.Simulation;

namespace Orbit.Web.Commercial;

public static class CommercialServiceRegistration
{
    public static IServiceCollection AddOrbitCommercialSystem(this IServiceCollection services)
    {
        services.AddScoped<Data.SubscriptionActivationService>();
        services.AddScoped<CommercialExtensionService>();
        services.AddScoped<CommercialOrderService>();
        services.AddScoped<CommercialInvoiceService>();
        services.AddScoped<CommercialRefundService>();
        services.AddScoped<CommercialAdminConfigService>();
        services.AddScoped<AiCreditLedgerService>();
        // The one place a real gateway replaces the simulated one later: register a real IPaymentProvider
        // implementation here instead. Nothing else in the commercial system references the simulated type.
        services.AddScoped<IPaymentProvider, SimulatedPaymentProvider>();
        services.AddScoped<CommercialCheckoutService>();
        services.AddScoped<CommercialSubscriptionLifecycleService>();
        return services;
    }
}
