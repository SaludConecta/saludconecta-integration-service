using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Application.Events;
using SaludConecta.Integration.Application.Preload;
using SaludConecta.Integration.Domain.Runs;
using SaludConecta.Integration.Infrastructure.Http;

namespace SaludConecta.Integration.Infrastructure.Messaging;

/// <summary>
/// Consumes <c>ConsentGrantedEvent</c> and <c>EmergencyAccessGrantedEvent</c> (queues <c>integration-service.&lt;routing-key&gt;</c>,
/// each with its <c>.dlq</c>). Retries 3 times with backoff, then the message goes to the DLQ.
/// </summary>
public sealed class ConsentEventsConsumerService(
    IServiceScopeFactory scopeFactory,
    RabbitMqConnectionProvider connectionProvider,
    ILogger<ConsentEventsConsumerService> logger) : BackgroundService
{
    private static readonly (string EventType, string RoutingKey, IntegrationTrigger Trigger, string ValidUntilField)[] Subscriptions =
    [
        (IntegrationEventTypes.ConsentGranted, "consent-granted", IntegrationTrigger.ConsentGranted, "validUntil"),
        (IntegrationEventTypes.EmergencyAccessGranted, "emergency-access-granted", IntegrationTrigger.Emergency, "endsAt")
    ];

    private IChannel? _channel;

    public static string QueueName(string serviceName, string routingKey) => $"{serviceName}.{routingKey}";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await StartConsumingAsync(stoppingToken);
                return;
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("RabbitMQ consumer could not start; retrying ({ExceptionType})", exception.GetType().Name);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task StartConsumingAsync(CancellationToken stoppingToken)
    {
        var options = connectionProvider.Options;
        var connection = await connectionProvider.GetConnectionAsync(stoppingToken);
        _channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
        await connectionProvider.DeclareExchangeAsync(_channel, stoppingToken);
        await _channel.BasicQosAsync(0, 10, false, stoppingToken);

        foreach (var subscription in Subscriptions)
        {
            var queue = QueueName(options.ServiceName, subscription.RoutingKey);
            var deadLetterQueue = queue + ".dlq";
            await _channel.QueueDeclareAsync(deadLetterQueue, durable: true, exclusive: false, autoDelete: false, cancellationToken: stoppingToken);
            await _channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false,
                arguments: new Dictionary<string, object?>
                {
                    ["x-dead-letter-exchange"] = string.Empty,
                    ["x-dead-letter-routing-key"] = deadLetterQueue
                },
                cancellationToken: stoppingToken);
            await _channel.QueueBindAsync(queue, options.Exchange, subscription.RoutingKey, cancellationToken: stoppingToken);

            var consumer = new AsyncEventingBasicConsumer(_channel);
            var current = subscription;
            consumer.ReceivedAsync += (_, delivery) => HandleDeliveryAsync(delivery, current.EventType, current.Trigger, current.ValidUntilField, stoppingToken);
            await _channel.BasicConsumeAsync(queue, autoAck: false, consumer, stoppingToken);
        }

        logger.LogInformation("Consuming consent events from exchange {Exchange}", options.Exchange);
    }

    private async Task HandleDeliveryAsync(BasicDeliverEventArgs delivery, string eventType, IntegrationTrigger trigger, string validUntilField, CancellationToken stoppingToken)
    {
        var channel = _channel!;
        PreloadPatientCommand command;
        try
        {
            command = Parse(delivery.Body.ToArray(), eventType, trigger, validUntilField);
        }
        catch (Exception exception) when (exception is JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            logger.LogError("Invalid {EventType} message {MessageId} sent to the DLQ ({ExceptionType})", eventType, delivery.BasicProperties.MessageId, exception.GetType().Name);
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: false, stoppingToken);
            return;
        }

        var maxAttempts = connectionProvider.Options.MaxDeliveryAttempts;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                await ProcessAsync(command, stoppingToken);
                await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
                return;
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Processing event {EventId} failed (attempt {Attempt}/{MaxAttempts}, {ExceptionType})", command.EventId, attempt, maxAttempts, exception.GetType().Name);
                if (attempt < maxAttempts)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(500 * Math.Pow(2, attempt - 1)), stoppingToken);
                }
            }
        }

        logger.LogError("Event {EventId} sent to the DLQ after {MaxAttempts} attempts", command.EventId, maxAttempts);
        await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: false, stoppingToken);
    }

    public async Task ProcessAsync(PreloadPatientCommand command, CancellationToken cancellationToken)
    {
        using var correlationScope = CorrelationContext.Begin(command.CorrelationId);
        using var logScope = logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = command.CorrelationId });
        await using var scope = scopeFactory.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<PreloadPatientCommand, Guid?>>();
        await handler.HandleAsync(command, cancellationToken);
    }

    public static PreloadPatientCommand Parse(byte[] body, string eventType, IntegrationTrigger trigger, string validUntilField)
    {
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        var payload = root.GetProperty("payload");
        DateTimeOffset? validUntil = payload.TryGetProperty(validUntilField, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetDateTimeOffset().ToUniversalTime()
            : null;
        var correlationId = root.TryGetProperty("correlationId", out var correlation) && correlation.ValueKind == JsonValueKind.String
            ? correlation.GetString()!
            : Guid.NewGuid().ToString();
        return new PreloadPatientCommand(
            root.GetProperty("eventId").GetGuid(),
            eventType,
            payload.GetProperty("patientId").GetGuid(),
            trigger,
            validUntil,
            correlationId);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        if (_channel is not null)
        {
            await _channel.DisposeAsync();
        }
    }
}
