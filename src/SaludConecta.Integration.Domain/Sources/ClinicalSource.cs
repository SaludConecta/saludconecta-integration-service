namespace SaludConecta.Integration.Domain.Sources;

/// <summary>A configured FHIR source (a SIHCE of the network) and the establishment it belongs to.</summary>
public sealed class ClinicalSource
{
    private ClinicalSource()
    {
        Id = string.Empty;
        NetworkId = string.Empty;
        Name = string.Empty;
        BaseUrl = string.Empty;
    }

    public ClinicalSource(string id, string networkId, string name, Guid establishmentId, string baseUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(networkId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);
        Id = id;
        NetworkId = networkId;
        Name = name;
        EstablishmentId = establishmentId;
        BaseUrl = baseUrl;
    }

    public string Id { get; private set; }
    public string NetworkId { get; private set; }
    public string Name { get; private set; }
    public Guid EstablishmentId { get; private set; }
    public string BaseUrl { get; private set; }

    public void Update(string name, Guid establishmentId, string baseUrl)
    {
        Name = name;
        EstablishmentId = establishmentId;
        BaseUrl = baseUrl;
    }
}
