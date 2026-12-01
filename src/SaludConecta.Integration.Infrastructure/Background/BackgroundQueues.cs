using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Application.Resources;
using SaludConecta.Integration.Application.Runs;
using SaludConecta.Integration.Infrastructure.Http;

namespace SaludConecta.Integration.Infrastructure.Background;

public sealed record QueuedWork(Guid Id, string CorrelationId);

/// <summary>In-process queue of runs to execute. RUNNING runs are re-enqueued on startup, so nothing is lost on a restart.</summary>
public sealed class IntegrationRunQueue(ICorrelationContext correlation) : IIntegrationRunQueue
{
    private readonly Channel<QueuedWork> _channel = Channel.CreateUnbounded<QueuedWork>();

    public ChannelReader<QueuedWork> Reader => _channel.Reader;

    public void Enqueue(Guid runId) => _channel.Writer.TryWrite(new QueuedWork(runId, correlation.CorrelationId));
}

public sealed class IntegrityRepairQueue(ICorrelationContext correlation) : IIntegrityRepairQueue
{
    private readonly Channel<QueuedWork> _channel = Channel.CreateUnbounded<QueuedWork>();

    public ChannelReader<QueuedWork> Reader => _channel.Reader;

    public void Enqueue(Guid resourceId) => _channel.Writer.TryWrite(new QueuedWork(resourceId, correlation.CorrelationId));
}

/// <summary>Executes integration runs in the background (the POST answers 202 and the client polls the status).</summary>
public sealed class IntegrationRunWorker(IntegrationRunQueue queue, IServiceScopeFactory scopeFactory, ILogger<IntegrationRunWorker> logger) : BackgroundService
{
    private const int Parallelism = 4;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Parallel.ForEachAsync(queue.Reader.ReadAllAsync(stoppingToken),
            new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = stoppingToken },
            async (work, token) => await ExecuteAsync(work, token));

    private async Task ExecuteAsync(QueuedWork work, CancellationToken cancellationToken)
    {
        using var correlationScope = CorrelationContext.Begin(work.CorrelationId);
        using var logScope = logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = work.CorrelationId, ["RunId"] = work.Id });
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<ExecuteIntegrationRunCommand, Unit>>();
            await handler.HandleAsync(new ExecuteIntegrationRunCommand(work.Id), cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError("Run {RunId} failed unexpectedly ({ExceptionType})", work.Id, exception.GetType().Name);
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var failHandler = scope.ServiceProvider.GetRequiredService<ICommandHandler<FailIntegrationRunCommand, Unit>>();
                await failHandler.HandleAsync(new FailIntegrationRunCommand(work.Id, "UNEXPECTED_ERROR"), cancellationToken);
            }
            catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError("Run {RunId} could not be marked as failed ({ExceptionType})", work.Id, failure.GetType().Name);
            }
        }
    }
}

/// <summary>Reads again from the source the resources whose hash check failed.</summary>
public sealed class IntegrityRepairWorker(IntegrityRepairQueue queue, IServiceScopeFactory scopeFactory, ILogger<IntegrityRepairWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var work in queue.Reader.ReadAllAsync(stoppingToken))
        {
            using var correlationScope = CorrelationContext.Begin(work.CorrelationId);
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<RepairIntegratedResourceCommand, bool>>();
                await handler.HandleAsync(new RepairIntegratedResourceCommand(work.Id), stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError("Repair of resource {ResourceId} failed ({ExceptionType})", work.Id, exception.GetType().Name);
            }
        }
    }
}
