namespace SaludConecta.Integration.Application.Ports;

/// <summary>
/// Adds an integration event to the outbox. It is written in the same transaction as the state change
/// (on <see cref="Domain.Shared.IUnitOfWork.SaveChangesAsync"/>) and published later. Payloads carry only identifiers.
/// </summary>
public interface IOutbox
{
    void Add<TPayload>(string eventType, TPayload payload, string correlationId) where TPayload : class;
}
