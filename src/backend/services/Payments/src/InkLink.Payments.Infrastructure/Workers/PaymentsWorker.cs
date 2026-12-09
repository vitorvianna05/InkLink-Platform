using InkLink.Payments.Application.Notifications;
using InkLink.Payments.Application.Reconciliation;
using InkLink.Payments.Infrastructure.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace InkLink.Payments.Infrastructure.Workers;

public sealed record PaymentsWorkerOptions(TimeSpan NotificationInterval, TimeSpan ReconciliationInterval);

/// <summary>Processa a Inbox de notificações a cada ciclo curto e reconcilia as cobranças a cada 5 minutos (decisão 0022).</summary>
public sealed class PaymentsWorker(IServiceScopeFactory scopes, PaymentsWorkerOptions options, TimeProvider clock, ILogger<PaymentsWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var nextReconciliation = clock.GetUtcNow();
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using (var scope = scopes.CreateScope())
                {
                    var processed = await scope.ServiceProvider.GetRequiredService<ProcessNotifications>().RunAsync(20, stoppingToken);
                    if (processed > 0) logger.LogInformation("Payments notifications processed: {Count}", processed);
                }
                if (clock.GetUtcNow() >= nextReconciliation)
                {
                    nextReconciliation = clock.GetUtcNow() + options.ReconciliationInterval;
                    using var scope = scopes.CreateScope();
                    var report = await scope.ServiceProvider.GetRequiredService<ReconcileCharges>().RunAsync(stoppingToken);
                    logger.LogInformation("Payments reconciliation checked {Checked} charges, changed {Changed}, refunded {Refunded}, recipients {Recipients}",
                        report.Checked, report.Changed, report.Refunded, report.RecipientsChecked);
                }
                PaymentsTelemetry.Cycles.Add(1);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) { logger.LogWarning("Payments worker cycle failed: {FailureType}", exception.GetType().Name); }
            try { await Task.Delay(options.NotificationInterval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}
