namespace SaludConecta.Integration.Domain.Resources;

/// <summary>Identity of a resource version at its origin: (source, FHIR id, versionId).</summary>
public sealed record SourceResourceKey
{
    public SourceResourceKey(string sourceId, string fhirId, string versionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(fhirId);
        ArgumentException.ThrowIfNullOrWhiteSpace(versionId);
        SourceId = sourceId;
        FhirId = fhirId;
        VersionId = versionId;
    }

    public string SourceId { get; }
    public string FhirId { get; }
    public string VersionId { get; }
}
