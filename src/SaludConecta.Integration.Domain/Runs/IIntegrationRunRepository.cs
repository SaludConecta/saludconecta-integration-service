namespace SaludConecta.Integration.Domain.Runs;

public interface IIntegrationRunRepository
{
    Task AddAsync(IntegrationRun run, CancellationToken cancellationToken);
    Task<IntegrationRun?> FindAsync(Guid runId, CancellationToken cancellationToken);
    Task<bool> HasRunningRunAsync(Guid patientId, CancellationToken cancellationToken);
    Task<IntegrationRun?> FindLatestAsync(Guid patientId, CancellationToken cancellationToken);
    Task<IntegrationRun?> FindLatestFinishedAsync(Guid patientId, CancellationToken cancellationToken);
    Task<IReadOnlyList<Guid>> ListRunningRunIdsAsync(CancellationToken cancellationToken);

    /// <summary>Last time each source responded for the patient, keyed by source id.</summary>
    Task<IReadOnlyDictionary<string, DateTimeOffset>> GetLastRespondedAtBySourceAsync(Guid patientId, CancellationToken cancellationToken);
}
