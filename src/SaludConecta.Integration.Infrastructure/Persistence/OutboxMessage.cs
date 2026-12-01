namespace SaludConecta.Integration.Infrastructure.Persistence;

/// <summary>Integration event waiting to be published (written in the same transaction as the change).</summary>
public sealed class OutboxMessage
{
    public Guid Id { get; set; }
    public string NetworkId { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public string RoutingKey { get; set; } = string.Empty;

    /// <summary>Full envelope (eventId, eventType, version, occurredAt, correlationId, producer, payload).</summary>
    public string Envelope { get; set; } = string.Empty;

    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}

/// <summary>Consumed event already processed (idempotent consumers).</summary>
public sealed class InboxMessage
{
    public Guid EventId { get; set; }
    public string NetworkId { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public DateTimeOffset ProcessedAt { get; set; }
}
