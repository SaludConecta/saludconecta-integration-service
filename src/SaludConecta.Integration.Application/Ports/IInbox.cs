namespace SaludConecta.Integration.Application.Ports;

/// <summary>Processed events (idempotent consumers).</summary>
public interface IInbox
{
    /// <summary>
    /// Registers the event in the current unit of work. Returns false when it was already processed.
    /// </summary>
    Task<bool> TryRegisterAsync(Guid eventId, string eventType, CancellationToken cancellationToken);
}
