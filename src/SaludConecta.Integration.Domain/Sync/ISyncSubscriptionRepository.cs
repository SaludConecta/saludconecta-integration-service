namespace SaludConecta.Integration.Domain.Sync;

public interface ISyncSubscriptionRepository
{
    Task<SyncSubscription?> FindAsync(Guid patientId, CancellationToken cancellationToken);
    Task AddAsync(SyncSubscription subscription, CancellationToken cancellationToken);
    Task<IReadOnlyList<Guid>> ListActivePatientIdsAsync(DateTimeOffset now, CancellationToken cancellationToken);
}
