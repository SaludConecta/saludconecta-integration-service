namespace SaludConecta.Integration.Domain.Resources;

/// <summary>A normalized copy of one version of a source resource, stored in the network ODS.</summary>
public sealed class IntegratedResource
{
    private IntegratedResource()
    {
        NetworkId = string.Empty;
        SourceKey = null!;
        Provenance = null!;
        Content = string.Empty;
        ContentHash = string.Empty;
    }

    private IntegratedResource(
        string networkId,
        Guid patientId,
        Guid runId,
        SourceResourceKey sourceKey,
        ClinicalResourceType resourceType,
        string content,
        Provenance provenance,
        DateTimeOffset integratedAt)
    {
        Id = Guid.NewGuid();
        NetworkId = networkId;
        PatientId = patientId;
        RunId = runId;
        SourceKey = sourceKey;
        ResourceType = resourceType;
        Content = JsonCanonicalizer.Canonicalize(content);
        ContentHash = ContentHasher.Compute(Content);
        Provenance = provenance;
        IntegratedAt = integratedAt;
        Status = ResourceIntegrationStatus.Current;
    }

    public Guid Id { get; private set; }
    public string NetworkId { get; private set; }
    public Guid PatientId { get; private set; }
    public Guid RunId { get; private set; }
    public SourceResourceKey SourceKey { get; private set; }
    public ClinicalResourceType ResourceType { get; private set; }

    /// <summary>Normalized content (JSON, see docs/normalized-resources.md). Never raw FHIR.</summary>
    public string Content { get; private set; }

    public string ContentHash { get; private set; }
    public Provenance Provenance { get; private set; }
    public DateTimeOffset IntegratedAt { get; private set; }
    public ResourceIntegrationStatus Status { get; private set; }

    public static IntegratedResource Integrate(
        string networkId,
        Guid patientId,
        Guid runId,
        SourceResourceKey sourceKey,
        ClinicalResourceType resourceType,
        string normalizedContentJson,
        Provenance provenance,
        DateTimeOffset integratedAt) =>
        new(networkId, patientId, runId, sourceKey, resourceType, normalizedContentJson, provenance, integratedAt);

    /// <summary>Recomputes the hash of the stored content and compares it with the one saved at integration time.</summary>
    public bool HasIntactContent() => ContentHasher.Compute(Content) == ContentHash;

    /// <summary>A newer version replaces this one in the views; this one is kept as history.</summary>
    public void Supersede() => Status = ResourceIntegrationStatus.Superseded;

    public void MarkIntegrityFailed() => Status = ResourceIntegrationStatus.IntegrityFailed;

    /// <summary>Restores the copy with the content fetched again from the source for this same version.</summary>
    public void RestoreFromSource(string normalizedContentJson, Provenance provenance, DateTimeOffset integratedAt)
    {
        Content = JsonCanonicalizer.Canonicalize(normalizedContentJson);
        ContentHash = ContentHasher.Compute(Content);
        Provenance = provenance;
        IntegratedAt = integratedAt;
        Status = ResourceIntegrationStatus.Current;
    }
}
