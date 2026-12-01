namespace SaludConecta.Integration.Domain.Resources;

public interface IIntegratedResourceRepository
{
    Task AddAsync(IntegratedResource resource, CancellationToken cancellationToken);
    Task<IntegratedResource?> FindAsync(Guid resourceId, CancellationToken cancellationToken);
    Task<IntegratedResource?> FindByKeyAsync(SourceResourceKey key, CancellationToken cancellationToken);

    /// <summary>The version currently shown in views for (source, FHIR id), if any.</summary>
    Task<IntegratedResource?> FindCurrentAsync(string sourceId, string fhirId, CancellationToken cancellationToken);

    Task<IReadOnlyList<IntegratedResource>> ListCurrentByPatientAsync(
        Guid patientId,
        ClinicalResourceType? resourceType,
        DateTimeOffset? integratedSince,
        CancellationToken cancellationToken);
}
