using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Application.Preload;
using SaludConecta.Integration.Infrastructure.Configuration;

namespace SaludConecta.Integration.Infrastructure.Background;

/// <summary>Synchronizes every <c>Sync:Interval</c> (6 h by default) the patients with a consent or emergency access in force.</summary>
public sealed class ScheduledSyncService(
    IServiceScopeFactory scopeFactory,
    IOptions<SyncOptions> options,
    TimeProvider timeProvider,
    ILogger<ScheduledSyncService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(options.Value.Interval, timeProvider);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<RunScheduledSyncCommand, int>>();
                await handler.HandleAsync(new RunScheduledSyncCommand(), stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError("Scheduled synchronization failed ({ExceptionType})", exception.GetType().Name);
            }
        }
    }
}
