using System.Text.Json;
using SaludConecta.Integration.Application.Ports;

namespace SaludConecta.Integration.Infrastructure.Persistence;

/// <summary>Writes integration events to <c>outbox_messages</c> in the current unit of work.</summary>
public sealed class EfOutbox(IntegrationDbContext context, TimeProvider timeProvider) : IOutbox
{
    public const string Producer = "integration-service";

    public static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public void Add<TPayload>(string eventType, TPayload payload, string correlationId) where TPayload : class
    {
        var eventId = Guid.NewGuid();
        var occurredAt = timeProvider.GetUtcNow();
        var envelope = new
        {
            eventId,
            eventType,
            version = 1,
            occurredAt,
            correlationId,
            producer = Producer,
            payload
        };
        context.OutboxMessages.Add(new OutboxMessage
        {
            Id = eventId,
            NetworkId = context.NetworkId,
            EventType = eventType,
            RoutingKey = RoutingKeyFor(eventType),
            Envelope = JsonSerializer.Serialize(envelope, SerializerOptions),
            CorrelationId = correlationId,
            OccurredAt = occurredAt
        });
    }

    /// <summary>Event name in kebab-case without the <c>Event</c> suffix: ConsentGrantedEvent → consent-granted.</summary>
    public static string RoutingKeyFor(string eventType)
    {
        var name = eventType.EndsWith("Event", StringComparison.Ordinal) ? eventType[..^"Event".Length] : eventType;
        return IntegrationDbContext.ToSnakeCase(name).Replace('_', '-');
    }
}

public sealed class EfInbox(IntegrationDbContext context, TimeProvider timeProvider) : IInbox
{
    public async Task<bool> TryRegisterAsync(Guid eventId, string eventType, CancellationToken cancellationToken)
    {
        if (context.InboxMessages.Local.Any(message => message.EventId == eventId) ||
            await context.InboxMessages.FindAsync([eventId], cancellationToken) is not null)
        {
            return false;
        }

        context.InboxMessages.Add(new InboxMessage
        {
            EventId = eventId,
            NetworkId = context.NetworkId,
            EventType = eventType,
            ProcessedAt = timeProvider.GetUtcNow()
        });
        return true;
    }
}
