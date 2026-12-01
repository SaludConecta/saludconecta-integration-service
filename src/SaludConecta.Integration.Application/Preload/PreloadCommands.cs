using Microsoft.Extensions.Logging;
using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Application.Runs;
using SaludConecta.Integration.Domain.Runs;
using SaludConecta.Integration.Domain.Shared;
using SaludConecta.Integration.Domain.Sync;

namespace SaludConecta.Integration.Application.Preload;

/// <summary>
/// Preload when a consent or an emergency access is granted (<c>ConsentGrantedEvent</c>, <c>EmergencyAccessGrantedEvent</c>).
/// </summary>
public sealed record PreloadPatientCommand(
    Guid EventId,
    string EventType,
    Guid PatientId,
    IntegrationTrigger Trigger,
    DateTimeOffset? ValidUntil,
    string CorrelationId);

public sealed class PreloadPatientCommandHandler(
    IInbox inbox,
    ISyncSubscriptionRepository subscriptions,
    IntegrationRunStarter starter,
    IUnitOfWork unitOfWork,
    IIntegrationRunQueue queue,
    INetworkContext network,
    TimeProvider timeProvider,
    ILogger<PreloadPatientCommandHandler> logger) : ICommandHandler<PreloadPatientCommand, Guid?>
{
    /// <summary>Returns the id of the started run, or null when the event was a duplicate or a run is already in progress.</summary>
    public async Task<Guid?> HandleAsync(PreloadPatientCommand command, CancellationToken cancellationToken)
    {
        if (command.Trigger is not (IntegrationTrigger.ConsentGranted or IntegrationTrigger.Emergency))
        {
            throw new ArgumentException("Preload only runs for consent or emergency access events.", nameof(command));
        }

        if (!await inbox.TryRegisterAsync(command.EventId, command.EventType, cancellationToken))
        {
            logger.LogInformation("Event {EventId} already processed; ignored", command.EventId);
            return null;
        }

        var now = timeProvider.GetUtcNow();
        if (command.ValidUntil is { } validUntil && validUntil > now)
        {
            var subscription = await subscriptions.FindAsync(command.PatientId, cancellationToken);
            if (subscription is null)
            {
                await subscriptions.AddAsync(SyncSubscription.Create(network.NetworkId, command.PatientId, validUntil, now), cancellationToken);
            }
            else
            {
                subscription.Extend(validUntil, now);
            }
        }

        var run = await starter.TryStartAsync(command.PatientId, command.Trigger, null, command.CorrelationId, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (run is null)
        {
            logger.LogInformation("Patient {PatientId} already has a run in progress; preload not started", command.PatientId);
            return null;
        }

        queue.Enqueue(run.Id);
        return run.Id;
    }
}

/// <summary>Scheduled synchronization of patients with a consent or emergency access in force.</summary>
public sealed record RunScheduledSyncCommand;

public sealed class RunScheduledSyncCommandHandler(
    ISyncSubscriptionRepository subscriptions,
    IntegrationRunStarter starter,
    IUnitOfWork unitOfWork,
    IIntegrationRunQueue queue,
    TimeProvider timeProvider,
    ILogger<RunScheduledSyncCommandHandler> logger) : ICommandHandler<RunScheduledSyncCommand, int>
{
    /// <summary>Returns how many runs were started.</summary>
    public async Task<int> HandleAsync(RunScheduledSyncCommand command, CancellationToken cancellationToken)
    {
        var patientIds = await subscriptions.ListActivePatientIdsAsync(timeProvider.GetUtcNow(), cancellationToken);
        var started = 0;
        foreach (var patientId in patientIds)
        {
            var run = await starter.TryStartAsync(patientId, IntegrationTrigger.Scheduled, null, Guid.NewGuid().ToString(), cancellationToken);
            if (run is null)
            {
                continue;
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            queue.Enqueue(run.Id);
            started++;
        }

        logger.LogInformation("Scheduled synchronization started {Count} run(s)", started);
        return started;
    }
}

/// <summary>After a restart, runs left RUNNING are executed again.</summary>
public sealed record ResumeRunningRunsCommand;

public sealed class ResumeRunningRunsCommandHandler(IIntegrationRunRepository runs, IIntegrationRunQueue queue)
    : ICommandHandler<ResumeRunningRunsCommand, int>
{
    public async Task<int> HandleAsync(ResumeRunningRunsCommand command, CancellationToken cancellationToken)
    {
        var running = await runs.ListRunningRunIdsAsync(cancellationToken);
        foreach (var runId in running)
        {
            queue.Enqueue(runId);
        }

        return running.Count;
    }
}
