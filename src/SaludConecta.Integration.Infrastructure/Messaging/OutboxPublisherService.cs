using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using SaludConecta.Integration.Infrastructure.Persistence;

namespace SaludConecta.Integration.Infrastructure.Messaging;

/// <summary>Publishes pending <c>outbox_messages</c> to the <c>saludconecta.events</c> exchange with publisher confirms.</summary>
public sealed class OutboxPublisherService(
    IServiceScopeFactory scopeFactory,
    RabbitMqConnectionProvider connectionProvider,
    TimeProvider timeProvider,
    ILogger<OutboxPublisherService> logger) : BackgroundService
{
    private const int BatchSize = 50;
    private IChannel? _channel;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(connectionProvider.Options.OutboxPollingInterval, timeProvider);
        do
        {
            try
            {
                await PublishPendingAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Outbox publication failed; it will be retried ({ExceptionType})", exception.GetType().Name);
                await ResetChannelAsync();
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<int> PublishPendingAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<IntegrationDbContext>();
        var pending = await context.OutboxMessages
            .Where(message => message.ProcessedAt == null)
            .OrderBy(message => message.OccurredAt)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);
        if (pending.Count == 0)
        {
            return 0;
        }

        var channel = await GetChannelAsync(cancellationToken);
        var published = 0;
        foreach (var message in pending)
        {
            try
            {
                var properties = new BasicProperties
                {
                    MessageId = message.Id.ToString(),
                    Type = message.EventType,
                    CorrelationId = message.CorrelationId,
                    ContentType = "application/json",
                    DeliveryMode = DeliveryModes.Persistent,
                    Timestamp = new AmqpTimestamp(message.OccurredAt.ToUnixTimeSeconds())
                };
                await channel.BasicPublishAsync(connectionProvider.Options.Exchange, message.RoutingKey, mandatory: false, properties,
                    Encoding.UTF8.GetBytes(message.Envelope), cancellationToken);
                message.ProcessedAt = timeProvider.GetUtcNow();
                published++;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                message.Attempts++;
                message.LastError = exception.GetType().Name;
                logger.LogWarning("Event {EventId} ({EventType}) not published yet ({ExceptionType})", message.Id, message.EventType, exception.GetType().Name);
                await context.SaveChangesAsync(cancellationToken);
                await ResetChannelAsync();
                return published;
            }
        }

        await context.SaveChangesAsync(cancellationToken);
        return published;
    }

    private async Task<IChannel> GetChannelAsync(CancellationToken cancellationToken)
    {
        if (_channel is { IsOpen: true })
        {
            return _channel;
        }

        var connection = await connectionProvider.GetConnectionAsync(cancellationToken);
        _channel = await connection.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), cancellationToken);
        await connectionProvider.DeclareExchangeAsync(_channel, cancellationToken);
        return _channel;
    }

    private async Task ResetChannelAsync()
    {
        if (_channel is not null)
        {
            try
            {
                await _channel.DisposeAsync();
            }
            catch (Exception exception)
            {
                logger.LogDebug("Channel disposal failed ({ExceptionType})", exception.GetType().Name);
            }

            _channel = null;
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await ResetChannelAsync();
    }
}
