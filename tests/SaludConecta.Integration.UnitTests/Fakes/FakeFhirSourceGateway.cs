using SaludConecta.Integration.Application.Ports;
using SaludConecta.Integration.Domain.Patients;
using SaludConecta.Integration.Domain.Resources;
using SaludConecta.Integration.Domain.Sources;

namespace SaludConecta.Integration.UnitTests.Fakes;

public sealed class FakeFhirSourceGateway : IFhirSourceGateway
{
    public Dictionary<string, SourceFetchResult> Records { get; } = [];
    public Dictionary<(string SourceId, string FhirId), SourceResourceFetchResult> SingleResources { get; } = [];
    public Dictionary<(string SourceId, string FhirId), DocumentFetchResult> DocumentContents { get; } = [];
    public List<string> Calls { get; } = [];

    public Task<SourceFetchResult> FetchPatientRecordAsync(ClinicalSource source, PatientIdentity identity, CancellationToken cancellationToken)
    {
        Calls.Add($"record:{source.Id}");
        return Task.FromResult(Records.TryGetValue(source.Id, out var result)
            ? result
            : SourceFetchResult.Failed(SourceFetchStatus.Unavailable, "CONNECTION_FAILED"));
    }

    public Task<SourceResourceFetchResult> FetchResourceAsync(ClinicalSource source, ClinicalResourceType resourceType, string fhirId, CancellationToken cancellationToken)
    {
        Calls.Add($"resource:{source.Id}:{resourceType}/{fhirId}");
        return Task.FromResult(SingleResources.TryGetValue((source.Id, fhirId), out var result)
            ? result
            : new SourceResourceFetchResult(SourceFetchStatus.Unavailable, "CONNECTION_FAILED", null));
    }

    public Task<DocumentFetchResult> FetchDocumentContentAsync(ClinicalSource source, string documentReferenceFhirId, CancellationToken cancellationToken)
    {
        Calls.Add($"document:{source.Id}:{documentReferenceFhirId}");
        return Task.FromResult(DocumentContents.TryGetValue((source.Id, documentReferenceFhirId), out var result)
            ? result
            : DocumentFetchResult.Failed(SourceFetchStatus.Unavailable, "CONNECTION_FAILED"));
    }
}

public sealed class InMemoryDocumentStorage : IDocumentStorage
{
    public Dictionary<string, byte[]> Objects { get; } = [];

    public Task<string> PutAsync(string objectName, byte[] content, string contentType, CancellationToken cancellationToken)
    {
        var location = "memory://" + objectName;
        Objects[location] = content;
        return Task.FromResult(location);
    }

    public Task<byte[]?> GetAsync(string location, CancellationToken cancellationToken) =>
        Task.FromResult(Objects.GetValueOrDefault(location));
}

public sealed class StaticSourceCatalog(params ClinicalSource[] sources) : IClinicalSourceCatalog
{
    public IReadOnlyList<ClinicalSource> Sources { get; } = sources;

    public ClinicalSource? Find(string sourceId) => Sources.FirstOrDefault(source => source.Id == sourceId);
}

public sealed class StaticIdentityProvider : IPatientIdentityProvider
{
    public Dictionary<Guid, PatientIdentity> Identities { get; } = [];

    public Task<PatientIdentity?> FindAsync(Guid patientId, CancellationToken cancellationToken) =>
        Task.FromResult(Identities.GetValueOrDefault(patientId));
}
