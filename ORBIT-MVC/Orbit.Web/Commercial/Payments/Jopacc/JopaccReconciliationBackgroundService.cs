using Microsoft.Extensions.Options;

namespace Orbit.Web.Commercial.Payments.Jopacc;

/// <summary>Same pattern as Orbit.Web.Data.SchoolAnnouncementPublisher - a timer loop that opens its own DI
/// scope each pass. Only ever registered when the JoPACC Sandbox provider is actually selected (see
/// CommercialServiceRegistration) - it does nothing, and is never even started, otherwise.</summary>
public sealed class JopaccReconciliationBackgroundService(
    IServiceScopeFactory scopes, IOptions<JopaccOptions> options, ILogger<JopaccReconciliationBackgroundService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(5, options.Value.ReconciliationIntervalSeconds)));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var reconciler = scope.ServiceProvider.GetRequiredService<JopaccPendingPaymentReconciler>();
                await reconciler.ReconcileOnceAsync(DateTimeOffset.UtcNow, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error)
            {
                logger.LogError(error, "JoPACC pending-payment reconciliation pass failed");
            }
            if (!await timer.WaitForNextTickAsync(stoppingToken)) break;
        }
    }
}
